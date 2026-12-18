using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Returns;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Credits;

/// <summary>
/// Validarea notei de credit intr-o singura tranzactie (V6 3.3, 3.4, 3.8): perioada deschisa, numarul fiscal (seria notelor de credit din setari, altfel
/// seria facturilor), verificarile de creditare sub blocarea facturilor initiale, aprobarea peste plafon (52723), storno integral — factura initiala in
/// Stornata, legaturile ei eliberate (avizele si comanda redevin de facturat) —, returul inchis, coada e-Factura si FacturaEmisa cu IsReversal.
/// </summary>
public sealed class CreditNoteValidation(IInvoiceStore invoices, ICreditNoteStore store, ICustomerReturnStore returns, IPeriodLock periods,
    INumberSeriesService numbers, IDocumentLinkService links, IOutbox outbox, IWorkingCalendar calendar, InvoiceSender sender, ICurrentContext context,
    EInvoices.EInvoiceSubmitter einvoice, IPrecisionService precision,
    IAuditScope audit, TimeProvider time, Invoices.AssetSaleInvoicing assets)
{
    public async Task<InvoiceState> ValidateAsync(SalesInvoiceDetail note, byte[] rowVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var h = note.Header;
        if (!context.HasPermission(SalesPermissions.CreditNoteValidate))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "SALES_CREDIT_VALIDATE_RIGHT", "Validarea notelor de credit cere dreptul „Validarea notelor de credit”.");
        }

        if (await periods.IsClosedAsync(companyId, h.DocDate, ct).ConfigureAwait(false))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_PERIOD_CLOSED", $"Luna datei {h.DocDate:dd.MM.yyyy} este închisă.");
        }

        if (note.DueDates.Sum(d => d.Amount) != h.AmountDue)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INV_DUE_SPLIT", "Suma scadențelor nu este egală cu suma notei de credit.");
        }

        var ctx = await invoices.GetContextAsync(companyId, h.PartnerId, h.DocDate, [], null, ct).ConfigureAwait(false);
        var settings = await returns.GetSettingsAsync(companyId, ct).ConfigureAwait(false);
        var allocated = await numbers.NextAsync(companyId, SalesDocumentTypes.Invoice, h.DocDate, ct,
            choice: new NumberSeriesChoice(SeriesId: settings.CreditNoteSeriesId, UserId: context.UserId)).ConfigureAwait(false);
        var eStatus = InvoiceCalculator.EInvoiceStatusAtValidation(ctx, h.DocDate);
        DateOnly? deadline = null;
        if (eStatus == SalesEInvoiceStatus.ToSend)
        {
            var holidays = await calendar.GetHolidaysAsync(h.DocDate, h.DocDate.AddDays(ctx.EInvoiceSendDeadlineDays * 3 + 30), ct).ConfigureAwait(false);
            deadline = InvoiceCalculator.AddWorkingDays(h.DocDate, ctx.EInvoiceSendDeadlineDays, holidays.Contains);
        }

        await invoices.ValidateAsync(companyId, h.Id, allocated, [], eStatus, deadline, rowVersion, context.UserId, ct).ConfigureAwait(false);
        var (version, reopened) = await store.ValidateAsync(companyId, h.Id, context.UserId, ct).ConfigureAwait(false);
        var warnings = new List<string>();
        IReadOnlyDictionary<long, int?>? assetCostCenters = null;
        if (h.CreditKind == SalesCreditKind.PriceDifference && note.Lines.Any(l => l.AssetId is not null))
        {
            // Diferenta de pret pe factura FV-MF (decizia D4, 02.15 M5): venitul iesirii IMF-VZ scade, fisa ramane iesita.
            assetCostCenters = await assets.AdjustIncomeAsync(note, ct).ConfigureAwait(false);
        }

        if (h.CreditKind == SalesCreditKind.FullReversal && h.ReversedInvoiceId is { } reversedId)
        {
            // Legaturile facturii stornate se elibereaza: avizele si liniile de comanda redevin de facturat (V6 3.4).
            await links.DeactivateAsync(InvoiceErrors.Ref(reversedId), ct).ConfigureAwait(false);
            // Factura FV-MF stornata integral: iesirea IMF-VZ se storneaza in aceeasi tranzactie (V6, 02.15 M5 3.2); cu luna iesirii inchisa fisa
            // revine in luna notei de credit, cu avertisment (M5 4.5).
            if (await assets.ReverseAsync(reversedId, h.DocDate, ct).ConfigureAwait(false) is { } warning)
            {
                warnings.Add(warning);
            }
        }

        // Cu portul Integrarilor pornit, nota de credit intra in coada e-Factura (UBL 381 → standard CN) in tranzactia validarii (02.14 4.3).
        var queued = await einvoice.SubmitOnValidationAsync(h.Id, ct).ConfigureAwait(false);
        var issued = await invoices.GetAsync(companyId, h.Id, 0, today, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (queued is not null)
        {
            version = issued.Header.RowVersion;
        }

        var rateCodes = ctx.VatRates.ToDictionary(r => r.Id, r => r.Code);
        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(InvoiceEvents.Issued(issued, new Dictionary<long, InvoiceDeliverySource>(), rateCodes, companyId, context.CorrelationId,
            amounts, assetCostCenters), ct)
            .ConfigureAwait(false);
        var emailed = await sender.SendOnValidationAsync(h.Id, ct).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", h.Id, new
        {
            Number = allocated.Formatted, CreditNote = true, h.CreditKind, h.ReversedInvoiceId, h.CustomerReturnId, h.TotalAmountRon, ReopenedNotes = reopened,
            EInvoice = eStatus, EInvoiceQueued = queued is not null,
        });
        return new InvoiceState(h.Id, allocated.Formatted, SalesInvoiceStatus.Validated, emailed?.RowVersion ?? version, warnings);
    }
}

