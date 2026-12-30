using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

// Corecțiile făcute de factură pentru diferențele ei față de NIR (02.04, A5 4.4) și întoarcerea lor când factura își pierde NIR-ul (A5 4.11; R217).

/// <summary>Cât a corectat o factură pentru o linie a ei, fără acces la date.</summary>
public static class InvoiceCorrectionRules
{
    /// <summary>
    /// Diferența de preț trecută pe costul mărfii: cea în toleranță, la validarea facturii, și cea acceptată (A5 4.4); în rest 0.
    /// </summary>
    public static decimal CostRon(InvoiceMatchDto match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return match.ReceiptLineId is not null
            && match is { Result: InvoiceMatchResult.WithinTolerance } or { Result: InvoiceMatchResult.PriceDifference, Decision: MatchDecision.Accepted }
            ? match.PriceDiffAmountRon : 0m;
    }

    /// <summary>Valoarea în lei a cantității diferenței, la decizie și la întoarcerea ei cu aceeași formulă.</summary>
    public static decimal ExpenseRon(SupplierInvoiceLineDto line, InvoiceMatchDto match)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(match);
        return line.QtyBase == 0m ? 0m : SupplierInvoiceRules.Derived(line.NetAmountRon * match.QtyDiff / line.QtyBase);
    }

    /// <summary>
    /// Pe linia creditată întreagă diferența nu se mai acceptă și nu mai așteaptă o notă (53403): NIR-ul ei e eliberat, deci nu mai e nimic de corectat.
    /// </summary>
    public static void EnsureNotCredited(SupplierInvoiceLineDto line, MatchDecision decision, decimal creditedQtyBase)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (creditedQtyBase > 0m && creditedQtyBase >= line.QtyBase && decision != MatchDecision.CorrectedByDocument)
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE",
                $"Linia {line.LineNumber} a fost creditată întreagă de furnizor; alegeți „Corectată prin alt document”.");
        }
    }
}

/// <summary>
/// Întoarcerea corecțiilor unei facturi (R217): costul mărfii prin alt document CA, cu sumele opuse, iar cheltuiala și costul contat fără Stocuri prin același eveniment, cu
/// minus. La stornarea internă se întorc toate; la nota „se refacturează”, cele ale liniilor eliberate, iar stornarea notei le pune la loc. Nota „facturat în plus” nu
/// schimbă corecțiile: cantitatea acceptată și apoi creditată e a punctului R275.
/// </summary>
public sealed class InvoiceCorrections(ISupplierInvoiceStore store, IStockLedger ledger, IOutbox outbox, ICurrentContext context)
{
    public async Task ReverseInvoiceAsync(SupplierInvoiceDetail invoice, long reversalId, DateOnly accountingDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        await ledger.ReverseInboundCostAsync(new InboundCostReversalRequest(context.CompanyId, InboundCostSourceKind.InvoicePriceDifference, invoice.Header.Id, reversalId,
            accountingDate), ct).ConfigureAwait(false);
        foreach (var match in invoice.Matches ?? [])
        {
            await PostAsync(invoice, invoice.Lines.First(l => l.Id == match.LineId), match, -1, accountingDate, ct).ConfigureAwait(false);
        }
    }

