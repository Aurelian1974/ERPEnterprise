using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele M7.4 (fa.usp_AssetReport_GroupBalance, _DepreciationStatement, _NumberRegister, _Sheet, fa.usp_InUseReport_Grouped).</summary>
public sealed class RegisterReportStore(IDbSession session) : IRegisterReportStore
{
    public async Task<IReadOnlyList<AssetGroupBalanceRow>> GroupBalanceAsync(int companyId, string bookCode, DateOnly fromMonth, DateOnly toMonth, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetGroupBalanceRow>(Command("fa.usp_AssetReport_GroupBalance",
            new { CompanyId = companyId, BookCode = bookCode, FromMonth = Date(fromMonth), ToMonth = Date(toMonth) }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<DepreciationStatementRow>> DepreciationStatementAsync(int companyId, string bookCode, DateOnly month, int? assetGroupId,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<StatementRow>(Command("fa.usp_AssetReport_DepreciationStatement",
            new { CompanyId = companyId, BookCode = bookCode, PeriodMonth = Date(month), AssetGroupId = assetGroupId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new DepreciationStatementRow(r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName,
            Day(r.CommissioningDate), r.GrossValue, r.MonthAmount, r.YearAmount, r.Accumulated, r.NetValue))];
    }

    public async Task<(IReadOnlyList<NumberRegisterRow> Rows, NumberRegisterSummary Summary)> NumberRegisterAsync(int companyId, string? search,
        bool includeDisposed, bool includeCancelled, bool includeComponents, int offset, int take, int year, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetReport_NumberRegister", new
        {
            CompanyId = companyId, Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(), IncludeDisposed = includeDisposed,
            IncludeCancelled = includeCancelled, IncludeComponents = includeComponents, Offset = offset, Take = take, Year = year,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<NumberRow>().ConfigureAwait(false)).Select(r => new NumberRegisterRow(r.AssetId, r.InventoryNumber, r.Name,
            DateOnly.FromDateTime(r.IntakeDate), r.Status, Day(r.DisposalDate), r.ParentAssetId, r.ParentInventoryNumber, r.AssetGroupCode, r.IntakeId,
            r.IntakeNumber, r.IntakeTransactionCode, r.TotalCount, r.AllocatedAt is { } at
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), BusinessDay.Zone))
                : DateOnly.FromDateTime(r.IntakeDate), r.ClassificationCode, r.LocationName, r.SerialNumber)).ToList();
        var summary = await grid.ReadSingleAsync<SummaryRow>().ConfigureAwait(false);
        return (rows, new NumberRegisterSummary(summary.LastNumber, summary.Numbers ?? 0, summary.DisposedThisYear ?? 0, summary.Cancelled ?? 0));
    }

    public async Task<IReadOnlyList<InUseGroupedRow>> InUseGroupedAsync(int companyId, DateOnly asOf, byte groupBy, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InUseGroupedRow>(Command("fa.usp_InUseReport_Grouped",
            new { CompanyId = companyId, AsOf = Date(asOf), GroupBy = groupBy }, ct)).ConfigureAwait(false)];

    public async Task<AssetSheetData?> SheetAsync(int companyId, long assetId, string bookCode, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetReport_Sheet",
            new { CompanyId = companyId, AssetId = assetId, BookCode = bookCode }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var components = (await grid.ReadAsync<AssetSheetComponent>().ConfigureAwait(false)).ToList();
        var movements = (await grid.ReadAsync<MovementRow>().ConfigureAwait(false)).Select(m => new AssetSheetMovement(DateOnly.FromDateTime(m.PeriodDate),
            m.MovementType, m.DocumentType, m.DocumentId, m.DocumentNumber, DateOnly.FromDateTime(m.DocumentDate), m.GrossDelta, m.DepreciationDelta,
            m.ImpairmentDelta, m.FirstId)).ToList();
        return new AssetSheetData(new AssetSheetHeader(h.AssetId, h.InventoryNumber, h.Name, h.Status, h.AssetGroupCode, h.AssetAccountCode, h.ClassificationCode,
            h.ClassificationName, DateOnly.FromDateTime(h.IntakeDate), Day(h.CommissioningDate), Day(h.DisposalDate), h.SerialNumber, h.ManufactureYear,
            h.IntakeNumber, Day(h.IntakeAccountingDate), h.IntakeSourceRef, h.SupplierName, h.CommissioningNumber, h.UsefulLifeMonths, h.DepreciationProfileName,
            h.DepreciationMethod, h.IntakeValue, h.LocationName, h.ResponsibleName), components, movements);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct, commandTimeout: 120);

    private static DateTime Date(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Day(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record StatementRow(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode, string AssetGroupName,
        DateTime? CommissioningDate, decimal GrossValue, decimal MonthAmount, decimal YearAmount, decimal Accumulated, decimal NetValue);

    private sealed record NumberRow(long AssetId, string InventoryNumber, string Name, DateTime IntakeDate, byte Status, DateTime? DisposalDate,
        long? ParentAssetId, string? ParentInventoryNumber, string AssetGroupCode, long? IntakeId, string? IntakeNumber, string? IntakeTransactionCode,
        int TotalCount, DateTime? AllocatedAt, string? ClassificationCode, string? LocationName, string? SerialNumber);

    private sealed record SummaryRow(string? LastNumber, int? Numbers, int? DisposedThisYear, int? Cancelled);

    private sealed record HeaderRow(long AssetId, string InventoryNumber, string Name, byte Status, string AssetGroupCode, string AssetAccountCode,
        string? ClassificationCode, string? ClassificationName, DateTime IntakeDate, DateTime? CommissioningDate, DateTime? DisposalDate, string? SerialNumber,
        short? ManufactureYear, string? IntakeNumber, DateTime? IntakeAccountingDate, string? IntakeSourceRef, string? SupplierName, string? CommissioningNumber,
        short? UsefulLifeMonths, string? DepreciationProfileName, byte? DepreciationMethod, decimal IntakeValue, string? LocationName, string? ResponsibleName);

    private sealed record MovementRow(DateTime PeriodDate, string MovementType, string DocumentType, long DocumentId, string? DocumentNumber,
        DateTime DocumentDate, decimal GrossDelta, decimal DepreciationDelta, decimal ImpairmentDelta, long FirstId);
}
