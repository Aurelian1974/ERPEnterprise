using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Needs;

// Necesarul de aprovizionare (02.04 A2 3.3, 4.2, 4.3; pasul A2.2): calculul din referatele aprobate, din stocul sub minim (pe disponibilul proiectat, cu tot ce e pe
// drum) si din MRP; revizuirea liniilor, validarea si comenzile generate (CF-NC), cate una pe furnizor × moneda × gestiune.

public enum NeedOrigin : byte
{
    Request = 1,
    StockMinimum = 2,
    Mrp = 3,
    Manual = 4,
}

public enum NeedAction : byte
{
    Order = 1,
    RequestQuotation = 2,
    Postpone = 3,
}

public sealed record NeedRequestInput(long RequestId, long RequestLineId, int? ItemVariantId, string? Description, int? WarehouseId, DateOnly NeededBy, decimal AvailableQtyBase,
    int? SuggestedPartnerId, byte Priority);

public sealed record NeedOnOrder(int ItemVariantId, int WarehouseId, decimal QtyBase);

public sealed record NeedSupplier(int ItemVariantId, int PartnerId, short? LeadTimeDays, decimal? MinOrderQty, decimal? OrderMultiple, int PurchaseUomId, decimal UomFactor,
    short? TermsLeadTimeDays, int? BuyerUserId, string? CurrencyCode, bool IsBlocked);

public sealed record NeedMrpRow(long Id, int ItemVariantId, int WarehouseId, decimal QtyBase, DateOnly NeededBy);

public sealed record NeedInputs(IReadOnlyList<NeedRequestInput> Requests, IReadOnlyList<int> Variants, IReadOnlyList<NeedOnOrder> OnOrder,
    IReadOnlyList<NeedSupplier> Suppliers, IReadOnlyList<NeedMrpRow> Mrp);

public sealed record NeedLineSource(long RequestId, long RequestLineId, decimal QtyBase);

public sealed record NeedLineSave(short LineNumber, int? ItemVariantId, string? Description, int? WarehouseId, DateOnly NeededBy, NeedOrigin Origin, decimal QtyBase,
    int? PurchaseUomId, decimal UomFactor, decimal? ProjectedMinQty, decimal? ProjectedAtHorizonQty, decimal? MinQty, decimal? MaxQty, decimal? ReorderQty,
    decimal? OnOrderQty, int? PartnerId, decimal? UnitPrice, string? CurrencyCode, decimal DiscountPct, byte? PriceSource, int? BuyerUserId, NeedAction Action,
    long? MrpDemandId, string? Notes, IReadOnlyList<NeedLineSource> Sources);

public sealed record PurchaseNeedLineDto(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, int? WarehouseId,
    DateOnly NeededBy, NeedOrigin Origin, decimal QtyBase, int? PurchaseUomId, decimal UomFactor, decimal? ProjectedMinQty, decimal? ProjectedAtHorizonQty, decimal? MinQty,
    decimal? MaxQty, decimal? ReorderQty, decimal? OnOrderQty, int? PartnerId, string? PartnerName, decimal? UnitPrice, string? CurrencyCode, decimal DiscountPct,
    byte? PriceSource, int? BuyerUserId, NeedAction Action, long? MrpDemandId, bool IsModified, bool IsOpen, string? Notes, bool VariantInactive = false);

public sealed record PurchaseNeedHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, DateOnly HorizonDate, string? ParamsJson, DateTime CalculatedAt,
    int CalculatedBy, byte Status, byte[] RowVersion);

public sealed record PurchaseNeedDetail(PurchaseNeedHeaderDto Header, IReadOnlyList<PurchaseNeedLineDto> Lines, IReadOnlyList<(long NeedLineId, NeedLineSource Source)> Sources);

public sealed record PurchaseNeedRow(long Id, string? Number, DateOnly DocDate, DateOnly HorizonDate, int CalculatedBy, byte Status, int LineCount, decimal EstimatedValue);

public sealed record NeedGenerated(long NeedId, IReadOnlyList<long> OrderIds);

