using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Nota de credit din factură pe linii venite din NIR (02.04, A5 4.11; R210, livrarea 2): motivul, „facturat în plus”, „se refacturează” cu eliberarea și reactivarea
/// legăturilor, limita pe cantitate la FS-RT și refuzurile dintre stornarea facturii și nota ei. Exemplul de lucru: NIR de 10 bucăți × 10 lei, TVA 21%.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    private const string Receipt = PurchaseDocumentTypes.GoodsReceipt;

    private sealed record Goods(int Supplier, GoodsReceiptDetail Nir, long InvoiceId, IReadOnlyList<long> Lines)
    {
        public long NirLine => Nir.Lines[0].Id;
    }

    /// <summary>NIR de <paramref name="received"/> bucăți × 10 lei și factura FF-NIR validată, cu câte o linie pentru fiecare cantitate dată (fără cantități: fără factură).</summary>
    private Task<Goods> GoodsInvoice(decimal received, bool vatOnCollection, params decimal[] invoiced) =>
        GoodsInvoiceOf(null, received, vatOnCollection, invoiced);

    /// <summary>Ca <see cref="GoodsInvoice"/>, la furnizorul dat (null: unul nou).</summary>
    private Task<Goods> GoodsInvoiceOf(int? sameSupplier, decimal received, bool vatOnCollection, params decimal[] invoiced) =>
        GoodsInvoiceValued(ValuationMethod.Fifo, 10m, sameSupplier, received, vatOnCollection, invoiced);

    private async Task<Goods> GoodsInvoiceValued(ValuationMethod method, decimal price, int? sameSupplier, decimal received, bool vatOnCollection, params decimal[] invoiced)
    {
        var warehouse = await NewWarehouse();
        var supplier = sameSupplier ?? await NewSupplier();
        if (vatOnCollection)
        {
            await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        }

        var (variant, uom) = await NewStockItem();
        await Execute("UPDATE s SET ValuationMethod = @method FROM inv.ItemStockSettings AS s JOIN core.ItemVariant AS v ON v.ItemId = s.ItemId WHERE v.Id = @variant",
            new { method, variant });
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, received, price));
        var nir = await ReceiptFrom(order, received);
        if (invoiced.Length == 0)
        {
            return new Goods(supplier, nir, 0, []);
        }

        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [.. invoiced.Select(q => new GenerationPick(Receipt, nir.Header.Id, nir.Lines[0].Id, q, null, null))], Header(Unique("GI "))));
        await Send(new ValidateSupplierInvoice(generated.Id));
        var lines = (await Send(new GetSupplierInvoice(generated.Id))).Lines.OrderBy(l => l.LineNumber).Select(l => l.Id).ToList();
        return new Goods(supplier, nir, generated.Id, lines);
    }

    /// <summary>Factura sosită înaintea mărfii (FF-CF, validată) și ciorna de NIR făcută din ea (NIR-FF), pentru <paramref name="qty"/> bucăți × 10 lei; <paramref name="delivered"/> = cât s-a livrat, când nu e tot; <paramref name="invoiceDate"/> = data facturii (null: azi).</summary>
    private async Task<(long InvoiceId, long LineId, long ReceiptId)> ReceivedAfterInvoice(decimal qty, bool vatOnCollection = false, bool reverseCharge = false,
        decimal? delivered = null, DateOnly? invoiceDate = null)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        if (vatOnCollection)
        {
            await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        }

        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, 10m));
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)],
            Header(Unique("GB ")) with { DocumentDate = invoiceDate ?? Today }));
        if (reverseCharge)
        {
            await WithReverseCharge(invoice.Id);
        }

        await Send(new ValidateSupplierInvoice(invoice.Id));
        var lineId = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single().Id;
        var generated = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Id, lineId, delivered ?? qty, null, null)], null, warehouse));
        return (invoice.Id, lineId, generated.Single().Id);
    }

    /// <summary>
    /// Factura sosită înaintea mărfii și NIR-ul făcut din ea, validat pentru <paramref name="accepted"/> bucăți (fără el: toată factura). Peste factură cere dreptul de
    /// acceptare peste toleranță.
    /// </summary>
    private async Task<((long InvoiceId, long LineId) Invoice, Goods Goods)> GoodsAfterInvoice(decimal qty, bool vatOnCollection = false,
        decimal? accepted = null, bool reverseCharge = false, DateOnly? invoiceDate = null)
    {
        var received = await ReceivedAfterInvoice(qty, vatOnCollection, reverseCharge, accepted < qty ? accepted : null, invoiceDate);
        var receipt = await ValidatedReceipt(received.ReceiptId, accepted ?? qty);
        return ((received.InvoiceId, received.LineId), new Goods(receipt.Header.PartnerId, receipt, 0, []));
    }

    /// <summary>Ciorna de factură cu taxare inversă internă (A-AE) pe singura ei linie; întoarce factura.</summary>
    private async Task<long> WithReverseCharge(long invoiceId)
    {
        var draft = await Send(new GetSupplierInvoice(invoiceId));
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(invoiceId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, line.Qty, line.UnitPrice, null, null, "A-AE", null, null, null, null)], null, draft.Header.RowVersion));
        return invoiceId;
    }

    /// <summary>Factura nouă pe linia de NIR, în ciornă.</summary>
    private async Task<long> InvoiceDraftOn(Goods goods, decimal qty) =>
        (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"), [new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, qty, null, null)],
            Header(Unique("GN "))))).Id;

    /// <summary>Ciorna notei FS-FF cu motivul dat, pe liniile de factură alese.</summary>
    private async Task<long> GoodsCreditDraft(long invoiceId, CreditNoteReason? reason, params (long LineId, decimal Qty)[] picks) =>
        (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [.. picks.Select(p => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoiceId, p.LineId, p.Qty, null, null))],
            Header(Unique("NC ")) with { CreditReason = reason }))).Id;

    private async Task<long> GoodsCredit(long invoiceId, CreditNoteReason? reason, params (long LineId, decimal Qty)[] picks)
    {
        var id = await GoodsCreditDraft(invoiceId, reason, picks);
        await Send(new ValidateSupplierInvoice(id));
        return id;
    }

    /// <summary>Returul validat al unei cantități din linia de NIR și linia lui.</summary>
    private async Task<(long ReturnId, long LineId)> ReturnOf(Goods goods, decimal qty)
    {
        var returned = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, qty, null, null)],
            Today, null, "Marfă neconformă"));
        await Send(new ValidateSupplierReturn(returned.Id));
        return (returned.Id, (await Send(new GetSupplierReturn(returned.Id))).Lines[0].Id);
    }

    private async Task<long> ReturnCreditDraft((long ReturnId, long LineId) returned, decimal qty) =>
        (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-RT"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierReturn, returned.ReturnId, returned.LineId, qty, null, null)], Header(Unique("NR "))))).Id;

    /// <summary>Cantitatea liniei de NIR ținută de facturi: legăturile active (State 2), cu sau fără cele în ciornă (State 1).</summary>
    private Task<decimal> InvoicedOn(Goods goods, bool withDrafts = false) =>
        Query<decimal>("""
            SELECT ISNULL(SUM(Qty), 0) FROM core.DocumentLink
            WHERE SourceDocumentType = 'Purchasing.GoodsReceipt' AND SourceLineId = @line AND ConsumptionGroup = 'INVOICE' AND (State = 2 OR (@withDrafts = 1 AND State = 1))
            """, new { line = goods.NirLine, withDrafts });

    /// <summary>Legătura liniei de factură cu NIR-ul: starea și documentul care a dezactivat-o.</summary>
    private Task<(byte State, string? ByType, long? ById, DateTime? At, int? By)> LinkOf(long invoiceLineId) =>
        Query<(byte, string?, long?, DateTime?, int?)>("""
            SELECT TOP (1) State, DeactivatedByDocumentType, DeactivatedByDocumentId, DeactivatedAt, DeactivatedBy FROM core.DocumentLink
            WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestLineId = @invoiceLineId AND SourceDocumentType = 'Purchasing.GoodsReceipt' ORDER BY Id DESC
            """, new { invoiceLineId });

    /// <summary>Soldurile pe conturi (debit minus credit) ale NIR-ului și ale documentelor de factură date.</summary>
    private async Task<Dictionary<string, decimal>> GoodsBalances(Goods goods, params long[] documents) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE (e.SourceDocumentType = @type AND e.SourceDocumentId IN @documents)
               OR (e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt') AND e.SourceDocumentId = @nir)
            GROUP BY a.Code;
            """, new { type = FacturaFurnizorValidata.DocumentType, documents, nir = goods.Nir.Header.Id })).ToDictionary(r => r.Code, r => r.Amount);

    /// <summary>Ce pune returul (documentul și mișcarea lui de stoc) pe contul dat, debit minus credit.</summary>
    private Task<decimal> ReturnOn(string account, long returnId) =>
        Query<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE a.Code = @account AND e.SourceDocumentType IN ('Purchasing.SupplierReturn', 'Inventory.Purchasing.SupplierReturn') AND e.SourceDocumentId = @returnId;
            """, new { account, returnId });

    private static decimal Of(Dictionary<string, decimal> balances, string account) => balances.GetValueOrDefault(account);

    private static void SameAccounts(Dictionary<string, decimal> expected, Dictionary<string, decimal> actual)
    {
        foreach (var account in new[] { "408", "4428", "4426", "401" })
        {
            Assert.Equal((account, Of(expected, account)), (account, Of(actual, account)));
        }
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_credit_note_to_be_reinvoiced_takes_whole_lines_releases_the_receipt_and_the_new_invoice_closes_408_and_4428(bool vatOnCollection)
    {
        var goods = await GoodsInvoice(10m, vatOnCollection, 6m, 4m);
        await PostAccounting();
        var before = await GoodsBalances(goods, goods.InvoiceId);
        Assert.Equal((0m, 10m), (Of(before, "408"), await InvoicedOn(goods)));

        // Fără motiv, cu o parte din linie și la cererea directă pe ciornă: refuz.
        Assert.Equal(InvoiceErrorCodes.CreditReasonRequired, (await Refused(() => GoodsCreditDraft(goods.InvoiceId, null, (goods.Lines[1], 4m)))).Code);
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine,
            (await Refused(() => GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 3m)))).Code);
        var noteId = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        var draft = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal((CreditNoteReason.ToBeReinvoiced, -4m, -8.40m), (draft.Header.CreditReason, draft.Lines.Single().Qty, draft.Lines.Single().ReceiptVatAmountRon));
        var line = draft.Lines.Single();
        var partial = await Refused(() => Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 2m, line.UnitPrice, null, null, null, null, null, null, null)], null, draft.Header.RowVersion)));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, partial.Code);

        // Alt preț sau altă reducere decât pe factură (posibile numai la cererea directă): nota ar lăsa rest pe 408.
        foreach (var (price, discount) in new (decimal, decimal?)[] { (5m, null), (line.UnitPrice, 10m) })
        {
            var repriced = await Refused(() => Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
                [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 4m, price, discount, null, null, null, null, null, null)], null, draft.Header.RowVersion)));
            Assert.Equal(InvoiceErrorCodes.CreditWholeLine, repriced.Code);
            Assert.Contains("păstrează prețul (10) și reducerea (0%)", repriced.Message, StringComparison.Ordinal);
        }

        await Send(new ValidateSupplierInvoice(noteId));
        if (!vatOnCollection)
        {
            var components = (await InvoiceEvent(noteId)).Accounting!.Components.ToDictionary(c => c.Component, c => c.AmountRon);
            Assert.Equal((-48.40m, -8.40m), (components["GoodsReceived"], components["VatReceived"]));
            Assert.DoesNotContain("Vat", components.Keys);
        }

        // Numai legătura liniei creditate e dezactivată, cu nota ținută minte; cealaltă linie rămâne legată, iar NIR-ul redevine facturabil pentru 4.
        var released = await LinkOf(goods.Lines[1]);
        Assert.Equal(((byte)0, PurchaseDocumentTypes.SupplierCreditNote, noteId), (released.State, released.ByType, released.ById));
        Assert.Equal((byte)2, (await LinkOf(goods.Lines[0])).State);
        Assert.Equal(6m, await InvoicedOn(goods));
        Assert.Contains(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == goods.Nir.Header.Id);

        // Factura cu nota validată nu se stornează, oricare ar fi motivul notei.
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală")))).Code);

        // Factura nouă pe NIR-ul eliberat: 408 și 4428 ajung unde erau cu factura inițială întreagă, iar 401 e cât partidele.
        var again = await InvoiceDraftOn(goods, 4m);
        await Send(new ValidateSupplierInvoice(again));
        Assert.Equal(10m, await InvoicedOn(goods));
        await Settle(goods.Supplier);
        var after = await GoodsBalances(goods, goods.InvoiceId, noteId, again);
        SameAccounts(before, after);
        Assert.Equal(0m, Of(after, "408"));
        if (!vatOnCollection)
        {
            Assert.Equal(0m, Of(after, "4428"));
        }

        Assert.Equal(Of(after, "401"), await Open(goods.InvoiceId) + await Open(noteId) + await Open(again));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task An_over_invoiced_credit_note_is_limited_to_the_quantity_invoiced_above_the_receipt_and_leaves_the_links_alone()
    {
        // NIR de 6 bucăți, factura furnizorului pentru 10: 4 facturate în plus.
        var (goods, invoiceId, lineId) = await OverInvoiced();
        Assert.Equal(6m, await InvoicedOn(goods));

        var over = await Refused(() => GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 5m)));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, over.Code);
        Assert.Contains("FS-RT", over.Message, StringComparison.Ordinal);
        Assert.Contains("FS-MAN", over.Message, StringComparison.Ordinal);

        var noteId = await GoodsCredit(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        Assert.Equal((CreditNoteReason.OverInvoiced, 0m), ((await Send(new GetSupplierInvoice(noteId))).Header.CreditReason,
            (await Send(new GetSupplierInvoice(noteId))).Lines.Single().ReceiptVatAmountRon));
        Assert.Equal(((byte)2, 6m), ((await LinkOf(lineId)).State, await InvoicedOn(goods)));

        await Settle(goods.Supplier);
        var after = await GoodsBalances(goods, invoiceId, noteId);
        Assert.Equal((0m, 0m), (Of(after, "408"), Of(after, "4428")));
        Assert.Equal(Of(after, "401"), await Open(invoiceId) + await Open(noteId));

        // Diferența e epuizată: nici „facturat în plus” pentru încă o bucată, nici „se refacturează” pe linia deja creditată; factura nu se stornează cât are nota.
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 1m)))).Code);
        // (Toată linia nu se mai poate alege: asistentul oferă numai cantitatea încă necreditată, iar pe ea „se refacturează” e refuzat.)
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m)))).Code);
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 6m)))).Code);
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală")))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_same_goods_are_not_credited_twice_by_a_reinvoicing_note_and_a_return_note_in_either_order()
    {
        // Întâi returul cu FS-RT, apoi „se refacturează” pe linia aceleiași mărfi: refuz, cu trimitere la FS-RT.
        var first = await GoodsInvoice(10m, false, 6m, 4m);
        var returned = await ReturnOf(first, 4m);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(returned, 4m)));
        var refused = await Refused(() => GoodsCreditDraft(first.InvoiceId, CreditNoteReason.ToBeReinvoiced, (first.Lines[1], 4m)));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, refused.Code);
        Assert.Contains("FS-RT", refused.Message, StringComparison.Ordinal);

        // Întâi „se refacturează” (linia de 4 nu mai e facturată), apoi returul a 4 bucăți: FS-RT nu mai are ce credita.
        var second = await GoodsInvoice(10m, false, 6m, 4m);
        await GoodsCredit(second.InvoiceId, CreditNoteReason.ToBeReinvoiced, (second.Lines[1], 4m));
        var later = await ReturnOf(second, 4m);
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCreditDraft(later, 4m))).Code);
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCreditDraft(later, 1m))).Code);
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(10, 4, 4)]
    [InlineData(6, 4, 0)]
    [InlineData(6, 5, 1)]
    [InlineData(0, 4, 0)]
    public async Task A_return_credit_note_credits_only_returned_goods_that_were_invoiced(int invoiced, int returnedQty, int limit)
    {
        // Recepționat 10; limita = max(0, min(facturat, recepționat) + returnat − recepționat − creditat deja prin FS-RT).
        var goods = invoiced == 0 ? await GoodsInvoice(10m, false) : await GoodsInvoice(10m, false, invoiced);
        var returned = await ReturnOf(goods, returnedQty);

        if (limit < returnedQty)
        {
            var over = await Refused(() => ReturnCreditDraft(returned, limit + 1));
            Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, over.Code);
        }

        if (limit == 0)
        {
            return;
        }

        var noteId = await ReturnCreditDraft(returned, limit);
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(noteId))).Header.Status);
        if (limit < returnedQty)
        {
            // Limita e pe linia de NIR, nu pe notă: după nota validată nu mai rămâne nimic de creditat.
            Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCreditDraft(returned, 1m))).Code);
        }
    }

    /// <summary>
    /// Marfa facturată înaintea recepției (FF-CF, apoi NIR-FF): legătura e de la factură spre NIR, iar limita FS-RT o socotește ca facturată. Returul nu mișcă
    /// 408 și 4428 cu TVA, fiindcă NIR-ul făcut din factură nu a pus TVA nefacturat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Goods_invoiced_before_the_receipt_and_returned_are_credited_from_the_return_within_the_returned_quantity()
    {
        var (received, goods) = await GoodsAfterInvoice(10m);
        var returned = await ReturnOf(goods, 4m);

        // Marfa e facturată toată, deci limita e chiar cantitatea returnată: peste ea oprește întâi legătura cu linia returului (50045).
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => ReturnCreditDraft(returned, 5m))).Code);
        var noteId = await ReturnCreditDraft(returned, 4m);
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(noteId))).Header.Status);

        // NIR-ul făcut din factură nu a pus TVA pe 4428, deci returul nu scoate nimic de acolo, iar 408 și 4428 se închid; pe 4426 rămân cele 6 bucăți păstrate.
        Assert.Equal(0m, await ReturnVat(returned.ReturnId));
        await PostAccounting();
        var balances = await GoodsBalances(goods, received.InvoiceId, noteId);
        var return408 = await ReturnOn("408", returned.ReturnId);
        Assert.Equal((40m, 0m, 0m, 0m, 12.60m), (return408, Of(balances, "408") + return408, await ReturnOn("4428", returned.ReturnId), Of(balances, "4428"),
            Of(balances, "4426")));

        // Numai 6 din cele 10 facturate înainte: din alte 4 returnate nu mai e nimic de creditat (6 + 8 - 10 - 4 creditate).
        await Execute("UPDATE core.DocumentLink SET Qty = 6 WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @id AND ConsumptionGroup = 'RECEIVE'",
            new { id = goods.Nir.Header.Id });
        var again = await ReturnOf(goods, 4m);
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCreditDraft(again, 1m))).Code);
    }

    /// <summary>
    /// Marfa facturată înaintea recepției (10 bucăți × 10 lei + 21%), din care 4 returnate, se creditează o singură dată: din factură sau din retur, în oricare
    /// ordine. Rămân 6 bucăți pe partidă (72,60), iar 408 și 4428 sunt închise.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_invoiced_before_the_receipt_and_returned_are_credited_once_from_the_invoice_or_from_the_return(bool invoiceNoteFirst)
    {
        var (received, goods) = await GoodsAfterInvoice(10m);
        // Nota din factură sosită înaintea returului trece ca până acum: nu e încă marfă returnată.
        var noteId = invoiceNoteFirst ? await GoodsCredit(received.InvoiceId, null, (received.LineId, 4m)) : 0;
        var returned = await ReturnOf(goods, 4m);
        if (!invoiceNoteFirst)
        {
            noteId = await ReturnCreditDraft(returned, 4m);
            await Send(new ValidateSupplierInvoice(noteId));
        }

        var refused = await Refused(() => invoiceNoteFirst ? ReturnCreditDraft(returned, 1m) : GoodsCreditDraft(received.InvoiceId, null, (received.LineId, 1m)));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, refused.Code);
        Assert.Contains("o singură dată", refused.Message, StringComparison.Ordinal);

        await PostAccounting();
        var balances = await GoodsBalances(goods, received.InvoiceId, noteId);
        Assert.Equal((-72.60m, 0m, 0m, 12.60m), (Of(balances, "401"), Of(balances, "408") + await ReturnOn("408", returned.ReturnId),
            Of(balances, "4428") + await ReturnOn("4428", returned.ReturnId), Of(balances, "4426")));

        // Alte 3 bucăți returnate se creditează din oricare sursă, dar tot o singură dată.
        var more = await ReturnOf(goods, 3m);
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => GoodsCreditDraft(received.InvoiceId, null, (received.LineId, 4m)))).Code);
        await GoodsCredit(received.InvoiceId, null, (received.LineId, 1m));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCreditDraft(more, 3m))).Code);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(more, 2m)));
    }

    /// <summary>
    /// Marfa eliberată de nota „se refacturează” și apoi returnată: returul a scos și TVA-ul ei nefacturat (4,20), deci nota nu se mai stornează (53426); altfel ar
    /// rămâne 4,20 pe 408 și pe 4428. Factura nouă pe marfa rămasă închide conturile.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_a_reinvoicing_credit_note_is_refused_after_the_released_goods_were_returned()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[0], 10m));
        var returned = await ReturnOf(goods, 2m);
        Assert.Equal(4.20m, await ReturnVat(returned.ReturnId));

        var refused = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, refused.Code);
        Assert.Contains((await Send(new GetSupplierReturn(returned.ReturnId))).Header.Number!, refused.Message, StringComparison.Ordinal);
        Assert.Equal((SupplierInvoiceStatus.Validated, (byte)0), ((await Send(new GetSupplierInvoice(noteId))).Header.Status, (await LinkOf(goods.Lines[0])).State));

        var again = await InvoiceDraftOn(goods, 8m);
        await Send(new ValidateSupplierInvoice(again));
        await PostAccounting();
        var balances = await GoodsBalances(goods, goods.InvoiceId, noteId, again);
        Assert.Equal((-96.80m, 0m, 0m, 16.80m), (Of(balances, "401"), Of(balances, "408") + await ReturnOn("408", returned.ReturnId),
            Of(balances, "4428") + await ReturnOn("4428", returned.ReturnId), Of(balances, "4426")));
    }

    /// <summary>NIR-ul eliberat de notă și apoi stornat: nota nu se mai poate storna (53426), iar legătura ei rămâne dezactivată.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_a_reinvoicing_credit_note_is_refused_after_the_released_receipt_was_reversed()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[0], 10m));
        await Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Recepție greșită"));

        var refused = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, refused.Code);
        Assert.Contains("a fost stornat", refused.Message, StringComparison.Ordinal);
        Assert.Equal(((byte)0, noteId), ((await LinkOf(goods.Lines[0])).State, (await LinkOf(goods.Lines[0])).ById!.Value));
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(noteId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_a_reinvoicing_credit_note_reactivates_only_the_links_it_released_and_puts_the_accounts_back()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        await PostAccounting();
        var before = await GoodsBalances(goods, goods.InvoiceId);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));

        // O legătură inactivă mai veche a aceleiași linii (rămasă dintr-o ciornă modificată), fără document care s-o fi dezactivat: nu e a notei.
        var stray = await Query<long>("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, DestLineId,
                TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy, DeactivatedAt, DeactivatedBy)
            SELECT TOP (1) CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, DestLineId,
                TransactionTypeId, ConsumptionGroup, Qty, 0, CreatedBy, SYSUTCDATETIME(), CreatedBy
            FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestLineId = @line AND DeactivatedByDocumentId = @noteId;
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { line = goods.Lines[1], noteId });

        var reversal = await Send(new ReverseSupplierInvoice(noteId, "Notă înregistrată greșit"));
        var link = await Query<(byte State, string? ByType, long? ById, DateTime? At, int? By)>(
            "SELECT State, DeactivatedByDocumentType, DeactivatedByDocumentId, DeactivatedAt, DeactivatedBy FROM core.DocumentLink WHERE DestLineId = @line AND Id <> @stray "
            + "AND DestDocumentType = 'Purchasing.SupplierInvoice'", new { line = goods.Lines[1], stray });
        Assert.Equal(((byte)2, (string?)null, (long?)null, (DateTime?)null, (int?)null), link);
        Assert.Equal(0, await Query<int>("SELECT CAST(State AS int) FROM core.DocumentLink WHERE Id = @stray", new { stray }));
        Assert.Equal(10m, await InvoicedOn(goods));
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == goods.Nir.Header.Id);

        await PostAccounting();
        SameAccounts(before, await GoodsBalances(goods, goods.InvoiceId, noteId, reversal.Id));

        // După stornare, aceeași linie se poate credita din nou.
        var second = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        Assert.Equal((6m, (long?)second), (await InvoicedOn(goods), await Query<long?>(
            "SELECT DeactivatedByDocumentId FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestLineId = @line AND Id <> @stray",
            new { line = goods.Lines[1], stray })));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_a_reinvoicing_credit_note_is_refused_while_another_invoice_holds_the_released_receipt()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));

        // Factura nouă e numai ciornă: NIR-ul e deja rezervat de ea.
        var again = await InvoiceDraftOn(goods, 4m);
        var draftNo = (await Send(new GetSupplierInvoice(again))).Header.SupplierDocNo;
        var whileDraft = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, whileDraft.Code);
        Assert.Contains(draftNo, whileDraft.Message, StringComparison.Ordinal);
        Assert.Contains("ciornă", whileDraft.Message, StringComparison.Ordinal);

        // Factura nouă validată: același refuz, cu numărul ei; nota a rămas validată și legătura ei dezactivată (nimic scris pe jumătate).
        var validated = await Send(new ValidateSupplierInvoice(again));
        var whileValidated = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, whileValidated.Code);
        Assert.Contains(validated.Number, whileValidated.Message, StringComparison.Ordinal);
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(noteId))).Header.Status);
        Assert.Equal(((byte)0, noteId), ((await LinkOf(goods.Lines[1])).State, (await LinkOf(goods.Lines[1])).ById!.Value));

        // După stornarea facturii noi, nota se poate storna.
        await Send(new ReverseSupplierInvoice(again, "Refacturare greșită"));
        await Send(new ReverseSupplierInvoice(noteId, "Greșeală"));
        Assert.Equal(10m, await InvoicedOn(goods));
    }

    /// <summary>NIR de 6 bucăți și factura furnizorului validată pentru 10: 4 facturate în plus pe singura ei linie.</summary>
    private async Task<(Goods Goods, long InvoiceId, long LineId)> OverInvoiced(int? costCenter = null)
    {
        var goods = await GoodsInvoice(6m, false);
        var invoiceId = await InvoiceDraftOn(goods, 6m);
        var draft = await Send(new GetSupplierInvoice(invoiceId));
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(invoiceId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo, costCenter),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 10m, line.UnitPrice, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(invoiceId));
        return (goods, invoiceId, (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single().Id);
    }

    /// <summary>purch.usp_SupplierInvoice_Save, apelată direct pe ciorna @id, cu liniile ei din tabel și motivul @reason.</summary>
    private const string SaveInvoiceSql = """
        DECLARE @Lines nvarchar(max) = (SELECT * FROM purch.SupplierInvoiceLine WHERE InvoiceId = @id FOR JSON PATH);
        DECLARE @Kind tinyint, @Type int, @Partner int, @No nvarchar(40), @Date date, @Accounting date, @Currency char(3), @Rate decimal(19,8), @Collection bit,
                @EInvoice tinyint, @Net decimal(19,4), @Vat decimal(19,4), @NetRon decimal(19,4), @VatRon decimal(19,4), @Version binary(8);
        SELECT @Kind = DocKind, @Type = TransactionTypeId, @Partner = PartnerId, @No = SupplierDocNo, @Date = DocumentDate, @Accounting = AccountingDate,
               @Currency = CurrencyCode, @Rate = ExchangeRate, @Collection = IsVatOnCollection, @EInvoice = EInvoiceStatus, @Net = NetAmount, @Vat = VatAmount,
               @NetRon = NetAmountRon, @VatRon = VatAmountRon, @Version = RowVersion
        FROM purch.SupplierInvoice WHERE Id = @id;
        EXEC purch.usp_SupplierInvoice_Save @Id = @id, @CompanyId = @company, @DocKind = @Kind, @TransactionTypeId = @Type, @PartnerId = @Partner, @SupplierDocNo = @No,
            @DocumentDate = @Date, @AccountingDate = @Accounting, @CurrencyCode = @Currency, @ExchangeRate = @Rate, @IsVatOnCollection = @Collection,
            @EInvoiceStatus = @EInvoice, @NetAmount = @Net, @VatAmount = @Vat, @NetAmountRon = @NetRon, @VatAmountRon = @VatRon, @Lines = @Lines, @Vat = N'[]',
            @Schedule = N'[]', @RowVersion = @Version, @CreditReason = @reason, @ActorId = @actor;
        """;

    private static async Task<int> SqlError(Func<Task> action) => (await Assert.ThrowsAsync<SqlException>(action)).Number;

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_reason_and_the_limits_are_checked_again_when_the_credit_note_is_validated()
    {
        // Ciorna rămasă fără motiv (dinaintea regulii): refuzată la validare.
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var withoutReason = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        await Execute("UPDATE purch.SupplierInvoice SET CreditReason = NULL WHERE Id = @withoutReason", new { withoutReason });
        Assert.Equal(InvoiceErrorCodes.CreditReasonRequired, (await Refused(() => Send(new ValidateSupplierInvoice(withoutReason)))).Code);
        Assert.Equal((byte)2, (await LinkOf(goods.Lines[1])).State);

        // Ciorna cu alt preț decât factura: refuzată la validare, cu oricare motiv.
        var repriced = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[0], 6m));
        await Execute("UPDATE purch.SupplierInvoiceLine SET UnitPrice = 5 WHERE InvoiceId = @repriced", new { repriced });
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => Send(new ValidateSupplierInvoice(repriced)))).Code);
        var extra = await OverInvoiced();
        var repricedExtra = await GoodsCreditDraft(extra.InvoiceId, CreditNoteReason.OverInvoiced, (extra.LineId, 4m));
        await Execute("UPDATE purch.SupplierInvoiceLine SET UnitPrice = 5 WHERE InvoiceId = @repricedExtra", new { repricedExtra });
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => Send(new ValidateSupplierInvoice(repricedExtra)))).Code);

        // Două ciorne „facturat în plus” pe aceeași diferență de 4: prima se validează, a doua e refuzată la validare.
        var (_, invoiceId, lineId) = await OverInvoiced();
        var first = await GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        var second = await GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        await Send(new ValidateSupplierInvoice(first));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => Send(new ValidateSupplierInvoice(second)))).Code);
        Assert.Equal(SupplierInvoiceStatus.Draft, (await Send(new GetSupplierInvoice(second))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_line_to_be_reinvoiced_is_credited_once_on_the_note_so_the_receipt_vat_is_not_doubled()
    {
        // Două alegeri pe linia de 4 (1 + 3 = linia întreagă) ar pune de două ori TVA-ul NIR-ului pe notă (408 și 4428 greșite cu 8,40): refuz.
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var twice = await Refused(() => GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 1m), (goods.Lines[1], 3m)));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, twice.Code);
        Assert.Contains("o singură linie", twice.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_note_with_a_receipt_line_and_a_service_line_asks_the_reason_only_for_the_receipt_line_and_counts_the_service_line_as_before()
    {
        // FF-NIR nu primește linii fără sursă, deci nota cu ambele feluri de linii corectează două facturi ale aceluiași furnizor: marfa din NIR (10 × 10)
        // și un serviciu (10 × 10).
        var goods = await GoodsInvoice(10m, false, 10m);
        await PostAccounting();
        var receiptOnly = await GoodsBalances(goods);
        var (_, serviceInvoice, serviceLine, center) = await ServiceInvoice(10m, 10m, ofSupplier: goods.Supplier);
        async Task<long> Draft(CreditNoteReason? reason, params (long Invoice, long Line, decimal Qty)[] picks) =>
            (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
                [.. picks.Select(x => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, x.Invoice, x.Line, x.Qty, null, null))],
                Header(Unique("NC "), center) with { CreditReason = reason }))).Id;

        // Numai linia de serviciu: fără motiv. Cu linia din NIR: motivul e cerut, iar linia de serviciu rămâne cu cantitate parțială (4 din 10).
        var serviceOnly = await Draft(null, (serviceInvoice, serviceLine, 1m));
        Assert.Null((await Send(new GetSupplierInvoice(serviceOnly))).Header.CreditReason);
        await Send(new CancelSupplierInvoice(serviceOnly));
        Assert.Equal(InvoiceErrorCodes.CreditReasonRequired,
            (await Refused(() => Draft(null, (goods.InvoiceId, goods.Lines[0], 10m), (serviceInvoice, serviceLine, 4m)))).Code);
        var noteId = await Draft(CreditNoteReason.ToBeReinvoiced, (goods.InvoiceId, goods.Lines[0], 10m), (serviceInvoice, serviceLine, 4m));
        await Send(new ValidateSupplierInvoice(noteId));
        var note = (await Send(new GetSupplierInvoice(noteId))).Lines.OrderBy(l => l.LineNumber).ToList();
        Assert.Equal((-21m, 0m), (note[0].ReceiptVatAmountRon, note[1].ReceiptVatAmountRon));

        // Marfa: 408 și 4428 ca înaintea facturii (NIR-ul redevine facturabil). Serviciul: rămân 6 × 10 cu TVA 12,60 pe 4426; 401 cât partidele.
        await Settle(goods.Supplier);
        var after = await GoodsBalances(goods, goods.InvoiceId, serviceInvoice, noteId);
        Assert.Equal((Of(receiptOnly, "408"), Of(receiptOnly, "4428"), 12.60m), (Of(after, "408"), Of(after, "4428"), Of(after, "4426")));
        Assert.Equal(-72.60m, Of(after, "401"));
        // Nota scade fiecare factură cu linia ei (R160, R215): marfa creditată integral, din serviciu rămân 72,60.
        Assert.Equal((0m, -72.60m), (await Open(goods.InvoiceId), await Open(serviceInvoice)));
        Assert.Equal([($"{goods.InvoiceId}", 121m, 0m), ($"{serviceInvoice}", 48.40m, 0m)], await PartsOf(noteId));
        Assert.Equal(0m, await InvoicedOn(goods));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_procedures_refuse_a_reason_off_a_credit_note_and_a_credit_note_whose_invoice_is_no_longer_validated()
    {
        // purch.usp_SupplierInvoice_Save, apelată direct: motiv pe o factură (53423) și motiv în afara valorilor pe o notă (53423).
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var invoiceDraft = await InvoiceDraftOn(await GoodsInvoice(10m, false), 10m);
        var noteDraft = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        Assert.Equal(53423, await SqlError(() => Execute(SaveInvoiceSql, new { id = invoiceDraft, company = Database.CompanyId, reason = (byte)1, actor = Database.AdminId })));
        Assert.Equal(53423, await SqlError(() => Execute(SaveInvoiceSql, new { id = noteDraft, company = Database.CompanyId, reason = (byte)4, actor = Database.AdminId })));

        // purch.usp_SupplierInvoice_Validate, apelată direct pe ciorna notei a cărei factură a fost stornată între timp (53422).
        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));
        Assert.Equal(53422, await SqlError(() => Execute(
            "EXEC purch.usp_SupplierInvoice_Validate @CompanyId = @company, @Id = @id, @Number = N'X-TEST', @Today = @today, @ActorId = @actor",
            new { company = Database.CompanyId, id = noteDraft, today = Today.ToDateTime(TimeOnly.MinValue), actor = Database.AdminId })));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task An_invoice_with_a_validated_credit_note_is_not_reversed_before_or_after_the_worker_or_after_the_allocation_is_undone()
    {
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var noteId = await Credit(invoiceId, lineId, 4m, center);
        var number = (await Send(new GetSupplierInvoice(noteId))).Header.Number!;

        // Înainte ca Worker-ul să proceseze nota (fără partide, fără alocare).
        var early = await Refused(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, early.Code);
        Assert.Contains($"stornați întâi nota de credit {number}", early.Message, StringComparison.Ordinal);

        // După procesare, nota e alocată pe factură: refuzul rămâne al notei, nu al alocării.
        await Settle(supplier);
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală")))).Code);

        // După desfacerea alocării (cu dreptul dat aici): tot refuz.
        var allocations = await QueryList<long>("""
            SELECT a.Id FROM fin.Allocation AS a
            JOIN fin.OpenItem AS d ON d.Id = a.DebitOpenItemId JOIN fin.OpenItem AS c ON c.Id = a.CreditOpenItemId
            WHERE a.Status = 1 AND @noteId IN (d.SourceDocumentId, c.SourceDocumentId) AND @invoiceId IN (d.SourceDocumentId, c.SourceDocumentId)
            """, new { noteId, invoiceId });
        Assert.NotEmpty(allocations);
        // Desfacerea o face direct serviciul Finanțelor (comanda UndoAllocation, cu dreptul Fin.Allocation.Undo, nu e înregistrată în mediatorul acestor teste).
        await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().UndoAsync(Database.CompanyId, allocations, "Probă: stornarea facturii cu notă de credit", false,
            Today, Database.AdminId, Ct));

        Assert.Equal(-121m, await Open(invoiceId));
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală")))).Code);
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(invoiceId))).Header.Status);

        // Ordinea corectă: întâi nota, apoi factura.
        await Send(new ReverseSupplierInvoice(noteId, "Notă greșită"));
        await Send(new ReverseSupplierInvoice(invoiceId, "Greșeală"));
        Assert.Equal(SupplierInvoiceStatus.Reversed, (await Send(new GetSupplierInvoice(invoiceId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_draft_credit_note_does_not_stop_the_reversal_of_its_invoice_and_is_refused_at_validation_afterwards()
    {
        var (_, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var noteId = await CreditDraft(invoiceId, lineId, 4m, center);

        await Send(new ReverseSupplierInvoice(invoiceId, "Greșeală"));
        var refused = await Refused(() => Send(new ValidateSupplierInvoice(noteId)));
        Assert.Equal(InvoiceErrorCodes.CreditInvoiceNotValidated, refused.Code);
        Assert.Equal(SupplierInvoiceStatus.Draft, (await Send(new GetSupplierInvoice(noteId))).Header.Status);
    }

    /// <summary>Cutia de 12 bucăți a articolului: altă unitate de măsură decât cea de bază.</summary>
    private Task<int> BoxOf12(int variant, int uom) => UnitOf(variant, uom, 12m);

    /// <summary>Încă o unitate de măsură a articolului, cu factorul dat față de cea de bază.</summary>
    private Task<int> UnitOf(int variant, int uom, decimal factor) => Query<int>("""
        DECLARE @Item int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @variant);
        DECLARE @Unit int = (SELECT TOP (1) u.Id FROM core.UnitOfMeasure AS u WHERE u.Id <> @uom ORDER BY u.Id);
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Unit, @factor);
        SELECT @Unit;
        """, new { variant, uom, factor });

    /// <summary>
    /// Re-salvarea neschimbată a notei „se refacturează” la un articol cu factor de UM care nu împarte exact (cutie de 12, 100 de bucăți facturate = 8,333333 cutii):
    /// cantitatea liniei întregi nu se pierde la rotunjire, deci nota se re-salvează și se validează.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_reinvoicing_note_on_a_line_with_an_inexact_unit_factor_is_saved_again_unchanged_and_validated()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, await BoxOf12(variant, uom), 10m, 120m));
        var nir = await ReceiptFrom(order, 10m);
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"), [new GenerationPick(Receipt, nir.Header.Id, nir.Lines[0].Id, 100m, null, null)],
            Header(Unique("GU "))));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var invoiced = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single();
        Assert.Equal((12m, 8.333333m), (invoiced.UomFactor, invoiced.Qty));

        var noteId = await GoodsCreditDraft(invoice.Id, CreditNoteReason.ToBeReinvoiced, (invoiced.Id, invoiced.QtyBase));
        var draft = await Send(new GetSupplierInvoice(noteId));
        var line = draft.Lines.Single();
        Assert.Equal((-invoiced.Qty, -invoiced.QtyBase), (line.Qty, line.QtyBase));
        await Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, line.Qty, line.UnitPrice, null, null, null, null, null, null, null)], null,
            draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(noteId));

        var note = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal((SupplierInvoiceStatus.Validated, CreditNoteReason.ToBeReinvoiced, -invoiced.QtyBase),
            (note.Header.Status, note.Header.CreditReason, note.Lines.Single().QtyBase));
    }

    /// <summary>
    /// Factura sosită înaintea mărfii (FF-CF, cu NIR-ul făcut din ea): nota fără motiv sau ca „facturat în plus” rămâne cum era, fără motiv păstrat și fără să
    /// elibereze NIR-ul (hotărârea responsabilului, 24.12.2026).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_line_invoiced_before_the_goods_is_credited_as_before_without_a_reason_or_as_over_invoiced()
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m);
        foreach (var reason in new CreditNoteReason?[] { null, CreditNoteReason.OverInvoiced })
        {
            var noteId = await GoodsCredit(invoice.InvoiceId, reason, (invoice.LineId, 4m));
            var note = await Send(new GetSupplierInvoice(noteId));
            Assert.Equal((SupplierInvoiceStatus.Validated, (CreditNoteReason?)null, -4m, 0m),
                (note.Header.Status, note.Header.CreditReason, note.Lines.Single().QtyBase, note.Lines.Single().ReceiptVatAmountRon));
            Assert.Equal((byte)2, (await ReceiptLinkOf(goods)).State);
        }
    }
}
