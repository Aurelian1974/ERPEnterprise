using Erp.Core.Contracts;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Catalog;

/// <summary>Un rand de catalog cu numele furnizorului si ale variantei, pentru liste (A1 3.5).</summary>
public sealed record SupplierItemRow(int Id, int? CompanyId, int PartnerId, string PartnerName, int ItemVariantId, string VariantCode, string VariantName,
    string? SupplierCode, string? SupplierName, string? Gtin, int PurchaseUomId, string PurchaseUomCode, decimal? MinOrderQty, decimal? OrderMultiple,
    short? LeadTimeDays, bool IsPreferred, string? CountryOfOriginCode, decimal? LastPrice, string? LastPriceCurrency, DateOnly? LastPurchaseDate,
    byte Source, bool IsActive, bool VariantIsActive, byte[] RowVersion);

public sealed record MatchRuleDto(int Id, int PartnerId, string Pattern, int ItemVariantId, string VariantCode, string VariantName, int Priority,
    int? CostCenterId, int? ProjectId, bool IsActive, byte[] RowVersion);

public sealed record UomMapDto(int Id, int PartnerId, string SupplierUomCode, int? ItemVariantId, string? VariantCode, int UomId, string UomCode, byte[] RowVersion);

/// <summary>Datele unui rand de catalog care intra in evenimentul CatalogFurnizorModificat.</summary>
public sealed record SupplierItemEvent(int PartnerId, int ItemVariantId, string? SupplierCode, int PurchaseUomId, bool IsPreferred, bool IsActive);

public interface ISupplierCatalogStore
{
    Task<IReadOnlyList<SupplierItemRow>> ListItemsAsync(int companyId, int? partnerId, int? itemVariantId, bool includeInactive, CancellationToken ct);

    Task<PurchasingSaved> SaveItemAsync(int companyId, SaveSupplierItem item, string? supplierNameSearch, int userId, CancellationToken ct);

    Task<SupplierItemEvent> SetItemActiveAsync(int companyId, int id, bool isActive, int userId, CancellationToken ct);

    /// <summary>Dezactiveaza randurile active ale partenerului care nu mai e furnizor activ; intoarce cate au fost.</summary>
    Task<int> DeactivateForPartnerAsync(int partnerId, int userId, CancellationToken ct);

    Task<IReadOnlyList<MatchRuleDto>> ListRulesAsync(int companyId, int partnerId, CancellationToken ct);

    Task<PurchasingSaved> SaveRuleAsync(int companyId, SaveMatchRule rule, string patternSearch, int userId, CancellationToken ct);

    Task DeleteRuleAsync(int companyId, int id, CancellationToken ct);

    Task<IReadOnlyList<UomMapDto>> ListUomMapsAsync(int partnerId, CancellationToken ct);

    Task<PurchasingSaved> SaveUomMapAsync(SaveUomMap map, int userId, CancellationToken ct);

    Task DeleteUomMapAsync(int id, CancellationToken ct);

    /// <summary>Datele de potrivire ale furnizorului, pentru codurile din liniile date (codurile cumparatorului si GTIN-urile).</summary>
    Task<SupplierMatchData> LoadMatchDataAsync(int companyId, int partnerId, IReadOnlyCollection<string> codes, CancellationToken ct);

    Task LearnAsync(int companyId, int partnerId, string? sellerCode, string? supplierName, string? supplierNameSearch, string? gtin, int itemVariantId,
        int uomId, int userId, CancellationToken ct);

    Task<IReadOnlyList<SupplierItemDto>> ListForVariantAsync(int companyId, int itemVariantId, CancellationToken ct);
}

/// <summary>Randurile de catalog ale unui furnizor sau ale unei variante, in firma curenta (si cele valabile in toate firmele).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetSupplierItems(int? PartnerId = null, int? ItemVariantId = null, bool IncludeInactive = false) : IQuery<IReadOnlyList<SupplierItemRow>>;