public interface IPurchaseNeedStore
{
    Task<NeedInputs> GetInputsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, long? excludeNeedId, CancellationToken ct);

    /// <summary>Blocarea calculelor firmei, luata inainte de orice citire (A2-A9); tine pana la commit.</summary>
    Task LockCalculationAsync(int companyId, CancellationToken ct);

    Task<long?> FindUserDraftAsync(int companyId, int userId, CancellationToken ct);

    Task<long> SaveAsync(int companyId, int transactionTypeId, DateOnly docDate, DateOnly horizon, string paramsJson, IReadOnlyList<NeedLineSave> lines, int userId,
        CancellationToken ct);

    Task<PurchaseNeedDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<PurchaseNeedRow>> ListAsync(int companyId, byte? status, CancellationToken ct);

    Task SaveLineAsync(int companyId, SavePurchaseNeedLine line, CancellationToken ct);

    /// <summary>Codificarea liniei necodificate, in ciorna sau dupa validare (53102 linia codificata/inchisa, 53015 varianta inactiva); intoarce necesarul.</summary>
    Task<long> CodeLineAsync(int companyId, CodePurchaseNeedLine line, int userId, CancellationToken ct);

    Task<string> ValidateAsync(int companyId, long id, string number, int userId, CancellationToken ct);

    Task SetStatusAsync(int companyId, long id, byte status, int userId, CancellationToken ct);

    Task RefreshOpenAsync(long id, CancellationToken ct);

    Task<int> UpsertMrpAsync(int companyId, Guid runId, DateTime runAt, IReadOnlyList<MrpDemandInput> rows, CancellationToken ct);
}

public sealed record MrpDemandInput(int ItemVariantId, int WarehouseId, decimal QtyBase, DateOnly NeededBy, string? PlannedOrderRef);

public static class NeedErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Necesarul nu există.");
}

/// <summary>
/// Cantitatea propusa din stocul minim (A2 4.2 pasul 2), logica pura: sub minim pe drumul pana la orizont, cantitatea = max − proiectatul la orizont (cu tot ce e pe
/// drum), altfel max(reaprovizionarea, min − proiectatul); apoi rotunjita in sus la minimul si multiplul furnizorului (in UM de cumparare). Rezultat ≤ 0 = amanata.
/// </summary>
public static class NeedRules
{
    public static decimal? MinimumQty(decimal projectedMin, decimal projectedAtHorizon, decimal min, decimal? max, decimal? reorder)
    {
        if (projectedMin >= min)
        {
            return null;
        }

        return max is { } m ? m - projectedAtHorizon : Math.Max(reorder ?? 0m, min - projectedAtHorizon);
    }

    public static decimal RoundUp(decimal qtyBase, decimal factor, decimal? minOrderQty, decimal? multiple)
    {
        if (qtyBase <= 0m)
        {
            return 0m;
        }

        var qty = qtyBase / factor;
        if (minOrderQty is { } min && qty < min)
        {
            qty = min;
        }

        if (multiple is > 0m)
        {
            qty = Math.Ceiling(qty / multiple.Value) * multiple.Value;
        }
        else
        {
            qty = Math.Ceiling(qty);
        }

        return qty * factor;
    }

