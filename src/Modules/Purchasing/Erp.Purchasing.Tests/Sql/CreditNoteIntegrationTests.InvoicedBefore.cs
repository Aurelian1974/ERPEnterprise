using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Factura sosită înaintea mărfii (FF-CF, cu NIR-ul făcut din ea), creditată „se refacturează” sau stornată intern (02.04, A5 4.11; R218): NIR-ul redevine facturabil,
/// cu TVA-ul lui pe 4428, iar factura nouă închide 408 și 4428. Exemplul de lucru: 10 bucăți × 10 lei, TVA 21%; NIR-ul din factură pune numai „371 = 408”.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    /// <summary>Legătura factură → NIR a liniei de NIR: starea și documentul care a dezactivat-o.</summary>
    private Task<(byte State, string? ByType, long? ById)> ReceiptLinkOf(Goods goods) =>
        Query<(byte, string?, long?)>("""
            SELECT State, DeactivatedByDocumentType, DeactivatedByDocumentId FROM core.DocumentLink
            WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestLineId = @line AND SourceDocumentType = 'Purchasing.SupplierInvoice'
            """, new { line = goods.NirLine });

    /// <summary>Soldurile 408, 4428, 4426 și 401 ale tuturor documentelor furnizorului: facturi, NIR-uri (și stornările lor), retururi și mișcările lor de stoc.</summary>
    private async Task<(decimal NotInvoiced, decimal Pending, decimal Deductible, decimal Supplier)> AccountsOf(int supplier)
    {
        await Settle(supplier);
        var balances = (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE (e.SourceDocumentType = 'Purchasing.SupplierInvoice' AND e.SourceDocumentId IN (SELECT i.Id FROM purch.SupplierInvoice AS i WHERE i.PartnerId = @supplier))
               OR (e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt', 'Purchasing.ReceiptVat')
                   AND e.SourceDocumentId IN (SELECT r.Id FROM purch.GoodsReceipt AS r WHERE r.PartnerId = @supplier))
               OR (e.SourceDocumentType IN ('Purchasing.SupplierReturn', 'Inventory.Purchasing.SupplierReturn')
                   AND e.SourceDocumentId IN (SELECT r.Id FROM purch.SupplierReturn AS r WHERE r.PartnerId = @supplier))
            GROUP BY a.Code;
            """, new { supplier })).ToDictionary(r => r.Code, r => r.Amount);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE Status = 1 AND EventType IN ('TvaReceptieNefacturata', 'ReceptieNIRStornata')"));
        return (Of(balances, "408"), Of(balances, "4428"), Of(balances, "4426"), Of(balances, "401"));
    }

    /// <summary>„Recepționat și nefacturat” al furnizorului: valoarea și TVA-ul, ca în concordanța lui 408.</summary>
    private async Task<(decimal Net, decimal Vat)> NotInvoicedOf(int supplier)
    {
        var rows = (await Send(new GetReceivedNotInvoiced(Today))).Where(r => r.PartnerId == supplier).ToList();
        return (rows.Sum(r => r.NetAmountRon), rows.Sum(r => r.VatAmountRon));
    }

    private Task<int> UninvoicedVatEvents(long receiptId) =>
        Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.TvaReceptieNefacturata' AND CAST(JSON_VALUE(Payload, '$.receiptId') AS bigint) = @receiptId",
            new { receiptId });

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Goods_invoiced_before_the_receipt_are_released_by_the_note_or_by_the_reversal_and_the_new_invoice_closes_408_and_4428(bool reversal, bool vatOnCollection)
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m, vatOnCollection);

        async Task<bool> IsReceivedAfter() => (await Send(new GetSupplierInvoice(invoice.InvoiceId))).Lines.Single().IsReceivedAfter;
        Assert.True(await IsReceivedAfter());

        // Marfa facturată înaintea recepției: 408 e 0, NIR-ul nu mai are ce factura și nu apare la „nefacturate”.
        var collected = vatOnCollection ? 21m : 0m;
        Assert.Equal((0m, collected, 21m - collected, -121m), await AccountsOf(goods.Supplier));
        Assert.Equal((0m, 0m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => InvoiceDraftOn(goods, 1m))).Code);

        long releasedBy;
        if (reversal)
        {
            releasedBy = (await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"))).Id;
        }
        else
        {
            releasedBy = await GoodsCreditDraft(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
            var draft = await Send(new GetSupplierInvoice(releasedBy));
            Assert.Equal((CreditNoteReason.ToBeReinvoiced, -21m, 0m), (draft.Header.CreditReason, draft.Lines.Single().ReceiptVatAmountRon, draft.Lines.Single().ReceiptNetAmountRon));
            Assert.Equal((byte)2, (await ReceiptLinkOf(goods)).State);
            await Send(new ValidateSupplierInvoice(releasedBy));
        }

        Assert.False(await IsReceivedAfter());

        // Marfa e în stoc, nefacturată: 408 = −121 (100 și TVA-ul 21, de pe 4428), nimic datorat furnizorului și nimic de dedus.
        Assert.Equal(((byte)0, PurchaseDocumentTypes.SupplierCreditNote, releasedBy), await ReceiptLinkOf(goods));
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));
        Assert.Equal((100m, 21m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(reversal ? 1 : 0, await UninvoicedVatEvents(goods.Nir.Header.Id));

        // Din factura creditată sau stornată nu se mai face alt NIR: linia creditată nu mai are cantitate de primit, iar factura stornată nu mai e sursă.
        var another = await Refused(async () => await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.InvoiceId, invoice.LineId, 10m, null, null)], null, goods.Nir.Header.WarehouseId)));
        Assert.Equal(reversal ? DocumentLinkErrorCodes.SourceStatusInvalid : DocumentLinkErrorCodes.LinkQtyExceeded, another.Code);

        var again = await InvoiceDraftOn(goods, 10m);
        Assert.Equal(21m, (await Send(new GetSupplierInvoice(again))).Lines.Single().ReceiptVatAmountRon);
        await Send(new ValidateSupplierInvoice(again));
        Assert.Equal((0m, collected, 21m - collected, -121m), await AccountsOf(goods.Supplier));
        Assert.Equal((0m, 0m), await NotInvoicedOf(goods.Supplier));
    }

    /// <summary>
    /// Factura e din luna trecută, NIR-ul de azi: stornarea ia data facturii, dar TVA-ul mărfii nefacturate se contează la data NIR-ului. Pe data facturii, 408 și 4428
    /// rămân fără sold, ca „recepționat și nefacturat”.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_vat_of_the_goods_released_by_the_reversal_is_posted_not_before_the_receipt()
    {
        var before = Today.AddMonths(-1);
        var (invoice, goods) = await GoodsAfterInvoice(10m, invoiceDate: before);
        Assert.Equal(Today, goods.Nir.Header.AccountingDate);

        var reversal = await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"));
        Assert.Equal(before, (await Send(new GetSupplierInvoice(reversal.Id))).Header.AccountingDate);
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));
        Assert.Equal(Today, await Query<DateOnly>("SELECT EntryDate FROM fin.JournalEntry WHERE SourceDocumentType = 'Purchasing.ReceiptVat' AND SourceDocumentId = @Id",
            new { goods.Nir.Header.Id }));
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(before)), r => r.PartnerId == goods.Supplier);
    }

    /// <summary>
    /// „Facturat” e la fel peste tot (fișa și listele NIR-ului, drumul documentului, tabloul de bord, „recepționat și nefacturat”): cu factura din care s-a făcut, apoi
    /// fără ea.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Every_place_that_shows_what_is_invoiced_counts_the_invoice_the_receipt_was_made_from()
    {
        Permissions.UnionWith([PurchasingPermissions.DashboardView, PurchasingPermissions.ReportView]);
        async Task<decimal> Unbilled() => (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon;
        async Task Shows(Goods goods, decimal qty, decimal pct, string? pending)
        {
            var id = goods.Nir.Header.Id;
            Assert.Equal(qty, (await Send(new GetGoodsReceipt(id))).Lines.Single().InvoicedBase);
            Assert.Equal(pct, (await Send(new ListGoodsReceipts(null, goods.Supplier, null, null, null))).Single().InvoicedPct);
            Assert.Equal(pct, (await Send(new GetGoodsReceiptsToday())).Recent.Single(r => r.Id == id).InvoicedPct);
            Assert.Equal(pending, (await Send(new GetDocumentTrace(Receipt, id))).Nodes.Single(n => n.Depth == 0).Pending);
        }

        var none = await Unbilled();
        var (invoice, goods) = await GoodsAfterInvoice(10m);
        await Shows(goods, 10m, 100m, null);
        Assert.Equal(none, await Unbilled());

        await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"));
        await Shows(goods, 0m, 0m, "NOT_INVOICED");
        Assert.Equal(none + 100m, await Unbilled());

        await Send(new ValidateSupplierInvoice(await InvoiceDraftOn(goods, 10m)));
        await Shows(goods, 10m, 100m, null);
        Assert.Equal(none, await Unbilled());
    }

    /// <summary>
    /// Partea nefacturată a unei linii mari se socotește fără să piardă bani din fracțiunea neexactă (2 din 3): „recepționat și nefacturat”, tabloul de bord și 408 spun
    /// aceeași sumă.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_uninvoiced_part_of_a_large_receipt_is_the_balance_of_408_to_the_cent()
    {
        Permissions.Add(PurchasingPermissions.DashboardView);
        var none = (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon;
        var goods = await GoodsInvoiceValued(ValuationMethod.Fifo, 100_000m, null, 3m, false, 1m);

        Assert.Equal((200_000m, 42_000m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(-242_000m, (await AccountsOf(goods.Supplier)).Item1);
        Assert.Equal(none + 200_000m, (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon);
    }

    /// <summary>
    /// Marfa scumpă ținută într-o unitate mare (1,234 g × 50 lei/g, stocul în kg), la o firmă cu 6 zecimale la cantitate: cantitatea foarte mică nu strică valoarea.
    /// NIR-ul nefacturat arată exact cât are pe 408.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task An_uninvoiced_receipt_of_a_very_small_quantity_is_the_balance_of_408_to_the_cent()
    {
        Permissions.Add(PurchasingPermissions.DashboardView);
        var none = (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon;
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, kilogram) = await NewStockItem();
        var gram = await UnitOf(variant, kilogram, 0.001m);
        var decimals = await QuantityDecimals(6);
        GoodsReceiptLineDto line;
        try
        {
            var order = await SentOrder(supplier, warehouse, OrderLine(variant, gram, 1.234m, 50m));
            var draft = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 0.001234m)], null, null));
            line = (await ValidatedReceipt(draft.Single().Id, 1.234m)).Lines.Single();
        }
        finally
        {
            await QuantityDecimals(decimals);
        }

        Assert.Equal((0.001234m, 61.70m), (line.AcceptedQtyBase, line.NetAmountRon));
        Assert.Equal((61.70m, 12.96m), await NotInvoicedOf(supplier));
        Assert.Equal(-74.66m, (await AccountsOf(supplier)).NotInvoiced);
        Assert.Equal(none + 61.70m, (await Send(new GetPurchasingDashboard())).Kpis.UnbilledReceiptsRon);
    }

    /// <summary>Schimbă zecimalele cantității din politica firmei și le întoarce pe cele dinainte.</summary>
    private Task<byte> QuantityDecimals(byte decimals) => Query<byte>("""
        UPDATE p SET QuantityPrecision = @decimals OUTPUT DELETED.QuantityPrecision
        FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @company
        """, new { decimals, company = Database.CompanyId });

    /// <summary>
    /// O parte din marfă recepționată: nota creditează toată linia (−4,20 TVA direct, −16,80 pe 4428 pentru marfa primită), iar pe 408 și 4428 rămân cele 8 bucăți
    /// primite. Factura nouă, pentru 8, le închide.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_received_in_part_after_the_invoice_are_released_only_for_what_was_received(bool reversal)
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m, accepted: 8m);
        Assert.Equal((20m, 0m, 21m, -121m), await AccountsOf(goods.Supplier));

        if (reversal)
        {
            await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"));
        }
        else
        {
            var noteId = await GoodsCredit(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
            Assert.Equal([("GoodsReceived", -116.80m), ("Total", -121m), ("Vat", -4.20m), ("VatReceived", -16.80m)],
                (await InvoiceEvent(noteId)).Accounting!.Components.Select(c => (c.Component, c.AmountRon)).OrderBy(c => c.Component, StringComparer.Ordinal));
        }

        Assert.Equal((-96.80m, 16.80m, 0m, 0m), await AccountsOf(goods.Supplier));
        Assert.Equal((80m, 16.80m), await NotInvoicedOf(goods.Supplier));
        await Send(new ValidateSupplierInvoice(await InvoiceDraftOn(goods, 8m)));
        Assert.Equal((0m, 0m, 16.80m, -96.80m), await AccountsOf(goods.Supplier));
    }

    /// <summary>
    /// Taxarea inversă internă: factura nu datorează TVA furnizorului, iar NIR-ul din ea nu pune nimic pe 4428. După notă, NIR-ul e ca orice NIR nefacturat, cu TVA-ul pe
    /// 4428, pe care factura nouă îl anulează (ReceiptVatCancel).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task With_reverse_charge_the_released_receipt_and_the_new_invoice_close_the_accounts_too()
    {
        Permissions.Add(PurchasingPermissions.InvoiceEditVat);
        var (invoice, goods) = await GoodsAfterInvoice(10m, reverseCharge: true);
        Assert.Equal((0m, 0m, 21m, -100m), await AccountsOf(goods.Supplier));

        await GoodsCredit(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));

        await Send(new ValidateSupplierInvoice(await WithReverseCharge(await InvoiceDraftOn(goods, 10m))));
        Assert.Equal((0m, 0m, 21m, -100m), await AccountsOf(goods.Supplier));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_the_note_that_released_a_receipt_made_from_the_invoice_links_it_back_and_puts_the_accounts_back()
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m);

        // Nota contată s-a alocat singură pe factură: întâi se desface alocarea.
        async Task CreditAndReverse()
        {
            var noteId = await GoodsCredit(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
            Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));
            await UndoAllocations(noteId);
            await Send(new ReverseSupplierInvoice(noteId, "Notă greșită"));
        }

        await CreditAndReverse();
        Assert.Equal(((byte)2, (string?)null, (long?)null), await ReceiptLinkOf(goods));
        Assert.Equal((0m, 0m, 21m, -121m), await AccountsOf(goods.Supplier));
        Assert.Equal((0m, 0m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => InvoiceDraftOn(goods, 1m))).Code);

        // Linia se poate credita din nou, iar factura fără notă se poate storna.
        await CreditAndReverse();
        await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"));
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));
    }

    /// <summary>Nota nu se mai stornează (53426) după ce marfa eliberată a fost refacturată (și în ciornă), returnată sau după ce NIR-ul ei a fost stornat.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_the_note_is_refused_after_the_receipt_made_from_the_invoice_was_reinvoiced_returned_or_reversed()
    {
        async Task<(long NoteId, Goods Goods)> Released()
        {
            var (invoice, goods) = await GoodsAfterInvoice(10m);
            return (await GoodsCredit(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m)), goods);
        }

        async Task Refuses(long noteId, Goods goods, string with)
        {
            var refused = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
            Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, refused.Code);
            Assert.Contains(with, refused.Message, StringComparison.Ordinal);
            Assert.Equal((SupplierInvoiceStatus.Validated, (byte)0), ((await Send(new GetSupplierInvoice(noteId))).Header.Status, (await ReceiptLinkOf(goods)).State));
        }

        var first = await Released();
        var again = await InvoiceDraftOn(first.Goods, 10m);
        await Refuses(first.NoteId, first.Goods, "ciornă");
        var number = (await Send(new ValidateSupplierInvoice(again))).Number;
        await Refuses(first.NoteId, first.Goods, number);
        await Send(new ReverseSupplierInvoice(again, "Greșeală"));
        await Send(new ReverseSupplierInvoice(first.NoteId, "Greșeală"));

        // Returul mărfii eliberate scoate TVA-ul ei de pe 4428 (4,20), ca la orice marfă nefacturată.
        var second = await Released();
        var returned = await ReturnOf(second.Goods, 2m);
        Assert.Equal(4.20m, await ReturnVat(returned.ReturnId));
        await Refuses(second.NoteId, second.Goods, (await Send(new GetSupplierReturn(returned.ReturnId))).Header.Number!);
        await Send(new ValidateSupplierInvoice(await InvoiceDraftOn(second.Goods, 8m)));
        Assert.Equal((0m, 0m, 16.80m, -96.80m), await AccountsOf(second.Goods.Supplier));

        var third = await Released();
        await Send(new ReverseGoodsReceipt(third.Goods.Nir.Header.Id, null, null, "Recepție greșită"));
        await Refuses(third.NoteId, third.Goods, "a fost stornat");
        Assert.Equal((0m, 0m, 0m, 0m), await AccountsOf(third.Goods.Supplier));
    }

    /// <summary>
    /// Stornarea NIR-ului făcut din factură: cât factura îl ține, NIR-ul nu a pus TVA, deci nici stornarea lui nu scoate; după ce factura l-a eliberat (stornare internă),
    /// TVA-ul iese de pe 4428, iar 408 ajunge la 0.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A4-A9")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reversing_a_receipt_made_from_an_invoice_takes_off_4428_only_the_vat_put_there_by_its_release(bool released)
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m);
        if (released)
        {
            await Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Factură greșită"));
        }

        await Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Recepție greșită"));
        Assert.Equal(released ? 2 : 0, await UninvoicedVatEvents(goods.Nir.Header.Id));
        Assert.Equal(released ? (0m, 0m, 0m, 0m) : (100m, 0m, 21m, -121m), await AccountsOf(goods.Supplier));
        Assert.Equal((0m, 0m), await NotInvoicedOf(goods.Supplier));
    }

    /// <summary>NIR-ul făcut din factură, în ciornă (și cu cantitatea acceptată 0, deci fără nicio legătură): nici nota „se refacturează”, nici stornarea facturii (53432).</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_draft_receipt_made_from_the_invoice_stops_the_reinvoicing_note_and_the_reversal(bool withoutLinks)
    {
        var received = await ReceivedAfterInvoice(10m);
        if (withoutLinks)
        {
            await SaveCounted(await Send(new GetGoodsReceipt(received.ReceiptId)), 0m);
            Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @ReceiptId AND State > 0",
                new { received.ReceiptId }));
        }

        Assert.True((await Send(new GetSupplierInvoice(received.InvoiceId))).Lines.Single().IsReceivedAfter);
        foreach (var action in new Func<Task>[] { () => GoodsCreditDraft(received.InvoiceId, CreditNoteReason.ToBeReinvoiced, (received.LineId, 10m)),
            () => Send(new ReverseSupplierInvoice(received.InvoiceId, "Greșeală")) })
        {
            var refused = await Refused(action);
            Assert.Equal(InvoiceErrorCodes.ReceiptNotReleasable, refused.Code);
            Assert.Contains($"NIR în ciornă din {Today:dd.MM.yyyy}", refused.Message, StringComparison.Ordinal);
        }

        await Send(new CancelGoodsReceipt(received.ReceiptId));
        Assert.False((await Send(new GetSupplierInvoice(received.InvoiceId))).Lines.Single().IsReceivedAfter);
        await Send(new ReverseSupplierInvoice(received.InvoiceId, "Greșeală"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_reinvoicing_note_on_goods_invoiced_before_the_receipt_takes_the_whole_uncredited_unreturned_line_at_the_invoice_price()
    {
        async Task RefusesWhole(long invoiceId, long lineId, decimal qty, string with)
        {
            var refused = await Refused(() => GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, qty)));
            Assert.Equal(InvoiceErrorCodes.CreditWholeLine, refused.Code);
            Assert.Contains(with, refused.Message, StringComparison.Ordinal);
        }

        var (invoice, goods) = await GoodsAfterInvoice(10m);
        await RefusesWhole(invoice.InvoiceId, invoice.LineId, 6m, "toată cantitatea liniei (10)");

        // Alt preț, la cererea directă pe ciornă.
        var noteId = await GoodsCreditDraft(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
        var draft = await Send(new GetSupplierInvoice(noteId));
        var line = draft.Lines.Single();
        Task<SupplierInvoiceSaved> Save(decimal price) => Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 10m, price, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => Save(9m))).Code);

        // NIR-ul stornat după salvarea ciornei: nota nu mai are ce elibera, deci se salvează din nou.
        await Save(10m);
        await Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Recepție greșită"));
        Assert.Equal(InvoiceErrorCodes.CreditReasonRequired, (await Refused(() => Send(new ValidateSupplierInvoice(noteId)))).Code);

        // Marfă returnată, linie creditată în parte și linie cu reducere de preț.
        var returned = await GoodsAfterInvoice(10m);
        await ReturnOf(returned.Goods, 2m);
        await RefusesWhole(returned.Invoice.InvoiceId, returned.Invoice.LineId, 10m, "marfă returnată");
        var credited = await GoodsAfterInvoice(10m);
        await GoodsCredit(credited.Invoice.InvoiceId, null, (credited.Invoice.LineId, 4m));
        await RefusesWhole(credited.Invoice.InvoiceId, credited.Invoice.LineId, 6m, "deja o notă de credit");
        var rebated = await GoodsAfterInvoice(10m);
        await Rebate(rebated.Invoice.InvoiceId, (rebated.Invoice.LineId, 5m));
        await RefusesWhole(rebated.Invoice.InvoiceId, rebated.Invoice.LineId, 10m, "deja o reducere de preț");

        // Linia de pe o declarație vamală (aici numai legătura ei).
        var imported = await GoodsAfterInvoice(10m);
        await Execute("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, DestLineId,
                TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
            SELECT CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, 'Purchasing.CustomsDeclaration', 1, 1, TransactionTypeId, 'CUSTOMS', 10, 2, 1
            FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestLineId = @line
            """, new { line = imported.Goods.NirLine });
        await RefusesWhole(imported.Invoice.InvoiceId, imported.Invoice.LineId, 10m, "declarație vamală");
    }

    /// <summary>
    /// Un al doilea NIR făcut din factură între salvarea și validarea notei: TVA-ul de pe notă e numai al primului, deci nota se salvează din nou; apoi eliberează
    /// amândouă NIR-urile.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_note_saved_before_another_receipt_from_the_invoice_is_saved_again_and_releases_both_receipts()
    {
        var (invoice, goods) = await GoodsAfterInvoice(10m, accepted: 6m);
        var noteId = await GoodsCreditDraft(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
        var more = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.InvoiceId, invoice.LineId, 4m, null, null)], null, goods.Nir.Header.WarehouseId))).Single().Id;
        Assert.Equal(InvoiceErrorCodes.ReceiptNotReleasable, (await Refused(() => Send(new ValidateSupplierInvoice(noteId)))).Code);
        await ValidatedReceipt(more, 4m);

        var stale = await Refused(() => Send(new ValidateSupplierInvoice(noteId)));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, stale.Code);
        Assert.Contains("anulați nota și faceți alta din factură", stale.Message, StringComparison.Ordinal);

        var draft = await Send(new GetSupplierInvoice(noteId));
        var line = draft.Lines.Single();
        Assert.Equal(-12.60m, line.ReceiptVatAmountRon);
        await Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 10m, 10m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote' AND DeactivatedByDocumentId = @noteId",
            new { noteId }));
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(goods.Supplier));
    }

    /// <summary>
    /// Nota pe două linii, iar NIR-ul uneia stornat după salvarea ei: linia aceea nu mai are ce elibera, deci nota se salvează din nou. Validată cu TVA-ul de la salvare,
    /// ar fi lăsat −21 pe 408 și 21 pe 4428 fără marfă.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_note_on_two_lines_is_saved_again_after_the_receipt_of_one_of_them_was_reversed()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (first, uom) = await NewStockItem();
        var (second, _) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(first, uom, 10m, 10m), OrderLine(second, uom, 10m, 10m));
        var invoiceId = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [.. order.Lines.Select(l => OrderPick(order.Header.Id, l.Id, 10m))],
            Header(Unique("GB "))))).Id;
        await Send(new ValidateSupplierInvoice(invoiceId));
        var lines = (await Send(new GetSupplierInvoice(invoiceId))).Lines.OrderBy(l => l.LineNumber).ToList();
        var receiptId = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [.. lines.Select(l => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoiceId, l.Id, 10m, null, null))], null, warehouse))).Single().Id;
        var counted = await Send(new GetGoodsReceipt(receiptId));
        var h = counted.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [.. counted.Lines.Select(l => CountedLine(l, 10m))], h.RowVersion));
        await Send(new ValidateGoodsReceipt(receiptId));

        var noteId = await GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lines[0].Id, 10m), (lines[1].Id, 10m));
        var receipt = await Send(new GetGoodsReceipt(receiptId));
        await Send(new ReverseGoodsReceipt(receiptId, [receipt.Lines.Single(l => l.ItemVariantId == lines[0].ItemVariantId).Id], null, "Recepție greșită"));
        var stale = await Refused(() => Send(new ValidateSupplierInvoice(noteId)));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, stale.Code);
        Assert.Contains("pentru linia 1 s-au schimbat", stale.Message, StringComparison.Ordinal);

        var draft = await Send(new GetSupplierInvoice(noteId));
        await Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, 10m, 10m, null, null, null, null, null, null, null))], null,
            draft.Header.RowVersion));
        Assert.Equal([0m, -21m], (await Send(new GetSupplierInvoice(noteId))).Lines.OrderBy(l => l.LineNumber).Select(l => l.ReceiptVatAmountRon));
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal((-121m, 21m, 0m, 0m), await AccountsOf(supplier));
        Assert.Equal((100m, 21m), await NotInvoicedOf(supplier));
    }

    /// <summary>
    /// Marfa primită peste factură (12 la 10 facturate, acceptată cu dreptul de peste toleranță): cele 2 în plus se facturează din NIR, potrivite cu el, cu TVA-ul dedus
    /// direct (NIR-ul nu l-a pus pe 4428); ce trece de ele rămâne diferență de potrivire. Cât sunt pe altă factură, linia nu se eliberează (53432). Eliberată, nota nu se mai poate storna, fiindcă 12 nu mai încap pe linia facturii (53426).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Goods_received_over_the_invoice_are_invoiced_separately_and_hold_the_release_until_that_invoice_is_gone()
    {
        Permissions.Add(PurchasingPermissions.ReceiptAcceptOverTolerance);
        var (invoice, goods) = await GoodsAfterInvoice(10m, accepted: 12m);
        Assert.Equal((-20m, 0m, 21m, -121m), await AccountsOf(goods.Supplier));
        Assert.Equal((20m, 0m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => InvoiceDraftOn(goods, 3m))).Code);
        var extra = await InvoiceDraftOn(goods, 2m);
        async Task<InvoiceMatchDto> Matched(decimal qty)
        {
            var draft = await Send(new GetSupplierInvoice(extra));
            var line = draft.Lines.Single();
            await Send(new SaveSupplierInvoice(extra, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
                [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, qty, 10m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
            return (await Send(new GetSupplierInvoice(extra))).Matches!.Single();
        }

        var difference = await Matched(3m);
        Assert.Equal((InvoiceMatchResult.QuantityDifference, 1m), (difference.Result, difference.QtyDiff));
        Assert.Equal(InvoiceMatchResult.Ok, (await Matched(2m)).Result);
        var validated = await Send(new ValidateSupplierInvoice(extra));
        Assert.Null(validated.PaymentBlockReason);
        Assert.Equal((byte)InvoiceMatchStatus.Matched, (await Send(new GetSupplierInvoice(extra))).Header.MatchStatus);
        Assert.Equal((0m, 0m, 25.20m, -145.20m), await AccountsOf(goods.Supplier));
        Assert.Equal((0m, 0m), await NotInvoicedOf(goods.Supplier));
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => InvoiceDraftOn(goods, 1m))).Code);

        foreach (var action in new Func<Task>[] { () => GoodsCreditDraft(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m)),
            () => Send(new ReverseSupplierInvoice(invoice.InvoiceId, "Greșeală")) })
        {
            var refused = await Refused(action);
            Assert.Equal(InvoiceErrorCodes.ReceiptNotReleasable, refused.Code);
            Assert.Contains("(2) este pe altă factură", refused.Message, StringComparison.Ordinal);
        }

        await Send(new ReverseSupplierInvoice(extra, "Greșeală"));
        Assert.Equal((-20m, 0m, 21m, -121m), await AccountsOf(goods.Supplier));
        var noteId = await GoodsCredit(invoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.LineId, 10m));
        Assert.Equal((-145.20m, 25.20m, 0m, 0m), await AccountsOf(goods.Supplier));
        await UndoAllocations(noteId);
        var over = await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")));
        Assert.Equal(InvoiceErrorCodes.CreditReceiptReinvoiced, over.Code);
        Assert.Contains("mai multă marfă decât s-a facturat", over.Message, StringComparison.Ordinal);
        await Send(new ValidateSupplierInvoice(await InvoiceDraftOn(goods, 12m)));
        Assert.Equal((0m, 0m, 25.20m, -145.20m), await AccountsOf(goods.Supplier));
    }
}
