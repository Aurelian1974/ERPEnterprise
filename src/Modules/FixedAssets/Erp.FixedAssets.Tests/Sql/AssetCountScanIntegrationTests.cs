using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Scanarea inventarului, pasul M7.2 (02.15 M7 3.2): comisia scaneaza numai locatiile ei (65853), eticheta gasita pe lista, in alt loc, necunoscuta
/// si bunul fara eticheta, cantitatea numarata pe pozitia OB, starea tehnica si poza; un lot offline trimis de doua ori nu dubleaza nimic (M7-A2);
/// dupa anulare scanarile sunt refuzate (65852).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AssetCountScanIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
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
        FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.CountView, FixedAssetsPermissions.CountCreate,
        FixedAssetsPermissions.CountStart, FixedAssetsPermissions.CountScan]);

    private static AssetCountScanInput Scan(int location, string? code, decimal? quantity = null, byte? condition = null, string? description = null,
        int minute = 0) => new(Guid.NewGuid(), location, code, quantity, condition, description, new DateTime(2026, 12, 10, 8, minute, 0, DateTimeKind.Utc));

    [Fact]
    [Trait("Criteriu", "02.15-M7-A2")]
    public async Task Scans_sent_twice_from_offline_do_not_duplicate_and_the_committee_scans_only_its_locations()
    {
        Grant();
        var admin = await Admin();
        var other = await Employee("scan.ioana", "Ioana", "Pavel");
        var room = await Location("SCAN-SALA", "Sala de ședințe Turda");
        var office = await Location("SCAN-BIR", "Birou etaj 2 Turda");
        var projector = await Asset("Videoproiector Epson EB-L630U", 5_100m, admin, room);
        var laptop = await Asset("Laptop Dell Latitude 5550", 6_300m, admin, office);
        var chairs = await Issued("Scaun vizitator", 120m, admin, room, 12m);

        var draft = await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, true, false,
            "Decizia 23/2026", null, [room, office], [], [
                new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(other, true)], []),
                new AssetCountCommitteeInput(2, "Comisia sălii", false, [new AssetCountMemberInput(admin, true)], [room])], null));
        await Send(new StartAssetCount(draft.Id, draft.RowVersion));
        var lines = await Send(new GetAssetCountLines(draft.Id));
        string Label(Func<AssetCountLineDto, bool> pick) => lines.Single(pick).LabelCode;
        var projectorLabel = Label(l => l.AssetId == projector);
        var laptopLabel = Label(l => l.AssetId == laptop);
        var chairsLabel = Label(l => l.InUseRecordId == chairs);

        // Utilizatorul (in comisia salii) vede numai sala; biroul e al comisiei centrale (65853).
        var scope = await Send(new GetAssetCountScanScope());
        Assert.Equal([room], scope.Where(s => s.AssetCountId == draft.Id).Select(s => s.LocationId));
        // Interogarile nu trec prin traducerea erorilor din tranzactie: codul SQL se traduce in API (403 FA_COUNT_LOCATION_NOT_ASSIGNED).
        Assert.Equal(65853, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Send(new GetAssetCountScanList(draft.Id, office)))).Number);
        Assert.Equal("FA_COUNT_LOCATION_NOT_ASSIGNED",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(office, laptopLabel)])))).Code);

        var list = await Send(new GetAssetCountScanList(draft.Id, room));
        Assert.Equal(2, list.Lines.Count);
        Assert.Equal("Comisia sălii", list.Header.CommitteeName);

        AssetCountScanInput[] batch = [
            Scan(room, projectorLabel.ToLowerInvariant(), condition: 2, minute: 1),
            Scan(room, laptopLabel, minute: 2),
            Scan(room, chairsLabel, quantity: 11m, minute: 3),
            Scan(room, chairsLabel, minute: 4),
            Scan(room, "XX-999", minute: 5),
            Scan(room, null, description: "Tablă magnetică fără etichetă", condition: 1, minute: 6),
        ];
        var first = await Send(new RecordAssetCountScans(draft.Id, batch));
        Assert.Equal([AssetCountScanResults.Found, AssetCountScanResults.OtherLocation, AssetCountScanResults.Found, AssetCountScanResults.Found,
            AssetCountScanResults.Extra, AssetCountScanResults.Unlabeled], first.Select(r => r.ResultKind));
        Assert.All(first, r => Assert.False(r.Duplicate));
        Assert.Equal("Birou etaj 2 Turda", first[1].ExpectedLocationName);
        Assert.Equal(12m, first[3].FoundQuantity);

        // Retrimiterea aceluiasi lot (telefonul nu a primit raspunsul): nimic nou, aceleasi rezultate (M7-A2).
        var again = await Send(new RecordAssetCountScans(draft.Id, batch));
        Assert.All(again, r => Assert.True(r.Duplicate));
        Assert.Equal(first.Select(r => (r.ScanId, r.ResultKind, r.LineId)), again.Select(r => (r.ScanId, r.ResultKind, r.LineId)));
        Assert.Equal(6, await Query<int>("SELECT COUNT(*) FROM fa.AssetCountScan WHERE AssetCountId = @Id", new { draft.Id }));

        var after = await Send(new GetAssetCountLines(draft.Id));
        var p = after.Single(l => l.AssetId == projector);
        Assert.Equal((1m, room, (byte?)2), (p.FoundQuantity, p.FoundLocationId, p.Condition));
        Assert.Equal((1m, room), (after.Single(l => l.AssetId == laptop).FoundQuantity, after.Single(l => l.AssetId == laptop).FoundLocationId));
        Assert.Equal(12m, after.Single(l => l.InUseRecordId == chairs).FoundQuantity);

        // Bunul gasit deja de alta comisie (aici, simulat: constatarea videoproiectorului trecuta pe comisia centrala): raspunsul o numeste,
        // cantitatea ramane 1 (M7 4.3).
        await Execute("""
            UPDATE l SET CommitteeId = c.Id FROM fa.AssetCountLine AS l JOIN fa.AssetCountCommittee AS c ON c.AssetCountId = l.AssetCountId AND c.IsCentral = 1
            WHERE l.AssetCountId = @Id AND l.AssetId = @Asset
            """, new { draft.Id, Asset = projector });
        var twice = (await Send(new RecordAssetCountScans(draft.Id, [Scan(room, projectorLabel, minute: 6)]))).Single();
        Assert.Equal(((short?)1, 1m), (twice.AlreadyFoundCommitteeNo, twice.FoundQuantity));

        // Un plus de numarare pe pozitie (+1) si apoi o noua numaratoare (o inlocuieste).
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, chairsLabel, minute: 7)]));
        Assert.Equal(13m, (await Send(new GetAssetCountLines(draft.Id))).Single(l => l.InUseRecordId == chairs).FoundQuantity);
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, chairsLabel, quantity: 12m, minute: 8)]));
        Assert.Equal(12m, (await Send(new GetAssetCountLines(draft.Id))).Single(l => l.InUseRecordId == chairs).FoundQuantity);

        // Lista telefonului: laptopul gasit aici, cele doua extra, poza pe bunul fara eticheta.
        var photo = await Send(new AttachAssetCountScanPhoto(draft.Id, batch[5].ScanId, "tabla.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        list = await Send(new GetAssetCountScanList(draft.Id, room));
        Assert.Equal(3, list.Lines.Count);
        Assert.Equal(2, list.Extras.Count);
        Assert.Equal(photo, list.Extras.Single(x => x.ResultKind == AssetCountScanResults.Unlabeled).PhotoAttachmentId);
        Assert.Equal(2, (await Send(new GetAssetCountScanScope())).Single(s => s.AssetCountId == draft.Id).Found);

        // Validarea lotului: bunul fara eticheta are nevoie de descriere.
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(room, null)])));
        Assert.Contains(invalid.Errors.Keys, k => k.Contains("description", StringComparison.OrdinalIgnoreCase));

        await Send(new CancelAssetCount(draft.Id, (await Send(new GetAssetCount(draft.Id))).RowVersion));
        Assert.Equal("FA_COUNT_NOT_RUNNING",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(room, projectorLabel)])))).Code);
    }
}
