using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Infrastructure.Reservations;

/// <summary>
/// Listele, fisa, disponibilul pe gestiuni si schimbarile interne ale rezervarilor (inv.usp_Reservation_List, _Get, _Change, _TakeOver,
/// inv.usp_Availability_Get); cantitatile se formateaza ca text (Quantity.Format).
/// </summary>
public sealed class ReservationQueries(IDbSession session) : IReservationQueries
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

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public async Task<IReadOnlyList<ReservationItemDto>> ListAsync(int companyId, int? warehouseId, int? itemVariantId, int? partnerId, ReservationStatus? status,
        bool openOnly, bool waitingOnly, CancellationToken ct) =>
        (await session.Connection.QueryAsync<Row>(Command("inv.usp_Reservation_List", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, ItemVariantId = itemVariantId, PartnerId = partnerId, Status = (byte?)status, OpenOnly = openOnly,
            WaitingOnly = waitingOnly,
        }, ct)).ConfigureAwait(false)).Select(Map).ToList();

    public async Task<ReservationDetailDto?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_Reservation_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var head = await grid.ReadSingleOrDefaultAsync<Row>().ConfigureAwait(false);
        if (head is null)
        {
            return null;
        }

        var log = (await grid.ReadAsync<LogRow>().ConfigureAwait(false))
            .Select(l => new ReservationLogDto(l.Id, l.CreatedAt, l.Action, Quantity.Format(l.QtyDelta), Quantity.Format(l.QtyReserved), Quantity.Format(l.QtyWaiting),
                Quantity.Format(l.QtyConsumed), (ReservationStatus)l.Status, l.RelatedReservationId, l.SourceDocumentType, l.SourceDocumentId, l.Reason, l.UserName))
            .ToList();
        return new ReservationDetailDto(Map(head), log);
    }

    public async Task<IReadOnlyList<AvailabilityRowDto>> AvailabilityAsync(int companyId, int itemVariantId, int? depotId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AvailabilityRow>(Command("inv.usp_Availability_Get",
            new { CompanyId = companyId, ItemVariantId = itemVariantId, DepotId = depotId }, ct)).ConfigureAwait(false))
        .Select(a => new AvailabilityRowDto(a.WarehouseId, a.WarehouseCode, a.WarehouseName, a.DepotId, a.IsBlocked, Quantity.Format(a.OnHand),
            Quantity.Format(a.Unavailable), Quantity.Format(a.Reserved), Quantity.Format(a.Available), Quantity.Format(a.Waiting), Quantity.Format(a.InTransitIn))
        {
            WarehouseDimensionId = a.WarehouseDimensionId,
        })
        .ToList();

    public Task<long> NextManualLineAsync(CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(new CommandDefinition("SELECT NEXT VALUE FOR inv.seq_ManualReservation;", transaction: session.Transaction,
            cancellationToken: ct));

    public Task<ReservationChange> ChangeAsync(int companyId, long id, byte action, DateTime? expiresAt, byte? priority, string? reason, byte[] rowVersion,
        int userId, CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<ReservationChange>(Command("inv.usp_Reservation_Change", new
        {
            CompanyId = companyId, Id = id, Action = action, ExpiresAt = expiresAt, Priority = priority, Reason = reason, RowVersion = rowVersion, UserId = userId,
        }, ct)));

    public Task<(ReservationChange Source, ReservationChange Target, string? TakenBy)> TakeOverAsync(int companyId, long sourceId, long targetId, decimal qty,
        string reason, int userId, CancellationToken ct) =>
        Translated(async () =>
        {
            using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_Reservation_TakeOver", new
            {
                CompanyId = companyId, SourceId = sourceId, TargetId = targetId, Qty = qty, Reason = reason, UserId = userId,
            }, ct)).ConfigureAwait(false);
            var rows = (await grid.ReadAsync<ReservationChange>().ConfigureAwait(false)).ToList();
            var takenBy = await grid.ReadSingleOrDefaultAsync<string?>().ConfigureAwait(false);
            return (rows[0], rows[1], takenBy);
        });

    private static ReservationItemDto Map(Row r) =>
        new(r.Id, (ReservationKind)r.Kind, (ReservationStatus)r.Status, r.WarehouseId, r.WarehouseCode, r.DepotId, r.ItemVariantId, r.VariantCode, r.VariantName,
            r.LotId, r.LotCode, r.SerialId, r.SerialNo, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.PartnerId, r.PartnerName,
            DateOnly.FromDateTime(r.RequiredDate), r.Priority, Quantity.Format(r.QtyRequested), Quantity.Format(r.QtyReserved), Quantity.Format(r.QtyWaiting),
            Quantity.Format(r.QtyConsumed), r.ExpiresAt, r.CreatedAt, r.Reason, r.RowVersion)
        {
            WarehouseDimensionId = r.WarehouseDimensionId,
        };

    private sealed record Row(long Id, byte Kind, byte Status, int WarehouseId, string WarehouseCode, int WarehouseDimensionId, int? DepotId, int ItemVariantId,
        string VariantCode, string VariantName, int? LotId, string? LotCode, int? SerialId, string? SerialNo, string SourceModule, string SourceDocumentType,
        long SourceDocumentId, long SourceLineId, int? PartnerId, string? PartnerName, DateTime RequiredDate, byte Priority, decimal QtyRequested,
        decimal QtyReserved, decimal QtyWaiting, decimal QtyConsumed, DateTime? ExpiresAt, DateTime CreatedAt, string? Reason, byte[] RowVersion);

    private sealed record LogRow(long Id, DateTime CreatedAt, byte Action, decimal QtyDelta, decimal QtyReserved, decimal QtyWaiting, decimal QtyConsumed,
        byte Status, long? RelatedReservationId, string? SourceDocumentType, long? SourceDocumentId, string? Reason, string? UserName);

    private sealed record AvailabilityRow(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int? DepotId, bool IsBlocked,
        decimal OnHand, decimal Unavailable, decimal Reserved, decimal Available, decimal Waiting, decimal InTransitIn);
}
