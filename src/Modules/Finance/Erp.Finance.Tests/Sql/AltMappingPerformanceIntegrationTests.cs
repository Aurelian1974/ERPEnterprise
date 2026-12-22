using System.Diagnostics;
using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Performanta maparii in planurile alternative (02.02, C1-A10): nota de 500 de linii pe 3 planuri alternative adauga sub 100 ms la validare;
/// recalcularea unei luni cu 2 milioane de linii (prin pasii jobului de fundal) dureaza sub 5 minute; balanta alternativa citita din vederea
/// indexata (lunile intregi) e egala cu cea citita din liniile maparii. Baza proprie a fiecarei clase, ca volumul sa nu atinga celelalte teste.
/// Cele doua parti sunt teste separate (09.12.2026): masuratoarea de 100 ms ruleaza singura, la final (Category=Performance,
/// build/test-sql.ps1), iar luna de 2 milioane de linii, cu limita de 5 minute, e test de volum (Category=Volume): ruleaza la integrarea completa,
/// nu la fiecare kit de test; pregatirea (planuri, reguli, nota din februarie) e aceeasi.
/// </summary>
public abstract class AltMappingPerformanceTestBase : FinanceTestBase
{
    protected AltMappingPerformanceTestBase(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.ChartManage, FinancePermissions.MappingManage,
            FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate, FinancePermissions.ManualEntryValidate]);

    /// <summary>20 de centre de cost, 3 planuri alternative cu regulile lor (628 impartit 40/60, 462 integral) si jurnalul DV.</summary>
    protected async Task<(Dictionary<string, int> Ro, List<int> Centers, List<int> Charts, int Journal)> Arrange()
    {
        var ro = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var centers = new List<int>();
        for (var i = 0; i < 20; i++)
        {
            centers.Add(await CostCenter());
        }

        var charts = new List<int>();
        for (var c = 0; c < 3; c++)
        {
            var chart = await Send(new SaveAltChart(null, Unique("PRF"), $"Raportare {c}", 1, "en", false, true, [Database.CompanyId], null));
            var services = (await Send(new SaveAltGlAccount(null, chart.Id, null, "6100", "Services"))).Id;
            var admin = (await Send(new SaveAltGlAccount(null, chart.Id, null, "6400", "Administrative"))).Id;
            var payables = (await Send(new SaveAltGlAccount(null, chart.Id, null, "2100", "Other payables"))).Id;
            await Send(new SaveMappingRule(null, chart.Id, 10, 1, ro["628"], null, null, null, null, 0, null, null, null, null, 0, null, null, null, 0,
                new DateOnly(2026, 1, 1), null, true, null, [new(services, "40"), new(admin, "60")], null));
            await Send(new SaveMappingRule(null, chart.Id, 20, 1, ro["462"], null, null, null, null, 0, null, null, null, null, 0, null, null, null, 0,
                new DateOnly(2026, 1, 1), null, true, null, [new(payables, "100")], null));
            charts.Add(chart.Id);
        }

        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        return (ro, centers, charts, journal);
    }

    /// <summary>
    /// Nota de 500 de linii din februarie (250 pe 628, pe centre de cost diferite, si 250 pe 462), validata: 1.500 de mapari pe cele 3 planuri.
    /// </summary>
    protected async Task<long> FebruaryEntry(Dictionary<string, int> ro, List<int> centers, int journal)
    {
        var lines = new List<JournalLineInput>();
        for (var i = 0; i < 250; i++)
        {
            var amount = (100 + i).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".37";
            lines.Add(new(ro["628"], 1, amount, CostCenterId: centers[i % centers.Count]));
            lines.Add(new(ro["462"], 2, amount));
        }

        var draft = await Send(new SaveManualEntry(null, journal, new DateOnly(2026, 2, 10), "Servicii", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
        Assert.Equal(1500, await Query<int>("""
            SELECT COUNT(*) FROM (SELECT DISTINCT m.JournalLineId, m.ChartId FROM fin.JournalLineAltAccount AS m JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId
                                  WHERE l.EntryId = @Id) AS x
            """, new { Id = draft.Id }));
        return draft.Id;
    }

    protected async Task<List<(string? Code, decimal PriorDebit, decimal PriorCredit, decimal PeriodDebit, decimal PeriodCredit)>> Balance(int chartId, bool byCostCenter)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        using var grid = await connection.QueryMultipleAsync("fin.usp_Balance_Get", new
        {
            CompanyId = Database.CompanyId, ChartId = chartId, From = new DateTime(2026, 3, 1), To = new DateTime(2026, 3, 31), ByCostCenter = byCostCenter,
        }, commandType: System.Data.CommandType.StoredProcedure, commandTimeout: 600);
        await grid.ReadAsync();
        return (await grid.ReadAsync<(string?, int?, int?, int?, decimal, decimal, decimal, decimal, decimal, decimal)>())
            .Select(r => (r.Item1, r.Item7, r.Item8, r.Item9, r.Item10)).ToList();
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Centru', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("CC") });
    }
}

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AltMappingPerformanceIntegrationTests(FinanceDatabase database) : AltMappingPerformanceTestBase(database), IClassFixture<FinanceDatabase>
{
    [Fact]
    [Trait("Criteriu", "02.02-C1-A10")]
    [Trait("Category", "Performance")]
    public async Task Mapping_a_500_line_entry_on_3_charts_adds_under_100_ms()
    {
        var (ro, centers, _, journal) = await Arrange();

        // Maparea notei de 500 de linii pe cele 3 planuri se masoara pe server, in aceeasi procedura apelata la validare, intr-o tranzactie
        // anulata, dupa ce randurile ei de mapare s-au sters (ca la validare, cand nota nu are inca mapare).
        var entryId = await FebruaryEntry(ro, centers, journal);
        var timings = new List<int>();
        // Prima rulare incalzeste planurile; mediana superioara a 10 rulari (nu 5) tine pragul neschimbat, dar nu depinde de cateva rulari lente ale
        // masinii virtuale din CI (Fin 1.27, decizia din Progres).
        for (var run = 0; run < 11; run++)
        {
            timings.Add(await Query<int>("""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE m FROM fin.JournalLineAltAccount AS m JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId WHERE l.EntryId = @Id;
                DECLARE @Started datetime2(7) = SYSUTCDATETIME();
                EXEC fin.usp_AltMapping_Apply @EntryId = @Id;
                DECLARE @Ms int = DATEDIFF(MILLISECOND, @Started, SYSUTCDATETIME());
                ROLLBACK TRANSACTION;
                SELECT @Ms;
                """, new { Id = entryId }));
        }

        var median = timings.Skip(1).Order().ElementAt(5);
        Assert.True(median < 100, $"Maparea notei de 500 de linii pe 3 planuri a durat {median} ms (rulări: {string.Join(", ", timings)}).");
    }
}

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AltMappingVolumeIntegrationTests(FinanceDatabase database) : AltMappingPerformanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private const int MonthLines = 2_000_000;

    [Fact]
    [Trait("Criteriu", "02.02-C1-A10")]
    [Trait("Category", "Volume")]
    [Trait("Category", "Performance")]
    public async Task A_2_million_line_month_recalculates_within_5_minutes_and_the_indexed_view_matches_the_lines()
    {
        var (ro, centers, charts, journal) = await Arrange();
        // Nota din februarie da rulajele precedente ale balantei din martie.
        await FebruaryEntry(ro, centers, journal);

        // O luna (martie) cu 2 milioane de linii: 30 de note validate prin pipeline (o zi fiecare), apoi liniile lor inmultite direct in
        // baza, pe 20 de centre de cost, cu debit si credit egale pe fiecare nota.
        var entries = new List<long>();
        for (var day = 1; day <= 30; day++)
        {
            var e = await Send(new SaveManualEntry(null, journal, new DateOnly(2026, 3, day), "Volum", null,
                [new(ro["628"], 1, "10", CostCenterId: centers[0]), new(ro["462"], 2, "10")]));
            await Send(new ValidateManualEntry(e.Id, (await Send(new GetJournalEntry(e.Id))).RowVersion));
            entries.Add(e.Id);
        }

        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                WITH n AS (SELECT TOP (@PerEntry) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)
                INSERT INTO fin.JournalLine (EntryId, CompanyId, PeriodYear, PeriodMonth, LineNumber, AccountId, Side, AmountRon, CostCenterId)
                SELECT e.Id, e.CompanyId, 2026, 3, 2 + n.N, CASE WHEN n.N % 2 = 1 THEN @Debit ELSE @Credit END, CASE WHEN n.N % 2 = 1 THEN 1 ELSE 2 END,
                    CAST(1 + (n.N + 1) / 2 % 97 AS decimal(19,2)), CASE WHEN n.N % 2 = 1 THEN c.Id END
                FROM fin.JournalEntry AS e
                CROSS JOIN n
                JOIN (SELECT Id, ROW_NUMBER() OVER (ORDER BY Id) - 1 AS Slot FROM core.DimensionValue WHERE Id IN @Centers) AS c ON c.Slot = ((n.N + 1) / 2) % 20
                WHERE e.Id IN @Entries;
                """, new { PerEntry = (MonthLines / entries.Count) + 2, Debit = ro["628"], Credit = ro["462"], Centers = centers, Entries = entries },
                commandTimeout: 900);
        }

        Assert.True(await Query<int>("SELECT COUNT(*) FROM fin.JournalLine WHERE CompanyId = @Company AND PeriodYear = 2026 AND PeriodMonth = 3",
            new { Company = Database.CompanyId }) >= MonthLines);

        var watch = Stopwatch.StartNew();
        var request = await Send(new RecalculateAltMapping(charts[0], new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
        AltMappingStepDto step;
        var mapped = 0;
        while (!(step = await Send(new RunAltMappingStep(request.Id))).Finished)
        {
            mapped += step.LineCount;
        }

        watch.Stop();
        Assert.True(mapped >= MonthLines, $"Recalcularea a tratat {mapped} linii.");
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(5), $"Recalcularea lunii cu {mapped} linii a durat {watch.Elapsed}.");
        Assert.Equal(AltMappingRequestStatus.Done, (await Send(new GetAltMappingRequests(charts[0]))).Single(r => r.Id == request.Id).Status);

        // Vederea indexata: balanta alternativa pe luni intregi (februarie–martie, deci si rulajele precedente din februarie) e aceeasi cu balanta
        // citita din linii (defalcarea pe centru de cost obliga citirea liniilor), adunata pe cont.
        var fromView = await Balance(charts[0], byCostCenter: false);
        var fromLines = (await Balance(charts[0], byCostCenter: true))
            .GroupBy(r => r.Code)
            .Select(g => (g.Key, g.Sum(r => r.PriorDebit), g.Sum(r => r.PriorCredit), g.Sum(r => r.PeriodDebit), g.Sum(r => r.PeriodCredit)))
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        Assert.Equal(fromLines, fromView.Select(r => (r.Code, r.PriorDebit, r.PriorCredit, r.PeriodDebit, r.PeriodCredit)).OrderBy(r => r.Code, StringComparer.Ordinal).ToList());
        Assert.Contains(fromView, r => r is { Code: "6100", PeriodDebit: > 0 });
    }
}
