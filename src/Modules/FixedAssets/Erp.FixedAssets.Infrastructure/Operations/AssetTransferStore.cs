using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Bonurile de miscare si locul la o data (fa.usp_AssetTransfer_*, fa.usp_AssetPlacement_At), in tranzactia sesiunii.</summary>
public sealed class AssetTransferStore(IDbSession session) : IAssetTransferStore
{
    public async Task<IReadOnlyList<AssetTransferListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, bool unconfirmed,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetTransfer_List",
            new { CompanyId = companyId, Status = status, DateFrom = Date(from), DateTo = Date(to), Unconfirmed = unconfirmed }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetTransferListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), r.TransactionCode, r.Status,
            r.ReasonName, r.ToEmployeeName, r.RequiresReceipt, r.AssetCount, r.PendingReceiptCount))];
    }

    public async Task<AssetTransferDto?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetTransfer_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<AssetTransferLineDto>().ConfigureAwait(false);
        return new AssetTransferDto(h.Id, h.TransactionTypeId, h.TransactionCode, h.Number, DateOnly.FromDateTime(h.DocumentDate), h.ReasonId, h.ReasonCode,
            h.ReasonName, h.FromEmployeeId, h.FromEmployeeName, h.ToEmployeeId, h.ToEmployeeName, h.RequiresReceipt, h.Status, h.Notes, h.ValidatedAt,
            Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy, [.. lines], h.RowVersion);
    }

    public async Task<SavedAssetTransfer> SaveAsync(AssetTransferRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var lines = new DataTable();
        lines.Columns.Add("LineNumber", typeof(short));
        lines.Columns.Add("AssetId", typeof(long));
        lines.Columns.Add("LocationId", typeof(int));
        lines.Columns.Add("ResponsibleEmployeeId", typeof(int));
        lines.Columns.Add("CostCenterId", typeof(int));
        lines.Columns.Add("DepartmentId", typeof(int));
        lines.Columns.Add("CustodyId", typeof(int));
        short number = 0;
        foreach (var l in record.Lines)
        {
            lines.Rows.Add(++number, l.AssetId, (object?)l.LocationId ?? DBNull.Value, (object?)l.ResponsibleEmployeeId ?? DBNull.Value,
                (object?)l.CostCenterId ?? DBNull.Value, (object?)l.DepartmentId ?? DBNull.Value, (object?)l.CustodyId ?? DBNull.Value);
        }

        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetTransfer_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, DocumentDate = Date(record.DocumentDate), record.ReasonId,
            record.FromEmployeeId, record.ToEmployeeId, record.Notes, record.RowVersion, Lines = lines.AsTableValuedParameter("fa.AssetTransferLineList"),
        }, ct)).ConfigureAwait(false);
        return new SavedAssetTransfer(row.Id, row.RowVersion);
    }

    public Task<PostedAssetTransfer> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, bool requiresReceipt,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetTransfer_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number, RequiresReceipt = requiresReceipt,
        }, ct);

    public async Task<ReceiptConfirmed> ConfirmReceiptAsync(int companyId, int userId, long id, byte[] rowVersion, IReadOnlyCollection<long> assetIds,
        bool onlyAsReceiver, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var row = await session.Connection.QuerySingleAsync<ReceiptRow>(Command("fa.usp_AssetTransfer_ConfirmReceipt", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Assets = Ids(assetIds), OnlyAsReceiver = onlyAsReceiver,
        }, ct)).ConfigureAwait(false);
        return new ReceiptConfirmed(id, row.RowVersion, row.PendingCount);
    }

    public Task<PostedAssetTransfer> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetTransfer_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct);

    public async Task<SavedAssetTransfer> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetTransfer_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedAssetTransfer(row.Id, row.RowVersion);
    }

    public async Task<IReadOnlyList<AssetPlacementDto>> PlacementsAsync(int companyId, DateOnly date, long? assetId, int? employeeId, int? locationId,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<PlacementRow>(Command("fa.usp_AssetPlacement_At", new
        {
            CompanyId = companyId, Date = Date(date), AssetId = assetId, EmployeeId = employeeId, LocationId = locationId,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetPlacementDto(r.AssetId, r.InventoryNumber, r.Name, r.LocationId, r.ResponsibleEmployeeId, r.CostCenterId,
            r.DepartmentId, DateOnly.FromDateTime(r.ValidFrom), r.CustodyId))];
    }

    public async Task<IReadOnlyList<TransferAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<TransferAccountingLine>(Command("fa.usp_AssetTransfer_Accounting", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)];

    private async Task<PostedAssetTransfer> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var moves = (await grid.ReadAsync<MoveRow>().ConfigureAwait(false)).ToList();
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedAssetTransfer(
            [.. moves.Select(m => new AssetMove(m.AssetId, m.InventoryNumber,
                new AssetPlace(m.FromLocationId, m.FromResponsibleEmployeeId, m.FromCostCenterId, m.FromDepartmentId),
                new AssetPlace(m.LocationId, m.ResponsibleEmployeeId, m.CostCenterId, m.DepartmentId)))],
            rowVersion);
    }

    private static SqlMapper.ICustomQueryParameter Ids(IEnumerable<long> ids)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in ids.Distinct())
        {
            table.Rows.Add(id);
        }

        return table.AsTableValuedParameter("fa.AssetIdList");
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, string TransactionCode, byte Status, string? ReasonName,
        string? ToEmployeeName, bool RequiresReceipt, int AssetCount, int PendingReceiptCount);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string? Number, DateTime DocumentDate, int? ReasonId,
        string? ReasonCode, string? ReasonName, int? FromEmployeeId, string? FromEmployeeName, int? ToEmployeeId, string? ToEmployeeName,
        bool RequiresReceipt, byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt,
        int CreatedBy, byte[] RowVersion);

    private sealed record MoveRow(long AssetId, string InventoryNumber, int? FromLocationId, int? FromResponsibleEmployeeId, int? FromCostCenterId,
        int? FromDepartmentId, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId);

    private sealed record PlacementRow(long AssetId, string InventoryNumber, string Name, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId,
        int? DepartmentId, DateTime ValidFrom, int? CustodyId);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record ReceiptRow(byte[] RowVersion, int PendingCount);
}
