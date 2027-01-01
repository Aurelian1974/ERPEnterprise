using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;
using System.Globalization;

namespace Erp.Purchasing.Application.Invoices;

// Reducerea de preț pe marfa facturată și recepționată (02.04, A5 4.11; R212): „401 = 408” pe notă și „371 / 607 = 408” prin corecția de cost (CA).
// Pe linia de imobilizare încă nepreluată în registru (R214): „401 = 231” pe notă, fără altă corecție; valoarea de preluat din coadă scade cu ea.

/// <summary>
/// O linie de factură, cum o judecă reducerea de preț (usp_SupplierInvoice_RebateContext): <c>CreditedQtyBase</c> creditat deja din cantitate (FS-FF, FS-RT),
/// <c>RebateAmount</c> redus deja, fără TVA, în moneda facturii, <c>OpenPriceDiffRon</c> diferența de preț față de NIR rămasă pe 408, neacoperită de alte reduceri.
/// </summary>
public sealed record RebateLine(long InvoiceLineId, long InvoiceId, string? DocumentNumber, byte DocumentStatus, byte DocKind, short LineNumber, byte LineKind,
    decimal QtyBase, decimal NetAmount, decimal CreditedQtyBase, decimal RebateAmount, bool HasUndecidedDifference, decimal OpenPriceDiffRon, byte NonStockAssetKind = 0,
    bool FromReceipt = false);

/// <summary>Un rând de urmărire al mărfii recepționate dintr-o linie de factură: ținta corecției de cost.</summary>
public sealed record RebateTarget(long InvoiceLineId, long TrackingId, decimal QtyBase);

public sealed record RebateContext(IReadOnlyList<RebateLine> Lines, IReadOnlyList<RebateTarget> Targets)
{
    /// <summary>Costul de acum al rândurilor de urmărire, în lei, din Stocuri; gol fără Stocuri licențiat.</summary>
    public IReadOnlyDictionary<long, decimal> Costs { get; init; } = new Dictionary<long, decimal>();
}

/// <summary>
/// Ce se cere pe o linie de factură: reducerea fără TVA (<c>NetAmount</c>) sau cantitatea creditată (<c>QtyBase</c>). Marfa returnată de pe aceeași linie de NIR se
/// scade întâi din ce rămâne liber peste cerere, ca liniile unei note să se judece împreună.
/// </summary>
public sealed record RebateRequest(long InvoiceLineId, decimal NetAmount, decimal QtyBase);

/// <summary>O linie a notei de reducere: linia de factură redusă, valoarea fără TVA, cu plus, în moneda facturii și în lei, și felul de imobilizare de pe notă.</summary>
public sealed record RebateAmount(short LineNumber, long InvoiceLineId, decimal Net, decimal NetRon, byte NonStockAssetKind = 0);

