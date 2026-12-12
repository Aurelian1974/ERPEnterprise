using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Registrul in interfata (fa.usp_Asset_List, _Get, _SaveDescriptive), in tranzactia sesiunii.</summary>
public sealed class AssetRegisterStore(IDbSession session) : IAssetRegisterStore
{
    public async Task<AssetListPage> ListAsync(int companyId, AssetListFilter filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var today = filter.Today.ToDateTime(TimeOnly.MinValue);
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_Asset_List", new
        {
            CompanyId = companyId, filter.Search, filter.Scope, filter.AssetGroupId, filter.LocationId, filter.ResponsibleEmployeeId, filter.WithoutCommissioning,
            filter.BelowThreshold, WarrantyFrom = today, WarrantyTo = filter.WarrantyExpiring ? today.AddDays(60) : (DateTime?)null, filter.Page, filter.PageSize,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<ListRow>().ConfigureAwait(false)).ToList();
        var totals = await grid.ReadSingleAsync<TotalsRow>().ConfigureAwait(false);
        var counts = await grid.ReadSingleAsync<CountsRow>().ConfigureAwait(false);
        return new AssetListPage(
            [.. rows.Select(r => new AssetListRow(r.Id, r.InventoryNumber, r.Name, r.SerialNumber, r.AssetGroupCode, r.Status, r.BelowThreshold, Day(r.CommissioningDate),
                Day(r.WarrantyUntil), r.LocationName, r.ResponsibleName, r.BookGross, r.BookDepreciation, r.BookNet, r.TaxNet))],
            totals.Total, totals.BookGross, totals.BookDepreciation, totals.BookNet, counts.WithoutCommissioning ?? 0, counts.BelowThreshold ?? 0,
            counts.WarrantyExpiring ?? 0);
    }

    public async Task<AssetRecord?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_Asset_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var placements = (await grid.ReadAsync<PlacementRow>().ConfigureAwait(false)).Select(p => new AssetPlacementDto(DateOnly.FromDateTime(p.ValidFrom),
            Day(p.ValidTo), p.LocationId, p.LocationCode, p.LocationName, p.ResponsibleEmployeeId, p.ResponsibleName, p.CostCenterId, p.CostCenterCode,
            p.CostCenterName, p.DepartmentId, p.DepartmentName, p.SourceDocumentType, p.SourceDocumentId, p.SourceNumber)).ToList();
        var books = (await grid.ReadAsync<BookRow>().ConfigureAwait(false)).Select(b => new AssetBookRow(b.BookCode, b.DepreciationProfileId, b.ProfileCode,
            b.ProfileName, b.Method, b.UsefulLifeMonths, b.PriorDepreciationMonths, Day(b.DepreciationStart), Day(b.DepreciationEnd), b.IsSuspended,
            b.DepreciatedMonths, b.IntakeValue, b.ImprovementValue, b.GrossValue, b.AccumulatedDepreciation, b.Impairment, b.RevaluationReserve)).ToList();
        var components = (await grid.ReadAsync<AssetComponentRow>().ConfigureAwait(false)).ToList();
        var history = (await grid.ReadAsync<HistoryRow>().ConfigureAwait(false)).Select(x => new AssetHistoryRow(x.DocumentType, x.DocumentId, x.Number,
            x.TransactionCode, Day(x.DocumentDate), x.MovementType, DateOnly.FromDateTime(x.PeriodDate), x.BookGrossDelta, x.BookDepreciationDelta,
            x.TaxGrossDelta, x.TaxDepreciationDelta)).ToList();
        var commissionings = (await grid.ReadAsync<CommissioningRow>().ConfigureAwait(false)).Select(c => new AssetCommissioningRefDto(c.Id, c.Number,
            c.TransactionCode, DateOnly.FromDateTime(c.CommissioningDate), c.Status, c.IsAutomatic, Day(c.ReversalDate))).ToList();

