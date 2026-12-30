using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Stornarea returului la furnizor și a facturii care are marfă returnată (02.04, A4 4.11, A5 4.11; R216): ordinea stornărilor (nota de credit, returul, factura), cât
/// din retur s-a contat ca marfă facturată și pe ce factură, 408 și 4428 închise la capătul drumului. Exemplul de lucru: NIR de 10 bucăți × 10 lei, TVA 21%.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    /// <summary>
    /// Soldurile pe conturi (debit minus credit) ale tuturor documentelor furnizorului: NIR-uri, facturi, note, retururi și stornările lor, cu mișcările de stoc și
    /// corecțiile de cost ale facturilor.
    /// </summary>
    private async Task<Dictionary<string, decimal>> SupplierBalances(int supplier) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE (e.SourceDocumentType = @type AND e.SourceDocumentId IN (SELECT i.Id FROM purch.SupplierInvoice AS i WHERE i.PartnerId = @supplier))
               OR (e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt')
                   AND e.SourceDocumentId IN (SELECT g.Id FROM purch.GoodsReceipt AS g WHERE g.PartnerId = @supplier))
               OR (e.SourceDocumentType IN ('Purchasing.SupplierReturn', 'Inventory.Purchasing.SupplierReturn')
                   AND e.SourceDocumentId IN (SELECT r.Id FROM purch.SupplierReturn AS r WHERE r.PartnerId = @supplier))
               OR (e.SourceDocumentType = 'Inventory.CostAdjustment.CA'
                   AND e.SourceDocumentId IN (SELECT c.Id FROM inv.LandedCost AS c JOIN purch.SupplierInvoice AS i ON i.Id = c.SupplierInvoiceId WHERE i.PartnerId = @supplier))
            GROUP BY a.Code;
            """, new { type = FacturaFurnizorValidata.DocumentType, supplier })).ToDictionary(r => r.Code, r => r.Amount);

    private Task<decimal> OpenOfSupplier(int supplier) =>
        Query<decimal>("SELECT ISNULL(SUM(OpenAmount), 0) FROM fin.OpenItem WHERE PartnerId = @supplier", new { supplier });

    private Task<decimal> StockOf(Goods goods) =>
        Query<decimal>("SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant",
            new { warehouse = goods.Nir.Header.WarehouseId, variant = goods.Nir.Lines[0].ItemVariantId });

    /// <summary>Cât din linia returului s-a contat ca marfă facturată și pe ce factură.</summary>
    private Task<(decimal? Qty, long? InvoiceId)> InvoicedOf((long ReturnId, long LineId) returned) =>
        Query<(decimal?, long?)>("SELECT InvoicedQtyBase, InvoiceId FROM purch.SupplierReturnLine WHERE Id = @LineId", new { returned.LineId });

    private async Task<string> ReturnNumber(long returnId) => (await Send(new GetSupplierReturn(returnId))).Header.Number!;

    private Task<SupplierReturnReversed> ReverseReturn(long returnId, DateOnly? date = null) => Send(new ReverseSupplierReturn(returnId, date, "Retur înregistrat greșit"));

    private async Task<long> ReturnCredit((long ReturnId, long LineId) returned, decimal qty)
    {
        var id = await ReturnCreditDraft(returned, qty);
        await Send(new ValidateSupplierInvoice(id));
        return id;
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_returned_and_credited_are_reversed_in_order_and_done_again_with_408_and_4428_closed(bool vatOnCollection)
    {
        var goods = await GoodsInvoice(10m, vatOnCollection, 10m);
        var returned = await ReturnOf(goods, 4m);
        Assert.Equal((4m, goods.InvoiceId), await InvoicedOf(returned));
        var noteId = await ReturnCredit(returned, 4m);
        var (note, ret) = ((await Send(new GetSupplierInvoice(noteId))).Header.Number!, await ReturnNumber(returned.ReturnId));

        // Factura: întâi nota de credit a returului, apoi returul, cu numerele lor.
        var withNote = await Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, withNote.Code);
        Assert.Contains($"stornați întâi nota de credit {note}, apoi returul {ret}.", withNote.Message, StringComparison.Ordinal);
        var credited = await Refused(() => ReverseReturn(returned.ReturnId));
        Assert.Equal(PurchaseReturnErrorCodes.ReturnHasCreditNote, credited.Code);
        Assert.Contains($"stornați întâi nota de credit {note}.", credited.Message, StringComparison.Ordinal);

        await Send(new ReverseSupplierInvoice(noteId, "Greșeală"));
        var withReturn = await Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, withReturn.Code);
        Assert.Contains($"stornați întâi returul {ret}.", withReturn.Message, StringComparison.Ordinal);

        var reversal = await ReverseReturn(returned.ReturnId);
        Assert.Equal((10m, 1), (await StockOf(goods), reversal.StockMovementIds.Count));
        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));
        Assert.Equal(0m, await InvoicedOn(goods));

        // La mijlocul drumului rămâne numai NIR-ul nefacturat: 121 pe 408 și 21 pe 4428; furnizorul nu mai are nimic de încasat.
        await Settle(goods.Supplier);
        var uninvoiced = await SupplierBalances(goods.Supplier);
        Assert.Equal((-121m, 21m, 0m, 0m), (Of(uninvoiced, "408"), Of(uninvoiced, "4428"), Of(uninvoiced, "4426"), Of(uninvoiced, "401")));

        // Totul din nou: factura, returul și nota lui.
        var again = await InvoiceDraftOn(goods, 10m);
        await Send(new ValidateSupplierInvoice(again));
        var returnedAgain = await ReturnOf(goods, 4m);
        Assert.Equal((4m, again), await InvoicedOf(returnedAgain));
        await ReturnCredit(returnedAgain, 4m);
        await Settle(goods.Supplier);
        var closed = await SupplierBalances(goods.Supplier);
        Assert.Equal((0m, 6m, -72.60m, -72.60m), (Of(closed, "408"), await StockOf(goods), Of(closed, "401"), await OpenOfSupplier(goods.Supplier)));
        Assert.Equal(vatOnCollection ? (12.60m, 0m) : (0m, 12.60m), (Of(closed, "4428"), Of(closed, "4426")));
        Assert.Equal(60m, Of(closed, "371"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_return_of_the_goods_not_invoiced_yet_does_not_stop_the_reversal_of_the_invoice_and_gives_the_vat_back_when_reversed()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var returned = await ReturnOf(goods, 4m);
        Assert.Equal((0m, null), await InvoicedOf(returned));
        Assert.Equal(8.40m, await ReturnVat(returned.ReturnId));

        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));
        await PostAccounting();
        var kept = await SupplierBalances(goods.Supplier);
        Assert.Equal((-72.60m, 12.60m, 0m), (Of(kept, "408"), Of(kept, "4428"), Of(kept, "401")));

        // Stornarea returului pune la loc marfa și TVA-ul ei nefacturat; apoi și NIR-ul se poate storna (cât avea retur, nu: 53311).
        Assert.Equal("PURCH_RECEIPT_REVERSAL_RETURNED", (await Refused(() => Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Greșeală")))).Code);
        await ReverseReturn(returned.ReturnId);
        // Până la contare, evenimentul se vede „în tranzit” la închiderea lunii (C3 3.3).
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.fn_PostingInTransit(@CompanyId) WHERE EventType = 'ReturFurnizorStornat' AND JSON_VALUE(Payload, '$.returnId') = @id",
            new { Database.CompanyId, id = returned.ReturnId.ToString(CultureInfo.InvariantCulture) }));
        await PostAccounting();
        var back = await SupplierBalances(goods.Supplier);
        Assert.Equal((-121m, 21m, 100m), (Of(back, "408"), Of(back, "4428"), Of(back, "371")));
        await Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Greșeală"));
        Assert.Equal(0m, await StockOf(goods));
    }

    /// <summary>
    /// Marfa facturată pe două facturi (6 și 4): fiecare retur ține factura care mai are marfa lui, iar nota lui scade aceeași factură. Returul mai mare decât fiecare
    /// factură le oprește pe amândouă: rămasă singură, cealaltă n-ar mai acoperi cât s-a returnat ca facturat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Goods_invoiced_on_two_invoices_and_returned_stop_the_reversal_of_the_invoice_they_belong_to()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var second = await InvoiceDraftOn(goods, 4m);
        await Send(new ValidateSupplierInvoice(second));

        var large = await ReturnOf(goods, 8m);
        Assert.Equal((8m, goods.InvoiceId), await InvoicedOf(large));
        foreach (var invoice in new[] { goods.InvoiceId, second })
        {
            var refused = await Refused(() => Send(new ReverseSupplierInvoice(invoice, "Greșeală")));
            Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, refused.Code);
            Assert.Contains(await ReturnNumber(large.ReturnId), refused.Message, StringComparison.Ordinal);
        }

        await ReverseReturn(large.ReturnId);
        var first = await ReturnOf(goods, 4m);
        var next = await ReturnOf(goods, 4m);
        Assert.Equal((4m, second), await InvoicedOf(first));
        Assert.Equal((4m, goods.InvoiceId), await InvoicedOf(next));
        Assert.Equal(goods.InvoiceId, (await InvoiceEvent(await ReturnCredit(next, 4m))).ReversedInvoiceId);

        // Factura nouă și returul ei se întorc fără să atingă prima factură.
        Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, (await Refused(() => Send(new ReverseSupplierInvoice(second, "Greșeală")))).Code);
        await ReverseReturn(first.ReturnId);
        await Send(new ReverseSupplierInvoice(second, "Greșeală"));
        Assert.Equal(6m, await InvoicedOn(goods));
        await Settle(goods.Supplier);
        var balances = await SupplierBalances(goods.Supplier);
        Assert.Equal((-48.40m, 8.40m, -24.20m), (Of(balances, "408"), Of(balances, "4428"), Of(balances, "401")));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Goods_invoiced_before_the_receipt_and_returned_stop_the_reversal_of_the_invoice_until_the_return_is_reversed()
    {
        var (received, goods) = await GoodsAfterInvoice(10m);
        var returned = await ReturnOf(goods, 4m);
        Assert.Equal((4m, received.InvoiceId), await InvoicedOf(returned));

        // Nota în ciornă: factura numește numai returul, iar returul cere întâi anularea ciornei.
        var draft = await ReturnCreditDraft(returned, 4m);
        var refused = await Refused(() => Send(new ReverseSupplierInvoice(received.InvoiceId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, refused.Code);
        Assert.Contains($"stornați întâi returul {await ReturnNumber(returned.ReturnId)}.", refused.Message, StringComparison.Ordinal);
        var held = await Refused(() => ReverseReturn(returned.ReturnId));
        Assert.Equal(PurchaseReturnErrorCodes.ReturnHasCreditNote, held.Code);
        Assert.Contains("anulați întâi ciorna", held.Message, StringComparison.Ordinal);

        await Send(new CancelSupplierInvoice(draft));
        await ReverseReturn(returned.ReturnId);
        await Send(new ReverseSupplierInvoice(received.InvoiceId, "Greșeală"));
        Assert.Equal(SupplierInvoiceStatus.Reversed, (await Send(new GetSupplierInvoice(received.InvoiceId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_return_is_reversed_once_with_a_reason_at_an_allowed_date_and_its_reversal_is_neither_a_source_nor_a_returned_quantity()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var draft = await ReturnDraft(goods, 1m);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => ReverseReturn(draft))).Code);
        await Send(new CancelSupplierReturn(draft));
        var returned = await ReturnOf(goods, 4m);
        Assert.IsType<ErpValidationException>(await Refused(() => Send(new ReverseSupplierReturn(returned.ReturnId, null, " "))));
        Assert.Equal(6m, await StockOf(goods));
        var reversal = await ReverseReturn(returned.ReturnId);
        var original = await Send(new GetSupplierReturn(returned.ReturnId));
        var document = await Send(new GetSupplierReturn(reversal.ReversalId));
        Assert.Equal((SupplierReturnStatus.Reversed, reversal.ReversalId, reversal.Number), (original.Header.Status, original.Header.ReversedById, original.Header.ReversedByNumber));
        Assert.Equal((SupplierReturnStatus.Validated, returned.ReturnId, original.Header.Number, "Retur înregistrat greșit", false),
            (document.Header.Status, document.Header.ReversalOfId, document.Header.ReversalOfNumber, document.Header.Reason, document.Header.ExpectCreditNote));
        var line = Assert.Single(document.Lines);
        Assert.Equal((4m, 40m, null, goods.Nir.Header.Number, reversal.StockMovementIds.Single()),
            (line.QtyBase, line.CostAmountRon, line.SourceReceiptLineId, line.SourceReceiptNumber, line.StockMovementId));
        Assert.Contains(await Send(new ListSupplierReturns()), r => r.Id == reversal.ReversalId && r.ReversalOfId == returned.ReturnId);

        // A doua oară, stornarea stornării și nota de credit din ele: refuz.
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => ReverseReturn(returned.ReturnId))).Code);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => ReverseReturn(reversal.ReversalId))).Code);
        Assert.Equal(DocumentLinkErrorCodes.SourceStatusInvalid, (await Refused(() => ReturnCreditDraft(returned, 1m))).Code);
        Assert.Equal("CORE_INVALID_REFERENCE", (await Refused(() => ReturnCreditDraft((reversal.ReversalId, line.Id), 1m))).Code);
        await InTransaction(async sp =>
        {
            Assert.Empty(await sp.GetRequiredService<ISupplierInvoiceStore>().GetSourceLinesAsync(Database.CompanyId,
                [new GenerationPick(PurchaseDocumentTypes.SupplierReturn, reversal.ReversalId, line.Id, 1m, null, null)], Ct));
            Assert.Empty(await sp.GetServices<ILinkableDocumentSource>().Single(s => s.DocumentType == PurchaseDocumentTypes.SupplierReturn)
                .GetLinesAsync(Database.CompanyId, [reversal.ReversalId], Ct));
        });
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.vw_PurchaseFact WHERE FactType = 4 AND PartnerId = @Supplier", new { goods.Supplier }));

        // Toată marfa se poate returna din nou.
        Assert.Equal((10m, goods.InvoiceId), await InvoicedOf(await ReturnOf(goods, 10m)));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_a_return_reversal_and_a_credit_note_from_it_started_together_only_one_succeeds()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var returned = await ReturnOf(goods, 4m);
        var done = await Together(() => ReverseReturn(returned.ReturnId), () => ReturnCreditDraft(returned, 4m));
        Assert.Single(done, succeeded => succeeded);
        Assert.Equal(done[0] ? (SupplierReturnStatus.Reversed, 10m) : (SupplierReturnStatus.Validated, 6m),
            ((await Send(new GetSupplierReturn(returned.ReturnId))).Header.Status, await StockOf(goods)));
        Assert.Equal(done[0] ? 0 : 1, await Query<int>(
            "SELECT COUNT(*) FROM core.DocumentLink WHERE SourceDocumentType = 'Purchasing.SupplierReturn' AND SourceDocumentId = @ReturnId AND State IN (1, 2)",
            new { returned.ReturnId }));
    }

    /// <summary>
    /// Stornarea facturii sosite înaintea mărfii așteaptă și NIR-ul făcut din ea, deci vede returul validat între timp. Pornite deodată, ori returul oprește stornarea
    /// facturii, ori returul vede marfa ca nefacturată.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_reversal_of_an_invoice_waits_for_the_receipt_made_from_it_so_it_sees_the_return()
    {
        var (received, goods) = await GoodsAfterInvoice(10m);
        var draft = await ReturnDraft(goods, 4m);
        const string Validated = """
             UPDATE purch.SupplierReturn SET [Status] = 3, Number = N'RT-PROBA-R216' WHERE Id = @draft;
            UPDATE purch.SupplierReturnLine SET InvoicedQtyBase = 4, InvoiceId = @InvoiceId WHERE ReturnId = @draft;
            """;
        var refused = await Blocked(AppLock + Validated, new { resource = Source(Receipt, goods.Nir.Header.Id), draft, received.InvoiceId },
            () => Refused(() => Send(new ReverseSupplierInvoice(received.InvoiceId, "Greșeală"))));
        Assert.Equal(InvoiceErrorCodes.HasReturnedGoods, refused.Code);
        Assert.Contains("stornați întâi returul RT-PROBA-R216.", refused.Message, StringComparison.Ordinal);

        var both = await GoodsInvoice(10m, false, 10m);
        var bothReturn = await ReturnDraft(both, 4m);
        var done = await Together(() => Send(new ValidateSupplierReturn(bothReturn)), () => Send(new ReverseSupplierInvoice(both.InvoiceId, "Greșeală")));
        Assert.True(done[0], "returul trebuie să reușească în orice ordine");
        Assert.Equal(done[1] ? 8.40m : 0m, await ReturnVat(bothReturn));
    }
}
