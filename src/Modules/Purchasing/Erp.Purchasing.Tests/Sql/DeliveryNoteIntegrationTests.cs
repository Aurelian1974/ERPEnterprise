using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Avizul furnizorului și NIR-ul din aviz pe SQL Server real, cu Stocurile (02.04, A4.1): numărul avizului pe cheie fără spații și cu majuscule (A4-A11), două ciorne de NIR
/// din același aviz, comanda din spatele avizului consumată prin NIR, starea avizului și a comenzii.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DeliveryNoteIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<(PurchaseOrderDetail Order, DeliveryNoteDetail Note, int Supplier, int Warehouse, int Variant)> OrderWithNote(decimal qty = 100m, string docNo = "IC 5530")
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, 2m));
        var saved = await Send(new GenerateSupplierDeliveryNote(await TransactionId("AV-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], docNo, Today, null, null, "B-12-ABC",
            "Vasile Rus", null, null, null));
        return (order, await Send(new GetSupplierDeliveryNote(saved.Id)), supplier, warehouse, variant);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A11")]
    public async Task The_same_supplier_note_number_in_the_same_year_is_refused_ignoring_spaces_and_case()
    {
        var (_, note, supplier, warehouse, variant) = await OrderWithNote();

        Assert.Equal(DeliveryNoteStatus.Arrived, note.Header.Status);
        Assert.StartsWith("AV", note.Header.Number, StringComparison.Ordinal);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND DestDocumentId = @Id AND ConsumptionGroup = 'DELIVER' AND State = 2",
            new { Id = note.Header.Id }));

        var (_, uom) = (0, note.Lines[0].UomId);
        var duplicate = await Refused(() => Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, "ic5530", Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null)));
        Assert.Equal("PURCH_DELIVERY_NOTE_DUPLICATE", duplicate.Code);

        // Un alt număr trece, iar avizul manual (AV-MAN) se poate anula cât nu are NIR.
        var manual = await Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, "IC 5531", Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null));
        await Send(new CancelSupplierDeliveryNote(manual.Id));
        Assert.Equal(DeliveryNoteStatus.Cancelled, (await Send(new GetSupplierDeliveryNote(manual.Id))).Header.Status);
        await Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, "IC 5531", Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null));   // numărul avizului anulat se poate relua
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A11")]
    public async Task Two_drafts_from_the_same_note_see_the_reduced_remainder_and_both_validate_the_note_and_the_order_behind_it()
    {
        var (order, note, _, _, _) = await OrderWithNote();
        var nirAv = await TransactionId("NIR-AV");
        var line = note.Lines[0];

        var first = (await Send(new GenerateGoodsReceipt(nirAv, [NotePick(note.Header.Id, line.Id, 70m)], null, null))).Single();
        Assert.Equal(DeliveryNoteStatus.InReceipt, (await Send(new GetSupplierDeliveryNote(note.Header.Id))).Header.Status);

        // Al doilea NIR vede restul redus (30): 40 depășește (Nucleu 50045), 30 trece.
        Assert.Equal("CORE_LINK_QTY_EXCEEDED", (await Refused(() => Send(new GenerateGoodsReceipt(nirAv, [NotePick(note.Header.Id, line.Id, 40m)], null, null)))).Code);
        var second = (await Send(new GenerateGoodsReceipt(nirAv, [NotePick(note.Header.Id, line.Id, 30m)], null, null))).Single();

        // Un NIR din aviz poartă documentul furnizorului și ambele surse ale liniei (avizul și comanda din spate).
        var draft = await Send(new GetGoodsReceipt(first.Id));
        Assert.Equal((SupplierDocKind.DeliveryNote, "IC 5530"), (draft.Header.SupplierDocKind, draft.Header.SupplierDocNo));
        Assert.Equal(70m, draft.Lines[0].DocQty);
        Assert.Equal(100m, draft.Lines[0].ExpectedQty);
        Assert.Equal([PurchaseDocumentTypes.SupplierDeliveryNote, PurchaseDocumentTypes.PurchaseOrder], draft.Sources.Select(s => s.SourceDocumentType).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State = 1", new { Id = first.Id }));

        // O avizul anulat sau cu NIR legat nu se anulează (53317).
        Assert.Equal("PURCH_DELIVERY_NOTE_HAS_RECEIPT", (await Refused(() => Send(new CancelSupplierDeliveryNote(note.Header.Id)))).Code);

        await Send(new ValidateGoodsReceipt(first.Id));
        Assert.Equal(DeliveryNoteStatus.InReceipt, (await Send(new GetSupplierDeliveryNote(note.Header.Id))).Header.Status);
        Assert.Equal(PurchaseOrderStatus.Confirmed, (await Send(new GetPurchaseOrder(order.Header.Id))).Header.Status);
        await Send(new ValidateGoodsReceipt(second.Id));

        var done = await Send(new GetSupplierDeliveryNote(note.Header.Id));
        Assert.Equal(DeliveryNoteStatus.Received, done.Header.Status);
        Assert.Equal(100m, done.Lines[0].ReceivedBase);
        var closed = await Send(new GetPurchaseOrder(order.Header.Id));
        Assert.Equal(PurchaseOrderStatus.Closed, closed.Header.Status);
        Assert.Equal(100m, closed.Lines[0].ReceivedQty);
    }

    [Fact]
    public async Task The_list_shows_the_state_and_the_received_quantity_and_keeps_only_the_open_notes_on_request()
    {
        var (_, note, supplier, warehouse, variant) = await OrderWithNote(100m, "IC 7001");
        var cancelled = await Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, "IC 7002", Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, note.Lines[0].UomId, 5m, null, null, null, null)], null));
        await Send(new CancelSupplierDeliveryNote(cancelled.Id));
        var receipt = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-AV"), [NotePick(note.Header.Id, note.Lines[0].Id, 70m)], null, null))).Single();
        await Send(new ValidateGoodsReceipt(receipt.Id));

        var all = await Send(new ListSupplierDeliveryNotes(PartnerId: supplier));
        Assert.Equal([(cancelled.Id, "IC 7002", DeliveryNoteStatus.Cancelled, 5m, 0m), (note.Header.Id, "IC 7001", DeliveryNoteStatus.InReceipt, 100m, 70m)],
            all.Select(n => (n.Id, n.SupplierDocNo, n.Status, n.QtyBase, n.ReceivedBase)));

        Assert.Equal([cancelled.Id], (await Send(new ListSupplierDeliveryNotes(DeliveryNoteStatus.Cancelled, supplier))).Select(n => n.Id));
        Assert.Equal([note.Header.Id], (await Send(new ListSupplierDeliveryNotes(PartnerId: supplier, OnlyPending: true))).Select(n => n.Id));
    }

    [Fact]
    public async Task A_short_delivery_keeps_the_order_open_unless_the_remainder_is_closed_at_validation()
    {
        // Lipsa reclamată cere comisie la modul implicit (A4 3.6); testul vizează comanda, nu comisia, deci o oprește.
        Permissions.Add(PurchasingPermissions.SettingsManage);
        await Send(new SaveReceiptSettings(false, true, 0, null, 0m, (await Send(new GetReceiptSettings())).RowVersion));
        var (open, openNote, _, _, _) = await OrderWithNote(100m, "IC 6001");
        var (closed, closedNote, _, _, _) = await OrderWithNote(100m, "IC 6002");
        var nirAv = await TransactionId("NIR-AV");

        // Gestionarul numără 90 din cele 100 de pe aviz: refuzatul nu intră în stoc, iar restul comenzii rămâne deschis.
        var short1 = (await Send(new GenerateGoodsReceipt(nirAv, [NotePick(openNote.Header.Id, openNote.Lines[0].Id, 100m)], null, null))).Single();
        var draft = await Send(new GetGoodsReceipt(short1.Id));
        await Send(new SaveGoodsReceipt(short1.Id, null, draft.Header.PartnerId, null, draft.Header.WarehouseId, draft.Header.ReceiptDate, null, SupplierDocKind.DeliveryNote, "IC 6001",
            Today, null, [CountedLine(draft.Lines[0], 90m, null)], draft.Header.RowVersion));
        var validated = await Send(new ValidateGoodsReceipt(short1.Id));

        Assert.Equal(180m, validated.NetAmountRon);
        var stillOpen = await Send(new GetPurchaseOrder(open.Header.Id));
        Assert.Equal(PurchaseOrderStatus.Confirmed, stillOpen.Header.Status);
        Assert.Equal(90m, stillOpen.Lines[0].ReceivedQty);

        // Cu bifa „închide restul liniei” (și dreptul pe comandă) restul de 10 se închide la validare, iar comanda se închide.
        var short2 = (await Send(new GenerateGoodsReceipt(nirAv, [NotePick(closedNote.Header.Id, closedNote.Lines[0].Id, 100m)], null, null))).Single();
        var draft2 = await Send(new GetGoodsReceipt(short2.Id));
        await Send(new SaveGoodsReceipt(short2.Id, null, draft2.Header.PartnerId, null, draft2.Header.WarehouseId, draft2.Header.ReceiptDate, null, SupplierDocKind.DeliveryNote, "IC 6002",
            Today, null, [CountedLine(draft2.Lines[0], 90m, null) with { CloseSourceRemainder = true }], draft2.Header.RowVersion));
        await Send(new ValidateGoodsReceipt(short2.Id));

        var done = await Send(new GetPurchaseOrder(closed.Header.Id));
        Assert.Equal(PurchaseOrderStatus.Closed, done.Header.Status);
        Assert.Equal(10m, done.Lines[0].ClosedQty);
        Assert.Equal(90m, done.Lines[0].ReceivedQty);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ComandaFurnizorInchisa' AND Payload LIKE @P", new { P = $"%\"orderId\":{closed.Header.Id},%\"reason\":2%" }));
    }
}