    public static NeedAction ProposeAction(int? variant, int? partner, decimal? price, decimal valueRon, decimal rfqAboveRon) =>
        variant is not null && partner is not null && price is not null && valueRon < rfqAboveRon ? NeedAction.Order : NeedAction.RequestQuotation;
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
public sealed record ListPurchaseNeeds(byte? Status = null) : IQuery<IReadOnlyList<PurchaseNeedRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
public sealed record GetPurchaseNeed(long Id) : IQuery<PurchaseNeedDetail>;

/// <summary>Calculul necesarului pe gestiunile date (A2 4.2); ciorna anterioara a utilizatorului se inlocuieste, liniile ei modificate manual se pastreaza.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.PurchaseNeed.Calculate")]
public sealed record CalculatePurchaseNeed(IReadOnlyList<int> WarehouseIds, bool IncludeRequests = true, bool IncludeMinimum = true, bool IncludeMrp = true)
    : ICommand<long>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.PurchaseNeed.SaveLine")]
public sealed record SavePurchaseNeedLine(long LineId, int? ItemVariantId, decimal QtyBase, int? PartnerId, decimal? UnitPrice, string? CurrencyCode, int? PurchaseUomId,
    decimal? UomFactor, NeedAction Action, string? Notes) : ICommand<int>;

/// <summary>
/// Codifica linia necodificata a necesarului (A2 regula 3): alege varianta, si dupa validare; UM-ul de cumparare implicit e cel de baza. Linia codificata
/// poate fi apoi comandata (53107 pana atunci). Intoarce necesarul liniei.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.PurchaseNeed.CodeLine")]
public sealed record CodePurchaseNeedLine(long LineId, int ItemVariantId, int? PurchaseUomId = null, decimal? UomFactor = null) : ICommand<long>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.PurchaseNeed.Validate")]
public sealed record ValidatePurchaseNeed(long Id) : ICommand<string>;

/// <summary>Comenzile din liniile „Comanda” ale necesarului validat (CF-NC, A2 4.3 pasul 3): una pe furnizor × moneda × gestiune, in ciorna, cu legaturile ORDER.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
[Audited("Purch.PurchaseNeed.GenerateOrders")]
public sealed record GenerateOrdersFromNeed(long NeedId, IReadOnlyList<long>? LineIds = null) : ICommand<NeedGenerated>;

/// <summary>Randurile unei rulari MRP (evenimentul NecesarCalculat al modulului 02.08, pe acelasi punct de intrare).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.MrpDemand.Record")]
public sealed record RecordMrpRun(Guid MrpRunId, DateTime RunAt, IReadOnlyList<MrpDemandInput> Rows) : ICommand<int>;

internal sealed class ListPurchaseNeedsHandler(IPurchaseNeedStore store, ICurrentContext context) : IQueryHandler<ListPurchaseNeeds, IReadOnlyList<PurchaseNeedRow>>
{
    public Task<IReadOnlyList<PurchaseNeedRow>> Handle(ListPurchaseNeeds request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);
}

internal sealed class GetPurchaseNeedHandler(IPurchaseNeedStore store, ICurrentContext context) : IQueryHandler<GetPurchaseNeed, PurchaseNeedDetail>
{
    public async Task<PurchaseNeedDetail> Handle(GetPurchaseNeed request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NeedErrors.NotFound();
}

internal sealed class CalculatePurchaseNeedValidator : AbstractValidator<CalculatePurchaseNeed>
{
    public CalculatePurchaseNeedValidator() => RuleFor(x => x.WarehouseIds).NotEmpty().WithMessage("Alegeți cel puțin o gestiune.");
}

internal sealed class CalculatePurchaseNeedHandler(IPurchaseNeedStore store, IStockLedger ledger, IEnumerable<IStockPolicyProvider> policies,
    IPurchaseOrderSupply supply, ISupplierPriceProvider prices, IExchangeRateProvider rates, IPurchaseSettingsProvider settings, ITransactionTypeService transactions,
    IDocumentLinkService links, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CalculatePurchaseNeed, long>
{
    public async Task<long> Handle(CalculatePurchaseNeed request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var config = await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.PurchaseNeed, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == "NC-GEN") ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Tranzacția NC-GEN nu e activă pentru utilizator.");

        // A2-A9: doua calcule simultane nu citesc aceleasi referate si acelasi stoc; al doilea asteapta commit-ul primului si vede consumul lui.
        await store.LockCalculationAsync(companyId, cancellationToken).ConfigureAwait(false);

        // Ciorna anterioara a utilizatorului (4.2 pasul 8): liniile modificate manual trec in calculul nou; legaturile ei in ciorna se elibereaza.
        var previousId = await store.FindUserDraftAsync(companyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var kept = new List<PurchaseNeedLineDto>();
        if (previousId is { } prev)
        {
            var previous = await store.GetAsync(companyId, prev, cancellationToken).ConfigureAwait(false);
            kept.AddRange(previous?.Lines.Where(l => l.IsModified) ?? []);
            await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, prev), cancellationToken).ConfigureAwait(false);
            await store.SetStatusAsync(companyId, prev, 9, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        var inputs = await store.GetInputsAsync(companyId, request.WarehouseIds, previousId, cancellationToken).ConfigureAwait(false);
        var blocked = await blocks.BlockedAsync(inputs.Suppliers.Select(s => s.PartnerId), cancellationToken).ConfigureAwait(false);
        var suppliers = inputs.Suppliers.ToDictionary(s => s.ItemVariantId, s => s with { IsBlocked = s.IsBlocked || blocked.ContainsKey(s.PartnerId) });
        var lines = new List<NeedLineSave>();
        var horizonMax = today;

        // 1. Referatele: liniile codificate cu aceeasi varianta si gestiune se unesc; cele necodificate raman separate.
        if (request.IncludeRequests)
        {
            foreach (var group in inputs.Requests.Where(r => r.AvailableQtyBase > 0m)
                .GroupBy(r => r.ItemVariantId is null ? $"U{r.RequestLineId}" : $"V{r.ItemVariantId}-{r.WarehouseId}"))
            {
                var first = group.First();
                var sup = first.ItemVariantId is { } v && suppliers.TryGetValue(v, out var s) && !s.IsBlocked ? s : null;
                lines.Add(Line(NeedOrigin.Request, first.ItemVariantId, first.Description, first.WarehouseId, group.Min(r => r.NeededBy), group.Sum(r => r.AvailableQtyBase), sup,
                    sup?.PartnerId ?? first.SuggestedPartnerId, null, null, null, null, null, null, null,
                    [.. group.Select(r => new NeedLineSource(r.RequestId, r.RequestLineId, r.AvailableQtyBase))]));
            }
        }

        // 2. Stocul sub minim, pe disponibilul proiectat plus ce e pe drum si nu e in el (regula 5).
        var policy = policies.FirstOrDefault();
        if (request.IncludeMinimum || request.IncludeMrp)
        {
            var unconfirmed = (await supply.GetOpenSupplyAsync(companyId, inputs.Variants, null, cancellationToken).ConfigureAwait(false)).Where(r => !r.IsConfirmed).ToList();
            foreach (var warehouse in request.WarehouseIds)
            {
                var policyMap = policy is null || inputs.Variants.Count == 0 ? new Dictionary<int, ItemStockPolicyDto>()
                    : await policy.GetManyAsync(warehouse, inputs.Variants, cancellationToken).ConfigureAwait(false);
                foreach (var (variant, p) in policyMap)
                {
                    if (request.IncludeMinimum && p.Replenishment == ReplenishmentMethod.MinMax && p.MinQty is { } min)
                    {
                        var sup = suppliers.TryGetValue(variant, out var s) && !s.IsBlocked ? s : null;
                        var lead = sup?.LeadTimeDays ?? sup?.TermsLeadTimeDays ?? 0;
                        var horizon = today.AddDays(lead + config.NeedReviewDays);
                        horizonMax = horizon > horizonMax ? horizon : horizonMax;
                        var projected = await ledger.GetProjectedAvailabilityAsync(companyId, null, warehouse, variant, today, horizon.DayNumber - today.DayNumber + 1,
                            cancellationToken).ConfigureAwait(false);
                        var onOrder = inputs.OnOrder.Where(o => o.ItemVariantId == variant && o.WarehouseId == warehouse).Sum(o => o.QtyBase)
                            + unconfirmed.Where(u => u.ItemVariantId == variant && u.WarehouseId == warehouse && u.ExpectedDate <= horizon).Sum(u => u.OpenQtyBase);
                        var pMin = projected.Count == 0 ? 0m : projected.Min(d => d.Projected);
                        var pH = (projected.Count == 0 ? 0m : projected[^1].Projected) + onOrder;
                        if (NeedRules.MinimumQty(pMin, pH, min, p.MaxQty, p.ReorderQty) is not { } raw)
                        {
                            continue;
                        }

                        var qty = NeedRules.RoundUp(raw, sup?.UomFactor ?? 1m, sup?.MinOrderQty, sup?.OrderMultiple);
                        lines.Add(Line(NeedOrigin.StockMinimum, variant, null, warehouse, today, qty, sup, sup?.PartnerId, pMin, pH, min, p.MaxQty, p.ReorderQty, onOrder,
                            qty <= 0m ? "Sub minim până la intrarea comenzilor deja făcute: cereți devansarea." : null, []));
                    }
                    else if (request.IncludeMrp && p.Replenishment == ReplenishmentMethod.Mrp)
                    {
                        var sup = suppliers.TryGetValue(variant, out var s) && !s.IsBlocked ? s : null;
                        foreach (var m in inputs.Mrp.Where(m => m.ItemVariantId == variant && m.WarehouseId == warehouse))
                        {
                            lines.Add(Line(NeedOrigin.Mrp, variant, null, warehouse, m.NeededBy, m.QtyBase, sup, sup?.PartnerId, null, null, null, null, null, null, null, [],
                                m.Id));
                        }
                    }
                }
            }
        }

        // Liniile modificate manual in ciorna anterioara (fara surse de referat, care se recalculeaza).
        foreach (var k in kept.Where(k => k.Origin != NeedOrigin.Request))
        {
            lines.Add(new NeedLineSave(0, k.ItemVariantId, k.Description, k.WarehouseId, k.NeededBy, k.Origin, k.QtyBase, k.PurchaseUomId, k.UomFactor, k.ProjectedMinQty,
                k.ProjectedAtHorizonQty, k.MinQty, k.MaxQty, k.ReorderQty, k.OnOrderQty, k.PartnerId, k.UnitPrice, k.CurrencyCode, k.DiscountPct, k.PriceSource, k.BuyerUserId,
                k.Action, k.MrpDemandId, k.Notes, []));
        }

        // 5. Pretul prin ISupplierPriceProvider, pe cantitatea rotunjita, in moneda furnizorului; 7. actiunea propusa.
        var priced = new List<NeedLineSave>();
        foreach (var byPartner in lines.Select((l, i) => (l, i)).GroupBy(x => x.l.PartnerId))
        {
            var group = byPartner.ToList();
            IReadOnlyDictionary<int, ProposedPrice?> proposals = new Dictionary<int, ProposedPrice?>();
            var currency = group[0].l.CurrencyCode ?? "RON";
            var candidates = group.Where(x => x.l.ItemVariantId is not null && x.l.PurchaseUomId is not null && x.l.UnitPrice is null).ToList();
            if (byPartner.Key is { } partner && candidates.Count > 0)
            {
                proposals = await prices.ProposeAsync(companyId, partner, today, currency,
                    [.. candidates.Select(x => (x.l.ItemVariantId!.Value, x.l.PurchaseUomId!.Value, x.l.QtyBase / x.l.UomFactor))], cancellationToken).ConfigureAwait(false);
            }

            for (var k = 0; k < group.Count; k++)
            {
                var (l, _) = group[k];
                var index = candidates.FindIndex(c => c.i == group[k].i);
                var price = l.UnitPrice;
                var source = l.PriceSource;
                var discount = l.DiscountPct;
                if (index >= 0 && proposals.TryGetValue(index, out var proposal) && proposal is not null)
                {
                    (price, discount, source) = (proposal.UnitPrice, proposal.DiscountPct, proposal.Source);
                }

                var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, today, cancellationToken).ConfigureAwait(false)).PerUnit;
                var value = price is { } pr ? l.QtyBase / l.UomFactor * pr * (1 - discount / 100m) * rate : 0m;
                var action = l.Action == NeedAction.Postpone || (l.Origin != NeedOrigin.Request && l.QtyBase <= 0m) ? NeedAction.Postpone
                    : kept.Any(x => x.ItemVariantId == l.ItemVariantId && x.WarehouseId == l.WarehouseId && x.Origin == l.Origin) ? l.Action
                    : NeedRules.ProposeAction(l.ItemVariantId, l.PartnerId, price, value, config.RfqRequiredAboveRon);
                priced.Add(l with { UnitPrice = price, DiscountPct = discount, PriceSource = source, Action = action });
            }
        }

        var numbered = priced.Select((l, i) => l with { LineNumber = (short)(i + 1) }).ToList();
        var paramsJson = System.Text.Json.JsonSerializer.Serialize(new { request.WarehouseIds, request.IncludeRequests, request.IncludeMinimum, request.IncludeMrp });
        var id = await store.SaveAsync(companyId, transaction.Id, today, horizonMax, paramsJson, numbered, context.UserId, cancellationToken).ConfigureAwait(false);

        // Legaturile NEED in ciorna pe liniile referatelor (rezerva cantitatea pana la validare).
        var detail = (await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false))!;
        var requests = detail.Sources.Select(s => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseRequest, s.Source.RequestId,
            s.Source.RequestLineId, PurchaseConsumptionGroups.Need), s.NeedLineId, s.Source.QtyBase, null, null)).ToList();
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, id), transaction.Id, requests, LinkState.Draft,
                cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseNeed", id, new { request.WarehouseIds, Lines = numbered.Count });
        return id;

        NeedLineSave Line(NeedOrigin origin, int? variant, string? description, int? warehouse, DateOnly neededBy, decimal qtyBase, NeedSupplier? sup, int? partner,
            decimal? pMin, decimal? pH, decimal? min, decimal? max, decimal? reorder, decimal? onOrder, string? notes, IReadOnlyList<NeedLineSource> sources,
            long? mrpId = null) =>
            new(0, variant, description, warehouse, neededBy, origin, qtyBase, sup?.PurchaseUomId, sup?.UomFactor ?? 1m, pMin, pH, min, max, reorder, onOrder, partner, null,
                sup?.CurrencyCode?.Trim() ?? "RON", 0m, null, sup?.BuyerUserId, NeedAction.Order, mrpId, notes, sources);
    }
}

