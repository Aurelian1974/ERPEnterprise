using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Miscarile si iesirile din folosinta (fa.usp_InUseOperation_*), in tranzactia sesiunii.</summary>
public sealed class InUseOperationStore(IDbSession session) : IInUseOperationStore
{
    public async Task<IReadOnlyList<InUseOperationListItemDto>> ListAsync(int companyId, byte? kind, byte? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_InUseOperation_List",
            new { CompanyId = companyId, Kind = kind, Status = status }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new InUseOperationListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), r.TransactionCode, r.Kind, r.Status,
            r.Reason, r.LineCount, FaAmounts.Qty(r.Quantity), FaAmounts.Money(r.Value)))];
    }

    public async Task<InUseOperationData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseOperation_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<LineRow>().ConfigureAwait(false);
        var members = await grid.ReadAsync<InUseOperationMemberDto>().ConfigureAwait(false);
        var recoveries = await grid.ReadAsync<InUseOperationRecoveryData>().ConfigureAwait(false);
        return new InUseOperationData(h.Id, h.TransactionTypeId, h.TransactionCode, h.Behavior ?? string.Empty, h.Kind, h.Number,
            DateOnly.FromDateTime(h.DocumentDate), h.Status, h.Reason, h.Notes, h.RecoveryWarehouseId, h.RecoveryStockDocumentId, h.RecoveryStockNumber,
            h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy,
            [.. lines.Select(l => new InUseOperationLineData(l.Id, l.LineNumber, l.InUseRecordId, l.ItemId, l.ItemCode, l.ItemName, l.UomCode,
                l.IndividualNumber, l.FromEmployeeId, l.FromEmployeeName, l.FromLocationId, l.FromLocationName, l.FromCostCenterId, l.RecordQuantity,
                l.RecordValue, l.Quantity, l.Value, l.ToEmployeeId, l.ToEmployeeName, l.ToLocationId, l.ToLocationName, l.ToCostCenterId, l.ToCostCenterName,
                l.Condition, l.NewRecordId, l.Treatment, l.ChargeEmployeeId, l.ChargeEmployeeName, l.ChargePartnerId, l.ChargePartnerName, l.ChargeAmount,
                Date(l.DueDate), l.DecisionRef, l.Notes))],
            [.. members], [.. recoveries], h.RowVersion);
    }

    public async Task<SavedInUseOperation> SaveAsync(InUseOperationRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var lines = new DataTable();
        lines.Columns.Add("LineNumber", typeof(short));
        lines.Columns.Add("InUseRecordId", typeof(long));
        lines.Columns.Add("Quantity", typeof(decimal));
        lines.Columns.Add("ToEmployeeId", typeof(int));
        lines.Columns.Add("ToLocationId", typeof(int));
        lines.Columns.Add("ToCostCenterId", typeof(int));
        lines.Columns.Add("Condition", typeof(byte));
        lines.Columns.Add("Treatment", typeof(byte));
        lines.Columns.Add("ChargeEmployeeId", typeof(int));
        lines.Columns.Add("ChargePartnerId", typeof(int));
        lines.Columns.Add("ChargeAmount", typeof(decimal));
        lines.Columns.Add("DueDate", typeof(DateTime));
        lines.Columns.Add("DecisionRef", typeof(string));
        lines.Columns.Add("Notes", typeof(string));
        foreach (var l in record.Lines)
        {
            lines.Rows.Add(l.LineNumber, l.InUseRecordId, l.Quantity, Db(l.ToEmployeeId), Db(l.ToLocationId), Db(l.ToCostCenterId), Db(l.Condition),
                Db(l.Treatment), Db(l.ChargeEmployeeId), Db(l.ChargePartnerId), Db(l.ChargeAmount), Db(Date(l.DueDate)), Db(l.DecisionRef), Db(l.Notes));
        }

        var members = new DataTable();
        members.Columns.Add("EmployeeId", typeof(int));
        members.Columns.Add("IsChairman", typeof(bool));
        members.Columns.Add("Role", typeof(string));
        foreach (var m in record.Members)
        {
            members.Rows.Add(m.EmployeeId, m.IsChairman, Db(m.Role));
        }

        var recoveries = new DataTable();
        recoveries.Columns.Add("ItemVariantId", typeof(int));
        recoveries.Columns.Add("Qty", typeof(decimal));
        recoveries.Columns.Add("UnitPrice", typeof(decimal));
        recoveries.Columns.Add("Amount", typeof(decimal));
        foreach (var r in record.Recoveries)
        {
            recoveries.Rows.Add(r.ItemVariantId, r.Qty, r.UnitPrice, r.Amount);
        }

        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_InUseOperation_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, DocumentDate = Date(record.DocumentDate), record.Reason, record.Notes,
            record.RecoveryWarehouseId, record.RowVersion, Lines = lines.AsTableValuedParameter("fa.InUseOperationLineList"),
            Members = members.AsTableValuedParameter("fa.AssetDisposalMemberList"),
            Recoveries = recoveries.AsTableValuedParameter("fa.AssetDisposalRecoveryList"),
        }, ct)).ConfigureAwait(false);
        return new SavedInUseOperation(row.Id, row.RowVersion);
    }

    public async Task<PostedInUseOperation> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number,
        IReadOnlyDictionary<long, decimal> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        var table = new DataTable();
        table.Columns.Add("LineId", typeof(long));
        table.Columns.Add("Value", typeof(decimal));
        foreach (var (line, value) in values)
        {
            table.Rows.Add(line, value);
        }

        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseOperation_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number,
            Values = table.AsTableValuedParameter("fa.InUseOperationValueList"),
        }, ct)).ConfigureAwait(false);
        return await PostedAsync(grid).ConfigureAwait(false);
    }

    public async Task<SavedInUseOperation> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_InUseOperation_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedInUseOperation(row.Id, row.RowVersion);
    }

    public async Task<PostedInUseOperation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_InUseOperation_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct)).ConfigureAwait(false);
        return await PostedAsync(grid).ConfigureAwait(false);
    }

    public Task<byte[]> SetRecoveryAsync(int companyId, long id, int? stockDocumentId, string? stockNumber, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_InUseOperation_SetRecovery",
            new { CompanyId = companyId, Id = id, StockDocumentId = stockDocumentId, StockNumber = stockNumber }, ct));

    private static async Task<PostedInUseOperation> PostedAsync(SqlMapper.GridReader grid)
    {
        var positions = (await grid.ReadAsync<PositionRow>().ConfigureAwait(false)).ToList();
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedInUseOperation([.. positions.Select(p => new InUseOperationPosition(p.LineId, p.InUseRecordId, p.NewRecordId, p.ItemId, p.ItemName,
            p.IndividualNumber, p.FromEmployeeId, p.FromLocationId, p.FromCostCenterId, p.ToEmployeeId, p.ToLocationId, p.ToCostCenterId, p.Quantity, p.Value,
            p.Condition, p.Treatment, p.ChargeEmployeeId, p.ChargePartnerId, p.ChargeAmount, Date(p.DueDate), p.DecisionRef))], version);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static object Db(object? value) => value ?? DBNull.Value;

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, string TransactionCode, byte Kind, byte Status, string? Reason,
        int LineCount, decimal Quantity, decimal Value);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string? Behavior, byte Kind, string? Number, DateTime DocumentDate,
        byte Status, string? Reason, string? Notes, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber,
        DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, long InUseRecordId, int ItemId, string ItemCode, string ItemName, string UomCode,
        string? IndividualNumber, int? FromEmployeeId, string? FromEmployeeName, int? FromLocationId, string? FromLocationName, int? FromCostCenterId,
        decimal RecordQuantity, decimal RecordValue, decimal Quantity, decimal? Value, int? ToEmployeeId, string? ToEmployeeName, int? ToLocationId,
        string? ToLocationName, int? ToCostCenterId, string? ToCostCenterName, byte? Condition, long? NewRecordId, byte? Treatment, int? ChargeEmployeeId,
        string? ChargeEmployeeName, int? ChargePartnerId, string? ChargePartnerName, decimal? ChargeAmount, DateTime? DueDate, string? DecisionRef,
        string? Notes);

    private sealed record PositionRow(long LineId, long InUseRecordId, long? NewRecordId, int ItemId, string ItemName, string? IndividualNumber,
        int? FromEmployeeId, int? FromLocationId, int? FromCostCenterId, int? ToEmployeeId, int? ToLocationId, int? ToCostCenterId, decimal Quantity,
        decimal Value, byte? Condition, byte? Treatment, int? ChargeEmployeeId, int? ChargePartnerId, decimal? ChargeAmount, DateTime? DueDate,
        string? DecisionRef);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}

/// <summary>
/// Evidenta obiectelor de inventar in folosinta pentru concordanta C3 IN_USE (02.15 M6 9; pasul M6.3; zona 9, fara cheie): valoarea pozitiilor la data
/// fata de soldul contului rolului InventoryObjectInUse („8035”). Fara licenta Mijloacelor fixe nu raporteaza nimic.
/// </summary>
public sealed class InUseSubledgerBalanceProvider(IDbSession session, ILicenseInfo license) : ISubledgerBalanceProvider
{
    public byte Area => 9;

    public string AreaName => "Obiecte de inventar în folosință";

    public IReadOnlyList<string> LedgerRoles { get; } = ["InventoryObjectInUse"];

    public async Task<IReadOnlyList<SubledgerBalance>> GetBalancesAsync(int companyId, DateOnly asOf, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return [];
        }

        return [.. await session.Connection.QueryAsync<SubledgerBalance>(new CommandDefinition("fa.usp_InUseSubledger_Balance",
            new { CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false)];
    }
}
