using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Stornarea NIR-ului pe SQL Server real, cu Stocurile (02.04, A4.3, 4.10): NIR de stornare cu număr nou, stocul stornat la cost, restul comenzii refăcut și comanda închisă automat
/// redeschisă, refuzul pentru NIR facturat (53310) sau cu retur (53311) și stornarea parțială pe linii (A4-A8).
/// </summary>
[Trait("Category", "Integration")]
public sealed class GoodsReceiptReversalIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<GoodsReceiptDetail> Receipt(long id) => await Send(new GetGoodsReceipt(id));

    private async Task<decimal> OnHand(int warehouse, int variant) =>
        await Query<decimal>("SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = warehouse, V = variant });

    /// <summary>Comanda cu o linie, NIR-ul din ea numărat și validat (cu avizul „IC 5530” al furnizorului).</summary>
    private async Task<(PurchaseOrderDetail Order, GoodsReceiptDetail Receipt, int Warehouse, int Variant)> ValidatedReceipt(decimal qty = 100m, decimal price = 2m)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var generated = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        var draft = await Receipt(generated.Single().Id);
        await SaveCounted(draft, qty);
        await Send(new ValidateGoodsReceipt(draft.Header.Id));
        return (order, await Receipt(draft.Header.Id), warehouse, variant);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A8")]
    public async Task Reversing_an_uninvoiced_receipt_creates_the_reversal_receipt_reverses_the_stock_and_reopens_the_order()
    {
        var (order, receipt, warehouse, variant) = await ValidatedReceipt();
        Assert.Equal(100m, await OnHand(warehouse, variant));
        Assert.Equal(PurchaseOrderStatus.Closed, (await Send(new GetPurchaseOrder(order.Header.Id))).Header.Status);

        var reversed = await Send(new ReverseGoodsReceipt(receipt.Header.Id, null, null, "Gestiune greșită"));

        // NIR-ul de stornare: număr nou din seria NIR, cantități pozitive, legat de original; originalul trece în „Stornat”.
        Assert.True(reversed.FullyReversed);
        Assert.NotEqual(receipt.Header.Number, reversed.Number);
        Assert.StartsWith("NIR", reversed.Number, StringComparison.Ordinal);
        var reversal = await Receipt(reversed.ReversalId);
        Assert.Equal((true, GoodsReceiptStatus.Validated, receipt.Header.Id), (reversal.Header.IsReversal, reversal.Header.Status, reversal.Header.ReversalOfId));
        Assert.Equal(100m, reversal.Lines.Single().AcceptedQty);
        Assert.Equal(receipt.Header.NetAmountRon, reversal.Header.NetAmountRon);
        var original = await Receipt(receipt.Header.Id);
        Assert.Equal((GoodsReceiptStatus.Reversed, reversed.ReversalId), (original.Header.Status, original.Header.ReversedById));
        Assert.True(original.Lines.Single().IsReversed);

        // Stocul s-a întors la zero, la costul NIR-ului; rândul de urmărire al stornării poartă mișcarea de stornare.
        Assert.Equal(0m, await OnHand(warehouse, variant));
        Assert.Single(reversed.StockMovementIds);
        Assert.Equal(reversed.StockMovementIds, reversal.Tracking.Select(t => t.StockMovementId!.Value).ToList());

        // Legăturile originalului sunt inactive, restul comenzii e înapoi, iar comanda închisă automat s-a redeschis.
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State <> 0", new { Id = receipt.Header.Id }));
        Assert.Equal(PurchaseOrderStatus.Confirmed, (await Send(new GetPurchaseOrder(order.Header.Id))).Header.Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRStornata' AND Payload LIKE @P", new { P = $"%\"receiptId\":{receipt.Header.Id},%" }));

        // Pe drumul documentelor, NIR-ul stornat apare anulat văzut din comandă, iar comanda, văzută din NIR, nu.
        Assert.True(Assert.Single((await Send(new GetDocumentTrace(PurchaseDocumentTypes.PurchaseOrder, order.Header.Id))).Nodes,
            n => n.DocumentType == PurchaseDocumentTypes.GoodsReceipt && n.DocumentId == receipt.Header.Id).IsCancelled);
        Assert.False(Assert.Single((await Send(new GetDocumentTrace(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id))).Nodes,
            n => n.DocumentType == PurchaseDocumentTypes.PurchaseOrder).IsCancelled);

        // Nu mai apare ca recepționat și nefacturat, iar al doilea NIR poate prelua din nou toată cantitatea comenzii.
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == receipt.Header.Id || r.DocumentId == reversed.ReversalId);
        Assert.Single(await Send(new GenerateGoodsReceipt(await TransactionId("NIR-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 100m)], null, null)));

        // Un NIR stornat sau cel de stornare nu se mai storneaza.
        Assert.Equal("PURCH_RECEIPT_NOT_EDITABLE", (await Refused(() => Send(new ReverseGoodsReceipt(receipt.Header.Id, null, null, null)))).Code);
        Assert.Equal("PURCH_RECEIPT_NOT_EDITABLE", (await Refused(() => Send(new ReverseGoodsReceipt(reversed.ReversalId, null, null, null)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A8")]
    public async Task A_receipt_with_an_invoice_or_a_return_linked_is_not_reversed_and_changes_nothing()
    {
        var (_, invoiced, _, _) = await ValidatedReceipt();
        await LinkTo(invoiced, "INVOICE");
        var refusedInvoice = await Refused(() => Send(new ReverseGoodsReceipt(invoiced.Header.Id, null, null, null)));
        Assert.Equal("PURCH_RECEIPT_REVERSAL_INVOICED", refusedInvoice.Code);

        var (_, returned, _, _) = await ValidatedReceipt();
        await LinkTo(returned, "RETURN");
        Assert.Equal("PURCH_RECEIPT_REVERSAL_RETURNED", (await Refused(() => Send(new ReverseGoodsReceipt(returned.Header.Id, null, null, null)))).Code);
        Assert.Equal(GoodsReceiptStatus.Validated, (await Receipt(returned.Header.Id)).Header.Status);

    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A8")]
    public async Task A_partial_reversal_reverses_only_the_chosen_lines_and_leaves_the_original_validated()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (a, uom) = await NewStockItem();
        var (b, _) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(a, uom, 10m, 5m), OrderLine(b, uom, 20m, 3m));
        var generated = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-CF"),
            [OrderPick(order.Header.Id, order.Lines[0].Id, 10m), OrderPick(order.Header.Id, order.Lines[1].Id, 20m)], null, null));
        var draft = await Receipt(generated.Single().Id);
        await SaveCounted(draft, 10m, null, CountedLine(draft.Lines[1], 20m));
        Permissions.UnionWith([PurchasingPermissions.DashboardView, PurchasingPermissions.ReportView]);
        var none = (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon;
        await Send(new ValidateGoodsReceipt(draft.Header.Id));
        var receipt = await Receipt(draft.Header.Id);

        var reversed = await Send(new ReverseGoodsReceipt(receipt.Header.Id, [receipt.Lines[1].Id], null, null));

        Assert.False(reversed.FullyReversed);
        var original = await Receipt(receipt.Header.Id);
        Assert.Equal(GoodsReceiptStatus.Validated, original.Header.Status);
        Assert.Equal([false, true], original.Lines.Select(l => l.IsReversed).ToList());
        Assert.Equal((10m, 0m), (await OnHand(warehouse, a), await OnHand(warehouse, b)));
        var reversal = await Receipt(reversed.ReversalId);
        Assert.Equal(60m, reversal.Header.NetAmountRon);
        Assert.Equal(20m, reversal.Lines.Single().AcceptedQty);

        // Linia stornată nu mai așteaptă factură (R218): tabloul de bord numără numai linia rămasă, iar după factura ei NIR-ul e facturat 100% și nu mai e „nefacturat”.
        async Task<(decimal, string?, decimal, decimal, decimal)> Waiting() => ((await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon - none,
            (await Send(new GetDocumentTrace(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id))).Nodes.Single(n => n.Depth == 0).Pending,
            (await Send(new ListGoodsReceipts(null, supplier, null, null, null))).Single(r => r.Id == receipt.Header.Id).InvoicedPct,
            (await Send(new GetGoodsReceiptsToday())).Recent.Single(r => r.Id == receipt.Header.Id).InvoicedPct,
            (await WithService<IGoodsReceiptReader, GoodsReceiptSummaryDto?>(r => r.GetAsync(receipt.Header.Id, Ct)))!.InvoicedPct);
        Assert.Equal((50m, "NOT_INVOICED", 0m, 0m, 0m), await Waiting());
        await LinkTo(receipt, "INVOICE", receipt.Lines[0].Id);
        Assert.Equal((0m, null, 100m, 100m, 100m), await Waiting());
        await Execute("UPDATE core.DocumentLink SET State = 0 WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestDocumentId = @Id", new { Id = InvoiceOf(receipt) });

        // Doar linia 2 a redevenit disponibilă pe comandă; linia stornată nu se mai storneaza, iar cea rămasă se poate storna separat.
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State = 2", new { Id = receipt.Header.Id }));
        Assert.Equal("PURCH_RECEIPT_NOT_EDITABLE", (await Refused(() => Send(new ReverseGoodsReceipt(receipt.Header.Id, [receipt.Lines[1].Id], null, null)))).Code);
        var rest = await Send(new ReverseGoodsReceipt(receipt.Header.Id, [receipt.Lines[0].Id], null, null));
        Assert.True(rest.FullyReversed);
        Assert.Equal(GoodsReceiptStatus.Reversed, (await Receipt(receipt.Header.Id)).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A1")]
    public async Task A_receipt_reversed_after_its_invoice_is_marked_as_reversed_on_the_trail_of_the_invoice()
    {
        // Factura s-a stornat (legatura ei cu NIR-ul s-a incheiat), apoi NIR-ul: vazut din factura, NIR-ul e sursa, dar e stornat el insusi; comanda, nu.
        var (order, receipt, _, _) = await ValidatedReceipt();
        await LinkTo(receipt, "INVOICE");
        async Task<TraceNodeDto> Seen(string type, long id) => Assert.Single(
            (await Send(new GetDocumentTrace(PurchaseDocumentTypes.SupplierInvoice, InvoiceOf(receipt)))).Nodes, n => n.DocumentType == type && n.DocumentId == id);

        // Comanda receptionata integral s-a inchis singura: aceeasi cifra 4, dar la comanda inseamna inchisa, nu stornata.
        var closed = await Seen(PurchaseDocumentTypes.PurchaseOrder, order.Header.Id);
        Assert.Equal(((byte?)PurchaseOrderStatus.Closed, false), (closed.Status, closed.IsCancelled));

        await Execute("UPDATE core.DocumentLink SET State = 0 WHERE SourceDocumentType = 'Purchasing.GoodsReceipt' AND SourceDocumentId = @Id", new { Id = receipt.Header.Id });
        await Send(new ReverseGoodsReceipt(receipt.Header.Id, null, null, null));

        var source = await Seen(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id);
        Assert.Equal((-1, true), (source.Depth, source.IsCancelled));
        Assert.False((await Seen(PurchaseDocumentTypes.PurchaseOrder, order.Header.Id)).IsCancelled);
    }

    /// <summary>O legătură activă a liniilor NIR-ului (sau numai a uneia) ca sursă, în grupul dat (factura A5 și returul nu sunt încă implementate aici).</summary>
    private Task LinkTo(GoodsReceiptDetail receipt, string group, long? lineId = null) => Execute("""
        INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, DestLineId,
                                       TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
        SELECT @C, 'purch', 'Purchasing.GoodsReceipt', @Id, l.Id, 'purch', 'Purchasing.SupplierInvoice', @Invoice, 1, (SELECT TOP (1) Id FROM core.TransactionType), @G, l.AcceptedQtyBase, 2, 1
        FROM purch.GoodsReceiptLine AS l WHERE l.ReceiptId = @Id AND l.Id = ISNULL(@Line, l.Id)
        """, new { C = Database.CompanyId, Id = receipt.Header.Id, Invoice = InvoiceOf(receipt), G = group, Line = lineId });

    /// <summary>Un identificator de factura inexistent, numai al NIR-ului dat: legaturile altor NIR-uri nu ajung pe acelasi drum.</summary>
    private static long InvoiceOf(GoodsReceiptDetail receipt) => 900_000_000L + receipt.Header.Id;
}
