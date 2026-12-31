using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Application.Movements;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Notele de predare si de primire pe SQL Server real (02.05, S2 3.4, 4.2, 4.3, 4.6): o etapa in aceeasi locatie, doua etape prin TRANZIT intre
/// locatii, primirea cu diferentele si rezolvarea lor, starea expeditiei, valoarea firmei neschimbata, stornarea.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TransferIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);

    private async Task<int> NewDepot(int locationId) =>
        (await Send(new SaveWarehouse(null, Unique("TR-"), "Gestiune", locationId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1, null,
            WarehousePurpose.Regular, null))).Id;

    private async Task<int> Transit() => (await Send(new GetWarehouses(Kind: WarehouseKind.Transit))).Warehouses.Single().Id;

    private static StockDocumentLineInput Line(int variant, string qty, string? cost = null) =>
        new(variant, null, qty, "1", cost, null, null, null, null, null, null);

    /// <summary>Utilizatorul are drept numai pe gestiunile date (scope-ul rolului, S1 3.7); fara niciuna = pe toate.</summary>
    private async Task ActAsKeeperOf(params int[] warehouses)
    {
        WarehouseScope = null;
        var scope = new HashSet<int>();
        foreach (var warehouse in warehouses)
        {
            scope.Add((await Send(new GetWarehouse(warehouse))).DimensionValueId);
        }

        WarehouseScope = warehouses.Length == 0 ? null : scope;
    }

    private Task<InventorySaved> SaveTransfer(int from, int to, StockDocumentLineInput line, InventorySaved? existing = null) =>
        Send(new SaveStockDocument(existing?.Id, StockDocumentTypes.TransferNote, Today, null, null, from, null, to, null, null, null, null, null, null, [line],
            existing?.RowVersion));

    private static async Task AssertForbidden(Func<Task> action, string? reason = null)
    {
        var refused = await Assert.ThrowsAsync<ErpException>(action);
        Assert.Equal(CoreErrorCodes.Forbidden, refused.Code);
        if (reason is not null)
        {
            Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
        }
    }

    private static async Task AssertHidden(Func<Task> action) =>
        Assert.Equal("INV_DOCUMENT_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(action)).Code);

    private async Task Load(int warehouse, int variant, string qty, string cost)
    {
        var draft = await SaveLoad(warehouse, Line(variant, qty, cost));
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
    }

    private async Task<InventorySaved> SaveLoad(int warehouse, StockDocumentLineInput line)
    {
        var reason = (await Send(new GetMovementReasons())).Single(r => r.Code == "OPENING").Id;
        return await Send(new SaveStockDocument(null, StockDocumentTypes.Load, Today, null, null, null, null, warehouse, reason, null, null, null, null,
            null, [line], null));
    }

    private async Task<StockDocumentDto> Transfer(int from, int to, int variant, string qty)
    {
        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.TransferNote, Today, null, null, from, null, to, null, null, null, null, null,
            null, [Line(variant, qty)], null));
        var validated = await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        return await Send(new GetStockDocument(validated.Id));
    }

    private Task<(decimal Qty, decimal Cost)> Stock(int warehouse, int variant) =>
        Query<(decimal, decimal)>("SELECT ISNULL(SUM(QtyOnHand), 0), ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant });

    private Task<decimal> CompanyValue(int variant) =>
        Query<decimal>("SELECT ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE CompanyId = @C AND ItemVariantId = @V", new { C = Database.CompanyId, V = variant });

    private Task<decimal> CompanyQty(int variant) =>
        Query<decimal>("SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE CompanyId = @C AND ItemVariantId = @V", new { C = Database.CompanyId, V = variant });

    private async Task<StockDocumentDto> Receive(int shipmentId, Func<StockDocumentLineDto, ReceiptLineInput> line)
    {
        var created = await Send(new CreateReceiptFromShipment(shipmentId, Today));
        var receipt = await Send(new GetStockDocument(created.Id));
        var saved = await Send(new SaveReceipt(created.Id, null, receipt.Lines.Select(line).ToList(), created.RowVersion));
        var validated = await Send(new ValidateStockDocument(created.Id, saved.RowVersion));
        return await Send(new GetStockDocument(validated.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-4.2")]
    public async Task A_transfer_in_the_same_location_moves_the_stock_in_one_stage_at_the_issuing_cost()
    {
        var a = await NewDepot(Database.ClujDepotId);
        var b = await NewDepot(Database.ClujDepotId);
        var (_, variants) = await NewItem(Unique("T1"), true, "U");
        await Load(a, variants[0], "10", "3");

        var note = await Transfer(a, b, variants[0], "4");

        Assert.Equal(((byte?)1, (int?)null), (note.TransferMode, note.TransitShipmentId));
        Assert.Equal((6m, 18m), await Stock(a, variants[0]));
        Assert.Equal((4m, 12m), await Stock(b, variants[0]));
        var same = await Assert.ThrowsAsync<ErpException>(() => Transfer(a, a, variants[0], "1"));
        Assert.Equal("INV_WAREHOUSE_PAIR_INVALID", same.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-A5")]
    [Trait("Criteriu", "02.05-S2-A6")]
    public async Task A_transfer_between_locations_goes_through_transit_and_a_charged_shortage_closes_the_shipment()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var transit = await Transit();
        var (_, variants) = await NewItem(Unique("T2"), true, "U");
        await Load(cluj, variants[0], "100", "2.5");
        var value = await CompanyValue(variants[0]);

        var note = await Transfer(cluj, ploiesti, variants[0], "50");
        Assert.Equal((byte?)2, note.TransferMode);
        Assert.Equal((50m, 125m), await Stock(transit, variants[0]));
        Assert.Equal(value, await CompanyValue(variants[0]));
        var shipment = Assert.Single(await Send(new GetTransitShipments(ploiesti)));
        Assert.Equal(((byte)1, note.Id), (shipment.Status, shipment.NpDocumentId));

        var tooMuch = await Assert.ThrowsAsync<ErpException>(async () =>
        {
            var created = await Send(new CreateReceiptFromShipment(shipment.Id, Today));
            var receipt = await Send(new GetStockDocument(created.Id));
            await Send(new SaveReceipt(created.Id, null, [new ReceiptLineInput(receipt.Lines.Single().Id, "51", null)], created.RowVersion));
        });
        Assert.Equal("INV_RECEIPT_EXCEEDS_SHIPMENT", tooMuch.Code);
        // Ciorna ramasa se regaseste din expeditia ei (R240); alta nu se poate crea.
        var left = Assert.Single(await Send(new GetTransitShipments(ploiesti))).DraftReceiptId;
        Assert.Equal(shipment.Id, (await Send(new GetStockDocument(left!.Value))).TransitShipmentId);
        var second = await Assert.ThrowsAsync<ErpException>(() => Send(new CreateReceiptFromShipment(shipment.Id, Today)));
        Assert.Equal("INV_TRANSFER_MODE_MISMATCH", second.Code);
        var drafts = await Send(new GetStockDocuments(StockDocumentTypes.ReceiptNote, 1));
        foreach (var draft in drafts)
        {
            await Send(new CancelStockDocument(draft.Id, (await Send(new GetStockDocument(draft.Id))).RowVersion));
        }

        Assert.Null(Assert.Single(await Send(new GetTransitShipments(ploiesti))).DraftReceiptId);
        var received = await Receive(shipment.Id, l => new ReceiptLineInput(l.Id, "26", 3));
        Assert.Equal("26", received.Lines.Single().ReceivedQtyBase);
        Assert.Equal((26m, 65m), await Stock(ploiesti, variants[0]));
        Assert.Equal((0m, 0m), await Stock(transit, variants[0]));
        Assert.Equal(4, (await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == shipment.Id).Status);
        Assert.Null((await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == shipment.Id).DraftReceiptId);
        Assert.Equal(-24m, await Query<decimal>("""
            SELECT SUM(m.QtyBase) FROM inv.StockMovement AS m JOIN inv.MovementReason AS r ON r.Id = m.ReasonId
            WHERE m.SourceModule = 'inv-diff' AND m.SourceDocumentId = @Id AND r.Code = 'SHORTAGE_CHARGED'
            """, new { received.Id }));
        Assert.Empty(await Send(new GetTransitShipments(ploiesti)));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.4")]
    public async Task Partial_receipts_returns_and_surpluses_are_resolved_until_the_shipment_is_received()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var transit = await Transit();
        var (_, variants) = await NewItem(Unique("T3"), true, "A", "B");
        await Load(cluj, variants[0], "30", "4");
        await Load(cluj, variants[1], "10", "1");

        var draft = await Send(new SaveStockDocument(null, StockDocumentTypes.TransferNote, Today, null, null, cluj, null, ploiesti, null, null, null, null,
            null, null, [Line(variants[0], "20"), Line(variants[1], "10")], null));
        var note = await Send(new GetStockDocument((await Send(new ValidateStockDocument(draft.Id, draft.RowVersion))).Id));
        var shipmentId = note.TransitShipmentId!.Value;

        // Prima primire: 15 din 20 (5 raman in tranzit) si 12 din 10 (plus 2).
        await Receive(shipmentId, l => l.ItemVariantId == variants[0] ? new ReceiptLineInput(l.Id, "15", 1) : new ReceiptLineInput(l.Id, "12", 5));
        Assert.Equal(2, (await Send(new GetTransitShipments(ploiesti))).Single(s => s.Id == shipmentId).Status);
        Assert.Equal((5m, 20m), await Stock(transit, variants[0]));
        Assert.Equal((12m, 12m), await Stock(ploiesti, variants[1]));

        // A doua primire: restul de 5 se returneaza expeditorului.
        var second = await Receive(shipmentId, l => new ReceiptLineInput(l.Id, "0", 2));
        Assert.Single(second.Lines);
        Assert.Equal((15m, 60m), await Stock(cluj, variants[0]));
        Assert.Equal((0m, 0m), await Stock(transit, variants[0]));
        Assert.Equal(4, (await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == shipmentId).Status);
        var noRest = await Assert.ThrowsAsync<ErpException>(() => Send(new CreateReceiptFromShipment(shipmentId, Today)));
        Assert.Equal("INV_REVERSAL_INVALID", noRest.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-4.6")]
    public async Task A_shipped_transfer_is_reversed_only_before_any_receipt()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var (_, variants) = await NewItem(Unique("T4"), true, "U");
        await Load(cluj, variants[0], "10", "5");

        var first = await Transfer(cluj, ploiesti, variants[0], "4");
        await Send(new ReverseStockDocument(first.Id, null, first.RowVersion));
        Assert.Equal((10m, 50m), await Stock(cluj, variants[0]));
        Assert.Equal(5, (await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.NpDocumentId == first.Id).Status);

        var second = await Transfer(cluj, ploiesti, variants[0], "4");
        await Receive(second.TransitShipmentId!.Value, l => new ReceiptLineInput(l.Id, "4", null));
        var late = await Assert.ThrowsAsync<ErpException>(async () =>
            await Send(new ReverseStockDocument(second.Id, null, (await Send(new GetStockDocument(second.Id))).RowVersion)));
        Assert.Equal("INV_REVERSAL_INVALID", late.Code);
        Assert.Equal((4m, 20m), await Stock(ploiesti, variants[0]));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-4.6")]
    public async Task Reversing_a_transfer_cancels_its_draft_receipt_which_can_no_longer_take_the_goods_of_another_shipment()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var transit = await Transit();
        var (_, variants) = await NewItem(Unique("T5"), true, "U");
        await Load(cluj, variants[0], "10", "5");
        var first = await Transfer(cluj, ploiesti, variants[0], "4");
        var other = await Transfer(cluj, ploiesti, variants[0], "4");
        var draft = await Send(new CreateReceiptFromShipment(first.TransitShipmentId!.Value, Today));
        var otherDraft = await Send(new CreateReceiptFromShipment(other.TransitShipmentId!.Value, Today));

        // Nota celeilalte expeditii, blocata de validarea ei, nu tine stornarea pe loc (SP-16).
        await using (var validating = new SqlConnection(Database.ConnectionString))
        {
            await validating.OpenAsync(Ct);
            await using var transaction = (SqlTransaction)await validating.BeginTransactionAsync(Ct);
            await validating.ExecuteAsync("SELECT Id FROM inv.StockDocument WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id", new { otherDraft.Id }, transaction);
            await Send(new ReverseStockDocument(first.Id, null, first.RowVersion)).WaitAsync(TimeSpan.FromSeconds(15), Ct);
        }

        var receipt = await Send(new GetStockDocument(draft.Id));
        Assert.Equal((byte)4, receipt.Status);
        Assert.Contains($"\"ReversedTransferId\":{first.Id}", await Query<string>(
            "SELECT Changes FROM core.AuditEntry WHERE Action = N'Inv.StockDocument.Reverse' AND EntityType = 'Inv.StockDocument' AND EntityId = @Id", new { draft.Id }),
            StringComparison.OrdinalIgnoreCase);
        var closed = (await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == first.TransitShipmentId);
        Assert.Equal(((byte)5, (int?)null), (closed.Status, closed.DraftReceiptId));

        // Ciorna ramasa dintr-o stornare de dinainte de aceasta regula: nu se mai valideaza peste marfa celeilalte expeditii, dar se vede si se anuleaza.
        await Query<int>("UPDATE inv.StockDocument SET Status = 1 WHERE Id = @Id; SELECT 1", new { draft.Id });
        Assert.Equal(draft.Id, (await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == first.TransitShipmentId).DraftReceiptId);
        var orphan = await Send(new GetStockDocument(draft.Id));
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateStockDocument(draft.Id, orphan.RowVersion)));
        Assert.Equal("INV_REVERSAL_INVALID", refused.Code);
        Assert.Equal((4m, 20m), await Stock(transit, variants[0]));
        await Send(new CancelStockDocument(draft.Id, orphan.RowVersion));
        Assert.Null((await Send(new GetTransitShipments(ploiesti, false))).Single(s => s.Id == first.TransitShipmentId).DraftReceiptId);

        // Nota celeilalte expeditii ramane neatinsa si se valideaza.
        await Send(new ValidateStockDocument(otherDraft.Id, otherDraft.RowVersion));
        Assert.Equal((0m, 0m), await Stock(transit, variants[0]));
        Assert.Equal((4m, 20m), await Stock(ploiesti, variants[0]));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.4")]
    public async Task The_receiving_keeper_cancels_the_draft_receipt_and_the_issuing_one_does_not()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var (_, variants) = await NewItem(Unique("T7"), true, "U");
        await Load(cluj, variants[0], "10", "5");
        var note = await Transfer(cluj, ploiesti, variants[0], "4");
        var issuing = (await Send(new GetWarehouse(cluj))).DimensionValueId;
        var receiving = (await Send(new GetWarehouse(ploiesti))).DimensionValueId;

        // Vede documentele tuturor gestiunilor, dar lucreaza numai pe a lui.
        EverywherePermissions.Add(InventoryPermissions.DocumentView);
        WarehouseScope = [receiving];
        var first = await Send(new CreateReceiptFromShipment(note.TransitShipmentId!.Value, Today));
        await Send(new CancelStockDocument(first.Id, first.RowVersion));
        Assert.Equal((byte)4, (await Send(new GetStockDocument(first.Id))).Status);

        var second = await Send(new CreateReceiptFromShipment(note.TransitShipmentId.Value, Today));
        WarehouseScope = [issuing];
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new CancelStockDocument(second.Id, second.RowVersion)));
        Assert.Equal(CoreErrorCodes.Forbidden, refused.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.4")]
    [Trait("Criteriu", "02.05-S1-A5")]
    public async Task Each_keeper_sees_and_works_only_their_own_note_of_a_two_stage_transfer()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var stranger = await NewDepot(Database.PloiestiId);
        var (_, variants) = await NewItem(Unique("T8"), true, "U");
        await Load(cluj, variants[0], "20", "5");

        // Cine preda: ciorna, modificarea ei, anularea si validarea, fara drept pe gestiunea care primeste.
        await ActAsKeeperOf(cluj);
        var cancelled = await SaveTransfer(cluj, ploiesti, Line(variants[0], "1"));
        await Send(new CancelStockDocument(cancelled.Id, cancelled.RowVersion));
        var draft = await SaveTransfer(cluj, ploiesti, Line(variants[0], "4"));
        draft = await SaveTransfer(cluj, ploiesti, Line(variants[0], "10"), draft);
        Assert.Contains(await Send(new GetStockDocuments(StockDocumentTypes.TransferNote)), d => d.Id == draft.Id);

        // Cine primeste nu vede nota de predare si nu o lucreaza.
        await ActAsKeeperOf(ploiesti);
        Assert.DoesNotContain(await Send(new GetStockDocuments(StockDocumentTypes.TransferNote)), d => d.Id == draft.Id);
        await AssertHidden(() => Send(new GetStockDocument(draft.Id)));
        await AssertHidden(() => Send(new ValidateStockDocument(draft.Id, draft.RowVersion)));
        await AssertHidden(() => SaveTransfer(ploiesti, cluj, Line(variants[0], "10"), draft));

        await ActAsKeeperOf(cluj);
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        var note = await Send(new GetStockDocument(draft.Id));
        var shipmentId = note.TransitShipmentId!.Value;
        async Task<TransitShipmentDto?> Shipment() => (await Send(new GetTransitShipments(OpenOnly: false))).SingleOrDefault(s => s.Id == shipmentId);

        // Cine a predat vede expeditia si starea ei, dar nu o primeste.
        Assert.Equal(((byte)1, false, (int?)null), await Shipment() is { } sent ? (sent.Status, sent.CanReceive, sent.DraftReceiptId) : default);
        await AssertForbidden(() => Send(new CreateReceiptFromShipment(shipmentId, Today)));

        // Cine primeste: nota de primire creata, redeschisa din expeditie, salvata si validata, fara drept pe TRANZIT sau pe gestiunea care a predat.
        await ActAsKeeperOf(ploiesti);
        Assert.True((await Shipment())!.CanReceive);
        // Fara dreptul de editare, expeditia se vede, dar nu se primeste (R249).
        Permissions.Remove(InventoryPermissions.TransferEdit);
        Assert.False((await Shipment())!.CanReceive);
        await AssertForbidden(() => Send(new CreateReceiptFromShipment(shipmentId, Today)));
        Permissions.Add(InventoryPermissions.TransferEdit);
        var receipt = await Send(new CreateReceiptFromShipment(shipmentId, Today));
        Assert.Equal(receipt.Id, (await Shipment())!.DraftReceiptId);
        Assert.Contains(await Send(new GetStockDocuments(StockDocumentTypes.ReceiptNote)), d => d.Id == receipt.Id);
        var opened = await Send(new GetStockDocument(receipt.Id));
        var line = opened.Lines.Single().Id;

        await ActAsKeeperOf(cluj);
        Assert.Null((await Shipment())!.DraftReceiptId);
        Assert.DoesNotContain(await Send(new GetStockDocuments(StockDocumentTypes.ReceiptNote)), d => d.Id == receipt.Id);
        await AssertHidden(() => Send(new GetStockDocument(receipt.Id)));
        await AssertHidden(() => Send(new SaveReceipt(receipt.Id, null, [new ReceiptLineInput(line, "10", null)], receipt.RowVersion)));
        await AssertHidden(() => Send(new CancelStockDocument(receipt.Id, receipt.RowVersion)));
        await AssertHidden(() => Send(new ValidateStockDocument(receipt.Id, receipt.RowVersion)));

        // O gestiune straina de transfer nu vede nici expeditia.
        await ActAsKeeperOf(stranger);
        Assert.Null(await Shipment());
        await AssertHidden(() => Send(new CreateReceiptFromShipment(shipmentId, Today)));

        await ActAsKeeperOf(ploiesti);
        var saved = await Send(new SaveReceipt(receipt.Id, null, [new ReceiptLineInput(line, "8", 2)], receipt.RowVersion));
        await Send(new ValidateStockDocument(receipt.Id, saved.RowVersion));
        Assert.Equal((8m, 40m), await Stock(ploiesti, variants[0]));

        // Cele 2 bucati returnate sunt in gestiunea care a predat, iar miscarea lor se vede in registrul ei.
        Assert.Equal((12m, 60m), await Stock(cluj, variants[0]));
        await ActAsKeeperOf(cluj);
        Assert.Equal((byte)4, (await Shipment())!.Status);
        Assert.Contains(await Send(new GetStockMovements(cluj, variants[0])), m => m.QtyBase == "2");
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-3.4")]
    public async Task A_one_stage_transfer_is_prepared_by_the_issuing_keeper_and_validated_and_reversed_with_rights_on_both_warehouses()
    {
        var a = await NewDepot(Database.ClujDepotId);
        var b = await NewDepot(Database.ClujDepotId);
        var (_, variants) = await NewItem(Unique("T9"), true, "U");
        await Load(a, variants[0], "10", "3");

        await ActAsKeeperOf(a);
        var draft = await SaveTransfer(a, b, Line(variants[0], "4"));
        await AssertForbidden(() => Send(new ValidateStockDocument(draft.Id, draft.RowVersion)), "ambele gestiuni");
        Assert.Equal((10m, 30m), await Stock(a, variants[0]));

        await ActAsKeeperOf(a, b);
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        Assert.Equal((4m, 12m), await Stock(b, variants[0]));

        // Stornarea scoate marfa din gestiunea care a primit-o: cere aceleasi drepturi.
        await ActAsKeeperOf(a);
        var note = await Send(new GetStockDocument(draft.Id));
        Assert.Equal((byte?)1, note.TransferMode);
        await AssertForbidden(() => Send(new ReverseStockDocument(note.Id, null, note.RowVersion)), "ambele gestiuni");
        await ActAsKeeperOf(a, b);
        await Send(new ReverseStockDocument(note.Id, null, note.RowVersion));
        Assert.Equal((10m, 30m), await Stock(a, variants[0]));

        // Linia care intra intr-o a treia gestiune cere dreptul si pe ea, la validare si la stornare.
        var third = await NewDepot(Database.ClujDepotId);
        await ActAsKeeperOf(a, b);
        draft = await SaveTransfer(a, b, Line(variants[0], "2") with { ToWarehouseId = third });
        await AssertForbidden(() => Send(new ValidateStockDocument(draft.Id, draft.RowVersion)), "ambele gestiuni");
        await ActAsKeeperOf(a, b, third);
        await Send(new ValidateStockDocument(draft.Id, draft.RowVersion));
        Assert.Equal((2m, 6m), await Stock(third, variants[0]));
        await ActAsKeeperOf(a, b);
        note = await Send(new GetStockDocument(draft.Id));
        await AssertForbidden(() => Send(new ReverseStockDocument(note.Id, null, note.RowVersion)), "ambele gestiuni");
        Assert.Equal((2m, 6m), await Stock(third, variants[0]));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-4.6")]
    public async Task The_issuing_keeper_reverses_a_shipped_transfer_without_rights_on_the_receiving_warehouse()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var (_, variants) = await NewItem(Unique("TA"), true, "U");
        await Load(cluj, variants[0], "10", "5");
        var note = await Transfer(cluj, ploiesti, variants[0], "4");
        var receipt = await Send(new CreateReceiptFromShipment(note.TransitShipmentId!.Value, Today));

        await ActAsKeeperOf(ploiesti);
        await AssertHidden(() => Send(new ReverseStockDocument(note.Id, null, note.RowVersion)));
        await ActAsKeeperOf(cluj);
        await Send(new ReverseStockDocument(note.Id, null, note.RowVersion));
        Assert.Equal((10m, 50m), await Stock(cluj, variants[0]));

        // Nota de primire inceputa se anuleaza odata cu stornarea, desi cine a predat nu o vede.
        await ActAsKeeperOf(ploiesti);
        Assert.Equal((byte)4, (await Send(new GetStockDocument(receipt.Id))).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S1-3.7")]
    public async Task The_issuing_keeper_chooses_any_active_warehouse_of_the_company_as_destination()
    {
        var mine = await NewDepot(Database.ClujDepotId);
        var other = await NewDepot(Database.PloiestiId);
        var closed = await NewDepot(Database.PloiestiId);
        await Send(new DeactivateWarehouse(closed, (await Send(new GetWarehouse(closed))).RowVersion));
        var transit = await Transit();

        await ActAsKeeperOf(mine);
        Assert.DoesNotContain((await Send(new GetWarehouses())).Warehouses, w => w.Id == other);
        var destinations = (await Send(new GetTransferDestinations())).Select(w => w.Id).ToList();
        Assert.Contains(mine, destinations);
        Assert.Contains(other, destinations);
        Assert.DoesNotContain(closed, destinations);
        Assert.DoesNotContain(transit, destinations);
        Assert.Empty(await Send(new GetTransferDestinations(), companyId: Database.OtherCompanyId));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S1-A5")]
    public async Task The_warehouse_given_on_a_line_needs_the_same_right_as_the_one_of_the_document()
    {
        var mine = await NewDepot(Database.ClujDepotId);
        var other = await NewDepot(Database.ClujDepotId);
        var receiving = await NewDepot(Database.PloiestiId);
        var receivingToo = await NewDepot(Database.PloiestiId);
        var (_, variants) = await NewItem(Unique("TB"), true, "U");
        await Load(mine, variants[0], "10", "5");
        await Load(other, variants[0], "10", "5");
        var reason = (await Send(new GetMovementReasons())).Single(r => r.Code == "PROTOCOL").Id;
        var fromOther = Line(variants[0], "1") with { FromWarehouseId = other };
        Task<InventorySaved> Unload(StockDocumentLineInput line, InventorySaved? existing = null) => Send(new SaveStockDocument(existing?.Id,
            StockDocumentTypes.Unload, Today, null, null, mine, null, null, reason, null, null, null, null, null, [line], existing?.RowVersion));

        // Descarcarea, incarcarea si nota de predare din gestiunea proprie, cu linia din alta: nici salvate, nici validate.
        await ActAsKeeperOf(mine);
        await AssertForbidden(() => Unload(fromOther));
        await AssertForbidden(() => SaveLoad(mine, Line(variants[0], "1", "5") with { ToWarehouseId = other }));
        await AssertForbidden(() => SaveTransfer(mine, receiving, fromOther));
        await ActAsKeeperOf();
        var unload = await Unload(fromOther);
        var transfer = await SaveTransfer(mine, receiving, fromOther);
        Permissions.Add(InventoryPermissions.LoadUnloadApprove);
        await ActAsKeeperOf(mine);
        // Ciorna cu linia din alta gestiune nu se poate nici rescrie cu linii din gestiunea proprie.
        await AssertForbidden(() => Unload(Line(variants[0], "1"), unload));
        await AssertForbidden(() => Send(new ApproveStockDocument(unload.Id, true, null, unload.RowVersion)));
        await AssertForbidden(() => Send(new ValidateStockDocument(unload.Id, unload.RowVersion)));
        await AssertForbidden(() => Send(new CancelStockDocument(unload.Id, unload.RowVersion)));
        await AssertForbidden(() => Send(new ValidateStockDocument(transfer.Id, transfer.RowVersion)));
        Assert.Equal((10m, 50m), await Stock(other, variants[0]));
        await ActAsKeeperOf();
        var validated = await Send(new ValidateStockDocument(unload.Id, unload.RowVersion));
        await ActAsKeeperOf(mine);
        await AssertForbidden(() => Send(new ReverseStockDocument(validated.Id, null, validated.RowVersion)));
        Assert.Equal((9m, 45m), await Stock(other, variants[0]));

        // Destinatia de pe linie nu cere drept la predare, dar o cere la primire; refuzul nu lasa o ciorna in urma.
        var note = await SaveTransfer(mine, receiving, Line(variants[0], "2") with { ToWarehouseId = receivingToo });
        await Send(new ValidateStockDocument(note.Id, note.RowVersion));
        var shipmentId = (await Send(new GetStockDocument(note.Id))).TransitShipmentId!.Value;
        await ActAsKeeperOf(receiving);
        await AssertForbidden(() => Send(new CreateReceiptFromShipment(shipmentId, Today)));
        Assert.Null((await Send(new GetTransitShipments(receiving))).Single(s => s.Id == shipmentId).DraftReceiptId);
        await ActAsKeeperOf(receiving, receivingToo);
        var receipt = await Send(new CreateReceiptFromShipment(shipmentId, Today));
        await ActAsKeeperOf(receiving);
        var receiptLine = (await Send(new GetStockDocument(receipt.Id))).Lines.Single().Id;
        await AssertForbidden(() => Send(new SaveReceipt(receipt.Id, null, [new ReceiptLineInput(receiptLine, "1", 1)], receipt.RowVersion)));
        await AssertForbidden(() => Send(new ValidateStockDocument(receipt.Id, receipt.RowVersion)));
        Assert.Equal((0m, 0m), await Stock(receivingToo, variants[0]));
        await ActAsKeeperOf(receiving, receivingToo);
        await Send(new ValidateStockDocument(receipt.Id, receipt.RowVersion));
        Assert.Equal((2m, 10m), await Stock(receivingToo, variants[0]));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-4.6")]
    public async Task A_reversal_and_a_receipt_at_the_same_moment_leave_only_one_of_them()
    {
        var cluj = await NewDepot(Database.ClujDepotId);
        var ploiesti = await NewDepot(Database.PloiestiId);
        var transit = await Transit();
        var (_, variants) = await NewItem(Unique("T6"), true, "U");
        await Load(cluj, variants[0], "20", "5");
        await Transfer(cluj, ploiesti, variants[0], "4");
        for (var round = 0; round < 3; round++)
        {
            var note = await Transfer(cluj, ploiesti, variants[0], "4");
            var receipt = await Send(new CreateReceiptFromShipment(note.TransitShipmentId!.Value, Today));

            var refusals = await Task.WhenAll(Refusal(() => Send(new ReverseStockDocument(note.Id, null, note.RowVersion))),
                Refusal(() => Send(new ValidateStockDocument(receipt.Id, receipt.RowVersion))));

            // Marfa primei expeditii ramane in tranzit: nici stornarea, nici primirea nu o ating.
            // Refuzul e unul de business, nu „resursa ocupata” dupa deadlock-uri repetate.
            Assert.Single(refusals, r => r is null);
            Assert.Contains(refusals, r => r is "INV_DOCUMENT_CONCURRENCY" or "INV_REVERSAL_INVALID");
            Assert.Equal((4m, 20m), await Stock(transit, variants[0]));
            Assert.Equal((20m, 100m), (await CompanyQty(variants[0]), await CompanyValue(variants[0])));
        }

        static async Task<string?> Refusal(Func<Task> action)
        {
            try
            {
                await action();
                return null;
            }
            catch (ErpException e)
            {
                return e.Code;
            }
        }
    }
}
