using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Returns;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Credits;

/// <summary>O linie a notei de compus: valorile sunt deja cu semnul notei (negative), in moneda facturii initiale si la cursul ei.</summary>
internal sealed record CreditLineDraft(SalesInvoiceLineSource SourceKind, CreditSourceLine? Original, long? OriginalInvoiceId, long? ReturnLineId,
    int? ItemVariantId, string? ServiceText, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId, decimal NetAmount, decimal ExchangeRate, decimal? UnitCostRon, decimal? CostAmountRon,
    string? CustomerItemCode, string? CnCode, long? AssetId = null, string? AssetInventoryNumber = null);

/// <summary>
/// Compunerea notelor de credit (V6 3.3–3.5): liniile copiaza pretul, discountul, cota si categoria de TVA ale facturii initiale (regula 4), valorile au semn
/// negativ, in lei la cursul facturii initiale; rezumatul TVA si totalurile ca la factura; o singura scadenta, la data notei. Ciorna se scrie prin
/// sales.usp_Invoice_Save, care verifica limitele creditarii (52720–52722, 52725).
/// </summary>
public sealed class CreditNoteBuilder(IInvoiceStore invoices, ICreditNoteStore store, ICustomerReturnStore returns, ITransactionTypeService transactions,
    IPrecisionService precision, ICurrentContext context, TimeProvider time)
{
    public async Task<InvoiceWritten> ReversalAsync(CreateInvoiceReversal request, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        var sources = await SourcesAsync(request.InvoiceId, ct).ConfigureAwait(false);
        var first = sources[0];
        var full = request.Lines is not { Count: > 0 };
        if (!full && (await AssetLinesAsync(request.InvoiceId, ct).ConfigureAwait(false)).Count > 0)
        {
            // Decizia D4 (02.15 M5): numai stornarea integrala reface fisa; o cantitate partiala pe linia fisei nu are sens.
            throw CreditErrors.AssetPartial();
        }

        var lines = new List<CreditLineDraft>();
        if (full)
        {
            if (sources.Any(s => s.CreditedQtyBase != 0m || s.CreditedNet != 0m))
            {
                throw CreditErrors.OverInvoiced($"Factura {first.Number} are deja note de credit (și în ciornă); stornați doar liniile rămase.");
            }

            lines.AddRange(sources.Select(s => Reversed(s, s.QtyBase, SalesInvoiceLineSource.CreditedInvoiceLine, null, true, amounts)));
        }
        else
        {
            foreach (var input in request.Lines!)
            {
                var s = sources.FirstOrDefault(x => x.LineId == input.InvoiceLineId)
                    ?? throw SalesErrors.InvalidReference("O linie stornată nu este a facturii.");
                var qty = input.QtyBase ?? s.OpenQtyBase;
                if (qty <= 0m || qty > s.OpenQtyBase)
                {
                    throw CreditErrors.OverInvoiced($"Linia {s.LineNo} a facturii {s.Number}: cantitatea stornată depășește ce a rămas necreditat.");
                }

                lines.Add(Reversed(s, qty, SalesInvoiceLineSource.CreditedInvoiceLine, null, false, amounts));
            }
        }

        var kind = full ? SalesCreditKind.FullReversal : SalesCreditKind.PartialReversal;
        return await SaveAsync(CreditErrors.FromInvoiceBehavior, kind, first, lines, request.ReasonId, request.ReasonNote, request.DocDate,
            full ? request.InvoiceId : null, null, null, null, ct).ConfigureAwait(false);
    }

    /// <summary>Nota returului verificat: fiecare cantitate de creditat se asaza pe liniile de factura ale liniei de aviz, cele mai vechi intai.</summary>
    public async Task<InvoiceWritten> FromReturnAsync(long returnId, DateOnly? docDate, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var companyId = context.CompanyId;
        var detail = await returns.GetAsync(companyId, returnId, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var h = detail.Header;
        if (h.Status != CustomerReturnStatus.Verified)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_DISPOSITION_PENDING", h.Status == CustomerReturnStatus.Closed
                ? "Returul este închis; nota lui de credit există deja sau nu are nimic de creditat."
                : "Returul are linii fără decizie de calitate; nota de credit se emite după decizii.");
        }

        if (h.CreditNoteId is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CREDIT_OVER_INVOICED", $"Returul {h.Number} are deja nota de credit {h.CreditNoteNumber ?? "în ciornă"}.");
        }

        if (h.IsDeposit)
        {
            return await DepositAsync(detail, docDate, ct).ConfigureAwait(false);
        }

        var toCredit = detail.Lines.Where(l => l.CreditQty > 0m && l.DeliveryNoteLineId is not null).ToList();
        if (toCredit.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CREDIT_REFERENCE_MISSING", "Returul nu are cantități facturate de creditat.");
        }

        var sources = await store.GetSourcesAsync(companyId, [], [.. toCredit.Select(l => l.DeliveryNoteLineId!.Value)], ct).ConfigureAwait(false);
        var lines = new List<CreditLineDraft>();
        foreach (var line in toCredit)
        {
            var left = line.CreditQty;
            foreach (var s in sources.Where(x => x.DeliveryNoteLineId == line.DeliveryNoteLineId && x.OpenQtyBase > 0m))
            {
                var take = Math.Min(left, s.OpenQtyBase);
                lines.Add(Reversed(s, take, SalesInvoiceLineSource.ReturnLine, line.Id, true, amounts) with
                {
                    UnitCostRon = line.UnitCostRon, CostAmountRon = line.UnitCostRon is { } unit ? -InvoiceCalculator.Money(unit * take, amounts) : null,
                });
                left -= take;
                if (left == 0m)
                {
                    break;
                }
            }

            if (left > 0m)
            {
                throw CreditErrors.OverInvoiced($"Linia {line.LineNo} a returului {h.Number}: facturile avizului nu mai au atât de creditat.");
            }
        }

        var first = lines[0].Original!;
        if (lines.Any(l => l.Original!.CurrencyCode != first.CurrencyCode))
        {
            throw CreditErrors.Mixed("Liniile returului au fost facturate în monede diferite; creditați-le separat, din fiecare factură.");
        }

        var written = await SaveAsync(CreditErrors.FromReturnBehavior, SalesCreditKind.Return, first, lines, h.ReasonId, h.ReasonNote, docDate, null, returnId, null,
            null, ct).ConfigureAwait(false);
        await returns.SetCreditAsync(companyId, returnId, written.Id, false, context.UserId, ct).ConfigureAwait(false);
        return written;
    }

    /// <summary>
    /// Nota garantiei SGR (V6 3.7 pasul 2, CreditKind 7): pe returul de ambalaje primit, cate o linie negativa pe ambalaj, cantitatea primita × garantia
    /// din retur, fara TVA (categoria O, motivul de scutire implicit al categoriei), in lei; referinta notei e returul, nu o factura.
    /// </summary>
    private async Task<InvoiceWritten> DepositAsync(CustomerReturnDetail detail, DateOnly? docDate, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var h = detail.Header;
        var date = docDate ?? SalesDays.Today(time);
        var ctx = await invoices.GetContextAsync(context.CompanyId, h.PartnerId, date, [], null, ct).ConfigureAwait(false);
        var rates = ctx.VatRates.ToDictionary(r => r.Id);
        var exemption = ctx.Exemptions.Where(e => e.Category == DepositVatCategory).OrderByDescending(e => e.IsDefault).FirstOrDefault();
        var lines = new List<CreditLineDraft>();
        foreach (var line in detail.Lines.Where(l => l.CreditQty > 0m))
        {
            if (!rates.TryGetValue(line.VatRateId, out var rate) || rate.Category != DepositVatCategory)
            {
                throw SalesErrors.InvalidReference($"Garanția ambalajului {line.VariantCode} se creditează fără TVA, în categoria O; schimbați cota ambalajului.");
            }

            var net = InvoiceCalculator.Money(line.CreditQty * line.UnitPrice, amounts);
            lines.Add(new CreditLineDraft(SalesInvoiceLineSource.ReturnLine, null, null, line.Id, line.ItemVariantId, null, line.UomId, -line.CreditQty,
                -line.CreditQty, line.UnitPrice, line.UnitPrice, 0m, line.VatRateId, 0m, DepositVatCategory, exemption?.Id, -net, 1m, line.UnitCostRon,
                line.UnitCostRon is { } unit ? -InvoiceCalculator.Money(unit * line.CreditQty, amounts) : null, null, null));
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CREDIT_REFERENCE_MISSING", "Returul SGR nu are ambalaje primite de creditat.");
        }

        var transaction = await TransactionAsync(CreditErrors.FromReturnBehavior, ct).ConfigureAwait(false);
        var header = new CreditHeader(h.PartnerId, null, h.DeliveryPointId, "RON", 1m, null, false, ctx.DefaultPaymentMethodId, null, null, null);
        var written = await ComposeAsync(transaction.Id, SalesCreditKind.Deposit, header, lines, h.ReasonId, h.ReasonNote, date, null, h.Id, null, null, ctx, ct)
            .ConfigureAwait(false);
        await returns.SetCreditAsync(context.CompanyId, h.Id, written.Id, false, context.UserId, ct).ConfigureAwait(false);
        return written;
    }

    private const string DepositVatCategory = "O";

    /// <summary>Liniile cu fisa ale facturii (FV-MF): linia -> fisa si numarul de inventar; gol pentru celelalte facturi.</summary>
    private async Task<Dictionary<long, (long? AssetId, string? InventoryNumber)>> AssetLinesAsync(long invoiceId, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(context.CompanyId, invoiceId, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false);
        return invoice is null
            ? []
            : invoice.Lines.Where(l => l.AssetId is not null).ToDictionary(l => l.Id, l => (l.AssetId, l.AssetInventoryNumber));
    }

    /// <summary>Valoarea notei pentru diferentele date, fara s-o scrie; limitele creditarii se verifica la creare.</summary>
    public async Task<PriceDifferencePreview> PreviewPriceDifferenceAsync(PreviewPriceDifference request, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        var sources = await SourcesAsync(request.InvoiceId, ct).ConfigureAwait(false);
        return new PriceDifferencePreview(-request.Lines.Sum(input => PriceDifferenceNet(Source(sources, input), input, amounts)));
    }

    private static CreditSourceLine Source(IReadOnlyList<CreditSourceLine> sources, PriceDifferenceInput input) =>
        sources.FirstOrDefault(x => x.LineId == input.InvoiceLineId) ?? throw SalesErrors.InvalidReference("O linie creditată nu este a facturii.");

    private static decimal PriceDifferenceNet(CreditSourceLine source, PriceDifferenceInput input, PrecisionInfo amounts) =>
        InvoiceCalculator.Money((input.QtyBase ?? source.QtyBase) * input.PriceDifference, amounts);

    public async Task<InvoiceWritten> PriceDifferenceAsync(CreatePriceDifferenceCredit request, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        var sources = await SourcesAsync(request.InvoiceId, ct).ConfigureAwait(false);
        // Pe factura FV-MF linia notei pastreaza fisa (decizia D4): diferenta de pret scade venitul 7583 si rezultatul cedarii, nu merge pe 709.
        var assets = await AssetLinesAsync(request.InvoiceId, ct).ConfigureAwait(false);
        var lines = new List<CreditLineDraft>();
        foreach (var input in request.Lines)
        {
            var s = Source(sources, input);
            var asset = assets.GetValueOrDefault(s.LineId);
            var qty = input.QtyBase ?? s.QtyBase;
            var net = PriceDifferenceNet(s, input, amounts);
            if (qty <= 0m || qty > s.QtyBase || net > s.OpenNet)
            {
                throw CreditErrors.OverInvoiced($"Linia {s.LineNo} a facturii {s.Number}: diferența de preț depășește valoarea rămasă a liniei.");
            }

            lines.Add(new CreditLineDraft(SalesInvoiceLineSource.CreditedInvoiceLine, s, s.InvoiceId, null, s.ItemVariantId, s.ServiceText, s.UomId,
                -Share(s.Qty, qty, s.QtyBase), -qty, null, input.PriceDifference, 0m, s.VatRateId, s.VatPercent, s.VatCategoryCode, s.VatExemptionReasonId, -net,
                s.ExchangeRate, null, null, s.CustomerItemCode, s.CnCode, asset.AssetId, asset.InventoryNumber));
        }

        return await SaveAsync(CreditErrors.DiscountBehavior, SalesCreditKind.PriceDifference, sources[0], lines, request.ReasonId, request.ReasonNote,
            request.DocDate, null, null, null, null, ct).ConfigureAwait(false);
    }

    public async Task<InvoiceWritten> ValueAsync(CreateValueCredit request, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var docDate = request.DocDate ?? today;
        var ctx = await invoices.GetContextAsync(companyId, request.PartnerId, docDate, [], null, ct).ConfigureAwait(false);
        var unit = ctx.UnitUomId ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_UOM_MISSING", "Nucleul nu are unitatea generică (C62).");
        var lines = new List<CreditLineDraft>();
        CreditSourceLine? first = null;
        // Facturile cu TVA la incasare dintre cele creditate: nota e cu TVA la incasare daca scade cel putin una (R160).
        HashSet<long?> creditedOnCollection = [];
        var currency = (request.CurrencyCode ?? "RON").Trim().ToUpperInvariant();
        if (request.InvoiceIds is { Count: > 0 } invoiceIds)
        {
            // Pe facturi: repartizat pe (factura, cota) dupa valoarea ramasa necreditata a liniilor.
            foreach (var invoiceId in invoiceIds.Distinct())
            {
                if ((await AssetLinesAsync(invoiceId, ct).ConfigureAwait(false)).Count > 0)
                {
                    // Decizia D4: reducerea pe factura FV-MF se face pe linia fisei (diferenta de pret), ca sa ajusteze venitul vanzarii.
                    throw CreditErrors.AssetValue();
                }
            }

            var sources = await store.GetSourcesAsync(companyId, [.. invoiceIds.Distinct()], null, ct).ConfigureAwait(false);
            if (sources.Count == 0 || await invoices.GetAsync(companyId, sources[0].InvoiceId, context.UserId, today, ct).ConfigureAwait(false) is null)
            {
                throw InvoiceErrors.NotFound();
            }

            first = sources[0];
            creditedOnCollection = [.. sources.Where(s => s.VatOnCollection).Select(s => (long?)s.InvoiceId)];
            currency = first.CurrencyCode.Trim();
            var groups = sources.Where(s => s.SourceKind != SalesInvoiceLineSource.AdvanceSettlement)
                .GroupBy(s => (s.InvoiceId, s.VatRateId, s.VatPercent, s.VatCategoryCode))
                .Select(g => (g.Key, Line: g.First(), Open: g.Sum(s => s.OpenNet))).Where(g => g.Open > 0m).ToList();
            if (groups.Sum(g => g.Open) < request.NetAmount)
            {
                throw CreditErrors.OverInvoiced("Reducerea depășește valoarea rămasă necreditată a facturilor alese.");
            }

            var parts = CreditCalculator.Split(request.NetAmount, [.. groups.Select(g => g.Open)], amounts);
            for (var i = 0; i < groups.Count; i++)
            {
                if (parts[i] > 0m)
                {
                    var s = groups[i].Line;
                    lines.Add(new CreditLineDraft(SalesInvoiceLineSource.ValueCredit, null, s.InvoiceId, null, null, $"Reducere comercială la factura {s.Number}",
                        unit, -1m, -1m, null, parts[i], 0m, s.VatRateId, s.VatPercent, s.VatCategoryCode, s.VatExemptionReasonId, -parts[i], s.ExchangeRate, null,
                        null, null, null));
                }
            }
        }
        else
        {
            // Pe perioada: repartizat pe cote dupa vanzarile nete ale perioadei (V6 4.4).
            var (from, to) = (request.PeriodFrom!.Value, request.PeriodTo!.Value);
            var bases = await store.GetPeriodBaseAsync(companyId, request.PartnerId, from, to, currency, ct).ConfigureAwait(false);
            if (bases.Count == 0)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_CREDIT_REFERENCE_MISSING",
                    $"Clientul nu are vânzări facturate în {currency} între {from:dd.MM.yyyy} și {to:dd.MM.yyyy}.");
            }

            if (bases.Sum(b => b.NetAmount) < request.NetAmount)
            {
                throw CreditErrors.OverInvoiced("Reducerea depășește vânzările perioadei de referință.");
            }

            var parts = CreditCalculator.Split(request.NetAmount, [.. bases.Select(b => b.NetAmount)], amounts);
            for (var i = 0; i < bases.Count; i++)
            {
                if (parts[i] > 0m)
                {
                    var b = bases[i];
                    lines.Add(new CreditLineDraft(SalesInvoiceLineSource.ValueCredit, null, null, null, null,
                        $"Reducere comercială {from:dd.MM.yyyy} – {to:dd.MM.yyyy}", unit, -1m, -1m, null, parts[i], 0m, b.VatRateId, b.VatPercent,
                        b.VatCategoryCode.Trim(), b.VatExemptionReasonId, -parts[i], 1m, null, null, null, null));
                }
            }
        }

        var transaction = await TransactionAsync(CreditErrors.DiscountBehavior, ct).ConfigureAwait(false);
        var header = new CreditHeader(request.PartnerId, first?.PayerPartnerId, first?.DeliveryPointId, currency, first?.ExchangeRate ?? 1m, first?.ExchangeRateDate,
            lines.Exists(l => creditedOnCollection.Contains(l.OriginalInvoiceId)), first?.PaymentMethodId ?? ctx.DefaultPaymentMethodId, first?.SalesAgentId, first?.CostCenterId, first?.ProjectId);
        if (currency != "RON" && first is null)
        {
            throw CreditErrors.Mixed("Reducerea pe o perioadă în valută se acordă pe facturi, ca să ia cursul lor.");
        }

        return await ComposeAsync(transaction.Id, SalesCreditKind.ValueDiscount, header, lines, request.ReasonId, request.ReasonNote, docDate, null, null,
            request.InvoiceIds is { Count: > 0 } ? null : request.PeriodFrom, request.InvoiceIds is { Count: > 0 } ? null : request.PeriodTo, ctx, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Nota de reducere a unui decont de rabat aprobat (V6 3.5): o linie pe cota de TVA, in lei, cu perioada decontului ca referinta.</summary>
    public async Task<InvoiceWritten> RebateAsync(Pricing.RebateSettlementDto settlement, int reasonId, string? reasonNote, DateOnly? docDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        var date = docDate ?? SalesDays.Today(time);
        var ctx = await invoices.GetContextAsync(context.CompanyId, settlement.PartnerId, date, [], null, ct).ConfigureAwait(false);
        var unit = ctx.UnitUomId ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_UOM_MISSING", "Nucleul nu are unitatea generică (C62).");
        var text = $"Rabat {settlement.AgreementCode} {settlement.PeriodFrom:dd.MM.yyyy} – {settlement.PeriodTo:dd.MM.yyyy}";
        var lines = settlement.Vat.Where(v => v.RebateAmount > 0m)
            .Select(v => new CreditLineDraft(SalesInvoiceLineSource.ValueCredit, null, null, null, null, text, unit, -1m, -1m, null, v.RebateAmount, 0m, v.VatRateId,
                v.VatPercent, v.VatCategoryCode.Trim(), v.VatExemptionReasonId, -v.RebateAmount, 1m, null, null, null, null)).ToList();
        var transaction = await TransactionAsync(CreditErrors.DiscountBehavior, ct).ConfigureAwait(false);
        var header = new CreditHeader(settlement.PartnerId, null, null, "RON", 1m, null, false, ctx.DefaultPaymentMethodId, null, null, null);
        return await ComposeAsync(transaction.Id, SalesCreditKind.Rebate, header, lines, reasonId, reasonNote, date, null, null, settlement.PeriodFrom,
            settlement.PeriodTo, ctx, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<CreditSourceLine>> SourcesAsync(long invoiceId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        if (await invoices.GetAsync(companyId, invoiceId, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) is null)
        {
            throw InvoiceErrors.NotFound();
        }

        var sources = await store.GetSourcesAsync(companyId, [invoiceId], null, ct).ConfigureAwait(false);
        if (sources.Count == 0 || sources[0].IsReversal || sources[0].Status is not (SalesInvoiceStatus.Validated or SalesInvoiceStatus.Paid))
        {
            throw CreditErrors.Mixed("Se creditează doar o factură validată, nestornată, care nu este ea însăși o notă de credit.");
        }

        return sources;
    }

    private static CreditLineDraft Reversed(CreditSourceLine s, decimal qtyBase, SalesInvoiceLineSource kind, long? returnLineId, bool withCost,
        PrecisionInfo amounts)
    {
        var net = CreditCalculator.ReversedNet(s.NetAmount, s.QtyBase, s.CreditedQtyBase, s.CreditedNet, qtyBase, amounts);
        return new CreditLineDraft(kind, s, s.InvoiceId, returnLineId, s.ItemVariantId, s.ServiceText, s.UomId, -Share(s.Qty, qtyBase, s.QtyBase), -qtyBase,
            s.ListPrice, s.UnitPrice, s.DiscountPct, s.VatRateId, s.VatPercent, s.VatCategoryCode, s.VatExemptionReasonId, -net, s.ExchangeRate,
            withCost ? s.UnitCostRon : null, withCost && s.CostAmountRon is { } cost && s.QtyBase != 0m ? -InvoiceCalculator.Money(cost * qtyBase / s.QtyBase, amounts) : null,
            s.CustomerItemCode, s.CnCode);
    }

    private static decimal Share(decimal qty, decimal qtyBase, decimal lineQtyBase) =>
        lineQtyBase == 0m ? qty : PrecisionRounding.Stored(qty * qtyBase / lineQtyBase);

    private async Task<TransactionTypeDto> TransactionAsync(string behavior, CancellationToken ct) =>
        (await transactions.ListForUserAsync(context.CompanyId, SalesDocumentTypes.CreditNote, ct).ConfigureAwait(false)).FirstOrDefault(t => t.Behavior == behavior)
        ?? throw SalesErrors.InvalidReference("Nu aveți o tranzacție activă pentru acest fel de notă de credit.");

    private async Task<InvoiceWritten> SaveAsync(string behavior, SalesCreditKind kind, CreditSourceLine first, IReadOnlyList<CreditLineDraft> lines, int reasonId,
        string? reasonNote, DateOnly? docDate, long? reversedInvoiceId, long? returnId, DateOnly? periodFrom, DateOnly? periodTo, CancellationToken ct)
    {
        var date = docDate ?? SalesDays.Today(time);
        var transaction = await TransactionAsync(behavior, ct).ConfigureAwait(false);
        var ctx = await invoices.GetContextAsync(context.CompanyId, first.PartnerId, date, [], null, ct).ConfigureAwait(false);
        var header = new CreditHeader(first.PartnerId, first.PayerPartnerId, first.DeliveryPointId, first.CurrencyCode.Trim(), first.ExchangeRate,
            first.ExchangeRateDate, lines.Any(l => l.Original is { VatOnCollection: true }), first.PaymentMethodId, first.SalesAgentId, first.CostCenterId, first.ProjectId);
        return await ComposeAsync(transaction.Id, kind, header, lines, reasonId, reasonNote, date, reversedInvoiceId, returnId, periodFrom, periodTo, ctx, ct)
            .ConfigureAwait(false);
    }

    private async Task<InvoiceWritten> ComposeAsync(int transactionTypeId, SalesCreditKind kind, CreditHeader h, IReadOnlyList<CreditLineDraft> drafts, int reasonId,
        string? reasonNote, DateOnly docDate, long? reversedInvoiceId, long? returnId, DateOnly? periodFrom, DateOnly? periodTo, InvoiceContext ctx,
        CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        if (drafts.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVOICE_EMPTY", "Nota de credit are cel puțin o linie.");
        }

        var ron = h.CurrencyCode == "RON";
        var lines = new List<InvoiceLineSave>();
        short lineNo = 0;
        foreach (var d in drafts)
        {
            lineNo++;
            var vat = InvoiceCalculator.Money(d.NetAmount * d.VatPercent / 100m, amounts);
            lines.Add(new InvoiceLineSave(lineNo, d.SourceKind, null, null, d.ItemVariantId, d.ServiceText, d.UomId, d.Qty, d.QtyBase, d.ListPrice, d.UnitPrice,
                d.DiscountPct, d.VatRateId, d.VatPercent, d.VatCategoryCode.Trim(), d.VatExemptionReasonId, d.NetAmount, vat,
                ron ? d.NetAmount : InvoiceCalculator.Money(d.NetAmount * d.ExchangeRate, amounts), ron ? vat : InvoiceCalculator.Money(vat * d.ExchangeRate, amounts),
                d.CustomerItemCode, d.CnCode, null, null, d.UnitCostRon, d.CostAmountRon, OriginalInvoiceLineId: d.Original?.LineId,
                OriginalInvoiceId: d.OriginalInvoiceId, ReturnLineId: d.ReturnLineId, AssetId: d.AssetId, AssetInventoryNumber: d.AssetInventoryNumber));
        }

        var exemptions = ctx.Exemptions.ToDictionary(e => e.Id);
        var summary = InvoiceCalculator.Summarize(lines.Select(l => new InvoiceVatLine(l.VatCategoryCode, l.VatPercent, l.NetAmount, l.NetAmountRon,
            l.VatExemptionReasonId is { } r && exemptions.TryGetValue(r, out var e) ? e.Code : null,
            l.VatExemptionReasonId is { } t && exemptions.TryGetValue(t, out var m) ? m.MentionText : null)), h.CurrencyCode, h.ExchangeRate, amounts);
        var totals = InvoiceCalculator.Totals(summary);
        IReadOnlyList<InvoiceDue> dues = totals.TotalAmount == 0m ? [] : [new InvoiceDue(1, docDate, totals.TotalAmount)];
        var save = new InvoiceSave(null, transactionTypeId, SalesInvoiceKind.Standard, docDate, null, h.PartnerId, h.PayerPartnerId, h.DeliveryPointId, null, null,
            h.CurrencyCode, h.ExchangeRate, h.ExchangeRateDate, h.VatOnCollection, h.PaymentMethodId, 0, null, docDate, null, null, null, h.SalesAgentId,
            h.CostCenterId, h.ProjectId, totals.NetAmount, totals.VatAmount, totals.TotalAmount, totals.TotalAmount, totals.NetAmountRon, totals.VatAmountRon,
            totals.TotalAmountRon, lines.Sum(l => l.CostAmountRon ?? 0m), null, InvoiceCalculator.LegalMentions(summary, h.VatOnCollection), lines, summary, dues,
            null, IsReversal: true, CreditKind: kind, ReversedInvoiceId: reversedInvoiceId, ReasonId: reasonId,
            ReasonNote: string.IsNullOrWhiteSpace(reasonNote) ? null : reasonNote.Trim(), CustomerReturnId: returnId, CreditPeriodFrom: periodFrom,
            CreditPeriodTo: periodTo);
        return await invoices.SaveAsync(context.CompanyId, save, context.UserId, ct).ConfigureAwait(false);
    }

    private sealed record CreditHeader(int PartnerId, int? PayerPartnerId, int? DeliveryPointId, string CurrencyCode, decimal ExchangeRate,
        DateOnly? ExchangeRateDate, bool VatOnCollection, int? PaymentMethodId, int? SalesAgentId, int? CostCenterId, int? ProjectId);
}
