using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Invoices;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Corecția făcută de factură pentru diferența față de NIR (02.04, A5 4.4 și 4.11; R217) se întoarce când factura își pierde NIR-ul: la stornarea internă și la nota de
/// credit „se refacturează”.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    /// <summary>Contarea, ca de Worker, a documentelor furnizorului, a corecțiilor de cost și a diferențelor acceptate.</summary>
    private async Task SettleWithDifferences(int supplier)
    {
        await SettleWithCosts(supplier);
        foreach (var payload in await QueryList<string>("""
            SELECT Payload FROM core.Outbox
            WHERE EventType LIKE N'%.DiferentaFacturaFurnizorAcceptata' AND CAST(JSON_VALUE(Payload, '$.partnerId') AS int) = @supplier ORDER BY Id
            """, new { supplier }))
        {
            var evt = JsonSerializer.Deserialize<DiferentaFacturaFurnizorAcceptata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostInvoiceDifferenceEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    /// <summary>Soldurile NIR-ului, ale documentelor de factură, ale corecțiilor de cost și ale diferențelor acceptate pe ele.</summary>
    private async Task<Dictionary<string, decimal>> WithDifferences(Goods goods, params long[] documents)
    {
        var balances = await WithCosts(goods, documents);
        foreach (var (code, amount) in await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type
              AND e.SourceDocumentId IN (SELECT m.Id FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS x ON x.Id = m.LineId WHERE x.InvoiceId IN @documents)
            GROUP BY a.Code;
            """, new { type = DiferentaFacturaFurnizorAcceptata.DocumentType, documents }))
        {
            balances[code] = balances.GetValueOrDefault(code) + amount;
        }

        return balances;
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("10.05", false, false)]
    [InlineData("10.05", false, true)]
    [InlineData("11", true, false)]
    [InlineData("11", true, true)]
    public async Task The_cost_correction_of_an_invoice_is_undone_when_the_invoice_loses_its_receipt(string priceText, bool accepted, bool creditNote)
    {
        var price = decimal.Parse(priceText, System.Globalization.CultureInfo.InvariantCulture);
        var (goods, invoiceId, lineId) = await InvoicedAt(price, accepted ? MatchDecision.Accepted : null);
        Assert.Equal(10m * price, await ReceiptCost(goods));

        var undone = creditNote
            ? await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m))
            : (await Send(new ReverseSupplierInvoice(invoiceId, "Factură greșită"))).Id;

        Assert.Equal(100m, await ReceiptCost(goods));
        await SettleWithDifferences(goods.Supplier);
        // Rămâne numai NIR-ul: 371 = 408 la prețul lui și TVA-ul neexigibil.
        var balances = await WithDifferences(goods, invoiceId, undone);
        Assert.Equal((100m, -121m, 21m, 0m), (Of(balances, "371"), Of(balances, "408"), Of(balances, "4428"), Of(balances, "401")));

        // Factura refăcută, la prețul NIR-ului.
        var again = await InvoiceDraftOn(goods, 10m);
        await Send(new ValidateSupplierInvoice(again));
        await SettleWithDifferences(goods.Supplier);
        Assert.Equal(100m, await ReceiptCost(goods));
        balances = await WithDifferences(goods, invoiceId, undone, again);
        Assert.Equal((100m, 0m, 0m), (Of(balances, "371"), Of(balances, "408"), Of(balances, "4428")));
    }

    /// <summary>
    /// Corecția de 0,05 lei, în toleranță, pe două loturi de câte 5 bucăți, la o firmă cu rotunjirea „în sus”: nota „se refacturează” aduce fiecare lot la costul lui, nu
    /// numai suma lor.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_cost_correction_is_undone_on_each_lot_whatever_the_rounding_of_the_company()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today,
            null, [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 10m, null, null, null, null, false, null, null,
                [new ReceiptTrackingInput(1, 5m, Unique("L"), null, null, null, null), new ReceiptTrackingInput(2, 5m, Unique("L"), null, null, null, null)])], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var goods = new Goods(supplier, await Send(new GetGoodsReceipt(received.Id)), 0, []);
        Task<IReadOnlyList<decimal>> Lots() => QueryList<decimal>("""
            SELECT m.CostAmount FROM inv.StockMovement AS m JOIN purch.GoodsReceiptLineTracking AS t ON t.Id = m.SourceLineId
            WHERE m.SourceDocumentType = 'Purchasing.GoodsReceipt' AND t.LineId = @line ORDER BY t.Seq
            """, new { line = goods.NirLine });

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            var invoiceId = await InvoiceDraftOn(goods, 10m);
            var draft = await Send(new GetSupplierInvoice(invoiceId));
            var line = draft.Lines.Single();
            await Send(new SaveSupplierInvoice(invoiceId, null, supplier, null, Header(draft.Header.SupplierDocNo),
                [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, 10m, 10.005m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
            await Send(new ValidateSupplierInvoice(invoiceId));
            Assert.Equal([50.03m, 50.02m], await Lots());

            await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, ((await Send(new GetSupplierInvoice(invoiceId))).Lines.Single().Id, 10m));
            Assert.Equal([50m, 50m], await Lots());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>Nota „se refacturează” întoarce numai corecția liniei creditate; stornarea notei o pune la loc.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("10.05", false)]
    [InlineData("11", true)]
    public async Task The_reversal_of_the_credit_note_puts_the_cost_correction_of_its_line_back(string priceText, bool accepted)
    {
        var price = decimal.Parse(priceText, System.Globalization.CultureInfo.InvariantCulture);
        var (supplier, warehouse) = (await NewSupplier(), await NewWarehouse());
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 20m, 10m));
        var (first, second) = (new Goods(supplier, await ReceiptFrom(order, 10m), 0, []), new Goods(supplier, await ReceiptFrom(order, 10m), 0, []));
        var invoiceId = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [.. new[] { first, second }.Select(g => new GenerationPick(Receipt, g.Nir.Header.Id, g.NirLine, 10m, null, null))], Header(Unique("GP "))))).Id;
        var draft = await Send(new GetSupplierInvoice(invoiceId));
        await Send(new SaveSupplierInvoice(invoiceId, null, supplier, null, Header(draft.Header.SupplierDocNo),
            [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, 10m, price, null, null, null, null, null, null, null))], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(invoiceId));
        var invoice = await Send(new GetSupplierInvoice(invoiceId));
        foreach (var match in invoice.Matches!.Where(_ => accepted))
        {
            await Send(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.Accepted, "Preț nou"));
        }

        var noteId = await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (invoice.Lines.Single(l => l.SourceLineId == first.NirLine).Id, 10m));
        Assert.Equal((100m, 10m * price), (await ReceiptCost(first), await ReceiptCost(second)));

        var reversalId = (await Send(new ReverseSupplierInvoice(noteId, "Greșeală"))).Id;
        Assert.Equal((10m * price, 10m * price), (await ReceiptCost(first), await ReceiptCost(second)));
        await SettleWithDifferences(supplier);
        var balances = await WithDifferences(first, invoiceId, noteId, reversalId);
        // NIR-ul al doilea nu e în solduri: cei 100 de lei ai lui sunt pe 371 și pe 408.
        Assert.Equal((20m * price - 100m, 121m), (Of(balances, "371"), Of(balances, "408")));
    }

    private static decimal Expenses(Dictionary<string, decimal> balances) => balances.Where(b => b.Key.StartsWith('6')).Sum(b => b.Value);

    /// <summary>Cele 4 bucăți facturate în plus, acceptate pe cheltuială.</summary>
    private async Task Accept(long invoiceId) => await Send(new DecideInvoiceDifference(invoiceId,
        (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Single(m => m.Result == InvoiceMatchResult.QuantityDifference).Id, MatchDecision.Accepted, "Pierdere la transport"));

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_expense_of_an_accepted_quantity_difference_is_undone_when_the_invoice_loses_its_receipt(bool creditNote)
    {
        var (goods, invoiceId, lineId) = await OverInvoiced(await CostCenter());
        await Accept(invoiceId);
        await SettleWithDifferences(goods.Supplier);
        var balances = await WithDifferences(goods, invoiceId);
        Assert.Equal((60m, 0m, 40m), (Of(balances, "371"), Of(balances, "408"), Expenses(balances)));

        var undone = creditNote
            ? await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m))
            : (await Send(new ReverseSupplierInvoice(invoiceId, "Factură greșită"))).Id;

        await SettleWithDifferences(goods.Supplier);
        balances = await WithDifferences(goods, invoiceId, undone);
        Assert.Equal((60m, -72.60m, 12.60m, 0m, 0m), (Of(balances, "371"), Of(balances, "408"), Of(balances, "4428"), Expenses(balances), Of(balances, "401")));
    }

    /// <summary>Nota „se refacturează” stornată pune la loc și cheltuiala.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_reversal_of_the_credit_note_puts_the_expense_of_the_accepted_quantity_back()
    {
        var (goods, invoiceId, lineId) = await OverInvoiced(await CostCenter());
        await Accept(invoiceId);
        var noteId = await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m));
        var reversalId = (await Send(new ReverseSupplierInvoice(noteId, "Greșeală"))).Id;

        await SettleWithDifferences(goods.Supplier);
        var balances = await WithDifferences(goods, invoiceId, noteId, reversalId);
        Assert.Equal((60m, 0m, 40m), (Of(balances, "371"), Of(balances, "408"), Expenses(balances)));
    }

    /// <summary>Linia creditată întreagă nu mai are NIR: acceptarea ar corecta costul mărfii eliberate, iar o altă notă nu se mai poate face.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.4")]
    public async Task The_difference_of_a_line_credited_entirely_can_only_be_closed_by_another_document()
    {
        var (goods, invoiceId, lineId) = await InvoicedAt(11m, null);
        await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m));

        var match = (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Single();
        foreach (var decision in new[] { MatchDecision.Accepted, MatchDecision.CreditNoteRequested })
        {
            Assert.Equal("PURCH_INVOICE_NOT_EDITABLE", (await Refused(() => Send(new DecideInvoiceDifference(invoiceId, match.Id, decision, "Preț nou")))).Code);
        }

        Assert.Equal(InvoiceMatchStatus.Decided, await Send(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.CorrectedByDocument, "Creditată")));
        Assert.Equal(100m, await ReceiptCost(goods));
    }

    /// <summary>
    /// Acceptarea diferenței și nota „se refacturează” validate în același timp: ori acceptarea e refuzată (nota a eliberat linia), ori nota întoarce și corecția
    /// acceptată. Altfel ar rămâne 10 lei pe costul mărfii eliberate.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_accepted_difference_and_the_credit_note_of_its_line_see_each_other_when_made_at_the_same_time()
    {
        var (goods, invoiceId, lineId) = await InvoicedAt(11m, null);
        var match = (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Single();
        var noteId = await GoodsCreditDraft(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m));
        Task Accept() => Send(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.Accepted, "Preț nou"));

        // Nota se validează cât acceptarea așteaptă: acceptarea e refuzată.
        var refused = await Blocked(AppLock + " UPDATE purch.SupplierInvoice SET [Status] = 3, Number = N'FS-PROBA' WHERE Id = @noteId;",
            new { resource = Source(PurchaseDocumentTypes.SupplierInvoice, invoiceId), noteId }, () => Refused(Accept));
        Assert.Equal("PURCH_INVOICE_NOT_EDITABLE", refused.Code);
        await Execute("UPDATE purch.SupplierInvoice SET [Status] = 1, Number = NULL WHERE Id = @noteId", new { noteId });

        // Pornite deodată, de la capăt la capăt: oricare ar fi prima, costul rămâne cel al NIR-ului.
        var done = await Together(Accept, () => Send(new ValidateSupplierInvoice(noteId)));
        Assert.True(done[1], "nota trebuie să reușească în orice ordine");
        Assert.Equal(done[0] ? [-10m] : [], (await CostDocuments(noteId)).Select(d => d.Amount));
        Assert.Equal(100m, await ReceiptCost(goods));
    }

    /// <summary>Fără Stocuri, prețul acceptat e contat de factură (371 = 408): se întoarce tot prin ea, fără document CA.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_the_stock_module_the_accepted_price_is_undone_by_the_invoice(bool creditNote)
    {
        var (goods, invoiceId, lineId) = await InvoicedAt(11m, null);
        var match = (await Send(new GetSupplierInvoice(invoiceId))).Matches!.Single();
        await InTransaction(sp => ActivatorUtilities.CreateInstance<DecideInvoiceDifferenceHandler>(sp, new NoStockLedger())
            .Handle(new DecideInvoiceDifference(invoiceId, match.Id, MatchDecision.Accepted, "Preț nou"), Ct));

        var undone = creditNote
            ? await GoodsCredit(invoiceId, CreditNoteReason.ToBeReinvoiced, (lineId, 10m))
            : (await Send(new ReverseSupplierInvoice(invoiceId, "Factură greșită"))).Id;

        Assert.Empty(await CostDocuments(undone));
        Assert.Equal([10m, -10m], await QueryList<decimal>("""
            SELECT CAST(JSON_VALUE(Payload, '$.accounting.components[0].amountRon') AS decimal(19,2)) FROM core.Outbox
            WHERE EventType LIKE N'%.DiferentaFacturaFurnizorAcceptata' AND CAST(JSON_VALUE(Payload, '$.invoiceId') AS bigint) = @invoiceId ORDER BY Id
            """, new { invoiceId }));
        await SettleWithDifferences(goods.Supplier);
        var balances = await WithDifferences(goods, invoiceId, undone);
        Assert.Equal((100m, -121m, 21m), (Of(balances, "371"), Of(balances, "408"), Of(balances, "4428")));
    }
}
