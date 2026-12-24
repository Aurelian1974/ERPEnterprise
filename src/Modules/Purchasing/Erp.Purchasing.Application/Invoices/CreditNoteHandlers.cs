using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Avansurile, notele de credit și stornarea internă a facturii de furnizor (02.04, A5 4.9, 4.11; pasul A5.3).

/// <summary>Închiderea diferențelor „notă de credit cerută” de nota de credit validată (A5 4.11) și blocarea la plată recalculată.</summary>
internal static class CreditNoteRules
{
    /// <summary>
    /// Repartizarea liniei de notă de credit, după cea a liniei de factură corectate (R210): aceleași procente, sau sumele ei în proporția valorii creditate,
    /// ultima parte luând restul.
    /// </summary>
    public static IReadOnlyList<InvoiceSplitInput> SplitsOf(IReadOnlyList<InvoiceSplitDto> invoiceSplits, decimal invoiceNet, decimal creditNet, PrecisionInfo amounts)
    {
        if (invoiceSplits[0].Pct is not null || invoiceNet == 0m)
        {
            return [.. invoiceSplits.Select(x => new InvoiceSplitInput(x.CostCenterId, x.ProjectId, x.Pct, x.Amount))];
        }

        var result = new List<InvoiceSplitInput>();
        var left = creditNet;
        for (var i = 0; i < invoiceSplits.Count; i++)
        {
            var amount = i == invoiceSplits.Count - 1 ? left : PrecisionRounding.Amount(invoiceSplits[i].Amount!.Value * creditNet / invoiceNet, amounts);
            left -= amount;
            if (amount != 0m)
            {
                result.Add(new InvoiceSplitInput(invoiceSplits[i].CostCenterId, invoiceSplits[i].ProjectId, null, amount));
            }
        }

        return result;
    }

    /// <summary>
    /// FS-FF nu preia linii de imobilizare ale facturii (NonStockAssetKind 1 mijloc fix, 2 investiție în curs): nota s-ar conta pe cheltuială, nu pe 231 (R210, 53420).
    /// Se verifică la generare și la validare, pe liniile facturilor corectate.
    /// </summary>
    public static void EnsureNoAssetLines(IEnumerable<SupplierInvoiceDetail> correctedInvoices, IReadOnlyCollection<long> creditedLineIds)
    {
        if (correctedInvoices.Any(invoice => invoice.Lines.Any(l => l.NonStockAssetKind > 0 && creditedLineIds.Contains(l.Id))))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditAssetLine, "Nota de credit pe linii de imobilizare nu e încă disponibilă.");
        }
    }

    public static async Task CloseRequestsAsync(ISupplierInvoiceStore store, PurchaseSettingsDto settings, IOutbox outbox, ICurrentContext context, long invoiceId,
        string creditNoteNumber, CancellationToken ct)
    {
        var invoice = await store.GetAsync(context.CompanyId, invoiceId, ct).ConfigureAwait(false);
        if (invoice is null || invoice.Header.Status != SupplierInvoiceStatus.Validated
            || !(invoice.Matches ?? []).Any(m => m.Decision == MatchDecision.CreditNoteRequested))
        {
            return;
        }

        var status = await store.CloseCreditRequestsAsync(context.CompanyId, invoiceId, $"Notă de credit {creditNoteNumber}", context.UserId, ct).ConfigureAwait(false);
        var h = invoice.Header;
        var decisions = (invoice.Matches ?? []).Select(m => m.Decision == MatchDecision.CreditNoteRequested ? MatchDecision.CorrectedByDocument : m.Decision);
        var reason = InvoiceControlRules.BlockReason(settings, status, decisions, InvoiceControlRules.ApprovalRequired(invoice, settings) && h.ApprovalStatus != 2,
            h.PaymentBlockReason == 3 ? null : h.PaymentBlockReason);
        await PaymentBlocks.ApplyAsync(store, outbox, context, invoiceId, h.PaymentBlockReason, reason, ct).ConfigureAwait(false);
    }
}

