using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Fisa obiectelor de inventar pe persoana si „Bunurile mele” (02.15 M6 3.4, decizia 8; pasul M6.5, M6-A7): fisa la o data arata exact pozitiile de
/// atunci (si cele restituite ulterior), cu miscarile perioadei; confirmarea primirii o data pe an, numai pentru pozitiile proprii (65757); raportul
/// „Bunuri pe responsabil” si IInUseQuery au obiectele de inventar; PDF-ul fisei.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InUseSheetIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Issue = new(2026, 12, 1);
    private static readonly DateOnly Returned = new(2026, 12, 5);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Employee(string no) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, N'Carmen', N'Nistor', '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no });

    private Task<int> Storage() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OBS-MAG')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsInUseStorage, CreatedBy)
            VALUES (@CompanyId, N'OBS-MAG', N'Magazie obiecte folosite', 1, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OBS-MAG';
        """, new { Database.CompanyId });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "OBS-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private async Task<long> Issued(int item, decimal unit, int employee)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), Issue, null,
            [new InUseIssueLineInput(1, null, item, null, 1m, unit, employee, null, null, null)]));
        await Send(new ValidateInUseIssue(saved.Id, saved.RowVersion, "Fără balanță de deschidere în test"));
        return (await Send(new GetInUseIssue(saved.Id))).Records.Single().Id;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A7")]
    public async Task The_sheet_at_a_date_shows_exactly_the_positions_of_that_date_and_my_items_are_confirmed_once_a_year()
    {
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.InUseReturn,
            FixedAssetsPermissions.InUseConfirmReceipt, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues]);
        var admin = await Admin();
        var carmen = await Employee("obs.carmen");
        var monitor = await Issued(await Item("Monitor Dell P2425"), 1_240m, admin);
        var chair = await Issued(await Item("Scaun ergonomic"), 650m, admin);
        var others = await Issued(await Item("Lampă birou"), 120m, carmen);

        // Scaunul se restituie pe 05.12: fisa din 03.12 il arata (M6-A7), cea din 05.12 nu, dar are miscarea restituirii.
        var back = await Send(new CreateInUseOperation(await Transaction("OBR-MAN"), Returned, "Restituire", null,
            [new InUseOperationLineInput(1, chair, 1m, ToLocationId: await Storage(), Condition: 1)]));
        await Send(new ValidateInUseOperation(back.Id, back.RowVersion));

        var before = await Send(new GetInUseSheet(admin, null, new DateOnly(2026, 12, 3), Issue));
        Assert.Equal(new[] { monitor, chair }.Order(), before.Positions.Select(p => p.Id).Order());
        Assert.Equal("1890.00", before.Value);
        var after = await Send(new GetInUseSheet(admin, null, Returned, Issue, IncludeAssets: true));
        Assert.Equal([monitor], after.Positions.Select(p => p.Id));
        Assert.Equal("1240.00", after.Value);
        Assert.Equal("1240.00", after.Positions.Single().UnitValue);
        Assert.Contains(after.Movements, m => m.InUseRecordId == chair && m.MovementType == "RETURN_OUT" && m.MovementDate == Returned);
        Assert.NotNull(after.Assets);
        Assert.Null((await Send(new GetInUseSheet(admin, null, Returned, Issue, ShowValues: false))).Value);
        Assert.Equal("FA_INUSE_NOT_YOURS", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ConfirmInUseReceipt([others])))).Code);
        Assert.Equal("employeeId", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() => Send(new GetInUseSheet(null, null)))).Errors.Keys));

        // Angajatul si locatia altei firme: fisa nu le arata numele (SP-25; pasul G36).
        var (foreignEmployee, foreignLocation) = await Query<(int, int)>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@Other, 'obs.alta', N'Angajat', N'Străin', '2020-01-01', 1, 1);
            DECLARE @Employee int = SCOPE_IDENTITY();
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsInUseStorage, CreatedBy)
            VALUES (@Other, N'OBS-ALTA', N'Locație străină', 1, 0, 1);
            SELECT @Employee, CAST(SCOPE_IDENTITY() AS int);
            """, new { Other = Database.OtherCompanyId });
        Assert.NotNull(before.EmployeeName);
        var foreign = await Send(new GetInUseSheet(foreignEmployee, foreignLocation, Returned, Issue));
        Assert.Null(foreign.EmployeeName);
        Assert.Null(foreign.LocationName);
        Assert.Empty(foreign.Positions);

        // „Bunurile mele”: monitorul, neconfirmat; confirmarea o data pe an.
        var mine = await Send(new GetMyInUseItems());
        Assert.Equal([monitor], mine.Positions.Select(p => p.Id));
        Assert.Null(mine.LastConfirmedOn);
        // Lista celor care nu au confirmat primirea in anul curent (pasul 5.1): ambele persoane, apoi numai Carmen.
        var unconfirmed = await Send(new GetUnconfirmedReceipts());
        Assert.Contains(unconfirmed, u => u.EmployeeId == admin && u.Unconfirmed >= 1 && u.LastConfirmedOn is null);
        Assert.Contains(unconfirmed, u => u.EmployeeId == carmen && u.Unconfirmed == 1 && u.Positions == 1);
        Assert.Equal(1, (await Send(new ConfirmInUseReceipt(null))).Confirmed);
        Assert.Equal(0, (await Send(new ConfirmInUseReceipt([monitor]))).Confirmed);
        unconfirmed = await Send(new GetUnconfirmedReceipts());
        Assert.DoesNotContain(unconfirmed, u => u.EmployeeId == admin);
        Assert.Contains(unconfirmed, u => u.EmployeeId == carmen);
        mine = await Send(new GetMyInUseItems());
        Assert.NotNull(mine.Positions.Single().LastConfirmedOn);
        Assert.Equal(mine.Positions.Single().LastConfirmedOn, mine.LastConfirmedOn);

        // Raportul pe responsabil si IInUseQuery au obiectele de inventar la data.
        var report = await Send(new GetAssetsByResponsible(admin, Returned));
        Assert.Contains(report, r => r.Kind == "OB" && r.Id == monitor && r.BookGross == "1240.00" && r.Quantity == "1");
        Assert.DoesNotContain(report, r => r.Kind == "OB" && r.Id == chair);
        IReadOnlyList<InUsePositionDto> positions = [];
        await InTransaction(async sp => positions = await sp.GetRequiredService<IInUseQuery>()
            .GetByEmployeeAsync(Database.CompanyId, admin, new DateOnly(2026, 12, 3), Ct));
        Assert.Equal(2, positions.Count);

        Erp.Pdf.PdfSetup.Configure(null);
        var pdf = await Send(new PrintInUseSheet(admin, null, Returned, Issue, IncludeAssets: true));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.Content.Length > 1000);
    }
}
