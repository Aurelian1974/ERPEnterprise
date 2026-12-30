using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Returns;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Cantitățile dintre returul la furnizor, facturile mărfii și notele de credit (02.04, A4 4.11, A5 4.11; R216): cât din retur e marfă nefacturată, din ce factură scade
/// fiecare notă și ce oprește stornarea unui retur sau a unei facturi când marfa ei e creditată prin alt retur.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    private const string WaitsForTheOriginal = "Documentul stornat așteaptă și el contarea; se rezolvă împreună.";

    private async Task<long> InvoiceOn(Goods goods, decimal qty)
    {
        var id = await InvoiceDraftOn(goods, qty);
        await Send(new ValidateSupplierInvoice(id));
        return id;
    }

    private async Task<string> NoteNumber(long noteId) => (await Send(new GetSupplierInvoice(noteId))).Header.Number!;

    /// <summary>Factura din care scade fiecare linie a notei, așa cum s-a păstrat la validarea ei.</summary>
    private Task<IReadOnlyList<(decimal Qty, long? InvoiceId)>> CreditedOf(long noteId) =>
        QueryList<(decimal, long?)>("SELECT ABS(QtyBase), CreditedInvoiceId FROM purch.SupplierInvoiceLine WHERE InvoiceId = @noteId ORDER BY LineNumber", new { noteId });

    /// <summary>Refuzul lui purch.usp_SupplierReturn_Reverse chemată direct, într-o tranzacție care nu se păstrează.</summary>
    private async Task<(int Number, string Message)> ReverseSql(long returnId, int daysAfterToday = 0, string reason = "Greșeală", int? company = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var error = await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "EXEC purch.usp_SupplierReturn_Reverse @CompanyId = @company, @Id = @returnId, @Number = N'RT-X', @ReversalDate = @date, @Today = @today, @Reason = @reason, @ActorId = 1",
            new
            {
                company = company ?? Database.CompanyId, returnId, date = Today.AddDays(daysAfterToday).ToDateTime(TimeOnly.MinValue), today = Today.ToDateTime(TimeOnly.MinValue), reason,
            }, transaction));
        return (error.Number, error.Message);
    }

    /// <summary>
    /// Marfa facturată cu 6 și 4, din care s-au returnat 4 pe factura de 4: după stornarea facturii de 6, cele 6 rămase sunt toate nefacturate. Marfa returnată ca facturată
    /// nu mai scade o dată ce nu e facturat, iar nota returului ei se poate face în continuare.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task After_one_of_two_invoices_is_reversed_the_goods_left_are_returned_as_not_invoiced_and_everything_closes()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var second = await InvoiceOn(goods, 4m);
        var invoicedReturn = await ReturnOf(goods, 4m);
        Assert.Equal((4m, second), await InvoicedOf(invoicedReturn));
        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));

        var rest = await ReturnOf(goods, 6m);
        Assert.Equal((0m, null), await InvoicedOf(rest));
        Assert.Equal(12.60m, await ReturnVat(rest.ReturnId));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, (await Refused(() => ReturnCredit(rest, 5m))).Code);
        Assert.Equal(second, (await InvoiceEvent(await ReturnCredit(invoicedReturn, 4m))).ReversedInvoiceId);

        await Settle(goods.Supplier);
        var closed = await SupplierBalances(goods.Supplier);
        Assert.Equal((0m, 0m, 0m, 0m, 0m), (Of(closed, "408"), Of(closed, "4428"), Of(closed, "4426"), Of(closed, "401"), Of(closed, "371")));
        Assert.Equal((0m, 0m), (await StockOf(goods), await OpenOfSupplier(goods.Supplier)));
    }

    /// <summary>
    /// NIR 10, factură 6, două retururi de 4: primul e marfa nefacturată, al doilea cea facturată. Limita notelor e pe linia de NIR, deci nota se poate face și din primul;
    /// atunci al doilea nu se stornează până nu se stornează nota, altfel 408 ar rămâne cu valoarea ei. Nota făcută din al doilea nu oprește stornarea primului.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_return_whose_invoiced_goods_were_credited_from_another_return_is_not_reversed_before_that_credit_note()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var (uninvoiced, invoiced) = (await ReturnOf(goods, 4m), await ReturnOf(goods, 4m));
        Assert.Equal(((0m, null), (4m, goods.InvoiceId)), (await InvoicedOf(uninvoiced), await InvoicedOf(invoiced)));

        var fromUninvoiced = await ReturnCredit(uninvoiced, 4m);
        var number = await NoteNumber(fromUninvoiced);
        var refused = await Refused(() => ReverseReturn(invoiced.ReturnId));
        Assert.Equal(PurchaseReturnErrorCodes.ReturnHasCreditNote, refused.Code);
        Assert.Equal($"Marfa facturată din acest retur a fost creditată cu nota {number}, făcută din returul {await ReturnNumber(uninvoiced.ReturnId)}; "
            + $"stornați întâi nota de credit {number}.", refused.Message);

        await Send(new ReverseSupplierInvoice(fromUninvoiced, "Greșeală"));
        await ReturnCredit(invoiced, 4m);
        await ReverseReturn(uninvoiced.ReturnId);
        await Settle(goods.Supplier);
        var left = await SupplierBalances(goods.Supplier);
        Assert.Equal((-48.40m, 8.40m, -24.20m, 6m), (Of(left, "408"), Of(left, "4428"), Of(left, "401"), await StockOf(goods)));
    }

    /// <summary>Nota din primul retur și stornarea celui de-al doilea, pornite deodată: ori nota oprește stornarea, ori stornarea lasă nota fără marfă facturată.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_a_credit_note_and_the_reversal_of_the_return_it_relies_on_started_together_only_one_succeeds()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var (uninvoiced, invoiced) = (await ReturnOf(goods, 4m), await ReturnOf(goods, 4m));
        var draft = await ReturnCreditDraft(uninvoiced, 4m);
        var done = await Together(() => Send(new ValidateSupplierInvoice(draft)), () => ReverseReturn(invoiced.ReturnId));
        Assert.Single(done, succeeded => succeeded);
        Assert.Equal(done[0] ? SupplierReturnStatus.Validated : SupplierReturnStatus.Reversed, (await Send(new GetSupplierReturn(invoiced.ReturnId))).Header.Status);
    }

    /// <summary>
    /// Marfa returnată înainte de facturare și facturată după, cu 6 și 4: fiecare notă ia factura care mai are ce sa i se crediteze, și pe o singură notă, și pe note separate.
    /// Factura pe care o scade o notă nu se stornează; nici cealaltă, cât fără ea nota ar credita mai mult decât e facturat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Credit_notes_of_goods_returned_before_they_were_invoiced_share_the_invoices_and_hold_them()
    {
        var goods = await GoodsInvoice(10m, false);
        var (one, two) = (await ReturnOf(goods, 4m), await ReturnOf(goods, 4m));
        var (large, small) = (await InvoiceOn(goods, 6m), await InvoiceOn(goods, 4m));

        var both = (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-RT"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierReturn, one.ReturnId, one.LineId, 4m, null, null),
                new GenerationPick(PurchaseDocumentTypes.SupplierReturn, two.ReturnId, two.LineId, 4m, null, null)], Header(Unique("NR "))))).Id;
        await Send(new ValidateSupplierInvoice(both));
        Assert.Equal([(4m, small), (4m, large)], await CreditedOf(both));
        await Send(new ReverseSupplierInvoice(both, "Greșeală"));

        var (first, next) = (await ReturnCredit(one, 4m), await ReturnCredit(two, 4m));
        Assert.Equal((small, large), ((await InvoiceEvent(first)).ReversedInvoiceId, (await InvoiceEvent(next)).ReversedInvoiceId));
        Assert.Equal([(4m, (long?)small)], await CreditedOf(first));
        async Task HeldBy(long invoice, long note)
        {
            var number = await NoteNumber(note);
            var refused = await Refused(() => Send(new ReverseSupplierInvoice(invoice, "Greșeală")));
            Assert.Equal((InvoiceErrorCodes.HasCreditNote, $"Marfa returnată din factură a fost creditată cu nota {number}; stornați întâi nota de credit {number}."),
                (refused.Code, refused.Message));
        }

        await HeldBy(large, next);
        await HeldBy(small, first);
        await Send(new ReverseSupplierInvoice(next, "Greșeală"));
        await HeldBy(large, first);
        await Send(new ReverseSupplierInvoice(first, "Greșeală"));
        await Send(new ReverseSupplierInvoice(large, "Greșeală"));
        Assert.Equal(4m, await InvoicedOn(goods));
    }

    /// <summary>
    /// Returul pe două loturi (4 și 6) al mărfii facturate pe două facturi (6 și 4): fiecare lot ia factura lui, iar nota le scade pe amândouă, cu atât cât are fiecare.
    /// La marfa facturată în parte, numai ce trece peste restul nefacturat e contat ca facturat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_return_on_two_lots_takes_an_invoice_for_each_and_a_partial_one_counts_only_what_was_invoiced()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today,
            null, [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 10m, null, null, null, null, false, null, null,
                [new ReceiptTrackingInput(1, 4m, Unique("L"), null, null, null, null), new ReceiptTrackingInput(2, 6m, Unique("L"), null, null, null, null)])], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var goods = new Goods(supplier, await Send(new GetGoodsReceipt(received.Id)), 0, []);
        var (large, small) = (await InvoiceOn(goods, 6m), await InvoiceOn(goods, 4m));

        var returned = await ReturnOf(goods, 10m);
        var lines = (await Send(new GetSupplierReturn(returned.ReturnId))).Lines.OrderBy(l => l.LineNumber).ToList();
        Assert.Equal([(4m, small), (6m, large)], await QueryList<(decimal, long)>(
            "SELECT InvoicedQtyBase, InvoiceId FROM purch.SupplierReturnLine WHERE ReturnId = @ReturnId ORDER BY LineNumber", new { returned.ReturnId }));
        var noteId = (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-RT"),
            [.. lines.Select(l => new GenerationPick(PurchaseDocumentTypes.SupplierReturn, returned.ReturnId, l.Id, l.QtyBase, null, null))], Header(Unique("NR "))))).Id;
        await Send(new ValidateSupplierInvoice(noteId));
        await Settle(supplier);
        Assert.Equal((0m, 0m, 0m), (await Open(large), await Open(small), await OpenOfSupplier(supplier)));

        var partial = await GoodsInvoice(10m, false, 6m);
        var over = await ReturnOf(partial, 5m);
        Assert.Equal((1m, partial.InvoiceId), await InvoicedOf(over));
        Assert.Equal(8.40m, await ReturnVat(over.ReturnId));
    }

    /// <summary>Returul validat înainte de R216 nu are cantitatea facturată și nici factura: nota lui le ia din legăturile de azi, nu oprește stornarea facturii și se stornează.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_return_validated_before_the_invoice_was_kept_on_it_is_credited_by_its_links_and_can_be_reversed()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var returned = await ReturnOf(goods, 4m);
        await Execute("UPDATE purch.SupplierReturnLine SET InvoicedQtyBase = NULL, InvoiceId = NULL WHERE Id = @LineId", new { returned.LineId });

        var noteId = await ReturnCredit(returned, 4m);
        Assert.Equal(goods.InvoiceId, (await InvoiceEvent(noteId)).ReversedInvoiceId);
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală")))).Code);
        await Send(new ReverseSupplierInvoice(noteId, "Greșeală"));
        await Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"));
        await ReverseReturn(returned.ReturnId);
        Assert.Equal((10m, 0m), (await StockOf(goods), await InvoicedOn(goods)));

        // Factura fără cantitatea ei nu se poate scrie pe linia de retur.
        Assert.Equal(547, await SqlError(() => Execute("UPDATE purch.SupplierReturnLine SET InvoiceId = @InvoiceId WHERE Id = @LineId", new { goods.InvoiceId, returned.LineId })));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task The_procedures_refuse_a_return_that_cannot_be_reversed_and_a_call_outside_a_transaction()
    {
        const string NotValidated = "Se stornează doar un retur validat, care nu e el însuși o stornare.";
        var goods = await GoodsInvoice(10m, false, 10m);
        var draft = await ReturnDraft(goods, 1m);
        Assert.Equal((53016, NotValidated), await ReverseSql(draft));
        await Send(new CancelSupplierReturn(draft));

        var returned = await ReturnOf(goods, 4m);
        Assert.Equal((53017, "Returul nu există."), await ReverseSql(long.MaxValue));
        Assert.Equal((53017, "Returul nu există."), await ReverseSql(returned.ReturnId, company: Database.CompanyId + 1_000_000));
        Assert.Equal((53320, "Stornarea returului cere un motiv."), await ReverseSql(returned.ReturnId, reason: "  "));
        foreach (var days in new[] { 1, -1 })
        {
            Assert.Equal((53315, "Data stornării nu poate fi în viitor sau înaintea datei returului."), await ReverseSql(returned.ReturnId, days));
        }

        var reversal = await ReverseReturn(returned.ReturnId);
        Assert.Equal((53016, NotValidated), await ReverseSql(returned.ReturnId));
        Assert.Equal((53016, NotValidated), await ReverseSql(reversal.ReversalId));

        // Fără tranzacție: stornarea returului și alegerea facturilor notei.
        var outside = await Assert.ThrowsAsync<SqlException>(() => Execute(
            "EXEC purch.usp_SupplierReturn_Reverse @CompanyId = @company, @Id = @id, @Number = N'X', @ReversalDate = @today, @Today = @today, @Reason = N'X', @ActorId = 1",
            new { company = Database.CompanyId, id = returned.ReturnId, today = Today.ToDateTime(TimeOnly.MinValue) }));
        Assert.Equal((53016, "purch.usp_SupplierReturn_Reverse se apelează doar în tranzacție."), (outside.Number, outside.Message));
        var choice = await Assert.ThrowsAsync<SqlException>(() => Execute("EXEC purch.usp_SupplierInvoice_CreditedInvoices @CompanyId = @company, @Id = @InvoiceId",
            new { company = Database.CompanyId, goods.InvoiceId }));
        Assert.Equal((53016, "purch.usp_SupplierInvoice_CreditedInvoices se apelează doar în tranzacție."), (choice.Number, choice.Message));
    }

    /// <summary>
    /// Stornarea returului ajunsă la contare cât returul e încă în outbox (contarea lui a picat trecător) îl așteaptă în „De contat”, apoi îi inversează nota; altfel s-ar închide
    /// fără efect, iar nota returului ar rămâne.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task The_reversal_of_a_return_waits_for_the_return_still_in_the_outbox_and_takes_its_entry_back()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var returned = await ReturnOf(goods, 4m);
        var reversal = await ReverseReturn(returned.ReturnId);
        async Task<T> Event<T>() => JsonSerializer.Deserialize<T>(await Query<string>(
            "SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.' + @type AND JSON_VALUE(Payload, '$.returnId') = @id",
            new { type = typeof(T).Name, id = returned.ReturnId.ToString(CultureInfo.InvariantCulture) }), Json)!;
        Task<int> Entries() => Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = 'Purchasing.SupplierReturn' AND SourceDocumentId IN (@ReturnId, @ReversalId)",
            new { returned.ReturnId, reversal.ReversalId });

        var reversed = await Event<ReturFurnizorStornat>();
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnReversalEvents>(sp).HandleAsync(reversed, Ct));
        var (queueId, details) = await Query<(long, string)>("SELECT Id, Details FROM fin.PostingQueue WHERE EventId = @EventId AND Status = 1", new { reversed.EventId });
        Assert.Equal((WaitsForTheOriginal, 0), (details, await Entries()));

        var original = await Event<ReturFurnizorValidat>();
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnEvents>(sp).HandleAsync(original, Ct));
        Assert.Equal((8.40m, 1), (-await ReturnOn("4428", returned.ReturnId), await Entries()));
        // Reluată (din coadă sau la relivrarea evenimentului), stornarea își face nota și iese din coadă.
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnReversalEvents>(sp).HandleAsync(reversed, Ct));
        Assert.Equal((2, (byte)2), (await Entries(), await Query<byte>("SELECT Status FROM fin.PostingQueue WHERE Id = @queueId", new { queueId })));

        await PostAccounting();
        var back = await SupplierBalances(goods.Supplier);
        Assert.Equal((-48.40m, 8.40m, 100m), (Of(back, "408"), Of(back, "4428"), Of(back, "371")));
    }
}