internal sealed class SavePurchaseNeedLineHandler(IPurchaseNeedStore store, ICurrentContext context) : ICommandHandler<SavePurchaseNeedLine, int>
{
    public async Task<int> Handle(SavePurchaseNeedLine request, CancellationToken cancellationToken)
    {
        await store.SaveLineAsync(context.CompanyId, request, cancellationToken).ConfigureAwait(false);
        return 1;
    }
}

internal sealed class CodePurchaseNeedLineValidator : AbstractValidator<CodePurchaseNeedLine>
{
    public CodePurchaseNeedLineValidator()
    {
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
        RuleFor(x => x.UomFactor).GreaterThan(0m).When(x => x.UomFactor is not null).WithMessage("Factorul UM-ului de cumpărare trebuie să fie pozitiv.");
        RuleFor(x => x.UomFactor).NotNull().When(x => x.PurchaseUomId is not null).WithMessage("UM-ul de cumpărare cere factorul de conversie.");
    }
}

internal sealed class CodePurchaseNeedLineHandler(IPurchaseNeedStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<CodePurchaseNeedLine, long>
{
    public async Task<long> Handle(CodePurchaseNeedLine request, CancellationToken cancellationToken)
    {
        var needId = await store.CodeLineAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseNeed", needId, new { request.LineId, request.ItemVariantId, request.PurchaseUomId });
        return needId;
    }
}

internal sealed class ValidatePurchaseNeedHandler(IPurchaseNeedStore store, IDocumentLinkService links, INumberSeriesService numbers, IOutbox outbox, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<ValidatePurchaseNeed, string>
{
    public async Task<string> Handle(ValidatePurchaseNeed request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var need = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NeedErrors.NotFound();
        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, need.Header.Id);

        // Legaturile NEED se refac doar pentru liniile ramase; referatele liniilor amanate redevin disponibile (4.3 pasul 2).
        await links.DeactivateAsync(dest, cancellationToken).ConfigureAwait(false);
        var keptLines = need.Lines.Where(l => l.Action != NeedAction.Postpone).Select(l => l.Id).ToHashSet();
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.PurchaseNeed, need.Header.DocDate, cancellationToken).ConfigureAwait(false)).Formatted;
        var validatedNumber = await store.ValidateAsync(companyId, need.Header.Id, number, context.UserId, cancellationToken).ConfigureAwait(false);
        var requests = need.Sources.Where(s => keptLines.Contains(s.NeedLineId)).Select(s => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module,
            PurchaseDocumentTypes.PurchaseRequest, s.Source.RequestId, s.Source.RequestLineId, PurchaseConsumptionGroups.Need), s.NeedLineId, s.Source.QtyBase, null, null)).ToList();
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, dest, need.Header.TransactionTypeId, requests, LinkState.Active, cancellationToken).ConfigureAwait(false);
        }

        var lines = need.Lines.Where(l => keptLines.Contains(l.Id)).ToList();
        await outbox.EnqueueAsync(new NecesarValidat(need.Header.Id, validatedNumber, [.. lines.Select(l => new NecesarValidatLine(l.ItemVariantId, l.WarehouseId, l.QtyBase,
            (byte)l.Origin, (byte)l.Action, l.PartnerId))]) { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseNeed", need.Header.Id, new { validatedNumber, Lines = lines.Count });
        return validatedNumber;
    }
}

