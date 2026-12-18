using Erp.Core.Contracts;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Orders;

/// <summary>
/// Confirmarea comenzii (V3 3.5, 3.6, 3.8, 4.4), atomic in tranzactia comenzii (V3-A13), folosita de confirmarea manuala, de aprobare si de importul cu
/// confirmare automata. Pasii: clientul (rol, blocare), referinta (obligatorie, dubla), liniile cu pret, liniile de import rezolvate (52212), aprobarea pe
/// valoare (comanda acoperita de oferta aprobata nu cere; altfel planul pe roluri trece comanda in De aprobat si se opreste aici), creditul (CreditHold),
/// avansul (al comenzii sau NewCustomerAdvancePct pentru clientul fara comenzi confirmate; AdvanceHold si proforma de avans in ciorna cu
/// AutoProformaOnAdvance), data promisa, numarul CV, legaturile cu oferta, rezervarea ferma, ComandaVanzareConfirmata si, cu OrderConfirmationSendMode 2,
/// confirmarea trimisa clientului.
/// </summary>
public sealed class OrderConfirmer(ISalesOrderStore store, IQuoteStore quotes, QuoteReservations quoteReservations, ICustomerTermsProvider terms,
    ICreditCheck credit, INumberSeriesService numbers, OrderPromises promises, OrderReservations reservations, IDocumentLinkService links, IOutbox outbox,
    ApprovalPlanner approvals, ISalesApprovalStore approvalStore, ProformaService proformas, OrderConfirmationSender sender, ICurrentContext context,
    IAuditScope audit, TimeProvider time, IPrecisionService precision, IDocumentPricingStore? pricing = null)
{
    public async Task<SalesOrderConfirmation> ConfirmAsync(long id, byte[] rowVersion, bool approved, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var order = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = order.Header;
        if (h.Status != SalesOrderStatus.Draft && !(approved && h.Status == SalesOrderStatus.PendingApproval))
        {
            throw OrderErrors.Locked(h.Status == SalesOrderStatus.PendingApproval
                ? "Comanda așteaptă aprobarea pe valoare."
                : "Se confirmă doar o comandă în ciornă.");
        }

        var warnings = new List<string>();
        var settings = await store.LoadSettingsAsync(companyId, h.PartnerId, ct, h.Id).ConfigureAwait(false);
        var data = await quotes.LoadLineDataAsync(companyId, h.PartnerId, h.DocDate, [], ct).ConfigureAwait(false);
        if (data.Partner is not { IsCustomer: true })
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PARTNER_NOT_CUSTOMER", "Partenerul nu are rolul de client; comanda nu se poate confirma.");
        }

        var effective = await terms.GetEffectiveAsync(companyId, h.PartnerId, ct).ConfigureAwait(false);
        if (effective.IsBlocked)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", $"Clientul este blocat pentru comenzi noi: {effective.BlockReason}.");
        }

        if (h.CustomerOrderRef is null && settings.RequiresCustomerOrderRef)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_REQUIRED", "Clientul cere referința comenzii lui; completați-o înainte de confirmare.");
        }

        if (h.CustomerOrderRef is { } reference && await store.CountCustomerRefAsync(companyId, h.PartnerId, reference, h.Id, ct).ConfigureAwait(false) > 0)
        {
            var message = $"Clientul are deja o comandă cu referința {reference}.";
            if (settings.DuplicateCustomerRefAction == 2)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_DUPLICATE", message);
            }

            warnings.Add(message);
        }

        var items = order.Lines.Where(l => l.Kind == QuoteLineKind.Item).ToList();
        if (items.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", "Comanda nu are linii de articol.");
        }

        if (items.FirstOrDefault(l => l.UnitPrice is null) is { } unpriced)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Linia {unpriced.LineNo} ({unpriced.VariantCode}) nu are preț.");
        }

        if (settings.UnresolvedImportLines > 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_IMPORT_UNRESOLVED",
                $"Comanda importată are {settings.UnresolvedImportLines} linii nerezolvate (probabile, fără potrivire sau nelistate).");
        }

        // Aprobarea pe valoare (V3 3.8): comanda acoperita de o oferta aprobata (valoarea in limita celei maxime a ofertei) nu mai cere aprobare.
        QuoteDetail? quote = null;
        long? approvalQuote = null;
        if (h.SourceQuoteId is { } quoteId)
        {
            quote = await quotes.GetAsync(companyId, quoteId, context.UserId, today, ct).ConfigureAwait(false);
            if (quote is not null && h.NetAmountRon <= quote.Header.MaxNetAmountRon)
            {
                approvalQuote = quoteId;
            }
        }

        // Exceptiile de pret (V2 3.9): blocarile opresc confirmarea; restul cer aprobarea de nivelul regulilor de pret, chiar si sub o oferta aprobata.
        byte? priceLevel = null;
        if (!approved && pricing is not null
            && await pricing.GetAsync(companyId, SalesDocumentType.SalesOrder, h.Id, ct).ConfigureAwait(false) is { } px)
        {
            switch (px.State.PriceBlockKind)
            {
                case 3:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_MARGIN", "Marja unei linii este sub minimul firmei, iar politica de preț o blochează.");
                case 4:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul unei linii este sub cost, iar politica de preț îl blochează.");
                case 5:
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_MISSING", "Prețul unei linii este sub prețul minim al listei.");
                default:
                    break;
            }

            priceLevel = px.State.PriceApprovalLevel;
            if (priceLevel is not null && px.State.PxBelowCost && !px.State.ApprovedBelowCost && px.State.PriceReasonId is null)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST", "Prețul sub cost se trimite la aprobare doar cu un motiv al excepției.");
            }
        }

        if (!approved)
        {
            ApprovalNeed? need = null;
            if (approvalQuote is null)
            {
                var (valueNeed, plan) = await approvals.PlanAsync(SalesDocumentType.SalesOrder, h.PartnerId, h.PaymentTermDays, h.NetAmountRon, ct).ConfigureAwait(false);
                need = plan.OrderValueApproval ? valueNeed : null;
            }

            if (priceLevel is { } level && level > (need?.Level ?? 0))
            {
                need = new ApprovalNeed(level, need?.ExtraDays ?? 0);
            }

            if (need is not null)
            {
                await approvalStore.RequestAsync(companyId, SalesDocumentType.SalesOrder, h.Id, need, context.UserId, ct).ConfigureAwait(false);
                var pending = await store.GetAsync(companyId, h.Id, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
                warnings.Add(priceLevel is not null
                    ? $"Excepțiile de preț sau valoarea comenzii cer aprobarea de nivel {need.Level}; comanda așteaptă aprobarea."
                    : $"Valoarea comenzii cere aprobarea de nivel {need.Level}; comanda așteaptă aprobarea.");
                audit.Describe("Sales.Order", h.Id, new { ApprovalRequested = need.Level, PriceLevel = priceLevel, h.NetAmountRon, need.ExtraDays });
                return new SalesOrderConfirmation(h.Id, h.Number, SalesOrderStatus.PendingApproval, pending.Header.Revision, pending.Header.RowVersion, false, false,
                    warnings);
            }
        }

        // Creditul (V1 4.3): comanda in ciorna nu e in expunere; deblocarea valabila se consuma aici.
        var check = await credit.CheckAsync(companyId, new CreditCheckRequest(h.PartnerId, CreditCheckPoint.OrderConfirm, h.TotalAmountRon, false,
            SalesDocumentTypes.Order, h.Id, true), ct).ConfigureAwait(false);
        if (check.ErrorCode == "SALES_CUSTOMER_BLOCKED")
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED", check.Reasons.FirstOrDefault() ?? "Clientul este blocat.");
        }

        var creditHold = check.Outcome == CreditCheckOutcome.Hold;
        CreditHoldReason? holdReason = null;
        if (creditHold)
        {
            holdReason = HoldReason(check.Exposure);
            warnings.Add("Comanda rămâne oprită pentru credit: " + string.Join(" ", check.Reasons));
        }
        else if (check.Outcome == CreditCheckOutcome.Warning)
        {
            warnings.AddRange(check.Reasons);
        }

        // Avansul (V3 3.6, 3.11): procentul comenzii; fara el, clientul nou (fara comenzi confirmate) primeste NewCustomerAdvancePct.
        decimal? advancePct = null;
        var pct = h.AdvancePct;
        if (pct == 0 && settings.IsNewCustomer && settings.NewCustomerAdvancePct > 0)
        {
            pct = settings.NewCustomerAdvancePct;
            advancePct = pct;
            warnings.Add($"Client nou: se cere avans {pct:0.##}% înainte de livrare.");
        }

        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var advanceAmount = PrecisionRounding.Amount(h.TotalAmount * pct / 100m, amounts);
        var advanceHold = advanceAmount > 0;

        var (scheduled, promiseWarnings) = await promises.CalculateAsync(order, settings, today, new Dictionary<long, decimal>(), ct).ConfigureAwait(false);
        warnings.AddRange(promiseWarnings);

        var number = h.Number ?? (await numbers.NextAsync(companyId, SalesDocumentTypes.Order, h.DocDate, ct,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var approvedAmount = approvalQuote is not null && quote is not null ? quote.Header.MaxNetAmountRon : h.NetAmountRon;
        var state = await store.ConfirmAsync(companyId, h.Id, new OrderConfirmWrite(number, creditHold, holdReason, advancePct, advanceAmount, advanceHold,
            approvedAmount, approvalQuote, scheduled), rowVersion, context.UserId, ct).ConfigureAwait(false);

        if (quote is not null)
        {
            await links.ActivateAsync(OrderErrors.Ref(h.Id), ct).ConfigureAwait(false);
            await CloseQuoteAsync(quote, order, today, ct).ConfigureAwait(false);
        }

        var confirmed = await store.GetAsync(companyId, h.Id, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await reservations.SyncAsync(confirmed, settings, today, [], ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new ComandaVanzareConfirmata(h.Id, number, h.PartnerId, h.DeliveryPointId, h.WarehouseId, OrderEvents.Lines(confirmed), creditHold,
            advanceHold) { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);

        if (advanceHold && settings.AutoProformaOnAdvance)
        {
            var proforma = await proformas.CreateAdvanceFromOrderAsync(confirmed, pct, ct).ConfigureAwait(false);
            if (proforma is not null)
            {
                warnings.Add("S-a pregătit proforma de avans (ciornă); emiteți-o și trimiteți-o clientului.");
            }
        }

        var finalRowVersion = state.RowVersion;
        var email = data.Partner.Email;
        if (settings.OrderConfirmationSendMode == 2 && !string.IsNullOrWhiteSpace(email) && !creditHold)
        {
            var sent = await sender.SendAsync(h.Id, SendChannel.Email, email, ct).ConfigureAwait(false);
            finalRowVersion = sent.RowVersion;
            warnings.Add($"Confirmarea comenzii a fost trimisă la {email}.");
        }

        audit.Describe("Sales.Order", h.Id, new { Number = number, h.TotalAmountRon, CreditHold = creditHold, check.ReleaseId, AdvanceHold = advanceHold, Approved = approved });
        return new SalesOrderConfirmation(state.Id, state.Number, state.Status, state.Revision, finalRowVersion, creditHold, advanceHold, warnings);
    }

    internal static CreditHoldReason HoldReason(CreditExposure e)
    {
        var limit = e.CreditLimitAmount is { } l && e.TotalRon > l;
        var overdue = e.OverdueBlockDays > 0 && e.MaxOverdueDays > e.OverdueBlockDays;
        return limit && overdue ? CreditHoldReason.Both : overdue ? CreditHoldReason.Overdue : CreditHoldReason.Limit;
    }

    // Oferta trimisa devine acceptata prin comanda (liniile preluate, cu cantitatile comandate); rezervarea ei provizorie face loc celei ferme.
    private async Task CloseQuoteAsync(QuoteDetail quote, SalesOrderDetail order, DateOnly today, CancellationToken ct)
    {
        if (quote.Header.Status == QuoteStatus.Sent)
        {
            var ordered = order.Lines.Where(l => l.QuoteLineId is not null).GroupBy(l => l.QuoteLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty ?? 0m));
            var acceptance = new RecordQuoteAcceptance(quote.Header.Id, today, null, order.Header.CustomerOrderRef,
                [.. quote.Lines.Where(l => l.Kind == QuoteLineKind.Item).Select(l => new QuoteAcceptanceLine(l.Id, ordered.ContainsKey(l.Id),
                    ordered.TryGetValue(l.Id, out var q) ? q : null))], quote.Header.RowVersion);
            var state = await quotes.AcceptAsync(context.CompanyId, acceptance, today, context.UserId, ct).ConfigureAwait(false);
            await outbox.EnqueueAsync(new OfertaInchisa(quote.Header.Id, state.Number, QuoteOutcome.Accepted, null, null, quote.Header.NetAmountRon,
                quote.Header.MaxNetAmountRon, null) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }

        await quoteReservations.ReleaseAllAsync(quote, ct).ConfigureAwait(false);
    }
}
