using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Predarea la plecare (fa.usp_EmployeeHandover_*; pasul M6.6).</summary>
public sealed class EmployeeHandoverStore(IDbSession session) : IEmployeeHandoverStore
{
    public async Task<IReadOnlyList<EmployeeHandoverListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_EmployeeHandover_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new EmployeeHandoverListItemDto(r.Id, r.Number, r.EmployeeId, r.EmployeeName, DateOnly.FromDateTime(r.OpenedOn),
            DateOnly.FromDateTime(r.LeaveDate), r.Status, FaAmounts.Money(r.ChargeTotal), r.Items, r.Resolved))];
    }

    public async Task<EmployeeHandoverData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_EmployeeHandover_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var items = (await grid.ReadAsync<ItemRow>().ConfigureAwait(false)).Select(i => new EmployeeHandoverItemData(i.Id, i.Kind, i.AssetId, i.InUseRecordId,
            i.Code, i.Name, i.LocationName, i.Quantity, i.Value, i.Resolution, i.ResolutionDocumentType, i.ResolutionDocumentId, i.DocumentNumber,
            i.DocumentTransactionCode, (byte?)i.DocumentStatus, i.ThirdPartyAssetId)).ToList();
        return new EmployeeHandoverData(h.Id, h.Number, h.EmployeeId, h.EmployeeName, DateOnly.FromDateTime(h.OpenedOn), DateOnly.FromDateTime(h.LeaveDate),
            h.SuccessorEmployeeId, h.SuccessorName, h.Status, h.ChargeTotal, h.Notes, items, h.RowVersion, h.WithholdingBasis, h.WithholdingAmount);
    }

    public async Task<SavedEmployeeHandover> OpenAsync(int companyId, int userId, int employeeId, string number, DateOnly openedOn, DateOnly leaveDate,
        int? successorEmployeeId, string? notes, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_EmployeeHandover_Open", new
        {
            CompanyId = companyId, UserId = userId, EmployeeId = employeeId, Number = number, OpenedOn = Day(openedOn), LeaveDate = Day(leaveDate),
            SuccessorEmployeeId = successorEmployeeId, Notes = notes,
        }, ct)).ConfigureAwait(false);
        return new SavedEmployeeHandover(row.Id, row.RowVersion);
    }

    public Task<byte[]> ResolveAsync(int companyId, int userId, long id, long itemId, byte? resolution, string? documentType, long? documentId,
        byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_EmployeeHandover_Resolve", new
        {
            CompanyId = companyId, UserId = userId, Id = id, ItemId = itemId, Resolution = resolution, DocumentType = documentType,
            DocumentId = documentId, RowVersion = rowVersion,
        }, ct));

    public async Task<ClosedEmployeeHandover> CloseAsync(int companyId, int userId, long id, byte[] rowVersion, byte? withholdingBasis, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<ClosedRow>(Command("fa.usp_EmployeeHandover_Close",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, WithholdingBasis = withholdingBasis }, ct)).ConfigureAwait(false);
        return new ClosedEmployeeHandover(id, row.RowVersion, row.ChargeTotal, row.WithholdingAmount);
    }

    public async Task<RefreshedEmployeeHandover> RefreshAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<RefreshedRow>(Command("fa.usp_EmployeeHandover_Refresh",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new RefreshedEmployeeHandover(id, row.RowVersion, row.Added);
    }

    public Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_EmployeeHandover_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private sealed record ListRow(long Id, string Number, int EmployeeId, string EmployeeName, DateTime OpenedOn, DateTime LeaveDate, byte Status,
        decimal? ChargeTotal, int Items, int Resolved);

    private sealed record HeaderRow(long Id, string Number, int EmployeeId, string EmployeeName, DateTime OpenedOn, DateTime LeaveDate,
        int? SuccessorEmployeeId, string? SuccessorName, byte Status, decimal? ChargeTotal, string? Notes, DateTime? ClosedAt, byte[] RowVersion,
        byte? WithholdingBasis, decimal? WithholdingAmount);

    private sealed record ItemRow(long Id, string Kind, long? AssetId, long? InUseRecordId, string? Code, string Name, string? LocationName,
        decimal Quantity, decimal Value, byte? Resolution, string? ResolutionDocumentType, long? ResolutionDocumentId, string? DocumentNumber,
        string? DocumentTransactionCode, int? DocumentStatus, long? ThirdPartyAssetId);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record ClosedRow(byte[] RowVersion, decimal ChargeTotal, decimal? WithholdingAmount);

    private sealed record RefreshedRow(byte[] RowVersion, int Added);
}
