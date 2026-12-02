using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Prices;

namespace Erp.Purchasing.Infrastructure.Prices;

/// <summary>Listele de preturi ale furnizorilor, datele propunerii de pret si rezolvarea codurilor de import prin purch.usp_SupplierPrice* (A1 3.6, 4.4).</summary>
public sealed class SupplierPriceStore(IDbSession session) : ISupplierPriceStore
{
    public async Task<IReadOnlyList<PriceListRow>> ListAsync(int companyId, int? partnerId, byte? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HeaderRow>(Command("purch.usp_SupplierPriceList_List",
            new { CompanyId = companyId, PartnerId = partnerId, Status = status }, ct)).ConfigureAwait(false)).Select(r => r.ToRow())];

    public async Task<PriceListDetail?> GetAsync(int companyId, int id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierPriceList_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var header = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (header is null)
        {
            return null;
        }

        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new PriceListLineDto(l.Id, l.ItemVariantId, l.VariantCode, l.VariantName,
            l.UomId, l.UomCode, l.MinQty, l.UnitPrice, l.DiscountPct, Date(l.ValidFrom), Date(l.ValidTo))).ToList();
        return new PriceListDetail(header.ToRow(), lines);
    }

    public Task<PurchasingSaved> SaveAsync(int companyId, SaveSupplierPriceList l, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(Command("purch.usp_SupplierPriceList_Save", new
        {
            l.Id, CompanyId = companyId, l.PartnerId, l.Code, l.Name, l.CurrencyCode, l.PricesIncludeVat, ValidFrom = l.ValidFrom.ToDateTime(TimeOnly.MinValue),
            ValidTo = l.ValidTo?.ToDateTime(TimeOnly.MinValue), l.SourceQuotationId, l.Notes, Lines = JsonSerializer.Serialize(l.Lines), l.RowVersion, ActorId = userId,
        }, ct));

    public async Task<PriceListChange> ActivateAsync(int companyId, int id, int userId, CancellationToken ct) =>
        (await session.Connection.QuerySingleAsync<ChangeRow>(Command("purch.usp_SupplierPriceList_Activate",
            new { CompanyId = companyId, Id = id, ActorId = userId }, ct)).ConfigureAwait(false)).ToChange();

    public async Task<PriceListChange> CloseAsync(int companyId, int id, DateOnly closedOn, int userId, CancellationToken ct) =>
        (await session.Connection.QuerySingleAsync<ChangeRow>(Command("purch.usp_SupplierPriceList_Close",
            new { CompanyId = companyId, Id = id, ClosedOn = closedOn.ToDateTime(TimeOnly.MinValue), ActorId = userId }, ct)).ConfigureAwait(false)).ToChange();

    public Task DeleteAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierPriceList_Delete", new { CompanyId = companyId, Id = id }, ct));

    public Task<int> DeactivateForPartnerAsync(int partnerId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("purch.usp_SupplierPriceList_DeactivateForPartner", new { PartnerId = partnerId, ActorId = userId }, ct));

    public async Task<SupplierPriceData> LoadPriceDataAsync(int companyId, int partnerId, DateOnly date, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierPrice_Load", new
        {
            CompanyId = companyId, PartnerId = partnerId, Date = date.ToDateTime(TimeOnly.MinValue), Variants = JsonSerializer.Serialize(itemVariantIds),
        }, ct)).ConfigureAwait(false);
        var lines = (await sets.ReadAsync<PriceLineRow>().ConfigureAwait(false)).Select(r => new PriceListLineData(r.PriceListId, r.CurrencyCode.Trim(), r.PricesIncludeVat,
            DateOnly.FromDateTime(r.ListValidFrom), r.ItemVariantId, r.UomId, r.MinQty, r.UnitPrice, r.DiscountPct, Date(r.LineValidFrom))).ToList();
        var uoms = (await sets.ReadAsync<ItemUomData>().ConfigureAwait(false)).ToList();
        var lasts = (await sets.ReadAsync<LastRow>().ConfigureAwait(false)).Select(r => new LastPriceData(r.ItemVariantId, r.UomId, r.LastPrice, r.CurrencyCode.Trim(),
            DateOnly.FromDateTime(r.PurchaseDate))).ToList();
        return new SupplierPriceData(lines, uoms, lasts);
    }

    public async Task<ImportLookups> ResolveImportAsync(IReadOnlyCollection<string> partnerCodes, IReadOnlyCollection<string> variantCodes, IReadOnlyCollection<string> uomCodes,
        CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierImport_Resolve", new
        {
            PartnerCodes = JsonSerializer.Serialize(partnerCodes), VariantCodes = JsonSerializer.Serialize(variantCodes), UomCodes = JsonSerializer.Serialize(uomCodes),
        }, ct)).ConfigureAwait(false);
        var partners = (await sets.ReadAsync<ImportPartner>().ConfigureAwait(false)).ToList();
        var variants = (await sets.ReadAsync<ImportVariant>().ConfigureAwait(false)).ToList();
        var uoms = (await sets.ReadAsync<ImportUom>().ConfigureAwait(false)).ToList();
        var variantUoms = (await sets.ReadAsync<ImportVariantUom>().ConfigureAwait(false)).ToList();
        return new ImportLookups(partners, variants, uoms, variantUoms);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateOnly? Date(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record HeaderRow(int Id, int PartnerId, string PartnerName, string Code, string Name, string CurrencyCode, bool PricesIncludeVat, DateTime ValidFrom,
        DateTime? ValidTo, int? SourceQuotationId, byte Status, string? Notes, int LineCount, byte[] RowVersion)
    {
        public PriceListRow ToRow() => new(Id, PartnerId, PartnerName, Code, Name, CurrencyCode.Trim(), PricesIncludeVat, DateOnly.FromDateTime(ValidFrom), Date(ValidTo),
            SourceQuotationId, Status, Notes, LineCount, RowVersion);
    }

    private sealed record LineRow(int Id, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal MinQty, decimal UnitPrice,
        decimal DiscountPct, DateTime? ValidFrom, DateTime? ValidTo);

    private sealed record ChangeRow(int PriceListId, int PartnerId, string CurrencyCode, DateTime ValidFrom, DateTime? ValidTo, int LineCount, int ReplacedLists, byte[] RowVersion)
    {
        public PriceListChange ToChange() => new(PriceListId, PartnerId, CurrencyCode.Trim(), DateOnly.FromDateTime(ValidFrom), Date(ValidTo), LineCount, ReplacedLists, RowVersion);
    }

    private sealed record PriceLineRow(int PriceListId, string CurrencyCode, bool PricesIncludeVat, DateTime ListValidFrom, int ItemVariantId, int UomId, decimal MinQty,
        decimal UnitPrice, decimal DiscountPct, DateTime? LineValidFrom);

    private sealed record LastRow(int ItemVariantId, int UomId, decimal LastPrice, string CurrencyCode, DateTime PurchaseDate);
}