/// <summary>Regulile și sumele reducerii de preț, fără acces la date.</summary>
public static class PriceRebateRules
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");

    private static string Money(decimal value) => value.ToString("N2", Ro);

    private static string Quantity(decimal value) => value.ToString("0.######", Ro);

    /// <summary>Liniile notei legate de liniile facturii; liniile fără sursă ale aceleiași note rămân reducere comercială (401 = 609).</summary>
    public static IReadOnlyList<RebateAmount> Amounts(SupplierInvoiceDetail note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return [.. note.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && l.SourceLineId is not null)
            .Select(l => new RebateAmount(l.LineNumber, l.SourceLineId!.Value, -l.NetAmount, -l.NetAmountRon, l.NonStockAssetKind))];
    }

    public static RebateAmount Amount(InvoiceLineSave line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new RebateAmount(line.LineNumber, line.SourceLineId!.Value, -line.NetAmount, -line.NetAmountRon, line.NonStockAssetKind);
    }

    /// <summary>
    /// Reducerea de preț și celelalte note nu se transformă una în alta la salvare (53423): linia uneia e o valoare, a celorlalte e o cantitate la prețul facturii sau al
    /// returului. Motivul îl pune numai generarea din factură, deci nici nota nouă scrisă direct (<paramref name="existing"/> null) nu îl poate cere.
    /// </summary>
    public static void EnsureReasonKept(SupplierInvoiceDetail? existing, CreditNoteReason? requested)
    {
        if (requested is not null && (requested == CreditNoteReason.PriceRebate) != (existing?.Header.CreditReason == CreditNoteReason.PriceRebate))
        {
            throw new ErpException(ErpErrorKind.Validation, InvoiceErrorCodes.CreditReasonRequired,
                "Motivul „reducere de preț” îl are numai nota făcută din factura redusă și nu se schimbă pe o notă existentă; faceți altă notă, din factură.");
        }
    }

    /// <summary>
    /// Reducerea se face pe liniile de marfă ale unei facturi validate (53422, 53429), cu marfa recepționată (53429) și fără diferențe față de NIR nedecise (53415), cel
    /// mult cât a mai rămas din valoarea liniei după cantitățile creditate și reducerile de dinainte (53430). Linia de imobilizare (R214) nu are marfă de recepționat; cea
    /// luată din NIR e refuzată (53420).
    /// </summary>
    public static void Check(IReadOnlyCollection<RebateAmount> rebates, RebateContext context, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(rebates);
        ArgumentNullException.ThrowIfNull(context);
        foreach (var group in rebates.GroupBy(r => r.InvoiceLineId))
        {
            var source = context.Lines.FirstOrDefault(l => l.InvoiceLineId == group.Key)
                ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu există în firma curentă.");
            var line = $"Linia {source.LineNumber} a facturii {source.DocumentNumber}";
            if (source.DocumentStatus != (byte)SupplierInvoiceStatus.Validated)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditInvoiceNotValidated, $"Factura {source.DocumentNumber} nu este validată; reducerea de preț scade o factură validată.");
            }

            var isAsset = source.NonStockAssetKind > 0;
            if (isAsset && source.FromReceipt)
            {
                throw CreditNoteRules.AssetFromReceipt(line);
            }

            if (group.Any(r => r.NonStockAssetKind != source.NonStockAssetKind))
            {
                throw CreditNoteRules.AssetKindChanged(line);
            }

            if (source.DocKind != (byte)SupplierInvoiceKind.Invoice || (source.LineKind != (byte)InvoiceLineKind.Goods && !isAsset))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.RebateInvalid,
                    $"{line} nu este o linie de marfă sau de imobilizare; reducerea de preț pe linia facturii corectează costul lor. Pentru servicii folosiți nota de credit din "
                    + "factură (FS-FF).");
            }

            if (!isAsset && !context.Targets.Any(t => t.InvoiceLineId == group.Key))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.RebateInvalid, $"{line}: marfa nu este recepționată, deci nu are cost de corectat. Faceți întâi recepția.");
            }

            if (source.HasUndecidedDifference)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.DifferenceUndecided,
                    $"{line} are o diferență față de NIR încă nedecisă. Hotărâți întâi diferența: „notă de credit cerută”, dacă reducerea o acoperă, sau acceptarea ei.");
            }

            var net = group.Sum(r => r.Net);
            if (group.Any(r => r.Net <= 0m))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", $"{line}: reducerea de preț are o valoare pozitivă.");
            }

            var left = Left(source, 0m, amounts);
            if (net > left)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.RebateExceeded,
                    $"{line}: reducerea de {Money(net)} trece de valoarea rămasă, {Money(Math.Max(0m, left))} fără TVA (valoarea liniei {Money(source.NetAmount)}, redus deja "
                    + $"{Money(source.RebateAmount)}, cantitate creditată {Quantity(source.CreditedQtyBase)} din {Quantity(source.QtyBase)}).");
            }
        }
    }

    /// <summary>
    /// Cantitatea creditată după o reducere (<paramref name="quantities"/>, pe linia de factură): factura scade în total cel mult cu valoarea liniei (53424).
    /// </summary>
    public static void CheckQuantities(IReadOnlyDictionary<long, decimal> quantities, RebateContext context, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        ArgumentNullException.ThrowIfNull(context);
        foreach (var source in context.Lines.Where(l => l.RebateAmount != 0m && quantities.ContainsKey(l.InvoiceLineId)))
        {
            var qty = quantities[source.InvoiceLineId];
            if (Left(source, qty, amounts) < 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditQtyExceeded,
                    $"Linia {source.LineNumber} a facturii {source.DocumentNumber} are deja o reducere de preț de {Money(source.RebateAmount)} fără TVA; creditarea a "
                    + $"{Quantity(qty)} (creditat deja {Quantity(source.CreditedQtyBase)} din {Quantity(source.QtyBase)}) ar scădea mai mult decât valoarea liniei, "
                    + $"{Money(source.NetAmount)}. Stornați întâi nota de reducere.");
            }
        }
    }

    /// <summary>Valoarea rămasă a liniei, fără TVA, după cantitățile creditate (și <paramref name="creditedNow"/>) și după reducerile de dinainte.</summary>
    private static decimal Left(RebateLine source, decimal creditedNow, PrecisionInfo amounts) => source.QtyBase == 0m ? 0m
        : PrecisionRounding.Amount(source.NetAmount * Math.Max(0m, source.QtyBase - source.CreditedQtyBase - creditedNow) / source.QtyBase, amounts) - source.RebateAmount;

    /// <summary>Liniile de factură cărora reducerea le ia toată valoarea rămasă.</summary>
    public static IReadOnlySet<long> Exhausted(IReadOnlyCollection<RebateAmount> rebates, RebateContext context, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(rebates);
        ArgumentNullException.ThrowIfNull(context);
        return context.Lines.Where(l => rebates.Any(r => r.InvoiceLineId == l.InvoiceLineId)
            && Left(l, 0m, amounts) == rebates.Where(r => r.InvoiceLineId == l.InvoiceLineId).Sum(r => r.Net)).Select(l => l.InvoiceLineId).ToHashSet();
    }

    /// <summary>
    /// Corecția de cost a fiecărei linii de notă, în lei: minus reducerea, plus diferența de preț față de NIR rămasă pe 408, pe care reducerea o acoperă întâi. Așa costul
    /// mărfii ajunge la prețul facturii fără reducere, iar 408 rămâne la zero pentru linia aceea. Diferența o ia prima linie a notei pe linia de factură. Liniile de
    /// imobilizare nu au corecție: nota lor scade direct 231 (R214).
    /// </summary>
    public static IReadOnlyList<(short LineNumber, long InvoiceLineId, decimal AmountRon)> CostAdjustments(IReadOnlyCollection<RebateAmount> rebates, RebateContext context)
    {
        ArgumentNullException.ThrowIfNull(rebates);
        ArgumentNullException.ThrowIfNull(context);
        var open = context.Lines.ToDictionary(l => l.InvoiceLineId, l => l.OpenPriceDiffRon);
        var result = new List<(short, long, decimal)>(rebates.Count);
        foreach (var r in rebates.Where(r => r.NonStockAssetKind == 0))
        {
            result.Add((r.LineNumber, r.InvoiceLineId, open[r.InvoiceLineId] - r.NetRon));
            open[r.InvoiceLineId] = 0m;
        }

        return result;
    }

    /// <summary>
    /// Costul mărfii recepționate nu coboară sub zero (53430). Se vede de la ciornă, nu abia la validare, în Stocuri: marfa recepționată numai în parte
    /// lasă mai puțin de corectat decât valoarea liniei.
    /// </summary>
    public static void CheckCosts(IReadOnlyCollection<InboundCostTarget> targets, RebateContext context)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(context);
        var costs = context.Costs;
        var amounts = targets.GroupBy(t => t.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(t => t.ManualAmountRon ?? 0m));
        foreach (var line in context.Lines)
        {
            var goods = context.Targets.Where(t => t.InvoiceLineId == line.InvoiceLineId && costs.ContainsKey(t.TrackingId)).Select(t => t.TrackingId).ToList();
            if (goods.Any(id => costs[id] + amounts.GetValueOrDefault(id) < 0m))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.RebateExceeded,
                    $"Linia {line.LineNumber} a facturii {line.DocumentNumber}: reducerea ar scădea costul mărfii recepționate cu {Money(-goods.Sum(id => amounts.GetValueOrDefault(id)))} lei, "
                    + $"peste costul ei de acum, {Money(goods.Sum(id => costs[id]))} lei. Micșorați reducerea; dacă marfa nu a venit toată, recepționați întâi restul.");
            }
        }
    }

    /// <summary>
    /// Corecția pe rândurile de urmărire ale mărfii, după cantitate. Un rând nu scade sub costul lui cât timp celelalte mai au din ce: valoarea de intrare s-a rotunjit pe
    /// fiecare NIR, iar reducerea pe toată linia facturii, deci părțile lor pot diferi cu un ban. Ce nu încape pe niciun rând rămâne pe ultimul și e refuzat de CheckCosts.
    /// </summary>
    public static IReadOnlyList<InboundCostTarget> Targets(IEnumerable<(short LineNumber, long InvoiceLineId, decimal AmountRon)> adjustments, RebateContext context)
    {
        ArgumentNullException.ThrowIfNull(adjustments);
        ArgumentNullException.ThrowIfNull(context);
        // Același rând poate fi marfa mai multor linii de factură: fiecare găsește costul lăsat de cele dinainte.
        var costs = new Dictionary<long, decimal>(context.Costs);
        var result = new List<InboundCostTarget>();
        foreach (var group in adjustments.GroupBy(a => a.InvoiceLineId))
        {
            var rows = context.Targets.Where(t => t.InvoiceLineId == group.Key).ToList();
            var parts = PrecisionRounding.Shares(group.Sum(a => a.AmountRon), [.. rows.Select(r => r.QtyBase)]);
            if (rows.Count > 0 && rows.All(r => costs.ContainsKey(r.TrackingId)))
            {
                parts = WithinCosts(parts, [.. rows.Select(r => costs[r.TrackingId])]);
                foreach (var (row, part) in rows.Zip(parts))
                {
                    costs[row.TrackingId] += part;
                }
            }

            result.AddRange(rows.Zip(parts, (row, part) => new InboundCostTarget(PurchaseDocumentTypes.Module, row.TrackingId, part)));
        }

        return result;
    }

    private static decimal[] WithinCosts(IReadOnlyList<decimal> parts, IReadOnlyList<decimal> costs)
    {
        decimal Lowest(int row) => -Math.Max(0m, costs[row]);
        var result = parts.Select((part, row) => Math.Max(part, Lowest(row))).ToArray();
        var rest = parts.Sum() - result.Sum();
        for (var row = 0; row < result.Length && rest < 0m; row++)
        {
            var taken = Math.Max(rest, Math.Min(0m, Lowest(row) - result[row]));
            result[row] += taken;
            rest -= taken;
        }

        result[^1] += rest;
        return result;
    }
}

