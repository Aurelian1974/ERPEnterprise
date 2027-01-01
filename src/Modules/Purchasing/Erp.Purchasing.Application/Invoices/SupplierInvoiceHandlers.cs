using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Import;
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

internal sealed class SearchSupplierInvoicesHandler(ISupplierInvoiceStore store, ICurrentContext context)
    : IQueryHandler<SearchSupplierInvoices, CostSourcePage<SupplierInvoiceRow>>
{
    public Task<CostSourcePage<SupplierInvoiceRow>> Handle(SearchSupplierInvoices request, CancellationToken cancellationToken) =>
        store.RegisterAsync(context.CompanyId, request.Status, request.BlockedOnly, CostSources.Of(request), cancellationToken);
}

internal sealed class GetSupplierInvoiceHandler(ISupplierInvoiceStore store, ICurrentContext context) : IQueryHandler<GetSupplierInvoice, SupplierInvoiceDetail>
{
    public async Task<SupplierInvoiceDetail> Handle(GetSupplierInvoice request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
}

/// <summary>
/// O linie de calculat: ce vine din sursă sau din utilizator, înainte de valori și de TVA. <c>KnownQtyBase</c> și <c>KnownNetAmount</c>: cantitatea de bază și valoarea știute
/// dinainte, luate întocmai (R219); null = se socotesc din cantitatea, prețul și reducerea liniei.
/// </summary>
public sealed record InvoiceLineDraft(InvoiceLineKind LineKind, int ItemVariantId, int UomId, decimal UomFactor, decimal Qty, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType,
    long? SourceDocumentId, long? SourceLineId, string? Notes, long? AdvanceInvoiceId = null, byte NonStockAssetKind = 0, decimal ReceiptNetAmountRon = 0m,
    decimal? KnownQtyBase = null, decimal? KnownNetAmount = null)
{
    public decimal QtyBase(PrecisionInfo precision) => KnownQtyBase ?? PrecisionRounding.Quantity(Qty * UomFactor, precision);
}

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
    IPurchaseSettingsProvider settings, ITransactionTypeService transactions, IWarehouseLookup warehouses, ICurrentContext context)
{
    /// <summary>
    /// Tipul de operațiune fiscală propus (A5 4.7): furnizorul din UE sau din afara ei, taxarea inversă internă (<paramref name="reverseCharge"/>, din e-Factura),
    /// furnizorul inactiv ANAF, altfel cota liniei.
    /// </summary>
    public static string ProposeVatType(InvoicePartnerData partner, decimal vatPercent, bool isService, bool reverseCharge = false)
    {
        if (!string.Equals(partner.CountryCode, "RO", StringComparison.Ordinal))
        {
            return partner.IsEu ? (isService ? "A-IC-S" : "A-IC-B") : "A-IMP";
        }

        if (reverseCharge)
        {
            return "A-AE";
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
        IReadOnlyList<InvoiceLineDraft> drafts, IReadOnlyList<InvoiceVatInput>? vatInputs, byte[]? rowVersion, CancellationToken ct,
        (decimal Rate, DateOnly? RateDate)? correctedInvoiceRate = null, bool? correctedOnCollection = null)
    {
        if (header.WarehouseId is not null)
        {
            var transaction = await transactions.GetAsync(transactionTypeId, ct).ConfigureAwait(false);
            if (!string.Equals(transaction.Behavior, InvoiceReceiptService.Behavior, StringComparison.Ordinal))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", $"Gestiunea se alege numai pe factura cu recepție; tranzacția {transaction.Code} nu face NIR-ul.");
            }

            await ReceiptWarehouses.EnsureOfCompanyAsync(warehouses, context.CompanyId, [header.WarehouseId], ct).ConfigureAwait(false);
        }

        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        // Nota de credit din factură (FS-FF) ia cursul facturii corectate, nu al zilei ei (R210): altfel aceeași marfă ar avea altă valoare în lei la întoarcere.
        var rate = currency == "RON" ? 1m
            : correctedInvoiceRate?.Rate ?? (await rates.GetRateAsync(currency, header.DocumentDate, ct).ConfigureAwait(false)).PerUnit;
        var rateDate = currency == "RON" ? (DateOnly?)null : correctedInvoiceRate is { } corrected ? corrected.RateDate : header.DocumentDate;
        var tolerance = (await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).VatRoundingToleranceRon;

        var lines = drafts.Select((d, i) =>
        {
            var net = precision.RoundAmount(d.KnownNetAmount ?? (d.Qty * d.UnitPrice * (1m - (d.DiscountPct / 100m))), info);
            return (Number: (short)(i + 1), Draft: d, QtyBase: d.QtyBase(info), Net: net, NetRon: currency == "RON" ? net : precision.RoundAmount(net * rate, info));
        }).ToList();

        // TVA-ul pe cotă și tip: calculat pe bază, înlocuit de TVA-ul furnizorului în toleranță, împărțit apoi pe linii după valoare (ultima linie ia restul).
        var vat = new List<InvoiceVatSave>();
        var lineVat = new Dictionary<short, decimal>();
        foreach (var group in lines.GroupBy(l => (l.Draft.VatRateId, l.Draft.VatOperationType)))
        {
            var basis = group.Sum(l => l.Net);
            // Importul din afara UE (A6 4.1.1): fără TVA pe factură; TVA-ul de import se stabilește în vamă, pe DVI.
            var calculated = group.Key.VatOperationType == IntraEuVatRules.Import ? 0m : precision.RoundAmount(basis * group.First().Draft.VatPercent / 100m, info);
            var document = vatInputs?.FirstOrDefault(v => v.VatRateId == group.Key.VatRateId
                && (v.VatOperationType is null || string.Equals(v.VatOperationType, group.Key.VatOperationType, StringComparison.Ordinal)))?.VatDocument;
            if (document is { } given && Math.Abs(given - calculated) * rate > tolerance)
            {
                throw new ErpException(ErpErrorKind.Conflict, InvoiceErrorCodes.VatRoundingExceeded,
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"TVA-ul de pe factură la cota {group.First().Draft.VatPercent:0.##}% ({given:N2}) diferă de cel calculat ({calculated:N2}) peste toleranța de {tolerance:N2} lei."));
            }

            var amount = document ?? calculated;
            vat.Add(new InvoiceVatSave(group.Key.VatRateId, group.Key.VatOperationType, basis, calculated, document, amount));
            var members = group.ToList();
            if (members.Any(m => m.Net > 0m) && members.Any(m => m.Net < 0m))
            {
                // Linii cu semne diferite la aceeași cotă (avansul regularizat din factura finală): împărțirea după valoare nu ține când baza e mică sau 0, deci
                // fiecare linie are TVA-ul ei, iar diferența față de total rămâne pe linia cu valoarea cea mai mare (R209).
                foreach (var m in members)
                {
                    lineVat[m.Number] = group.Key.VatOperationType == IntraEuVatRules.Import ? 0m : precision.RoundAmount(m.Net * m.Draft.VatPercent / 100m, info);
                }

                lineVat[members.MaxBy(m => Math.Abs(m.Net)).Number] += amount - members.Sum(m => lineVat[m.Number]);
                continue;
            }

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
                d.Notes, d.AdvanceInvoiceId, d.NonStockAssetKind, d.ReceiptNetAmountRon);
        }).ToList();

        // TVA-ul din antet e cel datorat furnizorului: taxarea inversă (A-AE) se autolichidează, nu se plătește furnizorului.
        var supplierVat = saved.Where(l => !IntraEuVatRules.ReverseChargeTypes.Contains(l.VatOperationType)).ToList();
        var netTotal = saved.Sum(l => l.NetAmount);
        var vatTotal = supplierVat.Sum(l => l.VatAmount);
        var accountingDate = await AccountingDateAsync(header.DocumentDate, header.AccountingDate, ct).ConfigureAwait(false);
        var due = header.DueDate ?? header.DocumentDate.AddDays(partner.PaymentTermDays ?? 30);
        return new InvoiceSave(id, kind, transactionTypeId, partner.PartnerId, header.SupplierDocNo.Trim(), header.DocumentDate, header.ReceivedDate, accountingDate, currency, rate,
            rateDate, correctedOnCollection ?? partner.VatOnCollection, header.EInvoiceStatus ?? (string.Equals(partner.CountryCode, "RO", StringComparison.Ordinal) ? (byte)5 : (byte)0),
            header.EInvoiceIndexNo, header.SupplierTotalAmount, header.CostCenterId, header.ProjectId, header.WarehouseId, null, header.Notes?.Trim(), netTotal, vatTotal,
            saved.Sum(l => l.NetAmountRon), supplierVat.Sum(l => l.VatAmountRon), saved, vat, [new InvoiceScheduleSave(1, due, netTotal + vatTotal)], rowVersion);
    }

    /// <summary>Legăturile INVOICE ale liniilor din surse (una pe linie, cantitatea de bază), în ciornă până la validare.</summary>
    /// <remarks>
    /// Pe linia din NIR legătura consumă cel mult cantitatea recepționată încă nefacturată (MatchData): cantitatea facturată în plus rămâne diferență de potrivire
    /// (A5 4.4), nu consum peste NIR. Nota de reducere de preț (R212) nu creditează cantitate, deci nu consumă liniile facturii: rămân de creditat întregi.
    /// </remarks>
    public static IReadOnlyList<LinkRequest> Links(InvoiceSave save, IReadOnlyDictionary<int, long> lineIds, MatchData? data = null)
    {
        if (save.CreditReason == CreditNoteReason.PriceRebate)
        {
            return [];
        }

        var open = data?.Lines.Where(l => l.ReceiptLineId is not null).ToDictionary(l => l.LineId, l => l.ReceiptOpenQtyBase ?? 0m) ?? [];
        return [.. save.Lines.Where(l => l.SourceLineId is not null)
            .Select(l => (Line: l, LineId: lineIds[l.LineNumber]))
            .Select(x => (x.Line, x.LineId, Qty: open.TryGetValue(x.LineId, out var max) ? Math.Min(Math.Abs(x.Line.QtyBase), max) : Math.Abs(x.Line.QtyBase)))
            .Where(x => x.Qty > 0m)
            .Select(x => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, x.Line.SourceDocumentType!, x.Line.SourceDocumentId!.Value,
                x.Line.SourceLineId!.Value, PurchaseConsumptionGroups.Invoice), x.LineId, x.Qty, null, null))];
    }
}

