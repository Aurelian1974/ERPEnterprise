using Erp.Core.Contracts;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Orders;

// Vanzari V2 (02.03, V2 3.9): exceptiile de pret ale documentelor fara confirmare proprie, proforma scrisa de mana (PF-MAN) si factura fara sursa
// (FV-MAN). Preturile scrise raman ale utilizatorului; motorul le compara cu lista, costul si plafoanele, iar documentul nu se emite / valideaza pana la
// aprobarea exceptiilor (52115). Cererea si decizia folosesc jurnalul aprobarilor (sales.SalesApproval, DocumentType 3 si 6).

/// <summary>Exceptiile de pret ale unei proforme sau facturi in ciorna: o linie de articol cu pretul scris si discountul manual.</summary>
public sealed class DraftPriceCheck(IPriceEngine prices, IDocumentPricingStore store, ICustomerTermsProvider terms, ICurrentContext context)
{
    public sealed record Line(short LineNo, int ItemVariantId, int? UomId, decimal Qty, decimal? ManualDiscountPct, decimal? UnitPrice);

    /// <summary>
    /// Evalueaza liniile si scrie exceptiile; fara linii de articol sau fara lista de preturi, documentul ramane fara exceptii. Costul (sub cost, marja) e
    /// al gestiunii implicite a clientului; fara ea, costul nu se cunoaste si raman plafoanele si pretul minim.
    /// </summary>
    public async Task<byte[]> WriteAsync(SalesDocumentType documentType, long id, int partnerId, int? deliveryPointId, int transactionTypeId, string currency,
        DateOnly date, IReadOnlyList<Line> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var companyId = context.CompanyId;
        var pricing = new DocumentPricingWrite([], [], [], 0);
        if (lines.Count > 0 && await prices.ResolvePriceListAsync(companyId, partnerId, currency, ct).ConfigureAwait(false) is { } listId)
        {
            var effective = await terms.GetEffectiveAsync(companyId, partnerId, ct).ConfigureAwait(false);
            var result = await prices.PriceAsync(new PriceRequest(companyId, partnerId, deliveryPointId, documentType, transactionTypeId, listId, date, currency,
                effective.PaymentMethodId, effective.SalesAgentId, context.UserId, null, [],
                [.. lines.Select(l => new PriceRequestLine(l.LineNo, l.ItemVariantId, l.UomId, l.Qty, effective.DefaultWarehouseId, date, l.ManualDiscountPct,
                    l.UnitPrice, []))]), ct)
                .ConfigureAwait(false);
            pricing = DocumentPricingWrite.From(result);
        }

        return await store.WriteAsync(companyId, documentType, id, pricing, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// La emitere/validare (V2 3.9): blocarile opresc documentul (sub cost, sub marja, pret lipsa); exceptiile neaprobate il opresc cu 52115 (se cere
    /// aprobarea din fila Preturi).
    /// </summary>
    public async Task EnsureApprovedAsync(SalesDocumentType documentType, long id, CancellationToken ct)
    {
        if (await store.GetAsync(context.CompanyId, documentType, id, ct).ConfigureAwait(false) is not { } px)
        {
            return;
        }

        Quotes.QuotePriceGate.ThrowIfBlocked(px.Exceptions, false, true);
        if (px.State.PriceApprovalLevel is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_APPROVAL_PENDING",
                "Documentul are excepții de preț neaprobate: cereți aprobarea din fila Prețuri.");
        }
    }
}

/// <summary>Preturile proformei (V2 3.9): discounturile, exceptiile si starea aprobarii lor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaView)]
public sealed record GetProformaPricing(long Id) : IQuery<OrderPricingDto>;

/// <summary>Preturile facturii fara sursa (V2 3.9).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetInvoicePricing(long Id) : IQuery<OrderPricingDto>;

/// <summary>Motivul exceptiei de pret al proformei in ciorna (tip 6) si nota catre aprobator.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaEdit)]
[Audited("Sales.Proforma.PriceJustify")]
public sealed record JustifyProformaPrice(long Id, int? ReasonId, string? Note, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Motivul exceptiei de pret al facturii in ciorna (tip 6) si nota catre aprobator.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.PriceJustify")]
public sealed record JustifyInvoicePrice(long Id, int? ReasonId, string? Note, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Cererea de aprobare a exceptiilor de pret ale proformei in ciorna (V2 3.9); pretul sub cost cere motiv (52114), blocarile nu se aproba.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaEdit)]
[Audited("Sales.Proforma.PriceApprovalRequest")]
public sealed record RequestProformaPriceApproval(long Id) : ICommand<SalesDocumentSaved>;

/// <summary>Cererea de aprobare a exceptiilor de pret ale facturii fara sursa in ciorna (V2 3.9).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.PriceApprovalRequest")]
public sealed record RequestInvoicePriceApproval(long Id) : ICommand<SalesDocumentSaved>;

internal sealed class JustifyProformaPriceValidator : AbstractValidator<JustifyProformaPrice>
{
    public JustifyProformaPriceValidator()
    {
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class JustifyInvoicePriceValidator : AbstractValidator<JustifyInvoicePrice>
{
    public JustifyInvoicePriceValidator()
    {
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal static class DraftPricingHandlers
{
    public static async Task<OrderPricingDto> GetAsync(IDocumentPricingStore store, ICurrentContext context, SalesDocumentType type, long id, CancellationToken ct) =>
        DocumentPricingView.ForUser(await store.GetAsync(context.CompanyId, type, id, ct).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Documentul nu există."), context);

    /// <summary>Cere aprobarea nivelului scris de exceptii; documentul ramane in ciorna (sales.usp_SalesApproval_Request).</summary>
    public static async Task<SalesDocumentSaved> RequestAsync(IDocumentPricingStore store, ISalesApprovalStore approvals, ICurrentContext context,
        SalesDocumentType type, long id, CancellationToken ct)
    {
        var px = await store.GetAsync(context.CompanyId, type, id, ct).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Documentul nu există.");
        if (px.State.PriceApprovalLevel is not { } level)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_STATE_INVALID", "Documentul nu are excepții de preț de aprobat.");
        }

        Quotes.QuotePriceGate.ThrowIfBlocked(px.Exceptions, px.State.PxBelowCost && !px.State.ApprovedBelowCost, px.State.PriceReasonId is not null);
        await approvals.RequestAsync(context.CompanyId, type, id, new ApprovalNeed(level, 0), context.UserId, ct).ConfigureAwait(false);
        var after = await store.GetAsync(context.CompanyId, type, id, ct).ConfigureAwait(false);
        return new SalesDocumentSaved(id, after!.State.RowVersion, []);
    }
}

internal sealed class GetProformaPricingHandler(IDocumentPricingStore store, ICurrentContext context) : IQueryHandler<GetProformaPricing, OrderPricingDto>
{
    public Task<OrderPricingDto> Handle(GetProformaPricing request, CancellationToken cancellationToken) =>
        DraftPricingHandlers.GetAsync(store, context, SalesDocumentType.SalesProforma, request.Id, cancellationToken);
}

internal sealed class GetInvoicePricingHandler(IDocumentPricingStore store, ICurrentContext context) : IQueryHandler<GetInvoicePricing, OrderPricingDto>
{
    public Task<OrderPricingDto> Handle(GetInvoicePricing request, CancellationToken cancellationToken) =>
        DraftPricingHandlers.GetAsync(store, context, SalesDocumentType.SalesInvoice, request.Id, cancellationToken);
}

internal sealed class JustifyProformaPriceHandler(IDocumentPricingStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<JustifyProformaPrice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(JustifyProformaPrice request, CancellationToken cancellationToken)
    {
        var saved = await store.JustifyAsync(context.CompanyId, SalesDocumentType.SalesProforma, request.Id, request.ReasonId, request.Note, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { PriceReasonId = request.ReasonId, request.Note });
        return saved;
    }
}

internal sealed class JustifyInvoicePriceHandler(IDocumentPricingStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<JustifyInvoicePrice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(JustifyInvoicePrice request, CancellationToken cancellationToken)
    {
        var saved = await store.JustifyAsync(context.CompanyId, SalesDocumentType.SalesInvoice, request.Id, request.ReasonId, request.Note, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.Id, new { PriceReasonId = request.ReasonId, request.Note });
        return saved;
    }
}

internal sealed class RequestProformaPriceApprovalHandler(IDocumentPricingStore store, ISalesApprovalStore approvals, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RequestProformaPriceApproval, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(RequestProformaPriceApproval request, CancellationToken cancellationToken)
    {
        var saved = await DraftPricingHandlers.RequestAsync(store, approvals, context, SalesDocumentType.SalesProforma, request.Id, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { PriceApprovalRequested = true });
        return saved;
    }
}

internal sealed class RequestInvoicePriceApprovalHandler(IDocumentPricingStore store, ISalesApprovalStore approvals, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RequestInvoicePriceApproval, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(RequestInvoicePriceApproval request, CancellationToken cancellationToken)
    {
        var saved = await DraftPricingHandlers.RequestAsync(store, approvals, context, SalesDocumentType.SalesInvoice, request.Id, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.Id, new { PriceApprovalRequested = true });
        return saved;
    }
}
