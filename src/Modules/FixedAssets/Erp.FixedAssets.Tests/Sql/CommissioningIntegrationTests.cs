using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Intakes;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>PIF-ul prin pipeline (02.15 M2.3): generarea din liniile intrarii, comisia, validarea pe regimuri, stornarea pana la prima amortizare, PIF-ul automat.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommissioningIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private int? location;
    private int? employee;

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues,
        FixedAssetsPermissions.CommissioningManage]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private async Task<int> Employee()
    {
        location ??= await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        employee ??= await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        return employee.Value;
    }

    private Task<int> SecondEmployee() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = N'mihai.pop')
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, N'mihai.pop', N'Mihai', N'Pop', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = N'mihai.pop';
        """, new { Database.CompanyId });

    /// <summary>Intrare validata din productie proprie (stivuitor), fara PIF la intrare, cu bucatile date.</summary>
    private async Task<AssetIntakeDto> Intake(int pieces = 1, bool commission = false)
    {
        var emp = await Employee();
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Stivuitor electric", group, null, 60_000m, pieces, LocationId: location, ResponsibleEmployeeId: emp);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport 3/2026", null, null, commission, null, [line], null));
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        return await Send(new GetAssetIntake(done.Id));
    }

    private async Task<SavedCommissioning> Generate(AssetIntakeDto intake, DateOnly date, IReadOnlyList<CommissioningMemberInput>? members = null,
        IReadOnlyList<CommissioningFindingInput>? findings = null) =>
        await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(Contracts.FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))], date,
            "Recepție la montaj", members ?? [new CommissioningMemberInput(await Employee(), true, "Președinte"),
                new CommissioningMemberInput(await SecondEmployee(), false, "Membru")], findings));

    [Fact]
    [Trait("Criteriu", "02.15-M2-A5")]
    public async Task A_commissioning_sets_the_start_month_on_every_book_and_cannot_be_reversed_after_the_first_depreciation()
    {
        Allow();
        var intake = await Intake();
        var asset = intake.Lines.Single();
        Assert.Equal((byte)1, asset.AssetStatus);

        // PIF pe 28.11.2026 → amortizarea incepe pe 01.12.2026 pe BOOK si TAX (conventia livrata: luna urmatoare).
        var draft = await Generate(intake, new DateOnly(2026, 11, 28),
            findings: [new CommissioningFindingInput(asset.AssetId, 2, "Lipsește manualul de utilizare")]);
        var done = await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var pif = await Send(new GetAssetCommissioning(done.Id));

        Assert.Equal((byte)2, pif.Status);
        Assert.StartsWith("PIF", pif.Number, StringComparison.Ordinal);
        Assert.False(pif.IsAutomatic);
        Assert.Equal(2, pif.Members.Count);
        Assert.Equal("Lipsește manualul de utilizare", pif.Lines.Single().Observations);
        Assert.Equal((byte)2, pif.Lines.Single().AssetStatus);
        Assert.Equal(["BOOK", "TAX"], pif.Lines.Single().Books.Select(b => b.BookCode));
        Assert.All(pif.Lines.Single().Books, b => Assert.Equal(new DateOnly(2026, 12, 1), b.DepreciationStart));
        Assert.Equal(new DateTime(2026, 11, 28), await Query<DateTime>("SELECT CommissioningDate FROM fa.Asset WHERE Id = @Id", new { Id = asset.AssetId }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixPusInFunctiune' AND Payload LIKE @Id",
            new { Id = $"%\"assetCommissioningId\":{done.Id},%" }));

        // Amortizarea lunii decembrie (M3) blocheaza stornarea PIF-ului (65108).
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@AssetId, 'BOOK', '20261201', 'DEPRECIATION', 500, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { asset.AssetId });
        Assert.Equal("FA_COMMISSIONING_LOCKED", await Error(() => Send(new ReverseAssetCommissioning(pif.Id, null, "Greșeală", pif.RowVersion))));
    }

    [Fact]
    public async Task A_reversed_commissioning_frees_the_assets_for_a_new_one()
    {
        Allow();
        var intake = await Intake(pieces: 2);
        var draft = await Generate(intake, new DateOnly(2026, 11, 20));

        // Aceeasi fisa nu intra in doua PIF-uri active (grupul COMMISSION, cate o bucata).
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => Generate(intake, new DateOnly(2026, 11, 21))));

        var done = await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var pif = await Send(new GetAssetCommissioning(done.Id));
        await Send(new ReverseAssetCommissioning(pif.Id, new DateOnly(2026, 11, 25), "Data PIF greșită", pif.RowVersion));

        var reversed = await Send(new GetAssetCommissioning(pif.Id));
        Assert.Equal((byte)3, reversed.Status);
        Assert.All(reversed.Lines, l => Assert.Equal((byte)1, l.AssetStatus));
        Assert.All(reversed.Lines.SelectMany(l => l.Books), b => Assert.Null(b.DepreciationStart));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.Asset AS a JOIN fa.AssetIntakeLine AS l ON l.AssetId = a.Id WHERE l.AssetIntakeId = @Id AND a.CommissioningDate IS NOT NULL",
            new { intake.Id }));

        // Fisele redevin disponibile: PIF nou cu data corecta.
        var again = await Generate(intake, new DateOnly(2026, 11, 30));
        await Send(new ValidateAssetCommissioning(again.Id, again.RowVersion));
        Assert.All((await Send(new GetAssetCommissioning(again.Id))).Lines.SelectMany(l => l.Books),
            b => Assert.Equal(new DateOnly(2026, 12, 1), b.DepreciationStart));
    }

    [Fact]
    public async Task The_rules_refuse_an_incomplete_or_inconsistent_commissioning()
    {
        Allow();
        var intake = await Intake();

        // Fara presedinte nu se valideaza procesul-verbal.
        var noChairman = await Generate(intake, new DateOnly(2026, 11, 20), members: [new CommissioningMemberInput(await Employee(), false)]);
        Assert.Equal(CommissioningErrorCodes.Invalid, await Error(() => Send(new ValidateAssetCommissioning(noChairman.Id, noChairman.RowVersion))));

        // Anularea ciornei elibereaza fisa; data PIF inaintea intrarii e refuzata (65117).
        await Send(new CancelAssetCommissioning(noChairman.Id, noChairman.RowVersion));
        Assert.Equal((byte)4, (await Send(new GetAssetCommissioning(noChairman.Id))).Status);
        Assert.Equal(CommissioningErrorCodes.Invalid, await Error(() => Generate(intake, new DateOnly(2026, 11, 9))));

        // Fara dreptul Commissioning.Manage nu se genereaza PIF-ul.
        Permissions.Remove(FixedAssetsPermissions.CommissioningManage);
        await Assert.ThrowsAnyAsync<ErpException>(() => Generate(intake, new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public async Task The_commissioning_at_intake_is_a_validated_automatic_document_reversed_with_the_intake()
    {
        Allow();
        var intake = await Intake(pieces: 2, commission: true);
        Assert.All(intake.Lines, l => Assert.Equal((byte)2, l.AssetStatus));

        var list = await Send(new GetAssetCommissionings());
        var auto = await Send(new GetAssetCommissioning(list.Single(c => c.IsAutomatic && c.AssetCount == 2 && c.Status == 2).Id));
        Assert.Equal(Day, auto.CommissioningDate);
        Assert.Empty(auto.Members);
        Assert.Equal(intake.Lines.Select(l => l.AssetId).Order(), auto.Lines.Select(l => l.AssetId).Order());

        // Fisele sunt deja puse in functiune: nu mai intra intr-un PIF (disponibilul pe COMMISSION e consumat).
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => Generate(intake, new DateOnly(2026, 11, 20))));

        // Stornarea intrarii storneaza si PIF-ul ei automat.
        await Send(new ReverseAssetIntake(intake.Id, new DateOnly(2026, 11, 15), "Aport anulat", intake.RowVersion));
        Assert.Equal((byte)3, (await Send(new GetAssetCommissioning(auto.Id))).Status);
    }
    [Fact]
    [Trait("Criteriu", "02.15-M1-A5")]
    public async Task The_super_accelerated_tax_profile_needs_a_new_asset_of_subgroup_2_1_or_2_4_commissioned_in_2026()
    {
        // Codul fiscal art. 28 alin. (8^1) (OUG 8/2026): primul an pana la 65 %, active noi din subgrupele 2.1 / 2.4, puse in functiune in 2026.
        Allow();
        var emp = await Employee();
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var super = await Query<int>("SELECT Id FROM fa.DepreciationProfile WHERE Code = 'SACC-RO'");
        var linear = await Query<int>("SELECT Id FROM fa.DepreciationProfile WHERE Code = 'LIN'");
        var (machineClass, months) = await Query<(int, short)>("""
            SELECT TOP (1) Id, CAST(MinLifeYears * 12 AS smallint) FROM fa.AssetClassification
            WHERE Code LIKE '2.1.%' AND IsSelectable = 1 AND ValidTo IS NULL AND MinLifeYears = ROUND(MinLifeYears, 0) ORDER BY Code
            """);
        // Fara clasa pe linie se aplica clasa grupei: durata din intervalul ei, ca refuzul sa vina din metoda, nu din durata.
        var groupMonths = await Query<short>("""
            SELECT CAST(CEILING(c.MinLifeYears) * 12 AS smallint) FROM fa.AssetGroup AS g JOIN fa.AssetClassification AS c ON c.Id = g.DefaultClassificationId
            WHERE g.Id = @Group
            """, new { Group = group });
        AssetIntakeLineInput Line(int? classification)
        {
            var life = classification is null ? groupMonths : months;
            return new("Strung CNC", group, classification, 90_000m, LocationId: location, ResponsibleEmployeeId: emp,
                Books: [new AssetIntakeBookInput("BOOK", linear, life), new AssetIntakeBookInput("TAX", super, life)]);
        }
        async Task<AssetIntakeDto> Validated(int? classification)
        {
            var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport 4/2026", null, null, false, null,
                [Line(classification)], null));
            var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
            return await Send(new GetAssetIntake(done.Id));
        }

        // Clasa grupei (2.2.10, aparate de masura) nu e in subgrupele 2.1 / 2.4: profilul e refuzat la validarea intrarii.
        Assert.Equal("FA_TAX_METHOD_NOT_ALLOWED", await Error(() => Validated(null)));

        // Strung din subgrupa 2.1, PIF in 2026: acceptat.
        var intake = await Validated(machineClass);
        var draft = await Generate(intake, new DateOnly(2026, 11, 28));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));

        // Acelasi profil cu PIF in 2027 e refuzat la validarea PIF-ului (65004).
        var later = await Validated(machineClass);
        var next = await Generate(later, new DateOnly(2026, 11, 29));
        Assert.Equal(65004, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Execute("""
            UPDATE fa.AssetCommissioning SET CommissioningDate = '20270105' WHERE Id = @Id;
            DECLARE @Rv binary(8) = (SELECT RowVersion FROM fa.AssetCommissioning WHERE Id = @Id);
            BEGIN TRANSACTION;
            EXEC fa.usp_AssetCommissioning_Validate @CompanyId = @CompanyId, @UserId = 1, @Id = @Id, @RowVersion = @Rv, @Number = N'PIF-TEST';
            ROLLBACK;
            """, new { next.Id, Database.CompanyId }))).Number);
    }
}
