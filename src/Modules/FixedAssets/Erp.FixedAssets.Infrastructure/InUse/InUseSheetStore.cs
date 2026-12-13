using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Fisa obiectelor de inventar si confirmarea primirii (fa.usp_InUseSheet, fa.usp_InUseReceipt_Confirm, fa.usp_User_Employee; M6.5).</summary>
public sealed class InUseSheetStore(IDbSession session) : IInUseSheetStore
{
    public async Task<InUseSheetData> SheetAsync(int companyId, int? employeeId, int? locationId, DateOnly atDate, DateOnly? fromDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseSheet", new
        {
            CompanyId = companyId, EmployeeId = employeeId, LocationId = locationId, AtDate = atDate.ToDateTime(TimeOnly.MinValue),
            FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        var positions = (await grid.ReadAsync<PositionRow>().ConfigureAwait(false)).ToList();
        var movements = (await grid.ReadAsync<MovementRow>().ConfigureAwait(false)).ToList();
        var header = await grid.ReadSingleAsync<HeaderRow>().ConfigureAwait(false);
        return new InUseSheetData(header.EmployeeName, header.LocationName,
            [.. positions.Select(p => new InUseSheetPositionRow(p.Id, p.ItemId, p.ItemCode, p.ItemName, p.UomCode, p.IndividualNumber, p.Quantity,
                p.UnitValue, p.Value, DateOnly.FromDateTime(p.IssuedOn), DateOnly.FromDateTime(p.PlacedOn), p.EmployeeId, p.EmployeeName, p.LocationId,
                p.LocationName, p.IssueNumber, p.TransactionCode, p.LastConfirmedOn is { } c ? DateOnly.FromDateTime(c) : null))],
            [.. movements.Select(m => new InUseSheetMovementRow(DateOnly.FromDateTime(m.MovementDate), m.MovementType, m.InUseRecordId, m.ItemName,
                m.IndividualNumber, m.Quantity, m.Value, m.DocumentNumber, m.TransactionCode))]);
    }

    public Task<int?> EmployeeOfUserAsync(int userId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(Command("fa.usp_User_Employee", new { UserId = userId }, ct));

    public async Task<int> ConfirmAsync(int companyId, int userId, DateOnly atDate, IReadOnlyCollection<long> recordIds, CancellationToken ct)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in recordIds.Distinct())
        {
            table.Rows.Add(id);
        }

        return await session.Connection.QuerySingleAsync<int>(Command("fa.usp_InUseReceipt_Confirm", new
        {
            CompanyId = companyId, UserId = userId, AtDate = atDate.ToDateTime(TimeOnly.MinValue), Records = table.AsTableValuedParameter("fa.AssetIdList"),
        }, ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<UnconfirmedReceiptDto>> UnconfirmedAsync(int companyId, DateOnly atDate, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<UnconfirmedRow>(Command("fa.usp_InUseReceipt_Unconfirmed",
            new { CompanyId = companyId, AtDate = atDate.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
            .Select(r => new UnconfirmedReceiptDto(r.EmployeeId, r.EmployeeNo, r.EmployeeName, r.Positions, r.Unconfirmed,
                r.LastConfirmedOn is { } c ? DateOnly.FromDateTime(c) : null))];

    private sealed record UnconfirmedRow(int EmployeeId, string EmployeeNo, string EmployeeName, int Positions, int Unconfirmed, DateTime? LastConfirmedOn);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record PositionRow(long Id, int ItemId, string ItemCode, string ItemName, string UomCode, string? IndividualNumber, decimal Quantity,
        decimal UnitValue, decimal Value, DateTime IssuedOn, DateTime PlacedOn, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
        string? IssueNumber, string TransactionCode, DateTime? LastConfirmedOn);

    private sealed record MovementRow(DateTime MovementDate, string MovementType, long InUseRecordId, string ItemName, string? IndividualNumber,
        decimal Quantity, decimal Value, string? DocumentNumber, string? TransactionCode);

    private sealed record HeaderRow(string? EmployeeName, string? LocationName);
}