/// <summary>Reducerea de preț: verificarea ei la generare, la salvare și la validare, corecția de cost și întoarcerea ei la stornare.</summary>
public sealed class PriceRebates(ISupplierInvoiceStore store, IStockLedger ledger, AssetLineRegister register, IPrecisionService precision, ICurrentContext context)
{
    public bool StockEnabled => ledger.IsEnabled;

    public async Task<RebateContext> CheckAsync(IReadOnlyCollection<RebateAmount> rebates, long? noteId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rebates);
        var data = await store.GetRebateContextAsync(context.CompanyId, [.. rebates.GroupBy(r => r.InvoiceLineId).Select(g => new RebateRequest(g.Key, g.Sum(r => r.Net), 0m))],
            noteId, ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        PriceRebateRules.Check(rebates, data, amounts);
        var adjustments = PriceRebateRules.CostAdjustments(rebates, data);
        var adjusted = adjustments.Select(a => a.InvoiceLineId).ToHashSet();
        data = data with
        {
            Costs = await ledger.InboundCostsAsync(context.CompanyId, PurchaseDocumentTypes.Module,
                [.. data.Targets.Where(t => adjusted.Contains(t.InvoiceLineId)).Select(t => t.TrackingId).Distinct()], ct).ConfigureAwait(false),
        };
        PriceRebateRules.CheckCosts(PriceRebateRules.Targets(adjustments, data), data);
        return data;
    }

