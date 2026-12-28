using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Quotes;

/// <summary>Tranzactia manuala a documentului (Nucleu 3.6): cea aleasa, daca e activa, manuala si permisa utilizatorului; fara alegere, implicita lui.</summary>
internal static class SalesTransactions
{
    public static async Task<int> RequireManualAsync(ITransactionTypeService transactions, int companyId, int? transactionTypeId, string documentType,
        CancellationToken ct)
    {
        var visible = (await transactions.ListForUserAsync(companyId, documentType, ct).ConfigureAwait(false)).Where(t => t.Mode == TransactionMode.Manual).ToList();
        var chosen = transactionTypeId is { } id ? visible.FirstOrDefault(t => t.Id == id) : visible.FirstOrDefault(t => t.IsDefault) ?? visible.FirstOrDefault();
        return chosen?.Id ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION",
            "Nu aveți o tranzacție manuală activă pentru acest tip de document (sau tranzacția aleasă nu e permisă).");
    }
}

/// <summary>
/// Rezervarea provizorie a ofertei (V3 3.9): pe liniile principale (sau acceptate) cu articole stocabile, pana la ValidUntil, in tranzactia documentului
/// (IStockLedger, S5). Fara bifa, sau la pierdere, expirare si anulare, rezervarile liniilor se elibereaza.
/// </summary>
public sealed class QuoteReservations(IStockLedger ledger, ICurrentContext context)
{
    public async Task SyncAsync(QuoteDetail quote, IReadOnlyCollection<long> removedLineIds, CancellationToken ct)
    {
        var h = quote.Header;
        foreach (var id in removedLineIds)
        {
            await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.QuoteReservationModule, id, ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
        }

        var accepted = h.Status == QuoteStatus.Accepted;
        foreach (var line in quote.Lines.Where(l => l.Kind == QuoteLineKind.Item))
        {
            var included = accepted ? line.IsAccepted == true : line.IsPrincipal && !line.IsOptional;
            var qtyBase = accepted && line.Qty is > 0 && line.AcceptedQty is { } a ? PrecisionRounding.Stored(a * (line.QtyBase ?? 0) / line.Qty.Value) : line.QtyBase ?? 0;
            if (!h.TentativeReserve || !included || !line.IsStockable || h.WarehouseId is not { } warehouseId || qtyBase <= 0)
            {
                await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.QuoteReservationModule, line.Id, ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
                continue;
            }

            var first = line.Schedules.Count == 0 ? h.RequestedDate ?? h.DocDate : line.Schedules.Min(s => s.RequestedDate);
            await ledger.ReserveAsync(new ReservationRequest(context.CompanyId, SalesDocumentTypes.QuoteReservationModule, SalesDocumentTypes.Quote, h.Id, line.Id, null, warehouseId,
                line.ItemVariantId!.Value, null, null, qtyBase, ReservationKind.Tentative, h.PartnerId, first, null,
                h.ValidUntil.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), AllowWaiting: true), ct).ConfigureAwait(false);
        }
    }

    public async Task ReleaseAllAsync(QuoteDetail quote, CancellationToken ct)
    {
        foreach (var line in quote.Lines.Where(l => l.Kind == QuoteLineKind.Item))
        {
            await ledger.ReleaseAsync(context.CompanyId, SalesDocumentTypes.QuoteReservationModule, line.Id, ReleaseReason.LineCancelled, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Trimiterea ofertei (V3 3.7, 4.2): PDF-ul exact trimis atasat documentului, emailul prin outbox-ul Nucleului (fara adresa: predare manuala), jurnalul
/// trimiterii, starea Trimisa, rezervarea provizorie si OfertaTrimisa. Folosita la trimitere, la aprobarea cu trimitere automata si la revizie.
/// </summary>
public sealed class QuoteSender(IQuoteStore store, IQuotePrinter printer, IAttachmentStore attachments, IEmailOutbox email, IOutbox outbox,
    ICompanyDirectory companies, QuoteReservations reservations, ICurrentContext context, TimeProvider time)
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<QuoteState> SendAsync(long id, SendChannel? channel, string? recipient, byte[]? rowVersion, IReadOnlyCollection<long> removedLineIds,
        CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var quote = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var h = quote.Header;
        if (h.Status is not (QuoteStatus.Approved or QuoteStatus.Sent))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED", "Se trimite doar o ofertă aprobată sau deja trimisă.");
        }

        if (h.ValidUntil < today)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_QUOTE_EXPIRED", "Oferta a expirat; prelungiți-o printr-o revizie.");
        }

        var to = string.IsNullOrWhiteSpace(recipient) ? h.QuoteEmail : recipient.Trim();
        var how = channel ?? (string.IsNullOrWhiteSpace(to) ? SendChannel.Manual : SendChannel.Email);
        if (how == SendChannel.Email && string.IsNullOrWhiteSpace(to))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONTACT_INVALID", "Oferta nu are adresă de email; completați-o sau predați-o manual.");
        }

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        var number = h.Number ?? string.Empty;
        int attachmentId;
        using (var pdf = new MemoryStream(printer.Print(quote, company), writable: false))
        {
            attachmentId = await attachments.SaveAsync(SalesDocumentTypes.Quote, id, QuoteFiles.Name(number, h.Revision), "application/pdf", pdf, ct)
                .ConfigureAwait(false);
        }

        if (how == SendChannel.Email)
        {
            var subject = h.Revision == 0 ? $"Oferta {number} · {company.Name}" : $"Oferta {number}, revizia {h.Revision} · {company.Name}";
            var replaces = h.Revision == 0 ? string.Empty : $" Revizia {h.Revision} înlocuiește revizia {h.Revision - 1}.";
            var body = $"""
                Stimați parteneri,

                Vă transmitem atașat oferta {number} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)}, valabilă până la {h.ValidUntil.ToString("dd.MM.yyyy", Romanian)}.{replaces}

                Pentru acceptare sau întrebări, vă rugăm să răspundeți la acest mesaj.

                Cu stimă,
                {h.SalesAgentName ?? h.CreatedByName}
                {company.Name}
                """;
            await email.EnqueueAsync(new EmailRequest(to!, null, subject, body, false, [attachmentId], SalesDocumentTypes.Quote, id), ct).ConfigureAwait(false);
        }

        var state = await store.MarkSentAsync(companyId, id, how, how == SendChannel.Email ? to : null, attachmentId, today, rowVersion, context.UserId, ct)
            .ConfigureAwait(false);
        var sent = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        await reservations.SyncAsync(sent, removedLineIds, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new OfertaTrimisa(id, number, state.Revision, h.PartnerId, h.SalesAgentId, sent.Header.ValidUntil, sent.Header.NetAmountRon,
            sent.Header.MaxNetAmountRon, null) { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        return state;
    }
}

internal static class QuoteFiles
{
    public static string Name(string number, short revision) =>
        revision == 0 ? $"Oferta {number.Replace('/', '-')}.pdf" : $"Oferta {number.Replace('/', '-')} revizia {revision}.pdf";
}

internal static class QuoteErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Oferta nu există sau nu este în portofoliul dumneavoastră.");
}

