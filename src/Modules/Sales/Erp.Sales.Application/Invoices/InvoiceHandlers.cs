using Erp.Core.Contracts;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Invoices;

internal sealed class GetInvoicesHandler(IInvoiceStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetInvoices, IReadOnlyList<SalesInvoiceRow>>
{
    public Task<IReadOnlyList<SalesInvoiceRow>> Handle(GetInvoices request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetInvoiceHandler(IInvoiceStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetInvoice, SalesInvoiceDetail>
{
    public async Task<SalesInvoiceDetail> Handle(GetInvoice request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw InvoiceErrors.NotFound();
}

/// <summary>Liniile de regularizare a avansului ale ciornei, pastrate cand se refac celelalte linii (V5 3.3).</summary>
internal static class InvoiceSettlements
{
    public static IReadOnlyList<InvoiceLineSave> Kept(SalesInvoiceDetail? existing) =>
        existing is null ? [] : [.. InvoiceBuilder.Existing(existing).Where(l => l.SourceKind == SalesInvoiceLineSource.AdvanceSettlement)];
}

/// <summary>Legaturile facturii (V5 3.2, V1-A5): INVOICE pe linia avizului si pe linia comenzii lui; la factura din comanda si cu livrare, pe linia comenzii.</summary>
internal static class InvoiceLinks
{
    public static IReadOnlyList<LinkRequest> Build(IReadOnlyList<InvoiceLineSave> lines, IReadOnlyDictionary<short, long> lineIds,
        IReadOnlyDictionary<long, long> noteOfLine, bool withDelivery)
    {
        var result = new List<LinkRequest>();
        foreach (var line in lines)
        {
            var dest = lineIds[line.LineNo];
            if (!withDelivery && line.DeliveryNoteLineId is { } noteLine)
            {
                result.Add(new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, noteOfLine[noteLine], noteLine,
                    SalesConsumptionGroups.Invoice), dest, line.QtyBase, null, null));
            }

            if (line.SalesOrderLineId is { } orderLine && line.SalesOrderId is { } orderId)
            {
                result.Add(new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.Order, orderId, orderLine, SalesConsumptionGroups.Invoice),
                    dest, line.QtyBase, null, null));
            }
        }

        return result;
    }

    public static async Task ReplaceAsync(IDocumentLinkService links, int companyId, long invoiceId, int transactionTypeId, IReadOnlyList<LinkRequest> requests,
        CancellationToken ct)
    {
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, InvoiceErrors.Ref(invoiceId), transactionTypeId, requests, LinkState.Draft, ct).ConfigureAwait(false);
        }
        else
        {
            await links.DeactivateAsync(InvoiceErrors.Ref(invoiceId), ct).ConfigureAwait(false);
        }
    }
}

