using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Domain;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Contracts;
using StockDocumentTypes = Erp.Inventory.Domain.StockDocumentTypes;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Darea in folosinta din bonul de consum (02.15 M6 3.1, 6; pasul M6.2): validarea bonului cu obiecte de inventar creeaza OBF-BC prin portul
/// IInUseIssuePort si, cu preluarea automata, il valideaza cu primitorii de pe linii; fara primitor bonul e refuzat (65751); fara preluarea automata
/// OBF-BC ramane ciorna in „De dat in folosinta”. Stornarea bonului storneaza darea (miscari REVERSAL) sau anuleaza ciorna si e refuzata dupa o miscare
/// ulterioara a obiectelor (65780).
/// </summary>
[Trait("Category", "Integration")]
public sealed class InUseStockIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static DateOnly Today => BusinessDay.Today(TimeProvider.System);

    protected override System.Reflection.Assembly[] ModuleAssemblies => [InventoryApplication.Assembly];

    /// <summary>Stocurile in licenta, drepturile bonului si seriile documentelor Stocurilor ale firmei (baza Mijloacelor fixe nu le are).</summary>
    private async Task Allow()
    {
        await Execute("""
            INSERT INTO core.NumberSeries (CompanyId, BranchId, DocumentTypeId, Prefix, [Year], NextNumber, Padding, IsFiscal, IsDefault, FirstNumber, CreatedBy)
            SELECT @CompanyId, NULL, t.Id, CONCAT(N'INV', t.Id), YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)), 1, 6, 0, 1, 1, 1
            FROM core.DocumentType AS t
            WHERE t.ModuleCode = N'Inventory'
              AND NOT EXISTS (SELECT 1 FROM core.NumberSeries AS s WHERE s.CompanyId = @CompanyId AND s.DocumentTypeId = t.Id AND s.[Year] = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)));
            """, new { Database.CompanyId });
        License.Modules.Add("Inventory");
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, InventoryPermissions.DocumentView,
            InventoryPermissions.WarehouseView, InventoryPermissions.LoadUnloadEdit, InventoryPermissions.LoadUnloadValidate, InventoryPermissions.ConsumptionEdit,
            InventoryPermissions.ConsumptionValidate, InventoryPermissions.DocumentReverse, InventoryPermissions.MovementBackdate]);
    }

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location(string code = "OB-BC") => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, N'Sala de ședințe', 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code });

    /// <summary>Gestiunea DEP-OB cu centrul de cost CC-OB (bonul il preia) si o varianta noua a unui obiect de inventar (ItemType 9).</summary>
    private Task<(int Warehouse, int Variant)> Stock(string code) => Query<(int, int)>("""
        IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE CompanyId = @CompanyId AND Code = N'DEP-OB')
        BEGIN
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-OB', N'Administrativ', 1);
            DECLARE @Center int = SCOPE_IDENTITY();
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'WAREHOUSE', N'DEP-OB', N'Depozit OB', 1);
            INSERT INTO inv.Warehouse (CompanyId, Code, Name, Kind, DimensionValueId, DefaultCostCenterId, CreatedBy)
            VALUES (@CompanyId, N'DEP-OB', N'Depozit OB', 1, SCOPE_IDENTITY(), @Center, 1);
        END;
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, N'Obiect ' + @Code, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, @Code, @Code, 1);
        SELECT (SELECT Id FROM inv.Warehouse WHERE CompanyId = @CompanyId AND Code = N'DEP-OB'), CAST(SCOPE_IDENTITY() AS int);
        """, new { Database.CompanyId, Code = "OB-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() });

    private Task SetAuto(bool auto) =>
        Execute("UPDATE fa.FixedAssetSettings SET AutoInUseFromStockIssue = @Auto WHERE CompanyId = @CompanyId", new { Database.CompanyId, Auto = auto });

    private static StockDocumentLineInput Line(int variant, string qty, string? cost = null, int? employee = null, int? location = null) =>
        new(variant, null, qty, "1", cost, null, null, null, null, null, null, EmployeeId: employee, LocationId: location);

    /// <summary>Intrarea de deschidere a stocului si ciorna bonului de consum cu liniile date.</summary>
    private async Task<InventorySaved> Consumption(int warehouse, int variant, params StockDocumentLineInput[] lines)
    {
        var reason = (await Send(new GetMovementReasons())).Single(r => r.Code == "OPENING").Id;
        var load = await Send(new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null, warehouse, reason, null, null, null, null,
            null, [Line(variant, "10", "150")], null));
        await Send(new ValidateStockDocument(load.Id, load.RowVersion));
        return await Send(new SaveStockDocument(null, StockDocumentTypes.Consumption, Today, null, null, warehouse, null, null, null, null, null, null, null,
            null, lines, null));
    }

    private Task<long?> IssueOf(int stockDocumentId) => Query<long?>(
        "SELECT MAX(Id) FROM fa.InUseIssue WHERE CompanyId = @CompanyId AND SourceStockIssueId = @Id", new { Database.CompanyId, Id = stockDocumentId });

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public async Task The_storekeeper_without_core_rights_gets_the_receivers_and_splits_a_line_between_two_of_them()
    {
        await Allow();
        Assert.DoesNotContain("Core.Employee.View", Permissions);
        var admin = await Admin();
        var location = await Location();
        var lastName = await Query<string>("SELECT LastName FROM core.Employee WHERE Id = @Id", new { Id = admin });

        // Listele vin prin Stocuri, cu dreptul bonului: angajatul cautat dupa nume si locatia activa a firmei.
        var choices = await Send(new GetReceiverChoices(lastName));
        Assert.Contains(choices.Employees, e => e.Id == admin);
        Assert.Contains(choices.Locations, l => l.Id == location && l.Code == "OB-BC");
        Permissions.Remove(InventoryPermissions.ConsumptionEdit);
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAsync<ErpException>(() => Send(new GetReceiverChoices()))).Kind);
        Permissions.Add(InventoryPermissions.ConsumptionEdit);

        // Mai multi primitori pentru acelasi articol: linia se imparte, fiecare parte cu primitorul ei, si darea automata ii pastreaza pe toti.
        await SetAuto(true);
        var (warehouse, variant) = await Stock("S");
        var other = await Query<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @No, N'Ana', N'Primitor', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, No = "P" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant() });
        var draft = await Consumption(warehouse, variant, Line(variant, "3", employee: admin), Line(variant, "2", employee: other, location: location));
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        var issue = await Send(new GetInUseIssue((await IssueOf(draft.Id))!.Value));
        Assert.Equal((byte)3, issue.Status);
        Assert.Contains((await Send(new GetInUseRecords(Today, EmployeeId: admin))).Rows, r => r.IssueId == issue.Id && r.Quantity == 3m);
        Assert.Contains((await Send(new GetInUseRecords(Today, EmployeeId: other))).Rows, r => r.IssueId == issue.Id && r.Quantity == 2m);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public async Task The_validated_stock_issue_creates_and_validates_the_in_use_issue_and_its_reversal_reverses_it()
    {
        await Allow();
        await SetAuto(true);
        var (warehouse, variant) = await Stock("A");
        var admin = await Admin();
        var location = await Location("OB-R249");

        // O linie fara primitor: bonul e refuzat (65751) si ramane ciorna, fara OBF.
        var missing = await Consumption(warehouse, variant, Line(variant, "1"));
        Assert.Equal("FA_INUSE_RECEIVER_REQUIRED", await Error(() => Send(new ValidateStockDocument(missing.Id, missing.RowVersion))));
        Assert.Equal((byte)1, (await Send(new GetStockDocument(missing.Id))).Status);
        Assert.Null(await IssueOf(missing.Id));

        var draft = await Consumption(warehouse, variant, Line(variant, "2", employee: admin, location: location), Line(variant, "1", location: location));
        var shown = await Send(new GetStockDocument(draft.Id));
        Assert.All(shown.Lines, l => Assert.True(l.IsInventoryObject));
        Assert.Equal([admin, (int?)null], shown.Lines.Select(l => l.EmployeeId));
        Assert.All(shown.Lines, l => Assert.Equal("OB-R249 · Sala de ședințe", l.LocationName));
        var validated = await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));

        var issueId = await IssueOf(draft.Id);
        Assert.NotNull(issueId);
        var issue = await Send(new GetInUseIssue(issueId.Value));
        Assert.Equal((byte)3, issue.Status);
        Assert.True(issue.PostsOffBalance);
        Assert.Equal([("2", "300.00"), ("1", "150.00")], issue.Records.OrderByDescending(r => r.Quantity).Select(r => (r.Quantity, r.Value)));
        Assert.Contains((await Send(new GetInUseRecords(Today, EmployeeId: admin))).Rows, r => r.IssueId == issue.Id);

        // Stornarea bonului storneaza darea: miscarile REVERSAL anuleaza soldul.
        // Locatia dezactivata intre timp isi pastreaza numele pe bon (R249).
        await Execute("UPDATE core.Location SET IsActive = 0 WHERE Id = @Id", new { Id = location });
        var stock = await Send(new GetStockDocument(validated.Id));
        Assert.All(stock.Lines, l => Assert.Equal("OB-R249 · Sala de ședințe", l.LocationName));
        await Send(new ReverseStockDocument(validated.Id, null, stock.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetInUseIssue(issue.Id))).Status);
        Assert.Equal(0m, await Query<decimal>("""
            SELECT ISNULL(SUM(m.QuantityDelta), 0) FROM fa.InUseMovement AS m JOIN fa.InUseRecord AS r ON r.Id = m.InUseRecordId WHERE r.IssueId = @Id
            """, new { Id = issue.Id }));
        Assert.DoesNotContain((await Send(new GetInUseRecords(Today, EmployeeId: admin))).Rows, r => r.IssueId == issue.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public async Task Without_automatic_issue_the_draft_waits_and_is_cancelled_by_the_reversal_and_a_moved_object_blocks_it()
    {
        await Allow();
        var (warehouse, variant) = await Stock("B");
        var admin = await Admin();
        try
        {
            await SetAuto(false);
            var draft = await Consumption(warehouse, variant, Line(variant, "1"));
            var validated = await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
            var issueId = (await IssueOf(draft.Id))!.Value;
            Assert.Contains(await Send(new GetInUseIssues(Pending: true)), x => x.Id == issueId);
            Assert.Equal((byte)1, (await Send(new GetInUseIssue(issueId))).Status);

            await Send(new ReverseStockDocument(validated.Id, null, (await Send(new GetStockDocument(validated.Id))).RowVersion));
            Assert.DoesNotContain(await Send(new GetInUseIssues(Pending: true)), x => x.Id == issueId);
            Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.InUseIssue WHERE Id = @Id AND Status IN (1, 3)", new { Id = issueId }));
        }
        finally
        {
            await SetAuto(true);
        }

        // Dupa o miscare ulterioara a obiectului (transfer), stornarea bonului e refuzata (65780) si bonul ramane validat.
        var second = await Consumption(warehouse, variant, Line(variant, "1", employee: admin));
        var done = await Send(new ValidateStockDocument(second.Id, second.RowVersion));
        var moved = (await IssueOf(second.Id))!.Value;
        await Execute("""
            INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
            SELECT Id, @Today, 'TRANSFER_OUT', 'Test', 1, -1, -1, 1 FROM fa.InUseRecord WHERE IssueId = @Id
            """, new { Id = moved, Today });
        Assert.Equal("FA_INUSE_REVERSE_BLOCKED", await Error(async () =>
            await Send(new ReverseStockDocument(done.Id, null, (await Send(new GetStockDocument(done.Id))).RowVersion))));
        Assert.Equal((byte)2, (await Send(new GetStockDocument(done.Id))).Status);
        Assert.Equal((byte)3, (await Send(new GetInUseIssue(moved))).Status);
    }
}
