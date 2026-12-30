using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Cantitățile facturii și ale notei de credit la un articol cu factor de UM care nu împarte exact (cutie de 12): linia nemodificată rămâne întreagă, cu valoarea ei, la
/// salvarea din nou, cu oricâte zecimale ar avea cantitățile firmei (R219).
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    private const decimal BoxPrice = 120_000m;

    /// <summary>100 de bucăți facturate = 8,333333 cutii; la 6 zecimale 8,333333 × 12 = 99,999996, deci linia întreagă se recunoaște în cutii, nu în bucăți.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_reinvoicing_note_on_a_line_with_an_inexact_unit_factor_is_saved_again_unchanged_and_validated(int decimals) => WithQuantityDecimals(decimals, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(10m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 100m);

        // Factura salvată din nou neschimbată rămâne pe 100 de bucăți și pe valoarea ei.
        await SaveAgain(invoiceId);
        var invoiced = (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single();
        Assert.Equal((12m, 8.333333m, 100m, 1_000_000m), (invoiced.UomFactor, invoiced.Qty, invoiced.QtyBase, invoiced.NetAmount));
        await Send(new ValidateSupplierInvoice(invoiceId));

        var noteId = await GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (invoiced.Id, invoiced.QtyBase));
        Assert.Equal((-8.333333m, -100m, -1_000_000m), await QuantitiesOf(noteId));
        await SaveAgain(noteId);
        Assert.Equal((-8.333333m, -100m, -1_000_000m), await QuantitiesOf(noteId));

        // O parte din linie e refuzată și acum; cantitatea pusă la loc e din nou linia întreagă.
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => SaveAgain(noteId, -8m))).Code);
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => SaveAgain(noteId, -8.33m))).Code);
        // La 3 zecimale 8,3333 × 12 se rotunjește la 100, dar 8,3333 cutii nu sunt linia: altfel pe 408 ar rămâne diferența de valoare, 4,00 lei.
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => SaveAgain(noteId, -8.3333m))).Code);
        await SaveAgain(noteId, 8.333333m);
        await Send(new ValidateSupplierInvoice(noteId));

        var note = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal((SupplierInvoiceStatus.Validated, CreditNoteReason.ToBeReinvoiced), (note.Header.Status, note.Header.CreditReason));
        Assert.Equal((-8.333333m, -100m, -1_000_000m), await QuantitiesOf(noteId));
        Assert.Equal(0m, await InvoicedOnLine(receiptLineId));
    });

    /// <summary>
    /// Restul facturat în plus, 20 de bucăți = 1,666667 cutii: la 6 zecimale 1,666667 × 12 = 20,000004, peste limita de 20, dar în cutii e chiar restul. Peste rest se
    /// refuză și acum.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task An_over_invoiced_rest_with_an_inexact_unit_factor_is_credited_whole(int decimals) => WithQuantityDecimals(decimals, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(8m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 96m);
        await SaveAgain(invoiceId, 10m);
        await Send(new ValidateSupplierInvoice(invoiceId));
        var lineId = (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single().Id;
        await GoodsCredit(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));

        var noteId = await GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 20m));
        await SaveAgain(noteId);
        Assert.Equal((-1.666667m, -20m, -200_000m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -1m);
        Assert.Equal((-1m, -12m, -120_000m), await QuantitiesOf(noteId));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => SaveAgain(noteId, -1.67m))).Code);
        await SaveAgain(noteId, -1.666667m);
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal((-1.666667m, -20m, -200_000m), await QuantitiesOf(noteId));
        Assert.Equal(96m, await InvoicedOnLine(receiptLineId));
    });

    /// <summary>
    /// Din NIR-ul de 120 de bucăți s-au facturat 119,999996, deci din cele 100 returnate se creditează cel mult 99,999996. În cutii amândouă sunt 8,333333: cantitatea
    /// schimbată și scrisă la loc e limita, nu linia returului, pe care verificarea notei ar refuza-o.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_return_note_at_its_limit_is_written_back_when_the_return_line_looks_the_same() => WithQuantityDecimals(6, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(10m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 119.999996m);
        await Send(new ValidateSupplierInvoice(invoiceId));
        var returned = await ReturnOf(new Goods(0, await Send(new GetGoodsReceipt(receiptId)), invoiceId, []), 100m);
        Assert.Equal((100m, 8.333333m), (await Send(new GetSupplierReturn(returned.ReturnId))).Lines.Select(l => (l.QtyBase, l.Qty)).Single());

        var noteId = await ReturnCreditDraft(returned, 99.999996m);
        await SaveAgain(noteId, -8m);
        Assert.Equal((-8m, -96m, -960_000m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -8.333333m);
        Assert.Equal((-8.333333m, -99.999996m, -999_999.96m), await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>
    /// Restul unui retur creditat în parte, 80 de bucăți = 6,666667 cutii, se recunoaște și după ce s-a schimbat: la returul din NIR (100 din cele 200 returnate de pe
    /// aceeași linie, cu 20 creditate) și la cel fără NIR (120, cu 40 pe altă notă, încă în ciornă). Cantitatea înmulțită înapoi, 80,000004, ar trece de rest.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task The_rest_of_a_partly_credited_return_is_written_back_whole(bool fromReceipt) => WithQuantityDecimals(6, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(20m);
        var receipt = await Send(new GetGoodsReceipt(receiptId));
        (long ReturnId, long LineId) returned;
        if (fromReceipt)
        {
            var goods = new Goods(receipt.Header.PartnerId, receipt, await InvoiceFor(receiptId, receiptLineId, 240m), []);
            await Send(new ValidateSupplierInvoice(goods.InvoiceId));
            returned = await ReturnOf(goods, 100m);
            await ReturnOf(goods, 100m);
            await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(returned, 20m)));
        }
        else
        {
            var line = receipt.Lines.Single();
            var manual = await Send(new SaveSupplierReturn(null, null, receipt.Header.PartnerId, receipt.Header.WarehouseId, Today, "RON", null, "Marfă neconformă", true, null, null,
                null, null, [new SupplierReturnLineInput(null, line.ItemVariantId, line.UomId, 10m, null, null, BoxPrice, null)], null));
            await Send(new ValidateSupplierReturn(manual.Id));
            returned = (manual.Id, (await Send(new GetSupplierReturn(manual.Id))).Lines.Single().Id);
            await ReturnCreditDraft(returned, 40m);
        }

        var noteId = await ReturnCreditDraft(returned, 80m);
        await SaveAgain(noteId, -6m);
        Assert.Equal((-6m, -72m, -720_000m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -6.666667m);
        Assert.Equal((-6.666667m, -80m, -800_000m), await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>
    /// Cantitatea scrisă de om se ia întocmai, cu valoarea ei, ca pe factura furnizorului: pe linia facturată manual și, ca limită (A5 4.11), pe linia din NIR schimbată și
    /// apoi scrisă la loc. 8,333333 cutii × 120.000 lei sunt 999.999,96, nu 1.000.000,00, iar la 6 zecimale sunt 99,999996 bucăți.
    /// </summary>
    [Theory]
    [InlineData(3, "100")]
    [InlineData(6, "99.999996")]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_written_quantity_is_taken_with_its_own_value(int decimals, string baseText) => WithQuantityDecimals(decimals, async () =>
    {
        var expected = (8.333333m, decimal.Parse(baseText, System.Globalization.CultureInfo.InvariantCulture), 999_999.96m);
        var (receiptId, receiptLineId) = await ReceivedInBoxes(10m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 100m);
        await SaveAgain(invoiceId, 8m);
        await SaveAgain(invoiceId, 8.333333m);
        Assert.Equal(expected, await QuantitiesOf(invoiceId));

        var (variant, uom) = await NewStockItem();
        var manual = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), await NewSupplier(), "RON", Header(Unique("GM ")),
            [new SupplierInvoiceLineInput(null, variant, await BoxOf12(variant, uom), 8.333333m, BoxPrice, null, null, null, null, null, null, null)], null, null));
        Assert.Equal(expected, await QuantitiesOf(manual.Id));
        await SaveAgain(manual.Id);
        Assert.Equal(expected, await QuantitiesOf(manual.Id));
    });

    /// <summary>
    /// La preț schimbat linia rămâne pe cantitatea ei de bază, iar valoarea se socotește din cantitatea scrisă pe linie: 8,333333 × 120.001 = 1.000.008,29. Scris la loc
    /// prețul de la generare, valoarea e tot a cantității scrise.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_changed_price_keeps_the_base_quantity(int decimals) => WithQuantityDecimals(decimals, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(10m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 100m);

        await SaveAgain(invoiceId, price: 120_001m);
        Assert.Equal((8.333333m, 100m, 1_000_008.29m), await QuantitiesOf(invoiceId));
        await SaveAgain(invoiceId, price: BoxPrice);
        Assert.Equal((8.333333m, 100m, 999_999.96m), await QuantitiesOf(invoiceId));
    });

    /// <summary>
    /// Nota pe toată linia unei facturi socotite de furnizor din cantitatea scrisă (0,083333 cutii × 48.000 = 3.999,98) are chiar valoarea ei, cu minus: la generare, la salvarea din nou și după ce
    /// cantitatea sau prețul s-a schimbat și s-a scris la loc.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_note_on_the_whole_line_has_the_value_of_the_invoice(int decimals) => WithQuantityDecimals(decimals, async () =>
    {
        var (service, uom) = await ServiceItem();
        var center = await CostCenter();
        var invoice = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), await NewSupplier(), "RON", Header(Unique("GS "), center),
            [new SupplierInvoiceLineInput(null, service, await BoxOf12(service, uom), 0.083333m, 48_000m, null, null, null, null, null, null, null)], null, null));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var line = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single();
        var whole = (-0.083333m, -line.QtyBase, -3_999.98m);

        var noteId = await CreditDraft(invoice.Id, line.Id, line.QtyBase, center);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await SaveAgain(noteId);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await SaveAgain(noteId, -0.04m);
        Assert.Equal((-0.04m, -0.48m, -1_920m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -0.083333m);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: 24_000m);
        await SaveAgain(noteId, price: 48_000m);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>
    /// Nota pe toată linia unei facturi din comandă (100 de bucăți, 1.000.000,00): cu prețul schimbat și scris la loc nota are din nou valoarea facturii, la fel ca atunci când
    /// se schimbă cantitatea și se scrie la loc. Cantitatea scrisă cu mai puține zecimale (7,9167, 8,3333) rămâne cum e scrisă, cu valoarea ei, pe orice drum.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_price_written_back_gives_the_note_the_value_of_the_invoice_again(int decimals) => WithQuantityDecimals(decimals, async () =>
    {
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(await NewSupplier(), await NewWarehouse(), OrderLine(variant, await BoxOf12(variant, uom), 10m, BoxPrice));
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 100m)], Header(Unique("GP "))));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var line = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single();
        var whole = (-8.333333m, -100m, -1_000_000m);

        var noteId = await CreditDraft(invoice.Id, line.Id, 100m, await CostCenter());
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: 119_000m);
        Assert.Equal((-8.333333m, -100m, -991_666.67m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: BoxPrice);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        var part = (-7.9167m, decimals == 3 ? -95m : -95.0004m, -950_004m);
        await SaveAgain(noteId, -7.9167m);
        Assert.Equal(part, await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: 119_000m);
        await SaveAgain(noteId, price: BoxPrice);
        Assert.Equal(part, await QuantitiesOf(noteId));
        await SaveAgain(noteId, -8.3333m);
        Assert.Equal((-8.3333m, decimals == 3 ? -100m : -99.9996m, -999_996m), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -8.333333m);
        Assert.Equal(whole, await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>
    /// Linia într-o unitate mai mică decât cea de bază, la o firmă cu 3 zecimale: 10 grame cu stocul în kilograme, 5 bucăți cu stocul în cutii. Cantitatea notei rămâne cea
    /// scrisă, cu valoarea ei, deși cantitatea de bază se rotunjește (1,5 g = 0,002 kg), iar linia întreagă are cantitatea și valoarea facturii.
    /// </summary>
    [Theory]
    [InlineData("0.001", "10", "50", "0.010", "1.5", "0.002")]
    [InlineData("0.083333", "5", "120", "0.417", "1", "0.083")]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_unit_smaller_than_the_base_unit_keeps_the_written_quantity_and_its_value(string factorText, string qtyText, string priceText, string baseText, string partText,
        string partBaseText) => WithQuantityDecimals(3, async () =>
    {
        static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var (qty, price, qtyBase, part, partBase) = (D(qtyText), D(priceText), D(baseText), D(partText), D(partBaseText));
        var (service, uom) = await ServiceItem();
        var center = await CostCenter();
        var invoice = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), await NewSupplier(), "RON", Header(Unique("GM "), center),
            [new SupplierInvoiceLineInput(null, service, await UnitOf(service, uom, D(factorText)), qty, price, null, null, null, null, null, null, null)], null, null));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var line = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single();
        Assert.Equal(qtyBase, line.QtyBase);

        var noteId = await CreditDraft(invoice.Id, line.Id, line.QtyBase, center);
        Assert.Equal((-qty, -qtyBase, -qty * price), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -part);
        Assert.Equal((-part, -partBase, -part * price), await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: price + 10m);
        Assert.Equal((-part, -partBase, -part * (price + 10m)), await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: price);
        Assert.Equal((-part, -partBase, -part * price), await QuantitiesOf(noteId));
        await SaveAgain(noteId, -qty, price + 10m);
        Assert.Equal((-qty, -qtyBase, -qty * (price + 10m)), await QuantitiesOf(noteId));
        await SaveAgain(noteId, price: price);
        Assert.Equal((-qty, -qtyBase, -qty * price), await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>Reducerea de preț e o valoare, nu o cantitate: suma schimbată pe ciornă rămâne întreagă și pe linia facturată în bucăți, cu stocul în cutii de 16 (0,0625).</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task A_changed_price_rebate_keeps_its_amount_on_a_unit_smaller_than_the_base_unit() => WithQuantityDecimals(3, async () =>
    {
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(await NewSupplier(), await NewWarehouse(), OrderLine(variant, await UnitOf(variant, uom, 0.0625m), 80m, 10m));
        var draft = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 5m)], null, null));
        var receipt = await ValidatedReceipt(draft.Single().Id, 80m);
        var invoiceId = await InvoiceFor(receipt.Header.Id, receipt.Lines[0].Id, receipt.Lines[0].AcceptedQtyBase);
        await Send(new ValidateSupplierInvoice(invoiceId));
        var noteId = await RebateDraft(invoiceId, ((await Send(new GetSupplierInvoice(invoiceId))).Lines.Single().Id, 90m));
        Assert.Equal((-1m, -0.063m, -90m), await QuantitiesOf(noteId));

        await SaveAgain(noteId, price: 100m);
        Assert.Equal((-1m, -0.063m, -100m), await QuantitiesOf(noteId));
        await Send(new ValidateSupplierInvoice(noteId));
    });

    /// <summary>La o firmă care rotunjește spre zero, 4 bucăți din cutia de 12 (0,333333 cutii) rămân 4, nu 3,999, pe factură și pe nota ei.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task Rounding_toward_zero_does_not_lose_from_the_taken_quantity() => WithQuantityDecimals(3, async () =>
    {
        var (receiptId, receiptLineId) = await ReceivedInBoxes(1m);
        var invoiceId = await InvoiceFor(receiptId, receiptLineId, 4m);
        Assert.Equal((0.333333m, 4m, 40_000m), await QuantitiesOf(invoiceId));
        await SaveAgain(invoiceId);
        await Send(new ValidateSupplierInvoice(invoiceId));
        Assert.Equal(4m, await InvoicedOnLine(receiptLineId));

        var lineId = (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single().Id;
        var noteId = await GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 4m));
        Assert.Equal((-0.333333m, -4m, -40_000m), await QuantitiesOf(noteId));
        await SaveAgain(noteId);
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal(0m, await InvoicedOnLine(receiptLineId));
    }, MidpointRounding.ToZero);

    /// <summary>NIR validat, comandat și recepționat la cutia de 12 bucăți.</summary>
    private async Task<(long ReceiptId, long ReceiptLineId)> ReceivedInBoxes(decimal boxes)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, await BoxOf12(variant, uom), boxes, BoxPrice));
        var nir = await ReceiptFrom(order, boxes);
        return (nir.Header.Id, nir.Lines[0].Id);
    }

    private async Task<long> InvoiceFor(long receiptId, long receiptLineId, decimal qtyBase) =>
        (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"), [new GenerationPick(Receipt, receiptId, receiptLineId, qtyBase, null, null)],
            Header(Unique("GU "))))).Id;

    /// <summary>Salvarea din ecran a documentului cu o linie: neschimbat sau cu altă cantitate, în unitatea de măsură a liniei, ori cu alt preț.</summary>
    private async Task SaveAgain(long documentId, decimal? qty = null, decimal? price = null)
    {
        var draft = await Send(new GetSupplierInvoice(documentId));
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(documentId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo, draft.Header.CostCenterId),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, qty ?? line.Qty, price ?? line.UnitPrice, null, null, null, null, null, null, null)], null,
            draft.Header.RowVersion));
    }

    private async Task<(decimal Qty, decimal QtyBase, decimal NetAmount)> QuantitiesOf(long documentId)
    {
        var line = (await Send(new GetSupplierInvoice(documentId))).Lines.Single();
        return (line.Qty, line.QtyBase, line.NetAmount);
    }

    /// <summary>Cantitatea liniei de NIR facturată prin legăturile active.</summary>
    private Task<decimal> InvoicedOnLine(long receiptLineId) => Query<decimal>("""
        SELECT ISNULL(SUM(Qty), 0) FROM core.DocumentLink
        WHERE CompanyId = @company AND SourceDocumentType = 'Purchasing.GoodsReceipt' AND SourceLineId = @receiptLineId AND ConsumptionGroup = 'INVOICE' AND State = 2;
        """, new { company = Database.CompanyId, receiptLineId });
}