internal sealed class GenerateInvoiceHandler(IInvoiceStore store, InvoiceBuilder builder, ITransactionTypeService transactions, IDocumentLinkService links,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<GenerateInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(GenerateInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var transaction = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var fromNotes = transaction.Behavior == InvoiceBuilder.FromDeliveryNotesBehavior;
        if (!fromNotes && transaction.Behavior != InvoiceBuilder.FromOrderBehavior)
        {
            throw SalesErrors.InvalidReference("Tranzacția aleasă nu generează facturi din avize sau din comandă.");
        }

        var existing = request.InvoiceId is { } id
            ? await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound()
            : null;
        if (existing is not null && (existing.Header.Status != SalesInvoiceStatus.Draft || existing.Header.TransactionTypeId != transaction.Id))
        {
            throw InvoiceErrors.Locked();
        }

        // Sursele ciornei raman, cu cantitatea lor; cele noi se adauga (o linie aleasa din nou ia cantitatea noua).
        var picks = request.Picks.ToList();
        if (existing is not null)
        {
            foreach (var line in existing.Lines)
            {
                var pick = fromNotes
                    ? line.DeliveryNoteLineId is { } n ? new GenerationPick(SalesDocumentTypes.DeliveryNote, line.DeliveryNoteId!.Value, n, line.QtyBase, null, null) : null
                    : line.SalesOrderLineId is { } o ? new GenerationPick(SalesDocumentTypes.Order, line.SalesOrderId!.Value, o, line.QtyBase, null, null) : null;
                if (pick is not null && picks.All(p => p.SourceLineId != pick.SourceLineId))
                {
                    picks.Add(pick);
                }
            }
        }

        var docDate = request.DocDate ?? existing?.Header.DocDate ?? SalesDays.Today(time);
        InvoiceDraft draft;
        var noteOfLine = new Dictionary<long, long>();
        if (fromNotes)
        {
            var (lines, sources) = await builder.FromDeliveryNotesAsync(picks, existing?.Header.Id, cancellationToken).ConfigureAwait(false);
            foreach (var s in sources)
            {
                noteOfLine[s.LineId] = s.DeliveryNoteId;
            }

            var first = sources.First(s => lines.Any(l => l.DeliveryNoteLineId == s.LineId));
            draft = Draft(existing, transaction, docDate, first.PartnerId, first.CurrencyCode.Trim(), first.CustomerOrderRef, first.DeliveryPointId,
                [.. lines, .. InvoiceSettlements.Kept(existing)],
                request.RowVersion, first.PayerPartnerId, null, null, null);
        }
        else
        {
            var (lines, sources) = await builder.FromOrderAsync(picks, existing?.Header.Id, cancellationToken).ConfigureAwait(false);
            var first = sources.First(s => lines.Any(l => l.SalesOrderLineId == s.LineId));
            draft = Draft(existing, transaction, docDate, first.PartnerId, first.CurrencyCode.Trim(), first.CustomerOrderRef, first.DeliveryPointId,
                [.. lines, .. InvoiceSettlements.Kept(existing)],
                request.RowVersion, first.PayerPartnerId, first.SalesAgentId, first.PaymentTermDays, first.PaymentMethodId);
        }

        var save = await builder.ComposeAsync(draft, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await InvoiceLinks.ReplaceAsync(links, companyId, written.Id, transaction.Id, InvoiceLinks.Build(save.Lines, written.LineIds, noteOfLine, false),
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { Generated = true, transaction.Code, save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }

    private static InvoiceDraft Draft(SalesInvoiceDetail? existing, TransactionTypeDto transaction, DateOnly docDate, int partnerId, string currency,
        string? customerRef, int? deliveryPointId, IReadOnlyList<InvoiceLineSave> lines, byte[]? rowVersion, int? payerId, int? agentId, short? term,
        int? paymentMethodId)
    {
        var h = existing?.Header;
        if (h is not null && h.PartnerId != partnerId)
        {
            throw InvoiceErrors.MixedSources("Sursele adăugate sunt ale altui client decât al facturii.");
        }

        return new InvoiceDraft(h?.Id, transaction, SalesInvoiceKind.Standard, docDate, partnerId, currency, h?.PaymentTermDays ?? term,
            h?.PaymentMethodId ?? paymentMethodId, h?.PaymentScheduleTemplateId, h?.CustomerOrderRef ?? customerRef, h?.ContractRef, h?.BuyerReference, h?.Notes,
            null, h?.DeliveryPointId ?? deliveryPointId, null, lines, rowVersion, payerId, h?.SalesAgentId ?? agentId);
    }
}

internal sealed class SaveInvoiceHandler(IInvoiceStore store, InvoiceBuilder builder, IDeliveryNoteStore noteStore, DeliveryNoteBuilder noteBuilder,
    ICustomerTermsProvider terms, ITransactionTypeService transactions, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time,
    AssetSaleInvoicing assets, Orders.DraftPriceCheck? priceCheck = null)
    : ICommandHandler<SaveInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound()
            : null;
        if (existing is not null && existing.Header.Status != SalesInvoiceStatus.Draft)
        {
            throw InvoiceErrors.Locked();
        }

        if (existing is not null && existing.Header.IsReversal)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_LOCKED",
                "Nota de credit nu se editează: liniile ei vin din factura inițială. Ștergeți ciorna și emiteți alta.");
        }

        if (existing is not null && existing.Header.PartnerId != request.PartnerId)
        {
            throw InvoiceErrors.MixedSources("Clientul facturii nu se schimbă; ștergeți ciorna și emiteți alta.");
        }

        var transaction = existing is not null
            ? await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false)
            : await ChooseAsync(companyId, request, cancellationToken).ConfigureAwait(false);
        if (!AssetSaleInvoicing.IsAssetSale(transaction.Behavior) && request.Lines?.Any(l => l.AssetId is not null) == true)
        {
            throw SalesErrors.InvalidReference("Mijloacele fixe se vând numai pe factura de vânzare a mijloacelor fixe (FV-MF).");
        }

        var noteOfLine = existing?.Lines.Where(l => l.DeliveryNoteLineId is not null).ToDictionary(l => l.DeliveryNoteLineId!.Value, l => l.DeliveryNoteId!.Value)
            ?? [];
        var h = existing?.Header;
        IReadOnlyList<InvoiceLineSave> lines;
        long? noteId = h?.InternalDeliveryNoteId;
        int? warehouseId = request.WarehouseId ?? h?.WarehouseId;
        var deliveryPointId = request.DeliveryPointId ?? h?.DeliveryPointId;
        var currency = request.CurrencyCode ?? h?.CurrencyCode;
        var kind = h?.InvoiceKind ?? SalesInvoiceKind.Standard;
        switch (transaction.Behavior)
        {
            case InvoiceBuilder.FromDeliveryNotesBehavior or InvoiceBuilder.FromOrderBehavior:
                if (existing is null)
                {
                    throw SalesErrors.InvalidReference("Factura din avize sau din comandă se generează din surse.");
                }

                var removed = request.RemoveLineIds ?? [];
                lines = [.. InvoiceBuilder.Existing(existing).Where(l => !removed.Contains(existing.Lines.First(x => x.LineNo == l.LineNo).Id))];
                currency = h!.CurrencyCode;
                break;
            case InvoiceBuilder.ManualBehavior:
                lines = request.Lines is null && existing is not null
                    ? InvoiceBuilder.Existing(existing)
                    : [.. await ManualLinesAsync(request, transaction, currency, cancellationToken).ConfigureAwait(false), .. InvoiceSettlements.Kept(existing)];
                warehouseId = null;
                break;
            case AssetSaleInvoicing.Behavior:
                // FV-MF (02.15 M5 3.2): liniile cu fisa, rezervate dupa salvare.
                lines = request.Lines is null && existing is not null
                    ? InvoiceBuilder.Existing(existing)
                    : await assets.BuildLinesAsync(request, (await store.GetContextAsync(companyId, request.PartnerId, request.DocDate, [], null,
                        cancellationToken).ConfigureAwait(false)).VatRates, cancellationToken).ConfigureAwait(false);
                warehouseId = null;
                break;
            case InvoiceBuilder.WithDeliveryBehavior:
                if (!context.HasPermission(SalesPermissions.InvoiceWithDelivery))
                {
                    throw new ErpException(ErpErrorKind.Forbidden, "SALES_INV_WITH_DELIVERY_FORBIDDEN", "Nu aveți dreptul de a emite factura cu livrare.");
                }

                kind = SalesInvoiceKind.WithDelivery;
                if (request.Lines is null && existing is not null)
                {
                    lines = InvoiceBuilder.Existing(existing);
                    break;
                }

                var internalNote = await InternalNoteAsync(request, existing, currency, cancellationToken).ConfigureAwait(false);
                (lines, noteId, warehouseId, deliveryPointId, currency) = internalNote;
                lines = [.. lines, .. InvoiceSettlements.Kept(existing)];
                break;
            case InvoiceBuilder.AdvanceBehavior or InvoiceBuilder.FromBillingPlanBehavior or InvoiceBuilder.FromConsignmentBehavior:
                // Avansul se reface din IssueAdvanceInvoice, raportul de consum se factureaza intreg; pe factura recurenta se pot scoate linii.
                if (existing is null)
                {
                    throw SalesErrors.InvalidReference("Factura de avans, recurentă sau de consignație se creează din comanda, planul sau raportul ei.");
                }

                var dropped = transaction.Behavior == InvoiceBuilder.FromBillingPlanBehavior ? request.RemoveLineIds ?? [] : [];
                lines = [.. InvoiceBuilder.Existing(existing).Where(l => !dropped.Contains(existing.Lines.First(x => x.LineNo == l.LineNo).Id))];
                currency = h!.CurrencyCode;
                warehouseId = h.WarehouseId;
                break;
            default:
                throw SalesErrors.InvalidReference("Tranzacția nu este a unei facturi standard.");
        }

        var draft = new InvoiceDraft(h?.Id, transaction, kind, request.DocDate, request.PartnerId, currency, request.PaymentTermDays, request.PaymentMethodId,
            request.PaymentScheduleTemplateId, request.CustomerOrderRef, request.ContractRef, request.BuyerReference, request.Notes, warehouseId, deliveryPointId,
            noteId, lines, request.RowVersion, h?.PayerPartnerId, h?.SalesAgentId, h?.TaxPointDate, h?.BillingPlanId, h?.BillingPeriodFrom, h?.BillingPeriodTo,
            h?.AdvanceOrderId, h?.ConsignmentReportId, h?.CostCenterId, h?.ProjectId);
        var save = await builder.ComposeAsync(draft, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await InvoiceLinks.ReplaceAsync(links, companyId, written.Id, transaction.Id,
            InvoiceLinks.Build(save.Lines, written.LineIds, noteOfLine, kind == SalesInvoiceKind.WithDelivery), cancellationToken).ConfigureAwait(false);
        var rowVersion = written.RowVersion;
        if (AssetSaleInvoicing.IsAssetSale(transaction.Behavior))
        {
            await assets.ReserveAsync(written.Id, save.Lines, cancellationToken).ConfigureAwait(false);
        }

        if (priceCheck is not null && transaction.Behavior == InvoiceBuilder.ManualBehavior && request.Lines is not null)
        {
            // FV-MAN (V2 3.9): pretul scris si discountul manual al liniilor de articol, comparate cu lista, costul si plafoanele.
            var inputs = request.Lines.Where(l => l.ItemVariantId is not null).ToList();
            var saved = save.Lines.Where(l => l.SourceKind == SalesInvoiceLineSource.Manual && l.ItemVariantId is not null).ToList();
            rowVersion = await priceCheck.WriteAsync(SalesDocumentType.SalesInvoice, written.Id, request.PartnerId, deliveryPointId, transaction.Id, save.CurrencyCode,
                request.DocDate, [.. saved.Zip(inputs).Select(x => new Orders.DraftPriceCheck.Line(x.First.LineNo, x.First.ItemVariantId!.Value, x.First.UomId, x.First.Qty,
                    x.Second.DiscountPct, x.Second.UnitPrice))], cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Invoice", written.Id, new { transaction.Code, save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon, InternalNote = noteId });
        return new SalesDocumentSaved(written.Id, rowVersion, []);
    }

    private async Task<TransactionTypeDto> ChooseAsync(int companyId, SaveInvoice request, CancellationToken ct)
    {
        var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.Invoice, ct).ConfigureAwait(false))
            .Where(t => t.Behavior is InvoiceBuilder.ManualBehavior or InvoiceBuilder.WithDeliveryBehavior or AssetSaleInvoicing.Behavior).ToList();
        return (request.TransactionTypeId is { } chosen
                ? visible.FirstOrDefault(t => t.Id == chosen)
                : visible.Where(t => t.Behavior == InvoiceBuilder.ManualBehavior).OrderByDescending(t => t.IsDefault).FirstOrDefault())
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de factură.");
    }

    /// <summary>Liniile facturii fara sursa: doar articole nestocabile sau servicii (52509).</summary>
    private async Task<IReadOnlyList<InvoiceLineSave>> ManualLinesAsync(SaveInvoice request, TransactionTypeDto transaction, string? currency, CancellationToken ct)
    {
        var inputs = request.Lines ?? [];
        var variantIds = inputs.Where(l => l.ItemVariantId is not null).Select(l => l.ItemVariantId!.Value).Distinct().ToList();
        var ctx = await store.GetContextAsync(context.CompanyId, request.PartnerId, request.DocDate, variantIds, null, ct).ConfigureAwait(false);
        if (ctx.Items.FirstOrDefault(i => i.IsStockable) is { } stock)
        {
            throw InvoiceErrors.NonStockOnly($"Articolul {stock.ItemVariantId}");
        }

        var effective = await terms.GetEffectiveAsync(context.CompanyId, request.PartnerId, ct).ConfigureAwait(false);
        var code = (currency ?? effective.CurrencyCode).Trim().ToUpperInvariant();
        return await builder.ManualAsync(request, transaction, code, ctx.VatRates, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Avizul intern al facturii cu livrare (V4 3.6, V5 regula 7): ciorna avizului AV-CV (liniile din comanda) sau AV-MAN (articolele), cu IsInvoiceDelivery,
    /// salvata odata cu factura; liniile facturii oglindesc liniile avizului. Iesirea din stoc se face la validarea facturii, cu numarul ei.
    /// </summary>
    private async Task<(IReadOnlyList<InvoiceLineSave> Lines, long? NoteId, int? WarehouseId, int? DeliveryPointId, string? Currency)> InternalNoteAsync(
        SaveInvoice request, SalesInvoiceDetail? existing, string? currency, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var inputs = request.Lines ?? [];
        if (inputs.Any(l => l.SalesOrderLineId is null && l.ItemVariantId is null))
        {
            throw SalesErrors.InvalidReference("Factura cu livrare are doar linii de articol sau de comandă; serviciile se facturează separat.");
        }

        var fromOrder = inputs.Any(l => l.SalesOrderLineId is not null);
        if (fromOrder && inputs.Any(l => l.SalesOrderLineId is null))
        {
            throw InvoiceErrors.MixedSources("Factura cu livrare preia fie linii de comandă, fie articole fără comandă, nu ambele.");
        }

        var behavior = fromOrder ? DeliveryNoteBuilder.FromOrderBehavior : DeliveryNoteBuilder.ManualBehavior;
        var noteTransaction = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, ct).ConfigureAwait(false))
            .Where(t => t.Behavior == behavior).OrderByDescending(t => t.IsDefault).FirstOrDefault()
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION",
                "Nu aveți o tranzacție activă de aviz pentru avizul intern al facturii cu livrare.");
        var oldNote = existing?.Header.InternalDeliveryNoteId is { } oldId
            ? await noteStore.GetAsync(companyId, oldId, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false)
            : null;
        if (oldNote is not null && oldNote.Header.TransactionTypeId != noteTransaction.Id)
        {
            throw InvoiceErrors.MixedSources("Liniile facturii cu livrare nu își schimbă felul (din comandă sau fără comandă); ștergeți ciorna și emiteți alta.");
        }

        var noteRequest = new SaveDeliveryNote(oldNote?.Header.Id, noteTransaction.Id, request.DocDate, request.PartnerId, request.DeliveryPointId,
            request.WarehouseId ?? oldNote?.Header.WarehouseId, currency, request.CustomerOrderRef, null, null, null, null, null, null, null, null, null, null, true,
            null, [.. inputs.Select(l => new SalesDeliveryNoteLineInput(l.SalesOrderLineId, l.ItemVariantId ?? 0, l.UomId, l.Qty, l.UnitPrice, l.DiscountPct,
                l.CustomerItemCode, l.Lots))], oldNote?.Header.RowVersion);
        var (noteSave, rows) = await noteBuilder.BuildAsync(noteRequest, noteTransaction, ct).ConfigureAwait(false);
        noteSave = noteSave with { IsInvoiceDelivery = true };
        var noteWritten = await noteStore.SaveAsync(companyId, noteSave, context.UserId, ct).ConfigureAwait(false);
        var noteLinks = DeliveryNoteBuilder.Links(noteSave.Lines, noteWritten.LineIds, rows);
        if (noteLinks.Count > 0)
        {
            await links.ConsumeAsync(companyId, DeliveryNoteErrors.Ref(noteWritten.Id), noteTransaction.Id, noteLinks, LinkState.Draft, ct).ConfigureAwait(false);
        }
        else if (oldNote is not null)
        {
            await links.DeactivateAsync(DeliveryNoteErrors.Ref(noteWritten.Id), ct).ConfigureAwait(false);
        }

        var orders = rows.ToDictionary(r => r.LineId, r => r.SalesOrderId);
        IReadOnlyList<InvoiceLineSave> lines = [.. noteSave.Lines.Select(l => new InvoiceLineSave(0, SalesInvoiceLineSource.DeliveryNote,
            noteWritten.LineIds[l.LineNo], l.SalesOrderLineId, l.ItemVariantId, null, l.UomId, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct,
            l.VatRateId, l.VatPercent, "S", null, l.NetAmount, l.VatAmount, 0m, 0m, l.CustomerItemCode, null, noteSave.DeliveryPointId, request.DocDate, null,
            null, l.SalesOrderLineId is { } o ? orders[o] : null))];
        return (lines, noteWritten.Id, noteSave.WarehouseId, noteSave.DeliveryPointId, noteSave.CurrencyCode);
    }
}

