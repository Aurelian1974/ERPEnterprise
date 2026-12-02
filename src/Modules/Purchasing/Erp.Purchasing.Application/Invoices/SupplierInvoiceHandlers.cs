using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

internal sealed class ListSupplierInvoicesHandler(ISupplierInvoiceStore store, ICurrentContext context)
    : IQueryHandler<ListSupplierInvoices, IReadOnlyList<SupplierInvoiceRow>>
{
    public Task<IReadOnlyList<SupplierInvoiceRow>> Handle(ListSupplierInvoices request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.PartnerId, request.From, request.To, cancellationToken);
}

internal sealed class GetSupplierInvoiceHandler(ISupplierInvoiceStore store, ICurrentContext context) : IQueryHandler<GetSupplierInvoice, SupplierInvoiceDetail>
{
    public async Task<SupplierInvoiceDetail> Handle(GetSupplierInvoice request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
}

/// <summary>O linie de calculat: ce vine din sursă sau din utilizator, înainte de valori și de TVA.</summary>
public sealed record InvoiceLineDraft(InvoiceLineKind LineKind, int ItemVariantId, int UomId, decimal UomFactor, decimal Qty, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType,
    long? SourceDocumentId, long? SourceLineId, string? Notes, long? AdvanceInvoiceId = null);

/// <summary>Tipul de document al facturii în legături și în serie: notele de credit sunt „Purchasing.SupplierCreditNote” (seria FS).</summary>
public static class InvoiceDocs
{
    public static string DocumentType(SupplierInvoiceKind kind) =>
        kind == SupplierInvoiceKind.CreditNote ? PurchaseDocumentTypes.SupplierCreditNote : PurchaseDocumentTypes.SupplierInvoice;
}

/// <summary>
/// Calculează factura de salvat (A5 4.7, SP-13): valorile liniilor rotunjite prin IPrecisionService, TVA-ul pe cotă și tip (EN 16931) împărțit înapoi pe linii, TVA-ul
/// furnizorului în toleranță (53406), data contabilă în luna deschisă, cursul BNR și scadența.
/// </summary>
public sealed class SupplierInvoiceBuilder(ISupplierInvoiceStore store, IPrecisionService precision, IExchangeRateProvider rates, IPeriodLock periods,
    IPurchaseSettingsProvider settings, ICurrentContext context)
{
    /// <summary>Tipul de operațiune fiscală propus (A5 4.7): furnizorul din UE sau din afara ei, furnizorul inactiv ANAF, altfel cota liniei.</summary>
    public static string ProposeVatType(InvoicePartnerData partner, decimal vatPercent, bool isService)
    {
        if (!string.Equals(partner.CountryCode, "RO", StringComparison.Ordinal))
        {
            return partner.IsEu ? (isService ? "A-IC-S" : "A-IC-B") : "A-IMP";
        }

        return partner.AnafInactive ? "A-NOD" : "A-S" + vatPercent.ToString("0", CultureInfo.InvariantCulture);
    }

    public async Task<InvoicePartnerData> PartnerAsync(int partnerId, CancellationToken ct) =>
        await store.GetPartnerAsync(context.CompanyId, partnerId, ct).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.Conflict, InvoiceErrorCodes.SupplierInvalid, "Furnizorul nu există.");

    /// <summary>Data contabilă (decizia 10): data facturii, dacă luna e deschisă; altfel prima zi a primei luni deschise.</summary>
    public async Task<DateOnly> AccountingDateAsync(DateOnly documentDate, DateOnly? requested, CancellationToken ct)
    {
        if (requested is { } given)
        {
            return given;
        }

        var date = documentDate;
        for (var i = 0; i < 24 && await periods.IsClosedAsync(context.CompanyId, date, ct).ConfigureAwait(false); i++)
        {
            date = new DateOnly(date.Year, date.Month, 1).AddMonths(1);
        }

        return date;
    }

