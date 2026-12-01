using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Reservations;
using Microsoft.Data.SqlClient;
using static Erp.Inventory.Infrastructure.Movements.StockMovementStore;

namespace Erp.Inventory.Infrastructure.Reservations;

/// <summary>
/// Rezervarile (NET-06): inv.usp_Reservation_Upsert, _Release, _Consume, in tranzactia apelantului. Portul de stoc e apelat si din afara pipeline-ului
/// comenzilor, deci codurile THROW ale Stocurilor se traduc aici (NET-09).
/// </summary>
public sealed class ReservationStore(IDbSession session) : IReservationStore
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

    public Task<IReadOnlyList<ReservationChange>> UpsertAsync(ReservationRequest request, string? reason, int userId, CancellationToken ct) =>
        Translated<IReadOnlyList<ReservationChange>>(async () => (await session.Connection.QueryAsync<ReservationChange>(new CommandDefinition(
            "inv.usp_Reservation_Upsert", new
            {
                request.CompanyId, request.SourceModule, request.SourceDocumentType, request.SourceDocumentId, request.SourceLineId, request.DepotId,
                request.WarehouseId, request.ItemVariantId, request.LotId, request.SerialId, request.QtyBase, Kind = (byte)request.Kind, request.PartnerId,
                RequiredDate = request.RequiredDate.ToDateTime(TimeOnly.MinValue), request.Priority, request.ExpiresAt, request.AllowWaiting,
                Reason = reason, UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());

    public Task<IReadOnlyList<ReservationChange>> ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, string? note,
        int userId, CancellationToken ct) =>
        Translated<IReadOnlyList<ReservationChange>>(async () => (await session.Connection.QueryAsync<ReservationChange>(new CommandDefinition(
            "inv.usp_Reservation_Release", new
            {
                CompanyId = companyId, SourceModule = sourceModule, SourceLineId = sourceLineId, ReleaseReason = (byte)reason, Reason = note, UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());

    public Task<IReadOnlyList<UncoveredReservation>> ConsumeAsync(int companyId, string sourceModule, string sourceDocumentType, long sourceDocumentId,
        bool isExternalFact, IReadOnlyList<ReservationMove> moves, int userId, CancellationToken ct)
    {
        var table = Table(("RowNo", typeof(int)), ("WarehouseId", typeof(int)), ("DepotId", typeof(int)), ("ItemVariantId", typeof(int)), ("LotId", typeof(int)),
            ("SerialId", typeof(int)), ("QtyBase", typeof(decimal)), ("IsReversal", typeof(bool)), ("ConsumesSourceLineId", typeof(long)));
        var row = 0;
        foreach (var m in moves)
        {
            table.Rows.Add(++row, m.WarehouseId, Db(m.DepotId), m.ItemVariantId, Db(m.LotId), Db(m.SerialId), m.QtyBase, m.IsReversal, Db(m.ConsumesSourceLineId));
        }

        return Translated<IReadOnlyList<UncoveredReservation>>(async () => (await session.Connection.QueryAsync<UncoveredReservation>(new CommandDefinition(
            "inv.usp_Reservation_Consume", new
            {
                CompanyId = companyId, SourceModule = sourceModule, SourceDocumentType = sourceDocumentType, SourceDocumentId = sourceDocumentId,
                IsExternalFact = isExternalFact, Moves = table.AsTableValuedParameter("inv.tt_ReservationMove"), UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());
    }
}
