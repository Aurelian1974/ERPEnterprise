using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele M4 (fa.usp_AssetReport_ByResponsible, _Movements, _ValueChanges, _Impairments, _Conservations).</summary>
public sealed class OperationReportStore(IDbSession session) : IOperationReportStore
{
    public async Task<IReadOnlyList<AssetByResponsibleRow>> ByResponsibleAsync(int companyId, int employeeId, DateOnly atDate, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ByResponsibleRow>(session.Proc("fa.usp_AssetReport_ByResponsible",
            new { CompanyId = companyId, EmployeeId = employeeId, AtDate = atDate }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetByResponsibleRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, r.LocationName,
            r.Since, r.BookGross, r.Kind, r.Quantity))];
    }

    public async Task<IReadOnlyList<AssetMovementDto>> MovementsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<AssetMovementDto>(session.Proc("fa.usp_AssetReport_Movements",
            new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<AssetValueChangeReportRow>> ValueChangesAsync(int companyId, int year, int? assetGroupId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<AssetValueChangeReportRow>(session.Proc("fa.usp_AssetReport_ValueChanges",
            new { CompanyId = companyId, Year = (short)year, AssetGroupId = assetGroupId }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<ActiveImpairmentRow>> ImpairmentsAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ActiveImpairmentRow>(session.Proc("fa.usp_AssetReport_Impairments", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<ConservedAssetReportRow>> ConservationsAsync(int companyId, DateOnly month, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ConservedAssetReportRow>(session.Proc("fa.usp_AssetReport_Conservations",
            new { CompanyId = companyId, Month = month }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    private sealed record ByResponsibleRow(string Kind, long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber,
        string? LocationName, DateOnly Since, decimal BookGross, decimal Quantity, string SortKey);
}
