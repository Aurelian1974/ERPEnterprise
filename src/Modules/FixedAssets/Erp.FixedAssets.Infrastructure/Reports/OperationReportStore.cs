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
        var rows = await session.Connection.QueryAsync<MovementRow>(session.Proc("fa.usp_AssetReport_Movements",
            new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetMovementDto(r.TransferId, r.Number, r.TransactionCode, r.DocumentDate, r.AssetId,
            r.InventoryNumber, r.Name, r.FromLocationName, r.FromResponsibleName, r.ToLocationName, r.ToResponsibleName, r.AwaitingReceipt))];
    }

    public async Task<IReadOnlyList<AssetValueChangeReportRow>> ValueChangesAsync(int companyId, int year, int? assetGroupId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ValueChangeRow>(session.Proc("fa.usp_AssetReport_ValueChanges",
            new { CompanyId = companyId, Year = (short)year, AssetGroupId = assetGroupId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetValueChangeReportRow(r.DocumentId, r.Number, r.TransactionCode, r.ChangeKind, r.DocumentDate,
            r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupCode, r.GrossDelta, r.DepreciationDelta, r.ReserveDelta, r.ReserveRemaining))];
    }

    public async Task<IReadOnlyList<ActiveImpairmentRow>> ImpairmentsAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ImpairmentRow>(session.Proc("fa.usp_AssetReport_Impairments", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new ActiveImpairmentRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.GrossValue, r.AccumulatedDepreciation,
            r.Impairment, r.NetValue, r.LastNumber, r.LastTransactionCode, r.LastDate, r.LastRecoverableValue))];
    }

    public async Task<IReadOnlyList<ConservedAssetReportRow>> ConservationsAsync(int companyId, DateOnly month, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ConservationRow>(session.Proc("fa.usp_AssetReport_Conservations",
            new { CompanyId = companyId, Month = month }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ConservedAssetReportRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.ConservationId, r.Number,
            r.DocumentDate, r.ReasonName, r.SuspendedFrom, r.SuspendedBooks, r.SuspendedMonths, r.ExpectedEndDate, r.BookGross))];
    }

    private sealed record ByResponsibleRow(string Kind, long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber,
        string? LocationName, DateOnly Since, decimal BookGross, decimal Quantity, string SortKey);

    private sealed record MovementRow(long TransferId, string? Number, string TransactionCode, DateOnly DocumentDate, long AssetId, string InventoryNumber,
        string Name, string? FromLocationName, string? FromResponsibleName, string? ToLocationName, string? ToResponsibleName, bool AwaitingReceipt);

    private sealed record ValueChangeRow(long DocumentId, string? Number, string TransactionCode, string ChangeKind, DateOnly DocumentDate, long AssetId,
        string InventoryNumber, string Name, string AssetGroupCode, decimal GrossDelta, decimal DepreciationDelta, decimal ReserveDelta, decimal ReserveRemaining);

    private sealed record ImpairmentRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, decimal GrossValue, decimal AccumulatedDepreciation,
        decimal Impairment, decimal NetValue, string? LastNumber, string? LastTransactionCode, DateOnly? LastDate, decimal? LastRecoverableValue);

    private sealed record ConservationRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, long ConservationId, string? Number,
        DateOnly DocumentDate, string? ReasonName, DateOnly? SuspendedFrom, byte SuspendedBooks, int SuspendedMonths, DateOnly? ExpectedEndDate,
        decimal BookGross);
}
