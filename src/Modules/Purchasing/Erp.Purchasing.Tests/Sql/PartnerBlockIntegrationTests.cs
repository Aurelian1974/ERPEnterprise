using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Blocarea la achiziție de pe fișa partenerului (Nucleu, comună firmelor; R98, hotărât 17.12.2026) pe SQL Server real: documentele noi ale furnizorului se refuză în
/// aceleași locuri ca la blocarea din condițiile firmei; recepția mărfii sosite și nota de credit rămân permise.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.01-3.6")]
public sealed class PartnerBlockIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private const byte Purchases = 2;

    private Task Block(int partner, byte blockedFor) => Execute("""
        DELETE FROM core.PartnerBlock WHERE PartnerId = @partner;
        INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
        VALUES (@partner, @blockedFor, N'Calitate slabă', SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
        """, new { partner, blockedFor });

    private static async Task AssertBlocked(Func<Task> action)
    {
        var refused = await Assert.ThrowsAnyAsync<ErpException>(action);
        Assert.Equal("PURCH_SUPPLIER_BLOCKED", refused.Code);
        Assert.Contains("Calitate slabă (blocat pentru achiziție pe fișa partenerului)", refused.Message, StringComparison.Ordinal);
    }

    private static InvoiceHeaderInput Header(string number) => new(number, Today, null, null, 4, null, null, null, null, null, null);

    private Task<PurchaseOrderSaved> Draft(int supplier, int warehouse, OrderLineInput line, int? userId = null) =>
        Send(new SavePurchaseOrder(null, supplier, Today, null, warehouse, null, null, null, null, null, null, null, null, null, null, null, null, [line], null), userId);

    [Fact]
    public async Task Orders_and_supplier_notes_are_refused_while_the_goods_already_ordered_can_be_received()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var sent = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var draft = await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m), Database.BuyerId);
        var approved = await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m), Database.BuyerId);
        // Fără trimitere automată, comanda aprobată așteaptă trimiterea.
        await Execute("UPDATE purch.SupplierTerms SET AutoEmailSupplier = 0 WHERE PartnerId = @supplier", new { supplier });
        await Send(new SubmitPurchaseOrder(approved.Id), Database.BuyerId);
        await Send(new DecidePurchaseApproval("PurchaseOrder", approved.Id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        Assert.Equal(PurchaseOrderStatus.Approved, (await Send(new GetPurchaseOrder(approved.Id))).Header.Status);

        // Blocarea la vânzare și la plăți nu privește achiziția.
        await Block(supplier, 5);
        await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m));

        await Block(supplier, Purchases);
        await AssertBlocked(() => Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m)));
        await AssertBlocked(() => Send(new SubmitPurchaseOrder(draft.Id), Database.BuyerId));
        await AssertBlocked(() => Send(new SendPurchaseOrder(approved.Id), Database.BuyerId));
        await AssertBlocked(async () => await Send(new GenerateSupplierDeliveryNote(await TransactionId("AV-CF"), [OrderPick(sent.Header.Id, sent.Lines[0].Id, 10m)], Unique("IC "), Today,
            null, null, null, null, null, null, null)));
        await AssertBlocked(() => Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, Unique("IC "), Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null)));

        // Revizia comenzii trimise: creșterea se refuză, micșorarea trece (A3 4.9).
        RevisePurchaseOrder Revision(PurchaseOrderDetail o, decimal qty) => new(o.Header.Id, "Altă cantitate", null, null, null, null, null, null, null, null, null,
            [OrderLine(variant, uom, qty, 2m) with { LineNumber = o.Lines[0].LineNumber }], o.Header.RowVersion);
        await AssertBlocked(() => Send(Revision(sent, 11m), Database.BuyerId));
        await Send(Revision(sent, 8m), Database.BuyerId);

        // Marfa comandată înainte de blocare se recepționează (A4 5.2).
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(sent.Header.Id, sent.Lines[0].Id, 8m)], null, null));
        await SaveCounted(await Send(new GetGoodsReceipt(receipt.Single().Id)), 8m);
        await Send(new ValidateGoodsReceipt(receipt.Single().Id));
        Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new GetGoodsReceipt(receipt.Single().Id))).Header.Status);
    }

    [Fact]
    public async Task An_invoice_draft_is_not_validated_but_a_credit_note_is_whichever_block_is_active()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        async Task<long> Save(string transaction, decimal price) => (await Send(new SaveSupplierInvoice(null, await TransactionId(transaction), supplier, "RON", Header(Unique("F ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, price, null, null, null, null, null, null, "Serviciu")], null, null))).Id;
        var invoice = await Save("FF-MAN", 500m);

        await Block(supplier, Purchases);
        await AssertBlocked(() => Send(new ValidateSupplierInvoice(invoice)));
        Assert.StartsWith("FS", (await Send(new ValidateSupplierInvoice(await Save("FS-MAN", 50m)))).Number, StringComparison.Ordinal);

        await Execute("DELETE FROM core.PartnerBlock WHERE PartnerId = @supplier; UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Firmă' WHERE PartnerId = @supplier;",
            new { supplier });
        Assert.Equal(InvoiceErrorCodes.SupplierInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(invoice)))).Code);
        Assert.StartsWith("FS", (await Send(new ValidateSupplierInvoice(await Save("FS-MAN", 40m)))).Number, StringComparison.Ordinal);

        await Execute("UPDATE purch.SupplierTerms SET IsBlocked = 0, BlockReason = NULL WHERE PartnerId = @supplier", new { supplier });
        Assert.NotNull((await Send(new ValidateSupplierInvoice(invoice))).Number);
    }

    [Fact]
    public async Task A_request_for_quotation_refuses_the_supplier_and_the_need_no_longer_proposes_it()
    {
        var warehouse = await NewWarehouse();
        var (blocked, other) = (await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        RfqLineInput[] lines = [new(variant, null, uom, 1m, null, null, 10m)];
        Task<long> Rfq(params RfqSupplierInput[] suppliers) => Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, suppliers, null));
        var invited = await Rfq(new RfqSupplierInput(blocked, "a@furnizor.test", "ro"), new RfqSupplierInput(other, "b@furnizor.test", "ro"));
        var alreadySent = await Rfq(new RfqSupplierInput(blocked, "a@furnizor.test", "ro"));
        await Send(new SendRfq(alreadySent));

        var item = await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @variant", new { variant });
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, "10", "20", ReplenishmentMethod.MinMax, false,
            await Query<byte[]?>("SELECT RowVersion FROM inv.ItemStockSettings WHERE ItemId = @item", new { item })));
        await Execute("INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, OrderMultiple, IsPreferred, CreatedBy) VALUES (@CompanyId, @blocked, @variant, N'SC', @uom, 1, 1, 1)",
            new { Database.CompanyId, blocked, variant, uom });
        async Task<int?> Proposed() => (await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse]))))).Lines.Single(l => l.ItemVariantId == variant).PartnerId;
        Assert.Equal(blocked, await Proposed());

        await Block(blocked, Purchases);
        Assert.Null(await Proposed());
        await AssertBlocked(() => Rfq(new RfqSupplierInput(blocked, null, "ro")));
        await AssertBlocked(() => Send(new SendRfq(invited)));
        Assert.Equal([(blocked, true), (other, false)], (await Send(new GetRfq(invited))).Suppliers.Select(s => (s.PartnerId, s.IsBlocked)).OrderBy(s => s.PartnerId));
        await AssertBlocked(async () => await Send(new InviteRfqSupplier(await Rfq(), blocked, null, null)));

        // Cererea primită înainte de blocare nu oprește invitarea altui furnizor.
        await Send(new InviteRfqSupplier(alreadySent, other, "b@furnizor.test", null));
        await Send(new SendRfq(alreadySent));
    }
}