    /// <summary>La validarea notei „se refacturează”: corecțiile liniilor eliberate se întorc.</summary>
    public async Task ReleaseAsync(SupplierInvoiceDetail note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var targets = await ApplyAsync(note, -1, note.Header.AccountingDate, ct).ConfigureAwait(false);
        if (targets.Count > 0)
        {
            await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(context.CompanyId, InboundCostSourceKind.InvoicePriceDifference, note.Header.Id,
                note.Header.AccountingDate, targets.Sum(t => t.ManualAmountRon ?? 0m), AllocationBasis.Manual, targets, true), ct).ConfigureAwait(false);
        }
    }

    /// <summary>La stornarea notei „se refacturează”: corecțiile întoarse de ea se pun la loc, costul pe aceleași intrări.</summary>
    public async Task RestoreAsync(SupplierInvoiceDetail note, long reversalId, DateOnly accountingDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        await ledger.ReverseInboundCostAsync(new InboundCostReversalRequest(context.CompanyId, InboundCostSourceKind.InvoicePriceDifference, note.Header.Id, reversalId,
            accountingDate), ct).ConfigureAwait(false);
        await ApplyAsync(note, 1, accountingDate, ct).ConfigureAwait(false);
    }

    /// <summary>Evenimentele liniilor notei, cu semnul dat; întoarce corecția de cost a liniilor eliberate, cu minus, pe rândurile de urmărire ale NIR-ului.</summary>
    private async Task<IReadOnlyList<InboundCostTarget>> ApplyAsync(SupplierInvoiceDetail note, int sign, DateOnly date, CancellationToken ct)
    {
        var targets = new List<InboundCostTarget>();
        foreach (var group in note.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && l.SourceLineId is not null)
            .GroupBy(l => l.SourceDocumentId!.Value))
        {
            var invoice = await store.GetAsync(context.CompanyId, group.Key, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
            var matches = (invoice.Matches ?? []).Where(m => m.ReceiptLineId is not null).ToDictionary(m => m.LineId);
            MatchData? data = null;
            foreach (var noteLine in group)
            {
                if (!matches.TryGetValue(noteLine.SourceLineId!.Value, out var match))
                {
                    continue;
                }

                await PostAsync(invoice, invoice.Lines.First(l => l.Id == match.LineId), match, sign, date, ct).ConfigureAwait(false);
                if (InvoiceCorrectionRules.CostRon(match) is var cost and not 0m && IsOnStock(match))
                {
                    data ??= await store.GetMatchDataAsync(context.CompanyId, invoice.Header.Id, ct).ConfigureAwait(false);
                    targets.AddRange(InvoiceControlRules.Targets(data.Tracking, match.ReceiptLineId!.Value, -cost));
                }
            }
        }

        return targets;
    }

    /// <summary>Prețul acceptat are documentul CA (LandedCostId); fără el s-a contat direct („StockDirect”). Diferența în toleranță are numai CA.</summary>
    private static bool IsOnStock(InvoiceMatchDto match) => match.Result == InvoiceMatchResult.WithinTolerance || match.LandedCostId is not null;

    /// <summary>Corecțiile contate prin evenimentul diferenței: cheltuiala cantității acceptate sau prețul acceptat fără documentul CA.</summary>
    private Task PostAsync(SupplierInvoiceDetail invoice, SupplierInvoiceLineDto line, InvoiceMatchDto match, int sign, DateOnly date, CancellationToken ct) =>
        match switch
        {
            { Decision: not MatchDecision.Accepted } => Task.CompletedTask,
            { Result: InvoiceMatchResult.QuantityDifference } =>
                EnqueueAsync(invoice, line, match, "Expense", sign * InvoiceCorrectionRules.ExpenseRon(line, match), date, ct),
            _ when !IsOnStock(match) => EnqueueAsync(invoice, line, match, "StockDirect", sign * InvoiceCorrectionRules.CostRon(match), date, ct),
            _ => Task.CompletedTask,
        };

    /// <summary>Evenimentul unei corecții contate de Finanțe (DiferentaFacturaFurnizorAcceptata), cu plus la decizie și cu minus la întoarcerea ei; suma 0 nu are eveniment.</summary>
    public async Task EnqueueAsync(SupplierInvoiceDetail invoice, SupplierInvoiceLineDto line, InvoiceMatchDto match, string component, decimal amountRon, DateOnly date,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(match);
        if (amountRon == 0m)
        {
            return;
        }

        var h = invoice.Header;
        var number = h.Number ?? h.SupplierDocNo;
        var payload = new AccountingPayload(DiferentaFacturaFurnizorAcceptata.DocumentType, number, date, date, "RON", 1m, ["Supplier"],
            [new AccountingComponent(component, amountRon, amountRon)
            {
                PartnerId = h.PartnerId, ItemId = line.ItemId, CostCenterId = line.CostCenterId ?? h.CostCenterId, ProjectId = line.ProjectId ?? h.ProjectId,
                WarehouseId = component == "StockDirect" ? line.GoodsWarehouseId : null,
                SourceLineRef = match.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }])
        {
            SourceModule = "Purchasing", DocumentId = match.Id, PartnerId = h.PartnerId,
        };
        await outbox.EnqueueAsync(new DiferentaFacturaFurnizorAcceptata(h.Id, match.Id, number, h.PartnerId)
        {
            Accounting = payload, CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
    }
}
