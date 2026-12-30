using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Application.Settlement;

/// <summary>Factura sau o nota de credit din starea TVA-ului la incasare: randurile ei si documentul pentru eveniment.</summary>
public sealed record CollectionVatItem(CollectionVatDocument Document, PartnerRole Role, int PartnerId, string SourceDocumentType, long SourceDocumentId,
    DateOnly AccountingDate, DateOnly? LastExigibilityDate);

/// <summary>
/// Starea unei facturi cu TVA la incasare pe cote, citita sub blocare: valoarea ei in sensul documentului, notele ei, alocarile active si ce s-a scris deja
/// exigibil pe fiecare document si cheie. Undone: ce au scris exigibil alocarile ei desfacute, pe alocare, si data la care o facusera.
/// </summary>
public sealed record CollectionVatState(CollectionVatItem Invoice, decimal Amount, IReadOnlyList<CollectionVatItem> Notes,
    IReadOnlyList<(CollectionVatAllocation Vat, DateOnly Date)> Allocations, IReadOnlyDictionary<(long OpenItemId, VatRateKey Key), VatAmounts> Written,
    IReadOnlyList<(long AllocationId, DateOnly Date, ExigibleVat Vat)> Undone)
{
    public CollectionVatItem Item(long openItemId) => openItemId == Invoice.Document.OpenItemId ? Invoice : Notes.First(n => n.Document.OpenItemId == openItemId);

    /// <summary>Ultima data la care factura sau o nota a ei a facut TVA exigibil si e inca valabila (fara alocarile desfacute).</summary>
    public DateOnly LastExigibilityDate => Notes.Append(Invoice).Max(i => i.LastExigibilityDate) ?? DateOnly.MinValue;
}

/// <summary>
/// TVA la incasare pe cote (F3 3.7, R207), dupa alocari, note de credit si desfaceri, in tranzactia lor: cat trebuie sa fie exigibil acum o spune
/// CollectionVatLedger din starea facturii, iar aici se scrie diferenta fata de ce s-a scris deja, cate un eveniment pe operatiune si document. Partidele fara
/// randuri pe cote (de dinainte de R207) raman la calculul proportional: platile si desfacerile lor in fin.usp_Allocation_CreateBatch si fin.usp_Allocation_Undo,
/// notele de credit in ProportionalCreditVat.
/// </summary>
public sealed class CollectionVat(ISettlementStore store, IPrecisionService precision, ICurrentContext context)
{
    /// <summary>
    /// Alocarile noi ale partidelor date: plata, la data ei. Nota de credit care inchide factura face exigibil restul la data alocarii, dar nu inaintea
    /// ultimei plati: partea scazuta ar aparea in declaratie inaintea celei din care se scade (R209).
    /// </summary>
    public Task<IReadOnlyList<VatCashEntryMade>> AllocatedAsync(int companyId, IReadOnlyCollection<long> openItemIds, IReadOnlyCollection<long> allocationIds,
        CancellationToken ct) =>
        WriteAsync(companyId, openItemIds, (state, rounding) =>
        {
            var made = new List<VatCashEntryMade>();
            var (written, last) = (state.Written, state.LastExigibilityDate);
            foreach (var (allocation, date) in state.Allocations.Where(a => allocationIds.Contains(a.Vat.Id)).OrderBy(a => a.Vat.Id))
            {
                var target = Exigible(state, a => a.Id <= allocation.Id, rounding);
                var on = allocation.IsReversal && last > date ? last : date;
                var entries = Entries(state, CollectionVatLedger.Difference(target, written), on, allocation.Id, false).ToList();
                made.AddRange(entries);
                (written, last) = (target, entries.Count > 0 && on > last ? on : last);
            }

            return made;
        }, ct);

    /// <summary>
    /// Nota de credit abia inregistrata, inaintea alocarii ei pe factura: ce depaseste neexigibilul cotei ei devine exigibil cu semn opus la data ei contabila,
    /// dar nu inaintea platilor din care se scade (R209).
    /// </summary>
    public Task<IReadOnlyList<VatCashEntryMade>> CreditedAsync(int companyId, long invoiceId, long creditNoteId, CancellationToken ct) =>
        WriteAsync(companyId, [invoiceId], (state, rounding) =>
        {
            var (date, last) = (state.Item(creditNoteId).AccountingDate, state.LastExigibilityDate);
            return [.. Entries(state, CollectionVatLedger.Difference(Exigible(state, _ => true, rounding), state.Written), last > date ? last : date, null, false)];
        }, ct);

