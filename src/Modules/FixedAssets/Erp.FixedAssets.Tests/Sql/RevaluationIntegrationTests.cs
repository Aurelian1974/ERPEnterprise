using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Reevaluarea ocazionala prin pipeline (02.15 M4 3.2, 4.4; pasul M4.4): metoda neta elimina amortizarea (2812 = 212) si duce cresterea in rezerva
/// (212 = 105), pe BOOK si pe TAX (grupa CLAD); planul se reface pe valoarea justa; AML transfera lunar diferenta de amortizare 105 = 1175, iar
/// transferul de pe TAX e rezerva devenita impozabila. O scadere consuma intai rezerva, restul pe 6813; stornarea reface soldurile.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RevaluationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ValueChangeValidate, FixedAssetsPermissions.OperationReverse,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.DepreciationValidate,
        FixedAssetsPermissions.DisposalCreate, FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalApprove]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>O cladire (grupa CLAD, reevaluarea afecteaza si TAX) pusa in functiune pe 20.11.2026, cu amortizarea cumulata pe BOOK si TAX (lunile amortizate inainte, ca la o preluare).</summary>
    private async Task<long> Building(string name, decimal value, decimal depreciated, short months = 1)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'CLAD'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SED')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-SED', N'Sediu Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SED';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ADM')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-ADM', N'Administrativ', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ADM';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, @Months, 'FixedAssets.DepreciationRun', 1, 1),
                   (@Id, 'TAX', '20261101', 'DEPRECIATION', @Depreciated, @Months, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = assetId, Depreciated = depreciated, Months = months });
        return assetId;
    }

    private async Task<AssetValueChangeDto> Revalue(long assetId, decimal fairValue, DateOnly? effective = null)
    {
        var saved = await Send(new CreateAssetValueChange(await Transaction("MVM-REV"), new DateOnly(2026, 11, 30), effective, null, null, null,
            [new AssetValueChangeLineInput(assetId, RecoverableValue: fairValue)]));
        await Send(new AttachValueChangeDocument(saved.Id, "Raport evaluare ANEVAR 42.pdf", "%PDF-1.4 raport"u8.ToArray()));
        var draft = await Send(new GetAssetValueChange(saved.Id));
        await Send(new ValidateAssetValueChange(draft.Id, draft.RowVersion));
        return await Send(new GetAssetValueChange(draft.Id));
    }

    private async Task Post<TEvent>(string eventName, string idField, long id, string sourceType) where TEvent : IntegrationEvent
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE @Type AND Payload LIKE @Id ORDER BY Id",
            new { Type = "%." + eventName, Id = $"%\"{idField}\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            var evt = JsonSerializer.Deserialize<TEvent>(payload, Json)!;
            await InTransaction(sp => evt switch
            {
                MijlocFixModificat m => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(m, Ct),
                AmortizareCalculata a => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(a, Ct),
                _ => throw new InvalidOperationException(eventName),
            });
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = @Type AND SourceDocumentId = @Id
            """, new { Type = sourceType, Id = id }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(string sourceType, long id) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Type = sourceType, Id = id });

    private Task<(decimal Gross, decimal Depreciation, decimal Impairment, decimal Reserve)> Balance(long assetId, string book = "BOOK") =>
        Query<(decimal, decimal, decimal, decimal)>("""
            SELECT ISNULL(SUM(GrossDelta), 0), ISNULL(SUM(DepreciationDelta), 0), ISNULL(SUM(ImpairmentDelta), 0), ISNULL(SUM(ReserveDelta), 0)
            FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = @Book
            """, new { Id = assetId, Book = book });

    /// <summary>
    /// Transferul asteptat pe un regim (metoda liniara, raspunsul 5): cota lunii din planul refacut minus cota planului-umbra la cost istoric, adica
    /// valoarea ramasa la cost istoric (935.416,67 la cladirea din M4-A4) impartita la lunile ramase din planul curent.
    /// </summary>
    private Task<decimal> ExpectedTransfer(long assetId, string book) => Query<decimal>("""
        SELECT s.Amount - ROUND((SELECT SUM(CASE WHEN g.MovementType = 'REVALUATION' THEN 0 ELSE g.GrossDelta - g.DepreciationDelta END)
                                 FROM fa.AssetLedger AS g WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode)
                                / (SELECT COUNT(*) FROM fa.DepreciationSchedule AS r
                                   WHERE r.AssetBookId = b.Id AND r.IsCurrent = 1 AND r.PeriodMonth >= @Month AND r.IsSuspended = 0 AND r.Amount > 0), 2)
        FROM fa.AssetBook AS b
        JOIN fa.DepreciationSchedule AS s ON s.AssetBookId = b.Id AND s.IsCurrent = 1 AND s.PeriodMonth = @Month
        WHERE b.AssetId = @Id AND b.BookCode = @Book
        """, new { Id = assetId, Book = book, Month = December });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public async Task The_net_revaluation_moves_the_increase_to_the_reserve_and_the_monthly_run_transfers_the_surplus()
    {
        Allow();
        var building = await Building("Clădire birouri Cluj", 1_250_000m, 314_583.33m, 121);

        // Fara valoarea justa: refuzata la salvare (65406).
        Assert.Equal(OperationErrorCodes.Invalid, await Error(async () => await Send(new CreateAssetValueChange(await Transaction("MVM-REV"),
            new DateOnly(2026, 11, 30), null, null, null, null, [new AssetValueChangeLineInput(building, 10_000m)]))));

        // Valoarea justa 1.080.000 peste valoarea neta 935.416,67: amortizarea eliminata, cresterea de 144.583,33 in rezerva.
        var revaluation = await Revalue(building, 1_080_000m);
        Assert.Equal((byte)3, revaluation.Status);
        Assert.Equal((1_080_000m, 0m, 0m, 144_583.33m), await Balance(building));
        Assert.Equal((1_080_000m, 0m, 0m, 144_583.33m), await Balance(building, "TAX"));

        await Post<MijlocFixModificat>(nameof(MijlocFixModificat), "assetValueChangeId", revaluation.Id, FixedAssetDocumentTypes.AssetValueChange);
        var entries = await Entries(FixedAssetDocumentTypes.AssetValueChange, revaluation.Id);
        Assert.Contains(entries, e => e.Account.StartsWith("2812", StringComparison.Ordinal) && e.Debit == 314_583.33m);
        Assert.Contains(entries, e => e.Account == "105" && e.Credit == 144_583.33m);
        Assert.DoesNotContain(entries, e => e.Account is "6813" or "7813");

        // Planul din decembrie imparte valoarea justa; AML transfera diferenta fata de cota istorica (105 = 1175), pe BOOK si pe TAX.
        var plan = await Send(new GetAssetDepreciationPlan(building));
        Assert.Equal(1_080_000m, plan.Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth >= December)
            .Sum(r => decimal.Parse(r.Amount!, System.Globalization.CultureInfo.InvariantCulture)));
        var bookTransfer = await ExpectedTransfer(building, "BOOK");
        var taxTransfer = await ExpectedTransfer(building, "TAX");
        Assert.True(bookTransfer > 0m);

        var runId = await Send(new GenerateDepreciationRun(December));
        var run = await Send(new GetDepreciationRun(runId));
        await Send(new ValidateDepreciationRun(runId, run.RowVersion!));
        Assert.Equal(144_583.33m - bookTransfer, (await Balance(building)).Reserve);
        Assert.Equal(144_583.33m - taxTransfer, (await Balance(building, "TAX")).Reserve);

        await Post<AmortizareCalculata>(nameof(AmortizareCalculata), "depreciationRunId", runId, "FixedAssets.DepreciationRun");
        var run105 = await Query<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.DepreciationRun' AND e.SourceDocumentId = @Id AND g.Code = '105'
            """, new { Id = runId });
        Assert.True(run105 >= bookTransfer);
        Assert.Contains(await Entries("FixedAssets.DepreciationRun", runId), e => e.Account == "1175" && e.Credit == run105);

        FiscalDepreciationSummaryDto? summary = null;
        await InTransaction(async sp => summary = await sp.GetRequiredService<IFiscalDepreciationQuery>().GetSummaryAsync(Database.CompanyId, 2026, 12, Ct));
        Assert.True(summary!.RevaluationReserveTaxable >= taxTransfer);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public async Task A_decrease_consumes_the_reserve_first_then_6813_and_the_reversal_restores_the_balances()
    {
        Allow();
        var building = await Building("Hală depozitare Turda", 100_000m, 40_000m);
        var january = new DateOnly(2027, 1, 1);

        // Cresterea la 70.000 pune 10.000 in rezerva; scaderea la 45.000 consuma rezerva si 15.000 pe cheltuiala.
        await Revalue(building, 70_000m, january);
        var decrease = await Revalue(building, 45_000m, january);
        Assert.Equal((45_000m, 0m, 0m, 0m), await Balance(building));

        await Post<MijlocFixModificat>(nameof(MijlocFixModificat), "assetValueChangeId", decrease.Id, FixedAssetDocumentTypes.AssetValueChange);
        var entries = await Entries(FixedAssetDocumentTypes.AssetValueChange, decrease.Id);
        Assert.Contains(entries, e => e.Account == "105" && e.Debit == 10_000m);
        Assert.Contains(entries, e => e.Account == "6813" && e.Debit == 15_000m);
        Assert.Contains(entries, e => e.Account.StartsWith("212", StringComparison.Ordinal) && e.Credit == 25_000m);

        // Stornarea scaderii reface valoarea de 70.000 si rezerva de 10.000.
        await Send(new ReverseAssetValueChange(decrease.Id, new DateOnly(2026, 11, 30), "Raport înlocuit", decrease.RowVersion));
        Assert.Equal((70_000m, 0m, 0m, 10_000m), await Balance(building));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public async Task The_tax_reserve_left_at_a_scrapping_becomes_taxable_in_the_year_of_the_exit()
    {
        // Codul fiscal art. 26 alin. (6): rezerva dedusa prin cheltuiala cu activul scos din gestiune se impoziteaza la iesire (vanzare, transfer in
        // grup, casare); suma intra in RevaluationReserveTaxable (D101 rd. 8). Vanzarea trece prin aceeasi regula, dar cere factura din Vanzari.
        Allow();
        var building = await Building("Depozit vechi Turda", 600_000m, 120_000m, 48);
        await Revalue(building, 540_000m);
        var reserve = (await Balance(building, "TAX")).Reserve;
        Assert.Equal(60_000m, reserve);

        async Task<decimal> Taxable()
        {
            FiscalDepreciationSummaryDto? summary = null;
            await InTransaction(async sp => summary = await sp.GetRequiredService<IFiscalDepreciationQuery>().GetSummaryAsync(Database.CompanyId, 2026, 12, Ct));
            return summary!.RevaluationReserveTaxable;
        }

        var before = await Taxable();
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), new DateOnly(2026, 12, 28), null, null, "Degradat",
            [new AssetDisposalLineInput(building)], [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(draft.Id, true, draft.RowVersion));
        draft = await Send(new GetAssetDisposal(draft.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));

        var left = await Query<decimal>("""
            SELECT k.RevaluationReserve FROM fa.AssetDisposalLine AS l JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = l.Id AND k.BookCode = 'TAX'
            WHERE l.AssetDisposalId = @Id AND l.AssetId = @Asset
            """, new { draft.Id, Asset = building });
        Assert.True(left > 0m);
        Assert.Equal(left, await Taxable() - before);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public async Task The_tax_reserve_left_at_a_simple_contribution_is_taxable_by_default_and_latent_with_the_setting_off()
    {
        // Plan 5.4 (13.12.2026), citirea A: aportul simplu e scadere din gestiune, rezerva TAX ramasa devine impozabila la aport; cu
        // ContributionReserveTaxable = 0 (citirea B) nu intra in RevaluationReserveTaxable.
        Allow();
        var building = await Building("Hală aport Dej", 400_000m, 80_000m, 48);
        await Revalue(building, 360_000m);
        Assert.Equal(40_000m, (await Balance(building, "TAX")).Reserve);

        async Task<decimal> Taxable()
        {
            FiscalDepreciationSummaryDto? summary = null;
            await InTransaction(async sp => summary = await sp.GetRequiredService<IFiscalDepreciationQuery>().GetSummaryAsync(Database.CompanyId, 2026, 12, Ct));
            return summary!.RevaluationReserveTaxable;
        }

        var partner = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Asociat Aport SRL', 1, @Fiscal, 1, 0, 1, N'Str. Exemplu 5', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var before = await Taxable();
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-APT"), new DateOnly(2026, 12, 28), null, partner, null,
            [new AssetDisposalLineInput(building, 350_000m)], null, ContractRef: "Hotărârea AGA 9/2026", InvestmentAccountCode: "261"));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        var left = await Query<decimal>("""
            SELECT k.RevaluationReserve FROM fa.AssetDisposalLine AS l JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = l.Id AND k.BookCode = 'TAX'
            WHERE l.AssetDisposalId = @Id AND l.AssetId = @Asset
            """, new { draft.Id, Asset = building });
        Assert.True(left > 0m);
        Assert.Equal(left, await Taxable() - before);

        await Execute("UPDATE fa.FixedAssetSettings SET ContributionReserveTaxable = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            Assert.Equal(before, await Taxable());
        }
        finally
        {
            await Execute("UPDATE fa.FixedAssetSettings SET ContributionReserveTaxable = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }
}
