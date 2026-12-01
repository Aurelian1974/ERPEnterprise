using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Infrastructure.Counting;

/// <summary>Finalizarea inventarului (02.05, S6 3.8, 3.9): documentele atasate, propunerile de depreciere, inceputul si sfarsitul finalizarii.</summary>
public sealed class InventoryFinalizeStore(IDbSession session) : IInventoryFinalizeStore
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

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public Task<InventoryCountSaved> SetFileAsync(int companyId, long id, byte kind, int attachmentId, int userId, CancellationToken ct) =>
        Translated(async () => await session.Connection.QuerySingleAsync<SavedRow>(Command("inv.usp_InventoryCount_SetFile",
            new { CompanyId = companyId, Id = id, Kind = kind, AttachmentId = attachmentId, UserId = userId }, ct)).ConfigureAwait(false) is var r
            ? new InventoryCountSaved(r.Id, r.Number, r.RowVersion)
            : throw new InvalidOperationException());

    public Task<DifferenceSettled> SetDepreciationAsync(int companyId, long countId, long id, bool isProposal, decimal? pct, string? reason, int userId,
        CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<DifferenceSettled>(Command("inv.usp_InventoryDifference_SetDepreciation", new
        {
            CompanyId = companyId, InventoryCountId = countId, Id = id, IsProposal = isProposal, Pct = pct, Reason = reason, UserId = userId,
        }, ct)));

    public Task<FinalizePlan> BeginAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        Translated(async () =>
        {
            using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_InventoryCount_FinalizeBegin",
                new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
            var h = await grid.ReadSingleAsync<HeaderRow>().ConfigureAwait(false);
            var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false))
                .Select(l => new FinalizeLine(l.Id, l.ItemVariantId, l.LotId, l.NewLotCode, Date(l.NewExpiryDate), l.SerialId, l.DiffQty, l.UnitCost, l.CompensatedQty,
                    l.LotCorrectionQty, l.ShrinkageQty, l.ChargeableQty, l.NonChargeableQty))
                .ToList();
            var corrections = (await grid.ReadAsync<CorrectionRow>().ConfigureAwait(false))
                .Select(c => new FinalizeLotCorrection(c.Id, c.ItemVariantId, c.FromLotId, c.ToLotId, c.NewLotCode, Date(c.NewExpiryDate), c.Qty))
                .ToList();
            var reasons = (await grid.ReadAsync<(string Code, int Id)>().ConfigureAwait(false)).ToDictionary(r => r.Code, r => r.Id, StringComparer.Ordinal);
            return new FinalizePlan(new FinalizeHeader(h.Id, h.Number, h.WarehouseId, h.WarehouseKind, h.DepotId, DateOnly.FromDateTime(h.ReferenceDate),
                (InventoryCountType)h.CountType, h.HandoverId), lines, corrections, reasons);
        });

    public Task LinkLotChangeAsync(int companyId, int lotChangeId, long countId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition(
            "UPDATE inv.LotChange SET InventoryCountId = @CountId WHERE Id = @Id AND CompanyId = @CompanyId AND InventoryCountId IS NULL;",
            new { CountId = countId, Id = lotChangeId, CompanyId = companyId }, session.Transaction, cancellationToken: ct));

    public Task<FinalizeResult> EndAsync(int companyId, long id, string? differenceNumber, DateOnly accountingDate, int? lotChangeId,
        IReadOnlyList<(long DifferenceId, long MovementId)> movements, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("InventoryDifferenceId", typeof(long));
        table.Columns.Add("MovementId", typeof(long));
        foreach (var (differenceId, movementId) in movements.Distinct())
        {
            table.Rows.Add(differenceId, movementId);
        }

        return Translated(async () =>
        {
            using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_InventoryCount_FinalizeEnd", new
            {
                CompanyId = companyId, Id = id, DifferenceNumber = differenceNumber, AccountingDate = accountingDate.ToDateTime(TimeOnly.MinValue),
                LotChangeId = lotChangeId, Movements = table.AsTableValuedParameter("inv.tt_DifferenceMovement"), UserId = userId,
            }, ct)).ConfigureAwait(false);
            var head = await grid.ReadSingleAsync<EndRow>().ConfigureAwait(false);
            var depreciation = (await grid.ReadAsync<DepreciationRow>().ConfigureAwait(false))
                .Select(d => new DepreciationProposalLine(d.ItemVariantId, d.VariantCode, d.LotId, d.LotCode, d.CkuCode, d.CountedQty, d.Value,
                    d.DepreciationPct ?? 0, d.DepreciationReason ?? string.Empty))
                .ToList();
            return new FinalizeResult(head.Id, head.Number, head.RowVersion, depreciation);
        });
    }

    private sealed record SavedRow(long Id, string Number, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string Number, int WarehouseId, byte WarehouseKind, int? DepotId, DateTime ReferenceDate, byte CountType,
        int? HandoverId);

    private sealed record LineRow(long Id, int ItemVariantId, int? LotId, string? NewLotCode, DateTime? NewExpiryDate, int? SerialId, decimal DiffQty,
        decimal UnitCost, decimal CompensatedQty, decimal LotCorrectionQty, decimal ShrinkageQty, decimal ChargeableQty, decimal NonChargeableQty);

    private sealed record CorrectionRow(int Id, int ItemVariantId, int FromLotId, int? ToLotId, string? NewLotCode, DateTime? NewExpiryDate, decimal Qty);

    private sealed record EndRow(long Id, string Number, byte[] RowVersion, int? HandoverId);

    private sealed record DepreciationRow(long Id, int ItemVariantId, string VariantCode, int? LotId, string? LotCode, string? CkuCode, decimal CountedQty,
        decimal UnitCost, decimal Value, decimal? DepreciationPct, string? DepreciationReason);
}