    public async Task<InvoiceSave> BuildAsync(long? id, SupplierInvoiceKind kind, int transactionTypeId, InvoicePartnerData partner, string currency, InvoiceHeaderInput header,
        IReadOnlyList<InvoiceLineDraft> drafts, IReadOnlyList<InvoiceVatInput>? vatInputs, byte[]? rowVersion, CancellationToken ct)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, header.DocumentDate, ct).ConfigureAwait(false)).PerUnit;
        var rateDate = currency == "RON" ? (DateOnly?)null : header.DocumentDate;
        var tolerance = (await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).VatRoundingToleranceRon;

        var lines = drafts.Select((d, i) =>
        {
            var qtyBase = precision.RoundQuantity(d.Qty * d.UomFactor, info);
            var net = precision.RoundAmount(d.Qty * d.UnitPrice * (1m - (d.DiscountPct / 100m)), info);
            return (Number: (short)(i + 1), Draft: d, QtyBase: qtyBase, Net: net, NetRon: currency == "RON" ? net : precision.RoundAmount(net * rate, info));
        }).ToList();

        // TVA-ul pe cotă și tip: calculat pe bază, înlocuit de TVA-ul furnizorului în toleranță, împărțit apoi pe linii după valoare (ultima linie ia restul).
        var vat = new List<InvoiceVatSave>();
        var lineVat = new Dictionary<short, decimal>();
        foreach (var group in lines.GroupBy(l => (l.Draft.VatRateId, l.Draft.VatOperationType)))
        {
            var basis = group.Sum(l => l.Net);
            var calculated = precision.RoundAmount(basis * group.First().Draft.VatPercent / 100m, info);
            var document = vatInputs?.FirstOrDefault(v => v.VatRateId == group.Key.VatRateId
                && (v.VatOperationType is null || string.Equals(v.VatOperationType, group.Key.VatOperationType, StringComparison.Ordinal)))?.VatDocument;
            if (document is { } given && Math.Abs(given - calculated) * rate > tolerance)
            {
                throw new ErpException(ErpErrorKind.Conflict, InvoiceErrorCodes.VatRoundingExceeded,
                    $"TVA-ul de pe factură la cota {group.First().Draft.VatPercent:0.##}% ({given:N2}) diferă de cel calculat ({calculated:N2}) peste toleranța de {tolerance:N2} lei.");
            }

            var amount = document ?? calculated;
            vat.Add(new InvoiceVatSave(group.Key.VatRateId, group.Key.VatOperationType, basis, calculated, document, amount));
            var members = group.ToList();
            var left = amount;
            for (var i = 0; i < members.Count; i++)
            {
                var share = i == members.Count - 1 || basis == 0m ? left : precision.RoundAmount(amount * members[i].Net / basis, info);
                lineVat[members[i].Number] = share;
                left -= share;
            }
        }

        var saved = lines.Select(l =>
        {
            var v = lineVat[l.Number];
            var vatRon = currency == "RON" ? v : precision.RoundAmount(v * rate, info);
            var d = l.Draft;
            return new InvoiceLineSave(l.Number, d.LineKind, d.ItemVariantId, d.UomId, d.UomFactor, d.Qty, l.QtyBase, d.UnitPrice, d.DiscountPct, l.Net, l.NetRon, d.VatRateId,
                d.VatOperationType, d.DeductiblePct, v, vatRon, d.ReceiptVatAmountRon, d.CostCenterId, d.ProjectId, d.SourceDocumentType, d.SourceDocumentId, d.SourceLineId,
                d.Notes, d.AdvanceInvoiceId);
        }).ToList();

        // TVA-ul din antet e cel datorat furnizorului: taxarea inversă (A-AE) se autolichidează, nu se plătește furnizorului.
        var supplierVat = saved.Where(l => l.VatOperationType != "A-AE").ToList();
        var netTotal = saved.Sum(l => l.NetAmount);
        var vatTotal = supplierVat.Sum(l => l.VatAmount);
        var accountingDate = await AccountingDateAsync(header.DocumentDate, header.AccountingDate, ct).ConfigureAwait(false);
        var due = header.DueDate ?? header.DocumentDate.AddDays(partner.PaymentTermDays ?? 30);
        return new InvoiceSave(id, kind, transactionTypeId, partner.PartnerId, header.SupplierDocNo.Trim(), header.DocumentDate, header.ReceivedDate, accountingDate, currency, rate,
            rateDate, partner.VatOnCollection, header.EInvoiceStatus ?? (string.Equals(partner.CountryCode, "RO", StringComparison.Ordinal) ? (byte)5 : (byte)0),
            header.EInvoiceIndexNo, header.SupplierTotalAmount, header.CostCenterId, header.ProjectId, null, null, header.Notes?.Trim(), netTotal, vatTotal,
            saved.Sum(l => l.NetAmountRon), supplierVat.Sum(l => l.VatAmountRon), saved, vat, [new InvoiceScheduleSave(1, due, netTotal + vatTotal)], rowVersion);
    }

    /// <summary>Legăturile INVOICE ale liniilor din surse (una pe linie, cantitatea de bază), în ciornă până la validare.</summary>
    /// <remarks>
    /// Pe linia din NIR legătura consumă cel mult cantitatea recepționată încă nefacturată (MatchData): cantitatea facturată în plus rămâne diferență de potrivire
    /// (A5 4.4), nu consum peste NIR.
    /// </remarks>
    public static IReadOnlyList<LinkRequest> Links(InvoiceSave save, IReadOnlyDictionary<int, long> lineIds, MatchData? data = null)
    {
        var open = data?.Lines.Where(l => l.ReceiptLineId is not null).ToDictionary(l => l.LineId, l => l.ReceiptOpenQtyBase ?? 0m) ?? [];
        return [.. save.Lines.Where(l => l.SourceLineId is not null)
            .Select(l => (Line: l, LineId: lineIds[l.LineNumber]))
            .Select(x => (x.Line, x.LineId, Qty: open.TryGetValue(x.LineId, out var max) ? Math.Min(Math.Abs(x.Line.QtyBase), max) : Math.Abs(x.Line.QtyBase)))
            .Where(x => x.Qty > 0m)
            .Select(x => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, x.Line.SourceDocumentType!, x.Line.SourceDocumentId!.Value,
                x.Line.SourceLineId!.Value, PurchaseConsumptionGroups.Invoice), x.LineId, x.Qty, null, null))];
    }
}

