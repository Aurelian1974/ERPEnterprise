using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Sales.Application;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Settings;

namespace Erp.Sales.Infrastructure.Pricing;

/// <summary>Regulile de discount si setarile de pret prin sales.usp_DiscountRule_* si sales.usp_PriceSettings_* (V2 3.6, 3.10).</summary>
public sealed class DiscountStore(IDbSession session) : IDiscountStore
{
    public async Task<DiscountCandidates> CandidatesAsync(PriceRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lines = Tvp.Create(("LineKey", typeof(int)), ("ItemVariantId", typeof(int)));
        foreach (var l in request.Lines)
        {
            lines.AddRow(l.LineKey, l.ItemVariantId);
        }

        var parameters = new DynamicParameters(new
        {
            request.CompanyId, request.UserId, request.PartnerId, request.DeliveryPointId, DocumentType = (byte)request.DocumentType,
            TransactionTypeId = (int?)request.TransactionTypeId, PriceListId = (int?)request.PriceListId,
            PriceDate = request.DocumentDate.ToDateTime(TimeOnly.MinValue), request.PaymentMethodId, request.SalesAgentId,
        });
        parameters.Add("Lines", lines.AsTableValuedParameter("sales.DiscountLineList"));
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_DiscountRule_Candidates", parameters, ct)).ConfigureAwait(false);
        var policy = await grid.ReadSingleOrDefaultAsync<PolicyRow>().ConfigureAwait(false);
        var levels = (await grid.ReadAsync<LevelRow>().ConfigureAwait(false)).ToList();
        var rules = (await grid.ReadAsync<CandidateRow>().ConfigureAwait(false)).ToList();
        var tiers = (await grid.ReadAsync<RuleTierRow>().ConfigureAwait(false)).ToLookup(t => t.DiscountRuleId);
        var keys = (await grid.ReadAsync<RuleLineRow>().ConfigureAwait(false)).ToLookup(k => k.DiscountRuleId, k => k.LineKey);
        if (policy is null)
        {
            // Firma fara setari de vanzari: fara reguli, cu politica implicita.
            return new DiscountCandidates([], PricingPolicy.Default);
        }

        return new DiscountCandidates(
            [.. rules.Select(r => new DiscountRuleData(r.Id, r.Code, r.Name, (DiscountKind)r.Kind, (DiscountLevel)r.Level, (DiscountCalc)r.Calc, r.Value, r.IsEditable,
                r.MaxValue, r.TierBasis, r.IsPromotion, r.ExclusiveGroup, r.Priority, (DiscountPresentation?)r.Presentation, r.MinDocumentAmount, r.BuyQty,
                r.FreeItemVariantId, r.FreeQty, r.MaxFreeQty, r.UserCanAdd, [.. tiers[r.Id].Select(t => new DiscountTier(t.Threshold, t.Value))],
                keys[r.Id].ToHashSet()))],
            new PricingPolicy(policy.LineDiscountCombination, policy.PromotionsExclusive, (DiscountPresentation)policy.DefaultDiscountPresentation,
                policy.MaxTotalDiscountPct, policy.MinMarginPct, policy.BelowMarginAction, policy.BelowCostAction, policy.AuthorIsAdmin, policy.AuthorManualCapPct,
                [.. levels.Select(l => new ApprovalLevelLimit(l.Level, l.MaxManualDiscountPct, l.MaxTotalDiscountPct, l.MinMarginPct, l.AllowBelowCost))]));
    }