internal sealed class GenerateSupplierCreditNoteValidator : AbstractValidator<GenerateSupplierCreditNote>
{
    public GenerateSupplierCreditNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de factură sau de retur.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType is PurchaseDocumentTypes.SupplierInvoice or PurchaseDocumentTypes.SupplierReturn
                && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Nota de credit preia linii de factură sau de retur, cu cantitate pozitivă.");
        RuleFor(x => x).Must(x => x.Picks.Select(p => p.SourceDocumentType).Distinct().Count() <= 1)
            .WithMessage("Nota de credit preia fie linii de factură (FS-FF), fie linii de retur (FS-RT).").OverridePropertyName("Picks");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

/// <summary>
/// Nota de credit din factură (FS-FF) sau din retur (FS-RT), A5 4.11: liniile alese, cu cantitatea cu minus, prețul, reducerea, cota și tipul TVA din sursă; legăturile CREDIT
/// rămân în ciornă până la validare. FS-FF ține minte factura corectată (ReversedInvoiceId), pentru partida F3.
/// </summary>
internal sealed class GenerateSupplierCreditNoteHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, IPrecisionService precision,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateSupplierCreditNote, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(GenerateSupplierCreditNote request, CancellationToken cancellationToken)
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
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Nota de credit preia surse ale unui singur furnizor și într-o singură monedă.");
        }

        var partner = await builder.PartnerAsync(first.PartnerId, cancellationToken).ConfigureAwait(false);
        var percents = await store.GetVatPercentsAsync([.. rows.Select(r => r.VatRateId).Distinct()], cancellationToken).ConfigureAwait(false);
        var drafts = rows.Select(r =>
        {
            var percent = percents[r.VatRateId];
            var kind = r.LineKind is { } k ? (InvoiceLineKind)k : r.IsStockable ? InvoiceLineKind.Goods : InvoiceLineKind.Service;
            var type = r.VatOperationType ?? SupplierInvoiceBuilder.ProposeVatType(partner, percent, kind == InvoiceLineKind.Service);
            return new InvoiceLineDraft(kind, r.ItemVariantId, r.UomId, r.UomFactor, -(r.PickQtyBase / r.UomFactor), r.UnitPrice, r.DiscountPct, r.VatRateId, percent, type,
                r.DeductiblePct ?? (type == "A-NOD" ? 0m : 100m), 0m, r.CostCenterId, r.ProjectId, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, null);
        }).ToList();

        // Facturile corectate de FS-FF: nota se contează din liniile ei (R210), deci ia de pe ele cursul și repartizarea pe centre de cost.
        var corrected = new Dictionary<long, SupplierInvoiceDetail>();
        foreach (var invoiceId in rows.Where(r => r.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(r => r.SourceDocumentId).Distinct())
        {
            corrected[invoiceId] = await store.GetAsync(companyId, invoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        }

        CreditNoteRules.EnsureNoAssetLines(corrected.Values, [.. rows.Where(r => r.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(r => r.SourceLineId)]);

        // Cu linii din facturi la cursuri diferite nota nu ar avea un singur curs.
        (decimal Rate, DateOnly? RateDate)? correctedRate = null;
        if (corrected.Count > 0 && first.CurrencyCode.Trim() != "RON")
        {
            if (rows.Any(r => r.ExchangeRate != first.ExchangeRate))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Nota de credit în valută corectează facturi cu același curs; alegeți liniile unei singure facturi.");
            }

            var header = corrected[first.SourceDocumentId].Header;
            correctedRate = (header.ExchangeRate, header.ExchangeRateDate);
        }

        var save = await builder.BuildAsync(null, SupplierInvoiceKind.CreditNote, request.TransactionTypeId, partner, first.CurrencyCode.Trim(), request.Header, drafts, null,
            null, cancellationToken, correctedRate).ConfigureAwait(false);
        if (first.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice)
        {
            save = save with { ReversedInvoiceId = first.SourceDocumentId };
        }

        if (corrected.Count > 0)
        {
            var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
            var splits = new List<InvoiceSplitSave>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].SourceDocumentType != PurchaseDocumentTypes.SupplierInvoice)
                {
                    continue;
                }

                var invoice = corrected[rows[i].SourceDocumentId];
                var own = (invoice.Splits ?? []).Where(x => x.LineId == rows[i].SourceLineId).ToList();
                if (own.Count > 0)
                {
                    var given = CreditNoteRules.SplitsOf(own, invoice.Lines.First(l => l.Id == rows[i].SourceLineId).NetAmount, save.Lines[i].NetAmount, amounts);
                    splits.AddRange(InvoiceControlRules.Splits(save.Lines[i], given, save.ExchangeRate, amounts));
                }
            }

            save = save with { Splits = splits };
        }

        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierCreditNote, written.Id), request.TransactionTypeId,
            SupplierInvoiceBuilder.Links(save, written.LineIds), LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { CreditNote = true, save.PartnerId, save.SupplierDocNo, Lines = save.Lines.Count, save.NetAmountRon });
        return new SupplierInvoiceSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class CreateAdvanceInvoiceValidator : AbstractValidator<CreateAdvanceInvoice>
{
    public CreateAdvanceInvoiceValidator()
    {
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți articolul de serviciu pentru avans.");
        RuleFor(x => x.NetAmount).GreaterThan(0m).When(x => x.NetAmount is not null).WithMessage("Avansul are o sumă pozitivă.");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

/// <summary>
/// Factura de avans (A5 4.9): furnizorul și moneda din comanda trimisă sau confirmată, suma dată sau procentul de avans al comenzii aplicat valorii ei fără TVA, pe tranzacția
/// manuală implicită; linia de avans (LineKind 4) cu cota articolului. Comanda rămâne pe factură (AdvanceOrderId), pentru regularizare.
/// </summary>
internal sealed class CreateAdvanceInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders, ITransactionTypeService transactions,
    IPrecisionService precision, ICurrentContext context, IAuditScope audit) : ICommandHandler<CreateAdvanceInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(CreateAdvanceInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var order = await orders.GetAsync(companyId, request.OrderId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Comanda nu există.");
        if (order.Header.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.Confirmed))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Avansul se facturează pe o comandă aprobată, trimisă sau confirmată, încă neînchisă.");
        }

        var amount = request.NetAmount ?? PrecisionRounding.Amount(order.Header.NetAmount * order.Header.AdvancePct / 100m, amounts);
        if (amount <= 0m)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Comanda nu are procent de avans; introduceți suma avansului.");
        }

        var transaction = await ManualTransactions.RequireAsync(transactions, companyId, null, PurchaseDocumentTypes.SupplierInvoice, cancellationToken).ConfigureAwait(false);
        var partner = await builder.PartnerAsync(order.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        var data = await orders.LoadLineDataAsync(companyId, partner.PartnerId, [new OrderItemKey(request.ItemVariantId, null)], cancellationToken).ConfigureAwait(false);
        var item = data.Items.FirstOrDefault(i => i.ItemVariantId == request.ItemVariantId);
        if (item?.FactorToBase is not { } factor || item.IsStockable)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Avansul se facturează pe un articol de serviciu.");
        }

        var vatRateId = request.VatRateId ?? item.VatRateId;
        var percent = (await store.GetVatPercentsAsync([vatRateId], cancellationToken).ConfigureAwait(false))[vatRateId];
        var type = SupplierInvoiceBuilder.ProposeVatType(partner, percent, true);
        var draft = new InvoiceLineDraft(InvoiceLineKind.AdvanceSettlement, request.ItemVariantId, item.UomId, factor, 1m, amount, 0m, vatRateId, percent, type,
            type == "A-NOD" ? 0m : 100m, 0m, request.Header.CostCenterId, request.Header.ProjectId, null, null, null, $"Avans comanda {order.Header.Number}");
        var save = await builder.BuildAsync(null, SupplierInvoiceKind.Advance, transaction.Id, partner, order.Header.CurrencyCode.Trim(), request.Header, [draft], null, null,
            cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save with { AdvanceOrderId = order.Header.Id }, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { Advance = true, OrderId = order.Header.Id, NetAmount = amount });
        return new SupplierInvoiceSaved(written.Id, written.RowVersion, []);
    }
}