internal sealed class GenerateOrdersFromNeedHandler(IPurchaseNeedStore store, IPurchaseOrderStore orders, PurchaseOrderBuilder builder, IDocumentLinkService links,
    ITransactionTypeService transactions, ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<GenerateOrdersFromNeed, NeedGenerated>
{
    public async Task<NeedGenerated> Handle(GenerateOrdersFromNeed request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var need = await store.GetAsync(companyId, request.NeedId, cancellationToken).ConfigureAwait(false) ?? throw NeedErrors.NotFound();
        if (need.Header.Status != 3)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Comenzile se generează dintr-un necesar validat.");
        }

        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.PurchaseOrder, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == "CF-NC") ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Tranzacția CF-NC nu e activă pentru utilizator.");
        var chosen = need.Lines.Where(l => l.Action == NeedAction.Order && l.IsOpen && (request.LineIds is null || request.LineIds.Contains(l.Id))).ToList();
        if (chosen.Any(l => l.ItemVariantId is null))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_NEED_LINE_UNCODED", "O linie de comandat nu are variantă.");
        }

        var keys = chosen.Select(l => new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, need.Header.Id, l.Id, PurchaseConsumptionGroups.Order))
            .ToList();
        var available = keys.Count == 0 ? [] : (await links.GetAvailableAsync(keys, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Line.LineId!.Value, a => a.Available);
        var created = new List<long>();
        foreach (var group in chosen.Where(l => available.GetValueOrDefault(l.Id) > 0m).GroupBy(l => (l.PartnerId!.Value, l.CurrencyCode ?? "RON", l.WarehouseId ?? 0)))
        {
            var groupLines = group.ToList();
            var save = new SavePurchaseOrder(null, group.Key.Item1, OrderDays.Today(time), group.Key.Item2, group.Key.Item3, groupLines.Min(l => l.NeededBy), null, null, null,
                null, null, null, null, null, null, $"Din necesarul {need.Header.Number}", transaction.Id,
                [.. groupLines.Select(l => new OrderLineInput(l.ItemVariantId!.Value, l.PurchaseUomId, available[l.Id] / l.UomFactor, l.UnitPrice, l.DiscountPct, null, null,
                    null, null, null))], null);
            var build = await builder.BuildAsync(save, keepLineNumbers: false, cancellationToken).ConfigureAwait(false);
            var (orderId, _) = await orders.SaveAsync(companyId, build.Order, context.UserId, cancellationToken).ConfigureAwait(false);
            var order = (await orders.GetAsync(companyId, orderId, cancellationToken).ConfigureAwait(false))!;
            var requests = groupLines.Select((l, i) => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, need.Header.Id, l.Id,
                PurchaseConsumptionGroups.Order), order.Lines[i].Id, available[l.Id], null, null)).ToList();
            await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseOrder, orderId), transaction.Id, requests,
                LinkState.Draft, cancellationToken).ConfigureAwait(false);
            created.Add(orderId);
        }

        await store.RefreshOpenAsync(need.Header.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseNeed", need.Header.Id, new { Orders = created });
        return new NeedGenerated(need.Header.Id, created);
    }
}

internal sealed class RecordMrpRunHandler(IPurchaseNeedStore store, ICurrentContext context) : ICommandHandler<RecordMrpRun, int>
{
    public Task<int> Handle(RecordMrpRun request, CancellationToken cancellationToken) =>
        store.UpsertMrpAsync(context.CompanyId, request.MrpRunId, request.RunAt, request.Rows, cancellationToken);
}