internal sealed class GenerateSupplierInvoiceHandler(SupplierInvoiceGenerator generator, IAuditScope audit)
    : ICommandHandler<GenerateSupplierInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(GenerateSupplierInvoice request, CancellationToken cancellationToken)
    {
        var saved = await generator.GenerateAsync(request.TransactionTypeId, request.Picks, request.Header, null, null, null, null, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", saved.Id, new { Generated = true, Lines = request.Picks.Count, request.Header.SupplierDocNo });
        return saved;
    }
}

internal sealed class SaveSupplierInvoiceHandler(ISupplierInvoiceStore store, IPurchaseDocumentLock documents, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders,
    IDocumentLinkService links, ITransactionTypeService transactions, InvoiceMatching matching, InvoiceTradeService trade, AssetLineKinds kinds,
    AssetLineRegister register, PriceRebates rebates, IPrecisionService precision, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSupplierInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(SaveSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        if (request.Id is { } draftId)
        {
            // Ciorna și sursele ei înaintea numărului documentului furnizorului, în aceeași ordine ca la validare și la stornare (SP-16, R210).
            await documents.LockAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, draftId, cancellationToken, withOrders: true).ConfigureAwait(false);
        }

        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var existing = request.Id is { } id ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound() : null;
        // Tranzacția manuală: factura (FF-MAN) sau nota de credit fără sursă (FS-MAN, reducerea comercială primită).
        var requested = existing is null && request.TransactionTypeId is { } tid ? await transactions.GetForCompanyAsync(tid, companyId, cancellationToken).ConfigureAwait(false) : null;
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
        // Nota de credit are cantitățile cu minus (A5 4.11), oricum ar fi introduse.
        decimal Signed(decimal qty) => kind == SupplierInvoiceKind.CreditNote ? -Math.Abs(qty) : qty;
        foreach (var input in request.Lines)
        {
            InvoiceLineDraft draft;
            if (input.Id is { } lineId)
            {
                var line = existing?.Lines.FirstOrDefault(l => l.Id == lineId)
                    ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie a facturii nu mai există; reîncărcați factura.");
                var vatRateId = input.VatRateId ?? line.VatRateId;
                // Linia nemodificată își păstrează cantitatea de bază și valoarea (R219).
                draft = InvoiceLineQuantity.Saved(new InvoiceLineDraft(line.LineKind, line.ItemVariantId, line.UomId, line.UomFactor, Signed(input.Qty), input.UnitPrice,
                    input.DiscountPct ?? line.DiscountPct, vatRateId, percents[vatRateId], line.VatOperationType, input.DeductiblePct ?? line.DeductiblePct, 0m,
                    input.CostCenterId ?? line.CostCenterId, input.ProjectId ?? line.ProjectId, line.SourceDocumentType, line.SourceDocumentId, line.SourceLineId,
                    input.Notes?.Trim(), line.AdvanceInvoiceId, input.NonStockAssetKind ?? line.NonStockAssetKind), line);
                var qtyBase = draft.QtyBase(amounts);
                draft = draft with
                {
                    ReceiptVatAmountRon = line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.ReceiptVatAmountRon * Math.Min(qtyBase, line.QtyBase) / line.QtyBase, amounts),
                    ReceiptNetAmountRon = line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.ReceiptNetAmountRon * Math.Min(qtyBase, line.QtyBase) / line.QtyBase, amounts),
                };
            }
            else
            {
                var item = data!.Items.FirstOrDefault(i => i.ItemVariantId == input.ItemVariantId);
                if (item?.FactorToBase is not { } factor || factor <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
                }

                var vatRateId = input.VatRateId ?? item.VatRateId;
                draft = new InvoiceLineDraft(Settings.ItemLineKinds.Propose(item.IsStockable, item.InvoiceLineKind, percents[vatRateId]), input.ItemVariantId, item.UomId, factor, Signed(input.Qty), input.UnitPrice,
                    input.DiscountPct ?? 0m, vatRateId, percents[vatRateId], string.Empty, input.DeductiblePct ?? 100m, 0m, input.CostCenterId ?? request.Header.CostCenterId,
                    input.ProjectId ?? request.Header.ProjectId, null, null, null, input.Notes?.Trim(), NonStockAssetKind: input.NonStockAssetKind ?? 0);
            }

            // Tipul de operațiune TVA: propus după furnizor și cotă; altul cere dreptul Purch.Invoice.EditVat (53418). Taxarea inversă internă nu se vede din cotă, deci
            // linia care o are deja (din e-Factura, R303) o păstrează.
            var before = existing?.Lines.FirstOrDefault(l => l.Id == input.Id);
            var proposed = SupplierInvoiceBuilder.ProposeVatType(partner, draft.VatPercent, Settings.ItemLineKinds.IsService(draft.LineKind),
                string.Equals(before?.VatOperationType, "A-AE", StringComparison.Ordinal));
            var chosen = string.IsNullOrWhiteSpace(input.VatOperationType) ? proposed : input.VatOperationType.Trim().ToUpperInvariant();
            // Nota pe linia de imobilizare ia mai jos TVA-ul facturii, deci tipul din cerere nu schimbă nimic și nu cere dreptul. Felul e cel salvat, luat de pe linia
            // facturii (WithAssetLine), nu cel din cerere: altfel o linie obișnuită ar ocoli dreptul numindu-se imobilizare.
            var fromAsset = before is { NonStockAssetKind: > 0, SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice };
            if (!fromAsset && chosen != proposed && !context.HasPermission(PurchasingPermissions.InvoiceEditVat))
            {
                throw new ErpException(ErpErrorKind.Forbidden, InvoiceErrorCodes.VatTypeLocked, "Schimbarea tipului de operațiune TVA cere dreptul Purch.Invoice.EditVat.");
            }

            drafts.Add(draft with
            {
                VatOperationType = chosen,
                DeductiblePct = input.DeductiblePct ?? (chosen == "A-NOD" ? 0m : draft.DeductiblePct),
            });
        }

        var correctedInvoices = new Dictionary<long, SupplierInvoiceDetail>();
        async Task<SupplierInvoiceDetail> CorrectedAsync(long invoiceId) => correctedInvoices.TryGetValue(invoiceId, out var known) ? known
            : correctedInvoices[invoiceId] = await store.GetAsync(companyId, invoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();

        // Motivul și limitele pe cantitate ale notei de credit (R210, livrarea 2), la fiecare salvare; motivul netrimis rămâne cel al documentului.
        CreditNoteReason? creditReason = null;
        if (kind == SupplierInvoiceKind.CreditNote && existing?.Header.IsInternalReversal != true)
        {
            PriceRebateRules.EnsureReasonKept(existing, request.Header.CreditReason);
            var quantities = await store.GetCreditContextAsync(companyId, CreditNoteRules.Sources(drafts.Select(d => (d.SourceDocumentType, d.SourceLineId))), request.Id,
                cancellationToken).ConfigureAwait(false);
            var reason = request.Header.CreditReason ?? existing?.Header.CreditReason;
            var uncredited = await CreditNoteRules.UncreditedAsync(links, reason == CreditNoteReason.PriceRebate ? [] : drafts, existing, cancellationToken).ConfigureAwait(false);
            var creditLines = new List<CreditNoteLine>();
            for (var i = 0; i < drafts.Count; i++)
            {
                var draft = CreditNoteRules.WithAssetLine(drafts[i], quantities);
                var isPart = false;
                // Linia reducerii de preț e o valoare, nu o cantitate creditată (R212): rămâne −1 × reducerea.
                if (reason != CreditNoteReason.PriceRebate)
                {
                    var invoiceLine = draft is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, SourceDocumentId: { } creditedId }
                        ? (await CorrectedAsync(creditedId).ConfigureAwait(false)).Lines.FirstOrDefault(l => l.Id == draft.SourceLineId) : null;
                    draft = CreditNoteRules.WithExactQty(draft, reason, quantities, uncredited, invoiceLine, amounts);
                    isPart = invoiceLine is not null && !InvoiceLineQuantity.IsWhole(draft, invoiceLine);
                }

                drafts[i] = draft;
                creditLines.Add(new CreditNoteLine(draft.SourceDocumentType, draft.SourceLineId, draft.QtyBase(amounts), draft.UnitPrice, draft.DiscountPct, draft.NonStockAssetKind,
                    isPart));
            }

            creditReason = CreditNoteRules.Check(reason, creditLines, quantities);
            await rebates.CheckQuantitiesAsync(creditReason, creditLines, quantities, request.Id, cancellationToken).ConfigureAwait(false);
            await register.EnsureFreeAsync(CreditNoteRules.AssetLines(quantities), "salvați nota de credit", cancellationToken).ConfigureAwait(false);
            drafts = [.. drafts.Select(d => CreditNoteRules.WithReceiptAmounts(d, creditReason, quantities))];
        }

        // Nota de credit din factură ia cursul (R210) și regimul de TVA la încasare (R160) al facturilor corectate, nu pe cele de azi ale furnizorului. Se citesc de pe
        // facturile liniilor rămase la fiecare salvare: și ciorna generată înaintea regulii ajunge la ele, iar factura ale cărei linii s-au scos nu mai contează.
        (decimal Rate, DateOnly? RateDate)? correctedRate = null;
        bool? correctedOnCollection = null;
        if (existing?.Header is { DocKind: SupplierInvoiceKind.CreditNote, IsInternalReversal: false, ReversedInvoiceId: { } correctedId })
        {
            var linked = drafts.Where(d => d.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(d => d.SourceDocumentId!.Value).Distinct().ToList();
            foreach (var invoiceId in linked.Count > 0 ? linked : [correctedId])
            {
                var corrected = (await CorrectedAsync(invoiceId).ConfigureAwait(false)).Header;
                correctedRate ??= currency == "RON" ? null : (corrected.ExchangeRate, corrected.ExchangeRateDate);
                correctedOnCollection = correctedOnCollection == true || corrected.IsVatOnCollection;
            }
        }

        var header = request.Header with { WarehouseId = request.Header.WarehouseId ?? existing?.Header.WarehouseId };
        var save = await builder.BuildAsync(request.Id, kind, transaction.Id, partner, currency, header, drafts, request.Vat,
            request.RowVersion, cancellationToken, correctedRate, correctedOnCollection).ConfigureAwait(false);

        if (creditReason == CreditNoteReason.PriceRebate)
        {
            await rebates.CheckAsync([.. save.Lines.Where(l => l.SourceLineId is not null).Select(PriceRebateRules.Amount)],
                request.Id, cancellationToken).ConfigureAwait(false);
        }

        // Propunerea liniei de imobilizare (02.15 M2.4b): pe liniile noi de serviciu ale facturii, fără felul ales de utilizator, din profilul articolului și prag.
        if (kind == SupplierInvoiceKind.Invoice)
        {
            var lines = save.Lines.ToList();
            for (var i = 0; i < request.Lines.Count; i++)
            {
                var input = request.Lines[i];
                var line = lines[i];
                if (input.Id is not null || input.NonStockAssetKind is not null || line.LineKind != InvoiceLineKind.Service || line.QtyBase <= 0m)
                {
                    continue;
                }

                var itemId = data!.Items.First(x => x.ItemVariantId == input.ItemVariantId).ItemId;
                var proposed = await kinds.ProposeAsync(request.Header.DocumentDate, itemId, line.NetAmountRon / line.QtyBase, line.ProjectId ?? request.Header.ProjectId,
                    cancellationToken).ConfigureAwait(false);
                if (proposed > 0)
                {
                    lines[i] = line with { NonStockAssetKind = proposed };
                }
            }

            save = save with { Lines = lines };
        }

        // Repartizarea pe centre de cost (A5 4.6): lista trimisă o înlocuiește; lipsa ei păstrează repartizarea liniei existente, lista goală o șterge.
        var splits = new List<InvoiceSplitSave>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var input = request.Lines[i];
            var given = input.Splits ?? (input.Id is { } lid && existing?.Splits is { } old
                ? [.. old.Where(x => x.LineId == lid).Select(x => new InvoiceSplitInput(x.CostCenterId, x.ProjectId, x.Pct, x.Amount))]
                : null);

            // Linia de imobilizare scade 231 pe aceleași centre de cost și proiecte ca factura, orice repartizare ar trimite cererea (R214).
            if (drafts[i] is { NonStockAssetKind: > 0, SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, SourceDocumentId: { } assetInvoiceId, SourceLineId: { } assetLineId })
            {
                given = CreditNoteRules.SplitsOf(await CorrectedAsync(assetInvoiceId).ConfigureAwait(false), assetLineId, save.Lines[i].NetAmount, amounts);
            }

            // Nota de credit din factură (R210): părțile pe sume păstrate nu mai dau valoarea liniei după o cantitate sau un preț schimbat, deci se
            // recalculează din repartizarea liniei de factură corectate, în proporția valorii noi. Repartizarea trimisă în cerere rămâne cum e trimisă.
            else if (input.Splits is null && given is { Count: > 0 } && given[0].Pct is null && given.Sum(x => x.Amount ?? 0m) != save.Lines[i].NetAmount
                && existing!.Header is { DocKind: SupplierInvoiceKind.CreditNote, IsInternalReversal: false }
                && drafts[i] is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, SourceDocumentId: { } sourceId, SourceLineId: { } sourceLineId })
            {
                var recalculated = CreditNoteRules.SplitsOf(await CorrectedAsync(sourceId).ConfigureAwait(false), sourceLineId, save.Lines[i].NetAmount, amounts);
                given = recalculated.Count > 0 ? recalculated : given;
            }

            splits.AddRange(InvoiceControlRules.Splits(save.Lines[i], given, save.ExchangeRate, amounts));
        }

        save = save with { Splits = splits, CreditReason = creditReason };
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

        if (kind != SupplierInvoiceKind.CreditNote)
        {
            await trade.EnsureAsync(written.Id, partner.PartnerId, cancellationToken).ConfigureAwait(false);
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

internal sealed class ValidateSupplierInvoiceHandler(ISupplierInvoiceStore store, IPurchaseDocumentLock documents, SupplierInvoiceBuilder builder, IDocumentLinkService links,
    INumberSeriesService numbers, IPurchaseSettingsProvider settingsProvider, IPurchaseSettingsStore settingsStore, IPeriodLock periods, SourceStateRefresher refresher, InvoiceMatching matching,
    IStockLedger ledger, IOutbox outbox, InvoiceTradeService trade, PriceRebates rebates, InvoiceCorrections corrections, AssetLineRegister register, AssetLineRest rest,
    Suppliers.SupplierBlockGuard blocks, InvoiceReceiptService receipts, IPrecisionService precision, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<ValidateSupplierInvoice, SupplierInvoiceValidated>
{
    public async Task<SupplierInvoiceValidated> Handle(ValidateSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Ciorna și documentele ei sursă rămân neschimbate de aici până la commit: tot ce se judecă mai jos (motivul, limitele, liniile eliberate) e ce se validează.
        await documents.LockAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, request.Id, cancellationToken).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var invoice = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status is not (SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Factura nu se mai poate valida în starea ei actuală.");
        }

        var partner = await builder.PartnerAsync(h.PartnerId, cancellationToken).ConfigureAwait(false);
        // Nota de credit corectează facturi vechi: se validează și de la un furnizor blocat (hotărât la R98, 17.12.2026).
        var blocksApply = h.DocKind != SupplierInvoiceKind.CreditNote;
        // Trasabilitatea (hotărât la R148, 23.12.2026): factura cu toate liniile dintr-un document anterior validat (NIR, avans) se validează și de la un
        // furnizor blocat, în firmă sau pe fișa partenerului; comanda nu e document de livrare (R203). Furnizorul inactiv sau fără rol rămâne refuzat.
        // Starea surselor se citește o singură dată și numai când o blocare ar opri validarea.
        bool? traced = null;
        async Task<bool> TracedAsync() => traced ??= await store.AreSourcesValidatedAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);

        InvoiceErrors.RequireActiveSupplier(partner);
        if (blocksApply && partner.IsBlocked && !await TracedAsync().ConfigureAwait(false))
        {
            throw Suppliers.SupplierBlockGuard.SupplierBlockedInCompany(partner.BlockReason);
        }

        if (blocksApply && await blocks.GetBlockReasonAsync(h.PartnerId, cancellationToken).ConfigureAwait(false) is { } partnerBlock
            && !await TracedAsync().ConfigureAwait(false))
        {
            throw Suppliers.SupplierBlockGuard.SupplierBlocked(partnerBlock);
        }

        var receiptInput = await receipts.PrepareAsync(invoice, request.Receipt, cancellationToken).ConfigureAwait(false);

        // Nota de credit (R210): motivul și limitele se verifică din nou, pe sursele blocate la începutul comenzii; ciorna dinaintea regulii sau cu sursele schimbate
        // între timp se oprește aici. Linia de imobilizare preluată între timp în registru oprește și ea nota (50046, R214).
        var released = new List<(long InvoiceId, long LineId)>();
        IReadOnlyList<InvoiceReceiptLink> receivedAfter = [];
        IReadOnlyDictionary<long, long> creditedInvoices = new Dictionary<long, long>();
        RebateContext? rebate = null;
        IReadOnlyList<(long LineId, decimal AmountRon)> assetRest = [];
        if (h is { DocKind: SupplierInvoiceKind.CreditNote, IsInternalReversal: false })
        {
            var quantities = await store.GetCreditContextAsync(companyId, CreditNoteRules.Sources(invoice.Lines.Select(l => (l.SourceDocumentType, l.SourceLineId))), h.Id,
                cancellationToken).ConfigureAwait(false);
            if (quantities.FirstOrDefault(q => q.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && q.DocumentStatus != (byte)SupplierInvoiceStatus.Validated)
                is { } stale)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditInvoiceNotValidated,
                    $"Factura corectată {stale.DocumentNumber} nu mai este validată (a fost stornată); nota de credit nu se mai poate valida.");
            }

            var creditLines = invoice.Lines.Select(l => new CreditNoteLine(l.SourceDocumentType, l.SourceLineId, l.QtyBase, l.UnitPrice, l.DiscountPct,
                l.NonStockAssetKind)).ToList();
            if (CreditNoteRules.Check(h.CreditReason, creditLines, quantities) != h.CreditReason)
            {
                throw new ErpException(ErpErrorKind.Validation, InvoiceErrorCodes.CreditReasonRequired, "Motivul notei de credit nu mai corespunde liniilor ei; anulați nota și faceți alta din factură.");
            }

            await rebates.CheckQuantitiesAsync(h.CreditReason, creditLines, quantities, h.Id, cancellationToken).ConfigureAwait(false);
            await register.EnsureFreeAsync(CreditNoteRules.AssetLines(quantities), "validați nota de credit", cancellationToken).ConfigureAwait(false);

            if (h.CreditReason == CreditNoteReason.ToBeReinvoiced)
            {
                receivedAfter = await store.GetReceiptLinksAsync(companyId, [.. quantities.Where(q => q.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice)
                    .Select(q => q.SourceLineId)], null, cancellationToken).ConfigureAwait(false);
                CreditNoteRules.EnsureReceiptVatKept(invoice.Lines, quantities, receivedAfter);
                released.AddRange(quantities.Where(q => q.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && q.ReceiptLineId is not null)
                    .Select(q => (q.DocumentId, q.SourceLineId)));
            }

            if (h.CreditReason == CreditNoteReason.PriceRebate)
            {
                rebate = await rebates.CheckAsync(PriceRebateRules.Amounts(invoice), h.Id, cancellationToken).ConfigureAwait(false);
            }

            assetRest = await rest.FindAsync(invoice, rebate is null ? null : PriceRebateRules.Exhausted(PriceRebateRules.Amounts(invoice), rebate, amounts), cancellationToken)
                .ConfigureAwait(false);
            creditedInvoices = await store.SetCreditedInvoicesAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);
            CreditNoteRules.EnsureInvoiceOnCollection(h.IsVatOnCollection, invoice.Lines, creditedInvoices);
        }

        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, h.AccountingDate, cancellationToken).ConfigureAwait(false);
        var settings = await settingsProvider.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var warnings = new List<string>();

        // Achiziția intracomunitară (A6 4.1): taxarea inversă cu un cod de TVA invalid în VIES cere motivul aprobat (53660).
        await trade.CheckBeforeValidationAsync(h.Id, warnings, cancellationToken).ConfigureAwait(false);

        // Taxele vamale refacturate (A6 4.3) nu au TVA: o cotă schimbată după marcare oprește validarea (53667).
        if (invoice.Lines.Any(l => l.LineKind == InvoiceLineKind.CustomsReinvoice && l.VatAmountRon != 0m))
        {
            throw InvoiceErrors.Conflict(ImportErrorCodes.LineKindInvalid, "Taxele vamale refacturate nu au TVA: alegeți cota de 0% pe linia refacturată.");
        }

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
                    : string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Factura fără comandă peste {settings.InvoiceApprovalWithoutOrderAboveRon:N2} lei cere aprobare înainte de validare."));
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

        if (rebate is not null)
        {
            await rebates.ApplyAsync(invoice, rebate, cancellationToken).ConfigureAwait(false);
        }
        else if (h.CreditReason == CreditNoteReason.ToBeReinvoiced)
        {
            // Factura creditată își pierde NIR-ul, deci și corecțiile făcute pentru el (R217).
            await corrections.ReleaseAsync(invoice, cancellationToken).ConfigureAwait(false);
        }

        if (assetRest.Count > 0)
        {
            await store.SetCostAdjustmentsAsync(companyId, h.Id, assetRest, cancellationToken).ConfigureAwait(false);
        }

        // Diferențele de preț în toleranță se acceptă automat: o corecție CA mică, grupată pe factură, pe rândurile de urmărire ale NIR-urilor.
        var tolerance = InvoiceControlRules.ToleranceTargets(outcomes, matchData.Tracking);
        if (tolerance.Count > 0)
        {
            await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(companyId, InboundCostSourceKind.InvoicePriceDifference, h.Id, h.AccountingDate,
                tolerance.Sum(t => t.ManualAmountRon ?? 0m), AllocationBasis.Manual, tolerance, true), cancellationToken).ConfigureAwait(false);
        }

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(h.DocKind), h.Id);
        await links.ActivateAsync(dest, cancellationToken).ConfigureAwait(false);

        // „Se refacturează” (R210): legăturile liniilor creditate cu NIR-ul se dezactivează ca la stornarea internă, cu nota ținută minte pe ele, ca stornarea notei
        // să le poată reactiva; NIR-ul redevine facturabil pentru cantitatea liniei.
        foreach (var group in released.GroupBy(r => r.InvoiceId))
        {
            await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, group.Key), cancellationToken,
                [.. group.Select(r => r.LineId)], dest).ConfigureAwait(false);
        }

        // La factura sosită înaintea mărfii legătura e în sens invers, factură → NIR, deci se dezactivează pe NIR (R218); facturile creditate nu se mai pot recepționa.
        await ReceiptLinks.ReleaseAsync(links, receivedAfter, dest, cancellationToken).ConfigureAwait(false);

        var sources = invoice.Lines.Where(l => l.SourceDocumentType is not null).Select(l => (l.SourceDocumentType!, l.SourceDocumentId!.Value)).Distinct().ToList();
        await refresher.RefreshAsync(sources, null, cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await outbox.EnqueueAsync(SupplierInvoiceRules.ToEvent(validated, number, companyId, context.CorrelationId, creditedInvoices, ledger.IsEnabled), cancellationToken)
            .ConfigureAwait(false);
        if (SupplierInvoiceRules.AssetPriceDifferences(validated, number, companyId, context.CorrelationId) is { } differences)
        {
            await outbox.EnqueueAsync(differences, cancellationToken).ConfigureAwait(false);
        }

        // Nota de credit din factură închide diferențele „notă de credit cerută” ale liniilor creditate (reducerea de preț, nu și pe cele cu marfă facturată în plus) și
        // deblochează plata facturii, dacă nu mai rămâne alt motiv.
        foreach (var sourceInvoice in invoice.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).GroupBy(l => l.SourceDocumentId!.Value))
        {
            await CreditNoteRules.CloseRequestsAsync(store, settings, outbox, context, sourceInvoice.Key, [.. sourceInvoice.Select(l => l.SourceLineId!.Value).Distinct()],
                h.CreditReason == CreditNoteReason.PriceRebate, number, cancellationToken).ConfigureAwait(false);
        }

        // Factura cu recepție (4.8 pasul 3): NIR-ul ei, la sfârșit, ca nota facturii să fie aceeași ca atunci când NIR-ul se face separat (408 = 401, apoi 371 = 408).
        (GoodsReceiptValidated Receipt, byte[] InvoiceVersion)? received = receiptInput is null ? null
            : await receipts.CreateAsync(validated, receiptInput, cancellationToken).ConfigureAwait(false);
        if (received is { Receipt: var receipt })
        {
            audit.Describe("Purch.GoodsReceipt", receipt.Id, new { receipt.Number, receipt.NetAmountRon, FromInvoice = number });
        }

        audit.Describe("Purch.SupplierInvoice", h.Id, new { Number = number, validated.Header.TotalAmountRon, Warnings = warnings.Count, MatchStatus = matchStatus, blockReason,
            Receipt = received?.Receipt.Number });
        return new SupplierInvoiceValidated(h.Id, number, validated.Header.TotalAmountRon, validated.Header.PaymentBlockReason, warnings,
            received?.InvoiceVersion ?? validated.Header.RowVersion, received?.Receipt.Id, received?.Receipt.Number);
    }
}