internal sealed class DeleteInvoiceHandler(IInvoiceStore store, IBillingPlanStore plans, IDocumentLinkService links, ICurrentContext context, IAuditScope audit,
    TimeProvider time, AssetSaleInvoicing assets) : ICommandHandler<DeleteInvoice, bool>
{
    public async Task<bool> Handle(DeleteInvoice request, CancellationToken cancellationToken)
    {
        var invoice = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        if (invoice.Header.Status != SalesInvoiceStatus.Draft)
        {
            throw InvoiceErrors.Locked();
        }

        await links.DeactivateAsync(InvoiceErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        if (invoice.Header.InternalDeliveryNoteId is { } noteId)
        {
            await links.DeactivateAsync(DeliveryNoteErrors.Ref(noteId), cancellationToken).ConfigureAwait(false);
        }

        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        if (AssetSaleInvoicing.IsAssetSale(invoice.Header.Behavior))
        {
            // Ciorna FV-MF stearsa elibereaza fisele (02.15 M5 3.2).
            await assets.ReserveAsync(request.Id, [], cancellationToken).ConfigureAwait(false);
        }

        // Ciorna ultimei perioade facturate a planului: planul revine la perioada ei, ca s-o refactureze rularea urmatoare.
        if (invoice.Header is { BillingPlanId: { } planId, BillingPeriodFrom: { } from, BillingPeriodTo: { } to }
            && await plans.GetAsync(context.CompanyId, planId, cancellationToken).ConfigureAwait(false) is { } plan
            && plan.Header.Status is BillingPlanStatus.Active or BillingPlanStatus.Suspended && plan.Header.LastBilledPeriodEnd == to)
        {
            var p = plan.Header;
            var previous = from.AddDays(-1);
            await plans.SetScheduleAsync(context.CompanyId, planId, new BillingPlanSchedule(p.Status, from, BillingCalendar.NextBilling(p, from),
                previous < p.StartDate ? null : previous, p.NextIndexationDate, p.SuspendReason, null), null, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Invoice", request.Id, new { Deleted = true });
        return true;
    }
}

/// <summary>Validarea facturii (V5 3.2): verificarile, avizul intern, numarul, legaturile, costurile, e-Factura si FacturaEmisa, intr-o singura tranzactie.</summary>
internal sealed class ValidateInvoiceHandler(IInvoiceStore store, IDeliveryNoteStore noteStore, DeliveryNoteValidation noteValidation,
    ConsignmentIssue consignment, IBillingPlanStore plans, ICustomerTermsProvider terms, IPeriodLock periods, INumberSeriesService numbers,
    IDocumentLinkService links, IViesClient vies, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time, IWorkingCalendar calendar,
    InvoiceSender sender, Credits.CreditNoteValidation credits, IPenaltyInvoiceStore penalties, EInvoices.EInvoiceSubmitter einvoice,
    AssetSaleInvoicing assets, IPrecisionService precision, Orders.DraftPriceCheck? priceCheck = null)
    : ICommandHandler<ValidateInvoice, InvoiceState>
{
    public async Task<InvoiceState> Handle(ValidateInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var invoice = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status != SalesInvoiceStatus.Draft)
        {
            throw InvoiceErrors.Locked();
        }

        if (h.IsReversal)
        {
            // Nota de credit (V6): validarea ei are alte verificari (limitele creditarii, aprobarea) si efecte (factura stornata, returul inchis).
            return await credits.ValidateAsync(invoice, request.RowVersion, cancellationToken).ConfigureAwait(false);
        }

        if (await periods.IsClosedAsync(companyId, h.DocDate, cancellationToken).ConfigureAwait(false))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_PERIOD_CLOSED", $"Luna datei {h.DocDate:dd.MM.yyyy} este închisă.");
        }

        var effective = await terms.GetEffectiveAsync(companyId, h.PartnerId, cancellationToken).ConfigureAwait(false);
        // Trasabilitatea (hotarat la R148, 23.12.2026): factura cu toate liniile dintr-un document anterior validat (aviz, raport de consum, avans) se
        // valideaza si pentru un client blocat. Comanda nu e document de livrare (R203); factura cu livrare ramane refuzata: livrarea ei e noua.
        if (effective.IsBlocked && (h.InvoiceKind == SalesInvoiceKind.WithDelivery
            || !await store.AreSourcesValidatedAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false)))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", $"Clientul este blocat: {effective.BlockReason}.");
        }

        if (priceCheck is not null && invoice.Lines.Any(l => l.SourceKind == SalesInvoiceLineSource.Manual && l.ItemVariantId is not null))
        {
            // Factura fara sursa nu se valideaza cu exceptii de pret neaprobate (V2 3.9, 52115).
            await priceCheck.EnsureApprovedAsync(SalesDocumentType.SalesInvoice, h.Id, cancellationToken).ConfigureAwait(false);
        }

        var variantIds = invoice.Lines.Where(l => l.ItemVariantId is not null).Select(l => l.ItemVariantId!.Value).Distinct().ToList();
        var ctx = await store.GetContextAsync(companyId, h.PartnerId, h.DocDate, variantIds, h.PaymentScheduleTemplateId, cancellationToken).ConfigureAwait(false);
        var warnings = await CheckFiscalAsync(invoice, ctx, cancellationToken).ConfigureAwait(false);
        if (h.BillingPlanId is { } planId
            && (await plans.GetAsync(companyId, planId, cancellationToken).ConfigureAwait(false))?.Header.Status is not BillingPlanStatus.Active)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_BILLING_PLAN_STATE", "Planul facturii nu mai este activ; ștergeți ciorna sau reactivați planul.");
        }

        // Facturile de avans pot avea seria lor (AdvanceInvoiceSeries, V5 3.10); altfel seria facturilor.
        var seriesId = h.InvoiceKind == SalesInvoiceKind.Advance ? ctx.AdvanceInvoiceSeriesId : null;
        var allocated = await numbers.NextAsync(companyId, SalesDocumentTypes.Invoice, h.DocDate, cancellationToken,
            choice: new NumberSeriesChoice(SeriesId: seriesId, UserId: context.UserId)).ConfigureAwait(false);
        var number = allocated.Formatted;

        // Dupa numar: sursele se verifica si se citesc cu avizele blocate, iar ordinea blocarilor e aceeasi ca la stornare si la nota de credit.
        var notes = await CheckSourcesAsync(invoice, ctx, cancellationToken).ConfigureAwait(false);

        // Costul liniilor: din aviz (FV-AV) sau, la factura cu livrare, din avizul intern validat acum cu numarul facturii (iesirea din stoc).
        var costs = new List<InvoiceLineCost>();
        if (h.InternalDeliveryNoteId is { } noteId)
        {
            var note = await noteStore.GetAsync(companyId, noteId, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
            var state = await noteValidation.ValidateAsync(note, note.Header.RowVersion, number, cancellationToken).ConfigureAwait(false);
            warnings.AddRange(state.Warnings);
            var validated = await noteStore.GetAsync(companyId, noteId, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
            var noteLines = validated.Lines.ToDictionary(l => l.Id);
            foreach (var line in invoice.Lines)
            {
                if (line.DeliveryNoteLineId is { } n && noteLines.TryGetValue(n, out var noteLine))
                {
                    costs.Add(new InvoiceLineCost(line.Id, noteLine.UnitCostRon, noteLine.CostAmountRon));
                }
            }
        }
        else if (h.InvoiceKind == SalesInvoiceKind.Consignment)
        {
            costs.AddRange(await consignment.PostAsync(invoice, number, cancellationToken).ConfigureAwait(false));
        }
        else
        {
            foreach (var line in invoice.Lines.Where(l => l.DeliveryNoteLineId is not null))
            {
                if (notes.TryGetValue(line.DeliveryNoteLineId!.Value, out var source) && source.UnitCostRon is { } unit)
                {
                    costs.Add(new InvoiceLineCost(line.Id, unit, InvoiceCalculator.Money(unit * line.QtyBase, amounts)));
                }
            }
        }

        await links.ActivateAsync(InvoiceErrors.Ref(h.Id), cancellationToken).ConfigureAwait(false);
        // Regulile e-Factura pe data (V5.5) si termenul in zile lucratoare, cu sarbatorile legale ale Nucleului.
        var eStatus = InvoiceCalculator.EInvoiceStatusAtValidation(ctx, h.DocDate);
        DateOnly? deadline = null;
        if (eStatus == SalesEInvoiceStatus.ToSend)
        {
            var holidays = await calendar.GetHolidaysAsync(h.DocDate, h.DocDate.AddDays(ctx.EInvoiceSendDeadlineDays * 3 + 30), cancellationToken).ConfigureAwait(false);
            deadline = InvoiceCalculator.AddWorkingDays(h.DocDate, ctx.EInvoiceSendDeadlineDays, holidays.Contains);
        }
        var (rowVersion, closed) = await store.ValidateAsync(companyId, h.Id, allocated, costs, eStatus, deadline, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);

        // Cu portul Integrarilor pornit, factura intra in coada e-Factura in tranzactia validarii (02.14 4.3, decizia 3); fara el ramane „De trimis”.
        var queued = await einvoice.SubmitOnValidationAsync(h.Id, cancellationToken).ConfigureAwait(false);
        var issued = await store.GetAsync(companyId, h.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (queued is not null)
        {
            rowVersion = issued.Header.RowVersion;
        }

        // FV-MF (02.15 M5 3.2 pasul 3): iesirea IMF-VZ in aceeasi tranzactie, dupa ce factura e validata (legatura DISPOSE cere linia validata); daca o
        // fisa nu mai poate iesi, toata validarea se anuleaza, cu numarul fiscal.
        IReadOnlyDictionary<long, int?>? assetCostCenters = null;
        if (AssetSaleInvoicing.IsAssetSale(h.Behavior))
        {
            assetCostCenters = await assets.DisposeAsync(issued, number, cancellationToken).ConfigureAwait(false);
        }

        var rateCodes = ctx.VatRates.ToDictionary(r => r.Id, r => r.Code);
        // Factura de penalitati (F3 4.7 pasul 3): FacturaEmisa poarta calculul Finantelor, care trece in Facturat.
        var penalty = await penalties.CalculationOfAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(InvoiceEvents.Issued(issued, notes, rateCodes, companyId, context.CorrelationId, amounts, assetCostCenters) with { PenaltyCalculationId = penalty },
            cancellationToken).ConfigureAwait(false);
        // Emailul la validare (V5 3.2 pasul 6, V5.6): PDF-ul atasat facturii, mesajul in outbox-ul de email, trimis dupa commit.
        var emailed = await sender.SendOnValidationAsync(h.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", h.Id, new
        {
            Number = number, h.TotalAmountRon, issued.Header.CostAmountRon, ClosedNotes = closed, EInvoice = eStatus, EInvoiceQueued = queued is not null,
            Emailed = emailed is not null,
        });
        return new InvoiceState(h.Id, number, SalesInvoiceStatus.Validated, emailed?.RowVersion ?? rowVersion, warnings);
    }

    /// <summary>
    /// Sursele la validare (V5 3.2 pasul 2): avizele validate, nefacturate peste rest, ale aceluiasi client si din aceeasi luna (52500–52502), livrarea
    /// confirmata cand setarea o cere (52513); liniile din comanda cu pretul nemodificat (52510) si cu comanda inca confirmata sau inchisa, ca la
    /// generare. Intoarce liniile de aviz, pentru cost si contare.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, InvoiceDeliverySource>> CheckSourcesAsync(SalesInvoiceDetail invoice, InvoiceContext ctx, CancellationToken ct)
    {
        var h = invoice.Header;
        if (h.InvoiceKind == SalesInvoiceKind.WithDelivery)
        {
            return new Dictionary<long, InvoiceDeliverySource>();
        }

        var noteLines = invoice.Lines.Where(l => l.DeliveryNoteLineId is not null).ToList();
        if (noteLines.Count > 0)
        {
            // Restul de facturat si partea facturii din 418 tin seama de orice stornare, retur sau factura simultana pe aceeasi linie (V4 3.9).
            await noteStore.LockAsync(context.CompanyId, [.. noteLines.Select(l => l.DeliveryNoteId!.Value).Distinct()], ct).ConfigureAwait(false);
        }

        var sources = noteLines.Count == 0
            ? []
            : await store.GetDeliverySourcesAsync(context.CompanyId, [], [.. noteLines.Select(l => l.DeliveryNoteLineId!.Value)], h.Id, ct).ConfigureAwait(false);
        var byLine = sources.ToDictionary(s => s.LineId);
        foreach (var line in noteLines)
        {
            if (!byLine.TryGetValue(line.DeliveryNoteLineId!.Value, out var s)
                || s.NoteStatus is not (SalesDeliveryNoteStatus.Validated or SalesDeliveryNoteStatus.Dispatched or SalesDeliveryNoteStatus.Delivered)
                || line.QtyBase > s.OpenQtyBase)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                    $"Linia {line.LineNo}: avizul {line.DeliveryNoteNumber} nu mai are cantitate de facturat (stornat sau facturat între timp).");
            }

            if (ctx.PodRequiredForInvoice && s.DeliveredAt is null)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_POD_REQUIRED",
                    $"Avizul {s.Number} nu are livrarea confirmată; setările cer confirmarea înainte de facturare.");
            }

            if (s.UnitPrice != line.UnitPrice)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_PRICE_CHANGED", $"Linia {line.LineNo}: prețul diferă de cel al avizului {s.Number}.");
            }
        }

        if (sources.Count > 0 && sources.Any(s => s.PartnerId != h.PartnerId))
        {
            throw InvoiceErrors.MixedSources("Factura cuprinde avizele unui singur client.");
        }

        InvoiceBuilder.EnsureSameNotes(sources);
        var orderLines = invoice.Lines.Where(l => l.SourceKind == SalesInvoiceLineSource.Order).ToList();
        if (orderLines.Count > 0)
        {
            var orders = (await store.GetOrderSourcesAsync(context.CompanyId, [], [.. orderLines.Select(l => l.SalesOrderLineId!.Value)], h.Id, ct)
                .ConfigureAwait(false)).ToDictionary(o => o.LineId);
            foreach (var line in orderLines)
            {
                if (!orders.TryGetValue(line.SalesOrderLineId!.Value, out var o) || line.QtyBase > o.OpenQtyBase)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                        $"Linia {line.LineNo}: comanda {line.SalesOrderNumber} nu mai are cantitate de facturat.");
                }

                if (o.OrderStatus is not (SalesOrderStatus.Confirmed or SalesOrderStatus.Closed))
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_LOCKED", $"Linia {line.LineNo}: comanda {o.Number} nu mai este confirmată.");
                }

                if (o.UnitPrice != line.UnitPrice)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_PRICE_CHANGED",
                        $"Linia {line.LineNo}: prețul comenzii {o.Number} s-a schimbat după generarea facturii; regenerați linia.");
                }
            }
        }

        return byLine;
    }

    /// <summary>
    /// Elementele fiscale (V5 3.4, 3.8, 3.10): motivul si mentiunea pe categoriile scutite (52506), codul de TVA valid in VIES pentru K (52507), codul fiscal
    /// al clientului persoana juridica (52508), termenul autoritatilor publice (52512), scadentele egale cu suma de plata (52511), plafonul de numerar (52530);
    /// termenul peste maximul firmei e doar avertizare.
    /// </summary>
    private async Task<List<string>> CheckFiscalAsync(SalesInvoiceDetail invoice, InvoiceContext ctx, CancellationToken ct)
    {
        var h = invoice.Header;
        var warnings = new List<string>();
        if (invoice.Lines.FirstOrDefault(l => InvoiceCalculator.ExemptCategories.Contains(l.VatCategoryCode) && l.VatExemptionReasonId is null) is { } bare)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INV_VAT_MENTION_MISSING",
                $"Linia {bare.LineNo} (categoria {bare.VatCategoryCode}) nu are motivul de scutire și mențiunea legală.");
        }

        if (ctx.PartnerType != 4 && string.IsNullOrWhiteSpace(ctx.FiscalCode))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INV_BUYER_ID_MISSING", $"Clientul {ctx.PartnerName} nu are cod fiscal.");
        }

        if (invoice.Lines.Any(l => l.VatCategoryCode == "K"))
        {
            var (country, vatNumber) = ViesNumbers.Split(ctx.CountryCode, ctx.FiscalCode ?? string.Empty);
            var result = await vies.CheckAsync(country, vatNumber, ct).ConfigureAwait(false);
            if (result.IsValid != true)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_VIES_INVALID", result.IsValid is null
                    ? $"VIES nu a răspuns pentru codul {country}{vatNumber}; livrarea intracomunitară scutită cere codul valid. Reîncercați."
                    : $"Codul de TVA {country}{vatNumber} nu este valid în VIES; livrarea nu poate fi scutită (art. 294 alin. (2) Cod fiscal).");
            }

            audit.Describe("Sales.Invoice.Vies", h.Id, new { Country = country, Number = vatNumber, result.RequestDate, result.ConsultationNumber });
        }

        var term = h.DueDate.DayNumber - h.DocDate.DayNumber;
        if (ctx.IsPublicAuthority && !ctx.AuthorityLongerTermAllowed && term > ctx.PublicAuthorityMaxTermDays)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_AUTHORITY_TERM",
                $"Clientul este autoritate publică: termenul de plată de {term} zile depășește {ctx.PublicAuthorityMaxTermDays} zile (Legea 72/2013).");
        }

        if (ctx.MaxPaymentTermDays > 0 && term > ctx.MaxPaymentTermDays)
        {
            warnings.Add($"Termenul de plată de {term} zile depășește maximul firmei ({ctx.MaxPaymentTermDays} zile).");
        }

        if (invoice.DueDates.Sum(d => d.Amount) != h.AmountDue)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INV_DUE_SPLIT", "Suma scadențelor nu este egală cu suma de plată a facturii.");
        }

        if (ctx.CashPaymentLimitCheck && ctx.PartnerType != 4 && h.PaymentMethodId is { } method && ctx.CashPaymentMethodIds.Contains(method))
        {
            var day = await store.GetCashTotalAsync(context.CompanyId, h.PartnerId, h.DocDate, h.Id, ct).ConfigureAwait(false);
            if (day + h.TotalAmountRon > ctx.CashPaymentLimitAmount)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_CASH_LIMIT",
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Plata în numerar a clientului în ziua facturii ar ajunge la {day + h.TotalAmountRon:N2} lei, peste plafonul de {ctx.CashPaymentLimitAmount:N2} lei (Legea 70/2015); alegeți altă modalitate de plată."));
            }
        }

        return warnings;
    }
}
