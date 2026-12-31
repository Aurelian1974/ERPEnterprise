using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Catalog;

/// <summary>Catalogul furnizorului, regulile pe denumire, maparea UM si datele potrivirii prin purch.usp_Supplier* (A1 3.5, 4.3).</summary>
public sealed class SupplierCatalogStore(IDbSession session) : ISupplierCatalogStore
{
    public async Task<IReadOnlyList<SupplierItemRow>> ListItemsAsync(int companyId, int? partnerId, int? itemVariantId, bool includeInactive, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SupplierItemRow>(session.Proc("purch.usp_SupplierItem_List",
            new { CompanyId = companyId, PartnerId = partnerId, ItemVariantId = itemVariantId, IncludeInactive = includeInactive }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveItemAsync(int companyId, SaveSupplierItem i, string? supplierNameSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(session.Proc("purch.usp_SupplierItem_Save", new
        {
            i.Id, CompanyId = companyId, i.AllCompanies, i.PartnerId, i.ItemVariantId, i.SupplierCode, i.SupplierName, SupplierNameSearch = supplierNameSearch,
            i.Gtin, i.PurchaseUomId, i.MinOrderQty, i.OrderMultiple, i.LeadTimeDays, i.IsPreferred, i.CountryOfOriginCode, i.Source, i.IsActive,
            i.RowVersion, ActorId = userId,
        }, ct));

    public Task<SupplierItemEvent> SetItemActiveAsync(int companyId, int id, bool isActive, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SupplierItemEvent>(session.Proc("purch.usp_SupplierItem_SetActive",
            new { CompanyId = companyId, Id = id, IsActive = isActive, ActorId = userId }, ct));

    public Task<int> DeactivateForPartnerAsync(int partnerId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("purch.usp_SupplierItem_DeactivateForPartner", new { PartnerId = partnerId, ActorId = userId }, ct));

    public async Task<IReadOnlyList<MatchRuleDto>> ListRulesAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<MatchRuleDto>(session.Proc("purch.usp_SupplierItemMatchRule_List",
            new { CompanyId = companyId, PartnerId = partnerId }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<CostTargetDto>> ListCostTargetsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<CostTargetDto>(session.Proc("purch.usp_CostTarget_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveRuleAsync(int companyId, SaveMatchRule r, string patternSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(session.Proc("purch.usp_SupplierItemMatchRule_Save", new
        {
            r.Id, CompanyId = companyId, r.PartnerId, r.Pattern, PatternSearch = patternSearch, r.ItemVariantId, r.Priority, r.CostCenterId, r.ProjectId,
            r.IsActive, r.RowVersion, ActorId = userId,
        }, ct));

    public Task DeleteRuleAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierItemMatchRule_Delete", new { CompanyId = companyId, Id = id }, ct));

    public async Task<IReadOnlyList<UomMapDto>> ListUomMapsAsync(int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<UomMapDto>(session.Proc("purch.usp_SupplierUomMap_List", new { PartnerId = partnerId }, ct)).ConfigureAwait(false)).ToList();

    public Task<PurchasingSaved> SaveUomMapAsync(SaveUomMap m, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(session.Proc("purch.usp_SupplierUomMap_Save",
            new { m.Id, m.PartnerId, m.SupplierUomCode, m.ItemVariantId, m.UomId, m.RowVersion, ActorId = userId }, ct));

    public Task DeleteUomMapAsync(int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierUomMap_Delete", new { Id = id }, ct));

    public async Task<SupplierMatchData> LoadMatchDataAsync(int companyId, int partnerId, IReadOnlyCollection<string> codes, IReadOnlyCollection<string> names,
        CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_SupplierMatch_Load",
            new { CompanyId = companyId, PartnerId = partnerId, Codes = JsonSerializer.Serialize(codes), Names = JsonSerializer.Serialize(names) }, ct)).ConfigureAwait(false);
        var catalog = (await sets.ReadAsync<CatalogRow>().ConfigureAwait(false)).ToList();
        var rules = (await sets.ReadAsync<MatchRuleRow>().ConfigureAwait(false)).ToList();
        var maps = (await sets.ReadAsync<UomMapRow>().ConfigureAwait(false)).ToList();
        var uoms = (await sets.ReadAsync<UomCodeRow>().ConfigureAwait(false)).ToList();
        var variantCodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        var barcodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        var otherNames = (await sets.ReadAsync<OtherSupplierNameRow>().ConfigureAwait(false)).ToList();
        var defaultVariant = await sets.ReadSingleOrDefaultAsync<int?>().ConfigureAwait(false);
        var catalogUnits = (await sets.ReadAsync<CatalogUnitRow>().ConfigureAwait(false)).ToList();
        return new SupplierMatchData(catalog, rules, maps, uoms, variantCodes, barcodes, otherNames, defaultVariant, catalogUnits);
    }

    public async Task<IReadOnlyList<SupplierItemEvent>> LearnAsync(int companyId, int partnerId, int itemVariantId, int uomId, IReadOnlyList<LearnedLine> lines, int userId,
        CancellationToken ct)
    {
        var table = Tvp.Create(("LineNumber", typeof(int)), ("SellerCode", typeof(string)), ("SupplierName", typeof(string)), ("SupplierNameSearch", typeof(string)),
            ("Gtin", typeof(string)), ("SupplierUomCode", typeof(string)));
        for (var i = 0; i < lines.Count; i++)
        {
            table.AddRow(i + 1, lines[i].SellerCode, lines[i].SupplierName, lines[i].SupplierNameSearch, lines[i].Gtin, lines[i].SupplierUomCode);
        }

        return (await session.Connection.QueryAsync<SupplierItemEvent>(session.Proc("purch.usp_SupplierItem_Learn", new
        {
            CompanyId = companyId, PartnerId = partnerId, ItemVariantId = itemVariantId, UomId = uomId, Lines = table.AsTableValuedParameter("purch.SupplierItemLearnList"),
            ActorId = userId,
        }, ct)).ConfigureAwait(false)).ToList();
    }

    public async Task<IReadOnlyList<SupplierItemDto>> ListForVariantAsync(int companyId, int itemVariantId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SupplierItemDto>(session.Proc("purch.usp_SupplierItem_ListForVariant",
            new { CompanyId = companyId, ItemVariantId = itemVariantId }, ct)).ConfigureAwait(false)).ToList();
}
