using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Darile in folosinta si pozitiile de evidenta (fa.usp_InUseIssue_*, fa.usp_InUseRecord_List), in tranzactia sesiunii.</summary>
public sealed class InUseIssueStore(IDbSession session) : IInUseIssueStore
{
    public async Task<IReadOnlyList<InUseIssueListItemDto>> ListAsync(int companyId, byte? status, bool pending, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_InUseIssue_List",
            new { CompanyId = companyId, Status = status, Pending = pending }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new InUseIssueListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), r.TransactionCode, r.Status,
            r.SourceNumber, r.LineCount, r.PendingCount, FaAmounts.Money(r.Amount)))];
    }

    public async Task<InUseIssueData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseIssue_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<LineRow>().ConfigureAwait(false);
        var records = await grid.ReadAsync<RecordRow>().ConfigureAwait(false);
        return new InUseIssueData(h.Id, h.TransactionTypeId, h.TransactionCode, h.Behavior ?? string.Empty, h.Number, DateOnly.FromDateTime(h.DocumentDate),
            h.SourceStockIssueId, h.SourceNumber, h.PostsOffBalance, h.Status, h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt,
            h.CreatedBy,
            [.. lines.Select(l => new InUseIssueLineData(l.Id, l.LineNumber, l.SourceLineId, l.ItemId, l.ItemCode, l.ItemName, l.ItemVariantId, l.UomCode,
                l.Quantity, l.UnitValue, l.Amount, l.EmployeeId, l.EmployeeName, l.LocationId, l.LocationName, l.CostCenterId, l.CostCenterName, l.Notes,
                Date(l.PlacedOn)))],
            [.. records.Select(r => new InUseIssueRecordData(r.Id, r.IssueLineId, r.IndividualNumber, r.Quantity, r.Value))],
            h.RowVersion);
    }

    public async Task<SavedInUseIssue> SaveAsync(InUseIssueRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var table = new DataTable();
        table.Columns.Add("LineNumber", typeof(short));
        table.Columns.Add("SourceLineId", typeof(long));
        table.Columns.Add("ItemId", typeof(int));
        table.Columns.Add("ItemVariantId", typeof(int));
        table.Columns.Add("Quantity", typeof(decimal));
        table.Columns.Add("UnitValue", typeof(decimal));
        table.Columns.Add("Amount", typeof(decimal));
        table.Columns.Add("EmployeeId", typeof(int));
        table.Columns.Add("LocationId", typeof(int));
        table.Columns.Add("CostCenterId", typeof(int));
        table.Columns.Add("Notes", typeof(string));
        table.Columns.Add("PlacedOn", typeof(DateTime));
        foreach (var l in record.Lines)
        {
            table.Rows.Add(l.LineNumber, (object?)l.SourceLineId ?? DBNull.Value, l.ItemId, (object?)l.ItemVariantId ?? DBNull.Value, l.Quantity, l.UnitValue,
                l.Amount, (object?)l.EmployeeId ?? DBNull.Value, (object?)l.LocationId ?? DBNull.Value, (object?)l.CostCenterId ?? DBNull.Value,
                (object?)l.Notes ?? DBNull.Value, l.PlacedOn is { } placed ? placed.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        }

        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_InUseIssue_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, DocumentDate = Date(record.DocumentDate), record.SourceStockIssueId,
            record.SourceNumber, record.PostsOffBalance, record.Notes, record.RowVersion, Lines = table.AsTableValuedParameter("fa.InUseIssueLineList"),
        }, ct)).ConfigureAwait(false);
        return new SavedInUseIssue(row.Id, row.RowVersion);
    }

    public async Task<PostedInUseIssue> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyList<InUsePiece> pieces,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        var table = new DataTable();
        table.Columns.Add("IssueLineId", typeof(long));
        table.Columns.Add("Seq", typeof(short));
        table.Columns.Add("Quantity", typeof(decimal));
        table.Columns.Add("Value", typeof(decimal));
        foreach (var p in pieces)
        {
            table.Rows.Add(p.IssueLineId, p.Seq, p.Quantity, p.Value);
        }

        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseIssue_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number,
            Records = table.AsTableValuedParameter("fa.InUseRecordValueList"),
        }, ct)).ConfigureAwait(false);
        return await PostedAsync(grid).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<(int? EmployeeId, decimal Amount)>> SubledgerByEmployeeAsync(int companyId, DateOnly asOf, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int? EmployeeId, decimal Amount)>(Command("fa.usp_InUseSubledger_EmployeeBalance",
            new { CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)).ToList();

    public async Task<decimal> SubledgerTotalAsync(int companyId, DateOnly asOf, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int KeyId, string? KeyName, decimal Amount)>(Command("fa.usp_InUseSubledger_Balance",
            new { CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)).Sum(r => r.Amount);

    public Task<byte[]> SetOpeningReasonAsync(int companyId, long id, string reason, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_InUseIssue_SetOpeningReason", new { CompanyId = companyId, Id = id, Reason = reason }, ct));

    public async Task<SavedInUseIssue> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct, bool fromSource = false)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_InUseIssue_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, FromSource = fromSource }, ct)).ConfigureAwait(false);
        return new SavedInUseIssue(row.Id, row.RowVersion);
    }

    public async Task<PostedInUseIssue> ReverseAsync(int companyId, int userId, long id, DateOnly reversalDate, string reason, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseIssue_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct)).ConfigureAwait(false);
        return await PostedAsync(grid).ConfigureAwait(false);
    }

    public async Task<InUseStockContext> StockContextAsync(int companyId, long stockIssueId, IReadOnlyCollection<int> variantIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseStock_Context", new
        {
            CompanyId = companyId, SourceStockIssueId = stockIssueId, VariantIds = System.Text.Json.JsonSerializer.Serialize(variantIds),
        }, ct)).ConfigureAwait(false);
        var transaction = await grid.ReadSingleOrDefaultAsync<int?>().ConfigureAwait(false);
        var issue = await grid.ReadSingleOrDefaultAsync<long?>().ConfigureAwait(false);
        var items = (await grid.ReadAsync<(int ItemVariantId, int ItemId)>().ConfigureAwait(false)).ToDictionary(x => x.ItemVariantId, x => x.ItemId);
        return new InUseStockContext(transaction, issue, items);
    }

    private static async Task<PostedInUseIssue> PostedAsync(SqlMapper.GridReader grid)
    {
        var positions = (await grid.ReadAsync<PositionRow>().ConfigureAwait(false)).ToList();
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedInUseIssue([.. positions.Select(p => new InUsePositionValue(p.RecordId, p.ItemId, p.ItemName, p.EmployeeId, p.LocationId,
            p.CostCenterId, p.IndividualNumber, p.Quantity, p.Value))], version);
    }

    public async Task<InUseRecordPage> ListRecordsAsync(int companyId, DateOnly atDate, int? employeeId, int? locationId, int? itemId, string? search,
        int skip, int take, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseRecord_List", new
        {
            CompanyId = companyId, AtDate = Date(atDate), EmployeeId = employeeId, LocationId = locationId, ItemId = itemId, Search = search,
            Skip = skip, Take = take,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<RecordListRow>().ConfigureAwait(false)).ToList();
        var total = await grid.ReadSingleAsync<TotalRow>().ConfigureAwait(false);
        return new InUseRecordPage([.. rows.Select(r => new InUseRecordRow(r.Id, r.ItemId, r.ItemCode, r.ItemName, r.UomCode, r.IndividualNumber,
            r.Quantity, r.UnitValue, r.Value, DateOnly.FromDateTime(r.IssuedOn), DateOnly.FromDateTime(r.PlacedOn), r.EmployeeId, r.EmployeeName,
            r.LocationId, r.LocationName, r.CostCenterId, r.CostCenterName, r.IssueId, r.IssueNumber, r.TransactionCode) { SerialNumber = r.SerialNumber })],
            total.Total, total.Value);
    }

    public Task SetSerialNumberAsync(int companyId, long id, string? serialNumber, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_InUseRecord_SetSerial", new { CompanyId = companyId, Id = id, SerialNumber = serialNumber }, ct));

    public async Task<IReadOnlyList<InUseItemOption>> SearchItemsAsync(string? search, int take, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<InUseItemOption>(Command("fa.usp_InUseItem_Search", new { Search = search, Take = take }, ct))
            .ConfigureAwait(false);
        return [.. rows];
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, string TransactionCode, byte Status, string? SourceNumber, int LineCount,
        int PendingCount, decimal Amount);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string? Behavior, string? Number, DateTime DocumentDate,
        long? SourceStockIssueId, string? SourceNumber, bool PostsOffBalance, byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate,
        string? ReversalReason, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, long? SourceLineId, int ItemId, string ItemCode, string ItemName, int? ItemVariantId,
        string UomCode, decimal Quantity, decimal UnitValue, decimal Amount, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
        int? CostCenterId, string? CostCenterName, string? Notes, DateTime? PlacedOn);

    private sealed record RecordRow(long Id, long IssueLineId, string? IndividualNumber, decimal Quantity, decimal Value);

    private sealed record PositionRow(long RecordId, long IssueLineId, int ItemId, string ItemCode, string ItemName, int? EmployeeId, int? LocationId,
        int? CostCenterId, string? IndividualNumber, decimal Quantity, decimal Value);

    private sealed record RecordListRow(long Id, int ItemId, string ItemCode, string ItemName, string UomCode, string? IndividualNumber, decimal Quantity,
        decimal UnitValue, decimal Value, DateTime IssuedOn, DateTime PlacedOn, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
        int? CostCenterId, string? CostCenterName, long IssueId, string? IssueNumber, string TransactionCode, string? SerialNumber);

    private sealed record TotalRow(int Total, decimal Value);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}