// ---------- Handlere ----------

/// <summary>
/// Exceptiile de pret ale ofertei la trimitere (V2 3.9): blocarile opresc trimiterea (52113 marja, 52114 sub cost, pret lipsa); pretul sub cost se trimite
/// la aprobare doar cu motiv; nivelul cerut se pastreaza doar daca exceptiile trec de ce s-a aprobat deja (o schimbare in favoarea firmei nu cere aprobare).
/// </summary>
internal static class QuotePriceGate
{
    public static void ThrowIfBlocked(IReadOnlyList<DocumentPriceExceptionDto> exceptions, bool belowCostNeedsReason, bool hasReason)
    {
        if (exceptions.Any(x => x.Kind == PriceExceptionKind.BelowCost && x.RequiredLevel == byte.MaxValue))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul unei linii este sub cost, iar politica de preț îl blochează.");
        }

        if (exceptions.Any(x => x.Kind == PriceExceptionKind.BelowMargin && x.RequiredLevel == byte.MaxValue))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_MARGIN", "Marja unei linii este sub minimul firmei, iar politica de preț o blochează.");
        }

        if (exceptions.Any(x => x.Kind == PriceExceptionKind.MissingPrice))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_MISSING", "Prețul unei linii este sub prețul minim al listei.");
        }

        if (belowCostNeedsReason && !hasReason)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul sub cost se trimite la aprobare doar cu un motiv al excepției.");
        }
    }

    /// <summary>Nivelul de aprobare cerut de exceptiile scrise, fata de pragurile deja aprobate ale ofertei (null = acoperit).</summary>
    public static byte? Level(DocumentPricingWrite? pricing, DocumentPricingState? approved)
    {
        if (pricing is null || pricing.RequiredLevel == 0)
        {
            return null;
        }

        var open = pricing.Exceptions.Where(x => x.RequiredLevel is >= 1 and <= 3).ToList();
        var manual = open.Where(x => x.Kind == PriceExceptionKind.ManualDiscountCap).Select(x => (decimal?)x.Value).Max();
        var total = open.Where(x => x.Kind == PriceExceptionKind.TotalDiscountCap).Select(x => (decimal?)x.Value).Max();
        var marginLines = open.Where(x => x.Kind == PriceExceptionKind.BelowMargin).Select(x => x.LineNo).ToHashSet();
        var margin = marginLines.Count == 0 ? null
            : (decimal?)marginLines.Select(n => pricing.Lines.FirstOrDefault(l => l.LineNo == n)?.MarginPct ?? -100m).Min();
        var belowCost = open.Any(x => x.Kind == PriceExceptionKind.BelowCost);
        var covered = (manual is null || (approved?.ApprovedManualPct is { } m && manual <= m))
            && (total is null || (approved?.ApprovedTotalPct is { } t && total <= t))
            && (margin is null || (approved?.ApprovedMarginPct is { } g && margin >= g))
            && (!belowCost || approved?.ApprovedBelowCost == true);
        return covered ? null : pricing.RequiredLevel;
    }

    public static Approvals.ApprovalNeed? Merge(Approvals.ApprovalNeed? need, byte? priceLevel) =>
        priceLevel is { } level && level > (need?.Level ?? 0) ? new Approvals.ApprovalNeed(level, need?.ExtraDays ?? 0) : need;
}

