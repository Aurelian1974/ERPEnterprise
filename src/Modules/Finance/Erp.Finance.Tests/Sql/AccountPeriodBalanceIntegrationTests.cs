using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Contracts.Periods;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Soldurile lunare materializate (02.02, C5 3.1; C3 4.1, 4.2; Fin 1.26): construite la inchiderea lunii, citite de balanta pentru lunile
/// inchise (cu aceleasi cifre ca din linii), ocolite cand o nota a lunii e scrisa dupa construire, sterse la redeschidere; la reinchiderea fara
/// nimic de inchis, notele de inchidere ramase se storneaza.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AccountPeriodBalanceIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly FebruaryEnd = new(2026, 2, 28);

    public AccountPeriodBalanceIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.JournalEntryReverse,
            FinancePermissions.PeriodView, FinancePermissions.PeriodClose, FinancePermissions.PeriodReopen,
            FinancePermissions.PeriodSoftClose, FinancePermissions.PeriodCloseOverride, FinancePermissions.FiscalYearClose, FinancePermissions.ReportTrialBalance]);

    [Fact]
    [Trait("Criteriu", "02.02-C3-A7")]
    [Trait("Criteriu", "02.02-C5-A2")]
    [Trait("Criteriu", "02.02-C5-A3")]
    public async Task Closed_months_are_read_from_the_materialized_balances_and_a_reclose_with_nothing_to_close_reverses_the_old_entries()
    {
        await Send(new CreateFiscalYear(2026));
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var center = await CostCenter();
        var sale = await Entry(journal, new DateOnly(2026, 1, 10), [new(a["5121"], 1, "1190"), new(a["707"], 2, "1000", CostCenterId: center), new(a["4427"], 2, "190")]);
        var cost = await Entry(journal, new DateOnly(2026, 1, 15), [new(a["628"], 1, "500", CostCenterId: center), new(a["4426"], 1, "95"), new(a["5121"], 2, "595")]);
        await Entry(journal, new DateOnly(2026, 2, 5), [new(a["628"], 1, "40", CostCenterId: center), new(a["5121"], 2, "40")]);

        var january = await Period(1);
        await Close(january);
        Assert.True(await Query<int>("SELECT COUNT(*) FROM fin.AccountPeriodBalance WHERE CompanyId = @Company AND PeriodYear = 2026 AND PeriodMonth = 1",
            new { Company = Database.CompanyId }) > 0);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.AccountingPeriod WHERE Id = @Id AND BalancesBuiltAt IS NOT NULL", new { january.Id }));

        // Aceleasi cifre din soldurile materializate si din linii, cu si fara notele de inchidere, si cu ianuarie la rulaje precedente.
        var fromBalances = await Snapshot();
        await Execute("UPDATE fin.AccountingPeriod SET BalancesBuiltAt = NULL WHERE Id = @Id", new { january.Id });
        Assert.Equal(fromBalances, await Snapshot());
        await Execute("UPDATE fin.AccountingPeriod SET BalancesBuiltAt = SYSUTCDATETIME() WHERE Id = @Id", new { january.Id });
        Assert.Equal("0.00", (await Send(new RunTrialBalance(Start, FebruaryEnd))).Rows.Single(r => r.AccountCode == "707").ClosingCredit);

        // Balanta citeste chiar soldurile materializate: un rand schimbat se vede; o nota a lunii atinsa dupa construire intoarce citirea la linii.
        await Execute("UPDATE fin.AccountPeriodBalance SET DebitRon = DebitRon + 1 WHERE CompanyId = @Company AND PeriodMonth = 1 AND AccountId = @Account AND CostCenterId IS NOT NULL",
            new { Company = Database.CompanyId, Account = a["628"] });
        Assert.Equal("501.00", Debit(await Send(new RunTrialBalance(Start, new DateOnly(2026, 1, 31), IncludeClosingEntries: false)), "628"));
        await Execute("UPDATE fin.JournalEntry SET ModifiedAt = DATEADD(SECOND, 1, SYSUTCDATETIME()) WHERE Id = @Id", new { Id = sale });
        Assert.Equal("500.00", Debit(await Send(new RunTrialBalance(Start, new DateOnly(2026, 1, 31), IncludeClosingEntries: false)), "628"));

        // Redeschiderea sterge soldurile lunii.
        january = await Period(1);
        await Send(new ReopenPeriod(january.Id, "Facturi stornate", false, january.RowVersion));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.AccountPeriodBalance WHERE CompanyId = @Company AND PeriodYear = 2026 AND PeriodMonth = 1",
            new { Company = Database.CompanyId }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.AccountingPeriod WHERE Id = @Id AND BalancesBuiltAt IS NOT NULL", new { january.Id }));

        // Stornarea notelor lunii lasa nimic de inchis: la reinchidere, cele doua note de inchidere vechi se storneaza, ca note de inchidere.
        List<long> old;
        await using (var connection = Connection())
        {
            old = (await connection.QueryAsync<long>("SELECT EntryId FROM fin.PeriodClosingEntry WHERE PeriodId = @Id", new { january.Id })).ToList();
        }

        Assert.Equal(2, old.Count);
        await Send(new ReverseJournalEntry(sale, new DateOnly(2026, 1, 31), "Anulare"));
        await Send(new ReverseJournalEntry(cost, new DateOnly(2026, 1, 31), "Anulare"));
        january = await Period(1);
        await Close(january);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PeriodClosingEntry WHERE PeriodId = @Id", new { january.Id }));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE Id IN @Old AND Status = 3", new { Old = old }));
        Assert.Equal(2, await Query<int>("""
            SELECT COUNT(*) FROM fin.JournalEntry WHERE ReversalOfId IN @Old AND SourceKind = 4 AND Status = 2 AND Number IS NOT NULL AND TotalDebit = TotalCredit
            """, new { Old = old }));
        var balance = (await Send(new RunTrialBalance(Start, new DateOnly(2026, 1, 31)))).Rows.ToDictionary(r => r.AccountCode);
        // Stornarea in rosu anuleaza si rulajele, deci conturile ramase fara miscare lipsesc din balanta.
        foreach (var code in new[] { "121", "4423", "707", "628" })
        {
            Assert.True(!balance.TryGetValue(code, out var row) || (row.ClosingDebit, row.ClosingCredit) == ("0.00", "0.00"), code);
        }
    }

    private static string Debit(TrialBalanceDto balance, string account) => balance.Rows.Single(r => r.AccountCode == account).PeriodDebit;

    private async Task<string> Snapshot()
    {
        var parts = new List<string>();
        foreach (var (from, include) in new[] { (Start, true), (Start, false), (new DateOnly(2026, 2, 1), true) })
        {
            var rows = (await Send(new RunTrialBalance(from, FebruaryEnd, IncludeClosingEntries: include))).Rows.OrderBy(r => r.AccountCode, StringComparer.Ordinal);
            parts.Add(string.Join(";", rows.Select(r => $"{r.AccountCode}:{r.OpeningDebit}/{r.OpeningCredit}/{r.PriorDebit}/{r.PriorCredit}/{r.PeriodDebit}/{r.PeriodCredit}")));
        }

        return string.Join("|", parts);
    }

    private async Task<AccountingPeriodDto> Period(int month) =>
        (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods.Single(p => p.PeriodNo == month);

    private async Task<long> Entry(int journal, DateOnly day, JournalLineInput[] lines)
    {
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test solduri lunare", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
        return draft.Id;
    }

    private async Task<int> CostCenter()
    {
        await using var connection = Connection();
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Sediu', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("PB") });
    }

    private SqlConnection Connection() => new(Database.ConnectionString);

    /// <summary>Inchide luna trecand, cu motiv, peste VAT_CLOSING (Fin 1.31): notele manuale pe 4427 / 4426 ale testului nu au registru de TVA.</summary>
    private async Task Close(AccountingPeriodDto period)
    {
        var run = await Send(new RunPeriodClose(period.Id));
        if (run.Steps.Any(s => s.StepCode == "VAT_CLOSING" && s.Outcome == CloseCheckOutcome.Failed))
        {
            await Send(new OverrideCloseStep(run.Id, "VAT_CLOSING", "Note manuale pe conturile de TVA, fără registru"));
        }

        await Send(new ClosePeriod(period.Id, period.RowVersion));
    }

    private async Task Execute(string sql, object args)
    {
        await using var connection = Connection();
        await connection.ExecuteAsync(sql, args);
    }
}