        var source = h.IntakeId is { } intakeId
            ? new AssetSourceDto(intakeId, h.IntakeNumber, h.IntakeTransactionCode!, DateOnly.FromDateTime(h.IntakeDocumentDate!.Value), h.IntakeLineNumber ?? 0,
                h.SourceDocumentRef, h.SourceDocumentType)
            : null;
        var header = new AssetDetailDto(h.Id, h.InventoryNumber, h.PreviousInventoryNumber, h.Name, h.ItemId, h.ItemCode, h.ItemName, h.AssetGroupId,
            h.AssetGroupCode, h.AssetGroupName, h.TrackSerialNumber, h.ClassificationId, h.ClassificationCode, h.ClassificationName, h.MinLifeYears, h.MaxLifeYears,
            h.AcquisitionModeCode, h.AcquisitionModeName, h.Status, DateOnly.FromDateTime(h.IntakeDate), Day(h.CommissioningDate), Day(h.DisposalDate),
            h.ParentAssetId, h.ParentInventoryNumber, h.ComponentNo, h.SerialNumber, h.ManufactureYear, h.SupplierPartnerId, h.SupplierName, Day(h.WarrantyUntil),
            h.BelowThreshold, h.IsLeased, h.Notes, source, placements.FirstOrDefault(p => p.ValidTo is null), placements, [], [], [], commissionings, false,
            h.RowVersion, PropertyVatClass: h.PropertyVatClass, PropertyVatOption: h.PropertyVatOption, IsProperty: h.IsProperty);
        return new AssetRecord(header, books, components, history);
    }

    public async Task<byte[]> TouchAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_Asset_Touch", new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion },
            ct)).ConfigureAwait(false);

    public async Task<byte[]> SaveDescriptiveAsync(int companyId, int userId, long id, string name, string? serialNumber, short? manufactureYear,
        DateOnly? warrantyUntil, string? notes, byte[] rowVersion, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_Asset_SaveDescriptive", new
        {
            CompanyId = companyId, UserId = userId, Id = id, Name = name, SerialNumber = serialNumber, ManufactureYear = manufactureYear,
            WarrantyUntil = warrantyUntil?.ToDateTime(TimeOnly.MinValue), Notes = notes, RowVersion = rowVersion,
        }, ct)).ConfigureAwait(false);

    public async Task<byte[]> SavePropertyVatAsync(int companyId, int userId, long id, byte? propertyVatClass, bool propertyVatOption, byte[] rowVersion,
        CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_Asset_SavePropertyVat", new
        {
            CompanyId = companyId, UserId = userId, Id = id, PropertyVatClass = propertyVatClass, PropertyVatOption = propertyVatOption, RowVersion = rowVersion,
        }, ct)).ConfigureAwait(false);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateOnly? Day(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string InventoryNumber, string Name, string? SerialNumber, string AssetGroupCode, byte Status, bool BelowThreshold,
        DateTime? CommissioningDate, DateTime? WarrantyUntil, string? LocationName, string? ResponsibleName, decimal? BookGross, decimal? BookDepreciation,
        decimal? BookNet, decimal? TaxNet);

    private sealed record TotalsRow(int Total, decimal BookGross, decimal BookDepreciation, decimal BookNet);

    private sealed record CountsRow(int? WithoutCommissioning, int? BelowThreshold, int? WarrantyExpiring);

    private sealed record HeaderRow(long Id, string? InventoryNumber, string? PreviousInventoryNumber, string Name, int? ItemId, string? ItemCode, string? ItemName,
        int AssetGroupId, string AssetGroupCode, string AssetGroupName, bool TrackSerialNumber, int? ClassificationId, string? ClassificationCode,
        string? ClassificationName, decimal? MinLifeYears, decimal? MaxLifeYears, string AcquisitionModeCode, string AcquisitionModeName, byte Status,
        DateTime IntakeDate, DateTime? CommissioningDate, DateTime? DisposalDate, long? ParentAssetId, string? ParentInventoryNumber, short? ComponentNo,
        string? SerialNumber, short? ManufactureYear, int? SupplierPartnerId, string? SupplierName, DateTime? WarrantyUntil, bool BelowThreshold, bool IsLeased,
        string? Notes, long? IntakeId, string? IntakeNumber, string? IntakeTransactionCode, DateTime? IntakeDocumentDate, short? IntakeLineNumber,
        string? SourceDocumentRef, string? SourceDocumentType, byte[] RowVersion, byte? PropertyVatClass = null, bool PropertyVatOption = false,
        bool IsProperty = false);

    private sealed record PlacementRow(DateTime ValidFrom, DateTime? ValidTo, int? LocationId, string? LocationCode, string? LocationName,
        int? ResponsibleEmployeeId, string? ResponsibleName, int? CostCenterId, string? CostCenterCode, string? CostCenterName, int? DepartmentId,
        string? DepartmentName, string SourceDocumentType, long SourceDocumentId, string? SourceNumber);

    private sealed record BookRow(string BookCode, int DepreciationProfileId, string ProfileCode, string ProfileName, byte Method, short UsefulLifeMonths,
        short PriorDepreciationMonths, DateTime? DepreciationStart, DateTime? DepreciationEnd, decimal SalvageValue, bool IsSuspended, decimal IntakeValue,
        decimal ImprovementValue, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment, decimal RevaluationReserve, int DepreciatedMonths);

    private sealed record HistoryRow(string DocumentType, long DocumentId, string? Number, string? TransactionCode, DateTime? DocumentDate, string MovementType,
        DateTime PeriodDate, decimal BookGrossDelta, decimal BookDepreciationDelta, decimal TaxGrossDelta, decimal TaxDepreciationDelta, long FirstId);

    private sealed record CommissioningRow(long Id, string? Number, string TransactionCode, DateTime CommissioningDate, byte Status, bool IsAutomatic,
        DateTime? ReversalDate);
}