    /// <summary>Nota pe cantitate (FS-FF) după o reducere de preț: verificarea valorii rămase, pe liniile de factură care au deja o reducere validată.</summary>
    public async Task CheckQuantitiesAsync(CreditNoteReason? reason, IEnumerable<CreditNoteLine> lines, IReadOnlyList<CreditSourceQty> sources, long? noteId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(sources);
        var reduced = sources.Where(s => s.RebateAmount != 0m).Select(s => s.SourceLineId).ToHashSet();
        var quantities = lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && l.SourceLineId is { } id && reduced.Contains(id))
            .GroupBy(l => l.SourceLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => Math.Abs(l.QtyBase)));
        if (reason == CreditNoteReason.PriceRebate || quantities.Count == 0)
        {
            return;
        }

        var data = await store.GetRebateContextAsync(context.CompanyId, [.. quantities.Select(q => new RebateRequest(q.Key, 0m, q.Value))], noteId, ct).ConfigureAwait(false);
        PriceRebateRules.CheckQuantities(quantities, data, await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false));
    }

    /// <summary>La validarea notei: corecția fiecărei linii se ține pe ea și se face printr-un document CA (RebateAfterReceipt), la data contabilă a notei.</summary>
    public async Task ApplyAsync(SupplierInvoiceDetail note, RebateContext data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var adjustments = PriceRebateRules.CostAdjustments(PriceRebateRules.Amounts(note), data);
        if (adjustments.Count == 0)
        {
            return;
        }

        var ids = note.Lines.ToDictionary(l => l.LineNumber, l => l.Id);
        await store.SetCostAdjustmentsAsync(context.CompanyId, note.Header.Id, [.. adjustments.Select(a => (ids[a.LineNumber], a.AmountRon))], ct).ConfigureAwait(false);
        var targets = PriceRebateRules.Targets(adjustments, data);
        await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(context.CompanyId, InboundCostSourceKind.RebateAfterReceipt, note.Header.Id,
            note.Header.AccountingDate, targets.Sum(t => t.ManualAmountRon ?? 0m), AllocationBasis.Manual, targets, true), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// La stornarea notei: corecția de cost se întoarce. Linia de imobilizare preluată între timp în registru, la valoarea redusă, oprește stornarea (50046, R214): valoarea
    /// întoarsă pe 231 nu ar mai avea bucata pe care s-o ia.
    /// </summary>
    public async Task ReverseAsync(SupplierInvoiceDetail note, long reversalId, DateOnly accountingDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var data = await store.GetRebateContextAsync(context.CompanyId, [.. PriceRebateRules.Amounts(note).Select(r => r.InvoiceLineId).Distinct()
                .Select(id => new RebateRequest(id, 0m, 0m))], note.Header.Id, ct)
            .ConfigureAwait(false);
        await register.EnsureNotTakenAsync(data.Lines.Select(l => new AssetLineRef(l.InvoiceId, l.InvoiceLineId, l.NonStockAssetKind,
            $"Linia {l.LineNumber} a facturii {l.DocumentNumber}")), "stornați nota de reducere", ct).ConfigureAwait(false);
        await ledger.ReverseInboundCostAsync(new InboundCostReversalRequest(context.CompanyId, InboundCostSourceKind.RebateAfterReceipt, note.Header.Id, reversalId,
            accountingDate), ct).ConfigureAwait(false);
    }
}

