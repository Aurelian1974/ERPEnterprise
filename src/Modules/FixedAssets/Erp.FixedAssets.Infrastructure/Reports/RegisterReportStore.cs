using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele M7.4 (fa.usp_AssetReport_GroupBalance, _DepreciationStatement, _NumberRegister, _Sheet, fa.usp_InUseReport_Grouped).</summary>
public sealed class RegisterReportStore(IDbSession session) : IRegisterReportStore
{
    public async Task<IReadOnlyList<AssetGroupBalanceRow>> GroupBalanceAsync(int companyId, string bookCode, DateOnly fromMonth, DateOnly toMonth, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetGroupBalanceRow>(session.Proc("fa.usp_AssetReport_GroupBalance",
            new { CompanyId = companyId, BookCode = bookCode, FromMonth = fromMonth, ToMonth = toMonth }, ct, commandTimeout: 120)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<DepreciationStatementRow>> DepreciationStatementAsync(int companyId, string bookCode, DateOnly month, int? assetGroupId,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<StatementRow>(session.Proc("fa.usp_AssetReport_DepreciationStatement",
            new { CompanyId = companyId, BookCode = bookCode, PeriodMonth = month, AssetGroupId = assetGroupId }, ct, commandTimeout: 120)).ConfigureAwait(false);
        return [.. rows.Select(r => new DepreciationStatementRow(r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName,
            r.CommissioningDate, r.GrossValue, r.MonthAmount, r.YearAmount, r.Accumulated, r.NetValue))];
    }

    public async Task<(IReadOnlyList<NumberRegisterRow> Rows, NumberRegisterSummary Summary)> NumberRegisterAsync(int companyId, string? search,
        bool includeDisposed, bool includeCancelled, bool includeComponents, int offset, int take, int year, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetReport_NumberRegister", new
        {
            CompanyId = companyId, Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(), IncludeDisposed = includeDisposed,
            IncludeCancelled = includeCancelled, IncludeComponents = includeComponents, Offset = offset, Take = take, Year = year,
        }, ct, commandTimeout: 120)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<NumberRow>().ConfigureAwait(false)).Select(r => new NumberRegisterRow(r.AssetId, r.InventoryNumber, r.Name,
            r.IntakeDate, r.Status, r.DisposalDate, r.ParentAssetId, r.ParentInventoryNumber, r.AssetGroupCode, r.IntakeId,
            r.IntakeNumber, r.IntakeTransactionCode, r.TotalCount, r.AllocatedAt is { } at
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), BusinessDay.Zone))
                : r.IntakeDate, r.ClassificationCode, r.LocationName, r.SerialNumber)).ToList();
        var summary = await grid.ReadSingleAsync<SummaryRow>().ConfigureAwait(false);
        return (rows, new NumberRegisterSummary(summary.LastNumber, summary.Numbers ?? 0, summary.DisposedThisYear ?? 0, summary.Cancelled ?? 0));
    }

    public async Task<IReadOnlyList<InUseGroupedRow>> InUseGroupedAsync(int companyId, DateOnly asOf, byte groupBy, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InUseGroupedRow>(session.Proc("fa.usp_InUseReport_Grouped",
            new { CompanyId = companyId, AsOf = asOf, GroupBy = groupBy }, ct, commandTimeout: 120)).ConfigureAwait(false)];

    public async Task<AssetSheetData?> SheetAsync(int companyId, long assetId, string bookCode, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetReport_Sheet",
            new { CompanyId = companyId, AssetId = assetId, BookCode = bookCode }, ct, commandTimeout: 120)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var components = (await grid.ReadAsync<AssetSheetComponent>().ConfigureAwait(false)).ToList();
        var movements = (await grid.ReadAsync<MovementRow>().ConfigureAwait(false)).Select(m => new AssetSheetMovement(m.PeriodDate,
            m.MovementType, m.DocumentType, m.DocumentId, m.DocumentNumber, m.DocumentDate, m.GrossDelta, m.DepreciationDelta,
            m.ImpairmentDelta, m.FirstId)).ToList();
        return new AssetSheetData(new AssetSheetHeader(h.AssetId, h.InventoryNumber, h.Name, h.Status, h.AssetGroupCode, h.AssetAccountCode, h.ClassificationCode,
            h.ClassificationName, h.IntakeDate, h.CommissioningDate, h.DisposalDate, h.SerialNumber, h.ManufactureYear,
            h.IntakeNumber, h.IntakeAccountingDate, h.IntakeSourceRef, h.SupplierName, h.CommissioningNumber, h.UsefulLifeMonths, h.DepreciationProfileName,
            h.DepreciationMethod, h.IntakeValue, h.LocationName, h.ResponsibleName), components, movements);
    }

    private sealed record StatementRow(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode, string AssetGroupName,
        DateOnly? CommissioningDate, decimal GrossValue, decimal MonthAmount, decimal YearAmount, decimal Accumulated, decimal NetValue);

    private sealed record NumberRow(long AssetId, string InventoryNumber, string Name, DateOnly IntakeDate, byte Status, DateOnly? DisposalDate,
        long? ParentAssetId, string? ParentInventoryNumber, string AssetGroupCode, long? IntakeId, string? IntakeNumber, string? IntakeTransactionCode,
        int TotalCount, DateTime? AllocatedAt, string? ClassificationCode, string? LocationName, string? SerialNumber);

    private sealed record SummaryRow(string? LastNumber, int? Numbers, int? DisposedThisYear, int? Cancelled);

    private sealed record HeaderRow(long AssetId, string InventoryNumber, string Name, byte Status, string AssetGroupCode, string AssetAccountCode,
        string? ClassificationCode, string? ClassificationName, DateOnly IntakeDate, DateOnly? CommissioningDate, DateOnly? DisposalDate, string? SerialNumber,
        short? ManufactureYear, string? IntakeNumber, DateOnly? IntakeAccountingDate, string? IntakeSourceRef, string? SupplierName, string? CommissioningNumber,
        short? UsefulLifeMonths, string? DepreciationProfileName, byte? DepreciationMethod, decimal IntakeValue, string? LocationName, string? ResponsibleName);

    private sealed record MovementRow(DateOnly PeriodDate, string MovementType, string DocumentType, long DocumentId, string? DocumentNumber,
        DateOnly DocumentDate, decimal GrossDelta, decimal DepreciationDelta, decimal ImpairmentDelta, long FirstId);
}
