using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Factura pe care o scade nota de credit primită (A5 4.11, F3 4.1; R160, R215): fiecare linie pe factura ei, și la nota din retur; cu TVA la încasare, linia cu
/// TVA și fără factură se refuză la validare.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_credit_note_over_two_invoices_lowers_each_of_them_by_its_lines(bool vatOnCollection, bool firstPaid)
    {
        // R215: două facturi de 121 lei și o notă cu 48,40 din fiecare.
        var first = await ServiceInvoice(10m, 10m, vatOnCollection);
        var second = await ServiceInvoice(10m, 10m, vatOnCollection, ofSupplier: first.Supplier);
        await Settle(first.Supplier);
        if (firstPaid)
        {
            await Pay(first.Supplier, first.InvoiceId, 121m);
        }

        var note = await CreditOver(first, second);
        await Settle(first.Supplier);

        // Partea facturii plătite rămâne de recuperat; TVA-ul ei a fost dedus, deci nota îl scade pe loc, iar al celeilalte iese din neexigibil.
        Assert.Equal((firstPaid ? 0m : -72.60m, -72.60m), (await Open(first.InvoiceId), await Open(second.InvoiceId)));
        Assert.Equal([($"{first.InvoiceId}", 48.40m, firstPaid ? 48.40m : 0m), ($"{second.InvoiceId}", 48.40m, 0m)], await PartsOf(note));
        var balances = await Balances(first.InvoiceId, second.InvoiceId, note);
        var pending = !vatOnCollection ? 0m : firstPaid ? 12.60m : 25.20m;
        Assert.Equal((pending, 25.20m - pending), (balances.GetValueOrDefault("4428"), balances.GetValueOrDefault("4426")));

        await Pay(first.Supplier, second.InvoiceId, 72.60m);
        if (!firstPaid)
        {
            await Pay(first.Supplier, first.InvoiceId, 72.60m);
        }

        await Settle(first.Supplier);
        balances = await Balances(first.InvoiceId, second.InvoiceId, note);
        Assert.Equal((0m, 25.20m), (balances.GetValueOrDefault("4428"), balances.GetValueOrDefault("4426")));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_internal_reversal_of_a_credit_note_over_two_invoices_mirrors_its_parts()
    {
        var first = await ServiceInvoice(10m, 10m, vatOnCollection: true);
        var second = await ServiceInvoice(10m, 10m, vatOnCollection: true, ofSupplier: first.Supplier);
        var note = await CreditOver(first, second);
        await Settle(first.Supplier);
        Assert.Equal(2, await UndoAllocations(note));

        await Send(new ReverseSupplierInvoice(note, "Notă greșită"));
        await Settle(first.Supplier);

        var reversal = await Query<long>("SELECT Id FROM purch.SupplierInvoice WHERE ReversedInvoiceId = @note AND IsInternalReversal = 1", new { note });
        Assert.Equal([($"{first.InvoiceId}", -48.40m, 0m), ($"{second.InvoiceId}", -48.40m, 0m)], await PartsOf(reversal));
        Assert.Equal([($"{first.InvoiceId}", 48.40m, 0m), ($"{second.InvoiceId}", 48.40m, 0m)], await PartsOf(note));
        Assert.Equal((-121m, -121m), (await Open(first.InvoiceId), await Open(second.InvoiceId)));
        // Facturile rămân întregi; stornarea notei nu are din ce scădea, deci TVA-ul ei e exigibil la data ei (F3 3.7).
        var balances = await Balances(first.InvoiceId, second.InvoiceId, note, reversal);
        Assert.Equal((-242m, 25.20m, 16.80m), (balances["401"], balances["4428"], balances.GetValueOrDefault("4426")));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_credit_note_from_a_return_lowers_the_invoice_of_the_returned_goods(bool vatOnCollection, bool invoicedBeforeTheReceipt)
    {
        var goods = invoicedBeforeTheReceipt ? await GoodsAlreadyInvoiced() : await GoodsInvoice(10m, vatOnCollection, 10m);
        // Altă factură a furnizorului, mai veche la scadență: nota din retur nu se duce pe ea.
        var other = await ServiceInvoice(10m, 10m, ofSupplier: goods.Supplier, date: Today.AddDays(-20));
        var note = await ReturnCreditDraft(await ReturnOf(goods, 4m), 4m);
        await Send(new ValidateSupplierInvoice(note));
        await Settle(goods.Supplier);

        Assert.Equal((-72.60m, -121m, 0m), (await Open(goods.InvoiceId), await Open(other.InvoiceId), await Open(note)));
        Assert.Equal(goods.InvoiceId, (await InvoiceEvent(note)).ReversedInvoiceId);

        async Task<Goods> GoodsAlreadyInvoiced()
        {
            var (invoice, received) = await GoodsAfterInvoice(10m);
            return received with { InvoiceId = invoice.InvoiceId };
        }
    }

    /// <summary>
    /// Marfa unei linii de NIR facturată pe două facturi (6 și 4 bucăți × 12,10 lei): nota din retur scade cea mai nouă factură care acoperă cantitatea, altfel cea
    /// cu cantitatea cea mai mare; ce trece de ea rămâne pe notă.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(4, false, 72.60, 0, 0)]
    [InlineData(5, true, 12.10, 48.40, 0)]
    [InlineData(8, true, 0, 48.40, 24.20)]
    public async Task A_credit_note_from_a_return_of_goods_on_two_invoices_lowers_the_newest_that_covers_it(int qty, bool lowersTheFirst, decimal firstLeft, decimal secondLeft,
        decimal noteLeft)
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var second = await InvoiceDraftOn(goods, 4m);
        await Send(new ValidateSupplierInvoice(second));

        var note = await ReturnCreditDraft(await ReturnOf(goods, qty), qty);
        await Send(new ValidateSupplierInvoice(note));
        await Settle(goods.Supplier);

        Assert.Equal(lowersTheFirst ? goods.InvoiceId : second, (await InvoiceEvent(note)).ReversedInvoiceId);
        Assert.Equal((-firstLeft, -secondLeft, noteLeft), (await Open(goods.InvoiceId), await Open(second), await Open(note)));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task With_vat_on_collection_a_manual_credit_note_without_an_invoice_is_refused_at_validation()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        async Task<long> Draft() => (await Send(new SaveSupplierInvoice(null, await TransactionId("FS-MAN"), supplier, "RON", Header(Unique("RB "), center),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 500m, null, null, null, null, null, null, "Rabat de volum")], null, null))).Id;
        await Send(new ValidateSupplierInvoice(await Draft()));

        await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        var refused = await Draft();
        var error = await Refused(() => Send(new ValidateSupplierInvoice(refused)));

        Assert.Equal(InvoiceErrorCodes.CreditInvoiceRequired, error.Code);
        Assert.Contains("linia 1", error.Message, StringComparison.Ordinal);
        Assert.Equal(SupplierInvoiceStatus.Draft, (await Send(new GetSupplierInvoice(refused))).Header.Status);
    }

    /// <summary>
    /// Regimul de TVA la încasare al notei din factură e al facturilor corectate, nu cel de azi al furnizorului, și după re-salvarea ciornei; e destul ca una din
    /// facturi să fie cu TVA la încasare.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task A_credit_note_from_invoices_keeps_their_vat_on_collection_when_the_supplier_changes_it(bool vatOnCollection, bool withAnother)
    {
        var invoice = await ServiceInvoice(10m, 10m, vatOnCollection);
        List<(int Supplier, long InvoiceId, long LineId, int Center)> invoices = [invoice];
        if (withAnother)
        {
            invoices.Add(await ServiceInvoice(10m, 10m, vatOnCollection: true, ofSupplier: invoice.Supplier));
        }

        await Execute("UPDATE core.Partner SET VatOnCollection = @now WHERE Id = @Supplier", new { now = !vatOnCollection && !withAnother, invoice.Supplier });
        var expected = vatOnCollection || withAnother;

        var noteId = await CreditOver([.. invoices], validate: false);
        var draft = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal(expected, draft.Header.IsVatOnCollection);

        await Send(new SaveSupplierInvoice(noteId, null, invoice.Supplier, null, Header(draft.Header.SupplierDocNo, invoice.Center),
            [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, null, null, null, null, null, null, null))], null,
            draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(noteId));

        Assert.Equal(expected, (await Send(new GetSupplierInvoice(noteId))).Header.IsVatOnCollection);
        Assert.Equal(expected, (await InvoiceEvent(noteId)).IsVatOnCollection);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_draft_takes_the_vat_on_collection_of_the_invoices_left_on_its_lines()
    {
        // Prima factură e cu TVA la încasare, a doua nu: nota pe amândouă e cu TVA la încasare, iar rămasă numai cu linia celei de-a doua, nu.
        var first = await ServiceInvoice(10m, 10m, vatOnCollection: true);
        await Execute("UPDATE core.Partner SET VatOnCollection = 0 WHERE Id = @Supplier", new { first.Supplier });
        var second = await ServiceInvoice(10m, 10m, ofSupplier: first.Supplier);
        var noteId = await CreditOver([first, second], validate: false);
        var draft = await Send(new GetSupplierInvoice(noteId));
        Assert.True(draft.Header.IsVatOnCollection);

        var kept = draft.Lines.Single(l => l.SourceDocumentId == second.InvoiceId);
        await Send(new SaveSupplierInvoice(noteId, null, first.Supplier, null, Header(draft.Header.SupplierDocNo, first.Center),
            [new SupplierInvoiceLineInput(kept.Id, kept.ItemVariantId, kept.UomId, kept.Qty, kept.UnitPrice, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(noteId));

        Assert.False((await Send(new GetSupplierInvoice(noteId))).Header.IsVatOnCollection);
        var evt = await InvoiceEvent(noteId);
        Assert.Equal((false, second.InvoiceId), (evt.IsVatOnCollection, evt.ReversedInvoiceId!.Value));
    }

    /// <summary>Desface alocările notei de credit pe facturile ei; întoarce câte erau.</summary>
    private async Task<int> UndoAllocations(long note)
    {
        var allocations = await QueryList<long>("""
            SELECT a.Id FROM fin.Allocation AS a JOIN fin.OpenItem AS o ON o.Id IN (a.DebitOpenItemId, a.CreditOpenItemId)
            WHERE a.Status = 1 AND o.SourceDocumentType = @type AND o.SourceDocumentId = @note
            """, new { type = FacturaFurnizorValidata.DocumentType, note });
        // Comanda UndoAllocation nu e înregistrată în mediatorul acestor teste, deci desfacerea o face direct Finanțele. Nimic nu e plătit,
        // deci desfacerea nu are TVA exigibil de întors.
        await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().UndoAsync(Database.CompanyId, allocations, "Notă greșită", false, Today, Database.AdminId, Ct));
        return allocations.Count;
    }

    private Task<long> CreditOver(params (int Supplier, long InvoiceId, long LineId, int Center)[] invoices) => CreditOver(invoices, validate: true);

    /// <summary>Nota de credit FS-FF, cu câte 4 bucăți din linia fiecărei facturi; validată, dacă nu se cere ciorna.</summary>
    private async Task<long> CreditOver((int Supplier, long InvoiceId, long LineId, int Center)[] invoices, bool validate)
    {
        var draft = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [.. invoices.Select(i => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, i.InvoiceId, i.LineId, 4m, null, null))],
            HeaderOn(Unique("NC "), Today, invoices[0].Center)));
        if (validate)
        {
            await Send(new ValidateSupplierInvoice(draft.Id));
        }

        return draft.Id;
    }
}
