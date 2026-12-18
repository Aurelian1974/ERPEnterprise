using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Orders;

// Vanzari V2.2 (02.03, V2 3.7–3.9): discounturile aplicate si exceptiile de pret ale comenzii, scrise la fiecare salvare, starea aprobarii lor si
// motivul exceptiei (macheta v2-05).

public sealed record DocumentDiscountDto(short? LineNo, int? DiscountRuleId, string Code, string? RuleName, bool IsManual, DiscountLevel Level, DiscountCalc Calc,
    short Sequence, decimal Pct, decimal AmountPerUnit, decimal Amount, bool IsPromotion, decimal? BonusQtyBase, int? BonusVariantId, string? BonusVariantCode);

/// <summary>O exceptie de pret a documentului; RequiredLevel 255 = blocata (nu se aproba).</summary>
public sealed record DocumentPriceExceptionDto(short? LineNo, PriceExceptionKind Kind, decimal Value, decimal Limit, byte RequiredLevel);

public sealed record DocumentPricedLineDto(short LineNo, decimal RuleDiscountPct, decimal? UnitCostRon, decimal? MarginPct);

/// <summary>
/// Starea preturilor comenzii: nivelul de aprobare cerut de exceptii (gol = fara), blocarea (3 marja, 4 sub cost, 5 pret lipsa), exceptiile curente si cele
/// deja aprobate, motivul si nota catre aprobator.
/// </summary>
public sealed record DocumentPricingState(byte? PriceApprovalLevel, byte? PriceBlockKind, decimal? PxManualPct, decimal? PxTotalPct, decimal? PxMinMarginPct,
    bool PxBelowCost, decimal? ApprovedManualPct, decimal? ApprovedTotalPct, decimal? ApprovedMarginPct, bool ApprovedBelowCost, int? PriceReasonId,
    string? PriceReasonName, string? PriceNote, byte Status, byte[] RowVersion);

public sealed record OrderPricingDto(DocumentPricingState State, IReadOnlyList<DocumentPricedLineDto> Lines, IReadOnlyList<DocumentDiscountDto> Discounts,
    IReadOnlyList<DocumentPriceExceptionDto> Exceptions, bool CanViewCost);

/// <summary>Ce scrie aplicatia dupa salvarea comenzii (sales.usp_DocumentPricing_Write).</summary>
public sealed record DocumentPricingWrite(IReadOnlyList<DocumentDiscountDto> Discounts, IReadOnlyList<DocumentPriceExceptionDto> Exceptions,
    IReadOnlyList<DocumentPricedLineDto> Lines, byte RequiredLevel)
{
    /// <summary>Din rezultatul motorului: discounturile liniilor, bonusul in marfa ca propunere pe linia sursa, exceptiile si marja.</summary>
    public static DocumentPricingWrite From(PricingResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var discounts = new List<DocumentDiscountDto>();
        var lines = new List<DocumentPricedLineDto>();
        foreach (var l in result.Lines)
        {
            if (l.ParentLineKey is { } parent)
            {
                var d = l.Discounts[0];
                discounts.Add(new DocumentDiscountDto((short)parent, d.DiscountRuleId, d.Code, null, false, d.Level, d.Calc, (short)(100 - l.LineKey), 100m,
                    d.AmountPerUnit, d.Amount, d.IsPromotion, l.Qty, l.ItemVariantId, null));
                continue;
            }

            discounts.AddRange(l.Discounts.Select(d => new DocumentDiscountDto((short)l.LineKey, d.DiscountRuleId, d.Code, null, d.IsManual, d.Level, d.Calc,
                d.Sequence, Math.Min(100m, d.Pct), d.AmountPerUnit, d.Amount, d.IsPromotion, null, null, null)));
            // Partea liniei din discounturile pe document (V2-A13) intra in pretul ei, deci si in procentul din reguli.
            var rules = l.Discounts.Where(d => !d.IsManual).Sum(d => d.AmountPerUnit) + (l.Qty is > 0m ? l.HeaderDiscountAmount / l.Qty.Value : 0m);
            lines.Add(new DocumentPricedLineDto((short)l.LineKey, l.ListPrice is { } list and > 0m ? Indicator.Round(Math.Min(100m, rules / list * 100m), 4) : 0m,
                l.UnitCostRon, l.MarginPct));
        }

        discounts.AddRange(result.HeaderDiscounts.Select(d => new DocumentDiscountDto(null, d.DiscountRuleId, d.Code, null, d.IsManual, d.Level, d.Calc, d.Sequence,
            Math.Min(100m, d.Pct), d.AmountPerUnit, d.Amount, d.IsPromotion, null, null, null)));
        return new DocumentPricingWrite(discounts,
            [.. result.Exceptions.Select(e => new DocumentPriceExceptionDto((short)e.LineKey, e.Kind, e.Value, e.Limit, e.RequiredLevel))], lines,
            result.RequiredApprovalLevel);
    }
}

/// <summary>Accesul la date al preturilor documentelor, comanda si oferta (sales.usp_DocumentPricing_*, sales.usp_*_PriceJustify).</summary>
public interface IDocumentPricingStore
{
    /// <summary>Scrie preturile si intoarce versiunea noua a documentului.</summary>
    Task<byte[]> WriteAsync(int companyId, SalesDocumentType documentType, long documentId, DocumentPricingWrite pricing, CancellationToken ct);

