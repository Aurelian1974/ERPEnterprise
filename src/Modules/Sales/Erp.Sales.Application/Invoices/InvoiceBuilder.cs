using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Invoices;

/// <summary>Antetul cerut al unei ciorne de factura; ce lipseste vine din surse si din conditiile clientului.</summary>
public sealed record InvoiceDraft(long? Id, TransactionTypeDto Transaction, SalesInvoiceKind Kind, DateOnly DocDate, int PartnerId, string? CurrencyCode,
    short? PaymentTermDays, int? PaymentMethodId, int? PaymentScheduleTemplateId, string? CustomerOrderRef, string? ContractRef, string? BuyerReference,
    string? Notes, int? WarehouseId, int? DeliveryPointId, long? InternalDeliveryNoteId, IReadOnlyList<InvoiceLineSave> Lines, byte[]? RowVersion,
    int? PayerPartnerId = null, int? SalesAgentId = null, DateOnly? TaxPointDate = null, long? BillingPlanId = null, DateOnly? BillingPeriodFrom = null,
    DateOnly? BillingPeriodTo = null, long? AdvanceOrderId = null, long? ConsignmentReportId = null, int? CostCenterId = null, int? ProjectId = null);

/// <summary>
/// Liniile si antetul facturii (V5 3.1–3.4): din avize si din comanda valorile se copiaza proportional, nerecalculate (regula 3); un client, un platitor si o
/// moneda (52500), avizele din aceeasi luna (52501), doar liniile nestocabile din comanda (52509). Compunerea pune categoria de TVA si motivul (3.4), valorile
/// in lei la cursul BNR al datei facturii, rezumatul TVA (BR-CO-17), totalurile, scadentele (sablonul clientului), mentiunile si regimul de TVA la incasare.
/// </summary>
public sealed class InvoiceBuilder(IInvoiceStore store, DeliveryNoteBuilder notes, ICustomerTermsProvider terms, IExchangeRateProvider rates,
    ICompanyDirectory companies, IPrecisionService precision, ICurrentContext context)
{
    public const string FromDeliveryNotesBehavior = "Invoice.FromDeliveryNotes";
    public const string FromOrderBehavior = "Invoice.FromOrder";
    public const string ManualBehavior = "Invoice.Manual";
    public const string WithDeliveryBehavior = "Invoice.WithDelivery";
    public const string AdvanceBehavior = "Invoice.Advance";
    public const string FromBillingPlanBehavior = "Invoice.FromBillingPlan";
    public const string FromConsignmentBehavior = "Invoice.FromConsignment";

    /// <summary>Liniile din avize alese (V5 3.2 pasul 1); o linie fara cantitate ia tot restul, un aviz fara linie ia toate liniile cu rest.</summary>
    public async Task<(IReadOnlyList<InvoiceLineSave> Lines, IReadOnlyList<InvoiceDeliverySource> Sources)> FromDeliveryNotesAsync(
        IReadOnlyList<GenerationPick> picks, long? excludeInvoiceId, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var noteIds = picks.Where(p => p.SourceLineId is null).Select(p => p.SourceDocumentId).Distinct().ToList();
        var lineIds = picks.Where(p => p.SourceLineId is not null).Select(p => p.SourceLineId!.Value).Distinct().ToList();
        var sources = await store.GetDeliverySourcesAsync(context.CompanyId, noteIds, lineIds, excludeInvoiceId, ct).ConfigureAwait(false);
        var lines = new List<InvoiceLineSave>();
        foreach (var source in sources.OrderBy(s => s.DocDate).ThenBy(s => s.DeliveryNoteId).ThenBy(s => s.LineNo))
        {
            var pick = picks.FirstOrDefault(p => p.SourceLineId == source.LineId);
            if (pick is null && !noteIds.Contains(source.DeliveryNoteId))
            {
                continue;
            }

            if (source.NoteStatus is not (SalesDeliveryNoteStatus.Validated or SalesDeliveryNoteStatus.Dispatched or SalesDeliveryNoteStatus.Delivered)
                || source.IsInvoiceDelivery || source.IsConsignment)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                    $"Avizul {source.Number} nu se mai facturează (nu e validat, e facturat integral, e intern sau de consignație).");
            }

            var qty = pick?.Qty ?? source.OpenQtyBase;
            if (qty <= 0m && pick is null)
            {
                continue;
            }

            if (qty > source.OpenQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                    $"Avizul {source.Number}, linia {source.LineNo}: se mai pot factura cel mult {source.OpenQtyBase:0.###}.");
            }

            var share = qty / source.QtyBase;
            lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.DeliveryNote, source.LineId, source.SalesOrderLineId, source.ItemVariantId, null, source.UomId,
                PrecisionRounding.Stored(source.Qty * share), qty, source.ListPrice, source.UnitPrice, source.DiscountPct, source.VatRateId, source.VatPercent, "S", null,
                InvoiceCalculator.Money(source.NetAmount * share, amounts), InvoiceCalculator.Money(source.VatAmount * share, amounts), 0m, 0m, source.CustomerItemCode,
                source.CnCode, source.DeliveryPointId, source.DocDate, source.UnitCostRon,
                source.UnitCostRon is { } cost ? InvoiceCalculator.Money(cost * qty, amounts) : null, source.SalesOrderId));
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED", "Avizele alese nu mai au nimic de facturat.");
        }

        EnsureSameNotes(sources.Where(s => lines.Any(l => l.DeliveryNoteLineId == s.LineId)).ToList());
        return (lines, sources);
    }

    /// <summary>Un client, un platitor, o moneda (52500) si o singura luna calendaristica (52501, regula 2) pe avizele unei facturi.</summary>
    public static void EnsureSameNotes(IReadOnlyList<InvoiceDeliverySource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0)
        {
            return;
        }

        var first = sources[0];
        if (sources.Any(s => s.PartnerId != first.PartnerId || s.PayerPartnerId != first.PayerPartnerId || s.CurrencyCode != first.CurrencyCode))
        {
            throw InvoiceErrors.MixedSources("Factura cuprinde avizele unui singur client și plătitor, în aceeași monedă.");
        }

        if (sources.Select(s => (s.DocDate.Year, s.DocDate.Month)).Distinct().Count() > 1)
        {
            throw InvoiceErrors.MixedMonths();
        }
    }

    /// <summary>Liniile nestocabile din comanda (FV-CV, V5 3.1); o linie fara cantitate ia tot restul, o comanda fara linie ia toate liniile nestocabile cu rest.</summary>
    public async Task<(IReadOnlyList<InvoiceLineSave> Lines, IReadOnlyList<InvoiceOrderSource> Sources)> FromOrderAsync(IReadOnlyList<GenerationPick> picks,
        long? excludeInvoiceId, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var orderIds = picks.Where(p => p.SourceLineId is null).Select(p => p.SourceDocumentId).Distinct().ToList();
        var lineIds = picks.Where(p => p.SourceLineId is not null).Select(p => p.SourceLineId!.Value).Distinct().ToList();
        var sources = await store.GetOrderSourcesAsync(context.CompanyId, orderIds, lineIds, excludeInvoiceId, ct).ConfigureAwait(false);
        var lines = new List<InvoiceLineSave>();
        foreach (var source in sources)
        {
            var pick = picks.FirstOrDefault(p => p.SourceLineId == source.LineId);
            if (pick is null && (!orderIds.Contains(source.SalesOrderId) || source.IsStockable || source.OpenQtyBase <= 0m))
            {
                continue;
            }

            if (source.IsStockable)
            {
                throw InvoiceErrors.NonStockOnly($"Linia comenzii {source.Number}");
            }

            if (source.OrderStatus is not (SalesOrderStatus.Confirmed or SalesOrderStatus.Closed))
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_LOCKED", $"Comanda {source.Number} nu este confirmată.");
            }

            var qty = pick?.Qty ?? source.OpenQtyBase;
            if (qty > source.OpenQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                    $"Comanda {source.Number}: se mai pot factura cel mult {source.OpenQtyBase:0.###}.");
            }

            if (source.UnitPrice is not { } unit || source.VatRateId is not { } vatRateId)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Linia comenzii {source.Number} nu are preț sau cotă de TVA.");
            }

            var share = qty / source.QtyBase;
            lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.Order, null, source.LineId, source.ItemVariantId, null, source.UomId,
                PrecisionRounding.Stored(source.Qty * share), qty, source.ListPrice, unit, source.DiscountPct, vatRateId, source.VatPercent, "S", null,
                InvoiceCalculator.Money(source.NetAmount * share, amounts), InvoiceCalculator.Money(source.VatAmount * share, amounts), 0m, 0m, source.CustomerItemCode, null,
                source.DeliveryPointId, null, null, null, source.SalesOrderId));
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED", "Comenzile alese nu au linii nestocabile de facturat.");
        }

        var first = sources.First(s => lines.Any(l => l.SalesOrderLineId == s.LineId));
        if (sources.Where(s => lines.Any(l => l.SalesOrderLineId == s.LineId))
            .Any(s => s.PartnerId != first.PartnerId || s.PayerPartnerId != first.PayerPartnerId || s.CurrencyCode != first.CurrencyCode))
        {
            throw InvoiceErrors.MixedSources("Factura cuprinde comenzile unui singur client și plătitor, în aceeași monedă.");
        }

        return (lines, sources);
    }

    /// <summary>
    /// Liniile facturii fara sursa (FV-MAN, V5 3.1): articolele nestocabile pretuite cu motorul V2 (ca pe aviz) si liniile de serviciu cu textul, UM-ul, pretul
    /// si cota date. Articolele stocabile se refuza (52509).
    /// </summary>
    public async Task<IReadOnlyList<InvoiceLineSave>> ManualAsync(SaveInvoice request, TransactionTypeDto transaction, string currency,
        IReadOnlyList<InvoiceVatRateInfo> vatRates, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        var inputs = request.Lines ?? [];
        if (inputs.Any(l => l.SalesOrderLineId is not null))
        {
            throw SalesErrors.InvalidReference("Factura fără sursă nu preia linii de comandă; folosiți factura din comandă.");
        }

        var variants = inputs.Where(l => l.ItemVariantId is not null).ToList();
        var priced = variants.Count == 0
            ? []
            : await notes.PriceManualAsync(new SaveDeliveryNote(null, transaction.Id, request.DocDate, request.PartnerId, request.DeliveryPointId, null, currency,
                null, null, null, null, null, null, null, null, null, null, null, false, null,
                [.. variants.Select(l => new SalesDeliveryNoteLineInput(null, l.ItemVariantId!.Value, l.UomId, l.Qty, l.UnitPrice, l.DiscountPct, l.CustomerItemCode,
                    null))], null), transaction.Id, SalesDocumentType.SalesInvoice, currency, ct).ConfigureAwait(false);
        var lines = new List<InvoiceLineSave>();
        var next = 0;
        foreach (var input in inputs)
        {
            if (input.ItemVariantId is not null)
            {
                var p = priced[next++];
                lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.Manual, null, null, p.ItemVariantId, null, p.UomId, p.Qty, p.QtyBase, p.ListPrice,
                    p.UnitPrice, p.DiscountPct, p.VatRateId, p.VatPercent, "S", null, p.NetAmount, p.VatAmount, 0m, 0m, p.CustomerItemCode, null,
                    request.DeliveryPointId, null, null, null));
                continue;
            }

            var rate = vatRates.FirstOrDefault(r => r.Id == input.VatRateId && r.IsValidAt(request.DocDate))
                ?? throw SalesErrors.InvalidReference("Cota de TVA a liniei de serviciu nu este valabilă la data facturii.");
            var discount = input.DiscountPct ?? 0m;
            var net = InvoiceCalculator.Money(input.Qty * input.UnitPrice!.Value * (1m - (discount / 100m)), amounts);
            lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.Manual, null, null, null, input.ServiceText!.Trim(), input.UomId!.Value, input.Qty, input.Qty,
                null, input.UnitPrice.Value, discount, rate.Id, rate.Percent, "S", null, net, InvoiceCalculator.Money(net * rate.Percent / 100m, amounts), 0m, 0m,
                Trim(input.CustomerItemCode), null, request.DeliveryPointId, null, null, null));
        }

        return lines;
    }

    /// <summary>Liniile salvate ale unei ciorne, refolosite la o noua compunere (adaugarea surselor, schimbarea antetului).</summary>
    public static IReadOnlyList<InvoiceLineSave> Existing(SalesInvoiceDetail detail) =>
        [.. detail.Lines.OrderBy(l => l.LineNo).Select(l => new InvoiceLineSave(l.LineNo, l.SourceKind, l.DeliveryNoteLineId, l.SalesOrderLineId, l.ItemVariantId,
            l.ServiceText, l.UomId, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent, l.VatCategoryCode,
            l.VatExemptionReasonId, l.NetAmount, l.VatAmount, l.NetAmountRon, l.VatAmountRon, l.CustomerItemCode, l.CnCode, l.DeliveryPointId, l.DeliveryDate,
            l.UnitCostRon, l.CostAmountRon, l.SalesOrderId, l.BillingPlanLineId, l.ConsignmentReportLineId, l.AdvanceInvoiceId, l.OriginalInvoiceLineId,
            l.OriginalInvoiceId, l.ReturnLineId))];

    /// <summary>
    /// Compune factura de salvat: antetul din cerere, surse si conditiile clientului; categoria de TVA, cota si motivul pe linii (3.4; linia sursei cu cota
    /// standard trece pe cota de 0 % a categoriei K, G sau AE); valorile in lei; rezumatul TVA si totalurile; scadentele (sablonul cererii sau al clientului);
    /// mentiunile; TaxPointDate = ultima livrare la factura din avize.
    /// </summary>
    public async Task<InvoiceSave> ComposeAsync(InvoiceDraft draft, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(draft);
        var companyId = context.CompanyId;
        if (draft.Lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVOICE_EMPTY", "Factura are cel puțin o linie.");
        }

        var effective = await terms.GetEffectiveAsync(companyId, draft.PartnerId, ct).ConfigureAwait(false);
        var ctx = await store.GetContextAsync(companyId, draft.PartnerId, draft.DocDate,
            [.. draft.Lines.Where(l => l.ItemVariantId is not null).Select(l => l.ItemVariantId!.Value).Distinct()], draft.PaymentScheduleTemplateId, ct)
            .ConfigureAwait(false);
        var currency = (draft.CurrencyCode ?? effective.CurrencyCode).Trim().ToUpperInvariant();
        decimal rate = 1m;
        DateOnly? rateDate = null;
        if (currency != "RON")
        {
            var fx = await rates.GetRateAsync(currency, draft.DocDate, ct).ConfigureAwait(false);
            (rate, rateDate) = (fx.PerUnit, fx.RateDate);
        }

        var company = await companies.GetAtAsync(companyId, draft.DocDate, ct).ConfigureAwait(false);
        var items = ctx.Items.ToDictionary(i => i.ItemVariantId);
        var lines = new List<InvoiceLineSave>();
        short lineNo = 0;
        foreach (var line in draft.Lines)
        {
            lineNo++;
            var item = line.ItemVariantId is { } v ? items.GetValueOrDefault(v) : null;
            var lineRate = ctx.VatRates.FirstOrDefault(r => r.Id == line.VatRateId)
                ?? throw SalesErrors.InvalidReference($"Linia {lineNo} are o cotă de TVA necunoscută.");
            var category = line.SourceKind == SalesInvoiceLineSource.AdvanceSettlement
                ? line.VatCategoryCode
                : InvoiceCalculator.Category(new VatCategoryInput(lineRate.Category, item?.IsStockable == true, item?.DomesticReverseChargeCode is not null,
                    ctx.CountryCode, ctx.PartnerIsEu, ctx.PartnerVatPayer, !string.IsNullOrWhiteSpace(ctx.FiscalCode)));
            var (vatRateId, vatPercent, vat) = (line.VatRateId, line.VatPercent, line.VatAmount);
            if (category != lineRate.Category)
            {
                var zero = ctx.VatRates.FirstOrDefault(r => r.Category == category && r.IsValidAt(draft.DocDate))
                    ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_VAT_RATE_MISSING",
                        $"Nucleul nu are o cotă de TVA valabilă pentru categoria {category}.");
                (vatRateId, vatPercent, vat) = (zero.Id, zero.Percent, InvoiceCalculator.Money(line.NetAmount * zero.Percent / 100m, amounts));
            }

            var reasonId = line.VatExemptionReasonId is { } kept && ctx.Exemptions.Any(e => e.Id == kept && e.Category == category)
                ? kept
                : InvoiceCalculator.ExemptCategories.Contains(category) ? ctx.Exemptions.FirstOrDefault(e => e.Category == category && e.IsDefault)?.Id : null;
            lines.Add(line with
            {
                LineNo = lineNo, VatRateId = vatRateId, VatPercent = vatPercent, VatCategoryCode = category, VatExemptionReasonId = reasonId, VatAmount = vat,
                NetAmountRon = currency == "RON" ? line.NetAmount : InvoiceCalculator.Money(line.NetAmount * rate, amounts),
                VatAmountRon = currency == "RON" ? vat : InvoiceCalculator.Money(vat * rate, amounts),
                CnCode = line.CnCode ?? (category == "AE" ? item?.CnCode : null),
            });
        }

        var exemptions = ctx.Exemptions.ToDictionary(e => e.Id);
        var summary = InvoiceCalculator.Summarize(lines.Select(l => new InvoiceVatLine(l.VatCategoryCode, l.VatPercent, l.NetAmount, l.NetAmountRon,
            l.VatExemptionReasonId is { } r ? exemptions[r].Code : null, l.VatExemptionReasonId is { } t ? exemptions[t].MentionText : null)), currency, rate, amounts);
        var totals = InvoiceCalculator.Totals(summary);
        var term = draft.PaymentTermDays ?? effective.PaymentTermDays;
        var templateId = draft.PaymentScheduleTemplateId ?? ctx.PaymentScheduleTemplateId;
        var dues = InvoiceCalculator.DueDates(draft.DocDate, term, totals.TotalAmount, templateId is null ? null : ctx.Schedule, amounts);
        var taxPoint = draft.Kind == SalesInvoiceKind.Standard && lines.Any(l => l.SourceKind == SalesInvoiceLineSource.DeliveryNote)
            ? lines.Where(l => l.DeliveryDate is not null).Max(l => l.DeliveryDate)
            : draft.Kind == SalesInvoiceKind.Advance ? draft.TaxPointDate : null;
        var cost = lines.Sum(l => l.CostAmountRon ?? 0m);
        return new InvoiceSave(draft.Id, draft.Transaction.Id, draft.Kind, draft.DocDate, taxPoint, draft.PartnerId, draft.PayerPartnerId ?? effective.PayerPartnerId,
            draft.DeliveryPointId, draft.WarehouseId, draft.InternalDeliveryNoteId, currency, rate, rateDate, company.VatOnCollection,
            draft.PaymentMethodId ?? effective.PaymentMethodId ?? ctx.DefaultPaymentMethodId, term, templateId,
            InvoiceCalculator.LastDueDate(draft.DocDate, term, dues), Trim(draft.CustomerOrderRef), Trim(draft.ContractRef), Trim(draft.BuyerReference),
            draft.SalesAgentId ?? effective.SalesAgentId, draft.CostCenterId, draft.ProjectId, totals.NetAmount, totals.VatAmount, totals.TotalAmount, totals.TotalAmount,
            totals.NetAmountRon, totals.VatAmountRon, totals.TotalAmountRon, cost, Trim(draft.Notes),
            InvoiceCalculator.LegalMentions(summary, company.VatOnCollection), lines, summary, dues, draft.RowVersion, draft.BillingPlanId,
            draft.BillingPeriodFrom, draft.BillingPeriodTo, draft.AdvanceOrderId, draft.ConsignmentReportId);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
