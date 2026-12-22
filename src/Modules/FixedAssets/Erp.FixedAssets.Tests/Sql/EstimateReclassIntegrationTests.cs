using System.Globalization;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Schimbarea estimarilor si reclasificarea prin pipeline (02.15 M4 3.2, 4.9; pasul M4.6): MVM-DNU schimba durata, valoarea reziduala si metoda pe un
/// regim (planul se reface din luna efectului, fara nota), pe TAX numai durata in intervalul clasei (65440); MVM-RCL muta fisa in alta grupa cu
/// RECLASS_OUT/RECLASS_IN si nota intre conturile grupelor, refuza aceeasi grupa (65450); stornarea reface estimarile si grupa, iar o operatie fara
/// sume validata dupa alt document il blocheaza la stornare (65490).
/// </summary>
[Trait("Category", "Integration")]
public sealed class EstimateReclassIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ValueChangeValidate, FixedAssetsPermissions.OperationReverse,
        FixedAssetsPermissions.DepreciationView]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    /// <summary>Un bun pus in functiune pe 20.11.2026 (amortizarea incepe in decembrie), optional cu amortizarea cumulata pe BOOK in noiembrie.</summary>
    private async Task<long> Asset(string name, string group, decimal value, decimal depreciated = 0m)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-EST')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'BV-EST', N'Atelier Brașov', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-EST';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ATL-BV')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-ATL-BV', N'Atelier Brașov', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ATL-BV';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, await Group(group), null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(),
            CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        if (depreciated != 0m)
        {
            await Execute("""
                INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
                VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, 1, 'FixedAssets.DepreciationRun', 1, 1)
                """, new { Id = assetId, Depreciated = depreciated });
        }

        return assetId;
    }

    private async Task<AssetValueChangeDto> Validated(string transaction, AssetValueChangeLineInput line)
    {
        var saved = await Send(new CreateAssetValueChange(await Transaction(transaction), new DateOnly(2026, 11, 30), null, null, null, null, [line]));
        var draft = await Send(new GetAssetValueChange(saved.Id));
        await Send(new ValidateAssetValueChange(draft.Id, draft.RowVersion));
        return await Send(new GetAssetValueChange(draft.Id));
    }

    private Task<(short Life, decimal Salvage)> Book(long assetId, string book) => Query<(short, decimal)>(
        "SELECT UsefulLifeMonths, SalvageValue FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = @Book", new { Id = assetId, Book = book });

    private async Task<(int Months, decimal Total)> Plan(long assetId, string book)
    {
        var rows = (await Send(new GetAssetDepreciationPlan(assetId))).Rows.Where(r => r.BookCode == book && r.PeriodMonth >= December).ToList();
        return (rows.Count(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture) > 0m), rows.Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-4.9")]
    public async Task The_estimate_changes_life_and_salvage_on_one_book_and_the_tax_life_stays_in_the_class_range()
    {
        Allow();
        var gauge = await Asset("Stand de calibrare", "MASUR", 24_000m);
        var taxBefore = await Book(gauge, "TAX");

        // Pe TAX nu se schimba metoda (65406), iar durata totala de 60 de luni e sub minimul clasei 2.2.10 (8 ani, 65440).
        var profile = await Query<int>("SELECT DepreciationProfileId FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = 'TAX'", new { Id = gauge });
        Assert.Equal(OperationErrorCodes.Invalid, await Error(async () => await Send(new CreateAssetValueChange(await Transaction("MVM-DNU"),
            new DateOnly(2026, 11, 30), null, null, null, null, [new AssetValueChangeLineInput(gauge, BookCode: "TAX", NewDepreciationProfileId: profile)]))));
        Assert.Equal("FA_TAX_LIFE_OUT_OF_RANGE", await Error(() => Validated("MVM-DNU",
            new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 60, BookCode: "TAX"))));

        // Pe BOOK: durata ramasa 12 luni si valoarea reziduala 2.400; planul din decembrie imparte 21.600 pe 12 luni, fara nota; TAX ramane.
        var estimate = await Validated("MVM-DNU", new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 12, BookCode: "BOOK", NewSalvageValue: 2_400m));
        Assert.Equal((byte)3, estimate.Status);
        Assert.Equal(((short)12, 2_400m), await Book(gauge, "BOOK"));
        Assert.Equal(taxBefore, await Book(gauge, "TAX"));
        Assert.Equal((12, 21_600m), await Plan(gauge, "BOOK"));
        Assert.Empty(await QueryList<long>("SELECT Id FROM fa.AssetLedger WHERE DocumentType = N'FixedAssets.AssetValueChange' AND DocumentId = @Id",
            new { estimate.Id }));

        // Stornarea reface estimarile vechi si planul.
        await Send(new ReverseAssetValueChange(estimate.Id, new DateOnly(2026, 11, 30), "Estimare greșită", estimate.RowVersion));
        Assert.Equal(0m, (await Book(gauge, "BOOK")).Salvage);
        Assert.Equal(24_000m, (await Plan(gauge, "BOOK")).Total);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-4.9")]
    public async Task The_reclassification_moves_the_balances_between_the_group_accounts_and_the_reversal_brings_the_asset_back()
    {
        Allow();
        var van = await Asset("Autoutilitară atelier", "AUTO", 60_000m, 5_000m);
        var auto = await Group("AUTO");
        var echip = await Group("ECHIP");

        // Aceeasi grupa: refuzata (65450).
        Assert.Equal("FA_RECLASS_SAME_GROUP", await Error(async () => await Send(new CreateAssetValueChange(await Transaction("MVM-RCL"),
            new DateOnly(2026, 11, 30), null, null, null, null, [new AssetValueChangeLineInput(van, NewAssetGroupId: auto, ReclassCause: 1)]))));

        // AUTO (2133) -> ECHIP (2131): RECLASS_OUT/IN cu soldurile, fisa in grupa noua, nota „2131 = 2133” si amortizarea „2813 = 2813”.
        var reclass = await Validated("MVM-RCL", new AssetValueChangeLineInput(van, NewAssetGroupId: echip, ReclassCause: 1));
        Assert.Equal(echip, await Query<int>("SELECT AssetGroupId FROM fa.Asset WHERE Id = @Id", new { Id = van }));
        Assert.Equal(auto, reclass.Lines.Single().OldAssetGroupId);
        Assert.Equal([("RECLASS_IN", 60_000m, 5_000m), ("RECLASS_OUT", -60_000m, -5_000m)], await QueryList<(string, decimal, decimal)>("""
            SELECT MovementType, SUM(GrossDelta), SUM(DepreciationDelta) FROM fa.AssetLedger
            WHERE DocumentType = N'FixedAssets.AssetValueChange' AND DocumentId = @Id AND BookCode = 'BOOK' GROUP BY MovementType ORDER BY MovementType
            """, new { reclass.Id }));

        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixModificat' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetValueChangeId\":{reclass.Id},%" });
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixModificat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetValueChange' AND SourceDocumentId = @Id
            """, new { reclass.Id }));
        var entries = await QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetValueChange' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { reclass.Id });
        Assert.Contains(entries, e => e.Account.StartsWith("2131", StringComparison.Ordinal) && e.Debit == 60_000m);
        Assert.Contains(entries, e => e.Account.StartsWith("2133", StringComparison.Ordinal) && e.Credit == 60_000m);

        // O estimare validata dupa reclasificare (fara sume) o blocheaza la stornare (65490); dupa stornarea estimarii, reclasificarea se storneaza.
        var estimate = await Validated("MVM-DNU", new AssetValueChangeLineInput(van, RemainingLifeMonths: 36, BookCode: "BOOK"));
        Assert.Equal("FA_REVERSE_BLOCKED", await Error(() => Send(new ReverseAssetValueChange(reclass.Id, new DateOnly(2026, 11, 30), "Greșeală",
            reclass.RowVersion))));
        await Send(new ReverseAssetValueChange(estimate.Id, new DateOnly(2026, 11, 30), "Greșeală", estimate.RowVersion));
        await Send(new ReverseAssetValueChange(reclass.Id, new DateOnly(2026, 11, 30), "Greșeală", reclass.RowVersion));
        Assert.Equal(auto, await Query<int>("SELECT AssetGroupId FROM fa.Asset WHERE Id = @Id", new { Id = van }));

        // Registrele pe grupe (fa.tvf_AssetLedgerGroup, M7.4) urmaresc stornarea: tot soldul ramane in AUTO, ECHIP nu are nimic.
        Assert.Equal([(auto, 60_000m, 5_000m)], await QueryList<(int, decimal, decimal)>("""
            SELECT AssetGroupId, SUM(GrossDelta), SUM(DepreciationDelta) FROM fa.tvf_AssetLedgerGroup(@CompanyId, 'BOOK', '20261201')
            WHERE AssetId = @Id GROUP BY AssetGroupId HAVING SUM(GrossDelta) <> 0 OR SUM(DepreciationDelta) <> 0
            """, new { Database.CompanyId, Id = van }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-4.9")]
    public async Task The_classification_correction_puts_the_tax_life_in_the_class_range_and_shows_the_prior_years_difference()
    {
        // Raspunsul 9 al expertului contabil: la reclasificare durata fiscala ramane (cauza 1, fara durata noua); la corectarea incadrarii (cauza 2)
        // durata totala trebuie sa fie in intervalul clasei (2.2.10: 8-12 ani), iar diferenta fiscala a anilor anteriori apare pe linie.
        Allow();
        var gauge = await Asset("Stand de calibrare (corectare)", "MASUR", 24_000m);
        var echip = await Group("ECHIP");
        var taxBefore = await Book(gauge, "TAX");
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'TAX', '20251201', 'DEPRECIATION', 2000, 12, 'FixedAssets.DepreciationRun', 3, 1)
            """, new { Id = gauge });

        Assert.Equal(OperationErrorCodes.Invalid, await Error(async () => await Send(new CreateAssetValueChange(await Transaction("MVM-RCL"),
            new DateOnly(2026, 11, 30), null, null, null, null, [new AssetValueChangeLineInput(gauge, NewAssetGroupId: echip)]))));
        Assert.Equal(OperationErrorCodes.Invalid, await Error(async () => await Send(new CreateAssetValueChange(await Transaction("MVM-RCL"),
            new DateOnly(2026, 11, 30), null, null, null, null,
            [new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 100, NewAssetGroupId: echip, ReclassCause: 1)]))));

        // 12 luni amortizate + 11 luni pana in decembrie + 30 ramase = 53 de luni, sub minimul de 96 (65440).
        Assert.Equal("FA_TAX_LIFE_OUT_OF_RANGE", await Error(() => Validated("MVM-RCL",
            new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 30, NewAssetGroupId: echip, ReclassCause: 2))));

        // 12 + 11 + 100 = 123 de luni; diferenta anilor anteriori = 24.000 × 12 / 123 - 2.000 = 341,46. Stornarea reface durata.
        var fix = await Validated("MVM-RCL", new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 100, NewAssetGroupId: echip, ReclassCause: 2));
        Assert.Equal((byte)2, fix.Lines.Single().ReclassCause);
        Assert.Equal("341.46", fix.Lines.Single().TaxPriorYearsDifference);
        Assert.Equal((short)123, (await Book(gauge, "TAX")).Life);
        await Send(new ReverseAssetValueChange(fix.Id, new DateOnly(2026, 11, 30), "Greșeală", fix.RowVersion));
        Assert.Equal(taxBefore, await Book(gauge, "TAX"));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-4.9")]
    [Trait("Regula", "NET-14")]
    public async Task The_prior_years_tax_difference_follows_the_rounding_mode_of_the_company()
    {
        // fa.usp_AssetValueChange_Validate, corectarea incadrarii (cauza 2), amortizarea fiscala a anilor anteriori cu durata noua (R112):
        // core.fn_RoundAmount(f.Base * f.PriorMonths / f.NewLife), din care se scade amortizarea realizata atunci.
        // Date: fisa de 24.000,05 (fara valoare reziduala), cu 12 luni si 2.000 amortizate fiscal in 2025; durata ramasa noua 97 de luni, deci durata
        // totala 12 + 11 (ianuarie-noiembrie 2026) + 97 = 120 de luni, in intervalul clasei (96-144). 24.000,05 x 12 / 120 = 2.400,005, jumatate
        // exacta de ban cu cifra dinainte para (0): 2.400,01 pe modul implicit (diferenta 400,01), 2.400,00 pe modul 0 (diferenta 400,00).
        // Tipuri: Base decimal(19,4) x PriorMonths int = decimal(30,4); impartit la NewLife int = decimal(38,12): 288.000,6000 / 120 = 2.400,005,
        // exact, ajunge intreg in @Value decimal(28,10).
        // Doua fise identice, cate un document (validarea schimba starea); ciornele se fac pe modul implicit, amortizarea anului trecut e pusa
        // direct in jurnal, ca la testul vecin.
        Allow();
        var echip = await Group("ECHIP");

        async Task<(long Gauge, AssetValueChangeDto Draft)> Prepared(string name)
        {
            var gauge = await Asset(name, "MASUR", 24_000.05m);
            await Execute("""
                INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
                VALUES (@Id, 'TAX', '20251201', 'DEPRECIATION', 2000, 12, 'FixedAssets.DepreciationRun', 3, 1)
                """, new { Id = gauge });
            // Presupunerea calculului, din baza: baza de amortizare fiscala (brut minus valoarea reziduala).
            Assert.Equal(24_000.05m, await Query<decimal>("""
                SELECT v.GrossValue - b.SalvageValue
                FROM fa.AssetBook AS b JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
                WHERE b.AssetId = @Id AND b.BookCode = 'TAX'
                """, new { Id = gauge }));
            var saved = await Send(new CreateAssetValueChange(await Transaction("MVM-RCL"), new DateOnly(2026, 11, 30), null, null, null, null,
                [new AssetValueChangeLineInput(gauge, RemainingLifeMonths: 97, NewAssetGroupId: echip, ReclassCause: 2)]));
            return (gauge, await Send(new GetAssetValueChange(saved.Id)));
        }

        async Task<(short Life, string? Difference)> Fixed((long Gauge, AssetValueChangeDto Draft) prepared)
        {
            await Send(new ValidateAssetValueChange(prepared.Draft.Id, prepared.Draft.RowVersion));
            var fix = await Send(new GetAssetValueChange(prepared.Draft.Id));
            return ((await Book(prepared.Gauge, "TAX")).Life, fix.Lines.Single().TaxPriorYearsDifference);
        }

        var standard = await Prepared("Stand de calibrare (rotunjire A)");
        var other = await Prepared("Stand de calibrare (rotunjire B)");
        Assert.Equal(((short)120, "400.01"), await Fixed(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal(((short)120, "400.00"), await Fixed(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