internal sealed class CreateInvoiceReversalHandler(CreditNoteBuilder builder, IAuditScope audit) : ICommandHandler<CreateInvoiceReversal, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreateInvoiceReversal request, CancellationToken cancellationToken)
    {
        var written = await builder.ReversalAsync(request, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { CreditNote = true, request.InvoiceId, Full = request.Lines is not { Count: > 0 }, request.ReasonId });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class CreateCreditFromReturnHandler(CreditNoteBuilder builder, IAuditScope audit) : ICommandHandler<CreateCreditFromReturn, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreateCreditFromReturn request, CancellationToken cancellationToken)
    {
        var written = await builder.FromReturnAsync(request.ReturnId, request.DocDate, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { CreditNote = true, request.ReturnId });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class PreviewPriceDifferenceHandler(CreditNoteBuilder builder) : IQueryHandler<PreviewPriceDifference, PriceDifferencePreview>
{
    public Task<PriceDifferencePreview> Handle(PreviewPriceDifference request, CancellationToken cancellationToken) =>
        builder.PreviewPriceDifferenceAsync(request, cancellationToken);
}

internal sealed class CreatePriceDifferenceCreditHandler(CreditNoteBuilder builder, IAuditScope audit)
    : ICommandHandler<CreatePriceDifferenceCredit, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreatePriceDifferenceCredit request, CancellationToken cancellationToken)
    {
        var written = await builder.PriceDifferenceAsync(request, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { CreditNote = true, PriceDifference = true, request.InvoiceId, request.ReasonId });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class CreateValueCreditHandler(CreditNoteBuilder builder, IAuditScope audit) : ICommandHandler<CreateValueCredit, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreateValueCredit request, CancellationToken cancellationToken)
    {
        var written = await builder.ValueAsync(request, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new
        {
            CreditNote = true, Value = request.NetAmount, request.PartnerId, request.InvoiceIds, request.PeriodFrom, request.PeriodTo, request.ReasonId,
        });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

/// <summary>
/// Refacturarea unei facturi stornate integral (V6 3.4): ciorna noua din aceleasi avize, linii de comanda sau linii fara sursa, cu antetul facturii
/// initiale si referinta la ea. Facturile cu alta sursa (plan, consignatie, avans, cu livrare) se refac din sursa lor.
/// </summary>
public sealed class Reinvoicing(IInvoiceStore invoices, InvoiceBuilder builder, ITransactionTypeService transactions, IDocumentLinkService links,
    ICurrentContext context, TimeProvider time)
{
    public async Task<InvoiceWritten> CreateAsync(long reversedInvoiceId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var original = await invoices.GetAsync(companyId, reversedInvoiceId, context.UserId, today, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = original.Header;
        if (h.Status != SalesInvoiceStatus.Reversed || h.IsReversal)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_REINVOICE_STATE", "Se refacturează doar o factură stornată integral.");
        }

        var kinds = original.Lines.Select(l => l.SourceKind).Distinct().ToList();
        if (h.InvoiceKind != SalesInvoiceKind.Standard || kinds.Count != 1
            || kinds[0] is not (SalesInvoiceLineSource.DeliveryNote or SalesInvoiceLineSource.Order or SalesInvoiceLineSource.Manual))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_REINVOICE_UNSUPPORTED",
                "Factura nu se reface automat: facturile din plan, de consignație, de avans, cu livrare sau cu avansuri regularizate se refac din sursa lor.");
        }

        var transaction = await transactions.GetAsync(h.TransactionTypeId, ct).ConfigureAwait(false);
        IReadOnlyList<InvoiceLineSave> lines;
        var noteOfLine = new Dictionary<long, long>();
        if (kinds[0] == SalesInvoiceLineSource.DeliveryNote)
        {
            var (fromNotes, sources) = await builder.FromDeliveryNotesAsync([.. original.Lines.Select(l => new GenerationPick(SalesDocumentTypes.DeliveryNote,
                l.DeliveryNoteId!.Value, l.DeliveryNoteLineId, l.QtyBase, null, null))], null, ct).ConfigureAwait(false);
            foreach (var s in sources)
            {
                noteOfLine[s.LineId] = s.DeliveryNoteId;
            }

            lines = fromNotes;
        }
        else if (kinds[0] == SalesInvoiceLineSource.Order)
        {
            (lines, _) = await builder.FromOrderAsync([.. original.Lines.Select(l => new GenerationPick(SalesDocumentTypes.Order, l.SalesOrderId!.Value,
                l.SalesOrderLineId, l.QtyBase, null, null))], null, ct).ConfigureAwait(false);
        }
        else
        {
            lines = InvoiceBuilder.Existing(original);
        }

        var draft = new InvoiceDraft(null, transaction, SalesInvoiceKind.Standard, today, h.PartnerId, h.CurrencyCode, h.PaymentTermDays, h.PaymentMethodId,
            h.PaymentScheduleTemplateId, h.CustomerOrderRef, h.ContractRef, h.BuyerReference, h.Notes, h.WarehouseId, h.DeliveryPointId, null, lines, null,
            h.PayerPartnerId, h.SalesAgentId, CostCenterId: h.CostCenterId, ProjectId: h.ProjectId);
        var save = await builder.ComposeAsync(draft, ct).ConfigureAwait(false) with { ReplacesInvoiceId = h.Id };
        var written = await invoices.SaveAsync(companyId, save, context.UserId, ct).ConfigureAwait(false);
        await InvoiceLinks.ReplaceAsync(links, companyId, written.Id, transaction.Id, InvoiceLinks.Build(save.Lines, written.LineIds, noteOfLine, false), ct)
            .ConfigureAwait(false);
        return written;
    }
}