internal sealed class CancelSupplierInvoiceHandler(ISupplierInvoiceStore store, IDocumentLinkService links, InboxProcessor inbox, ICurrentContext context,
    IAuditScope audit)
    : ICommandHandler<CancelSupplierInvoice, bool>
{
    public async Task<bool> Handle(CancelSupplierInvoice request, CancellationToken cancellationToken)
    {
        var invoice = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await store.CancelAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(invoice.Header.DocKind), request.Id), cancellationToken)
            .ConfigureAwait(false);
        await inbox.ReopenAsync(request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.Id, new { Cancelled = true });
        return true;
    }
}

/// <summary>Blocul contabil și evenimentul facturii (A5 4.10, 5.1; aliniat cu modelul FacturaFurnizorValidata din C2).</summary>
public static class SupplierInvoiceRules
{
    /// <summary>
    /// O suma derivata din factura validata (TVA-ul deductibil al liniei, partile repartizarii, echivalentul in moneda facturii, corectiile fata de NIR): se
    /// recalculeaza la contare, la stornare, la citirea liniilor de imobilizare si la „Nu e imobilizare”, deci modul e fix, ca rezultatul sa nu depinda de politica
    /// zilei (R182).
    /// </summary>
    // NET-14, exceptie: suma derivata dintr-un document validat, recalculata ulterior; mod fix pana se memoreaza la validare (R182)
    public static decimal Derived(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Componentele facturii: „Total” = datoria la furnizor (401); „Net” = cheltuiala serviciilor (cu partea nedeductibilă a TVA-ului); „Vat” = TVA-ul deductibil datorat
    /// furnizorului (4426, sau 4428 la TVA la încasare); „GoodsReceived” = marfa trecută prin 408 (valoarea netă de pe factură plus TVA-ul pus de NIR pe 4428);
    /// „VatReceived” = TVA-ul NIR-ului mutat de pe 4428 pe 4426, iar la TVA la încasare pe 4428 al furnizorului; pentru taxarea inversă internă (A-AE) „VatReverse” = 4426 / 4427, iar
    /// „ReceiptVatCancel” anulează TVA-ul pus de NIR (408 / 4428), fiindcă furnizorul nu-l facturează.
    /// </summary>
    /// <summary>
    /// Diferența de preț NIR → factură a liniei de mijloc fix luate din NIR (02.15 M2.4b), în lei: netul facturii plus TVA-ul nedeductibil minus netul NIR-ului facturat;
    /// 0 pe celelalte linii. Pe stornarea internă iese cu semn opus.
    /// </summary>
    public static decimal AssetPriceDifference(SupplierInvoiceLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.NonStockAssetKind != 1 || line.SourceDocumentType != PurchaseDocumentTypes.GoodsReceipt)
        {
            return 0m;
        }

        return CapitalizedValue(line).AmountRon - line.ReceiptNetAmountRon;
    }