    public async Task<IReadOnlyList<DiscountRuleListItem>> ListAsync(int companyId, string? search, DateOnly today, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ListRow>(session.Proc("sales.usp_DiscountRule_List",
            new { CompanyId = companyId, Search = search, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
        .Select(r => new DiscountRuleListItem(r.Id, r.Code, r.Name, (DiscountKind)r.Kind, (DiscountLevel)r.Level, (DiscountCalc)r.Calc, r.Value, r.MaxValue,
            r.IsPromotion, r.Priority, DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, (DiscountRuleStatus)r.Status,
            r.TierCount, r.TargetCount)).ToList();

    public async Task<DiscountRuleDto?> GetAsync(int companyId, int id, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_DiscountRule_Get",
            new { CompanyId = companyId, Id = id, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false);
        var r = await grid.ReadSingleOrDefaultAsync<RuleRow>().ConfigureAwait(false);
        if (r is null)
        {
            return null;
        }

        var targets = (await grid.ReadAsync<TargetRow>().ConfigureAwait(false)).Select(t => new DiscountTargetDto(t.TargetKind, t.TargetId, t.IsExcluded, t.TargetName))
            .ToList();
        var tiers = (await grid.ReadAsync<TierRow>().ConfigureAwait(false)).Select(t => new DiscountTier(t.Threshold, t.Value)).ToList();
        var roles = (await grid.ReadAsync<int>().ConfigureAwait(false)).ToList();
        return new DiscountRuleDto(r.Id, r.Code, r.Name, (DiscountKind)r.Kind, (DiscountLevel)r.Level, (DiscountCalc)r.Calc, r.Value, r.IsEditable, r.MaxValue,
            r.TierBasis, r.CurrencyCode, r.IsPromotion, r.ExclusiveGroup, r.Priority, (DiscountPresentation?)r.Presentation, r.DocumentTypes, r.PaymentMethodId,
            r.MinDocumentAmount, r.BuyQty, r.FreeItemVariantId, r.FreeItemVariantCode, r.FreeQty, r.MaxFreeQty, r.FreeGoodsVatTreatment,
            DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, (DiscountRuleStatus)r.Status, r.Notes, r.RowVersion, targets,
            tiers, roles);
    }

    public async Task<DiscountRuleSaved> SaveAsync(int companyId, SaveDiscountRule rule, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var targets = Tvp.Create(("TargetKind", typeof(byte)), ("TargetId", typeof(int)), ("IsExcluded", typeof(bool)));
        foreach (var t in rule.Targets ?? [])
        {
            targets.AddRow(t.TargetKind, t.TargetId, t.IsExcluded);
        }

        var tiers = Tvp.Create(("Threshold", typeof(decimal)), ("Value", typeof(decimal)));
        foreach (var t in rule.Tiers ?? [])
        {
            tiers.AddRow(t.Threshold, t.Value);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, rule.Id, Code = rule.Code.Trim(), Name = rule.Name.Trim(), Kind = (byte)rule.Kind, Level = (byte)rule.Level, Calc = (byte)rule.Calc,
            rule.Value, rule.IsEditable, rule.MaxValue, rule.TierBasis, CurrencyCode = rule.CurrencyCode?.Trim().ToUpperInvariant(), rule.IsPromotion,
            ExclusiveGroup = string.IsNullOrWhiteSpace(rule.ExclusiveGroup) ? null : rule.ExclusiveGroup.Trim(), rule.Priority,
            Presentation = (byte?)rule.Presentation, rule.DocumentTypes, rule.PaymentMethodId, rule.MinDocumentAmount, rule.BuyQty, rule.FreeItemVariantId,
            rule.FreeQty, rule.MaxFreeQty, rule.FreeGoodsVatTreatment, ValidFrom = rule.ValidFrom.ToDateTime(TimeOnly.MinValue),
            ValidTo = rule.ValidTo?.ToDateTime(TimeOnly.MinValue), Notes = string.IsNullOrWhiteSpace(rule.Notes) ? null : rule.Notes.Trim(), rule.RowVersion,
            UserId = userId,
        });
        parameters.Add("Targets", targets.AsTableValuedParameter("sales.DiscountTargetList"));
        parameters.Add("Tiers", tiers.AsTableValuedParameter("sales.DiscountTierList"));
        parameters.Add("Roles", Tvp.Ids((rule.RoleIds ?? []), "core.IdList"));
        return Saved(await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("sales.usp_DiscountRule_Save", parameters, ct)).ConfigureAwait(false));
    }

    public async Task<DiscountRuleSaved> SetStatusAsync(int companyId, int id, DiscountRuleStatus status, byte[] rowVersion, int userId, CancellationToken ct) =>
        Saved(await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("sales.usp_DiscountRule_SetStatus",
            new { CompanyId = companyId, Id = id, Status = (byte)status, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false));

    public async Task<IReadOnlyList<DiscountRoleDto>> RolesAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<DiscountRoleDto>(session.Proc("sales.usp_DiscountRule_Roles", null, ct)).ConfigureAwait(false)).ToList();

    public async Task<PriceSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<PriceSettingsDto>(session.Proc("sales.usp_PriceSettings_Get", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)
        ?? throw SalesNotInitialized.Error();

    public async Task<SalesSaved> SaveSettingsAsync(int companyId, SavePriceSettings settings, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var r = await session.Connection.QuerySingleAsync<SettingsSavedRow>(session.Proc("sales.usp_PriceSettings_Save", new
        {
            CompanyId = companyId, settings.PriceDateBasis, settings.LineDiscountCombination, settings.PromotionsExclusive, settings.DefaultDiscountPresentation,
            settings.MaxTotalDiscountPct, settings.MinMarginPct, settings.BelowMarginAction, settings.BelowCostAction, settings.RequireOverrideReason,
            settings.RebateAccrualEnabled, settings.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SalesSaved(r.Id, r.RowVersion);
    }

    private static DiscountRuleSaved Saved(SavedRow r) =>
        new(r.Id, r.Code, (DiscountRuleStatus)r.Status, DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.RowVersion);

    private sealed record PolicyRow(byte LineDiscountCombination, bool PromotionsExclusive, byte DefaultDiscountPresentation, decimal MaxTotalDiscountPct,
        decimal MinMarginPct, byte BelowMarginAction, byte BelowCostAction, bool AuthorIsAdmin, decimal? AuthorManualCapPct);

    private sealed record LevelRow(byte Level, decimal? MaxManualDiscountPct, decimal? MaxTotalDiscountPct, decimal? MinMarginPct, bool AllowBelowCost);

    private sealed record CandidateRow(int Id, string Code, string Name, byte Kind, byte Level, byte Calc, decimal? Value, bool IsEditable, decimal? MaxValue,
        byte? TierBasis, bool IsPromotion, string? ExclusiveGroup, short Priority, byte? Presentation, decimal? MinDocumentAmount, decimal? BuyQty,
        int? FreeItemVariantId, decimal? FreeQty, decimal? MaxFreeQty, bool UserCanAdd);

    private sealed record RuleTierRow(int DiscountRuleId, decimal Threshold, decimal Value);

    private sealed record RuleLineRow(int DiscountRuleId, int LineKey);

    private sealed record ListRow(int Id, string Code, string Name, byte Kind, byte Level, byte Calc, decimal? Value, decimal? MaxValue, bool IsPromotion,
        short Priority, DateTime ValidFrom, DateTime? ValidTo, byte Status, int TierCount, int TargetCount);

    private sealed record RuleRow(int Id, string Code, string Name, byte Kind, byte Level, byte Calc, decimal? Value, bool IsEditable, decimal? MaxValue,
        byte? TierBasis, string? CurrencyCode, bool IsPromotion, string? ExclusiveGroup, short Priority, byte? Presentation, byte DocumentTypes,
        int? PaymentMethodId, decimal? MinDocumentAmount, decimal? BuyQty, int? FreeItemVariantId, string? FreeItemVariantCode, decimal? FreeQty,
        decimal? MaxFreeQty, byte? FreeGoodsVatTreatment, DateTime ValidFrom, DateTime? ValidTo, byte Status, string? Notes, byte[] RowVersion);

    private sealed record TargetRow(byte TargetKind, int TargetId, bool IsExcluded, string? TargetName);

    private sealed record TierRow(decimal Threshold, decimal Value);

    private sealed record SavedRow(int Id, string Code, byte Status, DateTime ValidFrom, DateTime? ValidTo, byte[] RowVersion);

    private sealed record SettingsSavedRow(int Id, byte[] RowVersion);
}

/// <summary>
/// Discounturile aplicate si exceptiile de pret ale comenzii si ofertei prin sales.usp_DocumentPricing_*, sales.usp_SalesOrder_PriceJustify si
/// sales.usp_Quote_PriceJustify (V2 3.7–3.9).
/// </summary>
public sealed class DocumentPricingStore(IDbSession session) : IDocumentPricingStore
{
    public async Task<byte[]> WriteAsync(int companyId, SalesDocumentType documentType, long documentId, DocumentPricingWrite pricing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pricing);
        var discounts = Tvp.Create(("LineNo", typeof(short)), ("DiscountRuleId", typeof(int)), ("Code", typeof(string)), ("IsManual", typeof(bool)),
            ("Level", typeof(byte)), ("Calc", typeof(byte)), ("Sequence", typeof(short)), ("Pct", typeof(decimal)),
            ("AmountPerUnit", typeof(decimal)), ("Amount", typeof(decimal)), ("IsPromotion", typeof(bool)), ("BonusQtyBase", typeof(decimal)),
            ("BonusVariantId", typeof(int)));
        foreach (var d in pricing.Discounts)
        {
            discounts.AddRow(d.LineNo, d.DiscountRuleId, d.Code, d.IsManual, (byte)d.Level, (byte)d.Calc,
                d.Sequence, d.Pct, d.AmountPerUnit, d.Amount, d.IsPromotion, d.BonusQtyBase, d.BonusVariantId);
        }

        var exceptions = Tvp.Create(("LineNo", typeof(short)), ("Kind", typeof(byte)), ("Value", typeof(decimal)), ("Limit", typeof(decimal)),
            ("RequiredLevel", typeof(byte)));
        foreach (var e in pricing.Exceptions)
        {
            exceptions.AddRow(e.LineNo, (byte)e.Kind, e.Value, e.Limit, e.RequiredLevel);
        }

        var lines = Tvp.Create(("LineNo", typeof(short)), ("RuleDiscountPct", typeof(decimal)), ("UnitCostRon", typeof(decimal)),
            ("MarginPct", typeof(decimal)));
        foreach (var l in pricing.Lines)
        {
            lines.AddRow(l.LineNo, l.RuleDiscountPct, l.UnitCostRon, l.MarginPct);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, DocumentType = (byte)documentType, DocumentId = documentId, pricing.RequiredLevel,
        });
        parameters.Add("Discounts", discounts.AsTableValuedParameter("sales.AppliedDiscountList"));
        parameters.Add("Exceptions", exceptions.AsTableValuedParameter("sales.PriceExceptionList"));
        parameters.Add("Lines", lines.AsTableValuedParameter("sales.PricedLineList"));
        return await session.Connection.QuerySingleAsync<byte[]>(session.Proc("sales.usp_DocumentPricing_Write", parameters, ct)).ConfigureAwait(false);
    }

    public async Task<OrderPricingDto?> GetAsync(int companyId, SalesDocumentType documentType, long documentId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_DocumentPricing_Get",
            new { CompanyId = companyId, DocumentType = (byte)documentType, DocumentId = documentId }, ct)).ConfigureAwait(false);
        var state = await grid.ReadSingleOrDefaultAsync<DocumentPricingState>().ConfigureAwait(false);
        if (state is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<DocumentPricedLineDto>().ConfigureAwait(false)).ToList();
        var discounts = (await grid.ReadAsync<DiscountRow>().ConfigureAwait(false)).Select(d => new DocumentDiscountDto(d.LineNo, d.DiscountRuleId, d.Code, d.RuleName,
            d.IsManual, (DiscountLevel)d.Level, (DiscountCalc)d.Calc, d.Sequence, d.Pct, d.AmountPerUnit, d.Amount, d.IsPromotion, d.BonusQtyBase, d.BonusVariantId,
            d.BonusVariantCode)).ToList();
        var exceptions = (await grid.ReadAsync<ExceptionRow>().ConfigureAwait(false))
            .Select(e => new DocumentPriceExceptionDto(e.LineNo, (PriceExceptionKind)e.Kind, e.Value, e.Limit, e.RequiredLevel)).ToList();
        return new OrderPricingDto(state, lines, discounts, exceptions, false);
    }

    public async Task<SalesDocumentSaved> JustifyAsync(int companyId, SalesDocumentType documentType, long id, int? reasonId, string? note, byte[] rowVersion,
        int userId, CancellationToken ct)
    {
        if (documentType is SalesDocumentType.SalesProforma or SalesDocumentType.SalesInvoice)
        {
            var d = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("sales.usp_DraftDocument_PriceJustify", new
            {
                CompanyId = companyId, DocumentType = (byte)documentType, Id = id, ReasonId = reasonId, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                RowVersion = rowVersion, UserId = userId,
            }, ct)).ConfigureAwait(false);
            return new SalesDocumentSaved(d.Id, d.RowVersion, []);
        }

        var procedure = documentType == SalesDocumentType.SalesQuote ? "sales.usp_Quote_PriceJustify" : "sales.usp_SalesOrder_PriceJustify";
        var r = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc(procedure, new
        {
            CompanyId = companyId, Id = id, ReasonId = reasonId, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RowVersion = rowVersion,
            UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SalesDocumentSaved(r.Id, r.RowVersion, []);
    }

    private sealed record DiscountRow(short? LineNo, int? DiscountRuleId, string Code, string? RuleName, bool IsManual, byte Level, byte Calc, short Sequence,
        decimal Pct, decimal AmountPerUnit, decimal Amount, bool IsPromotion, decimal? BonusQtyBase, int? BonusVariantId, string? BonusVariantCode);

    private sealed record ExceptionRow(short? LineNo, byte Kind, decimal Value, decimal Limit, byte RequiredLevel);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}