internal sealed class GenerateSupplierInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, InvoiceMatching matching,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateSupplierInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(GenerateSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var rows = await store.GetSourceLinesAsync(companyId, request.Picks, cancellationToken).ConfigureAwait(false);
        if (rows.Count != request.Picks.Count)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu există în firma curentă.");
        }

        var first = rows[0];
        if (rows.Any(r => r.PartnerId != first.PartnerId || r.CurrencyCode.Trim() != first.CurrencyCode.Trim()))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Factura preia surse ale unui singur furnizor și într-o singură monedă.");
        }

        var partner = await builder.PartnerAsync(first.PartnerId, cancellationToken).ConfigureAwait(false);
        var vatPercents = await store.GetVatPercentsAsync([.. rows.Select(r => r.VatRateId).Distinct()], cancellationToken).ConfigureAwait(false);
        var drafts = rows.Select(r =>
        {
            var service = !r.IsStockable;
            var percent = vatPercents[r.VatRateId];
            var type = SupplierInvoiceBuilder.ProposeVatType(partner, percent, service);
            var fromReceipt = r.SourceDocumentType == PurchaseDocumentTypes.GoodsReceipt && !r.AlreadyInvoicedAtReceipt;
            return new InvoiceLineDraft(service ? InvoiceLineKind.Service : InvoiceLineKind.Goods, r.ItemVariantId, r.UomId, r.UomFactor, r.PickQtyBase / r.UomFactor,
                r.UnitPrice, r.DiscountPct, r.VatRateId, percent, type, type == "A-NOD" ? 0m : 100m,
                fromReceipt ? decimal.Round(r.ReceiptVatPerBaseRon * r.PickQtyBase, 2, MidpointRounding.AwayFromZero) : 0m, r.CostCenterId, r.ProjectId, r.SourceDocumentType,
                r.SourceDocumentId, r.SourceLineId, null);
        }).ToList();

        var save = await builder.BuildAsync(null, SupplierInvoiceKind.Invoice, request.TransactionTypeId, partner, first.CurrencyCode.Trim(), request.Header, drafts, null, null,
            cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);

        // Regularizarea avansurilor (A5 4.9): avansurile validate ale comenzilor din spatele liniilor, încă neregularizate, în moneda facturii; fiecare linie (cantitate −1)
        // ia restul avansului, fără să treacă de valoarea liniilor de marfă și servicii.
        var advances = (await store.GetOpenAdvancesAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false))
            .Where(a => a.RemainingNet > 0m && string.Equals(a.CurrencyCode.Trim(), save.CurrencyCode, StringComparison.Ordinal)).ToList();
        if (advances.Count > 0)
        {
            var advancePercents = await store.GetVatPercentsAsync([.. advances.Select(a => a.VatRateId).Distinct()], cancellationToken).ConfigureAwait(false);
            var room = save.NetAmount;
            foreach (var a in advances)
            {
                var amount = Math.Min(a.RemainingNet, room);
                if (amount <= 0m)
                {
                    break;
                }

                drafts.Add(new InvoiceLineDraft(InvoiceLineKind.AdvanceSettlement, a.ItemVariantId, a.UomId, 1m, -1m, amount, 0m, a.VatRateId, advancePercents[a.VatRateId],
                    a.VatOperationType, 100m, 0m, null, null, null, null, null, $"Regularizare avans {a.Number}", a.AdvanceInvoiceId));
                room -= amount;
            }

            save = await builder.BuildAsync(written.Id, SupplierInvoiceKind.Invoice, request.TransactionTypeId, partner, first.CurrencyCode.Trim(), request.Header, drafts, null,
                written.RowVersion, cancellationToken).ConfigureAwait(false);
            written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, written.Id), request.TransactionTypeId,
            SupplierInvoiceBuilder.Links(save, written.LineIds, await store.GetMatchDataAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false)), LinkState.Draft,
            cancellationToken).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var (outcomes, status, _, rowVersion) = await matching.RunAsync(detail, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { Generated = true, save.PartnerId, save.SupplierDocNo, Lines = save.Lines.Count, save.NetAmountRon, MatchStatus = status });
        return new SupplierInvoiceSaved(written.Id, rowVersion ?? detail.Header.RowVersion, InvoiceMatching.Warnings(outcomes));
    }
}