internal sealed class SaveQuoteHandler(IQuoteStore store, QuoteBuilder builder, ITransactionTypeService transactions, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<SaveQuote, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveQuote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        int transactionTypeId;
        if (request.Id is { } id)
        {
            var existing = await store.GetAsync(companyId, id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
            if (existing.Header.Status is not (QuoteStatus.Draft or QuoteStatus.Approved))
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED",
                    "Oferta nu mai e ciornă: după trimitere se modifică doar prin revizie, iar o ofertă finală nu se mai modifică.");
            }

            if (existing.Header.Number is not null && existing.Header.PartnerId != request.PartnerId)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_KEY_LOCKED", "Clientul unei oferte numerotate nu se schimbă; anulați-o și faceți alta.");
            }

            transactionTypeId = existing.Header.TransactionTypeId;
        }
        else
        {
            transactionTypeId = await SalesTransactions.RequireManualAsync(transactions, companyId, request.TransactionTypeId, SalesDocumentTypes.Quote, cancellationToken)
                .ConfigureAwait(false);
        }

        var build = await builder.BuildAsync(request, transactionTypeId, null, false, cancellationToken).ConfigureAwait(false);
        var (quoteId, rowVersion) = await store.SaveAsync(companyId, build.Quote, context.UserId, today, cancellationToken).ConfigureAwait(false);
        rowVersion = await builder.WritePricingAsync(build, quoteId, cancellationToken).ConfigureAwait(false) ?? rowVersion;
        var q = build.Quote;
        audit.Describe("Sales.Quote", quoteId, new { q.PartnerId, q.CurrencyCode, q.Totals.NetAmount, q.Totals.MaxNetAmount, Lines = q.Lines.Count });
        return new SalesDocumentSaved(quoteId, rowVersion, build.Warnings);
    }
}