    /// <summary>
    /// Nota unei facturi fara partida, deci fara neexigibil din care sa scada (R160): tot TVA-ul ei e exigibil la data ei contabila, ca la nota unei facturi
    /// incasate.
    /// </summary>
    public async Task<IReadOnlyList<VatCashEntryMade>> CreditedWithoutOpenItemAsync(int companyId, CollectionVatItem note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var state = new CollectionVatState(note with { Document = new CollectionVatDocument(0, note.Document.CreatedAt, []) }, 0m, [note], [],
            new Dictionary<(long OpenItemId, VatRateKey Key), VatAmounts>(), []);
        var rounding = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        return await SaveAsync(companyId, [.. Entries(state, CollectionVatLedger.Difference(Exigible(state, _ => true, rounding), state.Written), note.AccountingDate, null, false)],
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Dupa desfacerea unor alocari: diferenta fata de starea fara ele. Ce facusera exigibil chiar ele se intoarce la data desfacerii, care poate fi a documentului
    /// (linia de extras, ordinul de plata), dar nu inainte sa fi devenit exigibil: plata mai veche decat factura il facuse exigibil abia la data facturii. Ce se
    /// schimba din cauza lor la notele si la platile de dupa, nu inaintea ultimei date la care documentul acela a facut ceva exigibil: altfel luna platii ar primi
    /// TVA de pe un document emis mai tarziu.
    /// </summary>
    public async Task<IReadOnlyList<VatCashEntryMade>> UndoneAsync(int companyId, IReadOnlyList<AllocationMade> undone, DateOnly date, CancellationToken ct) =>
        [.. await UndoneByRateAsync(companyId, undone, date, ct).ConfigureAwait(false), .. await UndoneProportionallyAsync(companyId, undone, date, ct).ConfigureAwait(false)];

    private Task<IReadOnlyList<VatCashEntryMade>> UndoneByRateAsync(int companyId, IReadOnlyList<AllocationMade> undone, DateOnly date, CancellationToken ct) =>
        WriteAsync(companyId, [.. undone.SelectMany(a => new[] { a.Debit.Id, a.Credit.Id }).Distinct()], (state, rounding) =>
        {
            var invoice = state.Invoice.Document.OpenItemId;
            var ids = undone.Where(a => a.Debit.Id == invoice || a.Credit.Id == invoice).Select(a => a.AllocationId).ToHashSet();
            var back = state.Undone.Where(u => ids.Contains(u.AllocationId))
                .Select(u => (On: Later(date, u.Date), Vat: u.Vat with { Amounts = VatAmounts.Zero.Minus(u.Vat.Amounts) })).ToList();
            var difference = CollectionVatLedger.Difference(Exigible(state, _ => true, rounding), state.Written);
            return [.. difference.Select(e => e.OpenItemId).Union(back.Select(b => b.Vat.OpenItemId)).SelectMany(document =>
            {
                var returned = back.Where(b => b.Vat.OpenItemId == document).ToList();
                var rest = CollectionVatLedger.Difference(Sum(difference.Where(e => e.OpenItemId == document)), Sum(returned.Select(b => b.Vat)));
                var last = returned.Select(b => b.On).Append(Later(date, state.Item(document).LastExigibilityDate ?? date)).Max();
                // Un eveniment pe document si zi.
                return returned.Concat(rest.Select(r => (On: last, Vat: r))).GroupBy(b => b.On).OrderBy(g => g.Key).SelectMany(g =>
                    Entries(state, [.. Sum(g.Select(b => b.Vat)).Where(s => s.Value != VatAmounts.Zero).Select(s => new ExigibleVat(document, s.Key.Key, s.Value))], g.Key,
                        ids.Max(), true));
            })];

            static Dictionary<(long OpenItemId, VatRateKey Key), VatAmounts> Sum(IEnumerable<ExigibleVat> rows) => rows.GroupBy(r => (r.OpenItemId, r.Key))
                .ToDictionary(g => g.Key, g => g.Aggregate(VatAmounts.Zero, (sum, r) => sum.Plus(r.Amounts)));
        }, ct);

    /// <summary>
    /// Nota de credit fara randuri pe cote, abia inregistrata: TVA-ul ei (sau, la nota fara TVA, baza) care depaseste neexigibilul facturii devine exigibil cu semn
    /// opus la data ei (R130, R207); notele dinainte scad neexigibilul cu ce au scris. La furnizor, nota care ia exact tot neexigibilul ramas trimite evenimentul cu
    /// sumele 0: registrul de TVA tine factura si notele ei impreuna si trebuie socotit din nou (C4 3.1, R209), iar legatura dintre ele o da partida abia creata, si
    /// cand nota e deja contata („Contează acum”).
    /// <paramref name="part"/>: partea unei note pe mai multe facturi, cu cotele liniilor ei: ce devine exigibil se scrie numai pe ele. Fara ele, registrul ar
    /// imparti suma pe toate randurile amanate ale notei, deci si pe cotele celorlalte facturi (R160). Numai la client: nota furnizorului cu o asemenea factura
    /// nu se imparte.
    /// </summary>
    public async Task<IReadOnlyList<VatCashEntryMade>> CreditedProportionallyAsync(int companyId, long invoiceId, long creditNoteId, CollectionVatItem? part, CancellationToken ct)
    {
        var notes = await store.ProportionalNotesAsync(companyId, [invoiceId], ct).ConfigureAwait(false);
        if (notes.SingleOrDefault(n => n.Id == creditNoteId) is not { } note)
        {
            return [];
        }

        var rounding = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var due = ProportionalCreditVat.Registered(note.InvoiceVatRon, Pending(note), notes.Where(n => n.Id != creditNoteId).Select(Written),
            Written(note) with { Exigible = null }, rounding);
        var recalculates = due.TakesLastPending && note.ExigibleVatRon != 0m && note.Role == (byte)PartnerRole.Supplier;
        return due.Exigible is { Vat: 0m, Base: 0m } && !recalculates ? []
            : await WriteProportionallyAsync(companyId, part ?? Item(note), new CreditedVat(-due.Exigible.Vat, -due.Exigible.Base), note.AccountingDate, null, rounding, ct)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Desfacerea unei plati creste neexigibilul facturii, deci notele ei fara randuri pe cote fac exigibil mai putin decat la inregistrare (R161): diferenta se
    /// intoarce la data desfacerii, dar nu inaintea datei la care nota a facut-o exigibila (o desfacere de dinainte nu o muta), si pe cotele pe care a scris-o partea
    /// unei note pe mai multe facturi.
    /// </summary>
    private async Task<IReadOnlyList<VatCashEntryMade>> UndoneProportionallyAsync(int companyId, IReadOnlyList<AllocationMade> undone, DateOnly date, CancellationToken ct)
    {
        var notes = await store.ProportionalNotesAsync(companyId, [.. undone.SelectMany(a => new[] { a.Debit.Id, a.Credit.Id }).Distinct()], ct).ConfigureAwait(false);
        if (notes.Count == 0)
        {
            return [];
        }

        var made = new List<VatCashEntryMade>();
        var rounding = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        foreach (var invoice in notes.GroupBy(n => n.InvoiceId).Where(g => g.Any(n => n.LastExigibilityDate is not null)))
        {
            var allocation = undone.Where(a => a.Debit.Id == invoice.Key || a.Credit.Id == invoice.Key).Max(a => a.AllocationId);
            var due = ProportionalCreditVat.Exigible(invoice.First().InvoiceVatRon, Pending(invoice.First()), invoice.Select(Written), rounding)
                .ToDictionary(d => d.OpenItemId, d => d.Exigible);
            foreach (var note in invoice)
            {
                var back = new CreditedVat(-due[note.Id].Vat - note.NoteVatRon, -due[note.Id].Base - note.NoteBaseRon);
                if (back is not { Vat: 0m, Base: 0m })
                {
                    made.AddRange(await WriteProportionallyAsync(companyId, Item(note), back, Later(date, note.LastExigibilityDate ?? note.AccountingDate), allocation, rounding,
                        ct).ConfigureAwait(false));
                }
            }
        }

        return made;
    }

    /// <summary>Neexigibilul facturii inaintea notelor fara randuri pe cote; e acelasi pe randul fiecareia.</summary>
    private static CreditedVat Pending(ProportionalNote n) => new(n.PendingVatRon, n.PendingBaseRon);

    private static ProportionalCreditNote Written(ProportionalNote n) => new(n.Id, new CreditedVat(n.VatRon, n.BaseRon), new CreditedVat(-n.NoteVatRon, -n.NoteBaseRon));

    /// <summary>Suma exigibila, in sensul documentului, pe cotele date; fara cote care s-o poata imparti, un singur rand, pe care il imparte registrul.</summary>
    private async Task<IReadOnlyList<VatCashEntryMade>> WriteProportionallyAsync(int companyId, CollectionVatItem note, CreditedVat due, DateOnly date,
        long? undoneAllocationId, PrecisionInfo rounding, CancellationToken ct)
    {
        var id = note.Document.OpenItemId;
        var rates = CollectionVatLedger.Spread(note.Document.Rates, due.Base, due.Vat, rounding);
        return rates.Count == 0
            ? await store.WriteCreditNoteVatAsync(companyId, id, due.Base, due.Vat, context.UserId, ct, undoneAllocationId, date).ConfigureAwait(false)
            : await SaveAsync(companyId, [Entry(note, [.. rates.Select(r => new ExigibleVat(id, r.Key, r.Amounts))], date, undoneAllocationId, undoneAllocationId is not null)],
                ct).ConfigureAwait(false);
    }

    private static CollectionVatItem Item(ProportionalNote n) => new(new CollectionVatDocument(n.Id, default, n.Rates), (PartnerRole)n.Role, n.PartnerId, n.SourceDocumentType,
        n.SourceDocumentId, n.AccountingDate, n.LastExigibilityDate);

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;

    private async Task<IReadOnlyList<VatCashEntryMade>> WriteAsync(int companyId, IReadOnlyCollection<long> openItemIds,
        Func<CollectionVatState, PrecisionInfo, IReadOnlyList<VatCashEntryMade>> compute, CancellationToken ct)
    {
        var states = await store.CollectionVatStateAsync(companyId, openItemIds, ct).ConfigureAwait(false);
        if (states.Count == 0)
        {
            return [];
        }

        var rounding = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        return await SaveAsync(companyId, [.. states.SelectMany(s => compute(s, rounding))], ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<VatCashEntryMade>> SaveAsync(int companyId, IReadOnlyList<VatCashEntryMade> made, CancellationToken ct)
    {
        if (made.Count > 0)
        {
            await store.WriteCollectionVatAsync(companyId, made, context.UserId, ct).ConfigureAwait(false);
        }

        return made;
    }

    private static IReadOnlyDictionary<(long OpenItemId, VatRateKey Key), VatAmounts> Exigible(CollectionVatState state, Func<CollectionVatAllocation, bool> included,
        PrecisionInfo rounding) =>
        CollectionVatLedger.Exigible(state.Invoice.Document, state.Amount, state.Notes.Select(n => n.Document), state.Allocations.Select(a => a.Vat).Where(included), rounding);

    private static IEnumerable<VatCashEntryMade> Entries(CollectionVatState state, IReadOnlyList<ExigibleVat> due, DateOnly date, long? allocationId, bool isReversal) =>
        due.GroupBy(e => e.OpenItemId).Select(g => Entry(state.Item(g.Key), [.. g], date, allocationId, isReversal));

    private static VatCashEntryMade Entry(CollectionVatItem item, IReadOnlyList<ExigibleVat> due, DateOnly date, long? allocationId, bool isReversal) =>
        new(item.Document.OpenItemId, item.SourceDocumentType, item.SourceDocumentId, (byte)item.Role, date, due.Sum(e => e.Amounts.Base), due.Sum(e => e.Amounts.OnCollection),
            isReversal, item.PartnerId)
        {
            AllocationId = allocationId,
            Components = [.. due.Select(e => new SupplierInvoiceVatLine(e.Key.OperationTypeCode, e.Key.VatRateCode, e.Key.VatRatePercent, e.Amounts.Base, e.Amounts.Vat,
                e.Amounts.OnCollection))],
        };
}