internal sealed class SaveSupplierInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders, IDocumentLinkService links,
    ITransactionTypeService transactions, InvoiceMatching matching, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveSupplierInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(SaveSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var existing = request.Id is { } id ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound() : null;
        // Tranzacția manuală: factura (FF-MAN) sau nota de credit fără sursă (FS-MAN, reducerea comercială primită).
        var requested = existing is null && request.TransactionTypeId is { } tid ? await transactions.GetAsync(tid, cancellationToken).ConfigureAwait(false) : null;
        var kind = existing?.Header.DocKind
            ?? (requested?.DocumentType == PurchaseDocumentTypes.SupplierCreditNote ? SupplierInvoiceKind.CreditNote : SupplierInvoiceKind.Invoice);
        var transaction = existing is null
            ? await ManualTransactions.RequireAsync(transactions, companyId, request.TransactionTypeId, InvoiceDocs.DocumentType(kind), cancellationToken).ConfigureAwait(false)
            : await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var partnerId = existing?.Lines.Any(l => l.SourceLineId is not null) == true ? existing.Header.PartnerId : request.PartnerId;
        var partner = await builder.PartnerAsync(partnerId, cancellationToken).ConfigureAwait(false);
        var currency = (existing is not null && existing.Lines.Any(l => l.SourceLineId is not null) ? existing.Header.CurrencyCode : request.CurrencyCode ?? partner.TermsCurrencyCode
            ?? "RON").Trim().ToUpperInvariant();

        var fresh = request.Lines.Where(l => l.Id is null).ToList();
        if (fresh.Count > 0 && !transaction.AllowManualLines)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", $"Tranzacția {transaction.Code} nu permite linii fără sursă.");
        }

        var data = fresh.Count == 0 ? null : await orders.LoadLineDataAsync(companyId, partner.PartnerId,
            [.. fresh.Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct()], cancellationToken).ConfigureAwait(false);
        var percents = await store.GetVatPercentsAsync([.. request.Lines.Where(l => l.VatRateId is not null).Select(l => l.VatRateId!.Value)
            .Concat(existing?.Lines.Select(l => l.VatRateId) ?? []).Concat(data?.Items.Select(i => i.VatRateId) ?? []).Distinct()], cancellationToken).ConfigureAwait(false);
        var drafts = new List<InvoiceLineDraft>();
        foreach (var input in request.Lines)
        {
            InvoiceLineDraft draft;
            if (input.Id is { } lineId)
            {
                var line = existing?.Lines.FirstOrDefault(l => l.Id == lineId)
                    ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie a facturii nu mai există; reîncărcați factura.");
                var vatRateId = input.VatRateId ?? line.VatRateId;
                var qtyBase = input.Qty * line.UomFactor;
                draft = new InvoiceLineDraft(line.LineKind, line.ItemVariantId, line.UomId, line.UomFactor, input.Qty, input.UnitPrice, input.DiscountPct ?? line.DiscountPct, vatRateId,
                    percents[vatRateId], line.VatOperationType, input.DeductiblePct ?? line.DeductiblePct,
                    line.QtyBase == 0m ? 0m : decimal.Round(line.ReceiptVatAmountRon * Math.Min(qtyBase, line.QtyBase) / line.QtyBase, 2, MidpointRounding.AwayFromZero),
                    input.CostCenterId ?? line.CostCenterId, input.ProjectId ?? line.ProjectId, line.SourceDocumentType, line.SourceDocumentId, line.SourceLineId,
                    input.Notes?.Trim(), line.AdvanceInvoiceId);
            }
            else
            {
                var item = data!.Items.FirstOrDefault(i => i.ItemVariantId == input.ItemVariantId);
                if (item?.FactorToBase is not { } factor || factor <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
                }

                var vatRateId = input.VatRateId ?? item.VatRateId;
                draft = new InvoiceLineDraft(item.IsStockable ? InvoiceLineKind.Goods : InvoiceLineKind.Service, input.ItemVariantId, item.UomId, factor, input.Qty, input.UnitPrice,
                    input.DiscountPct ?? 0m, vatRateId, percents[vatRateId], string.Empty, input.DeductiblePct ?? 100m, 0m, input.CostCenterId ?? request.Header.CostCenterId,
                    input.ProjectId ?? request.Header.ProjectId, null, null, null, input.Notes?.Trim());
            }

            // Tipul de operațiune TVA: propus după furnizor și cotă; altul cere dreptul Purch.Invoice.EditVat (53418).
            var proposed = SupplierInvoiceBuilder.ProposeVatType(partner, draft.VatPercent, draft.LineKind == InvoiceLineKind.Service);
            var chosen = string.IsNullOrWhiteSpace(input.VatOperationType) ? proposed : input.VatOperationType.Trim().ToUpperInvariant();
            if (chosen != proposed && !context.HasPermission(PurchasingPermissions.InvoiceEditVat))
            {
                throw new ErpException(ErpErrorKind.Forbidden, InvoiceErrorCodes.VatTypeLocked, "Schimbarea tipului de operațiune TVA cere dreptul Purch.Invoice.EditVat.");
            }

            drafts.Add(draft with
            {
                // Nota de credit are cantitățile cu minus (A5 4.11), oricum ar fi introduse.
                Qty = kind == SupplierInvoiceKind.CreditNote ? -Math.Abs(draft.Qty) : draft.Qty,
                VatOperationType = chosen,
                DeductiblePct = input.DeductiblePct ?? (chosen == "A-NOD" ? 0m : draft.DeductiblePct),
            });
        }

        var save = await builder.BuildAsync(request.Id, kind, transaction.Id, partner, currency, request.Header, drafts, request.Vat,
            request.RowVersion, cancellationToken).ConfigureAwait(false);

        // Repartizarea pe centre de cost (A5 4.6): lista trimisă o înlocuiește; lipsa ei păstrează repartizarea liniei existente, lista goală o șterge.
        var splits = new List<InvoiceSplitSave>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var input = request.Lines[i];
            var given = input.Splits ?? (input.Id is { } lid && existing?.Splits is { } old
                ? [.. old.Where(x => x.LineId == lid).Select(x => new InvoiceSplitInput(x.CostCenterId, x.ProjectId, x.Pct, x.Amount))]
                : null);
            splits.AddRange(InvoiceControlRules.Splits(save.Lines[i], given, save.ExchangeRate));
        }

        save = save with { Splits = splits };
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        var dest = new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(kind), written.Id);
        var requests = SupplierInvoiceBuilder.Links(save, written.LineIds, await store.GetMatchDataAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false));
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, transaction.Id, requests, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }
        else if (existing is not null)
        {
            await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        }

        var detail = await store.GetAsync(companyId, written.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var (outcomes, status, _, rowVersion) = await matching.RunAsync(detail, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new
        {
            save.PartnerId, save.SupplierDocNo, Lines = save.Lines.Count, save.NetAmountRon, save.VatAmountRon, Splits = splits.Count, MatchStatus = status,
        });
        return new SupplierInvoiceSaved(written.Id, rowVersion ?? detail.Header.RowVersion, InvoiceMatching.Warnings(outcomes));
    }
}