    /// <summary>Evenimentul DiferentaPretFactura (02.15 M2.4b) al facturii validate sau al stornării ei; null fără diferențe pe liniile de mijloc fix din NIR.</summary>
    public static DiferentaPretFactura? AssetPriceDifferences(SupplierInvoiceDetail invoice, string number, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var lines = invoice.Lines.Select(l => (Line: l, Difference: AssetPriceDifference(l))).Where(x => x.Difference != 0m)
            .Select(x => new AssetPriceDifferenceLine(x.Line.Id, x.Line.SourceDocumentId!.Value, x.Line.SourceLineId!.Value, x.Difference)).ToList();
        var h = invoice.Header;
        return lines.Count == 0
            ? null
            : new DiferentaPretFactura(h.Id, number, h.AccountingDate, h.PartnerId, lines) { CompanyId = companyId, CorrelationId = correlationId };
    }

    /// <summary>Componenta liniei de imobilizare (NonStockAssetKind): 1 „AssetPending” (231.PRL), 2 „CipPending” (231.INV); null pentru linia obișnuită.</summary>
    public static string? AssetComponent(byte nonStockAssetKind) => nonStockAssetKind switch { 1 => "AssetPending", 2 => "CipPending", _ => null };

    /// <summary>Valoarea capitalizată a liniei (M2.4): netul plus TVA-ul nedeductibil (fără taxarea inversă), în moneda facturii și în lei, ca la contare.</summary>
    public static (decimal Amount, decimal AmountRon) CapitalizedValue(SupplierInvoiceLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (IntraEuVatRules.ReverseChargeTypes.Contains(line.VatOperationType))
        {
            return (line.NetAmount, line.NetAmountRon);
        }

        var deductible = Derived(line.VatAmount * line.DeductiblePct / 100m);
        var deductibleRon = Derived(line.VatAmountRon * line.DeductiblePct / 100m);
        return (line.NetAmount + line.VatAmount - deductible, line.NetAmountRon + line.VatAmountRon - deductibleRon);
    }

