using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Diferentele si inchiderea inventarului, pasul M7.3 (02.15 M7 2 regulile 4, 5; 3.3): validarea cere fiecare diferenta rezolvata (65860) si genereaza
/// exact ciornele rezolvarilor (lipsa MF si OB, mutarea MF si OB, deprecierea, casarea, conservarea, plusul de mijloc fix), legate de inventar;
/// inchiderea e refuzata cat un document e ciorna (65861, M7-A3); inventarul fara diferente se inchide si trece verificarea anuala C3.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AssetCountResolutionIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    // Sumele raspunsurilor vin ca text invariant (plan 5.1, E19b).
    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static readonly DateOnly CountDate = new(2026, 12, 10);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee(string no, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, @First, @Last, '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no, First = first, Last = last });

    private Task<int> Location(string code, string name) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "INV-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private async Task<long> Issued(string name, decimal unit, int employee, int location, decimal quantity = 1m)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), new DateOnly(2026, 12, 1), null,
            [new InUseIssueLineInput(1, null, await Item(name), null, quantity, unit, employee, location, null, null)]));
        await Send(new ValidateInUseIssue(saved.Id, saved.RowVersion, "Fără balanță de deschidere în test"));
        return (await Send(new GetInUseIssue(saved.Id))).Records.Single().Id;
    }

    private async Task<long> Asset(string name, decimal value, int employee, int location)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: employee);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(employee, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private void Grant() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.InUseTransfer, FixedAssetsPermissions.InUseWriteOff,
        FixedAssetsPermissions.TransferCreate, FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ConservationManage,
        FixedAssetsPermissions.DisposalCreate, FixedAssetsPermissions.CountView, FixedAssetsPermissions.CountCreate, FixedAssetsPermissions.CountStart,
        FixedAssetsPermissions.CountScan, FixedAssetsPermissions.CountResolve, FixedAssetsPermissions.CountValidate]);

    private static AssetCountScanInput Scan(int location, string? code, decimal? quantity = null, byte? condition = null, string? description = null,
        int minute = 0) => new(Guid.NewGuid(), location, code, quantity, condition, description, new DateTime(2026, 12, 10, 8, minute, 0, DateTimeKind.Utc));

    private async Task<SavedAssetCount> Started(int employee, IReadOnlyList<int> locations)
    {
        var draft = await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, true, false,
            "Decizia 24/2026", null, locations, [], [new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(employee, true)], [])],
            null));
        await Send(new StartAssetCount(draft.Id, draft.RowVersion));
        return draft;
    }

    private async Task<CloseCheckResult> Check()
    {
        CloseCheckResult? result = null;
        await InTransaction(async sp => result = await sp.GetServices<IPeriodCloseCheck>().Single(c => c.Code == "FA_ANNUAL_COUNT")
            .RunAsync(Database.CompanyId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), Ct));
        return result!;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public async Task Validation_generates_exactly_the_drafts_of_the_resolutions_and_closing_waits_for_them()
    {
        Grant();
        var admin = await Admin();
        var room = await Location("REZ-SALA", "Sala de ședințe Arad");
        var office = await Location("REZ-BIR", "Birou Arad");
        var projector = await Asset("Videoproiector Epson EB-L630U", 4_100m, admin, room);
        var laptop = await Asset("Laptop Dell Latitude 5550", 6_200m, admin, office);
        var packer = await Asset("Linie de ambalare Ulma FR400", 9_800m, admin, room);
        var press = await Asset("Presă hidraulică veche", 2_400m, admin, room);
        var spare = await Asset("Compresor de rezervă", 3_100m, admin, room);
        var headset = await Issued("Căști Jabra Evolve2 65", 320m, admin, room);
        var chairs = await Issued("Scaun vizitator", 120m, admin, room, 12m);
        var scale = await Issued("Cântar platformă 300 kg", 1_680m, admin, office);
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });

        var draft = await Started(admin, [room, office]);
        var lines = await Send(new GetAssetCountLines(draft.Id));
        string Label(Func<AssetCountLineDto, bool> pick) => lines.Single(pick).LabelCode;
        await Send(new RecordAssetCountScans(draft.Id, [
            Scan(room, Label(l => l.AssetId == laptop), minute: 1),
            Scan(room, Label(l => l.AssetId == packer), condition: 3, minute: 2),
            Scan(room, Label(l => l.AssetId == press), condition: 3, minute: 3),
            Scan(room, Label(l => l.AssetId == spare), condition: 4, minute: 4),
            Scan(room, Label(l => l.InUseRecordId == chairs), quantity: 10m, minute: 5),
            Scan(room, Label(l => l.InUseRecordId == scale), minute: 6),
            Scan(room, null, description: "Monitor Dell P2219H fără etichetă", minute: 7),
            Scan(room, "MF 999118", minute: 8),
            Scan(office, Label(l => l.AssetId == laptop), minute: 0),
        ]));

        var differences = await Send(new GetAssetCountDifferences(draft.Id));
        AssetCountDifferenceDto Diff(byte kind, Func<AssetCountDifferenceDto, bool> pick) => differences.Single(d => d.DifferenceKind == kind && pick(d));
        Assert.Equal(10, differences.Count);

        var rowVersion = (await Send(new GetAssetCount(draft.Id))).RowVersion;
        Assert.Equal("FA_COUNT_UNRESOLVED_DIFFERENCES",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetCount(draft.Id, rowVersion)))).Code);

        AssetCountResolutionInput For(AssetCountDifferenceDto d, byte kind, int? employee = null, decimal? amount = null, decimal? fair = null,
            int? groupId = null, string? reason = null) => new(d.AssetCountLineId, d.AssetCountScanId, d.DifferenceKind, kind, employee, amount, fair, groupId, reason);
        var missingProjector = Diff(AssetCountDifferenceKinds.Missing, d => d.AssetId == projector);
        // Rezolvarea nepermisa pentru felul diferentei: refuzata (65854).
        Assert.Equal("FA_COUNT_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAssetCountResolutions(draft.Id, [For(missingProjector, AssetCountResolutionKinds.Move)])))).Code);

        // Deprecierea fara valoarea de inventar stabilita de comisie: refuzata (65854).
        Assert.Equal("FA_COUNT_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveAssetCountResolutions(draft.Id,
            [For(Diff(AssetCountDifferenceKinds.Condition, d => d.AssetId == packer), AssetCountResolutionKinds.Impairment)])))).Code);
        // Plusul de mijloc fix sub pragul de 5.000 lei, pe o grupa fara bunuri sub prag: refuzat la rezolvare (intrarea nu s-ar putea valida).
        Assert.Equal("FA_COUNT_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveAssetCountResolutions(draft.Id,
            [For(Diff(AssetCountDifferenceKinds.Extra, d => d.LabelCode is null), AssetCountResolutionKinds.Surplus, fair: 600m, groupId: group)])))).Code);
        var packerBook = D(lines.Single(l => l.AssetId == packer).BookValue);
        var packerRecoverable = Math.Round(packerBook / 2m, 2);
        await Send(new SaveAssetCountResolutions(draft.Id, [
            For(missingProjector, AssetCountResolutionKinds.Charged, admin, 2_100m),
            For(Diff(AssetCountDifferenceKinds.Missing, d => d.InUseRecordId == headset), AssetCountResolutionKinds.Charged, admin, 320m),
            For(Diff(AssetCountDifferenceKinds.Missing, d => d.InUseRecordId == chairs), AssetCountResolutionKinds.NonImputable),
            For(Diff(AssetCountDifferenceKinds.OtherLocation, d => d.InUseRecordId == scale), AssetCountResolutionKinds.Move),
            For(Diff(AssetCountDifferenceKinds.Condition, d => d.AssetId == packer), AssetCountResolutionKinds.Impairment, fair: packerRecoverable),
            For(Diff(AssetCountDifferenceKinds.Condition, d => d.AssetId == press), AssetCountResolutionKinds.Scrap),
            For(Diff(AssetCountDifferenceKinds.Condition, d => d.AssetId == spare), AssetCountResolutionKinds.Conservation),
            For(Diff(AssetCountDifferenceKinds.Extra, d => d.LabelCode is null), AssetCountResolutionKinds.Surplus, fair: 6_000m, groupId: group),
            For(Diff(AssetCountDifferenceKinds.Extra, d => d.LabelCode == "MF 999118"), AssetCountResolutionKinds.ScanError,
                reason: "Etichetă rămasă pe o piesă recuperată"),
        ]));
        // Laptopul a fost scanat ultima data in sala (dupa scanarea din birou): gasit in alt loc, mutat cu bon.
        await Send(new SaveAssetCountResolutions(draft.Id, [For(Diff(AssetCountDifferenceKinds.OtherLocation, d => d.AssetId == laptop),
            AssetCountResolutionKinds.Move)]));

        // Comisia incheie locatiile pe telefon (plan 5.3, punctul 6: validarea le cere incheiate).
        await Send(new FinishAssetCountLocation(draft.Id, room));
        await Send(new FinishAssetCountLocation(draft.Id, office));
        rowVersion = (await Send(new GetAssetCount(draft.Id))).RowVersion;
        // Fara dreptul unui fel de document generat (aici deprecierea), validarea e refuzata inainte de orice ciorna (M7.3, plan 5.1).
        Permissions.Remove(FixedAssetsPermissions.ValueChangeCreate);
        var forbidden = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetCount(draft.Id, rowVersion)));
        Assert.Equal((ErpErrorKind.Forbidden, true), (forbidden.Kind, forbidden.Message.Contains(FixedAssetsPermissions.ValueChangeCreate, StringComparison.Ordinal)));
        Permissions.Add(FixedAssetsPermissions.ValueChangeCreate);
        var validated = await Send(new ValidateAssetCount(draft.Id, rowVersion));
        Assert.Equal(8, validated.Documents.Count);
        Assert.Equal(
            [FixedAssetDocumentTypes.AssetConservation, FixedAssetDocumentTypes.AssetDisposal, FixedAssetDocumentTypes.AssetDisposal,
             FixedAssetDocumentTypes.AssetIntake, FixedAssetDocumentTypes.AssetTransfer, FixedAssetDocumentTypes.AssetValueChange,
             FixedAssetDocumentTypes.InUseTransfer, FixedAssetDocumentTypes.InUseWriteOff],
            validated.Documents.Select(d => d.DocumentType).Order(StringComparer.Ordinal));
        var after = await Send(new GetAssetCountDifferences(draft.Id));
        Assert.All(after.Where(d => d.ResolutionKind is not (AssetCountResolutionKinds.ScanError)), d => Assert.NotNull(d.DocumentId));
        Assert.All(after.Where(d => d.DocumentId is not null), d => Assert.False(d.DocumentValidated));
        // Lipsurile OB (casti imputate, 2 scaune neimputabile) in acelasi OBC-LIP; lipsa videoproiectorului imputata in IMF-LIP.
        Assert.Single(after.Where(d => d.DocumentType == FixedAssetDocumentTypes.InUseWriteOff).Select(d => d.DocumentId).Distinct());
        Assert.Equal("2", after.Single(d => d.InUseRecordId == chairs && d.DifferenceKind == AssetCountDifferenceKinds.Missing).Quantity);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM fa.AssetDisposal AS d JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
            WHERE d.Id IN (SELECT DocumentId FROM fa.AssetCountResolution WHERE AssetCountId = @Id) AND t.Code = N'IMF-LIP' AND d.Status = 1
            """, new { draft.Id }));

        // Plusul monitorului (valoarea justa peste prag): MFI-PLS sursat din inventar, validat cu nota „21x = 4754” (M7.8); soldul de reluat la venituri e plusul.
        var surplusIntake = await Send(new GetAssetIntake(validated.Documents.Single(d => d.DocumentType == FixedAssetDocumentTypes.AssetIntake).DocumentId));
        Assert.Equal("MFI-PLS", surplusIntake.TransactionCode);
        Assert.Equal("6000.00", Assert.Single(surplusIntake.Lines).IntakeValue);
        Assert.Equal(FixedAssetDocumentTypes.AssetCount, surplusIntake.Lines[0].SourceDocumentType);
        // Ciorna generata se completeaza (responsabilul cerut de grupa), apoi se valideaza.
        var found = surplusIntake.Lines[0];
        var completed = await Send(new SaveAssetIntakeDetails(surplusIntake.Id, null, false, surplusIntake.Notes, [new AssetIntakeLineDetailInput(found.LineNumber,
            found.Name, found.AssetGroupId, found.ClassificationId, found.LocationId, admin, found.CostCenterId)], surplusIntake.RowVersion));
        await Send(new ValidateAssetIntake(surplusIntake.Id, completed.RowVersion));
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIntrat' AND Payload LIKE @Id",
                     new { Id = $"%\"assetIntakeId\":{surplusIntake.Id},%" }))
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>(sp)
                .HandleAsync(System.Text.Json.JsonSerializer.Deserialize<MijlocFixIntrat>(payload, web)!, Ct));
        }

        Assert.Equal(6_000m, await Query<decimal>("""
            SELECT ISNULL(SUM(l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetIntake' AND e.SourceDocumentId = @Id AND g.Code = '4754'
            """, new { surplusIntake.Id }));
        Assert.Equal(("COUNT_SURPLUS", 6_000m), await Query<(string, decimal)>(
            "SELECT Operation, Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @Id", new { Database.CompanyId, Id = surplusIntake.Lines[0].AssetId }));

        var count = await Send(new GetAssetCount(draft.Id));
        Assert.Equal(AssetCountStatuses.Validated, count.Status);
        Assert.Equal("FA_COUNT_DOCUMENTS_PENDING",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CloseAssetCount(draft.Id, count.RowVersion)))).Code);

        var result = await Send(new GetAssetCountResult(draft.Id));
        // Rezultatul pe conturi: valoarea de inventar e fara videoproiector, cu masina depreciata la valoarea recuperabila si cu plusul monitorului.
        Assert.Equal(result.Sum(r => D(r.BookValue)) - D(lines.Single(l => l.AssetId == projector).BookValue) - (packerBook - Math.Min(packerBook, packerRecoverable))
            + 6_000m, result.Sum(r => D(r.InventoryValue)));
        Erp.Pdf.PdfSetup.Configure(null);
        Assert.NotEmpty((await Send(new PrintAssetCountReport(draft.Id))).Content);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public async Task A_count_without_differences_closes_and_passes_the_annual_check()
    {
        Grant();
        var admin = await Admin();
        var desk = await Location("REZ-RECEPTIE", "Recepție Arad");
        var printer = await Asset("Imprimantă recepție", 1_900m, admin, desk);
        var draft = await Started(admin, [desk]);
        var label = (await Send(new GetAssetCountLines(draft.Id))).Single(l => l.AssetId == printer).LabelCode;
        await Send(new RecordAssetCountScans(draft.Id, [Scan(desk, label)]));
        Assert.Empty(await Send(new GetAssetCountDifferences(draft.Id)));

        // Plan 5.3, punctul 6: locatia neincheiata opreste validarea (65862); fortarea cere dreptul si motivul, care ramane pe inventar.
        var version = (await Send(new GetAssetCount(draft.Id))).RowVersion;
        Assert.Equal("FA_COUNT_LOCATIONS_UNFINISHED",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetCount(draft.Id, version)))).Code);
        Permissions.Remove(FixedAssetsPermissions.CountForceUnfinished);
        Assert.Equal("FA_COUNT_FORCE_FORBIDDEN", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ValidateAssetCount(draft.Id, version, "Recepția închisă pentru renovare")))).Code);
        Permissions.Add(FixedAssetsPermissions.CountForceUnfinished);
        var validated = await Send(new ValidateAssetCount(draft.Id, version, "Recepția închisă pentru renovare"));
        Assert.Equal("Recepția închisă pentru renovare", await Query<string>("SELECT UnfinishedLocationsReason FROM fa.AssetCount WHERE Id = @Id", new { draft.Id }));
        Assert.Equal(1, await Query<int>("SELECT UnfinishedLocations FROM fa.AssetCount WHERE Id = @Id", new { draft.Id }));
        Assert.Empty(validated.Documents);
        await Send(new CloseAssetCount(draft.Id, validated.RowVersion));
        Assert.Equal(AssetCountStatuses.Closed, (await Send(new GetAssetCount(draft.Id))).Status);
        Assert.Equal(CloseCheckOutcome.Ok, (await Check()).Outcome);
        Assert.Equal("FA_COUNT_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveAssetCountResolutions(draft.Id, [new AssetCountResolutionInput(null, 1, 5, 9, Reason: "x")])))).Code);
    }
}