internal sealed class ValidateSupplierInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, INumberSeriesService numbers,
    IPurchaseSettingsProvider settingsProvider, IPurchaseSettingsStore settingsStore, IPeriodLock periods, SourceStateRefresher refresher, InvoiceMatching matching,
    IStockLedger ledger, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<ValidateSupplierInvoice, SupplierInvoiceValidated>
{
    public async Task<SupplierInvoiceValidated> Handle(ValidateSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status is not (SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Factura nu se mai poate valida în starea ei actuală.");
        }

        var partner = await builder.PartnerAsync(h.PartnerId, cancellationToken).ConfigureAwait(false);
        if (!partner.IsActive || !partner.IsSupplier || partner.IsBlocked)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.SupplierInvalid, "Furnizorul este inactiv, nu mai are rolul de furnizor sau e blocat în firmă.");
        }

        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, h.AccountingDate, cancellationToken).ConfigureAwait(false);
        var settings = await settingsProvider.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var warnings = new List<string>();

        // e-Factura (A5 3.5, 9): furnizorul român plătitor de TVA trimite factura prin SPV; fără ea, avertizare sau blocare după DomesticEInvoiceRequired (53410).
        if (string.Equals(partner.CountryCode, "RO", StringComparison.Ordinal) && partner.VatPayer && h.EInvoiceStatus == 5 && settings.DomesticEInvoiceRequired > 0)
        {
            if (settings.DomesticEInvoiceRequired == 2 && !context.HasPermission(PurchasingPermissions.InvoiceValidateWithoutSpv))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.SpvRequired,
                    "Factura unui furnizor român plătitor de TVA nu a fost primită prin e-Factura; validarea cere dreptul Purch.Invoice.ValidateWithoutSpv.");
            }

            warnings.Add("Factura nu a fost primită prin e-Factura (SPV).");
        }

        // Comanda (A1 3.7 RequiresOrder): liniile de marfă fără comandă și fără NIR, după setare — 1 avertizare, 2 blocare (53411).
        if (invoice.Lines.Any(l => l.LineKind == InvoiceLineKind.Goods && l.SourceLineId is null))
        {
            if (settings.RequiresOrder == RequiresOrderPolicy.Block)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.OrderRequired, "O linie de marfă nu are comandă sau NIR; setările firmei cer comanda.");
            }

            if (settings.RequiresOrder == RequiresOrderPolicy.Warn)
            {
                warnings.Add("O linie de marfă nu are comandă sau NIR.");
            }
        }

        // Aprobarea (A5 4.5): fără ea, validarea cere dreptul de urgență (53409); factura validată așa intră în aprobare și rămâne blocată la plată până la aprobare.
        var approvalPending = InvoiceControlRules.ApprovalRequired(invoice, settings) && h.ApprovalStatus != 2;
        if (approvalPending)
        {
            if (!context.HasPermission(PurchasingPermissions.InvoiceValidateBeforeApproval))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.ApprovalRequired, h.ApprovalStatus == 1
                    ? "Factura este în aprobare; validarea înainte de aprobare cere dreptul Purch.Invoice.ValidateBeforeApproval."
                    : $"Factura fără comandă peste {settings.InvoiceApprovalWithoutOrderAboveRon:N2} lei cere aprobare înainte de validare.");
            }

            if (h.ApprovalStatus != 1)
            {
                await store.ApprovalAsync(companyId, h.Id, 1, null, null, context.UserId, cancellationToken).ConfigureAwait(false);
            }

            warnings.Add("Factura a fost validată înainte de aprobare; plata rămâne blocată până la aprobare.");
        }

        // Potrivirea finală (A5 4.4): diferențele peste toleranță blochează plata după PaymentBlockOnDifferences.
        var (outcomes, matchStatus, matchData, _) = await matching.RunAsync(invoice, cancellationToken).ConfigureAwait(false);
        warnings.AddRange(InvoiceMatching.Warnings(outcomes));
        var blockReason = InvoiceControlRules.BlockReason(settings, matchStatus, (invoice.Matches ?? []).Select(m => m.Decision), approvalPending, null);

        await settingsStore.EnsureAsync(companyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var documentType = h.DocKind == SupplierInvoiceKind.CreditNote ? PurchaseDocumentTypes.SupplierCreditNote : PurchaseDocumentTypes.SupplierInvoice;
        var number = (await numbers.NextAsync(companyId, documentType, h.AccountingDate, cancellationToken).ConfigureAwait(false)).Formatted;
        await store.ValidateAsync(companyId, h.Id, number, OrderDays.Today(time), blockReason, context.UserId, cancellationToken).ConfigureAwait(false);

        // Diferențele de preț în toleranță se acceptă automat: o corecție CA mică, grupată pe factură, pe rândurile de urmărire ale NIR-urilor.
        var tolerance = InvoiceControlRules.ToleranceTargets(outcomes, matchData.Tracking);
        if (tolerance.Count > 0)
        {
            await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(companyId, InboundCostSourceKind.InvoicePriceDifference, h.Id, h.AccountingDate,
                tolerance.Sum(t => t.ManualAmountRon ?? 0m), AllocationBasis.Manual, tolerance, true), cancellationToken).ConfigureAwait(false);
        }

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(h.DocKind), h.Id);
        await links.ActivateAsync(dest, cancellationToken).ConfigureAwait(false);
        var sources = invoice.Lines.Where(l => l.SourceDocumentType is not null).Select(l => (l.SourceDocumentType!, l.SourceDocumentId!.Value)).Distinct().ToList();
        await refresher.RefreshAsync(sources, null, cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await outbox.EnqueueAsync(SupplierInvoiceRules.ToEvent(validated, number, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);

        // Nota de credit din factură (FS-FF) închide diferențele „notă de credit cerută” ale facturilor sursă și le deblochează plata, dacă nu mai rămâne alt motiv.
        foreach (var sourceInvoice in invoice.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(l => l.SourceDocumentId!.Value).Distinct())
        {
            await CreditNoteRules.CloseRequestsAsync(store, settings, outbox, context, sourceInvoice, number, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.SupplierInvoice", h.Id, new { Number = number, validated.Header.TotalAmountRon, Warnings = warnings.Count, MatchStatus = matchStatus, blockReason });
        return new SupplierInvoiceValidated(h.Id, number, validated.Header.TotalAmountRon, validated.Header.PaymentBlockReason, warnings, validated.Header.RowVersion);
    }
}

internal sealed class CancelSupplierInvoiceHandler(ISupplierInvoiceStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<CancelSupplierInvoice, bool>
{
    public async Task<bool> Handle(CancelSupplierInvoice request, CancellationToken cancellationToken)
    {
        var invoice = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await store.CancelAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(invoice.Header.DocKind), request.Id), cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.Id, new { Cancelled = true });
        return true;
    }
}

/// <summary>Blocul contabil și evenimentul facturii (A5 4.10, 5.1; aliniat cu modelul FacturaFurnizorValidata din C2).</summary>
public static class SupplierInvoiceRules
{
    /// <summary>
    /// Componentele facturii: „Total” = datoria la furnizor (401); „Net” = cheltuiala serviciilor (cu partea nedeductibilă a TVA-ului); „Vat” = TVA-ul deductibil datorat
    /// furnizorului (4426, sau 4428 la TVA la încasare); „GoodsReceived” = marfa trecută prin 408 (valoarea netă de pe factură plus TVA-ul pus de NIR pe 4428);
    /// „VatReceived” = TVA-ul NIR-ului mutat de pe 4428 pe 4426 (nu la TVA la încasare); pentru taxarea inversă internă (A-AE) „VatReverse” = 4426 / 4427, iar
    /// „ReceiptVatCancel” anulează TVA-ul pus de NIR (408 / 4428), fiindcă furnizorul nu-l facturează.
    /// </summary>
    public static AccountingPayload Accounting(SupplierInvoiceDetail invoice, string number)
    {
        var h = invoice.Header;
        var components = new List<AccountingComponent>();
        var allReverse = invoice.Lines.All(l => l.VatOperationType == "A-AE");
        decimal total = 0m, totalRon = 0m;
        foreach (var line in invoice.Lines)
        {
            AccountingComponent Component(string name, decimal amount, decimal amountRon) => new(name, amount, amountRon)
            {
                PartnerId = h.PartnerId, ItemId = line.ItemId, CostCenterId = line.CostCenterId ?? h.CostCenterId, ProjectId = line.ProjectId ?? h.ProjectId,
                VatRateCode = line.VatRateCode, VatCategory = line.VatOperationType == "A-AE" ? "AE" : "S",
                SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            decimal Doc(decimal ron) => h.ExchangeRate == 1m ? ron : decimal.Round(ron / h.ExchangeRate, 2, MidpointRounding.AwayFromZero);
            var reverse = line.VatOperationType == "A-AE";
            var deductible = decimal.Round(line.VatAmount * line.DeductiblePct / 100m, 2, MidpointRounding.AwayFromZero);
            var deductibleRon = decimal.Round(line.VatAmountRon * line.DeductiblePct / 100m, 2, MidpointRounding.AwayFromZero);
            var supplierVat = reverse ? 0m : line.VatAmount;
            var supplierVatRon = reverse ? 0m : line.VatAmountRon;
            total += line.NetAmount + supplierVat;
            totalRon += line.NetAmountRon + supplierVatRon;

            // Reducerea comercială fără legătură pe livrări (FS-MAN, A5 4.11): 401 = 609, cu TVA-ul stornat; stornarea internă rămâne oglinda facturii.
            var rebate = h.DocKind == SupplierInvoiceKind.CreditNote && !h.IsInternalReversal && line.SourceLineId is null
                && line.LineKind != InvoiceLineKind.AdvanceSettlement;
            if (rebate)
            {
                var nonDeductible = reverse ? 0m : line.VatAmount - deductible;
                var nonDeductibleRon = reverse ? 0m : line.VatAmountRon - deductibleRon;
                components.Add(Component("Rebate", -(line.NetAmount + nonDeductible), -(line.NetAmountRon + nonDeductibleRon)));
                if (!reverse && deductibleRon != 0m)
                {
                    components.Add(Component("Vat", deductible, deductibleRon));
                }
            }
            else if (line.LineKind == InvoiceLineKind.AdvanceSettlement)
            {
                // Avansul (A5 4.9): 409 = 401 pe factura de avans, cu minus pe regularizarea din factura finală; TVA-ul avansului se deduce și se stornează la fel.
                components.Add(Component("Advance", line.NetAmount, line.NetAmountRon));
                if (!reverse && line.VatAmountRon != 0m)
                {
                    components.Add(Component("Vat", line.VatAmount, line.VatAmountRon));
                }
            }
            else if (line.LineKind == InvoiceLineKind.Goods)
            {
                var receiptVat = line.ReceiptVatAmountRon;
                if (reverse)
                {
                    components.Add(Component("GoodsReceived", line.NetAmount, line.NetAmountRon));
                    if (receiptVat != 0m)
                    {
                        components.Add(Component("ReceiptVatCancel", Doc(receiptVat), receiptVat));
                    }
                }
                else
                {
                    components.Add(Component("GoodsReceived", line.NetAmount + Doc(receiptVat), line.NetAmountRon + receiptVat));
                    if (receiptVat != 0m && !h.IsVatOnCollection)
                    {
                        components.Add(Component("VatReceived", Doc(receiptVat), receiptVat));
                    }

                    if (line.VatAmountRon - receiptVat != 0m)
                    {
                        components.Add(Component("Vat", line.VatAmount - Doc(receiptVat), line.VatAmountRon - receiptVat));
                    }
                }
            }
            else
            {
                // Serviciu sau cheltuială: partea nedeductibilă a TVA-ului merge pe cheltuială (A5 4.7, DeductiblePct).
                var nonDeductible = reverse ? 0m : line.VatAmount - deductible;
                var nonDeductibleRon = reverse ? 0m : line.VatAmountRon - deductibleRon;
                var parts = (invoice.Splits ?? []).Where(s => s.LineId == line.Id).ToList();
                if (parts.Count == 0 || line.NetAmountRon == 0m)
                {
                    components.Add(Component("Net", line.NetAmount + nonDeductible, line.NetAmountRon + nonDeductibleRon));
                }
                else
                {
                    // Repartizarea (A5 4.6): cheltuiala pe fiecare centru de cost sau proiect, după valoarea în lei a părții; ultima parte ia restul.
                    decimal leftDoc = line.NetAmount + nonDeductible, leftRon = line.NetAmountRon + nonDeductibleRon;
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var last = i == parts.Count - 1;
                        var ratio = parts[i].AmountRon / line.NetAmountRon;
                        var ron = last ? leftRon : decimal.Round((line.NetAmountRon + nonDeductibleRon) * ratio, 2, MidpointRounding.AwayFromZero);
                        var doc = last ? leftDoc : decimal.Round((line.NetAmount + nonDeductible) * ratio, 2, MidpointRounding.AwayFromZero);
                        components.Add(Component("Net", doc, ron) with
                        {
                            CostCenterId = parts[i].CostCenterId ?? line.CostCenterId ?? h.CostCenterId, ProjectId = parts[i].ProjectId ?? line.ProjectId ?? h.ProjectId,
                        });
                        leftRon -= ron;
                        leftDoc -= doc;
                    }
                }

                if (!reverse && deductibleRon != 0m)
                {
                    components.Add(Component("Vat", deductible, deductibleRon));
                }
            }

            if (reverse && line.VatAmountRon != 0m)
            {
                components.Add(Component(allReverse ? "Vat" : "VatReverse", line.VatAmount, line.VatAmountRon));
            }
        }

        components.Add(new AccountingComponent("Total", total, totalRon) { PartnerId = h.PartnerId, CostCenterId = h.CostCenterId, ProjectId = h.ProjectId });
        var flags = new List<string> { "Supplier" };
        if (h.IsVatOnCollection)
        {
            flags.Add("VatOnCollection");
        }

        if (allReverse)
        {
            flags.Add("ReverseCharge");
        }

        return new AccountingPayload(FacturaFurnizorValidata.DocumentType, number, h.DocumentDate, h.AccountingDate, h.CurrencyCode, h.ExchangeRate, flags, components)
        {
            SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId, IsReversal = h.DocKind == SupplierInvoiceKind.CreditNote,
            ReversedDocumentId = h.ReversedInvoiceId,
        };
    }

    public static FacturaFurnizorValidata ToEvent(SupplierInvoiceDetail invoice, string number, int companyId, Guid correlationId)
    {
        var h = invoice.Header;
        return new FacturaFurnizorValidata(h.Id, h.PartnerId, number, h.DocumentDate, h.AccountingDate, h.CurrencyCode, h.ExchangeRate, h.TotalAmount, h.TotalAmountRon,
            h.VatAmount, h.VatAmountRon, h.IsVatOnCollection, h.DocKind == SupplierInvoiceKind.CreditNote, h.ReversedInvoiceId, h.DocKind == SupplierInvoiceKind.Advance,
            [.. invoice.Schedule.Select(s => new InvoiceDueDate(s.DueDate, s.Amount))], h.CostCenterId, h.ProjectId, (EInvoiceStatus)h.EInvoiceStatus, h.EInvoiceIndexNo)
        {
            Accounting = Accounting(invoice, number), CompanyId = companyId, CorrelationId = correlationId, IsBlockedForPayment = h.PaymentBlockReason is not null,
        };
    }
}