internal sealed class GenerateSupplierRebateNoteValidator : AbstractValidator<GenerateSupplierRebateNote>
{
    public GenerateSupplierRebateNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Scrieți reducerea pe cel puțin o linie de factură.");
        RuleForEach(x => x.Picks).Must(p => p.NetAmount > 0m && p.NetAmount % 0.01m == 0m)
            .WithMessage("Reducerea de preț are o valoare pozitivă, fără TVA, cu cel mult două zecimale.");
        RuleFor(x => x.Picks).Must(p => p.Select(x => x.InvoiceLineId).Distinct().Count() == p.Count).When(x => x.Picks is not null)
            .WithMessage("O linie de factură apare o singură dată.");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

/// <summary>
/// Generează nota de reducere de preț (A5 4.11, R212): câte o linie, cu cantitatea −1 și valoarea reducerii ca preț, pe fiecare linie de factură aleasă; cota, tipul TVA,
/// deductibilitatea, centrul de cost, cursul și regimul de TVA la încasare vin din factură. Ține minte prima factură (ReversedInvoiceId), ca nota din factură (FS-FF).
/// </summary>
internal sealed class GenerateSupplierRebateNoteHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, PriceRebates rebates,
    AssetLineRegister register, ITransactionTypeService transactions, IPrecisionService precision, ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateSupplierRebateNote, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(GenerateSupplierRebateNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var transaction = await ManualTransactions.RequireAsync(transactions, companyId, request.TransactionTypeId, PurchaseDocumentTypes.SupplierCreditNote, cancellationToken)
            .ConfigureAwait(false);
        // Facturile înaintea numărului documentului furnizorului, ca la nota din factură (SP-16, R210).
        var invoiceIds = request.Picks.Select(p => p.InvoiceId).Distinct().ToList();
        await links.LockSourcesAsync(invoiceIds.Select(id => (PurchaseDocumentTypes.SupplierInvoice, id)), cancellationToken).ConfigureAwait(false);
        var invoices = new Dictionary<long, SupplierInvoiceDetail>();
        foreach (var id in invoiceIds)
        {
            invoices[id] = await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        }

        var lines = request.Picks.Select(p => (Pick: p, Line: invoices[p.InvoiceId].Lines.FirstOrDefault(l => l.Id == p.InvoiceLineId)
            ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu este a facturii ei; reîncărcați factura."))).ToList();
        var first = invoices[invoiceIds[0]].Header;
        if (invoices.Values.Any(i => i.Header.PartnerId != first.PartnerId || i.Header.CurrencyCode != first.CurrencyCode))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Reducerea de preț se face pe facturile unui singur furnizor, într-o singură monedă.");
        }

        if (first.CurrencyCode != "RON" && invoices.Values.Any(i => i.Header.ExchangeRate != first.ExchangeRate))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Nota de credit în valută corectează facturi cu același curs; alegeți liniile unei singure facturi.");
        }

        await register.EnsureFreeAsync(lines.Select(x => new AssetLineRef(x.Pick.InvoiceId, x.Line.Id, x.Line.NonStockAssetKind,
            $"Linia {x.Line.LineNumber} a facturii {invoices[x.Pick.InvoiceId].Header.Number}")), "faceți nota de reducere", cancellationToken).ConfigureAwait(false);
        var partner = await builder.PartnerAsync(first.PartnerId, cancellationToken).ConfigureAwait(false);
        // Linia de imobilizare (R214): nota poartă felul ei, centrul de cost și proiectul, ale liniei sau ale facturii, ca să scadă același cont 231.
        var drafts = lines.Select(x => new InvoiceLineDraft(x.Line.LineKind, x.Line.ItemVariantId, x.Line.UomId, x.Line.UomFactor, -1m, x.Pick.NetAmount, 0m, x.Line.VatRateId,
            x.Line.VatPercent, x.Line.VatOperationType, x.Line.DeductiblePct, 0m,
            x.Line.NonStockAssetKind > 0 ? x.Line.CostCenterId ?? invoices[x.Pick.InvoiceId].Header.CostCenterId : x.Line.CostCenterId,
            x.Line.NonStockAssetKind > 0 ? x.Line.ProjectId ?? invoices[x.Pick.InvoiceId].Header.ProjectId : x.Line.ProjectId, PurchaseDocumentTypes.SupplierInvoice,
            x.Pick.InvoiceId, x.Pick.InvoiceLineId, null, NonStockAssetKind: x.Line.NonStockAssetKind)).ToList();
        var save = await builder.BuildAsync(null, SupplierInvoiceKind.CreditNote, transaction.Id, partner, first.CurrencyCode, request.Header, drafts, null, null, cancellationToken,
            first.CurrencyCode == "RON" ? null : (first.ExchangeRate, first.ExchangeRateDate), invoices.Values.Any(i => i.Header.IsVatOnCollection)).ConfigureAwait(false);
        // Linia repartizată pe centre de cost sau proiecte (serviciul de imobilizare) se reduce pe aceleași părți, ca la nota din factură (R214).
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        save = save with
        {
            ReversedInvoiceId = first.Id, CreditReason = CreditNoteReason.PriceRebate,
            Splits = [.. save.Lines.Zip(request.Picks).SelectMany(x => InvoiceControlRules.Splits(x.First,
                CreditNoteRules.SplitsOf(invoices[x.Second.InvoiceId], x.Second.InvoiceLineId, x.First.NetAmount, amounts), save.ExchangeRate, amounts))],
        };
        await rebates.CheckAsync([.. save.Lines.Select(PriceRebateRules.Amount)], null, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { PriceRebate = true, save.PartnerId, save.SupplierDocNo, Lines = save.Lines.Count, save.NetAmountRon });
        return new SupplierInvoiceSaved(written.Id, written.RowVersion, []);
    }
}