/// <summary>
/// Salveaza (Id gol = nou) un rand de catalog. AllCompanies = valabil in toate firmele grupului. Acelasi cod activ in acelasi UM la doua variante: 53001;
/// al doilea preferat pe varianta: 53003; UM in afara setului articolului: 53005.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierItem.Save")]
public sealed record SaveSupplierItem(int? Id, int PartnerId, int ItemVariantId, bool AllCompanies, string? SupplierCode, string? SupplierName, string? Gtin,
    int PurchaseUomId, decimal? MinOrderQty, decimal? OrderMultiple, short? LeadTimeDays, bool IsPreferred, string? CountryOfOriginCode, byte Source,
    bool IsActive, byte[]? RowVersion) : ICommand<PurchasingSaved>;

/// <summary>Dezactiveaza sau reactiveaza un rand (un rand folosit nu se sterge). Reactivarea reverifica unicitatea codului (53001).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierItem.SetActive")]
public sealed record SetSupplierItemActive(int Id, bool IsActive) : ICommand<bool>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetMatchRules(int PartnerId) : IQuery<IReadOnlyList<MatchRuleDto>>;

/// <summary>Salveaza o regula de potrivire pe denumire; tiparul are * pentru orice text (53007 pentru tipar gol sau fara text fix).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierItemMatchRule.Save")]
public sealed record SaveMatchRule(int? Id, int PartnerId, string Pattern, int ItemVariantId, int Priority, int? CostCenterId, int? ProjectId, bool IsActive,
    byte[]? RowVersion) : ICommand<PurchasingSaved>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierItemMatchRule.Delete")]
public sealed record DeleteMatchRule(int Id) : ICommand<bool>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetUomMaps(int PartnerId) : IQuery<IReadOnlyList<UomMapDto>>;

/// <summary>Salveaza maparea UM-ului furnizorului (Id gol = nou); ItemVariantId gol = pentru toate variantele furnizorului.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierUomMap.Save")]
public sealed record SaveUomMap(int? Id, int PartnerId, string SupplierUomCode, int? ItemVariantId, int UomId, byte[]? RowVersion) : ICommand<PurchasingSaved>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierUomMap.Delete")]
public sealed record DeleteUomMap(int Id) : ICommand<bool>;

/// <summary>Potrivirea liniilor primite pentru un furnizor, pentru ecranele care arata pasul gasit (fara a scrie nimic).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record MatchSupplierLines(int PartnerId, IReadOnlyList<IncomingLine> Lines) : IQuery<IReadOnlyList<MatchResult>>;

