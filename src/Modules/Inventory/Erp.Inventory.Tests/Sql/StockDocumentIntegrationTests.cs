using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Erp.Inventory.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Documentele proprii ale Stocurilor pe SQL Server real (02.05, S2 3.3, 3.5–3.9, 4.4–4.6): incarcarea, descarcarea cu aprobare si
/// proces-verbal, bonul de consum, custodia, stornarea la ban, anularea si drepturile pe gestiuni.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StockDocumentIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);

    private async Task<(int Id, int Dimension)> NewDepot(int? costCenterId = null)
    {
        var saved = await Send(new SaveWarehouse(null, Unique("SD-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null,
            null, null, costCenterId, 1, null, WarehousePurpose.Regular, null));
        return (saved.Id, (await Send(new GetWarehouse(saved.Id))).DimensionValueId);
    }

    private async Task<int> Reason(string code) => (await Send(new GetMovementReasons())).Single(r => r.Code == code).Id;

    private static StockDocumentLineInput Line(int variant, string qty, string? cost = null) =>
        new(variant, null, qty, "1", cost, null, null, null, null, null, null);

    private async Task<InventorySaved> Load(int warehouse, int variant, string qty, string cost)
    {
        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null, warehouse, await Reason("OPENING"), null,
            null, null, null, null, [Line(variant, qty, cost)], null));
        return await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
    }

    private Task Attach(int documentId) =>
        Execute("""
            INSERT INTO core.Attachment (CompanyId, EntityType, EntityId, FileName, ContentType, Size, Sha256, StorageKind, Content, CreatedBy)
            VALUES (@CompanyId, 'Inv.StockDocument', @Id, N'pv.pdf', 'application/pdf', 3, HASHBYTES('SHA2_256', 0x010203), 1, 0x010203, 1);
            """, new { Database.CompanyId, Id = documentId });

    private Task<(decimal Qty, decimal Cost)> Stock(int warehouse, int variant) =>
        Query<(decimal, decimal)>("SELECT ISNULL(SUM(QtyOnHand), 0), ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant });

    [Fact]
    [Trait("Criteriu", "R249")]
    public async Task Every_delivered_role_that_works_on_stock_documents_can_also_open_them()
    {
        // Fara Inv.Document.View, cine are de aprobat sau de validat un document nu il poate citi.
        var withoutView = await Query<int>("""
            SELECT COUNT(*)
            FROM core.Role AS r
            WHERE r.IsSystem = 1
              AND EXISTS (SELECT 1 FROM core.RolePermission AS rp JOIN core.Permission AS p ON p.Id = rp.PermissionId
                          WHERE rp.RoleId = r.Id AND (p.Code LIKE 'Inv.Transfer.%' OR p.Code LIKE 'Inv.LoadUnload.%' OR p.Code LIKE 'Inv.Consumption.%'
                              OR p.Code LIKE 'Inv.Custody.%' OR p.Code LIKE 'Inv.ProductionNote.%'))
              AND NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp JOIN core.Permission AS p ON p.Id = rp.PermissionId
                              WHERE rp.RoleId = r.Id AND p.Code = 'Inv.Document.View');
            """, new { });
        Assert.Equal(0, withoutView);
        Assert.Equal(2, await Query<int>("""
            SELECT COUNT(*) FROM core.Role AS r JOIN core.RolePermission AS rp ON rp.RoleId = r.Id JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = 'DIRECTOR_GENERAL' AND p.Code IN ('Inv.LoadUnload.Approve', 'Inv.Document.View');
            """, new { }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-A11")]
    public async Task An_opening_load_gets_a_number_and_puts_the_stock_at_the_entered_cost()
    {
        var (warehouse, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("OP"), true, "U");
        var noCost = await Assert.ThrowsAsync<ErpException>(() => Reason("OPENING").ContinueWith(r => Send(new SaveStockDocument(null, StockDocumentTypes.Load,
            Today, null, null, null, null, warehouse, r.Result, null, null, null, null, null, [Line(variants[0], "10")], null))).Unwrap());
        Assert.Equal("INV_UNIT_COST_REQUIRED", noCost.Code);

        var validated = await Load(warehouse, variants[0], "10", "12.5");
        var document = await Send(new GetStockDocument(validated.Id));
        Assert.Equal(((byte)2, "125.00", "12.5"), (document.Status, document.TotalCost, document.Lines.Single().UnitCostPosted));
        Assert.False(string.IsNullOrEmpty(document.Number));
        Assert.Equal((10m, 125m), await Stock(warehouse, variants[0]));
        Assert.Contains(await Send(new GetStockDocuments(StockDocumentTypes.Load)), d => d.Id == validated.Id && d.Status == 2);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S4-A5")]
    public async Task A_load_line_with_lot_and_expiry_creates_the_lot_and_shows_it_on_the_validated_document()
    {
        var (warehouse, _) = await NewDepot();
        var (item, variants) = await NewItem(Unique("LB"), true, "U");
        var reason = await Reason("OPENING");
        var untracked = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null,
            warehouse, reason, null, null, null, null, null, [Line(variants[0], "10", "3") with { LotCode = "L1" }], null)));
        Assert.Equal("INV_LOT_NOT_TRACKED", untracked.Code);
        await Send(new Application.Items.SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        var expiry = Today.AddDays(200);
        var line = Line(variants[0], "10", "3") with { LotCode = "  L2612  ", ExpiryDate = expiry };

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null, warehouse, await Reason("OPENING"), null,
            null, null, null, null, [line], null));
        var saved = (await Send(new GetStockDocument(draft.Id))).Lines.Single();
        Assert.Equal(("L2612", expiry), (saved.LotCode, saved.ExpiryDate));

        var validated = await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        var posted = (await Send(new GetStockDocument(validated.Id))).Lines.Single();
        Assert.Equal(("L2612", expiry), (posted.LotCode, posted.ExpiryDate));
        Assert.Equal(10m, await Query<decimal>("SELECT SUM(s.QtyOnHand) FROM inv.Stock AS s JOIN inv.Lot AS l ON l.Id = s.LotId WHERE l.ItemVariantId = @V AND l.LotCode = N'L2612'",
            new { V = variants[0] }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-A7")]
    public async Task A_scrap_above_the_threshold_needs_approval_by_someone_else_and_the_signed_report()
    {
        var (warehouse, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("SC"), true, "U");
        await Load(warehouse, variants[0], "100", "62");

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Unload, Today, null, null, warehouse, null, null, await Reason("SCRAP"), null,
            null, null, null, "Degradate la descărcare", [Line(variants[0], "100")], null));
        var document = await Send(new GetStockDocument(draft.Id));
        Assert.Equal((byte)1, document.ApprovalStatus);

        var unapproved = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateStockDocument(draft.Id, draft.RowVersion)));
        Assert.Equal("INV_APPROVAL_REQUIRED", unapproved.Code);
        Permissions.Add(InventoryPermissions.LoadUnloadApprove);
        var self = await Assert.ThrowsAsync<ErpException>(() => Send(new ApproveStockDocument(draft.Id, true, null, draft.RowVersion)));
        Assert.Equal("INV_APPROVER_IS_AUTHOR", self.Code);
        var approved = await Send(new ApproveStockDocument(draft.Id, true, "Aprobat", draft.RowVersion), userId: Database.KeeperUserId);

        var noReport = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateStockDocument(draft.Id, approved.RowVersion)));
        Assert.Equal("INV_ATTACHMENT_REQUIRED", noReport.Code);
        await Attach(draft.Id);
        await Send(new ValidateStockDocument(draft.Id, approved.RowVersion));
        Assert.Equal((0m, 0m), await Stock(warehouse, variants[0]));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-A8")]
    public async Task Reversing_an_issue_restores_the_stock_value_exactly()
    {
        var (warehouse, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("RV"), true, "U");
        await Load(warehouse, variants[0], "3", "10");
        await Load(warehouse, variants[0], "4", "11.75");
        var before = await Stock(warehouse, variants[0]);

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Unload, Today, null, null, warehouse, null, null, await Reason("PROTOCOL"), null,
            null, null, null, null, [Line(variants[0], "5")], null));
        var validated = await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        Assert.NotEqual(before, await Stock(warehouse, variants[0]));

        var reversal = await Send(new ReverseStockDocument(validated.Id, null, validated.RowVersion));
        Assert.Equal(before, await Stock(warehouse, variants[0]));
        var original = await Send(new GetStockDocument(validated.Id));
        var storno = await Send(new GetStockDocument(reversal.Id));
        Assert.Equal(((byte)3, reversal.Id), (original.Status, original.ReversedByDocumentId!.Value));
        Assert.Equal((true, (byte)2, validated.Id, "-5"), (storno.IsReversal, storno.Status, storno.RelatedDocumentId!.Value, storno.Lines.Single().Qty));
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(new ReverseStockDocument(validated.Id, null, original.RowVersion)));
        Assert.Equal("INV_REVERSAL_INVALID", again.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.7")]
    public async Task A_consumption_voucher_takes_the_warehouse_cost_center_or_is_refused()
    {
        var costCenter = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@C, 'COST_CENTER', @Code, N'Logistică', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { C = Database.CompanyId, Code = Unique("LOG") });
        var (withCenter, _) = await NewDepot(costCenter);
        var (withoutCenter, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("BC"), true, "U");
        await Load(withCenter, variants[0], "5", "2");

        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveStockDocument(null, StockDocumentTypes.Consumption, Today, null, null,
            withoutCenter, null, null, null, null, null, null, null, null, [Line(variants[0], "1")], null)));
        Assert.Equal("INV_COST_CENTER_REQUIRED", refused.Code);

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Consumption, Today, null, null, withCenter, null, null, null, null, null, null,
            null, null, [Line(variants[0], "2")], null));
        Assert.Equal(costCenter, (await Send(new GetStockDocument(draft.Id))).CostCenterId);
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        Assert.Equal(costCenter, await Query<int>("SELECT CostCenterId FROM inv.StockMovement WHERE SourceModule = 'inv' AND SourceDocumentId = @Id",
            new { draft.Id }));
    }

    /// <summary>Mijloacele fixe (IConstructionProjectCheck) in test: proiectele date sunt ale unei investitii deschise.</summary>
    private sealed class OpenConstructions(params int[] projects) : IConstructionProjectCheck
    {
        public Task<IReadOnlySet<int>> OpenConstructionProjectsAsync(int companyId, IReadOnlyCollection<int> projectIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<int>>(projectIds.Where(projects.Contains).ToHashSet());
    }

    /// <summary>Comportamentul INC-BC al Mijloacelor fixe, declarat in test (modulul nu e incarcat aici).</summary>
    private sealed record AddStockIssueBehavior : ITransactionBehavior
    {
        public string Module => "fa";

        public string DocumentType => "FixedAssets.ConstructionCost";

        public string Behavior => "Construction.AddStockIssue";

        public TransactionMode Mode => TransactionMode.FromSource;

        public string? ConsumptionGroup => "CIP_IN";

        public IReadOnlyList<SourceSpec> Sources { get; } =
            [new(ConstructionSource.DocumentType, true, LinkLevel.Line, LinkMeasure.Quantity, [2], [])];

        public IReadOnlyList<string> AllowedDefaults => [];

        public bool ForbidsTolerance => false;

        public bool LimitsConsumption => true;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task A_consumption_line_on_a_construction_project_is_posted_on_231_and_offered_to_the_construction()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var costCenter = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@C, 'COST_CENTER', @Code, N'Șantier', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { C = Database.CompanyId, Code = Unique("SAN") });
        var project = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@C, 'PROJECT', @Code, N'Rampă', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { C = Database.CompanyId, Code = Unique("PRJ") });
        ExtraServices.Add(s => s.AddSingleton<IConstructionProjectCheck>(new OpenConstructions(project))
            .AddSingleton<ITransactionBehavior>(new AddStockIssueBehavior()));
        var (depot, _) = await NewDepot(costCenter);
        var (_, variants) = await NewItem(Unique("MAT"), true, "U");
        await Load(depot, variants[0], "10", "4");

        // Bonul: linia 1 pe proiectul investitiei (2 × 4,00), linia 2 fara proiect (1 × 4,00).
        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Consumption, Today, null, null, depot, null, null, null, null, null, null, null, null,
            [Line(variants[0], "2") with { ProjectId = project }, Line(variants[0], "1")], null));
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        var document = await Send(new GetStockDocument(draft.Id));
        Assert.Equal([true, false], document.Lines.OrderBy(l => l.LineNo).Select(l => l.ToConstruction));

        // Contarea: „231.INV = 371” cu proiectul pentru linia de investitie, „6028 = 371” pentru cealalta.
        var payload = await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' AND Payload LIKE @D ORDER BY Id DESC
            """, new { D = $"%\"documentId\":{draft.Id},%" });
        var evt = JsonSerializer.Deserialize<MiscareStocValidata>(payload, json)!;
        Assert.Equal([("CipPending", 8m, (int?)project), ("CounterOut", 4m, null)], evt.Accounting!.Components
            .Where(c => c.Component is "CipPending" or "CounterOut").OrderBy(c => c.Component, StringComparer.Ordinal).Select(c => (c.Component, c.AmountRon, c.ProjectId)));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp).HandleAsync(evt, Ct));
        Assert.Equal(8m, await Query<decimal>("""
            SELECT SUM(l.DebitRon - l.CreditRon) FROM fin.JournalLine AS l JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            WHERE e.SourceDocumentId = @Id AND g.Code = N'231.INV' AND l.ProjectId = @Project
            """, new { draft.Id, Project = project }));

        // Mijloacele fixe vad linia de investitie (cititorul si sursa legaturilor CIP_IN).
        var lines = await WithService<IConstructionStockIssueReader, IReadOnlyList<ConstructionStockIssueLineDto>>(r => r.ListAsync(Database.CompanyId, null, project, Ct));
        var line = Assert.Single(lines);
        Assert.Equal((draft.Id, 2m, 8m, (int?)project), (line.DocumentId, line.QtyBase, line.CostAmount, line.ProjectId));
        var sourceLines = await WithService<IEnumerable<ILinkableDocumentSource>, IReadOnlyList<SourceLineRow>>(sources => sources
            .Single(x => x.DocumentType == ConstructionSource.DocumentType).GetLinesAsync(Database.CompanyId, [draft.Id], Ct));
        Assert.Equal(2, sourceLines.Count);

        // Linia adaugata la investitie (legatura CIP_IN activa) blocheaza stornarea bonului; fara legatura, stornarea iese tot din 231.INV.
        var key = new SourceLineKey(ConstructionSource.Module, ConstructionSource.DocumentType, draft.Id, line.LineId, "CIP_IN");
        var cost = new DocumentRef("fa", "FixedAssets.ConstructionCost", 900_000 + draft.Id);
        var transaction = await Query<int>("SELECT Id FROM core.TransactionType WHERE Code = N'INC-BC' AND CompanyId IS NULL");
        await InTransaction(sp => sp.GetRequiredService<IDocumentLinkService>().ConsumeAsync(Database.CompanyId, cost, transaction,
            [new LinkRequest(key, null, 2m, null, null)], LinkState.Active, Ct));
        var locked = await Assert.ThrowsAsync<ErpException>(() => Send(new ReverseStockDocument(draft.Id, null, document.RowVersion)));
        Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, locked.Code);

        await InTransaction(sp => sp.GetRequiredService<IDocumentLinkService>().DeactivateAsync(cost, Ct));
        var reversal = await Send(new ReverseStockDocument(draft.Id, null, document.RowVersion));
        var reversed = JsonSerializer.Deserialize<MiscareStocValidata>(await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' AND Payload LIKE @D ORDER BY Id DESC
            """, new { D = $"%\"documentId\":{reversal.Id},%" }), json)!;
        Assert.Contains(reversed.Accounting!.Components, c => c.Component == "CipPending" && c.AmountRon == -8m && c.ProjectId == project);
        Assert.Empty(await WithService<IConstructionStockIssueReader, IReadOnlyList<ConstructionStockIssueLineDto>>(r =>
            r.ListAsync(Database.CompanyId, null, project, Ct)));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S1-A5")]
    public async Task A_user_scoped_to_one_warehouse_cannot_validate_a_voucher_from_another()
    {
        var (mine, mineDimension) = await NewDepot();
        var (other, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("SP"), true, "U");
        await Load(other, variants[0], "5", "2");
        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Unload, Today, null, null, other, null, null, await Reason("PROTOCOL"), null,
            null, null, null, null, [Line(variants[0], "1")], null));

        WarehouseScope = [mineDimension];
        Assert.DoesNotContain(await Send(new GetStockDocuments()), d => d.Id == draft.Id);
        var hidden = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateStockDocument(draft.Id, draft.RowVersion)));
        Assert.Equal("INV_DOCUMENT_NOT_FOUND", hidden.Code);
        Assert.True(mine > 0);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.9")]
    public async Task Custody_lives_only_in_custody_warehouses_and_drafts_can_be_cancelled()
    {
        var (depot, _) = await NewDepot();
        var custody = await Send(new SaveWarehouse(null, Unique("CU-"), "Custodie", Database.PloiestiId, WarehouseKind.Custody, ValuationBasis.Cost, null,
            Database.LogisticPartnerId, null, null, 1, null, WarehousePurpose.Regular, null));
        var (_, variants) = await NewItem(Unique("CU"), true, "U");
        var misuse = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveStockDocument(null, StockDocumentTypes.CustodyIn, Today, null, null, null, null,
            depot, null, null, null, null, null, null, [Line(variants[0], "1", "100")], null)));
        Assert.Equal("INV_CUSTODY_MISUSE", misuse.Code);

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.CustodyIn, Today, null, null, null, null, custody.Id, null, null, null, null,
            null, null, [Line(variants[0], "4", "250")], null));
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        Assert.Equal((4m, 1000m), await Stock(custody.Id, variants[0]));

        var other = await Send(new SaveStockDocument(null, StockDocumentTypes.CustodyOut, Today, null, null, custody.Id, null, null, null, null, null, null,
            null, null, [Line(variants[0], "1")], null));
        var cancelled = await Send(new CancelStockDocument(other.Id, other.RowVersion));
        Assert.Equal((byte)4, (await Send(new GetStockDocument(cancelled.Id))).Status);
        var notDraft = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateStockDocument(other.Id, cancelled.RowVersion)));
        Assert.Equal("INV_DOCUMENT_NOT_DRAFT", notDraft.Code);
    }

    /// <summary>R109: valori acceptate una cate una, al caror produs nu incape in coloane: 400 cu mesaj, nu eroarea bazei (NET-10).</summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public async Task A_result_too_large_for_the_columns_is_refused_as_invalid()
    {
        var (warehouse, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("MX"), true, "U");
        var error = await Assert.ThrowsAnyAsync<ErpException>(() => Load(warehouse, variants[0], "9000000000000", "9000000000000"));
        Assert.Equal(CoreErrorCodes.ValueTooLarge, error.Code);
    }

    [Fact]
    public async Task A_stock_document_refuses_the_dimensions_warehouses_and_depots_of_another_company()
    {
        var (warehouse, _) = await NewDepot();
        var (_, variants) = await NewItem(Unique("SP"), true, "U");
        var opening = await Reason("OPENING");
        var line = Line(variants[0], "1", "10");
        var document = new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null, warehouse, opening, null, null, null, null, null, [line], null);
        var (connection, other) = (Database.ConnectionString, Database.OtherCompanyId);
        var (center, project) = (await CompanyRows.DimensionAsync(connection, other, "COST_CENTER"), await CompanyRows.DimensionAsync(connection, other, "PROJECT"));
        var (ownCenter, ownProject) = (await CompanyRows.DimensionAsync(connection, Database.CompanyId, "COST_CENTER"),
            await CompanyRows.DimensionAsync(connection, Database.CompanyId, "PROJECT"));
        var depot = await CompanyRows.DepotAsync(connection, other);
        var foreignWarehouse = (await Send(new SaveWarehouse(null, Unique("AF-"), "Gestiunea altei firme", Database.OtherCompanyLocationId, WarehouseKind.Depot,
            ValuationBasis.Cost, null, null, null, null, 1, null, WarehousePurpose.Regular, null), companyId: other)).Id;

        // SP-25 (R115): pe antet si pe linii, nicio referinta a altei firme; ale firmei curente trec.
        SaveStockDocument[] foreign =
        [
            document with { CostCenterId = center }, document with { ProjectId = project }, document with { ToDepotId = depot },
            // La o incarcare, depozitul-sursa de pe antet se ignora; pe bonul de consum e cel folosit.
            document with { DocumentType = StockDocumentTypes.Consumption, FromWarehouseId = warehouse, ToWarehouseId = null, CostCenterId = ownCenter, FromDepotId = depot },
            document with { Lines = [line with { CostCenterId = center }] }, document with { Lines = [line with { ProjectId = project }] },
            document with { Lines = [line with { ToDepotId = depot }] }, document with { Lines = [line with { FromDepotId = depot }] },
            document with { Lines = [line with { ToWarehouseId = foreignWarehouse }] }, document with { Lines = [line with { FromWarehouseId = foreignWarehouse }] },
        ];
        for (var i = 0; i < foreign.Length; i++)
        {
            var error = await Record.ExceptionAsync(() => Send(foreign[i]));
            Assert.True(error is ErpException { Code: "INV_INVALID_REFERENCE" }, $"Cazul {i}: {error?.Message ?? "salvat"}");
        }

        await Send(document with { CostCenterId = ownCenter, ProjectId = ownProject, Lines = [line with { CostCenterId = ownCenter, ProjectId = ownProject }] });
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-A7")]
    [Trait("Regula", "NET-14")]
    public async Task The_estimated_value_of_a_scrap_follows_the_rounding_mode_of_the_company_at_the_approval_threshold()
    {
        // inv.usp_StockDocument_Save, valoarea estimata a descarcarii (R112), comparata cu pragul motivului:
        // suma pe linii a core.fn_RoundAmount(l.Qty * l.UomFactor * ISNULL(c.UnitCost, 0)), costul = CostOnHand / QtyOnHand al gestiunii.
        // Date: articolul ieftin 100 bucati la 1,25 (valoare 125,00, cost mediu 1,25) si articolul scump 1 bucata la 4.999,87. Casarea: 0,1 bucati
        // din cel ieftin (0,1 x 1 x 1,25 = 0,125, jumatate exacta de ban cu cifra dinainte para: 0,13 implicit, 0,12 pe modul 0) si 1 bucata din cel
        // scump (4.999,87, fara rotunjire). Estimarea: 5.000,00 pe modul implicit = pragul SCRAP de 5.000 (cere aprobare), 4.999,99 pe modul 0
        // (sub prag). Pe o singura linie modul 0 nu se vede la prag: 4.999,995 da 5.000,00 pe ambele moduri (cifra dinainte e 9), de aceea doua linii.
        // Tipuri: Qty decimal(19,6) x UomFactor decimal(19,6) = decimal(38,11) (precizie 39, scala 12, redusa la 11); costul SUM(decimal(19,2)) / SUM(decimal(19,6))
        // = decimal(38,6); expresia finala (x costul) e decimal(38,6): 0,1 x 1 x 1,250000 = 0,125000, exact, ajunge intreg in @Value decimal(28,10).
        // Doua ciorne identice (salvarea scrie documentul): prima pe modul implicit, a doua pe modul 0; stocul nu se schimba intre ele.
        var (warehouse, _) = await NewDepot();
        var (_, cheap) = await NewItem(Unique("SCR"), true, "U");
        var (_, dear) = await NewItem(Unique("SCR"), true, "U");
        await Load(warehouse, cheap[0], "100", "1.25");
        await Load(warehouse, dear[0], "1", "4999.87");
        // Presupunerile calculului, din baza: stocul si valoarea fiecarui articol, pragul motivului.
        Assert.Equal((100m, 125m), await Stock(warehouse, cheap[0]));
        Assert.Equal((1m, 4999.87m), await Stock(warehouse, dear[0]));
        var scrap = (await Send(new GetMovementReasons())).Single(r => r.Code == "SCRAP");
        Assert.Equal(5000m, TextDecimal.Parse(scrap.ApprovalThreshold!));

        async Task<byte> Approval()
        {
            var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.Unload, Today, null, null, warehouse, null, null, scrap.Id, null, null, null,
                null, "Degradate la descărcare", [Line(cheap[0], "0.1"), Line(dear[0], "1")], null));
            return (await Send(new GetStockDocument(draft.Id))).ApprovalStatus;
        }

        Assert.Equal((byte)1, await Approval());

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((byte)0, await Approval());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
