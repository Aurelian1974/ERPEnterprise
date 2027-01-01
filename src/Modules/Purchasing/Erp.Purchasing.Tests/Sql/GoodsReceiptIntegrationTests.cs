using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// NIR-ul din comandă pe SQL Server real, cu Stocurile și Finanțele (02.04, A4.1): toleranța plusului (A4-A1), validarea într-o singură tranzacție (A4-A2), contarea prin
/// 408 și concordanța (A4-A6, A4-A10).
/// </summary>
[Trait("Category", "Integration")]
public sealed class GoodsReceiptIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<GoodsReceiptDetail> Receipt(long id) => await Send(new GetGoodsReceipt(id));

    /// <summary>Comanda cu o linie de cantitate dată (pe UM de bază) și NIR-ul generat din ea cu tranzacția dată.</summary>
    private async Task<(PurchaseOrderDetail Order, GoodsReceiptDetail Receipt, int Warehouse, int Variant)> OrderAndReceipt(string transaction, decimal qty = 1920m, decimal price = 1.21m,
        TrackingMode tracking = TrackingMode.None, bool quarantine = false)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem(tracking, quarantine);
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var tx = transaction == "NIR-CF-PAL" ? await PalletTransaction() : await TransactionId(transaction);
        var generated = await Send(new GenerateGoodsReceipt(tx, [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        return (order, await Receipt(generated.Single().Id), warehouse, variant);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-3.1")]
    public async Task An_order_without_a_warehouse_is_received_in_several_warehouses_chosen_on_each_receipt()
    {
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem(TrackingMode.None, false);
        var order = await SentOrder(supplier, null, OrderLine(variant, uom, 100m, 2m));
        Assert.Null(order.Header.DeliveryWarehouseId);
        var tx = await TransactionId("NIR-CF");

        Assert.Equal("PURCH_RECEIPT_WAREHOUSE_INVALID",
            (await Refused(() => Send(new GenerateGoodsReceipt(tx, [OrderPick(order.Header.Id, order.Lines[0].Id, 40m)], null, null)))).Code);

        var (first, second) = (await NewWarehouse(), await NewWarehouse());
        var a = (await Send(new GenerateGoodsReceipt(tx, [OrderPick(order.Header.Id, order.Lines[0].Id, 40m)], null, first))).Single();
        var b = (await Send(new GenerateGoodsReceipt(tx, [OrderPick(order.Header.Id, order.Lines[0].Id, 60m)], null, second))).Single();
        Assert.Equal((first, second), ((await Receipt(a.Id)).Header.WarehouseId, (await Receipt(b.Id)).Header.WarehouseId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A1")]
    public async Task A_surplus_over_the_remainder_passes_in_tolerance_is_refused_without_the_right_and_passes_with_the_right_and_a_reason()
    {
        // NIR-CF-PAL (2%): 1.932 buc peste restul de 1.920 (0,6%) trece fără drept special.
        var (_, pallets, _, _) = await OrderAndReceipt("NIR-CF-PAL");
        await SaveCounted(pallets, 1932m);
        Assert.Equal(1932m, (await Receipt(pallets.Header.Id)).Lines[0].AcceptedQty);

        // NIR-CF (0%): același plus e refuzat cu 53303, apoi acceptat de cine are dreptul, cu motiv.
        var (_, strict, _, _) = await OrderAndReceipt("NIR-CF");
        Assert.Equal("PURCH_RECEIPT_OVER_TOLERANCE", (await Refused(() => SaveCounted(strict, 1932m))).Code);

        Permissions.Add(PurchasingPermissions.ReceiptAcceptOverTolerance);
        Assert.Equal("PURCH_RECEIPT_OVER_TOLERANCE", (await Refused(() => SaveCounted(strict, 1932m))).Code);   // fără motiv
        await SaveCounted(strict, 1932m, "Furnizorul a încărcat un palet în plus");
        var accepted = await Receipt(strict.Header.Id);
        Assert.Equal(1932m, accepted.Lines[0].AcceptedQty);
        Assert.Equal("Furnizorul a încărcat un palet în plus", accepted.Lines[0].OverToleranceReason);
        Assert.Equal(1m, await Query<decimal>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State = 1",
            new { Id = strict.Header.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A2")]
    [Trait("Criteriu", "02.04-A4-A6")]
    [Trait("Criteriu", "02.04-A4-A10")]
    public async Task Validation_posts_stock_activates_links_closes_the_order_and_the_408_reconciles_only_once_posted()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (apa05, uom) = await NewStockItem(TrackingMode.LotAndExpiry, quarantine: true);
        var (apa15, _) = await NewStockItem(TrackingMode.LotAndExpiry, quarantine: true);
        var order = await SentOrder(supplier, warehouse, OrderLine(apa05, uom, 1920m, 1.21m), OrderLine(apa15, uom, 600m, 2.05m));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 1920m), OrderPick(order.Header.Id, order.Lines[1].Id, 600m)],
            null, null));
        var draft = await Receipt(generated.Single().Id);

        var lot1 = Unique("L"); var lot2 = Unique("L");
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, "IC 5530", Today, null,
            [CountedLine(draft.Lines[0], 1932m, tracking: [new ReceiptTrackingInput(1, 1932m, lot1, Today.AddDays(-3), Today.AddDays(360), null, null)]),
             CountedLine(draft.Lines[1], 600m, tracking: [new ReceiptTrackingInput(1, 600m, lot2, null, Today.AddDays(361), null, null)])], h.RowVersion));

        var validated = await Send(new ValidateGoodsReceipt(h.Id));

        Assert.Equal(GoodsReceiptStatus.Validated, validated.Status);
        Assert.StartsWith("NIR", validated.Number, StringComparison.Ordinal);
        Assert.Equal(2, validated.StockMovementIds.Count);
        Assert.Equal(3567.72m, validated.NetAmountRon);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM inv.StockMovement AS m JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId WHERE m.SourceModule = 'purch' AND m.SourceDocumentId = @Id AND t.Code = 'RECEIPT_PURCHASE'", new { Id = h.Id }));
        // Loturile noi intră în carantină (starea 2), iar rândurile de urmărire poartă lotul și mișcarea.
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM inv.Lot WHERE LotCode IN (@A, @B) AND Status = 2", new { A = lot1, B = lot2 }));
        var after = await Receipt(h.Id);
        Assert.All(after.Tracking, t => Assert.True(t.StockMovementId is not null && t.LotId is not null));
        // Legăturile sunt active, iar comanda, primită integral (plusul din linia 1 închide linia), e închisă.
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State = 2", new { Id = h.Id }));
        Assert.Equal(PurchaseOrderStatus.Closed, (await Send(new GetPurchaseOrder(order.Header.Id))).Header.Status);
        // Plusul de 12 buc peste comandă, în toleranța de 2%, e o excepție aprobată de cine validează, pe linia NIR-ului (A7 3.5).
        var over = Assert.Single(await QueryList<(long? DocLineId, string Details, string Reason)>(
            "SELECT DocLineId, Details, Reason FROM purch.ExceptionLog WHERE DocType = 'Purchasing.GoodsReceipt' AND DocId = @Id AND ExceptionCode = 'RECEIPT_OVER_TOLERANCE'", new { Id = h.Id }));
        Assert.Equal(((long?)after.Lines[0].Id, "Recepție peste comandă, în toleranța tranzacției"), (over.DocLineId, over.Reason));
        Assert.Contains("\"OverQty\":12", over.Details, StringComparison.Ordinal);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRValidata' AND Payload LIKE @P", new { P = $"%\"receiptId\":{h.Id},%" }));

        // 408: recepționat și nefacturat = valoarea mărfii plus TVA-ul, pe furnizor; fără contare concordanța arată diferența, iar după contare iese egală (A4-A6, A4-A10).
        var notInvoiced = await Send(new GetReceivedNotInvoiced(Today));
        var row = Assert.Single(notInvoiced, r => r.DocumentId == h.Id);
        var vat = after.Lines.Sum(l => l.VatAmountRon);
        Assert.Equal((supplier, 3567.72m, vat), (row.PartnerId, row.NetAmountRon, row.VatAmountRon));
        Assert.True(vat > 0m);
        Assert.NotEmpty(await Reconciliation408());

        await PostAccounting();
        Assert.Empty(await Reconciliation408());
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A2")]
    public async Task An_error_in_the_stock_posting_cancels_the_whole_validation()
    {
        var (order, receipt, warehouse, variant) = await OrderAndReceipt("NIR-CF", 10m, 3m, TrackingMode.LotAndExpiry);
        _ = warehouse;
        _ = variant;
        var numberBefore = await Query<int>("SELECT NextNumber FROM core.NumberSeries AS s JOIN core.DocumentType AS t ON t.Id = s.DocumentTypeId WHERE s.CompanyId = @C AND t.Code = N'Purchasing.GoodsReceipt' AND s.[Year] = @Y",
            new { C = Database.CompanyId, Y = Today.Year });

        // Articolul cere lot și termen, iar rândul de urmărire nu le are: Stocurile refuză mutarea, deci nimic din validare nu rămâne.
        await Send(new SaveGoodsReceipt(receipt.Header.Id, null, receipt.Header.PartnerId, null, receipt.Header.WarehouseId, receipt.Header.ReceiptDate, null, SupplierDocKind.DeliveryNote,
            "IC 1", Today, null, [CountedLine(receipt.Lines[0], 10m)], receipt.Header.RowVersion));
        await Refused(() => Send(new ValidateGoodsReceipt(receipt.Header.Id)));

        var after = await Receipt(receipt.Header.Id);
        Assert.Equal(GoodsReceiptStatus.Draft, after.Header.Status);
        Assert.Null(after.Header.Number);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM inv.StockMovement WHERE SourceModule = 'purch' AND SourceDocumentId = @Id", new { Id = receipt.Header.Id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @Id AND State = 1", new { Id = receipt.Header.Id }));
        Assert.Equal(numberBefore, await Query<int>("SELECT NextNumber FROM core.NumberSeries AS s JOIN core.DocumentType AS t ON t.Id = s.DocumentTypeId WHERE s.CompanyId = @C AND t.Code = N'Purchasing.GoodsReceipt' AND s.[Year] = @Y",
            new { C = Database.CompanyId, Y = Today.Year }));
        Assert.Equal(PurchaseOrderStatus.Confirmed, (await Send(new GetPurchaseOrder(order.Header.Id))).Header.Status);
    }

    [Fact]
    public async Task A_receipt_without_a_supplier_document_needs_the_right_and_a_cancelled_draft_frees_the_order_quantity()
    {
        var (order, receipt, _, _) = await OrderAndReceipt("NIR-CF", 5m, 10m);

        // Fără aviz sau factură, NIR-ul se validează doar cu dreptul NoSupplierDoc.
        Permissions.Remove(PurchasingPermissions.ReceiptNoSupplierDoc);
        Assert.Equal("PURCH_RECEIPT_NO_SUPPLIER_DOC", (await Refused(() => Send(new ValidateGoodsReceipt(receipt.Header.Id)))).Code);

        await Send(new CancelGoodsReceipt(receipt.Header.Id));
        Assert.Equal(GoodsReceiptStatus.Cancelled, (await Receipt(receipt.Header.Id)).Header.Status);
        var tx = await TransactionId("NIR-CF");
        var again = await Send(new GenerateGoodsReceipt(tx, [OrderPick(order.Header.Id, order.Lines[0].Id, 5m)], null, null));
        Assert.Single(again);
    }

    [Fact]
    public async Task A_manual_receipt_takes_the_supplier_price_and_enters_stock_without_a_source()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.Invoice, "FF 77", Today, null,
            [new GoodsReceiptLineInput(null, variant, uom, 8m, 0m, 4.5m, null, null, null, null, false, null, null, null)], null));

        var validated = await Send(new ValidateGoodsReceipt(saved.Id));

        Assert.Equal(36m, validated.NetAmountRon);
        Assert.Equal((8m, 36m), await Query<(decimal, decimal)>("SELECT ISNULL(SUM(QtyOnHand), 0), ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant }));
    }

    /// <summary>Trimite la contare, ca procesatorul outbox-ului, mișcările și evenimentele tuturor NIR-urilor validate pana acum (consumatorii PostStockEvents și PostReceiptEvents; idempotenți).</summary>
    private async Task PostAccounting()
    {
        var movements = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' AND Payload LIKE @P ORDER BY Id",
            new { P = "%\"sourceModule\":\"purch\"%" });
        foreach (var payload in movements)
        {
            var evt = JsonSerializer.Deserialize<MiscareStocValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp).HandleAsync(evt, Ct));
        }

        var receipts = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRValidata' AND Payload LIKE @P ORDER BY Id",
            new { P = "%" });
        foreach (var payload in receipts)
        {
            var evt = JsonSerializer.Deserialize<ReceptieNIRValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReceiptEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    private async Task<IReadOnlyList<ReconciliationRowDto>> Reconciliation408() =>
        [.. (await WithService<IPeriodCloseStore, IReadOnlyList<ReconciliationRowDto>>(s => s.ReconciliationAsync(Database.CompanyId, Today, Ct))).Where(r => r.Area == 5)];

    [Fact]
    public async Task Receipts_and_delivery_notes_of_a_warehouse_outside_the_user_scope_are_hidden_and_refused()
    {
        // A4 8: Purch.Receipt.View arata NIR-urile gestiunilor la care utilizatorul are acces (DimensionScope pe gestiune).
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null));
        var id = generated.Single().Id;
        Assert.Contains(await Send(new ListGoodsReceipts(null, supplier, null, null, null)), r => r.Id == id);

        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @warehouse", new { warehouse }));
        Assert.DoesNotContain(await Send(new ListGoodsReceipts(null, supplier, null, null, null)), r => r.Id == id);
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new GetGoodsReceipt(id)))).Code);
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new CancelGoodsReceipt(id)))).Code);
        Assert.Equal("PURCH_RECEIPT_WAREHOUSE_INVALID", (await Refused(() => Send(new ValidateGoodsReceipt(id)))).Code);

        DeniedDimensionValues.Clear();
        Assert.Equal(id, (await Send(new GetGoodsReceipt(id))).Header.Id);
    }

    /// <summary>
    /// Stocul intră cu valoarea liniei NIR-ului, cea care se închide pe 408 la factură: 2.000 de baxuri de 12 a 10,00 lei sunt 20.000,00 lei, nu 24.000 × 0,833333 = 19.999,99,
    /// iar 3 loturi a câte o bucată, din 10,00 lei, intră cu 3,33 + 3,34 + 3,33, nu cu 3 × 3,33.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task The_goods_enter_the_stock_at_the_value_of_the_receipt_line()
    {
        var (boxes, uom) = await NewStockItem();
        var (lots, _) = await NewStockItem(TrackingMode.Lot);
        var warehouse = await NewWarehouse();
        static ReceiptTrackingInput Lot(short seq) => new(seq, 1m, $"L{seq}", null, null, null, null);
        var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), await NewSupplier(), null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "),
            Today, null,
            [
                new GoodsReceiptLineInput(null, boxes, await BoxOf12(boxes, uom), 2000m, 0m, 10m, null, null, null, null, false, null, null, null),
                new GoodsReceiptLineInput(null, lots, null, 3m, 0m, 3.333333m, null, null, null, null, false, null, null, [Lot(1), Lot(2), Lot(3)]),
            ], null));
        await Send(new ValidateGoodsReceipt(saved.Id));

        Assert.Equal([(20_000m, 0.833333m), (10m, 3.333333m)], (await Send(new GetGoodsReceipt(saved.Id))).Lines.Select(l => (l.NetAmountRon, l.UnitCostRon)));
        Assert.Equal([(24_000m, 20_000m), (1m, 3.33m), (1m, 3.34m), (1m, 3.33m)], await QueryList<(decimal, decimal)>(
            "SELECT QtyBase, CostAmount FROM inv.StockMovement WHERE WarehouseId = @warehouse ORDER BY Id", new { warehouse }));
    }
}