    /// <param name="stockEnabled">
    /// Stocurile sunt licențiate: corecția de cost a reducerii de preț (R212) o contează documentul CA; altfel nota o contează singură („StockDirect”, „371 = 408”).
    /// </param>
    public static AccountingPayload Accounting(SupplierInvoiceDetail invoice, string number, bool stockEnabled = true)
    {
        var h = invoice.Header;
        var components = new List<AccountingComponent>();
        var allReverse = invoice.Lines.All(l => IntraEuVatRules.ReverseChargeTypes.Contains(l.VatOperationType));
        decimal total = 0m, totalRon = 0m;
        foreach (var line in invoice.Lines)
        {
            // Nota pe linia de imobilizare are centrul de cost și proiectul facturii (WithAssetLine): antetul ei nu le completează, altfel ar scădea 231 pe alt proiect (R214).
            var fromAsset = line is { NonStockAssetKind: > 0, SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice };
            var costCenter = fromAsset ? line.CostCenterId : line.CostCenterId ?? h.CostCenterId;
            var project = fromAsset ? line.ProjectId : line.ProjectId ?? h.ProjectId;
            AccountingComponent Component(string name, decimal amount, decimal amountRon) => new(name, amount, amountRon)
            {
                PartnerId = h.PartnerId, ItemId = line.ItemId, CostCenterId = costCenter, ProjectId = project,
                VatRateCode = line.VatRateCode, VatCategory = IntraEuVatRules.ReverseChargeTypes.Contains(line.VatOperationType) ? "AE" : "S",
                OperationTypeCode = line.VatOperationType,
                SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            decimal Doc(decimal ron) => h.ExchangeRate == 1m ? ron : Derived(ron / h.ExchangeRate);
            var reverse = IntraEuVatRules.ReverseChargeTypes.Contains(line.VatOperationType);
            var deductible = Derived(line.VatAmount * line.DeductiblePct / 100m);
            var deductibleRon = Derived(line.VatAmountRon * line.DeductiblePct / 100m);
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
            else if (line.LineKind == InvoiceLineKind.CustomsReinvoice)
            {
                // Taxele vamale refacturate de comisionar (A6 4.3, decizia 6): datoria față de vamă trece la comisionar, „446 = 401”; fără TVA și fără cost nou.
                components.Add(Component("CustomsReinvoiced", line.NetAmount, line.NetAmountRon));
            }
            else if (line.LineKind == InvoiceLineKind.LandedCost)
            {
                // Costul de achiziție (A6 4.3): „408 = 401”, mutat în stoc de NIR-ul de import sau de CA; TVA-ul deductibil ca la orice serviciu.
                components.Add(Component("GoodsReceived", line.NetAmount, line.NetAmountRon));
                if (!reverse && deductibleRon != 0m)
                {
                    components.Add(Component("Vat", deductible, deductibleRon));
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
                    if (receiptVat != 0m)
                    {
                        components.Add(Component("VatReceived", Doc(receiptVat), receiptVat));
                    }

                    if (line.VatAmountRon - receiptVat != 0m)
                    {
                        components.Add(Component("Vat", line.VatAmount - Doc(receiptVat), line.VatAmountRon - receiptVat));
                    }
                }

                if (!stockEnabled && line.CostAdjustmentRon is { } adjustment && adjustment != 0m)
                {
                    components.Add(Component("StockDirect", Doc(adjustment), adjustment) with { WarehouseId = line.GoodsWarehouseId });
                }
            }
            else if (line.NonStockAssetKind == 1 && line.SourceDocumentType == PurchaseDocumentTypes.GoodsReceipt)
            {
                // Mijlocul fix recepționat înaintea facturii (02.15 M2.4b): NIR-ul a pus „231.PRL = 408” și TVA-ul pe 4428. Factura închide 408 la valoarea NIR-ului
                // („GoodsReceived”, cu TVA-ul NIR-ului, ca la marfă), iar diferența de preț (netul facturii plus TVA-ul nedeductibil minus netul NIR-ului) merge pe 231.PRL
                // („AssetPending”) și pe fișă prin DiferentaPretFactura.
                var receiptNet = line.ReceiptNetAmountRon;
                var receiptVat = line.ReceiptVatAmountRon;
                var nonDeductible = reverse ? 0m : line.VatAmount - deductible;
                var nonDeductibleRon = reverse ? 0m : line.VatAmountRon - deductibleRon;
                var difference = AssetPriceDifference(line);
                if (reverse)
                {
                    components.Add(Component("GoodsReceived", Doc(receiptNet), receiptNet));
                    if (receiptVat != 0m)
                    {
                        components.Add(Component("ReceiptVatCancel", Doc(receiptVat), receiptVat));
                    }
                }
                else
                {
                    components.Add(Component("GoodsReceived", Doc(receiptNet + receiptVat), receiptNet + receiptVat));
                    if (receiptVat != 0m)
                    {
                        components.Add(Component("VatReceived", Doc(receiptVat), receiptVat));
                    }

                    if (deductibleRon - receiptVat != 0m)
                    {
                        components.Add(Component("Vat", deductible - Doc(receiptVat), deductibleRon - receiptVat));
                    }
                }

                if (difference != 0m)
                {
                    components.Add(Component("AssetPending", line.NetAmount + nonDeductible - Doc(receiptNet), difference));
                }
            }
            else
            {
                // Serviciu sau cheltuială: partea nedeductibilă a TVA-ului merge pe cheltuială (A5 4.7, DeductiblePct). Linia de imobilizare (02.15 M2.4) merge, cu
                // aceeași valoare, pe 231.PRL („AssetPending”, de preluat în registru) sau pe investiția în curs („CipPending”, 231.INV), nu pe cheltuială.
                var net = AssetComponent(line.NonStockAssetKind) ?? "Net";
                // Restul de rotunjire al notei care închide linia de imobilizare (AssetLineRest, R214) iese și el de pe 231, pe cheltuială.
                var restRon = AssetComponent(line.NonStockAssetKind) is null ? 0m : line.CostAdjustmentRon ?? 0m;
                var rest = Doc(restRon);
                var value = line.NetAmount + (reverse ? 0m : line.VatAmount - deductible) + rest;
                var valueRon = line.NetAmountRon + (reverse ? 0m : line.VatAmountRon - deductibleRon) + restRon;
                var parts = (invoice.Splits ?? []).Where(s => s.LineId == line.Id).ToList();
                if (parts.Count == 0 || line.NetAmountRon == 0m)
                {
                    components.Add(Component(net, value, valueRon));
                }
                else
                {
                    // Repartizarea (A5 4.6): cheltuiala pe fiecare centru de cost sau proiect, după valoarea în lei a părții; ultima parte ia restul.
                    decimal leftDoc = value, leftRon = valueRon;
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var last = i == parts.Count - 1;
                        var ratio = parts[i].AmountRon / line.NetAmountRon;
                        var ron = last ? leftRon : Derived(valueRon * ratio);
                        var doc = last ? leftDoc : Derived(value * ratio);
                        components.Add(Component(net, doc, ron) with
                        {
                            CostCenterId = parts[i].CostCenterId ?? costCenter, ProjectId = parts[i].ProjectId ?? project,
                        });
                        leftRon -= ron;
                        leftDoc -= doc;
                    }
                }

                if (restRon != 0m)
                {
                    components.Add(Component("Net", -rest, -restRon) with { CostCenterId = costCenter ?? h.CostCenterId });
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
        // Taxarea inversă e în afara sistemului TVA la încasare (Codul fiscal art. 282 alin. (6)): factura numai cu ea se autolichidează la data ei (R209).
        if (h.IsVatOnCollection && !allReverse)
        {
            flags.Add("VatOnCollection");
        }

        if (allReverse)
        {
            flags.Add("ReverseCharge");
        }

        return new AccountingPayload(FacturaFurnizorValidata.DocumentType, number, h.DocumentDate, h.AccountingDate, h.CurrencyCode, h.ExchangeRate, flags, components)
        {
            // Stornarea la sursă (C2 4.2, oglinda notei facturii) e numai stornarea internă; nota de credit a furnizorului (FS-FF, și pe toată cantitatea,
            // FS-RT, FS-MAN) se contează din componentele ei, altfel o notă parțială ar storna toată factura (R210).
            SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId, IsReversal = h.IsInternalReversal,
            // Articolele pentru D406 (C4.5b): codul variantei, denumirea, cantitatea, pretul, valoarea si TVA-ul in lei.
            Items = [.. invoice.Lines.Select(l => new AccountingItemLine(l.LineNumber, l.VariantCode, l.VariantName, l.Qty, l.UomCode, l.UnitPrice, l.NetAmountRon,
                l.VatRateCode, l.VatPercent, l.VatAmountRon))],
            ReversedDocumentId = h.IsInternalReversal ? h.ReversedInvoiceId : null,
        };
    }

    /// <summary>
    /// TVA-ul facturii pe tip de operațiune și cotă, adunat din linii (C4 3.1; R209), pentru jurnalul de cumpărări, D300 și D394: baza e netul liniei, iar TVA-ul
    /// dedus e cel din componentele notei ei, deci jurnalul arată exact mișcarea de pe 4426 / 4428, oricare ar fi felul liniei.
    /// </summary>
    public static IReadOnlyList<SupplierInvoiceVatLine> VatLines(SupplierInvoiceDetail invoice, AccountingPayload accounting)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return VatLines(invoice.Lines, accounting);
    }

    /// <summary>TVA-ul liniilor date, ca mai sus: toată factura sau partea unei note de credit (R215).</summary>
    public static IReadOnlyList<SupplierInvoiceVatLine> VatLines(IReadOnlyList<SupplierInvoiceLineDto> lines, AccountingPayload accounting)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(accounting);
        var deducted = accounting.Components.Where(c => c.SourceLineRef is not null && c.Component is "Vat" or "VatReceived" or "VatReverse")
            .GroupBy(c => c.SourceLineRef!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountRon), StringComparer.Ordinal);
        return [.. lines.GroupBy(l => (l.VatOperationType, l.VatRateCode, l.VatPercent))
            .Select(g => new SupplierInvoiceVatLine(g.Key.VatOperationType, g.Key.VatRateCode, g.Key.VatPercent, g.Sum(l => l.NetAmountRon), g.Sum(l => l.VatAmountRon),
                g.Sum(l => deducted.GetValueOrDefault(l.Id.ToString(CultureInfo.InvariantCulture)))))];
    }

