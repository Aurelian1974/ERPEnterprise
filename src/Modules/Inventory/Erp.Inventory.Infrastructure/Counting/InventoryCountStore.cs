using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Domain;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Infrastructure.Counting;

/// <summary>
/// Inventarele (02.05, S6): ciorna, comisia, pornirea, numararea pe liste, renumararea, inchiderea numararii, anularea si citirile lor
/// (inv.usp_InventoryCount_*, inv.usp_InventoryCommission_Save, inv.usp_InventoryCountLine_Record, inv.usp_InventoryList_*, inv.usp_InventoryDifference_List).
/// </summary>
public sealed class InventoryCountStore(IDbSession session) : IInventoryCountStore, IInventoryCountQuery
{
    private static readonly InventorySqlErrors Errors = new();

    private static async Task<T> Translated<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (SqlException e) when (Errors.Errors.TryGetValue(e.Number, out var error))
        {
            throw new ErpException(error.Kind, error.Code, e.Message, e);
        }
    }

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private Task<InventoryCountSaved> SavedAsync(string procedure, object parameters, CancellationToken ct) =>
        Translated(async () => await session.Connection.QuerySingleAsync<SavedRow>(Command(procedure, parameters, ct)).ConfigureAwait(false) is var r
            ? new InventoryCountSaved(r.Id, r.Number, r.RowVersion)
            : throw new InvalidOperationException());

    public Task<InventoryCountSaved> SaveAsync(int companyId, SaveInventoryCount command, int userId, CancellationToken ct)
    {
        var scope = new DataTable();
        scope.Columns.Add("RowNo", typeof(int));
        scope.Columns.Add("ItemGroupId", typeof(int));
        scope.Columns.Add("ItemVariantId", typeof(int));
        scope.Columns.Add("BinPrefix", typeof(string));
        var row = 0;
        foreach (var s in command.Scope)
        {
            scope.Rows.Add(++row, (object?)s.ItemGroupId ?? DBNull.Value, (object?)s.ItemVariantId ?? DBNull.Value,
                string.IsNullOrWhiteSpace(s.BinPrefix) ? DBNull.Value : s.BinPrefix.Trim());
        }

        return SavedAsync("inv.usp_InventoryCount_Save", new
        {
            CompanyId = companyId, command.Id, command.WarehouseId, command.DepotId, CountType = (byte)command.CountType, command.ScopeKind,
            FreezeMode = (byte?)command.FreezeMode, command.IsBlind, DecisionNo = string.IsNullOrWhiteSpace(command.DecisionNo) ? null : command.DecisionNo.Trim(),
            DecisionDate = Date(command.DecisionDate), command.HandoverId, Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            Scope = scope.AsTableValuedParameter("inv.tt_InventoryScope"), command.RowVersion, UserId = userId,
        }, ct);
    }

    public Task<InventoryCountSaved> SaveCommissionAsync(int companyId, long id, IReadOnlyList<CommissionMemberInput> members, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("EmployeeId", typeof(int));
        table.Columns.Add("Role", typeof(byte));
        foreach (var m in members)
        {
            table.Rows.Add(m.EmployeeId, m.Role);
        }

        return SavedAsync("inv.usp_InventoryCommission_Save", new
        {
            CompanyId = companyId, InventoryCountId = id, Members = table.AsTableValuedParameter("inv.tt_CommissionMember"), UserId = userId,
        }, ct);
    }

    public Task<CountStarted> StartAsync(int companyId, long id, byte[] rowVersion, string? declaration, int userId, CancellationToken ct) =>
        Translated(async () =>
        {
            using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_InventoryCount_Start", new
            {
                CompanyId = companyId, Id = id, RowVersion = rowVersion, StartDeclaration = string.IsNullOrWhiteSpace(declaration) ? null : declaration, UserId = userId,
            }, ct)).ConfigureAwait(false);
            var head = await grid.ReadSingleAsync<StartedRow>().ConfigureAwait(false);
            var variants = (await grid.ReadAsync<int>().ConfigureAwait(false)).ToList();
            return new CountStarted(head.Id, head.Number, head.RowVersion, head.WarehouseId, (InventoryCountType)head.CountType, head.ReferenceAt,
                (CountFreezeMode)head.FreezeMode, head.SnapshotKeys, head.Lists, variants);
        });

    public Task<CountLineRecorded> RecordAsync(int companyId, CountLineInput line, int userId, CancellationToken ct) =>
        Translated(async () =>
        {
            var r = await session.Connection.QuerySingleAsync<RecordedRow>(Command("inv.usp_InventoryCountLine_Record", new
            {
                CompanyId = companyId, line.InventoryCountId, line.ListNo, line.ClientLineId, line.Round, line.ItemVariantId, line.LotId, line.LotCode,
                ExpiryDate = Date(line.ExpiryDate), line.ConfirmNewExpiry, line.SerialId, line.SerialNo, line.UomId, line.Qty, line.IsZeroConfirmed, line.BinCode,
                UserId = userId,
            }, ct)).ConfigureAwait(false);
            return new CountLineRecorded(r.Id, r.InventoryListId, r.Round, r.ItemVariantId, r.LotId, r.NewLotCode, Date(r.NewExpiryDate), r.SerialId,
                Quantity.Format(r.QtyBase), r.IsZeroConfirmed, r.IsForeignSerial, r.Replayed);
        });

    public Task<int> RequestRecountAsync(int companyId, RequestRecount command, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<int>(Command("inv.usp_InventoryCount_RequestRecount", new
        {
            CompanyId = companyId, command.InventoryCountId, command.ItemVariantId, command.LotId, command.SerialId,
            BinCode = string.IsNullOrWhiteSpace(command.BinCode) ? null : command.BinCode.Trim(), command.ListNo, command.Round,
            Reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim(), UserId = userId,
        }, ct)));

    public Task CloseListAsync(int companyId, long id, int listNo, bool reopen, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.ExecuteAsync(Command("inv.usp_InventoryList_Close",
            new { CompanyId = companyId, InventoryCountId = id, ListNo = listNo, Reopen = reopen, UserId = userId }, ct)));

    public Task<CountingClosed> CloseCountingAsync(int companyId, long id, byte[] rowVersion, int userId, CancellationToken ct) =>
        Translated(async () =>
        {
            var r = await session.Connection.QuerySingleAsync<ClosedRow>(Command("inv.usp_InventoryCount_CloseCounting",
                new { CompanyId = companyId, Id = id, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false);
            return new CountingClosed(r.Id, r.Number, r.RowVersion, r.WarehouseId, r.DifferenceLines, Quantity.Format(r.PlusValue), Quantity.Format(r.MinusValue));
        });

    public Task<InventoryCountSaved> CancelAsync(int companyId, long id, byte[] rowVersion, string reason, int userId, CancellationToken ct) =>
        SavedAsync("inv.usp_InventoryCount_Cancel", new { CompanyId = companyId, Id = id, RowVersion = rowVersion, Reason = reason, UserId = userId }, ct);

    public async Task<IReadOnlyList<InventoryCountItemDto>> ListAsync(int companyId, int? warehouseId, bool openOnly, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ItemRow>(Command("inv.usp_InventoryCount_List",
            new { CompanyId = companyId, WarehouseId = warehouseId, OpenOnly = openOnly }, ct)).ConfigureAwait(false))
        .Select(r => new InventoryCountItemDto(r.Id, r.Uid, r.Number, r.WarehouseId, r.WarehouseCode, (InventoryCountType)r.CountType, r.ScopeKind,
            (CountFreezeMode)r.FreezeMode, r.IsBlind, r.ReferenceAt, (InventoryCountStatus)r.Status, r.CreatedAt, r.BookKeys, r.CountedKeys)
        {
            WarehouseDimensionId = r.WarehouseDimensionId,
        })
        .ToList();

    public async Task<InventoryCountDto?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_InventoryCount_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeadRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var commission = (await grid.ReadAsync<CommissionMemberDto>().ConfigureAwait(false)).ToList();
        var scope = (await grid.ReadAsync<InventoryScopeDto>().ConfigureAwait(false)).ToList();
        var lists = (await grid.ReadAsync<InventoryListDto>().ConfigureAwait(false)).ToList();
        return new InventoryCountDto(h.Id, h.Uid, h.Number, h.WarehouseId, h.WarehouseCode, h.WarehouseName, h.DepotId, (InventoryCountType)h.CountType, h.ScopeKind,
            (CountFreezeMode)h.FreezeMode, h.IsBlind, h.DecisionNo, Date(h.DecisionDate), h.HandoverId, h.PreviousCountId, h.ReferenceAt,
            (InventoryCountStatus)h.Status, h.StartedAt, h.CountingClosedAt, h.StartDeclaration, h.Notes, h.DecisionFileId, h.MinutesFileId, h.DifferenceNumber,
            Date(h.AccountingDate), h.FinalizedAt, h.RowVersion, commission, scope, lists)
        {
            WarehouseDimensionId = h.WarehouseDimensionId,
        };
    }

    public async Task<IReadOnlyList<InventoryListLineDto>> ListLinesAsync(int companyId, long id, int listNo, bool showBook, CancellationToken ct) =>
        (await session.Connection.QueryAsync<LineRow>(Command("inv.usp_InventoryList_Lines",
            new { CompanyId = companyId, InventoryCountId = id, ListNo = listNo, ShowBook = showBook }, ct)).ConfigureAwait(false))
        .Select(l => new InventoryListLineDto(l.ItemVariantId, l.VariantCode, l.VariantName, l.BaseUomCode, l.LotId, l.LotCode, l.CkuCode, Date(l.ExpiryDate),
            l.NewLotCode, Date(l.NewExpiryDate), l.SerialId, l.SerialNo, l.BinCode, l.InSnapshot, Quantity.Format(l.BookQty), Quantity.Format(l.R1),
            Quantity.Format(l.R2), Quantity.Format(l.R3), l.IsCounted, l.RecountRound, Quantity.Format(l.FinalQty), l.IsForeignSerial, l.ForeignWarehouseCode,
            Quantity.Format(l.UnitCost)))
        .ToList();

    public async Task<IReadOnlyList<InventoryDifferenceDto>> DifferencesAsync(int companyId, long id, bool nonZeroOnly, CancellationToken ct) =>
        (await session.Connection.QueryAsync<DifferenceRow>(Command("inv.usp_InventoryDifference_List",
            new { CompanyId = companyId, InventoryCountId = id, NonZeroOnly = nonZeroOnly }, ct)).ConfigureAwait(false))
        .Select(d => new InventoryDifferenceDto(d.Id, d.ItemVariantId, d.VariantCode, d.VariantName, d.LotId, d.LotCode, Date(d.ExpiryDate), d.NewLotCode,
            Date(d.NewExpiryDate), d.SerialId, d.SerialNo, d.BinCode, Quantity.Format(d.BookQty), Quantity.Format(d.CountedQty), Quantity.Format(d.DiffQty),
            Quantity.Format(d.UnitCost), Quantity.Format(d.DiffValue), d.IsForeignSerial, Quantity.Format(d.ShrinkageQty), Quantity.Format(d.CompensatedQty),
            Quantity.Format(d.LotCorrectionQty), Quantity.Format(d.ChargeableQty), Quantity.Format(d.NonChargeableQty), d.NonChargeableReason,
            Quantity.Format(d.ReplacementPrice), Quantity.Format(d.UnsettledQty), d.IsDepreciationProposal, Quantity.Format(d.DepreciationPct),
            d.DepreciationReason, d.RowVersion))
        .ToList();

    public Task<bool> IsKeyFrozenAsync(int warehouseId, int itemVariantId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<bool>(Command("inv.usp_InventoryCount_IsKeyFrozen", new { WarehouseId = warehouseId, ItemVariantId = itemVariantId }, ct));

    public async Task<IReadOnlyList<OpenCountDto>> GetOpenCountsAsync(int companyId, int? warehouseId, CancellationToken ct) =>
        (await ListAsync(companyId, warehouseId, true, ct).ConfigureAwait(false))
        .Select(c => new OpenCountDto(c.Id, c.Number, c.WarehouseId, c.CountType, c.ReferenceAt, c.FreezeMode, c.Status))
        .ToList();

    private sealed record SavedRow(long Id, string Number, byte[] RowVersion);

    private sealed record StartedRow(long Id, string Number, byte[] RowVersion, int WarehouseId, byte CountType, DateTime ReferenceAt, byte FreezeMode,
        int SnapshotKeys, int Lists);

    private sealed record RecordedRow(long Id, int InventoryListId, byte Round, int ItemVariantId, int? LotId, string? NewLotCode, DateTime? NewExpiryDate,
        int? SerialId, decimal QtyBase, bool IsZeroConfirmed, bool IsForeignSerial, bool Replayed);

    private sealed record ClosedRow(long Id, string Number, byte[] RowVersion, int WarehouseId, int DifferenceLines, decimal PlusValue, decimal MinusValue);

    private sealed record ItemRow(long Id, Guid Uid, string Number, int WarehouseId, string WarehouseCode, int WarehouseDimensionId, byte CountType, byte ScopeKind,
        byte FreezeMode, bool IsBlind, DateTime? ReferenceAt, byte Status, DateTime CreatedAt, int BookKeys, int CountedKeys);

    private sealed record HeadRow(long Id, Guid Uid, string Number, int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId,
        int? DepotId, byte CountType, byte ScopeKind, byte FreezeMode, bool IsBlind, string? DecisionNo, DateTime? DecisionDate, int? HandoverId,
        long? PreviousCountId, DateTime? ReferenceAt, byte Status, DateTime? StartedAt, DateTime? CountingClosedAt, string? StartDeclaration, string? Notes,
        int? DecisionFileId, int? MinutesFileId, string? DifferenceNumber, DateTime? AccountingDate, DateTime? FinalizedAt, byte[] RowVersion);

    private sealed record LineRow(int ItemVariantId, string VariantCode, string VariantName, string? BaseUomCode, int? LotId, string? LotCode, string? CkuCode,
        DateTime? ExpiryDate, string? NewLotCode, DateTime? NewExpiryDate, int? SerialId, string? SerialNo, string? BinCode, bool InSnapshot, decimal? BookQty,
        decimal? R1, decimal? R2, decimal? R3, bool IsCounted, byte? RecountRound, decimal? FinalQty, bool IsForeignSerial, string? ForeignWarehouseCode,
        decimal? UnitCost);

    private sealed record DifferenceRow(long Id, int ItemVariantId, string VariantCode, string VariantName, int? LotId, string? LotCode, DateTime? ExpiryDate,
        string? NewLotCode, DateTime? NewExpiryDate, int? SerialId, string? SerialNo, string? BinCode, decimal BookQty, decimal CountedQty, decimal DiffQty,
        decimal UnitCost, decimal DiffValue, bool IsForeignSerial, decimal ShrinkageQty, decimal CompensatedQty, decimal LotCorrectionQty, decimal ChargeableQty,
        decimal NonChargeableQty, string? NonChargeableReason, decimal ReplacementPrice, decimal UnsettledQty, bool IsDepreciationProposal,
        decimal? DepreciationPct, string? DepreciationReason, byte[] RowVersion);
}
