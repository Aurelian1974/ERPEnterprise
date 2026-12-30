using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Nota de credit, returul, factura și NIR-ul validate sau stornate în același timp (02.04, A5 4.11; R210): toate iau la început aceeași blocare
/// (purch.usp_PurchaseDocument_Lock), deci limitele pe cantitate se judecă pe date care nu se mai schimbă până la commit.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    private const string AppLock = "EXEC sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";

    private const string InvoiceRow = "SELECT Id FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id;";

    private static string Source(string documentType, long documentId) => string.Create(CultureInfo.InvariantCulture, $"DL:{documentType}:{documentId}");

    /// <summary>
    /// Cât altă tranzacție ține ce ia <paramref name="hold"/> (și scrie, dacă e cazul, ce mai conține), operația așteaptă; după commit-ul ei se termină și vede
    /// ce s-a scris. <paramref name="whileWaiting"/> se verifică pe altă conexiune, cât operația așteaptă.
    /// </summary>
    private async Task<T> Blocked<T>(string hold, object parameters, Func<Task<T>> operation, Func<Task>? whileWaiting = null)
    {
        await using var holder = new SqlConnection(Database.ConnectionString);
        await holder.OpenAsync(Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await holder.ExecuteAsync(hold, parameters, transaction);
        var running = Task.Run(operation, Ct);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(running.IsCompleted, "operația nu a așteptat blocarea");
        if (whileWaiting is not null)
        {
            await whileWaiting();
        }

        await transaction.CommitAsync(Ct);
        return await running;
    }

    /// <summary>
    /// Pornește operațiile în același timp și întoarce care au reușit; refuzul e o eroare de business, orice altă eroare oprește testul. Blocarea reciprocă și
    /// așteptarea depășită (50006, resursă ocupată) nu sunt refuzuri: un document corect nu se întoarce la utilizator din cauza altuia.
    /// </summary>
    private static async Task<bool[]> Together(params Func<Task>[] operations)
    {
        static async Task<bool> Succeeds(Func<Task> operation)
        {
            try
            {
                await operation();
                return true;
            }
            catch (ErpException refused) when (refused.Code is not (CoreErrorCodes.ConcurrencyConflict or CoreErrorCodes.ResourceBusy))
            {
                return false;
            }
        }

        return await Task.WhenAll(operations.Select(operation => Task.Run(() => Succeeds(operation), Ct)));
    }

    /// <summary>TVA-ul nefacturat (408 = 4428) din evenimentul returului validat; 0 când returul nu are componenta.</summary>
    private async Task<decimal> ReturnVat(long returnId) =>
        JsonSerializer.Deserialize<ReturFurnizorValidat>(await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.ReturFurnizorValidat' AND JSON_VALUE(Payload, '$.returnId') = @id ORDER BY Id DESC",
            new { id = returnId.ToString(CultureInfo.InvariantCulture) }), Json)!.Accounting?.Components.Where(c => c.Component == "Vat").Sum(c => c.AmountRon) ?? 0m;

    private async Task<long> ReturnDraft(Goods goods, decimal qty) =>
        (await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, qty, null, null)],
            Today, null, "Marfă neconformă"))).Id;

    /// <summary>Care dintre documentele date sunt blocate ca surse de purch.usp_PurchaseDocument_Lock, chemată pe document.</summary>
    private async Task<IReadOnlyList<string>> LockedBy(string documentType, long documentId, string[] candidates, int? companyId = null, bool withOrders = false)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync(
            "EXEC purch.usp_PurchaseDocument_Lock @CompanyId = @company, @DocumentType = @documentType, @DocumentId = @documentId, @WithOrders = @withOrders",
            new { company = companyId ?? Database.CompanyId, documentType, documentId, withOrders }, transaction);
        var locked = new List<string>();
        foreach (var candidate in candidates)
        {
            if (await connection.QuerySingleAsync<string>("SELECT APPLOCK_MODE('public', @candidate, 'Transaction')", new { candidate }, transaction) == "Exclusive")
            {
                locked.Add(candidate);
            }
        }

        return locked;
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_lock_covers_the_document_its_sources_and_the_receipts_behind_them()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var (_, serviceInvoice, serviceLine, center) = await ServiceInvoice(1m, 10m);
        var noteId = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        var returned = await ReturnOf(goods, 1m);
        var returnNote = await ReturnCreditDraft(returned, 1m);
        var (nir, invoice, ret) = (Source(Receipt, goods.Nir.Header.Id), Source(PurchaseDocumentTypes.SupplierInvoice, goods.InvoiceId),
            Source(PurchaseDocumentTypes.SupplierReturn, returned.ReturnId));
        string Note(long id) => Source(PurchaseDocumentTypes.SupplierCreditNote, id);
        string[] all = [nir, invoice, ret, Note(noteId), Note(returnNote), Source(PurchaseDocumentTypes.SupplierInvoice, serviceInvoice)];

        Assert.Equal([nir, invoice, Note(noteId)], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, noteId, all));
        Assert.Equal([nir, ret, Note(returnNote)], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, returnNote, all));
        Assert.Equal([nir, invoice], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, goods.InvoiceId, all));
        Assert.Equal([nir, ret], await LockedBy(PurchaseDocumentTypes.SupplierReturn, returned.ReturnId, all));
        Assert.Equal([nir], await LockedBy(Receipt, goods.Nir.Header.Id, all));

        // Avansul regularizat pe o factură intră și el.
        var settling = await CreditDraft(serviceInvoice, serviceLine, 1m, center);
        await Execute("UPDATE purch.SupplierInvoiceLine SET AdvanceInvoiceId = @advance WHERE InvoiceId = @settling", new { advance = goods.InvoiceId, settling });
        Assert.Equal([invoice, all[^1]], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, settling, all));

        // Factura sosită înaintea mărfii: nota din ea și factura însăși (stornarea ei, R216) blochează și NIR-ul făcut din ea; comanda ei, numai la salvarea ciornei (care o consumă din nou).
        var received = await ReceivedAfterInvoice(10m);
        var before = await GoodsCreditDraft(received.InvoiceId, null, (received.LineId, 4m));
        var order = Source(PurchaseDocumentTypes.PurchaseOrder,
            await Query<long>("SELECT SourceDocumentId FROM purch.SupplierInvoiceLine WHERE Id = @LineId", new { received.LineId }));
        string[] receivedAll = [Source(Receipt, received.ReceiptId), order, Source(PurchaseDocumentTypes.SupplierInvoice, received.InvoiceId), Note(before)];
        Assert.Equal([receivedAll[0], receivedAll[2], receivedAll[3]], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, before, receivedAll));
        Assert.Equal([receivedAll[0], receivedAll[2]], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, received.InvoiceId, receivedAll));
        Assert.Equal([receivedAll[0], order, receivedAll[2]], await LockedBy(PurchaseDocumentTypes.SupplierInvoice, received.InvoiceId, receivedAll, withOrders: true));

        // Nota „se refacturează” validată a eliberat NIR-ul făcut din factură: stornarea ei îl leagă la loc, deci îl blochează și pe el (R218).
        var (releasedInvoice, released) = await GoodsAfterInvoice(10m);
        var releasing = await GoodsCredit(releasedInvoice.InvoiceId, CreditNoteReason.ToBeReinvoiced, (releasedInvoice.LineId, 10m));
        string[] releasedAll = [Source(Receipt, released.Nir.Header.Id), Source(PurchaseDocumentTypes.SupplierInvoice, releasedInvoice.InvoiceId), Note(releasing)];
        Assert.Equal(releasedAll, await LockedBy(PurchaseDocumentTypes.SupplierInvoice, releasing, releasedAll));

        // Documentul altei firme nu blochează nimic, iar în afara unei tranzacții blocarea e refuzată (50028).
        Assert.Empty(await LockedBy(PurchaseDocumentTypes.SupplierInvoice, noteId, all, Database.CompanyId + 1000));
        Assert.Equal(50028, await SqlError(() => Execute("EXEC purch.usp_PurchaseDocument_Lock @CompanyId = @company, @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = 1",
            new { company = Database.CompanyId })));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Validations_and_reversals_wait_for_the_documents_they_touch_before_they_take_a_number()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var noteId = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        var nir = new { resource = Source(Receipt, goods.Nir.Header.Id) };
        var invoice = new { resource = Source(PurchaseDocumentTypes.SupplierInvoice, goods.InvoiceId) };

        // Seria notelor rămâne liberă cât operația așteaptă: blocarea documentelor se ia înaintea ei, în aceeași ordine la nota și la stornarea facturii.
        async Task SeriesIsFree() =>
            Assert.NotEmpty(await QueryList<int>("""
                SET LOCK_TIMEOUT 0;
                SELECT n.Id FROM core.NumberSeries AS n WITH (UPDLOCK, ROWLOCK) JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
                WHERE n.CompanyId = @CompanyId AND t.Code = N'Purchasing.SupplierCreditNote'
                """, new { Database.CompanyId }));

        await Blocked(AppLock, invoice, () => Send(new ValidateSupplierInvoice(noteId)), SeriesIsFree);
        var refused = await Blocked(AppLock, invoice, () => Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"))), SeriesIsFree);
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, refused.Code);

        // Rândul facturii, ținut de altă operație pe ea (o decizie pe diferențe), se așteaptă în procedura de scriere.
        Assert.Equal(InvoiceErrorCodes.HasCreditNote, (await Blocked(InvoiceRow, new { id = goods.InvoiceId },
            () => Refused(() => Send(new ReverseSupplierInvoice(goods.InvoiceId, "Greșeală"))))).Code);

        await Blocked(AppLock, nir, () => Send(new ReverseSupplierInvoice(noteId, "Greșeală")), SeriesIsFree);
        Assert.Equal(10m, await InvoicedOn(goods));
        Assert.Equal("PURCH_RECEIPT_REVERSAL_INVOICED", (await Blocked(AppLock, nir, () => Refused(() => Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Greșeală"))))).Code);
    }

    /// <summary>
    /// Verificarea numărului de document al furnizorului blochează și numărul vecin din index, deci generarea și salvarea iau întâi sursele, ca validarea și
    /// stornarea (SP-16). Altfel, cât una ține numărul și așteaptă NIR-ul, iar alta ține NIR-ul și așteaptă numărul vecin, un document corect ar fi refuzat.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Generating_and_saving_wait_for_the_source_documents_before_they_hold_the_next_supplier_document_number()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var nir = new { resource = Source(Receipt, goods.Nir.Header.Id) };

        // Numărul facturii validate („GI …”) urmează în index după cele noi („AA …”) și rămâne liber cât operația așteaptă.
        async Task NextNumberIsFree() =>
            Assert.Equal(goods.InvoiceId, Assert.Single(await QueryList<long>("""
                SET LOCK_TIMEOUT 0;
                SELECT o.Id FROM purch.SupplierInvoice AS i
                JOIN purch.SupplierInvoice AS o WITH (UPDLOCK, INDEX (UX_SupplierInvoice_SupplierDoc)) ON o.CompanyId = i.CompanyId AND o.PartnerId = i.PartnerId
                    AND o.SupplierDocKey = i.SupplierDocKey AND o.DocKind = i.DocKind AND o.FiscalYear = i.FiscalYear
                WHERE i.Id = @InvoiceId AND o.[Status] <> 9 AND o.[Status] <> 4 AND o.IsInternalReversal = 0;
                """, new { goods.InvoiceId })));

        var generated = await Blocked(AppLock, nir, async () => await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(Receipt, goods.Nir.Header.Id, goods.NirLine, 4m, null, null)], Header(Unique("AA ")))), NextNumberIsFree);
        var draft = await Send(new GetSupplierInvoice(generated.Id));
        var line = draft.Lines.Single();
        await Blocked(AppLock, nir, () => Send(new SaveSupplierInvoice(generated.Id, null, draft.Header.PartnerId, null, Header(Unique("AB ")),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, line.Qty, line.UnitPrice, null, null, null, null, null, null, null)], null,
            draft.Header.RowVersion)), NextNumberIsFree);
        await Blocked(AppLock, new { resource = Source(PurchaseDocumentTypes.SupplierInvoice, goods.InvoiceId) }, async () => await Send(new GenerateSupplierCreditNote(
            await TransactionId("FS-FF"), [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, goods.InvoiceId, goods.Lines[0], 6m, null, null)],
            Header(Unique("AC ")) with { CreditReason = CreditNoteReason.ToBeReinvoiced })), NextNumberIsFree);
    }

    /// <summary>
    /// Marfa facturată înaintea recepției, returnată: nota din factură și nota din retur pentru aceleași 4 bucăți, validate în același timp, blochează amândouă NIR-ul,
    /// deci trece una singură.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_a_note_from_the_invoice_and_a_note_from_the_return_on_the_same_goods_validated_together_only_one_succeeds()
    {
        var (received, goods) = await GoodsAfterInvoice(10m);
        var returned = await ReturnOf(goods, 4m);
        var fromReturn = await ReturnCreditDraft(returned, 4m);
        var fromInvoice = await GoodsCreditDraft(received.InvoiceId, null, (received.LineId, 4m));

        var done = await Together(() => Send(new ValidateSupplierInvoice(fromInvoice)), () => Send(new ValidateSupplierInvoice(fromReturn)));
        Assert.True(done[0] ^ done[1], $"nota din factură: {done[0]}; nota din retur: {done[1]}");
    }

    /// <summary>Ciorna salvată cu alt motiv cât validarea ei așteaptă: validarea judecă nota cum a fost salvată, nu cum era când a pornit.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_note_saved_with_another_reason_while_its_validation_waits_is_judged_as_saved()
    {
        const string Save = InvoiceRow + " UPDATE purch.SupplierInvoice SET CreditReason = @reason WHERE Id = @id;";

        // „Se refacturează” salvată ca „facturat în plus”: factura nu are nimic în plus, deci refuz, iar legătura cu NIR-ul rămâne activă.
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var noteId = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));
        var refused = await Blocked(Save, new { id = noteId, reason = (byte)1 }, () => Refused(() => Send(new ValidateSupplierInvoice(noteId))));
        Assert.Equal(InvoiceErrorCodes.CreditQtyExceeded, refused.Code);
        Assert.Equal((10m, SupplierInvoiceStatus.Draft), (await InvoicedOn(goods), (await Send(new GetSupplierInvoice(noteId))).Header.Status));

        // Invers: nota validată eliberează legătura, fiindcă motivul salvat e „se refacturează”.
        await Execute("UPDATE purch.SupplierInvoice SET CreditReason = 1 WHERE Id = @noteId", new { noteId });
        await Blocked(Save, new { id = noteId, reason = (byte)2 }, () => Send(new ValidateSupplierInvoice(noteId)));
        Assert.Equal(((byte)0, noteId, 6m), ((await LinkOf(goods.Lines[1])).State, (await LinkOf(goods.Lines[1])).ById!.Value, await InvoicedOn(goods)));
    }

    /// <summary>
    /// Returul și nota „se refacturează” pe aceeași linie de NIR (10 facturate, 2 de returnat): ori nota e refuzată (are marfă returnată), ori returul vede
    /// linia nefacturată și scoate și TVA-ul ei de pe 4428 (4,20). Altfel, după refacturare ar rămâne 4,20 pe 408 și pe 4428.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_return_and_a_reinvoicing_note_on_the_same_receipt_line_see_each_other_when_validated_at_the_same_time()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var returnId = await ReturnDraft(goods, 2m);
        var noteId = await GoodsCreditDraft(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[0], 10m));
        var resource = Source(Receipt, goods.Nir.Header.Id);

        // Returul se validează cât nota așteaptă: nota e refuzată.
        var refused = await Blocked(AppLock + " UPDATE purch.SupplierReturn SET [Status] = 3, Number = N'RT-PROBA' WHERE Id = @returnId;", new { resource, returnId },
            () => Refused(() => Send(new ValidateSupplierInvoice(noteId))));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, refused.Code);
        Assert.Contains("marfă returnată", refused.Message, StringComparison.Ordinal);
        await Execute("UPDATE purch.SupplierReturn SET [Status] = 1, Number = NULL WHERE Id = @returnId", new { returnId });

        // Nota eliberează linia cât returul așteaptă: returul are TVA-ul celor 2 bucăți.
        await Blocked(AppLock + " UPDATE core.DocumentLink SET State = 0 WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestLineId = @line;",
            new { resource, line = goods.Lines[0] }, () => Send(new ValidateSupplierReturn(returnId)));
        Assert.Equal(4.20m, await ReturnVat(returnId));

        // Pornite deodată, de la capăt la capăt: oricare ar fi prima, conturile se închid.
        var both = await GoodsInvoice(10m, false, 10m);
        var bothReturn = await ReturnDraft(both, 2m);
        var bothNote = await GoodsCreditDraft(both.InvoiceId, CreditNoteReason.ToBeReinvoiced, (both.Lines[0], 10m));
        var done = await Together(() => Send(new ValidateSupplierReturn(bothReturn)), () => Send(new ValidateSupplierInvoice(bothNote)));
        Assert.True(done[0], "returul trebuie să reușească în orice ordine");
        Assert.Equal(done[1] ? 4.20m : 0m, await ReturnVat(bothReturn));
        Assert.Equal(done[1] ? 0m : 10m, await InvoicedOn(both));
    }

    /// <summary>Două note din retur pe aceeași linie de NIR (facturat 6 din 10, returnat 4 + 4, deci numai 4 de creditat): din cele două trece una.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_two_return_credit_notes_validated_at_the_same_time_only_one_takes_the_remaining_limit()
    {
        var goods = await GoodsInvoice(10m, false, 6m);
        var first = await ReturnOf(goods, 4m);
        var second = await ReturnOf(goods, 4m);
        var (firstNote, secondNote) = (await ReturnCreditDraft(first, 4m), await ReturnCreditDraft(second, 4m));

        var done = await Together(() => Send(new ValidateSupplierInvoice(firstNote)), () => Send(new ValidateSupplierInvoice(secondNote)));
        Assert.True(done[0] ^ done[1], $"prima notă: {done[0]}; a doua: {done[1]}");
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_a_credit_note_reversal_and_a_new_invoice_started_together_only_one_takes_the_receipt()
    {
        var goods = await GoodsInvoice(10m, false, 6m, 4m);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[1], 4m));

        long? again = null;
        var done = await Together(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")), async () => again = await InvoiceDraftOn(goods, 4m));

        // NIR-ul de 10 nu e ținut de mai mult de 10: ori nota e stornată (legătura ei e din nou activă), ori factura nouă a luat cele 4 bucăți.
        var newInvoiceHolds = again is { } id && await Query<int>(
            "SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestDocumentId = @id AND State IN (1, 2)", new { id }) > 0;
        Assert.Equal(10m, await InvoicedOn(goods, withDrafts: true));
        Assert.True(done[0] ^ newInvoiceHolds, $"stornarea notei: {done[0]}; factura nouă ține NIR-ul: {newInvoiceHolds}");
        Assert.Equal(done[0] ? SupplierInvoiceStatus.Reversed : SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(noteId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_a_credit_note_reversal_and_the_reversal_of_the_released_receipt_started_together_only_one_succeeds()
    {
        var goods = await GoodsInvoice(10m, false, 10m);
        var noteId = await GoodsCredit(goods.InvoiceId, CreditNoteReason.ToBeReinvoiced, (goods.Lines[0], 10m));

        var done = await Together(() => Send(new ReverseSupplierInvoice(noteId, "Greșeală")),
            () => Send(new ReverseGoodsReceipt(goods.Nir.Header.Id, null, null, "Recepție greșită")));

        // Nicio legătură activă pe un NIR stornat: ori nota e stornată și NIR-ul rămâne, ori NIR-ul e stornat și nota rămâne.
        Assert.True(done[0] ^ done[1], $"stornarea notei: {done[0]}; stornarea NIR-ului: {done[1]}");
        Assert.Equal(done[0] ? 10m : 0m, await InvoicedOn(goods));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Of_an_invoice_reversal_and_the_validation_of_its_credit_note_started_together_only_one_succeeds()
    {
        var (_, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var noteId = await CreditDraft(invoiceId, lineId, 4m, center);

        var done = await Together(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală")), () => Send(new ValidateSupplierInvoice(noteId)));

        Assert.True(done[0] ^ done[1], $"stornarea facturii: {done[0]}; validarea notei: {done[1]}");
        var invoice = (await Send(new GetSupplierInvoice(invoiceId))).Header.Status;
        var note = (await Send(new GetSupplierInvoice(noteId))).Header.Status;
        Assert.Equal(done[0] ? (SupplierInvoiceStatus.Reversed, SupplierInvoiceStatus.Draft) : (SupplierInvoiceStatus.Validated, SupplierInvoiceStatus.Validated), (invoice, note));
    }
}
