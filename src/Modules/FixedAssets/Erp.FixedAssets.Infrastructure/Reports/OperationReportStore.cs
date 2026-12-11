using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele M4 (fa.usp_AssetReport_ByResponsible, _Movements, _ValueChanges, _Impairments, _Conservations).</summary>
public sealed class OperationReportStore(IDbSession session) : IOperationReportStore
{
    public async Task<IReadOnlyList<AssetByResponsibleRow>> ByResponsibleAsync(int companyId, int employeeId, DateOnly atDate, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ByResponsibleRow>(Command("fa.usp_AssetReport_ByResponsible",
            new { CompanyId = companyId, EmployeeId = employeeId, AtDate = Date(atDate) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetByResponsibleRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, r.LocationName,
            DateOnly.FromDateTime(r.Since), r.BookGross, r.Kind, r.Quantity))];
    }

    public async Task<IReadOnlyList<AssetMovementDto>> MovementsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<MovementRow>(Command("fa.usp_AssetReport_Movements",
            new { CompanyId = companyId, From = Date(from), To = Date(to) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetMovementDto(r.TransferId, r.Number, r.TransactionCode, DateOnly.FromDateTime(r.DocumentDate), r.AssetId,
            r.InventoryNumber, r.Name, r.FromLocationName, r.FromResponsibleName, r.ToLocationName, r.ToResponsibleName, r.AwaitingReceipt))];
    }

    public async Task<IReadOnlyList<AssetValueChangeReportRow>> ValueChangesAsync(int companyId, int year, int? assetGroupId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ValueChangeRow>(Command("fa.usp_AssetReport_ValueChanges",
            new { CompanyId = companyId, Year = (short)year, AssetGroupId = assetGroupId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetValueChangeReportRow(r.DocumentId, r.Number, r.TransactionCode, r.ChangeKind, DateOnly.FromDateTime(r.DocumentDate),
            r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupCode, r.GrossDelta, r.DepreciationDelta, r.ReserveDelta, r.ReserveRemaining))];
    }

    public async Task<IReadOnlyList<ActiveImpairmentRow>> ImpairmentsAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ImpairmentRow>(Command("fa.usp_AssetReport_Impairments", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new ActiveImpairmentRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.GrossValue, r.AccumulatedDepreciation,
            r.Impairment, r.NetValue, r.LastNumber, r.LastTransactionCode, Day(r.LastDate), r.LastRecoverableValue))];
    }

    public async Task<IReadOnlyList<ConservedAssetReportRow>> ConservationsAsync(int companyId, DateOnly month, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ConservationRow>(Command("fa.usp_AssetReport_Conservations",
            new { CompanyId = companyId, Month = Date(month) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ConservedAssetReportRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.ConservationId, r.Number,
            DateOnly.FromDateTime(r.DocumentDate), r.ReasonName, Day(r.SuspendedFrom), r.SuspendedBooks, r.SuspendedMonths, Day(r.ExpectedEndDate), r.BookGross))];
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime Date(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Day(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ByResponsibleRow(string Kind, long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber,
        string? LocationName, DateTime Since, decimal BookGross, decimal Quantity, string SortKey);

    private sealed record MovementRow(long TransferId, string? Number, string TransactionCode, DateTime DocumentDate, long AssetId, string InventoryNumber,
        string Name, string? FromLocationName, string? FromResponsibleName, string? ToLocationName, string? ToResponsibleName, bool AwaitingReceipt);

    private sealed record ValueChangeRow(long DocumentId, string? Number, string TransactionCode, string ChangeKind, DateTime DocumentDate, long AssetId,
        string InventoryNumber, string Name, string AssetGroupCode, decimal GrossDelta, decimal DepreciationDelta, decimal ReserveDelta, decimal ReserveRemaining);

    private sealed record ImpairmentRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, decimal GrossValue, decimal AccumulatedDepreciation,
        decimal Impairment, decimal NetValue, string? LastNumber, string? LastTransactionCode, DateTime? LastDate, decimal? LastRecoverableValue);

    private sealed record ConservationRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, long ConservationId, string? Number,
        DateTime DocumentDate, string? ReasonName, DateTime? SuspendedFrom, byte SuspendedBooks, int SuspendedMonths, DateTime? ExpectedEndDate,
        decimal BookGross);
}
