using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Intrarea fara sursa prin pipeline (02.15 M2.2): ciorna, validarea cu regulile, jurnalul, PIF-ul la intrare, nota si stornarea.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.15-M2-A10")]
public sealed class IntakeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private int? location;
    private int? employee;


    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private void AllowIntakes() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetViewValues]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    private async Task<(int Location, int Employee)> Place()
    {
        location ??= await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        employee ??= await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        return (location.Value, employee.Value);
    }

    private async Task<SaveAssetIntake> Draft(string transaction, decimal value, int pieces = 1, string group = "MASUR", bool commission = false,
        Func<AssetIntakeLineInput, AssetIntakeLineInput>? change = null)
    {
        var (loc, emp) = await Place();
        var line = new AssetIntakeLineInput("Stand de probă hidraulic", await Group(group), null, value, pieces, LocationId: loc, ResponsibleEmployeeId: emp);
        return new SaveAssetIntake(null, await Transaction(transaction), Day, null, null, "PV 12/2026", null, null, commission, null,
            [change is null ? line : change(line)], null);
    }

    private async Task<(long Id, AssetIntakeDto Intake)> Validated(SaveAssetIntake draft)
    {
        var saved = await Send(draft);
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        return (done.Id, await Send(new GetAssetIntake(done.Id)));
    }

    /// <summary>Trimite la contare evenimentele intrarii, ca procesatorul outbox-ului (consumatorul PostFixedAssetEvents).</summary>
    private async Task PostEvents(long intakeId)
    {
        var rows = await QueryList<(string Type, string Payload)>(
            "SELECT EventType, Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFix%' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetIntakeId\":{intakeId},%" });
        foreach (var (type, payload) in rows)
        {
            await InTransaction(sp => type.EndsWith(nameof(MijlocFixAnulat), StringComparison.Ordinal)
                ? ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<MijlocFixAnulat>(payload, Json)!, Ct)
                : ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<MijlocFixIntrat>(payload, Json)!, Ct));
        }

        // Contarea nu ramane in coada (motivul apare in mesaj daca ramane).
        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetIntake' AND SourceDocumentId = @Id
            """, new { Id = intakeId }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long intakeId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetIntake' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = intakeId });

    [Fact]
    [Trait("Criteriu", "02.15-M2-A9")]
    public async Task An_own_production_intake_creates_numbered_assets_with_books_ledger_placement_and_the_note()
    {
        AllowIntakes();
        // Contul 722 cere centrul de cost (CopyDimensions 4 il copiaza de pe fisa).
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-PRD')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-PRD', N'Atelier', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-PRD';
            """, new { Database.CompanyId });
        var (id, intake) = await Validated(await Draft("MFI-PRD", 20_000.01m, pieces: 2, commission: true, change: l => l with { CostCenterId = costCenter }));

        Assert.Equal((byte)2, intake.Status);
        Assert.StartsWith("MFI", intake.Number, StringComparison.Ordinal);
        // Restul impartirii merge pe prima bucata (RegisterRules.SplitValue).
        Assert.Equal(["10000.01", "10000.00"], intake.Lines.Select(l => l.IntakeValue));
        Assert.All(intake.Lines, l =>
        {
            Assert.Matches(@"^MF \d{6}$", l.InventoryNumber!);
            Assert.Equal((byte)2, l.AssetStatus);
            Assert.Equal(["BOOK", "TAX"], l.Books.Select(b => b.BookCode));
            // PIF pe 10.11.2026: amortizarea incepe pe 01.12.2026 pe ambele regimuri.
            Assert.All(l.Books, b => Assert.Equal(new DateOnly(2026, 12, 1), b.DepreciationStart));
        });

        var values = await QueryList<(string Book, decimal Gross)>("""
            SELECT v.BookCode, SUM(v.GrossValue) FROM fa.vw_AssetBookBalance AS v WITH (NOEXPAND)
            JOIN fa.AssetIntakeLine AS l ON l.AssetId = v.AssetId WHERE l.AssetIntakeId = @Id GROUP BY v.BookCode ORDER BY v.BookCode
            """, new { Id = id });
        Assert.Equal([("BOOK", 20_000.01m), ("TAX", 20_000.01m)], values);
        Assert.Equal(2, await Query<int>("""
            SELECT COUNT(*) FROM fa.AssetPlacement AS p JOIN fa.AssetIntakeLine AS l ON l.AssetId = p.AssetId
            WHERE l.AssetIntakeId = @Id AND p.ValidTo IS NULL AND p.LocationId IS NOT NULL AND p.ValidFrom = '20261110'
            """, new { Id = id }));

        await PostEvents(id);
        Assert.Equal([("2132", 20_000.01m, 0m), ("722", 0m, 20_000.01m)], await Entries(id));
    }

    [Fact]
    public async Task A_finance_lease_marks_the_assets_and_is_posted_against_the_lease_liability()
    {
        AllowIntakes();
        var (id, intake) = await Validated(await Draft("MFI-LSG", 86_500m));

        Assert.Equal((byte)1, intake.Lines.Single().AssetStatus);
        Assert.Null(intake.Lines.Single().Books[0].DepreciationStart);
        Assert.True(await Query<bool>("SELECT IsLeased FROM fa.Asset WHERE Id = @Id", new { Id = intake.Lines.Single().AssetId }));
        await PostEvents(id);
        Assert.Equal([("167", 0m, 86_500m), ("2132", 86_500m, 0m)], await Entries(id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A10")]
    public async Task A_reversed_intake_cancels_the_assets_keeps_their_numbers_and_reverses_the_note()
    {
        AllowIntakes();
        var (id, intake) = await Validated(await Draft("MFI-DON", 12_000m));
        var asset = intake.Lines.Single();
        var current = await Send(new GetAssetIntake(id));

        await Send(new ReverseAssetIntake(id, new DateOnly(2026, 11, 20), "Donația a fost refuzată", current.RowVersion));

        var reversed = await Send(new GetAssetIntake(id));
        Assert.Equal((byte)3, reversed.Status);
        Assert.Equal((byte)9, reversed.Lines.Single().AssetStatus);
        Assert.Equal(asset.InventoryNumber, reversed.Lines.Single().InventoryNumber);
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(GrossValue) FROM fa.vw_AssetBookBalance WITH (NOEXPAND) WHERE AssetId = @Id",
            new { Id = asset.AssetId }));
        Assert.Equal(new DateTime(2026, 11, 20), await Query<DateTime>("SELECT ValidTo FROM fa.AssetPlacement WHERE AssetId = @Id", new { Id = asset.AssetId }));

        // Numarul fisei stornate nu se mai aloca (M1 3.8).
        var (_, next) = await Validated(await Draft("MFI-DON", 12_000m));
        Assert.True(string.CompareOrdinal(next.Lines.Single().InventoryNumber, asset.InventoryNumber) > 0);

        await PostEvents(id);
        Assert.Equal([("2132", 0m), ("4753", 0m)], (await Entries(id)).Select(e => (e.Account, e.Debit - e.Credit)).ToList());
        Assert.Equal("FA_INTAKE_STATUS", await Error(() => Send(new ReverseAssetIntake(id, null, "a doua oară", reversed.RowVersion))));
    }

    [Fact]
    public async Task An_intake_with_later_documents_cannot_be_reversed()
    {
        AllowIntakes();
        var (id, intake) = await Validated(await Draft("MFI-APT", 30_000m, commission: true));
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@AssetId, 'BOOK', '20261201', 'DEPRECIATION', 250, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { intake.Lines.Single().AssetId });

        Assert.Equal("FA_LATER_DOCUMENT_EXISTS", await Error(() => Send(new ReverseAssetIntake(id, null, "Greșeală", intake.RowVersion))));
    }

    [Fact]
    public async Task The_rules_with_data_refuse_the_validation()
    {
        AllowIntakes();
        async Task<string> Refused(SaveAssetIntake draft)
        {
            var saved = await Send(draft);
            return await Error(() => Send(new ValidateAssetIntake(saved.Id, saved.RowVersion)));
        }

        // Sub pragul de 5.000 lei cu politica 1: obiect de inventar (65007). Pragul livrat incepe la activarea modulului; documentul e anterior.
        await Execute("""
            IF NOT EXISTS (SELECT 1 FROM fa.AssetThreshold WHERE CompanyId = @CompanyId AND ValidFrom = '20260101')
                INSERT INTO fa.AssetThreshold (CompanyId, ValidFrom, Amount, LegalReference, CreatedBy) VALUES (@CompanyId, '20260101', 5000, N'Test', 1);
            """, new { Database.CompanyId });
        var below = await Send(await Draft("MFI-PRD", 4_990m));
        var belowError = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetIntake(below.Id, below.RowVersion)));
        Assert.Equal("FA_BELOW_THRESHOLD", belowError.Code);
        // Sumele din mesaj in formatul romanesc, oricare ar fi cultura serverului.
        Assert.Contains("4.990,00 lei", belowError.Message, StringComparison.Ordinal);
        Assert.Contains("5.000,00 lei", belowError.Message, StringComparison.Ordinal);
        // Grupa cere locul si responsabilul (65102).
        Assert.Equal("FA_PLACEMENT_REQUIRED", await Refused(await Draft("MFI-PRD", 9_000m, change: l => l with { LocationId = null })));
        // 2.2.10 are 8–12 ani: 600 de luni pe TAX nu se accepta (65001).
        var group = await Send(new Application.Configuration.GetAssetGroup(await Group("MASUR")));
        var lin = group.Books.Single(b => b.BookCode == "BOOK").DepreciationProfileId;
        Assert.Equal("FA_TAX_LIFE_OUT_OF_RANGE", await Refused(await Draft("MFI-PRD", 9_000m, change: l => l with
        {
            Books = [new AssetIntakeBookInput("BOOK", lin, 120), new AssetIntakeBookInput("TAX", lin, 600)],
        })));
        // Amortizarea preluata nu depaseste valoarea (65111).
        Assert.Equal("FA_PRIOR_DEPRECIATION_INVALID", await Refused(await Draft("MFI-PRD", 9_000m, change: l => l with
        {
            Books = [new AssetIntakeBookInput("BOOK", lin, 120, PriorDepreciationMonths: 12, PriorAccumulatedDepreciation: 9_500m),
                new AssetIntakeBookInput("TAX", lin, 120)],
        })));
    }

    [Fact]
    public async Task Transactions_with_a_source_and_drafts_are_handled_apart()
    {
        AllowIntakes();
        Assert.Equal(IntakeErrorCodes.TransactionNotSupported, await Error(async () => await Send(await Draft("MFI-FF", 9_000m))));

        var saved = await Send(await Draft("MFI-PRD", 9_000m, pieces: 3));
        var assets = await QueryList<long>("SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id", new { saved.Id });
        Assert.Equal(3, assets.Count);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.Asset WHERE Id IN @Ids AND (Status <> 0 OR InventoryNumber IS NOT NULL)",
            new { Ids = assets.ToArray() }));

        await Send(new CancelAssetIntake(saved.Id, saved.RowVersion));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.Asset WHERE Id IN @Ids", new { Ids = assets.ToArray() }));
        Assert.Equal((byte)4, (await Send(new GetAssetIntake(saved.Id))).Status);
    }

    [Fact]
    public async Task A_manual_draft_is_resaved_with_edited_books_and_its_component_like_the_screen()
    {
        AllowIntakes();
        // Ecranul (M2.7d): linia principala (o bucata), componenta ei si o linie de 2 bucati, desfacuta in doua fise.
        var draft = await Draft("MFI-PRD", 9_000m);
        var component = draft.Lines[0] with { Name = "Pompă de rezervă", IntakeValue = 1_000m, ParentLineNumber = 1 };
        var saved = await Send(draft with { Lines = [draft.Lines[0], component, draft.Lines[0] with { Name = "Banc de lucru", Pieces = 2 }] });
        var intake = await Send(new GetAssetIntake(saved.Id));
        Assert.Equal(4, intake.Lines.Count);
        Assert.Equal((short)1, intake.Lines.Single(l => l.Name == "Pompă de rezervă").ParentLineNumber);

        // Resalvarea trimite fisele cate una, cu componenta pe numarul liniei salvate si regimurile editate (durata fiscala in intervalul clasei).
        var lines = intake.Lines.Select(l => new AssetIntakeLineInput(l.Name, l.AssetGroupId, l.ClassificationId, FaAmounts.Parse(l.IntakeValue), 1, FaAmounts.Parse(l.NonDeductibleVat),
            FaAmounts.Parse(l.AdditionalCost), l.ItemId, l.ItemVariantId, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.SerialNumber, l.ManufactureYear,
            l.WarrantyUntil, l.ParentLineNumber, l.SupplierPartnerId, l.Notes,
            [.. l.Books.Select(b => new AssetIntakeBookInput(b.BookCode, b.DepreciationProfileId, l.LineNumber == 1 && b.BookCode == "TAX" ? (short)108 : b.UsefulLifeMonths,
                b.LifeReasonId, b.PriorDepreciationMonths, FaAmounts.Parse(b.PriorAccumulatedDepreciation), FaAmounts.Parse(b.SalvageValue),
                b.UnitsTotal is null ? null : FaAmounts.Parse(b.UnitsTotal)))])).ToList();
        var resaved = await Send(draft with { Id = saved.Id, RowVersion = saved.RowVersion, Lines = lines });
        var after = await Send(new GetAssetIntake(resaved.Id));
        Assert.Equal(4, after.Lines.Count);
        Assert.Equal((short)108, after.Lines.Single(l => l.LineNumber == 1).Books.Single(b => b.BookCode == "TAX").UsefulLifeMonths);
        Assert.Equal((short)1, after.Lines.Single(l => l.Name == "Pompă de rezervă").ParentLineNumber);
        Assert.Equal(intake.Lines.Single(l => l.LineNumber == 3).Books.Single(b => b.BookCode == "TAX").UsefulLifeMonths,
            after.Lines.Single(l => l.LineNumber == 3).Books.Single(b => b.BookCode == "TAX").UsefulLifeMonths);
    }
}