internal sealed class SaveSupplierItemValidator : AbstractValidator<SaveSupplierItem>
{
    public SaveSupplierItemValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
        RuleFor(x => x.PurchaseUomId).GreaterThan(0).WithMessage("Alegeți unitatea de măsură de achiziție.");
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.SupplierCode) || !string.IsNullOrWhiteSpace(x.SupplierName) || !string.IsNullOrWhiteSpace(x.Gtin))
            .WithMessage("Completați codul, denumirea sau GTIN-ul de la furnizor.").OverridePropertyName("SupplierCode");
        RuleFor(x => x.SupplierCode).MaximumLength(60).WithMessage("Codul furnizorului are cel mult 60 de caractere.");
        RuleFor(x => x.SupplierName).MaximumLength(300).WithMessage("Denumirea de la furnizor are cel mult 300 de caractere.");
        RuleFor(x => x.Gtin).Matches("^[0-9]{8,14}$").When(x => !string.IsNullOrWhiteSpace(x.Gtin)).WithMessage("GTIN-ul are între 8 și 14 cifre.");
        RuleFor(x => x.MinOrderQty).GreaterThan(0m).When(x => x.MinOrderQty is not null).WithMessage("Cantitatea minimă trebuie să fie pozitivă.");
        RuleFor(x => x.OrderMultiple).GreaterThan(0m).When(x => x.OrderMultiple is not null).WithMessage("Multiplul de comandă trebuie să fie pozitiv.");
        RuleFor(x => x.LeadTimeDays).InclusiveBetween((short)0, (short)730).When(x => x.LeadTimeDays is not null)
            .WithMessage("Termenul de livrare este între 0 și 730 de zile.");
        RuleFor(x => x.CountryOfOriginCode).Length(2).When(x => !string.IsNullOrEmpty(x.CountryOfOriginCode)).WithMessage("Țara de origine are 2 litere.");
        RuleFor(x => x.Source).InclusiveBetween((byte)1, (byte)3).WithMessage("Sursa rândului nu este validă.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveMatchRuleValidator : AbstractValidator<SaveMatchRule>
{
    public SaveMatchRuleValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
        RuleFor(x => x.Pattern).NotEmpty().MaximumLength(300).WithMessage("Tiparul este obligatoriu (cel mult 300 de caractere).");
        RuleFor(x => x.Pattern).Must(p => SupplierMatcher.Normalize(p).Any(c => c != '*')).When(x => !string.IsNullOrWhiteSpace(x.Pattern))
            .WithMessage("Tiparul trebuie să conțină și text, nu doar *.");
        RuleFor(x => x.Priority).InclusiveBetween(0, 100000).WithMessage("Prioritatea este între 0 și 100000.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveUomMapValidator : AbstractValidator<SaveUomMap>
{
    public SaveUomMapValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.SupplierUomCode).NotEmpty().MaximumLength(20).WithMessage("Codul UM de la furnizor este obligatoriu (cel mult 20 de caractere).");
        RuleFor(x => x.UomId).GreaterThan(0).WithMessage("Alegeți unitatea de măsură.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetSupplierItemsHandler(ISupplierCatalogStore store, ICurrentContext context) : IQueryHandler<GetSupplierItems, IReadOnlyList<SupplierItemRow>>
{
    public Task<IReadOnlyList<SupplierItemRow>> Handle(GetSupplierItems request, CancellationToken cancellationToken) =>
        store.ListItemsAsync(context.CompanyId, request.PartnerId, request.ItemVariantId, request.IncludeInactive, cancellationToken);
}

internal sealed class SaveSupplierItemHandler(ISupplierCatalogStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox) : ICommandHandler<SaveSupplierItem, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveSupplierItem request, CancellationToken cancellationToken)
    {
        var search = SupplierMatcher.Normalize(request.SupplierName);
        var saved = await store.SaveItemAsync(context.CompanyId, request, search.Length == 0 ? null : search, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierItem", saved.Id, request with { RowVersion = null });
        await outbox.EnqueueAsync(new CatalogFurnizorModificat(request.PartnerId, request.ItemVariantId, request.SupplierCode, request.PurchaseUomId,
            request.IsPreferred, request.IsActive) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class SetSupplierItemActiveHandler(ISupplierCatalogStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox) : ICommandHandler<SetSupplierItemActive, bool>
{
    public async Task<bool> Handle(SetSupplierItemActive request, CancellationToken cancellationToken)
    {
        var item = await store.SetItemActiveAsync(context.CompanyId, request.Id, request.IsActive, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierItem", request.Id, new { request.IsActive });
        await outbox.EnqueueAsync(new CatalogFurnizorModificat(item.PartnerId, item.ItemVariantId, item.SupplierCode, item.PurchaseUomId, item.IsPreferred,
            item.IsActive) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class GetMatchRulesHandler(ISupplierCatalogStore store, ICurrentContext context) : IQueryHandler<GetMatchRules, IReadOnlyList<MatchRuleDto>>
{
    public Task<IReadOnlyList<MatchRuleDto>> Handle(GetMatchRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class SaveMatchRuleHandler(ISupplierCatalogStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveMatchRule, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveMatchRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveRuleAsync(context.CompanyId, request, SupplierMatcher.Normalize(request.Pattern), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Purch.SupplierItemMatchRule", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class DeleteMatchRuleHandler(ISupplierCatalogStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeleteMatchRule, bool>
{
    public async Task<bool> Handle(DeleteMatchRule request, CancellationToken cancellationToken)
    {
        await store.DeleteRuleAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierItemMatchRule", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class GetUomMapsHandler(ISupplierCatalogStore store) : IQueryHandler<GetUomMaps, IReadOnlyList<UomMapDto>>
{
    public Task<IReadOnlyList<UomMapDto>> Handle(GetUomMaps request, CancellationToken cancellationToken) => store.ListUomMapsAsync(request.PartnerId, cancellationToken);
}

internal sealed class SaveUomMapHandler(ISupplierCatalogStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveUomMap, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveUomMap request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveUomMapAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierUomMap", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class DeleteUomMapHandler(ISupplierCatalogStore store, IAuditScope audit) : ICommandHandler<DeleteUomMap, bool>
{
    public async Task<bool> Handle(DeleteUomMap request, CancellationToken cancellationToken)
    {
        await store.DeleteUomMapAsync(request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierUomMap", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class MatchSupplierLinesHandler(ISupplierCatalog catalog, ICurrentContext context) : IQueryHandler<MatchSupplierLines, IReadOnlyList<MatchResult>>
{
    public Task<IReadOnlyList<MatchResult>> Handle(MatchSupplierLines request, CancellationToken cancellationToken) =>
        catalog.MatchAsync(context.CompanyId, request.PartnerId, request.Lines, cancellationToken);
}

/// <summary>Implementarea ISupplierCatalog: datele vin dintr-o singura cursa spre baza, potrivirea e logica pura (SupplierMatcher).</summary>
public sealed class SupplierCatalogService(ISupplierCatalogStore catalogStore, ISupplierTermsStore termsStore, Suppliers.SupplierBlockGuard blocks, ICurrentContext context,
    IOutbox outbox) : ISupplierCatalog
{
    public async Task<SupplierTermsDto> GetTermsAsync(int companyId, int partnerId, CancellationToken ct)
    {
        var t = await termsStore.GetAsync(companyId, partnerId, ct).ConfigureAwait(false);
        var isBlocked = t.IsBlocked || (await blocks.BlockedAsync([partnerId], ct).ConfigureAwait(false)).Count > 0;
        return new SupplierTermsDto(companyId, partnerId, t.CurrencyCode, t.PaymentTermDays, t.PaymentMethodId, t.LeadTimeDays, t.MinOrderAmount, t.Incoterm,
            t.DefaultWarehouseId, t.BuyerUserId, t.RequiresOrder, t.ReceiptTolerancePct, isBlocked);
    }

    public Task<IReadOnlyList<SupplierItemDto>> ListForVariantAsync(int companyId, int itemVariantId, CancellationToken ct) =>
        catalogStore.ListForVariantAsync(companyId, itemVariantId, ct);

    public async Task<IReadOnlyList<MatchResult>> MatchAsync(int companyId, int partnerId, IReadOnlyList<IncomingLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var codes = lines.SelectMany(l => new[] { l.BuyerCode, l.Gtin }).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Trim())
            .Distinct(StringComparer.Ordinal).ToList();
        var data = await catalogStore.LoadMatchDataAsync(companyId, partnerId, codes, ct).ConfigureAwait(false);
        return lines.Select(l => SupplierMatcher.Match(l, data)).ToList();
    }

    public async Task LearnAsync(int companyId, int partnerId, IncomingLine line, int itemVariantId, int uomId, CancellationToken ct)
    {
        var name = SupplierMatcher.Normalize(line.Name);
        await catalogStore.LearnAsync(companyId, partnerId, string.IsNullOrWhiteSpace(line.SellerCode) ? null : line.SellerCode.Trim(),
            string.IsNullOrWhiteSpace(line.Name) ? null : line.Name.Trim(), name.Length == 0 ? null : name,
            string.IsNullOrWhiteSpace(line.Gtin) ? null : line.Gtin.Trim(), itemVariantId, uomId, context.UserId == 0 ? 1 : context.UserId, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new CatalogFurnizorModificat(partnerId, itemVariantId, string.IsNullOrWhiteSpace(line.SellerCode) ? null : line.SellerCode.Trim(),
            uomId, false, true) { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
    }
}