    /// <param name="creditedInvoices">La nota de credit, factura scăzută de fiecare linie a ei (R215); liniile fără factură lipsesc.</param>
    public static FacturaFurnizorValidata ToEvent(SupplierInvoiceDetail invoice, string number, int companyId, Guid correlationId,
        IReadOnlyDictionary<long, long>? creditedInvoices = null, bool stockEnabled = true)
    {
        var h = invoice.Header;
        var accounting = Accounting(invoice, number, stockEnabled);
        // Nota de credit primită (A5 4.11; R160, R215) scade facturile liniilor ei, câte o parte pe factură; stornarea internă, documentul stornat, întreg.
        var isNote = h.DocKind == SupplierInvoiceKind.CreditNote && !h.IsInternalReversal;
        var credited = isNote ? CreditNoteRules.Parts(invoice.Lines, creditedInvoices ?? new Dictionary<long, long>(), accounting) : [];
        var reversedId = isNote ? (credited.Count == 1 ? credited[0].InvoiceId : null) : h.ReversedInvoiceId;
        return new FacturaFurnizorValidata(h.Id, h.PartnerId, number, h.DocumentDate, h.AccountingDate, h.CurrencyCode, h.ExchangeRate, h.TotalAmount, h.TotalAmountRon,
            h.VatAmount, h.VatAmountRon, h.IsVatOnCollection, h.DocKind == SupplierInvoiceKind.CreditNote, reversedId, h.DocKind == SupplierInvoiceKind.Advance,
            [.. invoice.Schedule.Select(s => new InvoiceDueDate(s.DueDate, s.Amount))], h.CostCenterId, h.ProjectId, (EInvoiceStatus)h.EInvoiceStatus, h.EInvoiceIndexNo)
        {
            Accounting = accounting, CompanyId = companyId, CorrelationId = correlationId, IsBlockedForPayment = h.PaymentBlockReason is not null,
            SupplierDocNo = h.SupplierDocNo, VatLines = VatLines(invoice, accounting), CreditedInvoices = credited.Count > 1 ? credited : null,
            // TVA la incasare (F3 3.7; R131): devine exigibil la plata numai TVA-ul trecut pe 4428, adica TVA-ul deductibil al liniilor („Vat”) si al
            // receptiilor preluate („VatReceived”), fara taxarea inversa; partea nedeductibila e cheltuiala.
            VatOnCollectionAmountRon = h.IsVatOnCollection ? VatOnCollection(accounting.Components) : null,
        };
    }

    public static decimal VatOnCollection(IEnumerable<AccountingComponent> components) =>
        components.Where(c => c.Component is "Vat" or "VatReceived" && c.VatCategory != "AE").Sum(c => c.AmountRon);
}
