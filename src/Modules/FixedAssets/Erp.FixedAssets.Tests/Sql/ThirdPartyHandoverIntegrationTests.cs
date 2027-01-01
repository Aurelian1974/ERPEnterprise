using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Bunurile tertilor in fisa pe persoana si in predarea la plecare (02.15 M6 3.4–3.6; pasul M7.7b, mutat din M6.7): fisa cu „Include bunurile
/// tertilor” arata bunurile primite si nerestituite la data fisei (pe persoana sau pe locatie); predarea le preia la deschidere, refuza lipsa si
/// casarea, cere restituirea facuta din ecranul bunurilor tertilor, iar la inchidere bunul predat trece la succesor.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ThirdPartyHandoverIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Received = new(2026, 12, 1);
    private static readonly DateOnly SheetDate = new(2026, 12, 15);

    /// <summary>Data plecarii: dupa ziua rularii, fiindca predarea se deschide azi si plecarea nu poate fi inaintea deschiderii (65756).</summary>
    private static readonly DateOnly Leaving = Erp.FixedAssets.Domain.BusinessDay.Today(TimeProvider.System).AddDays(30);

    private Task<int> Employee(string no, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, @First, @Last, '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no, First = first, Last = last });

    private Task<int> Owner() => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, N'Închirieri Echipamente SRL', 1, @Fiscal, 0, 1, 1, N'Str. Exemplu 9', N'Sibiu', N'SB', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString() });

    private Task<int> Location() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BT-ATELIER')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'BT-ATELIER', N'Atelier Sibiu', 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BT-ATELIER';
        """, new { Database.CompanyId });

    [Fact]
    [Trait("Criteriu", "02.15-M6-A4")]
    public async Task Third_party_goods_appear_on_the_person_sheet_and_go_through_the_leaving_handover()
    {
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.ThirdPartyManage, FixedAssetsPermissions.HandoverManage]);
        var leaver = await Employee("bt.vlad", "Vlad", "Neagu");
        var successor = await Employee("bt.irina", "Irina", "Dobre");
        var owner = await Owner();
        var shop = await Location();
        var drill = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Rented, "BT-201", "Mașină de găurit în coloană", owner, "CT-31/2026", Received,
            new DateOnly(2027, 6, 30), 12_500m, shop, leaver, Received, null, null));
        var compressor = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, "BT-202", "Compresor client", owner, null, null, null, 4_000m,
            shop, leaver, Received, null, null));
        await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, "BT-203", "Paleți client", owner, null, null, null, 900m, shop, null, Received,
            null, null));

        // Fisa pe persoana: fara optiune lista lipseste; cu ea, cele doua bunuri ale persoanei, cu contul si valoarea declarata.
        Assert.Null((await Send(new GetInUseSheet(leaver, null, SheetDate))).ThirdParty);
        var sheet = await Send(new GetInUseSheet(leaver, null, SheetDate, IncludeThirdParty: true));
        Assert.Equal(["BT-201", "BT-202"], sheet.ThirdParty!.Select(g => g.InventoryNumber).Order());
        var row = sheet.ThirdParty!.Single(g => g.InventoryNumber == "BT-201");
        Assert.Equal(("8031", "12500.00", "Atelier Sibiu"), (row.OffBalanceAccountCode, row.DeclaredValue, row.LocationName));
        // Inainte de primire bunul nu e pe fisa; fisa locatiei are si bunul fara persoana.
        Assert.Empty((await Send(new GetInUseSheet(leaver, null, new DateOnly(2026, 11, 30), IncludeThirdParty: true))).ThirdParty!);
        Assert.Equal(3, (await Send(new GetInUseSheet(null, shop, SheetDate, IncludeThirdParty: true))).ThirdParty!.Count(g => g.InventoryNumber!.StartsWith("BT-2", StringComparison.Ordinal)));

        // Predarea preia bunurile active ale persoanei (BT), cu valoarea declarata.
        var opened = await Send(new OpenEmployeeHandover(leaver, Leaving, successor, "Încetare"));
        var handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal(2, handover.Items.Count(i => i.Kind == "BT"));
        var drillItem = handover.Items.Single(i => i.ThirdPartyAssetId == drill.Id);
        var compressorItem = handover.Items.Single(i => i.ThirdPartyAssetId == compressor.Id);
        Assert.Equal("12500.00", drillItem.Value);

        // Lipsa si documentele nu se aplica bunului tertilor.
        Assert.Equal("FA_HANDOVER_DOCUMENT_MISMATCH", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ResolveEmployeeHandoverItem(opened.Id, drillItem.Id, HandoverResolutions.Shortage, null, null, handover.RowVersion)))).Code);

        var version = (await Send(new ResolveEmployeeHandoverItem(opened.Id, drillItem.Id, HandoverResolutions.Successor, null, null, handover.RowVersion)))
            .RowVersion;
        version = (await Send(new ResolveEmployeeHandoverItem(opened.Id, compressorItem.Id, HandoverResolutions.Returned, null, null, version))).RowVersion;

        // Restituirea la proprietar nu e facuta inca: inchiderea e refuzata (65760); dupa restituire, pozitia e „documentata” si predarea se inchide.
        Assert.Equal("FA_HANDOVER_OPEN_ITEMS",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CloseEmployeeHandover(opened.Id, version)))).Code);
        var current = (await Send(new GetThirdPartyAssets(null, null, null, null))).Single(g => g.Id == compressor.Id);
        await Send(new CloseThirdPartyAsset(compressor.Id, false, new DateOnly(2026, 12, 10), current.RowVersion));
        handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.All(handover.Items.Where(i => i.Kind == "BT"), i => Assert.Equal((byte?)3, i.DocumentStatus));
        await Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion));

        var goods = await Send(new GetThirdPartyAssets(null, null, null, null));
        Assert.Equal(successor, goods.Single(g => g.Id == drill.Id).EmployeeId);
        Assert.Equal((byte)2, goods.Single(g => g.Id == compressor.Id).Status);
    }
}
