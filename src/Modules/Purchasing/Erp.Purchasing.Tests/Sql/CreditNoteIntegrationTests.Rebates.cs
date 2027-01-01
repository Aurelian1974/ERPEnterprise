using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Invoices;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Reducerea de preț pe marfa facturată și recepționată (02.04, A5 4.11; R212): nota FS-MAN legată de linia facturii, cu motivul „reducere de preț”. Scade factura
/// („401 = 408”) și corectează costul mărfii prin CA („371 / 607 = 408”), deci 408 rămâne la zero.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    private async Task<long> RebateDraft(long invoiceId, params (long LineId, decimal Net)[] picks) =>
        (await Send(new GenerateSupplierRebateNote(null, [.. picks.Select(p => new RebatePick(invoiceId, p.LineId, p.Net))], Header(Unique("RP "))))).Id;

    private async Task<long> Rebate(long invoiceId, params (long LineId, decimal Net)[] picks)
    {
        var id = await RebateDraft(invoiceId, picks);
        await Send(new ValidateSupplierInvoice(id));
        return id;
    }

    /// <summary>Contarea, ca de Worker, a evenimentelor furnizorului și a corecțiilor de cost.</summary>
    private async Task SettleWithCosts(int supplier)
    {
        await Settle(supplier);
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.CostStocAjustat' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<CostStocAjustat>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    /// <summary>La fel, cu centrul de cost implicit al firmei (C1 3.2), cerut de cheltuiala corecției: documentul CA nu are centru de cost.</summary>
    private async Task SettleWithExpenses(int supplier, int? center = null)
    {
        const string setting = "Fin.Posting.DefaultCostCenterId";
        await Execute("INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@CompanyId, @setting, @center, 1)",
            new { Database.CompanyId, setting, center = (center ?? await CostCenter()).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        try
        {
            await SettleWithCosts(supplier);
        }
        finally
        {
            await Execute("DELETE FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = @setting", new { Database.CompanyId, setting });
        }
    }

    /// <summary>Soldurile NIR-ului, ale documentelor de factură și ale corecțiilor de cost făcute de ele (debit minus credit).</summary>
    private async Task<Dictionary<string, decimal>> WithCosts(Goods goods, params long[] documents)
    {
        var balances = await GoodsBalances(goods, documents);
        foreach (var (code, amount) in await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = 'Inventory.CostAdjustment.CA' AND e.SourceDocumentId IN (SELECT Id FROM inv.LandedCost WHERE SupplierInvoiceId IN @documents)
            GROUP BY a.Code;
            """, new { documents }))
        {
            balances[code] = balances.GetValueOrDefault(code) + amount;
        }

        return balances;
    }

    /// <summary>Corecțiile de cost ale documentului: suma, felul (3 = reducere după recepție), starea (2 = validat).</summary>
    private Task<IReadOnlyList<(decimal Amount, byte SourceKind, byte Status)>> CostDocuments(long documentId) =>
        QueryList<(decimal, byte, byte)>("SELECT Amount, SourceKind, [Status] FROM inv.LandedCost WHERE SupplierInvoiceId = @documentId ORDER BY Id", new { documentId });

    /// <summary>Valoarea de cost a intrării din NIR.</summary>
    private Task<decimal> ReceiptCost(Goods goods) =>
        Query<decimal>("""
            SELECT SUM(m.CostAmount) FROM inv.StockMovement AS m JOIN purch.GoodsReceiptLineTracking AS t ON t.Id = m.SourceLineId
            WHERE m.SourceDocumentType = 'Purchasing.GoodsReceipt' AND t.LineId = @line
            """, new { line = goods.NirLine });

    /// <summary>Factura pe NIR-ul de 10 bucăți × 10 lei, cu alt preț; diferența de preț e hotărâtă, dacă se dă decizia.</summary>
    private async Task<(Goods Goods, long InvoiceId, long LineId)> InvoicedAt(decimal price, MatchDecision? decision, int? supplier = null)
    {
        var goods = await GoodsInvoiceOf(supplier, 10m, false);
        var invoiceId = await InvoiceDraftOn(goods, 10m);
        var draft = await Send(new GetSupplierInvoice(invoiceId));
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(invoiceId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 10m, price, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(invoiceId));
        var invoice = await Send(new GetSupplierInvoice(invoiceId));
        if (decision is { } d)
        {
            await Send(new DecideInvoiceDifference(invoiceId, invoice.Matches!.Single(m => m.Result == InvoiceMatchResult.PriceDifference).Id, d, "Preț greșit"));
        }

        return (goods, invoiceId, invoice.Lines.Single().Id);
    }

    /// <summary>Diferențele facturii față de NIR, toate hotărâte „notă de credit cerută”.</summary>
    private async Task RequestCredit(long invoiceId)
    {
        foreach (var match in (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Where(m => m.Result is InvoiceMatchResult.QuantityDifference
            or InvoiceMatchResult.PriceDifference))
        {
            await Send(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.CreditNoteRequested, "Preț greșit"));
        }
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_price_rebate_lowers_the_invoice_and_the_cost_of_the_goods_and_leaves_408_at_zero(bool vatOnCollection)
    {
        // NIR și factură de 10 × 10 lei + TVA, reducere de 40 + 8,40.
        var goods = await GoodsInvoice(10m, vatOnCollection, 10m);
        var noteId = await RebateDraft(goods.InvoiceId, (goods.Lines[0], 40m));
        var draft = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal(("FS-MAN", SupplierInvoiceKind.CreditNote, (CreditNoteReason?)CreditNoteReason.PriceRebate, goods.InvoiceId, vatOnCollection, -40m, -8.40m),
            (draft.Header.TransactionCode, draft.Header.DocKind, draft.Header.CreditReason, draft.Header.ReversedInvoiceId!.Value, draft.Header.IsVatOnCollection,
                draft.Header.NetAmount, draft.Header.VatAmount));
        var line = draft.Lines.Single();
        Assert.Equal((-1m, 40m, InvoiceLineKind.Goods, goods.Lines[0], null), (line.Qty, line.UnitPrice, line.LineKind, line.SourceLineId!.Value, line.CostAdjustmentRon));

        await Send(new ValidateSupplierInvoice(noteId));

        Assert.Equal(-40m, (await Send(new GetSupplierInvoice(noteId))).Lines.Single().CostAdjustmentRon);
        Assert.Equal([(-40m, (byte)3, (byte)2)], await CostDocuments(noteId));
        Assert.Equal(60m, await ReceiptCost(goods));
        // Cantitatea rămâne facturată și necreditată: nota de valoare nu consumă linia facturii și nu atinge legătura cu NIR-ul.
        Assert.Equal((10m, 0), (await InvoicedOn(goods), await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = @type AND DestDocumentId = @noteId",
            new { type = PurchaseDocumentTypes.SupplierCreditNote, noteId })));

        await SettleWithCosts(goods.Supplier);
        Assert.Equal((-72.60m, 0m), (await Open(goods.InvoiceId), await Open(noteId)));
        var balances = await WithCosts(goods, goods.InvoiceId, noteId);
        Assert.Equal((0m, 60m, -72.60m, 0m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "401"), Of(balances, "609")));
        Assert.Equal(vatOnCollection ? (12.60m, 0m) : (0m, 12.60m), (Of(balances, "4428"), Of(balances, "4426")));

        // Analiza achizițiilor: valoare, fără cantitate.
        Assert.Equal((0m, 40m), await Query<(decimal, decimal)>("SELECT QtyBase, ValueRon FROM purch.vw_PurchaseFact WHERE DocType = @type AND DocId = @noteId",
            new { type = PurchaseDocumentTypes.SupplierCreditNote, noteId }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_part_of_a_price_rebate_on_goods_already_issued_goes_to_the_cost_of_sales()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var h = goods.Nir.Header;
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", goods.InvoiceId, "T", Today, Today,
            null, false, [new StockMovementRequest(goods.InvoiceId, 1, "ISSUE_SALE", h.DepotId, h.WarehouseId, goods.Nir.Lines[0].ItemVariantId, -4m, null, null, null, null,
                null, null, null, null)]), Ct));

        var noteId = await Rebate(goods.InvoiceId, (goods.Lines[0], 40m));
        await SettleWithExpenses(goods.Supplier);

        // 40 lei pe 10 bucăți: 24 pe cele 6 din stoc, 16 pe cele 4 ieșite.
        var balances = await WithCosts(goods, goods.InvoiceId, noteId);
        Assert.Equal((0m, 76m, -16m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "607")));
    }

    /// <summary>
    /// Reducerea după un retur: NIR și factură de 100, retur și FS-RT de 4 bucăți (−40), apoi reduceri de 50 și de 10. Contul de stoc rămâne egal cu valoarea stocului. La
    /// FIFO, partea bucăților returnate trece pe cheltuială, ca la marfa ieșită (S3 3.3): 20, apoi 24. La CMP reducerea rămâne întreagă pe marfa din stoc.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(ValuationMethod.Fifo, 30, 24)]
    [InlineData(ValuationMethod.WeightedAverage, 10, 0)]
    public async Task A_price_rebate_after_a_return_keeps_the_stock_account_equal_to_the_value_of_the_stock(ValuationMethod method, int first, int second)
    {
        var goods = await GoodsInvoiceValued(method, 10m, null, 10m, false, 10m);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(await ReturnOf(goods, 4m), 4m)));
        async Task AssertStock(decimal expected)
        {
            await SettleWithExpenses(goods.Supplier);
            var warehouse = goods.Nir.Header.WarehouseId;
            var accounts = (await QueryList<(string Code, decimal Amount)>("""
                SELECT a.Code, SUM(l.DebitRon - l.CreditRon) FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId
                WHERE l.WarehouseId = @warehouse AND a.Code IN (N'371', N'607') GROUP BY a.Code
                """, new { warehouse })).ToDictionary(r => r.Code, r => r.Amount);
            var value = await Query<decimal>("SELECT SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse", new { warehouse });
            Assert.Equal((expected, expected), (value, Of(accounts, "371")));
        }

        await AssertStock(60m);
        await Rebate(goods.InvoiceId, (goods.Lines[0], 50m));
        await AssertStock(first);
        await Rebate(goods.InvoiceId, (goods.Lines[0], 10m));
        await AssertStock(second);
        Assert.Empty(await QueryList<int>("EXEC inv.usp_Stock_Verify @CompanyId = @CompanyId, @WarehouseId = @WarehouseId", new { Database.CompanyId, goods.Nir.Header.WarehouseId }));
    }

    /// <summary>
    /// Factura de 11 lei pe NIR-ul de 10 lei, cu nota de credit cerută: diferența de 10 lei a rămas pe 408, iar reducerea o acoperă întâi pe ea; costul ajunge la prețul
    /// facturii fără reducere.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(4, 6)]
    [InlineData(10, 0)]
    [InlineData(15, -5)]
    public async Task A_price_rebate_covers_first_the_price_difference_left_on_408(int rebate, int adjustment)
    {
        var (goods, invoiceId, lineId) = await InvoicedAt(11m, MatchDecision.CreditNoteRequested);
        Assert.Equal((byte?)3, (await Send(new GetSupplierInvoice(invoiceId))).Header.PaymentBlockReason);

        var noteId = await Rebate(invoiceId, (lineId, rebate));

        Assert.Equal((decimal)adjustment, (await Send(new GetSupplierInvoice(noteId))).Lines.Single().CostAdjustmentRon);
        Assert.Equal(adjustment == 0 ? [] : [((decimal)adjustment, (byte)3, (byte)2)], await CostDocuments(noteId));
        Assert.Equal(110m - rebate, await ReceiptCost(goods));
        var invoice = await Send(new GetSupplierInvoice(invoiceId));
        Assert.Equal((null, MatchDecision.CorrectedByDocument), (invoice.Header.PaymentBlockReason, invoice.Matches!.Single().Decision!.Value));

        // A doua reducere nu mai acoperă diferența încă o dată.
        var second = await Rebate(invoiceId, (lineId, 5m));
        Assert.Equal(-5m, (await Send(new GetSupplierInvoice(second))).Lines.Single().CostAdjustmentRon);
        await SettleWithCosts(goods.Supplier);
        var balances = await WithCosts(goods, invoiceId, noteId, second);
        Assert.Equal((0m, 105m - rebate, 0m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "4428")));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_is_refused_until_the_difference_from_the_receipt_is_decided_and_after_an_accepted_price_it_lowers_the_new_cost()
    {
        var undecided = await InvoicedAt(11m, null);
        Assert.Equal(InvoiceErrorCodes.DifferenceUndecided, (await Refused(() => RebateDraft(undecided.InvoiceId, (undecided.LineId, 10m)))).Code);

        // Prețul acceptat a corectat deja costul la 110, deci reducerea scade din el toată.
        var (goods, invoiceId, lineId) = await InvoicedAt(11m, MatchDecision.Accepted);
        Assert.Equal(110m, await ReceiptCost(goods));
        var noteId = await Rebate(invoiceId, (lineId, 10m));
        Assert.Equal((-10m, 100m), ((await Send(new GetSupplierInvoice(noteId))).Lines.Single().CostAdjustmentRon, await ReceiptCost(goods)));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_is_limited_to_the_value_left_on_the_line_and_checked_again_at_validation()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(goods.InvoiceId, (goods.Lines[0], 100.01m)))).Code);

        // Două ciorne de câte 60 pe o linie de 100: prima se validează, a doua e refuzată la validare; ciorna corectată la 40 trece.
        var first = await RebateDraft(goods.InvoiceId, (goods.Lines[0], 60m));
        var second = await RebateDraft(goods.InvoiceId, (goods.Lines[0], 60m));
        await Send(new ValidateSupplierInvoice(first));
        var refused = await Refused(() => Send(new ValidateSupplierInvoice(second)));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, refused.Code);
        Assert.Contains("40,00", refused.Message, StringComparison.Ordinal);

        var draft = await Send(new GetSupplierInvoice(second));
        Task<SupplierInvoiceSaved> Resave(decimal price, CreditNoteReason? reason = null) => Send(new SaveSupplierInvoice(second, null, goods.Supplier, null,
            Header(draft.Header.SupplierDocNo) with { CreditReason = reason },
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 1m, price, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => Resave(40.01m))).Code);
        // Motivul nu se schimbă pe o ciornă: linia ei e o valoare, nu o cantitate la prețul facturii.
        Assert.Equal(InvoiceErrorCodes.CreditReasonRequired, (await Refused(() => Resave(40m, CreditNoteReason.OverInvoiced))).Code);
        await Resave(40m);
        await Send(new ValidateSupplierInvoice(second));

        Assert.Equal((0m, 2), (await ReceiptCost(goods), (await CostDocuments(first)).Count + (await CostDocuments(second)).Count));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(goods.InvoiceId, (goods.Lines[0], 0.01m)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_counts_the_quantity_already_credited_from_the_invoice_or_from_a_return()
    {
        // Facturat 10, recepționat 6, creditate 4 facturate în plus: din linia de 100 au rămas 60.
        var (_, invoiceId, lineId) = await OverInvoiced();
        await RequestCredit(invoiceId);
        await GoodsCredit(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(invoiceId, (lineId, 60.01m)))).Code);
        await RebateDraft(invoiceId, (lineId, 60m));

        // Returnate și creditate 4 din 10: tot 60.
        var goods = await GoodsInvoice(10m, false, 10m);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(await ReturnOf(goods, 4m), 4m)));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(goods.InvoiceId, (goods.Lines[0], 60.01m)))).Code);
        await RebateDraft(goods.InvoiceId, (goods.Lines[0], 60m));

        // Returul dinaintea facturii nu are factura pe linie: nota lui scade factura făcută după el, deci intră la fel în limită.
        var returnedFirst = await GoodsInvoice(10m, false);
        var returned = await ReturnOf(returnedFirst, 4m);
        var later = await InvoiceDraftOn(returnedFirst, 10m);
        await Send(new ValidateSupplierInvoice(later));
        var returnNote = await ReturnCreditDraft(returned, 4m);
        await Send(new ValidateSupplierInvoice(returnNote));
        var laterLine = (await Send(new GetSupplierInvoice(later))).Lines.Single().Id;
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(later, (laterLine, 60.01m)))).Code);

        // Nota validată înainte de R216 nu are factura pe linie: se găsește după legăturile mărfii, deci limita e aceeași.
        await Execute("UPDATE purch.SupplierInvoiceLine SET CreditedInvoiceId = NULL WHERE InvoiceId = @returnNote", new { returnNote });
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(later, (laterLine, 60.01m)))).Code);
        await RebateDraft(later, (laterLine, 60m));
    }

    /// <summary>
    /// Factura cu două linii (6 și 4 bucăți × 10) din aceeași linie de NIR, 4 bucăți returnate și creditate: se scad o singură dată, deci au rămas 60 pe amândouă. Ce nu
    /// se cere pe o linie rămâne pentru cealaltă, iar a doua reducere vede ce a luat prima.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_returned_quantity_counts_once_over_the_invoice_lines_of_the_same_receipt_line()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        await RequestCredit(goods.InvoiceId);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(await ReturnOf(goods, 4m), 4m)));
        var (six, four) = (goods.Lines[0], goods.Lines[1]);
        async Task Exceeded(params (long LineId, decimal Net)[] picks) =>
            Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(goods.InvoiceId, picks))).Code);

        await Exceeded((six, 60.01m));
        await RebateDraft(goods.InvoiceId, (six, 60m));
        await Exceeded((four, 40.01m));
        await RebateDraft(goods.InvoiceId, (four, 40m));
        await Exceeded((six, 20.01m), (four, 40m));
        await RebateDraft(goods.InvoiceId, (six, 20m), (four, 40m));
        // Liniile unei note se judecă împreună: orice împărțire a celor 60 rămași e bună.
        await RebateDraft(goods.InvoiceId, (six, 40m), (four, 20m));
        await Exceeded((six, 40.01m), (four, 20m));

        await Rebate(goods.InvoiceId, (six, 50m));
        await Exceeded((four, 10.01m));
        await Exceeded((six, 10.01m));
        await Rebate(goods.InvoiceId, (four, 10m));
        await Exceeded((six, 0.01m));
        await Exceeded((four, 0.01m));

        // 7 returnate și creditate: 6 pe prima linie, plină, și 1 pe a doua.
        var more = await GoodsInvoice(10m, false, 6m, 4m);
        await RequestCredit(more.InvoiceId);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(await ReturnOf(more, 7m), 7m)));
        await InTransaction(async sp =>
        {
            var context = await sp.GetRequiredService<ISupplierInvoiceStore>().GetRebateContextAsync(Database.CompanyId, [.. more.Lines.Select(id => new RebateRequest(id, 0m, 0m))], null, Ct);
            Assert.Equal([(more.Lines[0], 6m), (more.Lines[1], 1m)], context.Lines.OrderBy(l => l.InvoiceLineId).Select(l => (l.InvoiceLineId, l.CreditedQtyBase)));
        });
    }

    /// <summary>
    /// La un preț unitar mare, împărțirea mărfii returnate între liniile facturii nu pierde bani: 2 și 1 bucăți × 100.000 din aceeași linie de NIR, una returnată și
    /// creditată, deci cei 200.000 rămași se pot cere în orice împărțire, la ban.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_returned_quantity_is_shared_between_the_invoice_lines_to_the_cent_at_a_high_unit_price()
    {
        var goods = await GoodsInvoiceValued(ValuationMethod.Fifo, 100_000m, null, 3m, false, 2m, 1m);
        await RequestCredit(goods.InvoiceId);
        await Send(new ValidateSupplierInvoice(await ReturnCreditDraft(await ReturnOf(goods, 1m), 1m)));

        await RebateDraft(goods.InvoiceId, (goods.Lines[0], 133_333.33m), (goods.Lines[1], 66_666.67m));

        var refused = await Refused(() => RebateDraft(goods.InvoiceId, (goods.Lines[0], 133_333.34m), (goods.Lines[1], 66_666.67m)));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, refused.Code);
    }

    /// <summary>
    /// Invers, reducerea întâi: linia de 100, facturată înaintea mărfii, cu 5 bucăți din 10 returnate și redusă cu 60. Nota din factură pe cele 5 ar scădea în total 110;
    /// pe 4 trece. Ciorna făcută înaintea reducerii e refuzată la validare.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_quantity_credited_after_a_price_rebate_stays_within_the_value_of_the_line()
    {
        var ((invoiceId, lineId), goods) = await GoodsAfterInvoice(10m);
        await ReturnOf(goods, 5m);
        var earlier = await GoodsCreditDraft(invoiceId, null, (lineId, 4m));
        await ResaveQty(earlier, 5m);
        await Rebate(invoiceId, (lineId, 60m));

        var refused = await Refused(() => GoodsCreditDraft(invoiceId, null, (lineId, 5m)));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, refused.Code);
        Assert.Contains("reducere de preț de 60,00", refused.Message, StringComparison.Ordinal);
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => Send(new ValidateSupplierInvoice(earlier)))).Code);

        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ResaveQty(earlier, 5m))).Code);
        await ResaveQty(earlier, 4m);
        await Send(new ValidateSupplierInvoice(earlier));
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(invoiceId, (lineId, 0.01m)))).Code);
    }

    /// <summary>Ciorna notei pe o linie, salvată din nou cu altă cantitate.</summary>
    private async Task ResaveQty(long noteId, decimal qty)
    {
        var draft = await Send(new GetSupplierInvoice(noteId));
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(noteId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, qty, line.UnitPrice, line.DiscountPct, null, null, null, null, null, null)], null,
            draft.Header.RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_is_asked_with_positive_amounts_once_per_line_on_validated_invoices_of_one_supplier()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var other = await GoodsInvoice(10m, false, 10m);
        Task<SupplierInvoiceSaved> Ask(params RebatePick[] picks) => Send(new GenerateSupplierRebateNote(null, picks, Header(Unique("RP "))));
        var pick = new RebatePick(goods.InvoiceId, goods.Lines[0], 10m);
        foreach (var wrong in new RebatePick[][] { [], [pick with { NetAmount = 0m }], [pick with { NetAmount = 10.005m }], [pick, pick] })
        {
            Assert.Equal("Picks", Assert.IsType<ErpValidationException>(await Refused(() => Ask(wrong))).Errors.Keys.Single().Split('[')[0], ignoreCase: true);
        }

        // Motivul „reducere de preț” nu merge pe nota pe cantități.
        Assert.IsType<ErpValidationException>(await Refused(() => GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.PriceRebate, (goods.Lines[0], 1m))));
        Assert.Equal(InvoiceErrorCodes.CurrencyMismatch, (await Refused(() => Ask(pick, new RebatePick(other.InvoiceId, other.Lines[0], 10m)))).Code);
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Ask(pick with { InvoiceId = long.MaxValue }))).Code);
        var draft = await InvoiceDraftOn(await GoodsInvoice(10m, false), 10m);
        var draftLine = (await Send(new GetSupplierInvoice(draft))).Lines.Single().Id;
        Assert.Equal(InvoiceErrorCodes.CreditInvoiceNotValidated,
            (await Refused(() => Ask(new RebatePick(draft, draftLine, 10m)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_cost_adjustment_is_written_only_on_a_validated_credit_note_of_the_company_in_a_transaction()
    {
        const string NotRebate = "Corecția se scrie numai pe o notă de credit validată a furnizorului.";
        var goods = await GoodsInvoice(10m, false, 10m);
        var draft = await RebateDraft(goods.InvoiceId, (goods.Lines[0], 10m));
        var noteId = await Rebate(goods.InvoiceId, (goods.Lines[0], 10m));
        var line = (await Send(new GetSupplierInvoice(noteId))).Lines.Single().Id;
        async Task<(int Number, string Message)> Call(long note, long lineId, int? company = null, bool inTransaction = true)
        {
            await using var connection = new SqlConnection(Database.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var transaction = inTransaction ? await connection.BeginTransactionAsync(Ct) : null;
            var error = await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync("EXEC purch.usp_SupplierInvoice_SetCostAdjustments @CompanyId = @company, @Id = @note, @Lines = @lines",
                new { company = company ?? Database.CompanyId, note, lines = JsonSerializer.Serialize(new[] { new { LineId = lineId, AmountRon = 1m } }) }, transaction));
            return (error.Number, error.Message);
        }

        Assert.Equal((50028, "Procedura de scriere se apelează într-o tranzacție deschisă."), await Call(noteId, line, inTransaction: false));
        Assert.Equal((53403, NotRebate), await Call(draft, line));
        Assert.Equal((53403, NotRebate), await Call(goods.InvoiceId, goods.Lines[0]));
        Assert.Equal((53403, NotRebate), await Call(noteId, line, company: Database.CompanyId + 1_000_000));
        Assert.Equal((53403, "O linie a corecției nu este a notei de credit."), await Call(noteId, goods.Lines[0]));

        // Nota pe cantitate are corecție numai pe linia de imobilizare (R214).
        var service = await ServiceInvoice(2m, 10m);
        var byQuantity = await Credit(service.InvoiceId, service.LineId, 1m, service.Center);
        Assert.Equal((53403, "Corecția se scrie numai pe nota de reducere de preț sau pe o linie de imobilizare."),
            await Call(byQuantity, (await Send(new GetSupplierInvoice(byQuantity))).Lines.Single().Id));
        var reversal = await Send(new ReverseSupplierInvoice(byQuantity, "Notă greșită"));
        Assert.Equal((53403, NotRebate), await Call(reversal.Id, (await Send(new GetSupplierInvoice(reversal.Id))).Lines.Single().Id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_needs_received_goods_and_follows_goods_received_after_the_invoice()
    {
        // Serviciul nu are cost de marfă de corectat.
        var service = await ServiceInvoice(10m, 10m);
        Assert.Equal(InvoiceErrorCodes.RebateInvalid, (await Refused(() => RebateDraft(service.InvoiceId, (service.LineId, 10m)))).Code);

        // Factura sosită înaintea mărfii: refuzată până la recepție, apoi corectează costul NIR-ului făcut din ea.
        var before = await ReceivedAfterInvoice(10m);
        Assert.Equal(InvoiceErrorCodes.RebateInvalid, (await Refused(() => RebateDraft(before.InvoiceId, (before.LineId, 10m)))).Code);
        var receipt = await ValidatedReceipt(before.ReceiptId, 10m);
        var goods = new Goods(receipt.Header.PartnerId, receipt, before.InvoiceId, [before.LineId]);
        var noteId = await Rebate(before.InvoiceId, (before.LineId, 10m));
        Assert.Equal((90m, -10m), (await ReceiptCost(goods), (await CostDocuments(noteId)).Single().Amount));

        // Linia altei facturi decât cea dată.
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => RebateDraft(before.InvoiceId, (service.LineId, 10m)))).Code);
    }

    /// <summary>
    /// Reducerea nu scade costul mărfii recepționate sub zero și o spune de la ciornă: din factura de 10 × 10 au venit 6 bucăți, deci cel mult 60. Marfa venită toată se
    /// poate reduce întreagă, oricum s-ar rotunji costul pe bucată: 100 de cutii de 12 × 10,00 lei au costul 1.000,00.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_is_limited_to_the_cost_of_the_received_goods()
    {
        async Task Refuses(long invoiceId, long lineId, decimal net, string cost)
        {
            var refused = await Refused(() => RebateDraft(invoiceId, (lineId, net)));
            Assert.Equal((ErpErrorKind.Conflict, InvoiceErrorCodes.RebateExceeded), (refused.Kind, refused.Code));
            Assert.Contains($"peste costul ei de acum, {cost} lei", refused.Message, StringComparison.Ordinal);
        }

        var partial = await ReceivedAfterInvoice(10m, delivered: 6m);
        var six = await ValidatedReceipt(partial.ReceiptId, 6m);
        await Refuses(partial.InvoiceId, partial.LineId, 70m, "60,00");
        await Rebate(partial.InvoiceId, (partial.LineId, 60m));
        Assert.Equal(0m, await ReceiptCost(new Goods(six.Header.PartnerId, six, partial.InvoiceId, [partial.LineId])));
        await Refuses(partial.InvoiceId, partial.LineId, 10m, "0,00");

        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var boxes = await ReceiptFrom(await SentOrder(supplier, warehouse, OrderLine(variant, await BoxOf12(variant, uom), 100m, 10m)), 100m);
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(Receipt, boxes.Header.Id, boxes.Lines[0].Id, 1200m, null, null)], Header(Unique("GU "))));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var line = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single();
        Assert.Equal(1000m, line.NetAmount);
        await Rebate(invoice.Id, (line.Id, 1000m));
        Assert.Equal(0m, await ReceiptCost(new Goods(supplier, boxes, invoice.Id, [line.Id])));
    }

    /// <summary>
    /// Factura de 4 bucăți × 2,5025 = 10,01 lei, primită pe două NIR-uri de câte 2, cu două loturi: loturile intră cu 2,51 și 2,50 pe fiecare NIR, în total 10,02. Reducerea
    /// întreagă trece, dintr-o dată sau în două părți, niciun lot nu rămâne cu cost sub zero, iar stornarea ei aduce fiecare lot la cât era.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task A_whole_price_rebate_is_taken_from_the_lots_received_on_two_receipts()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 4m, 2.5025m));
        var invoiceId = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 4m)], Header(Unique("GB "))))).Id;
        await Send(new ValidateSupplierInvoice(invoiceId));
        var line = (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single();
        Assert.Equal(10.01m, line.NetAmount);

        var receipts = new List<long>();
        for (var i = 0; i < 2; i++)
        {
            var id = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
                [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoiceId, line.Id, 2m, null, null)], null, warehouse))).Single().Id;
            var draft = await Send(new GetGoodsReceipt(id));
            var h = draft.Header;
            await Send(new SaveGoodsReceipt(id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
                [CountedLine(draft.Lines[0], 2m, tracking: [new ReceiptTrackingInput(1, 1m, Unique("L"), null, null, null, null),
                    new ReceiptTrackingInput(2, 1m, Unique("L"), null, null, null, null)])], h.RowVersion));
            await Send(new ValidateGoodsReceipt(id));
            receipts.Add(id);
        }

        Task<IReadOnlyList<decimal>> Lots() => QueryList<decimal>("""
            SELECT m.CostAmount FROM inv.StockMovement AS m JOIN purch.GoodsReceiptLineTracking AS t ON t.Id = m.SourceLineId
            JOIN purch.GoodsReceiptLine AS l ON l.Id = t.LineId
            WHERE m.SourceDocumentType = 'Purchasing.GoodsReceipt' AND l.ReceiptId IN @receipts ORDER BY t.LineId, t.Seq
            """, new { receipts });
        Assert.Equal([2.51m, 2.50m, 2.51m, 2.50m], await Lots());

        var noteId = await Rebate(invoiceId, (line.Id, 10.01m));
        Assert.Equal([0m, 0m, 0.01m, 0m], await Lots());
        await Send(new ReverseSupplierInvoice(noteId, "Reducere greșită"));
        Assert.Equal([2.51m, 2.50m, 2.51m, 2.50m], await Lots());

        // Aceeași reducere în două părți: a doua ia cât a lăsat prima pe fiecare lot.
        await Rebate(invoiceId, (line.Id, 5.00m));
        Assert.Equal([1.26m, 1.25m, 1.26m, 1.25m], await Lots());
        await Rebate(invoiceId, (line.Id, 5.01m));
        Assert.Equal([0m, 0m, 0.01m, 0m], await Lots());
    }

    /// <summary>
    /// NIR-ul făcut din factură nu se stornează cât o reducere validată i-a corectat costul: ar ieși la 60, iar cel nou ar intra la 100, cu −40 pe 408. După stornarea
    /// notei se poate. NIR-ul primit după reducere nu a fost corectat, deci se stornează oricând.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_receipt_whose_cost_was_lowered_by_a_price_rebate_is_reversed_only_after_the_note()
    {
        var ((invoiceId, lineId), goods) = await GoodsAfterInvoice(10m);
        await RebateDraft(invoiceId, (lineId, 5m));
        var noteId = await Rebate(invoiceId, (lineId, 40m));
        var number = (await Send(new GetSupplierInvoice(noteId))).Header.Number!;
        Task<GoodsReceiptReversed> Reverse(long[]? lines) => Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, lines, null, "Gestiune greșită"));

        foreach (var lines in new long[]?[] { null, [goods.NirLine] })
        {
            var refused = await Refused(() => Reverse(lines));
            Assert.Equal((ErpErrorKind.Conflict, "PURCH_RECEIPT_HAS_REBATE"), (refused.Kind, refused.Code));
            Assert.Contains($"stornați întâi nota de credit {number}.", refused.Message, StringComparison.Ordinal);
        }

        await UndoAllocations(noteId);
        await Send(new ReverseSupplierInvoice(noteId, "Reducere greșită"));
        await Reverse(null);
        Assert.Equal(0m, await StockOf(goods));

        // Primite 6 din 10, reducere, apoi restul de 4: al doilea NIR a intrat la prețul facturii, fără corecție.
        var partial = await ReceivedAfterInvoice(10m, delivered: 6m);
        var early = await ValidatedReceipt(partial.ReceiptId, 6m);
        await Rebate(partial.InvoiceId, (partial.LineId, 12m));
        var generated = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, partial.InvoiceId, partial.LineId, 4m, null, null)], null, early.Header.WarehouseId));
        var late = await ValidatedReceipt(generated.Single().Id, 4m);
        await Send(new ReverseGoodsReceipt(late.Header.Id, null, null, "Greșeală"));
        Assert.Equal("PURCH_RECEIPT_HAS_REBATE", (await Refused(() => Send(new ReverseGoodsReceipt(early.Header.Id, null, null, "Greșeală")))).Code);
    }

    /// <summary>
    /// Motivul 3 pe altă notă: ciorna din retur (limita ei e 1: recepționat 10, facturat 6, returnat 5), cea din factură și nota manuală scrisă direct îl refuză, altfel
    /// s-ar fi pierdut tăcut, împreună cu limita pe cantitate.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_price_rebate_reason_is_refused_on_any_other_note()
    {
        async Task Refuses(long? noteId, int supplier, SupplierInvoiceLineInput line, byte[]? rowVersion)
        {
            var refused = await Refused(async () => await Send(new SaveSupplierInvoice(noteId, noteId is null ? await TransactionId("FS-MAN") : null, supplier, null,
                Header(Unique("NX ")) with { CreditReason = CreditNoteReason.PriceRebate }, [line], null, rowVersion)));
            Assert.Equal((ErpErrorKind.Validation, InvoiceErrorCodes.CreditReasonRequired), (refused.Kind, refused.Code));
        }

        var returned = await GoodsInvoice(10m, false, 6m);
        await RequestCredit(returned.InvoiceId);
        var fromReturn = await ReturnCreditDraft(await ReturnOf(returned, 5m), 1m);
        var (_, invoiceId, lineId) = await OverInvoiced();
        await RequestCredit(invoiceId);
        var fromInvoice = await GoodsCreditDraft(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        foreach (var noteId in new[] { fromReturn, fromInvoice })
        {
            var draft = await Send(new GetSupplierInvoice(noteId));
            var line = draft.Lines.Single();
            await Refuses(noteId, draft.Header.PartnerId,
                new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 5m, line.UnitPrice, null, null, null, null, null, null, null), draft.Header.RowVersion);
        }

        await Refuses(null, returned.Supplier, new SupplierInvoiceLineInput(null, returned.Nir.Lines[0].ItemVariantId, null, 1m, 10m, null, null, null, null, null, null, null), null);
    }

    /// <summary>
    /// O notă pe două facturi ale aceluiași furnizor, fiecare cu NIR-ul ei și cu o cerere de notă de credit pe preț: fiecare factură scade cu partea ei, cererile se închid
    /// pe amândouă, iar costul se corectează pe marfa fiecăreia. Fișele arată legătura în ambele sensuri.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task One_price_rebate_note_lowers_two_invoices_of_the_same_supplier()
    {
        var (first, firstInvoice, firstLine) = await InvoicedAt(11m, MatchDecision.CreditNoteRequested);
        var (second, secondInvoice, secondLine) = await InvoicedAt(12m, MatchDecision.CreditNoteRequested, first.Supplier);

        var note = await Send(new GenerateSupplierRebateNote(null, [new RebatePick(firstInvoice, firstLine, 10m), new RebatePick(secondInvoice, secondLine, 25m)], Header(Unique("RP "))));
        await Send(new ValidateSupplierInvoice(note.Id));

        var validated = await Send(new GetSupplierInvoice(note.Id));
        // 110 − 10 = costul NIR-ului (nicio corecție); 120 − 25 = 95, adică −5.
        Assert.Equal([0m, -5m], validated.Lines.OrderBy(l => l.LineNumber).Select(l => l.CostAdjustmentRon!.Value));
        Assert.Equal((100m, 95m), (await ReceiptCost(first), await ReceiptCost(second)));
        Assert.Equal([(firstInvoice, -10m), (secondInvoice, -25m)], validated.RebateDocuments!.Select(r => (r.InvoiceId, r.NetAmount)));
        Assert.Equal([firstInvoice, secondInvoice], await QueryList<long>("SELECT CreditedInvoiceId FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id ORDER BY LineNumber", new { note.Id }));
        await SettleWithCosts(first.Supplier);
        foreach (var (goods, invoiceId, rebate, open) in new[] { (first, firstInvoice, -10m, -121m), (second, secondInvoice, -25m, -114.95m) })
        {
            var invoice = await Send(new GetSupplierInvoice(invoiceId));
            Assert.Equal((null, MatchDecision.CorrectedByDocument), (invoice.Header.PaymentBlockReason, invoice.Matches!.Single().Decision!.Value));
            Assert.Equal((note.Id, SupplierInvoiceKind.CreditNote, validated.Header.Number, SupplierInvoiceStatus.Validated, rebate),
                invoice.RebateDocuments!.Select(r => (r.InvoiceId, r.DocKind, r.Number, r.Status, r.NetAmount)).Single());
            Assert.Equal(open, await Open(invoiceId));
        }

        Assert.Equal([($"{firstInvoice}", 12.10m, 0m), ($"{secondInvoice}", 30.25m, 0m)], await PartsOf(note.Id));
        var balances = await SupplierBalances(first.Supplier);
        Assert.Equal((0m, 195m, -235.95m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "401")));

        // Nota anulată nu mai apare pe factură; ciorna, da.
        var draft = await RebateDraft(firstInvoice, (firstLine, 1m));
        Assert.Equal([note.Id, draft], (await Send(new GetSupplierInvoice(firstInvoice))).RebateDocuments!.Select(r => r.InvoiceId));
        await Send(new CancelSupplierInvoice(draft));
        Assert.Equal([note.Id], (await Send(new GetSupplierInvoice(firstInvoice))).RebateDocuments!.Select(r => r.InvoiceId));
    }

    /// <summary>Reducerea nu închide cererea liniei cu marfă facturată în plus: cele 4 bucăți rămân pe 408 și blochează plata până la nota pe cantitate.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_leaves_open_the_credit_request_for_the_quantity_invoiced_in_excess()
    {
        var (_, invoiceId, lineId) = await OverInvoiced();
        await RequestCredit(invoiceId);
        await Rebate(invoiceId, (lineId, 1m));
        var after = await Send(new GetSupplierInvoice(invoiceId));
        Assert.Equal((MatchDecision.CreditNoteRequested, (byte?)3), (after.Matches!.Single(m => m.LineId == lineId).Decision!.Value, after.Header.PaymentBlockReason));

        await GoodsCredit(invoiceId, CreditNoteReason.OverInvoiced, (lineId, 4m));
        after = await Send(new GetSupplierInvoice(invoiceId));
        Assert.Equal((MatchDecision.CorrectedByDocument, null), (after.Matches!.Single(m => m.LineId == lineId).Decision!.Value, after.Header.PaymentBlockReason));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Reversing_a_price_rebate_puts_the_cost_back_and_frees_the_invoice()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        await RequestCredit(goods.InvoiceId);
        var noteId = await Rebate(goods.InvoiceId, (goods.Lines[0], 30m), (goods.Lines[1], 10m));
        // Cele două linii sunt din aceeași linie de NIR: o singură corecție, cu suma lor.
        Assert.Equal([(-40m, (byte)3, (byte)2)], await CostDocuments(noteId));
        await SettleWithCosts(goods.Supplier);
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală")))).Code);
        // „Se refacturează” ar credita și ce s-a redus deja.
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine,
            (await Refused(() => GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m)))).Code);

        await UndoAllocations(noteId);
        var reversal = await Send(new ReverseSupplierInvoice(noteId, "Reducere greșită"));

        Assert.Equal((100m, 40m), (await ReceiptCost(goods), (await CostDocuments(reversal.Id)).Single().Amount));
        await SettleWithCosts(goods.Supplier);
        var balances = await WithCosts(goods, goods.InvoiceId, noteId, reversal.Id);
        Assert.Equal((0m, 100m, -121m, 21m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "401"), Of(balances, "4426")));
        // Linia e din nou întreagă: reducerea se poate face iar, pe toată valoarea.
        await RebateDraft(goods.InvoiceId, (goods.Lines[0], 60m));
        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_closes_only_the_credit_requests_of_the_lines_it_credits()
    {
        var goods = await GoodsInvoice(10m, false);
        var draftId = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, 6m, null, null), new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, 4m, null, null)],
            Header(Unique("GP "))))).Id;
        var draft = await Send(new GetSupplierInvoice(draftId));
        await Send(new SaveSupplierInvoice(draftId, null, draft.Header.PartnerId, null, Header(draft.Header.SupplierDocNo),
            [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, l.Qty, 12m, null, null, null, null, null, null, null))], null,
            draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(draftId));
        await RequestCredit(draftId);
        var invoice = await Send(new GetSupplierInvoice(draftId));
        var lines = invoice.Lines.OrderBy(l => l.LineNumber).ToList();
        await Rebate(draftId, (lines[0].Id, 12m));
        var after = await Send(new GetSupplierInvoice(draftId));
        Assert.Equal((MatchDecision.CorrectedByDocument, MatchDecision.CreditNoteRequested, (byte?)3), (after.Matches!.Single(m => m.LineId == lines[0].Id).Decision!.Value,
            after.Matches!.Single(m => m.LineId == lines[1].Id).Decision!.Value, after.Header.PaymentBlockReason));

        await Rebate(draftId, (lines[1].Id, 8m));
        Assert.Null((await Send(new GetSupplierInvoice(draftId))).Header.PaymentBlockReason);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Without_the_stock_module_the_note_posts_the_cost_correction_itself()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var noteId = await Rebate(goods.InvoiceId, (goods.Lines[0], 40m));
        var note = await Send(new GetSupplierInvoice(noteId));
        Assert.DoesNotContain((await InvoiceEvent(noteId)).Accounting!.Components, c => c.Component == "StockDirect");

        // Evenimentul de fără Stocuri licențiate, contat ca de Worker: 401 = 408 și 371 = 408.
        var evt = SupplierInvoiceRules.ToEvent(note, note.Header.Number!, Database.CompanyId, Guid.NewGuid(), new Dictionary<long, long> { [note.Lines[0].Id] = goods.InvoiceId },
            stockEnabled: false);
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
        var entry = await Entry(FacturaFurnizorValidata.DocumentType, noteId);
        Assert.Equal((48.40m, 0m, -40m, -8.40m), (entry["401"], entry["408"], entry["371"], entry["4426"]));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_in_foreign_currency_lowers_the_cost_at_the_exchange_rate_of_the_invoice()
    {
        // Cursul unei zile e cel publicat de BNR în ziua dinainte: 5,00 pentru NIR și factură, 5,10 pentru nota de azi.
        var day = Today.AddDays(-1);
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", day.AddDays(-1), 5.0000m);
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", day, 5.1000m);
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        async Task<Goods> Invoiced(DateOnly on)
        {
            var (variant, uom) = await NewStockItem();
            var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, on, "EUR", SupplierDocKind.DeliveryNote, Unique("AV "), on, null,
                [new GoodsReceiptLineInput(null, variant, uom, 10m, null, 10m, null, null, null, null, false, null, null, null)], null));
            await Send(new ValidateGoodsReceipt(saved.Id));
            var nir = await Send(new GetGoodsReceipt(saved.Id));
            var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"), [new GenerationPick(Receipt, nir.Header.Id, nir.Lines[0].Id, 10m, null, null)],
                Header(Unique("GE ")) with { DocumentDate = on }));
            await Send(new ValidateSupplierInvoice(generated.Id));
            return new Goods(supplier, nir, generated.Id, [(await Send(new GetSupplierInvoice(generated.Id))).Lines.Single().Id]);
        }

        var goods = await Invoiced(day);
        // Nota are un singur curs, al facturii: facturile cu cursuri diferite nu merg pe aceeași notă.
        var later = await Invoiced(Today);
        Assert.Equal(5.1000m, (await Send(new GetSupplierInvoice(later.InvoiceId))).Header.ExchangeRate);
        var mixed = await Refused(() => Send(new GenerateSupplierRebateNote(null,
            [new RebatePick(goods.InvoiceId, goods.Lines[0], 4m), new RebatePick(later.InvoiceId, later.Lines[0], 4m)], Header(Unique("RP ")))));
        Assert.Equal((InvoiceErrorCodes.CurrencyMismatch, true), (mixed.Code, mixed.Message.Contains("același curs", StringComparison.Ordinal)));

        var noteId = await Rebate(goods.InvoiceId, (goods.Lines[0], 4m));

        var note = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal((Today, 5.0000m, -4m, -20m, -20m), (note.Header.DocumentDate, note.Header.ExchangeRate, note.Header.NetAmount, note.Header.NetAmountRon,
            note.Lines.Single().CostAdjustmentRon!.Value));
        Assert.Equal(480m, await ReceiptCost(goods));
        await SettleWithCosts(supplier);
        var balances = await WithCosts(goods, goods.InvoiceId, noteId);
        Assert.Equal((0m, 480m, -580.80m), (Of(balances, "408"), Of(balances, "371"), Of(balances, "401")));
    }

    /// <summary>Fără Stocuri, prețul acceptat îl contează factura; 371 cere gestiunea, care e a NIR-ului.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.4")]
    public async Task Without_the_stock_module_an_accepted_price_difference_posts_on_the_warehouse_of_the_receipt()
    {
        var (goods, invoiceId, _) = await InvoicedAt(11m, null);
        var match = (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Single();
        await InTransaction(sp => ActivatorUtilities.CreateInstance<DecideInvoiceDifferenceHandler>(sp, new NoStockLedger())
            .Handle(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.Accepted, "Preț nou"), Ct));
        var evt = JsonSerializer.Deserialize<DiferentaFacturaFurnizorAcceptata>(await Query<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.DiferentaFacturaFurnizorAcceptata' AND CAST(JSON_VALUE(Payload, '$.invoiceId') AS bigint) = @invoiceId
            """, new { invoiceId }), Json)!;
        Assert.Equal(("StockDirect", 10m, (int?)goods.Nir.Header.WarehouseId),
            evt.Accounting!.Components.Select(c => (c.Component, c.AmountRon, c.WarehouseId)).Single());

        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostInvoiceDifferenceEvents>(sp).HandleAsync(evt, Ct));
        var entry = await Entry(DiferentaFacturaFurnizorAcceptata.DocumentType, match.Id);
        Assert.Equal((10m, -10m), (entry["371"], entry["408"]));
    }
}
