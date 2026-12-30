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
/// randuri pe cote (de dinainte de R207) raman la calculul proportional din fin.usp_Allocation_CreateBatch, fin.usp_Allocation_Undo si fin.usp_VatCashEntry_CreditNote.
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
    /// Partea unei note pe mai multe facturi care scade o factura fara randuri pe cote (de dinainte de R207): ce devine exigibil la ea se scrie numai pe cotele
    /// liniilor ei. Fara ele, registrul ar imparti suma pe toate randurile amanate ale notei, deci si pe cotele celorlalte facturi (R160). Numai la client: nota
    /// furnizorului cu o asemenea factura nu se imparte. Liniile care nu pot imparti suma o lasa registrului.
    /// </summary>
    public async Task<IReadOnlyList<VatCashEntryMade>> CreditedProportionallyAsync(int companyId, CollectionVatItem part, decimal baseRon, decimal vatRon, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(part);
        var rates = CollectionVatLedger.Spread(part.Document.Rates, baseRon, vatRon, await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false));
        return rates.Count == 0
            ? await store.WriteCreditNoteVatAsync(companyId, part.Document.OpenItemId, baseRon, vatRon, context.UserId, ct).ConfigureAwait(false)
            : await SaveAsync(companyId, [Entry(part, [.. rates.Select(r => new ExigibleVat(part.Document.OpenItemId, r.Key, r.Amounts))], part.AccountingDate, null, false)],
                ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Dupa desfacerea unor alocari: diferenta fata de starea fara ele. Ce facusera exigibil chiar ele se intoarce la data desfacerii, care poate fi a documentului
    /// (linia de extras, ordinul de plata), dar nu inainte sa fi devenit exigibil: plata mai veche decat factura il facuse exigibil abia la data facturii. Ce se
    /// schimba din cauza lor la notele si la platile de dupa, nu inaintea ultimei date la care documentul acela a facut ceva exigibil: altfel luna platii ar primi
    /// TVA de pe un document emis mai tarziu.
    /// </summary>
    public Task<IReadOnlyList<VatCashEntryMade>> UndoneAsync(int companyId, IReadOnlyList<AllocationMade> undone, DateOnly date, CancellationToken ct) =>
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
