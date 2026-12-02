using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Catalog;

/// <summary>Catalogul furnizorului, regulile pe denumire, maparea UM si datele potrivirii prin purch.usp_Supplier* (A1 3.5, 4.3).</summary>
public sealed class SupplierCatalogStore(IDbSession session) : ISupplierCatalogStore
{
    public async Task<IReadOnlyList<SupplierItemRow>> ListItemsAsync(int companyId, int? partnerId, int? itemVariantId, bool includeInactive, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ItemRow>(Command("purch.usp_SupplierItem_List",
            new { CompanyId = companyId, PartnerId = partnerId, ItemVariantId = itemVariantId, IncludeInactive = includeInactive }, ct)).ConfigureAwait(false))
        .Select(r => new SupplierItemRow(r.Id, r.CompanyId, r.PartnerId, r.PartnerName, r.ItemVariantId, r.VariantCode, r.VariantName, r.SupplierCode,
            r.SupplierName, r.Gtin, r.PurchaseUomId, r.PurchaseUomCode, r.MinOrderQty, r.OrderMultiple, r.LeadTimeDays, r.IsPreferred,
            r.CountryOfOriginCode, r.LastPrice, r.LastPriceCurrency, r.LastPurchaseDate is { } d ? DateOnly.FromDateTime(d) : null, r.Source, r.IsActive,
            r.VariantIsActive, r.RowVersion))
        .ToList();

    public Task<PurchasingSaved> SaveItemAsync(int companyId, SaveSupplierItem i, string? supplierNameSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(Command("purch.usp_SupplierItem_Save", new
        {
            i.Id, CompanyId = companyId, i.AllCompanies, i.PartnerId, i.ItemVariantId, i.SupplierCode, i.SupplierName, SupplierNameSearch = supplierNameSearch,
            i.Gtin, i.PurchaseUomId, i.MinOrderQty, i.OrderMultiple, i.LeadTimeDays, i.IsPreferred, i.CountryOfOriginCode, i.Source, i.IsActive,
            i.RowVersion, ActorId = userId,
        }, ct));

    public Task<SupplierItemEvent> SetItemActiveAsync(int companyId, int id, bool isActive, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SupplierItemEvent>(Command("purch.usp_SupplierItem_SetActive",
            new { CompanyId = companyId, Id = id, IsActive = isActive, ActorId = userId }, ct));

    public Task<int> DeactivateForPartnerAsync(int partnerId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("purch.usp_SupplierItem_DeactivateForPartner", new { PartnerId = partnerId, ActorId = userId }, ct));

    public async Task<IReadOnlyList<MatchRuleDto>> ListRulesAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<MatchRuleDto>(Command("purch.usp_SupplierItemMatchRule_List",
            new { CompanyId = companyId, PartnerId = partnerId }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveRuleAsync(int companyId, SaveMatchRule r, string patternSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(Command("purch.usp_SupplierItemMatchRule_Save", new
        {
            r.Id, CompanyId = companyId, r.PartnerId, r.Pattern, PatternSearch = patternSearch, r.ItemVariantId, r.Priority, r.CostCenterId, r.ProjectId,
            r.IsActive, r.RowVersion, ActorId = userId,
        }, ct));

    public Task DeleteRuleAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierItemMatchRule_Delete", new { CompanyId = companyId, Id = id }, ct));

    public async Task<IReadOnlyList<UomMapDto>> ListUomMapsAsync(int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<UomMapDto>(Command("purch.usp_SupplierUomMap_List", new { PartnerId = partnerId }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveUomMapAsync(SaveUomMap m, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(Command("purch.usp_SupplierUomMap_Save",
            new { m.Id, m.PartnerId, m.SupplierUomCode, m.ItemVariantId, m.UomId, m.RowVersion, ActorId = userId }, ct));

    public Task DeleteUomMapAsync(int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierUomMap_Delete", new { Id = id }, ct));

    public async Task<SupplierMatchData> LoadMatchDataAsync(int companyId, int partnerId, IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierMatch_Load",
            new { CompanyId = companyId, PartnerId = partnerId, Codes = JsonSerializer.Serialize(codes) }, ct)).ConfigureAwait(false);
        var catalog = (await sets.ReadAsync<CatalogRow>().ConfigureAwait(false)).ToList();
        var rules = (await sets.ReadAsync<MatchRuleRow>().ConfigureAwait(false)).ToList();
        var maps = (await sets.ReadAsync<UomMapRow>().ConfigureAwait(false)).ToList();
        var uoms = (await sets.ReadAsync<UomCodeRow>().ConfigureAwait(false)).ToList();
        var variantCodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        var barcodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        return new SupplierMatchData(catalog, rules, maps, uoms, variantCodes, barcodes);
    }

    public Task LearnAsync(int companyId, int partnerId, string? sellerCode, string? supplierName, string? supplierNameSearch, string? gtin, int itemVariantId,
        int uomId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierItem_Learn", new
        {
            CompanyId = companyId, PartnerId = partnerId, SellerCode = sellerCode, SupplierName = supplierName, SupplierNameSearch = supplierNameSearch,
            Gtin = gtin, ItemVariantId = itemVariantId, UomId = uomId, ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<SupplierItemDto>> ListForVariantAsync(int companyId, int itemVariantId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ForVariantRow>(Command("purch.usp_SupplierItem_ListForVariant",
            new { CompanyId = companyId, ItemVariantId = itemVariantId }, ct)).ConfigureAwait(false))
        .Select(r => new SupplierItemDto(r.Id, r.CompanyId, r.PartnerId, r.ItemVariantId, r.SupplierCode, r.SupplierName, r.Gtin, r.PurchaseUomId,
            r.MinOrderQty, r.OrderMultiple, r.LeadTimeDays, r.IsPreferred, r.LastPrice, r.LastPriceCurrency,
            r.LastPurchaseDate is { } d ? DateOnly.FromDateTime(d) : null))
        .ToList();

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ItemRow(int Id, int? CompanyId, int PartnerId, string PartnerName, int ItemVariantId, string VariantCode, string VariantName,
        string? SupplierCode, string? SupplierName, string? Gtin, int PurchaseUomId, string PurchaseUomCode, decimal? MinOrderQty, decimal? OrderMultiple,
        short? LeadTimeDays, bool IsPreferred, string? CountryOfOriginCode, decimal? LastPrice, string? LastPriceCurrency, DateTime? LastPurchaseDate,
        byte Source, bool IsActive, bool VariantIsActive, byte[] RowVersion);

    private sealed record ForVariantRow(int Id, int? CompanyId, int PartnerId, int ItemVariantId, string? SupplierCode, string? SupplierName, string? Gtin,
        int PurchaseUomId, decimal? MinOrderQty, decimal? OrderMultiple, short? LeadTimeDays, bool IsPreferred, decimal? LastPrice, string? LastPriceCurrency,
        DateTime? LastPurchaseDate);
}