internal sealed class DeleteQuoteHandler(IQuoteStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeleteQuote, bool>
{
    public async Task<bool> Handle(DeleteQuote request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class SubmitQuoteHandler(IQuoteStore store, INumberSeriesService numbers, QuoteSender sender, Approvals.ApprovalPlanner approvals,
    ICurrentContext context, IAuditScope audit, TimeProvider time, IDocumentPricingStore? pricing = null) : ICommandHandler<SubmitQuote, QuoteState>
{
    public async Task<QuoteState> Handle(SubmitQuote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var quote = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        string? number = null;
        if (quote.Header.Number is null && quote.Header.Status == QuoteStatus.Draft)
        {
            // Numarul se aloca in tranzactia ofertei (un rollback il anuleaza); starile gresite le refuza procedura (52201).
            number = (await numbers.NextAsync(companyId, SalesDocumentTypes.Quote, quote.Header.DocDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        }

        // Aprobarea pe valoare (V3 3.8): pe valoarea maxima a ofertei; fara nivel cerut, oferta e aprobata direct.
        var (need, _) = await approvals.PlanAsync(SalesDocumentType.SalesQuote, quote.Header.PartnerId, quote.Header.PaymentTermDays, quote.Header.MaxNetAmountRon,
            cancellationToken).ConfigureAwait(false);
        // Exceptiile de pret (V2 3.9): blocarile opresc trimiterea; restul cer aprobarea de nivelul regulilor de pret, daca il depasesc pe cel al valorii.
        byte? priceLevel = null;
        if (quote.Header.Status == QuoteStatus.Draft && quote.Lines.Any(l => l.Kind == QuoteLineKind.Item && l.UnitPrice is null))
        {
            // Linia fara pret are mesajul ei (52226), inaintea exceptiei de pret pe care o produce motorul pentru aceeasi linie.
            throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", "O linie nu are preț: scrieți-l sau adăugați-l în lista de prețuri.");
        }

        if (pricing is not null && await pricing.GetAsync(companyId, SalesDocumentType.SalesQuote, request.Id, cancellationToken).ConfigureAwait(false) is { } px)
        {
            priceLevel = px.State.PriceApprovalLevel;
            QuotePriceGate.ThrowIfBlocked(px.Exceptions, priceLevel is not null && px.State.PxBelowCost && !px.State.ApprovedBelowCost,
                px.State.PriceReasonId is not null);
            need = QuotePriceGate.Merge(need, priceLevel);
        }

        var state = await store.SubmitAsync(companyId, request.Id, number, request.RowVersion, need, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { state.Number, Status = state.Status.ToString(), ApprovalLevel = need?.Level, PriceLevel = priceLevel });

        // Aprobata direct: cu QuoteSendOnApproval si adresa de email, pleaca la client.
        var send = (await store.LoadLineDataAsync(companyId, quote.Header.PartnerId, quote.Header.DocDate, [], cancellationToken).ConfigureAwait(false)).Settings.QuoteSendOnApproval;
        if (state.Status == QuoteStatus.Approved && send && !string.IsNullOrWhiteSpace(quote.Header.QuoteEmail) && context.HasPermission(SalesPermissions.QuoteSend))
        {
            state = await sender.SendAsync(request.Id, SendChannel.Email, null, state.RowVersion, [], cancellationToken).ConfigureAwait(false);
        }

        return state;
    }
}

internal sealed class SendQuoteHandler(QuoteSender sender, IAuditScope audit) : ICommandHandler<SendQuote, QuoteState>
{
    public async Task<QuoteState> Handle(SendQuote request, CancellationToken cancellationToken)
    {
        var state = await sender.SendAsync(request.Id, request.Channel, request.Recipient, request.RowVersion, [], cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { Sent = true, request.Channel, state.Revision });
        return state;
    }
}

internal sealed class ReviseQuoteHandler(IQuoteStore store, QuoteBuilder builder, QuoteSender sender, QuoteReservations reservations,
    Approvals.ApprovalPlanner approvals, ICurrentContext context, IAuditScope audit, TimeProvider time, IDocumentPricingStore? pricing = null)
    : ICommandHandler<ReviseQuote, QuoteState>
{
    public async Task<QuoteState> Handle(ReviseQuote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var previous = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var h = previous.Header;
        var q = request.Quote;
        if (q.PartnerId != h.PartnerId || (q.CurrencyCode is not null && !string.Equals(q.CurrencyCode, h.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            || (q.WarehouseId is not null && q.WarehouseId != h.WarehouseId))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_KEY_LOCKED", "Clientul, moneda și gestiunea ofertei nu se schimbă prin revizie; anulați-o și faceți alta.");
        }

        var content = q with { Id = request.Id, Kind = h.Kind, DocDate = h.DocDate, WarehouseId = q.WarehouseId ?? h.WarehouseId, RowVersion = q.RowVersion ?? h.RowVersion };
        var build = await builder.BuildAsync(content, h.TransactionTypeId, previous, request.RecalculatePrices, cancellationToken).ConfigureAwait(false);
        // Reaprobarea (V3 3.8): valoarea maxima noua peste cea aprobata (valoarea maxima a versiunii trimise) plus toleranta, neacoperita de autor; oferta
        // ramane De aprobat si nu se retrimite.
        var (need, plan) = await approvals.PlanAsync(SalesDocumentType.SalesQuote, h.PartnerId, build.Quote.PaymentTermDays, build.Quote.Totals.MaxNetAmountRon,
            cancellationToken).ConfigureAwait(false);
        if (need is not null && !Approvals.ApprovalPlanner.OverTolerance(build.Quote.Totals.MaxNetAmountRon, h.MaxNetAmountRon, plan.ReapprovalTolerancePct))
        {
            need = null;
        }

        // Exceptiile de pret ale reviziei (V2 3.9): fata de pragurile aprobate ale ofertei; peste ele oferta asteapta aprobarea, nu se retrimite.
        byte? priceLevel = null;
        if (pricing is not null && build.Pricing is { } written)
        {
            var px = await pricing.GetAsync(companyId, SalesDocumentType.SalesQuote, request.Id, cancellationToken).ConfigureAwait(false);
            priceLevel = QuotePriceGate.Level(written, px?.State);
            QuotePriceGate.ThrowIfBlocked(written.Exceptions, priceLevel is not null && written.Exceptions.Any(x => x.Kind == PriceExceptionKind.BelowCost)
                && px?.State.ApprovedBelowCost != true, px?.State.PriceReasonId is not null);
            need = QuotePriceGate.Merge(need, priceLevel);
        }

        var state = await store.ReviseAsync(companyId, request.Id, request.Reason.Trim(), build.Quote, need, context.UserId, today, cancellationToken).ConfigureAwait(false);
        if (await builder.WritePricingAsync(build, request.Id, cancellationToken).ConfigureAwait(false) is { } version)
        {
            state = state with { RowVersion = version };
        }

        var kept = build.Quote.Lines.Select(l => l.LineNo).ToHashSet();
        var removed = previous.Lines.Where(l => l.Kind == QuoteLineKind.Item && !kept.Contains(l.LineNo)).Select(l => l.Id).ToList();
        if (need is null)
        {
            state = await sender.SendAsync(request.Id, null, null, state.RowVersion, removed, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var pending = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
            await reservations.SyncAsync(pending, removed, cancellationToken).ConfigureAwait(false);
        }
        audit.Describe("Sales.Quote", request.Id, new { request.Reason, state.Revision, build.Quote.Totals.NetAmountRon, request.RecalculatePrices, PriceLevel = priceLevel });
        return state;
    }
}

internal sealed class RecordQuoteAcceptanceHandler(IQuoteStore store, QuoteReservations reservations, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<RecordQuoteAcceptance, QuoteState>
{
    public async Task<QuoteState> Handle(RecordQuoteAcceptance request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        _ = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var state = await store.AcceptAsync(companyId, request, today, context.UserId, cancellationToken).ConfigureAwait(false);
        var quote = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        await reservations.SyncAsync(quote, [], cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new OfertaInchisa(request.Id, state.Number, QuoteOutcome.Accepted, null, null, quote.Header.NetAmountRon, quote.Header.MaxNetAmountRon, null)
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { Accepted = true, request.AcceptanceRef, Lines = request.Lines.Count(l => l.IsAccepted) });
        return state;
    }
}

internal sealed class MarkQuoteLostHandler(IQuoteStore store, QuoteReservations reservations, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<MarkQuoteLost, QuoteState>
{
    public async Task<QuoteState> Handle(MarkQuoteLost request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        _ = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var state = await store.MarkLostAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        var quote = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        await reservations.ReleaseAllAsync(quote, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new OfertaInchisa(request.Id, state.Number, QuoteOutcome.Lost, quote.Header.LostReasonName, quote.Header.CompetitorName,
            quote.Header.NetAmountRon, quote.Header.MaxNetAmountRon, null) { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { Lost = true, request.ReasonId, request.CompetitorName });
        return state;
    }
}

internal sealed class CancelQuoteHandler(IQuoteStore store, QuoteReservations reservations, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<CancelQuote, QuoteState>
{
    public async Task<QuoteState> Handle(CancelQuote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var before = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
        var state = await store.CancelAsync(companyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        await reservations.ReleaseAllAsync(before, cancellationToken).ConfigureAwait(false);
        if (before.Header.Number is not null)
        {
            await outbox.EnqueueAsync(new OfertaInchisa(request.Id, state.Number, QuoteOutcome.Cancelled, null, null, before.Header.NetAmountRon,
                before.Header.MaxNetAmountRon, null) { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Quote", request.Id, new { Cancelled = true, request.ReasonId, request.Note });
        return state;
    }
}

internal sealed class ExpireQuotesHandler(IQuoteStore store, QuoteReservations reservations, IOutbox outbox, ICurrentContext context)
    : ICommandHandler<ExpireQuotes, int>
{
    public async Task<int> Handle(ExpireQuotes request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var changed = await store.ExpireAsync(companyId, request.Today, cancellationToken).ConfigureAwait(false);
        foreach (var q in changed)
        {
            var quote = await store.GetAsync(companyId, q.Id, context.UserId, request.Today, cancellationToken).ConfigureAwait(false);
            if (quote is not null)
            {
                await reservations.ReleaseAllAsync(quote, cancellationToken).ConfigureAwait(false);
            }

            if (q.NewStatus == QuoteStatus.Expired)
            {
                await outbox.EnqueueAsync(new OfertaInchisa(q.Id, q.Number, QuoteOutcome.Expired, null, null, q.NetAmountRon, q.MaxNetAmountRon, q.OpportunityId)
                    { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
            }
        }

        return changed.Count;
    }
}

internal sealed class GetQuotesHandler(IQuoteStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetQuotes, IReadOnlyList<QuoteRow>>
{
    public Task<IReadOnlyList<QuoteRow>> Handle(GetQuotes request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetQuoteCountersHandler(IQuoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetQuoteCounters, IReadOnlyList<ListCounter>>
{
    public Task<IReadOnlyList<ListCounter>> Handle(GetQuoteCounters request, CancellationToken cancellationToken) =>
        store.CountersAsync(context.CompanyId, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetQuoteHandler(IQuoteStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetQuote, QuoteDetail>
{
    public async Task<QuoteDetail> Handle(GetQuote request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
}

internal sealed class GetQuotePdfHandler(IQuoteStore store, IQuotePrinter printer, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetQuotePdf, QuotePdf>
{
    public async Task<QuotePdf> Handle(GetQuotePdf request, CancellationToken cancellationToken)
    {
        var quote = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw QuoteErrors.NotFound();
        var company = await companies.GetAtAsync(context.CompanyId, quote.Header.DocDate, cancellationToken).ConfigureAwait(false);
        return new QuotePdf(QuoteFiles.Name(quote.Header.Number ?? "ciorna", quote.Header.Revision), printer.Print(quote, company));
    }
}

internal sealed class GetQuoteRevisionsHandler(IQuoteStore store, ICurrentContext context) : IQueryHandler<GetQuoteRevisions, IReadOnlyList<SalesRevisionRow>>
{
    public Task<IReadOnlyList<SalesRevisionRow>> Handle(GetQuoteRevisions request, CancellationToken cancellationToken) =>
        store.ListRevisionsAsync(context.CompanyId, request.Id, cancellationToken);
}

internal sealed class GetQuoteRevisionSnapshotHandler(IQuoteStore store, ICurrentContext context) : IQueryHandler<GetQuoteRevisionSnapshot, string>
{
    public async Task<string> Handle(GetQuoteRevisionSnapshot request, CancellationToken cancellationToken) =>
        await store.GetRevisionSnapshotAsync(context.CompanyId, request.Id, request.Revision, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Revizia nu există.");
}
