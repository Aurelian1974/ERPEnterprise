using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    private static DataTable Keys(IEnumerable<StockKeyRef> keys)
    {
        var table = Table(("WarehouseId", typeof(int)), ("DepotKey", typeof(int)), ("ItemVariantId", typeof(int)));
        foreach (var k in keys.Distinct())
        {
            table.Rows.Add(k.WarehouseId, k.DepotKey, k.ItemVariantId);
        }

        return table;
    }

    private static string? Text(string text) => text.Length > 400 ? text[..400] : text;

    public Task<IReadOnlyList<AllocatedReservation>> AllocateAsync(int companyId, IReadOnlyCollection<StockKeyRef> keys, int? warehouseId, long? reservationId,
        bool manual, AllocationTrigger trigger, int userId, CancellationToken ct) =>
        Translated<IReadOnlyList<AllocatedReservation>>(async () => (await session.Connection.QueryAsync<AllocatedReservation>(new CommandDefinition(
            "inv.usp_Reservation_AllocateWaiting", new
            {
                CompanyId = companyId, Keys = Keys(keys).AsTableValuedParameter("inv.tt_StockKey"), WarehouseId = warehouseId, ReservationId = reservationId,
                Manual = manual, TriggerType = trigger.Type, TriggerId = trigger.Id, Reason = Text(trigger.Text), UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());

    public Task<IReadOnlyList<UncoveredReservation>> UncoverAsync(IReadOnlyCollection<StockKeyRef> keys, AllocationTrigger trigger, int userId,
        CancellationToken ct) =>
        Translated<IReadOnlyList<UncoveredReservation>>(async () => (await session.Connection.QueryAsync<UncoveredReservation>(new CommandDefinition(
            "inv.usp_Reservation_Uncover", new
            {
                Keys = Keys(keys).AsTableValuedParameter("inv.tt_StockKey"), SourceDocumentType = trigger.Type, SourceDocumentId = trigger.Id,
                Reason = Text(trigger.Text), UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());

    public async Task<IReadOnlyList<StockKeyRef>> LotKeysAsync(int lotId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StockKeyRef>(new CommandDefinition("""
            SELECT DISTINCT WarehouseId, DepotKey, ItemVariantId FROM inv.Stock WHERE LotId = @LotId AND (QtyOnHand <> 0 OR ReservedQty <> 0);
            """, new { LotId = lotId }, session.Transaction, cancellationToken: ct)).ConfigureAwait(false)).ToList();

    public async Task<(IReadOnlyList<ReservationChange> Expired, IReadOnlyList<ReservationExpiryLine> Warnings)> ExpireScanAsync(int companyId, DateTime nowUtc,
        int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("inv.usp_Reservation_ExpireScan",
            new { CompanyId = companyId, Now = nowUtc, UserId = userId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct))
            .ConfigureAwait(false);
        var expired = (await grid.ReadAsync<ReservationChange>().ConfigureAwait(false)).ToList();
        var warnings = (await grid.ReadAsync<ReservationExpiryLine>().ConfigureAwait(false)).ToList();
        return (expired, warnings);
    }

    public Task<IReadOnlyList<PartnerReservationRuleDto>> SaveRuleAsync(int companyId, int partnerId, short? expiryDays, byte? priority, int userId,
        CancellationToken ct) =>
        Translated<IReadOnlyList<PartnerReservationRuleDto>>(async () => (await session.Connection.QueryAsync<PartnerReservationRuleDto>(new CommandDefinition(
            "inv.usp_PartnerReservationRule_Save", new { CompanyId = companyId, PartnerId = partnerId, ExpiryDays = expiryDays, Priority = priority, UserId = userId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList());
}

/// <summary>
/// Jobul orar al rezervarilor (02.05, S5 3.2; la minutul 10 al fiecarei ore): pentru fiecare firma initializata in Stocuri, comanda
/// ScanReservationExpiry in contextul de sistem, in tranzactia proprie.
/// </summary>
public sealed class ReservationExpiryJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReservationExpiryJob> log)
{
    public const string JobId = "inv-reservation-expiry";

    public const string Schedule = "10 * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM inv.StockSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var expired = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            expired += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>()
                .Send(new ScanReservationExpiry(time.GetUtcNow().UtcDateTime), ct).ConfigureAwait(false);
        }

        if (expired > 0)
        {
            log.LogInformation("Expirarea rezervărilor: {Count} rezervări expirate.", expired);
        }

        return expired;
    }
}
