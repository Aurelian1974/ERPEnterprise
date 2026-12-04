using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

internal sealed class GetDeliveryNotesHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNotes, IReadOnlyList<SalesDeliveryNoteRow>>
{
    public Task<IReadOnlyList<SalesDeliveryNoteRow>> Handle(GetDeliveryNotes request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetDeliveryNoteHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDeliveryNote, SalesDeliveryNoteDetail>
{
    public async Task<SalesDeliveryNoteDetail> Handle(GetDeliveryNote request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw DeliveryNoteErrors.NotFound();
}

internal sealed class GenerateDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteBuilder builder, ITransactionTypeService transactions,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<GenerateDeliveryNote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(GenerateDeliveryNote request, CancellationToken cancellationToken)
    {
        var picks = request.Picks.GroupBy(p => p.SourceLineId!.Value).Select(g => (LineId: g.Key, Qty: g.Sum(p => p.Qty ?? 0m))).ToList();
        var rows = await builder.OrderLinesAsync(picks.Select(p => p.LineId), cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            throw SalesErrors.InvalidReference("Liniile alese nu sunt linii de articol ale comenzilor firmei.");
        }

        var first = rows[0];
        var transaction = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var input = new SaveDeliveryNote(null, transaction.Id, request.DocDate ?? SalesDays.Today(time), first.PartnerId, first.DeliveryPointId, null, null, null,
            null, null, null, null, null, null, null, null, null, null, true, null,
            [.. picks.Select(p => new SalesDeliveryNoteLineInput(p.LineId, rows.FirstOrDefault(r => r.LineId == p.LineId)?.ItemVariantId ?? 0, null, p.Qty, null,
                null, null, null))], null);
        var (save, sourceRows) = await builder.BuildAsync(input, transaction, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(context.CompanyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(context.CompanyId, DeliveryNoteErrors.Ref(written.Id), transaction.Id,
            DeliveryNoteBuilder.Links(save.Lines, written.LineIds, sourceRows), LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", written.Id, new { Generated = true, save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class SaveDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteBuilder builder, ITransactionTypeService transactions,
    IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<SaveDeliveryNote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveDeliveryNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
                ?? throw DeliveryNoteErrors.NotFound()
            : null;
        if (existing is not null && (existing.Header.Status != SalesDeliveryNoteStatus.Draft || existing.Header.IsReversal))
        {
            throw DeliveryNoteErrors.Locked();
        }

        if (existing?.Header.IsInvoiceDelivery == true)
        {
            throw DeliveryNoteErrors.InvoiceDelivery();
        }

        if (existing?.Header.DeliveryOrderId is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DO_LOCKED",
                "Avizul din dispoziție preia cantitățile și loturile pregătite; ștergeți-l și generați-l din nou sau schimbați doar datele de transport.");
        }

        TransactionTypeDto transaction;
        if (existing is not null)
        {
            transaction = await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var behavior = request.ConsignmentWarehouseId is not null
                ? DeliveryNoteBuilder.ConsignmentBehavior
                : request.Lines.Any(l => l.SalesOrderLineId is not null) ? DeliveryNoteBuilder.FromOrderBehavior : DeliveryNoteBuilder.ManualBehavior;
            var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, cancellationToken).ConfigureAwait(false))
                .Where(t => t.Behavior is DeliveryNoteBuilder.ManualBehavior or DeliveryNoteBuilder.FromOrderBehavior or DeliveryNoteBuilder.ConsignmentBehavior)
                .ToList();
            transaction = (request.TransactionTypeId is { } chosen
                    ? visible.FirstOrDefault(t => t.Id == chosen)
                    : visible.Where(t => t.Behavior == behavior).OrderByDescending(t => t.IsDefault).FirstOrDefault())
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de aviz.");
        }

        var (save, rows) = await builder.BuildAsync(request, transaction, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        var dest = DeliveryNoteErrors.Ref(written.Id);
        var requests = DeliveryNoteBuilder.Links(save.Lines, written.LineIds, rows);
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, transaction.Id, requests, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }
        else if (existing is not null)
        {
            await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.DeliveryNote", written.Id, new { save.PartnerId, Lines = save.Lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class DeleteDeliveryNoteHandler(IDeliveryNoteStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<DeleteDeliveryNote, bool>
{
    public async Task<bool> Handle(DeleteDeliveryNote request, CancellationToken cancellationToken)
    {
        var note = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        if (note.Header.Status != SalesDeliveryNoteStatus.Draft)
        {
            throw DeliveryNoteErrors.Locked();
        }

        if (note.Header.IsInvoiceDelivery)
        {
            throw DeliveryNoteErrors.InvoiceDelivery();
        }

        await links.DeactivateAsync(DeliveryNoteErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class ValidateDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryNoteValidation validation, DeliveryReversals reversals,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ValidateDeliveryNote, DeliveryNoteState>
{
    public async Task<DeliveryNoteState> Handle(ValidateDeliveryNote request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        var h = detail.Header;
        if (h.Status != SalesDeliveryNoteStatus.Draft)
        {
            throw DeliveryNoteErrors.Locked();
        }

        // Avizul intern al facturii cu livrare se valideaza doar odata cu factura (V4 3.6).
        if (h.IsInvoiceDelivery)
        {
            throw DeliveryNoteErrors.InvoiceDelivery();
        }

        // Stornarea in ciorna a refuzului: marfa a ajuns inapoi (V4 3.8).
        if (h.IsReversal)
        {
            var reversed = await reversals.ValidateDraftAsync(detail, request.RowVersion, cancellationToken).ConfigureAwait(false);
            audit.Describe("Sales.DeliveryNote", h.ReversalOfId!.Value, new { Reversal = h.Id, reversed.Number, h.ReasonId });
            return reversed;
        }

        return await validation.ValidateAsync(detail, request.RowVersion, null, cancellationToken).ConfigureAwait(false);
    }
}
