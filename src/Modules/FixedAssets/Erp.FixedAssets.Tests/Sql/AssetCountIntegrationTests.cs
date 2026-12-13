using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Inventarierea, pasul M7.1 (02.15 M7 2, 3.1, 3.4): instantaneul la pornire are exact evidenta de la data inventarului (mijloace fixe, obiecte de
/// inventar, bunuri ale tertilor) si o operatie cu data ulterioara nu schimba lista (M7-A1); o operatie cu data anterioara validata dupa pornire apare ca
/// avertisment si intra in liniile nescanate la reimprospatare; doua inventare suprapuse nu pot fi pornite (65851, M7-A4); listele tiparite.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AssetCountIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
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

    private Task<int> Owner() => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, N'Distribuitor Răcoritoare SRL', 1, @Fiscal, 0, 1, 1, N'Str. Exemplu 9', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString() });

    private async Task<long> Issued(string name, decimal unit, int employee, int location)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), new DateOnly(2026, 12, 1), null,
            [new InUseIssueLineInput(1, null, await Item(name), null, 1m, unit, employee, location, null, null)]));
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

    private async Task Moved(long record, int toLocation, DateOnly date)
    {
        var saved = await Send(new CreateInUseOperation(await Transaction("OBT-MAN"), date, "Mutare", null,
            [new InUseOperationLineInput(1, record, 1m, ToLocationId: toLocation)]));
        await Send(new ValidateInUseOperation(saved.Id, (await Send(new GetInUseOperation(saved.Id))).RowVersion));
    }

    private async Task<SavedAssetCount> Draft(IReadOnlyList<int> locations, IReadOnlyList<AssetCountCommitteeInput> committees, bool thirdParty = true) =>
        await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, true, thirdParty,
            "Decizia 22/2026", null, locations, [], committees, null));

    private void Grant() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.InUseTransfer, FixedAssetsPermissions.ThirdPartyManage,
        FixedAssetsPermissions.CountView, FixedAssetsPermissions.CountCreate, FixedAssetsPermissions.CountStart]);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public async Task The_book_value_has_the_count_month_depreciation_only_when_the_count_is_on_the_last_day_of_the_month()
    {
        // Raspunsul 12 al contabilului (plan 5.1): valoarea din lista se regaseste in balanta la data inventarului.
        Grant();
        var member = await Employee("inv.val", "Valentin", "Pop");
        var hall = await Location("INV-VAL", "Hală valori");
        var truck = await Asset("Autoutilitară valori", 12_000m, member, hall);
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '2026-11-01', 'DEPRECIATION', 100, 1, 'Test', 1, 1), (@Id, 'BOOK', '2026-12-01', 'DEPRECIATION', 100, 1, 'Test', 1, 1);
            """, new { Id = truck });
        var draft = await Draft([hall], [new AssetCountCommitteeInput(1, "Comisia", true, [new AssetCountMemberInput(member, true)], [])], false);
        var value = () => Query<decimal>("SELECT BookValue FROM fa.tvf_AssetCountSnapshot(@Count) WHERE AssetId = @Asset",
            new { Count = draft.Id, Asset = truck });
        Assert.Equal(11_900m, await value());
        await Execute("UPDATE fa.AssetCount SET CountDate = '2026-12-31' WHERE Id = @Id", new { draft.Id });
        Assert.Equal(11_800m, await value());
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31)),
            (AssetCountValuation.ValueDate(new DateOnly(2026, 12, 10)), AssetCountValuation.ValueDate(new DateOnly(2026, 12, 31))));
        await Send(new CancelAssetCount(draft.Id, (await Send(new GetAssetCount(draft.Id))).RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public async Task The_signed_decision_is_attached_in_its_own_field_and_a_new_one_replaces_it()
    {
        // Pasul 5.1: decizia de inventariere intr-un camp propriu, langa referinta text.
        Grant();
        var member = await Employee("inv.dec", "Dana", "Ene");
        var room = await Location("INV-DEC", "Sala decizii");
        var draft = await Draft([room], [new AssetCountCommitteeInput(1, "Comisia", true, [new AssetCountMemberInput(member, true)], [])], false);
        Assert.Null((await Send(new GetAssetCount(draft.Id))).DecisionAttachmentId);

        await Send(new AttachAssetCountDecision(draft.Id, "decizia-1.pdf", "%PDF-1"u8.ToArray()));
        await Send(new AttachAssetCountDecision(draft.Id, "decizia-2.pdf", "%PDF-2"u8.ToArray()));
        var count = await Send(new GetAssetCount(draft.Id));
        Assert.Equal("decizia-2.pdf", count.DecisionFileName);
        var file = await Send(new DownloadAssetCountDecision(draft.Id));
        Assert.Equal("decizia-2.pdf", file.FileName);
        Assert.Equal("%PDF-2"u8.ToArray(), file.Content);

        await Send(new CancelAssetCount(draft.Id, count.RowVersion));
        Assert.Equal("FA_OPERATION_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new AttachAssetCountDecision(draft.Id, "decizia-3.pdf", "%PDF-3"u8.ToArray())))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public async Task The_snapshot_has_exactly_the_records_at_the_count_date_and_only_earlier_operations_change_the_unscanned_lines()
    {
        Grant();
        var adrian = await Employee("inv.adrian", "Adrian", "Barbu");
        var sorina = await Employee("inv.sorina", "Sorina", "Munteanu");
        var room = await Location("INV-SALA", "Sala de ședințe Cluj");
        var store = await Location("INV-DEP", "Depozit Cluj");
        var projector = await Asset("Videoproiector Epson", 4_200m, adrian, room);
        var headset = await Issued("Căști Jabra", 350m, adrian, room);
        var chair = await Issued("Scaun ergonomic", 650m, adrian, room);
        var fridge = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, "TP-021", "Frigider vitrină", await Owner(), "Contract distribuitor",
            new DateOnly(2026, 1, 5), null, 4_800m, room, null, new DateOnly(2026, 12, 1), null, null));

        var draft = await Draft([room], [
            new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(adrian, true), new AssetCountMemberInput(sorina, false)], []),
            new AssetCountCommitteeInput(2, "Comisia sălii", false, [new AssetCountMemberInput(sorina, true)], [room])]);
        var started = await Send(new StartAssetCount(draft.Id, draft.RowVersion));
        Assert.Equal((1, 2, 1), (started.Assets, started.InUseRecords, started.ThirdParty));

        var count = await Send(new GetAssetCount(draft.Id));
        Assert.Equal(AssetCountStatuses.Running, count.Status);
        Assert.StartsWith("INV", count.Number, StringComparison.Ordinal);
        Assert.Equal(["Comisia centrală", "Comisia sălii"], count.Committees.Select(c => c.Name));
        Assert.Equal([room], count.Committees[1].Locations.Select(l => l.Id));
        Assert.Equal(0, count.ChangedLines);
        var lines = await Send(new GetAssetCountLines(draft.Id));
        var asset = lines.Single(l => l.AssetId == projector);
        Assert.Equal((room, adrian, "1", "4200.00", (byte)1), (asset.ExpectedLocationId!.Value, asset.ExpectedEmployeeId!.Value, asset.ExpectedQuantity, asset.BookValue,
            asset.CheckMode));
        Assert.Equal("4800.00", lines.Single(l => l.ThirdPartyAssetId == fridge.Id).BookValue);
        Assert.Equal("Contract distribuitor", lines.Single(l => l.ThirdPartyAssetId == fridge.Id).ContractNumber);

        // Mutarea cu data ulterioara inventarului nu schimba lista; cea cu data anterioara, validata dupa pornire, e semnalata si intra la reimprospatare.
        await Moved(chair, store, new DateOnly(2026, 12, 15));
        Assert.Equal(0, (await Send(new GetAssetCount(draft.Id))).ChangedLines);
        await Moved(headset, store, new DateOnly(2026, 12, 5));
        var changed = await Send(new GetAssetCount(draft.Id));
        Assert.True(changed.ChangedLines > 0);
        var refreshed = await Send(new RefreshAssetCount(draft.Id, changed.RowVersion));
        Assert.Equal(1, refreshed.Removed);
        Assert.Equal(0, (await Send(new GetAssetCount(draft.Id))).ChangedLines);
        var after = await Send(new GetAssetCountLines(draft.Id));
        Assert.DoesNotContain(after, l => l.InUseRecordId == headset);
        Assert.Contains(after, l => l.InUseRecordId == chair && l.ExpectedLocationId == room);

        // Listele tiparite, ciorna nu se mai salveaza dupa pornire (65850), avertismentul de miscare pe locatie.
        Erp.Pdf.PdfSetup.Configure(null);
        var pdf = await Send(new PrintAssetCountLists(draft.Id));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.Content.Length > 1_000);
        // Etichetele locatiilor perimetrului (plan 5.1, E20) si formatul inexistent (FA_NOT_FOUND din handler).
        var locationLabels = await Send(new PrintAssetCountLocationLabels(draft.Id));
        Assert.Equal("application/pdf", locationLabels.ContentType);
        Assert.StartsWith("etichete-locatii-", locationLabels.FileName, StringComparison.Ordinal);
        Assert.True(locationLabels.Content.Length > 1_000);
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new PrintAssetCountLocationLabels(draft.Id, int.MaxValue)))).Code);
        var current = await Send(new GetAssetCount(draft.Id));
        var annual = await Transaction("INV-ANUAL");
        Assert.Equal("FA_COUNT_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveAssetCount(draft.Id, annual,
            CountDate, null, true, true, true, null, null, [room], [], [], current.RowVersion)))).Code);
        Assert.Contains(await Send(new GetRunningAssetCounts([room])), r => r.Id == draft.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A4")]
    public async Task Asset_counts_on_different_groups_of_the_same_location_run_together_and_a_common_group_overlaps()
    {
        Grant();
        var mihai = await Employee("inv.mihai", "Mihai", "Stan");
        var hall = await Location("INV-GRP", "Hala grupelor");
        var committee = new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(mihai, true)], []);
        Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code", new { Database.CompanyId, Code = code });
        var auto = await Group("AUTO");
        var it = await Group("IT");
        async Task<SavedAssetCount> AssetsOnly(IReadOnlyList<int> groups) => await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate,
            new DateOnly(2026, 12, 31), true, false, false, null, null, [hall], groups, [committee], null));

        var cars = await AssetsOnly([auto]);
        await Send(new StartAssetCount(cars.Id, cars.RowVersion));
        Assert.Equal([auto], (await Send(new GetAssetCount(cars.Id))).Groups.Select(g => g.Id));
        var computers = await AssetsOnly([it]);
        await Send(new StartAssetCount(computers.Id, computers.RowVersion));
        var common = await AssetsOnly([it, auto]);
        Assert.Equal("FA_COUNT_OVERLAP", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new StartAssetCount(common.Id, common.RowVersion)))).Code);
        var allGroups = await AssetsOnly([]);
        Assert.Equal("FA_COUNT_OVERLAP", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new StartAssetCount(allGroups.Id, allGroups.RowVersion)))).Code);
        foreach (var id in new[] { cars.Id, computers.Id })
        {
            await Send(new CancelAssetCount(id, (await Send(new GetAssetCount(id))).RowVersion));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A4")]
    public async Task Two_overlapping_counts_cannot_run_together()
    {
        Grant();
        var mihai = await Employee("inv.mihai", "Mihai", "Stan");
        var arad = await Location("INV-ARAD", "Arad");
        var timisoara = await Location("INV-TM", "Timișoara");
        var committee = new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(mihai, true)], []);

        var first = await Draft([arad], [committee]);
        await Send(new StartAssetCount(first.Id, first.RowVersion));
        // Aceeasi locatie sau perimetrul complet se suprapun (65851); alta locatie nu.
        var same = await Draft([arad], [committee], thirdParty: false);
        Assert.Equal("FA_COUNT_OVERLAP", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new StartAssetCount(same.Id, same.RowVersion)))).Code);
        var all = await Draft([], [committee]);
        Assert.Equal("FA_COUNT_OVERLAP", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new StartAssetCount(all.Id, all.RowVersion)))).Code);
        var other = await Draft([timisoara], [committee]);
        await Send(new StartAssetCount(other.Id, other.RowVersion));

        // Comisia cu o locatie din afara perimetrului e refuzata (65854); anularea elibereaza locatia.
        Assert.Equal("FA_COUNT_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Draft([arad],
            [new AssetCountCommitteeInput(1, "Comisia Timișoara", false, [new AssetCountMemberInput(mihai, true)], [timisoara])]))).Code);
        var running = await Send(new GetRunningAssetCounts([arad]));
        Assert.Contains(running, r => r.Id == first.Id);
        Assert.DoesNotContain(running, r => r.Id == other.Id);
        await Send(new CancelAssetCount(first.Id, (await Send(new GetAssetCount(first.Id))).RowVersion));
        var retry = await Send(new GetAssetCount(same.Id));
        await Send(new StartAssetCount(same.Id, retry.RowVersion));
        Assert.Equal(AssetCountStatuses.Running, (await Send(new GetAssetCount(same.Id))).Status);
    }
}