/// <summary>
/// Stornarea internă (A5 4.11): fără plăți alocate pe partidă (53413), un document FS cu liniile cu minus, în luna contabilă a facturii dacă e deschisă; legăturile facturii se
/// dezactivează (NIR-urile și comenzile redevin nefacturate), iar FacturaFurnizorValidata a stornării închide partida și inversează nota.
/// </summary>
internal sealed class ReverseSupplierInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, INumberSeriesService numbers,
    IPurchaseSettingsStore settingsStore, IOpenItemAllocationQuery allocations, SourceStateRefresher refresher, IEInvoiceInboxStore inbox, IOutbox outbox,
    ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ReverseSupplierInvoice, SupplierInvoiceValidated>
{
    public async Task<SupplierInvoiceValidated> Handle(ReverseSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status != SupplierInvoiceStatus.Validated || h.IsInternalReversal)
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Se stornează doar o factură validată, o singură dată.");
        }

        if (await allocations.GetAllocatedAmountAsync(companyId, FacturaFurnizorValidata.DocumentType, h.Id, cancellationToken).ConfigureAwait(false) != 0m)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.ReversalHasPayments, "Factura are plăți alocate; desfaceți întâi alocarea în Finanțe.");
        }

        // Liniile de imobilizare preluate în registru (02.15 M2.4) sau rezervate de o ciornă: întâi se stornează intrarea (50046).
        var assetLines = invoice.Lines.Where(l => l.NonStockAssetKind > 0).Select(l => l.Id).ToList();
        if (assetLines.Count > 0)
        {
            await links.EnsureSourceFreeAsync(new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(h.DocKind), h.Id), assetLines, cancellationToken)
                .ConfigureAwait(false);
        }

        var accountingDate = await builder.AccountingDateAsync(h.AccountingDate, null, cancellationToken).ConfigureAwait(false);
        await settingsStore.EnsureAsync(companyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierCreditNote, accountingDate, cancellationToken).ConfigureAwait(false)).Formatted;
        var reversalId = await store.ReverseAsync(companyId, h.Id, number, accountingDate, request.Reason?.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);

        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(h.DocKind), h.Id), cancellationToken).ConfigureAwait(false);
        var sources = invoice.Lines.Where(l => l.SourceDocumentType is not null).Select(l => (l.SourceDocumentType!, l.SourceDocumentId!.Value)).Distinct().ToList();
        await refresher.RefreshAsync(sources, null, cancellationToken).ConfigureAwait(false);
        await inbox.ReopenForInvoiceAsync(companyId, h.Id, context.UserId, cancellationToken).ConfigureAwait(false);

        var reversal = await store.GetAsync(companyId, reversalId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await outbox.EnqueueAsync(SupplierInvoiceRules.ToEvent(reversal, number, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);
        if (SupplierInvoiceRules.AssetPriceDifferences(reversal, number, companyId, context.CorrelationId) is { } differences)
        {
            await outbox.EnqueueAsync(differences, cancellationToken).ConfigureAwait(false);
        }
        audit.Describe("Purch.SupplierInvoice", h.Id, new { Reversed = true, ReversalId = reversalId, Number = number, request.Reason });
        return new SupplierInvoiceValidated(reversalId, number, reversal.Header.TotalAmountRon, null, [], reversal.Header.RowVersion);
    }
}
