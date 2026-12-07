using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Approvals;

/// <summary>
/// Decizia pe valoare (V3 3.8): jurnalul si starea in usp_SalesApproval_Decide; oferta aprobata pleaca la client cu QuoteSendOnApproval si adresa de
/// email; comanda De aprobat aprobata se confirma (OrderConfirmer, fara un nou plan), cea confirmata si revizuita isi pierde ApprovalHold.
/// </summary>
internal sealed class DecideSalesApprovalHandler(ISalesApprovalStore store, IQuoteStore quotes, QuoteSender sender, ISalesOrderStore orders,
    OrderConfirmer confirmer, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time, IDocumentPricingStore? pricing = null, ISalesExceptionWriter? exceptions = null)
    : ICommandHandler<DecideSalesApproval, ApprovalDecisionState>
{
    public async Task<ApprovalDecisionState> Handle(DecideSalesApproval request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        if (request.DocumentType is SalesDocumentType.SalesProforma or SalesDocumentType.SalesInvoice)
        {
            return await DecidePriceOnlyAsync(request, companyId, cancellationToken).ConfigureAwait(false);
        }

        if (request.DocumentType == SalesDocumentType.SalesQuote)
        {
            var quote = await quotes.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
            var qpx = pricing is null ? null
                : await pricing.GetAsync(companyId, SalesDocumentType.SalesQuote, request.Id, cancellationToken).ConfigureAwait(false);
            var state = await store.DecideAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
            audit.Describe("Sales.Quote", request.Id, new { request.Approve, request.Comment, quote.Header.MaxNetAmountRon, PriceLevel = qpx?.State.PriceApprovalLevel });
            if (qpx?.State.PriceApprovalLevel is { } quoteLevel)
            {
                await outbox.EnqueueAsync(new ExceptiePretAprobata(SalesDocumentType.SalesQuote, request.Id, quote.Header.Number, request.Approve, quoteLevel,
                    context.UserId, [.. qpx.Exceptions.Select(e => new PriceExceptionDto(e.LineNo ?? 0, e.Kind, e.Value, e.Limit, e.RequiredLevel))])
                {
                    CompanyId = companyId, CorrelationId = context.CorrelationId,
                }, cancellationToken).ConfigureAwait(false);
                if (request.Approve && exceptions is not null)
                {
                    await exceptions.WriteAsync(new SalesExceptionDto(companyId, SalesExceptionCodes.PriceException, SalesDocumentTypes.Quote, request.Id, null,
                        quote.Header.PartnerId, null, quote.Header.NetAmountRon, null, quote.Header.CreatedBy, context.UserId,
                        string.IsNullOrWhiteSpace(request.Comment) ? "Excepție de preț aprobată" : request.Comment.Trim()), cancellationToken).ConfigureAwait(false);
                }
            }

            if (request.Approve && !string.IsNullOrWhiteSpace(quote.Header.QuoteEmail))
            {
                var settings = (await quotes.LoadLineDataAsync(companyId, quote.Header.PartnerId, quote.Header.DocDate, [], cancellationToken).ConfigureAwait(false)).Settings;
                if (settings.QuoteSendOnApproval)
                {
                    var sent = await sender.SendAsync(request.Id, SendChannel.Email, null, state.RowVersion, [], cancellationToken).ConfigureAwait(false);
                    return new ApprovalDecisionState(sent.Id, sent.Number, (byte)sent.Status, sent.Revision, sent.RowVersion);
                }
            }

            return state;
        }

        var order = await orders.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        // Exceptiile de pret asteptate la aprobare (V2 3.9), citite inaintea deciziei care le goleste.
        var px = pricing is null ? null
            : await pricing.GetAsync(companyId, SalesDocumentType.SalesOrder, request.Id, cancellationToken).ConfigureAwait(false);
        var decided = await store.DecideAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { request.Approve, request.Comment, order.Header.NetAmountRon, PriceLevel = px?.State.PriceApprovalLevel });
        if (px?.State.PriceApprovalLevel is { } priceLevel)
        {
            await outbox.EnqueueAsync(new ExceptiePretAprobata(SalesDocumentType.SalesOrder, request.Id, order.Header.Number, request.Approve, priceLevel,
                context.UserId, [.. px.Exceptions.Select(e => new PriceExceptionDto(e.LineNo ?? 0, e.Kind, e.Value, e.Limit, e.RequiredLevel))])
            {
                CompanyId = companyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
        }

        if (!request.Approve)
        {
            return decided;
        }

        // Jurnalul de exceptii (V7 3.7): aprobarea unei exceptii de pret sau a valorii comenzii, in tranzactia deciziei.
        if (exceptions is not null)
        {
            var priceException = px?.State.PriceApprovalLevel is not null;
            await exceptions.WriteAsync(new SalesExceptionDto(companyId,
                priceException ? SalesExceptionCodes.PriceException : SalesExceptionCodes.OrderValueApproval, SalesDocumentTypes.Order, request.Id, null,
                order.Header.PartnerId, null, order.Header.NetAmountRon, null, order.Header.CreatedBy, context.UserId,
                string.IsNullOrWhiteSpace(request.Comment) ? (priceException ? "Excepție de preț aprobată" : "Valoarea comenzii aprobată") : request.Comment.Trim()),
                cancellationToken).ConfigureAwait(false);
        }

        if (order.Header.Status == SalesOrderStatus.PendingApproval)
        {
            var confirmed = await confirmer.ConfirmAsync(request.Id, decided.RowVersion, true, cancellationToken).ConfigureAwait(false);
            return new ApprovalDecisionState(confirmed.Id, confirmed.Number, (byte)confirmed.Status, confirmed.Revision, confirmed.RowVersion);
        }

        var released = await orders.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await OrderEvents.ModifiedAsync(outbox, context, released, "ApprovalReleased", cancellationToken).ConfigureAwait(false);
        return decided;
    }

    /// <summary>
    /// Proforma si factura fara sursa (V2 3.9): se aproba doar exceptiile de pret; documentul ramane in ciorna si se emite / valideaza separat.
    /// </summary>
    private async Task<ApprovalDecisionState> DecidePriceOnlyAsync(DecideSalesApproval request, int companyId, CancellationToken ct)
    {
        var px = pricing is null ? null : await pricing.GetAsync(companyId, request.DocumentType, request.Id, ct).ConfigureAwait(false);
        var history = await store.HistoryAsync(companyId, request.DocumentType, request.Id, ct).ConfigureAwait(false);
        var requester = history.Where(e => e.Action == ApprovalAction.Requested).OrderByDescending(e => e.Id).FirstOrDefault();
        var decided = await store.DecideAsync(companyId, request, context.UserId, ct).ConfigureAwait(false);
        var entity = request.DocumentType == SalesDocumentType.SalesProforma ? "Sales.Proforma" : "Sales.Invoice";
        audit.Describe(entity, request.Id, new { request.Approve, request.Comment, PriceLevel = px?.State.PriceApprovalLevel });
        if (px?.State.PriceApprovalLevel is { } level)
        {
            await outbox.EnqueueAsync(new ExceptiePretAprobata(request.DocumentType, request.Id, decided.Number, request.Approve, level, context.UserId,
                [.. px.Exceptions.Select(e => new PriceExceptionDto(e.LineNo ?? 0, e.Kind, e.Value, e.Limit, e.RequiredLevel))])
            {
                CompanyId = companyId, CorrelationId = context.CorrelationId,
            }, ct).ConfigureAwait(false);
            if (request.Approve && exceptions is not null)
            {
                await exceptions.WriteAsync(new SalesExceptionDto(companyId, SalesExceptionCodes.PriceException,
                    request.DocumentType == SalesDocumentType.SalesProforma ? SalesDocumentTypes.Proforma : SalesDocumentTypes.Invoice, request.Id, null, null, null,
                    requester?.NetAmountRon, null, requester?.ActorId ?? context.UserId, context.UserId,
                    string.IsNullOrWhiteSpace(request.Comment) ? "Excepție de preț aprobată" : request.Comment.Trim()), ct).ConfigureAwait(false);
            }
        }

        return decided;
    }
}