    Task<OrderPricingDto?> GetAsync(int companyId, SalesDocumentType documentType, long documentId, CancellationToken ct);

    Task<SalesDocumentSaved> JustifyAsync(int companyId, SalesDocumentType documentType, long id, int? reasonId, string? note, byte[] rowVersion, int userId,
        CancellationToken ct);
}

/// <summary>Preturile comenzii (v2-05): discounturile, exceptiile si starea aprobarii. Costul si marja se vad doar cu Sales.Price.ViewCost.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetOrderPricing(long Id) : IQuery<OrderPricingDto>;

/// <summary>Motivul exceptiei de pret (tip 6) si nota catre aprobator; pretul sub cost nu se trimite la aprobare fara motiv (52114).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderEdit)]
[Audited("Sales.Order.PriceJustify")]
public sealed record JustifyOrderPrice(long Id, int? ReasonId, string? Note, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

internal sealed class JustifyOrderPriceValidator : AbstractValidator<JustifyOrderPrice>
{
    public JustifyOrderPriceValidator()
    {
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

/// <summary>Preturile ofertei (v2-05 pe oferta, V2 3.9): aceleasi discounturi, exceptii si stare a aprobarii ca la comanda.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuotePricing(long Id) : IQuery<OrderPricingDto>;

/// <summary>Motivul exceptiei de pret al ofertei in ciorna (tip 6) si nota catre aprobator; pretul sub cost nu se trimite la aprobare fara motiv (52114).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.PriceJustify")]
public sealed record JustifyQuotePrice(long Id, int? ReasonId, string? Note, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

internal sealed class JustifyQuotePriceValidator : AbstractValidator<JustifyQuotePrice>
{
    public JustifyQuotePriceValidator()
    {
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetQuotePricingHandler(IDocumentPricingStore store, ICurrentContext context) : IQueryHandler<GetQuotePricing, OrderPricingDto>
{
    public async Task<OrderPricingDto> Handle(GetQuotePricing request, CancellationToken cancellationToken) =>
        DocumentPricingView.ForUser(await store.GetAsync(context.CompanyId, SalesDocumentType.SalesQuote, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw Quotes.QuoteErrors.NotFound(), context);
}

internal sealed class JustifyQuotePriceHandler(IDocumentPricingStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<JustifyQuotePrice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(JustifyQuotePrice request, CancellationToken cancellationToken)
    {
        var saved = await store.JustifyAsync(context.CompanyId, SalesDocumentType.SalesQuote, request.Id, request.ReasonId, request.Note, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Quote", request.Id, new { PriceReasonId = request.ReasonId, request.Note });
        return saved;
    }
}

/// <summary>Costul si marja se vad doar cu Sales.Price.ViewCost; fara drept, doar semnul exceptiei („marja sub minim”, V2 3.9).</summary>
internal static class DocumentPricingView
{
    public static OrderPricingDto ForUser(OrderPricingDto pricing, ICurrentContext context)
    {
        if (context.HasPermission(SalesPermissions.PriceViewCost))
        {
            return pricing with { CanViewCost = true };
        }

        return pricing with
        {
            CanViewCost = false,
            State = pricing.State with { PxMinMarginPct = null, ApprovedMarginPct = null },
            Lines = [.. pricing.Lines.Select(l => l with { UnitCostRon = null, MarginPct = null })],
            Exceptions = [.. pricing.Exceptions.Select(e => e.Kind is PriceExceptionKind.BelowMargin or PriceExceptionKind.BelowCost ? e with { Value = 0m, Limit = 0m } : e)],
        };
    }
}

internal sealed class GetOrderPricingHandler(IDocumentPricingStore store, ICurrentContext context) : IQueryHandler<GetOrderPricing, OrderPricingDto>
{
    public async Task<OrderPricingDto> Handle(GetOrderPricing request, CancellationToken cancellationToken)
    {
        var pricing = await store.GetAsync(context.CompanyId, SalesDocumentType.SalesOrder, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw OrderErrors.NotFound();
        if (context.HasPermission(SalesPermissions.PriceViewCost))
        {
            return pricing with { CanViewCost = true };
        }

        // Fara drept: doar semnul exceptiei („marja sub minim"), fara cost si marja (V2 3.9).
        return pricing with
        {
            CanViewCost = false,
            State = pricing.State with { PxMinMarginPct = null, ApprovedMarginPct = null },
            Lines = [.. pricing.Lines.Select(l => l with { UnitCostRon = null, MarginPct = null })],
            Exceptions = [.. pricing.Exceptions.Select(e => e.Kind is PriceExceptionKind.BelowMargin or PriceExceptionKind.BelowCost ? e with { Value = 0m, Limit = 0m } : e)],
        };
    }
}

internal sealed class JustifyOrderPriceHandler(IDocumentPricingStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<JustifyOrderPrice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(JustifyOrderPrice request, CancellationToken cancellationToken)
    {
        var saved = await store.JustifyAsync(context.CompanyId, SalesDocumentType.SalesOrder, request.Id, request.ReasonId, request.Note, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { PriceReasonId = request.ReasonId, request.Note });
        return saved;
    }
}