internal sealed class ReverseAndReinvoiceHandler(CreditNoteBuilder builder, CreditNoteValidation validation, Reinvoicing reinvoicing, IInvoiceStore invoices,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ReverseAndReinvoice, ReinvoiceResult>
{
    public async Task<ReinvoiceResult> Handle(ReverseAndReinvoice request, CancellationToken cancellationToken)
    {
        var written = await builder.ReversalAsync(new CreateInvoiceReversal(request.InvoiceId, request.ReasonId, request.ReasonNote), cancellationToken)
            .ConfigureAwait(false);
        var note = await invoices.GetAsync(context.CompanyId, written.Id, 0, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        var state = await validation.ValidateAsync(note, written.RowVersion, cancellationToken).ConfigureAwait(false);
        var fresh = await reinvoicing.CreateAsync(request.InvoiceId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.InvoiceId, new { ReversedBy = state.Number, CreditNoteId = written.Id, NewInvoiceId = fresh.Id, request.ReasonId });
        return new ReinvoiceResult(written.Id, state.Number, fresh.Id, fresh.RowVersion);
    }
}

internal sealed class ReinvoiceReversedHandler(Reinvoicing reinvoicing, IAuditScope audit) : ICommandHandler<ReinvoiceReversed, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ReinvoiceReversed request, CancellationToken cancellationToken)
    {
        var written = await reinvoicing.CreateAsync(request.InvoiceId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { Replaces = request.InvoiceId });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class SubmitCreditForApprovalHandler(ICreditNoteStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SubmitCreditForApproval, CreditApprovalState>
{
    public async Task<CreditApprovalState> Handle(SubmitCreditForApproval request, CancellationToken cancellationToken)
    {
        var state = await store.ApprovalAsync(context.CompanyId, request.Id, 1, request.Comment, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.Id, new { CreditApproval = "Requested", state.RequiredApprovalLevel });
        return state;
    }
}

internal sealed class DecideCreditApprovalHandler(ICreditNoteStore store, ICurrentContext context, IAuditScope audit, ISalesExceptionWriter? exceptions = null)
    : ICommandHandler<DecideCreditApproval, CreditApprovalState>
{
    public async Task<CreditApprovalState> Handle(DecideCreditApproval request, CancellationToken cancellationToken)
    {
        var state = await store.ApprovalAsync(context.CompanyId, request.Id, (byte)(request.Approve ? 2 : 3), request.Comment, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.Id, new { CreditApproval = request.Approve ? "Approved" : "Rejected", state.RequiredApprovalLevel });
        if (request.Approve && exceptions is not null)
        {
            // Jurnalul de exceptii (V7 3.7): nota de credit aprobata peste pragul emitentului.
            await exceptions.WriteAsync(new SalesExceptionDto(context.CompanyId, SalesExceptionCodes.CreditNoteApproval, SalesDocumentTypes.Invoice, request.Id, null, null,
                null, null, null, context.UserId, context.UserId, string.IsNullOrWhiteSpace(request.Comment) ? "Notă de credit aprobată" : request.Comment.Trim()),
                cancellationToken).ConfigureAwait(false);
        }
        return state;
    }
}
