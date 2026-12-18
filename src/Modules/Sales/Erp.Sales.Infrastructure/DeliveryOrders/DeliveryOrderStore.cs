using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;
using Erp.Sales.Infrastructure.Orders;

namespace Erp.Sales.Infrastructure.DeliveryOrders;

/// <summary>Dispozitiile de livrare prin sales.usp_DeliveryOrder_* (V4 3.1): antetul si liniile ca JSON, alegerile pe loturi.</summary>
public sealed class DeliveryOrderStore(IDbSession session) : IDeliveryOrderStore
{
    public async Task<IReadOnlyList<DeliveryOrderRow>> ListAsync(int companyId, GetDeliveryOrders query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return [.. (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_DeliveryOrder_List", new
        {
            CompanyId = companyId, Status = (byte?)query.Status, query.WarehouseId, PlannedDate = Day(query.PlannedDate),
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
        }, ct)).ConfigureAwait(false)).Select(r => new DeliveryOrderRow(r.Id, r.Number, Of(r.DocDate), r.WarehouseId, Of(r.PlannedDate), r.DeliveryPlanId,
            r.AssignedToUserId, r.AssignedToName, r.Priority, (DeliveryOrderStatus)r.Status, r.NeedsRework, r.OrderChanged, r.GrossWeightKg, r.LineCount,
            r.CustomerCount, r.QtyRequested, r.QtyPicked))];
    }

    public async Task<DeliveryOrderDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryOrder_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new DeliveryOrderHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TransactionTypeId, h.TransactionCode, h.WarehouseId, h.DepotId, Of(h.PlannedDate),
            h.DeliveryPlanId, h.DeliveryPlanNumber, h.AssignedToUserId, h.AssignedToName, h.Priority, (DeliveryOrderStatus)h.Status, h.PackagesCount,
            h.PalletsCount, h.GrossWeightKg, h.VolumeM3, h.NoteToWarehouse, h.NeedsRework, h.OrderChanged, h.ReleasedAt, h.CompletedAt, h.CreatedAt, h.CreatedBy,
            h.CreatedByName, h.RowVersion);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new DeliveryOrderLineDto(l.Id, l.LineNo, l.SalesOrderLineId,
            l.SalesOrderId, l.SalesOrderNumber, l.PartnerId, l.PartnerName, l.DeliveryPointId, l.ItemVariantId, l.VariantCode, l.VariantName, l.IsStockable,
            l.UomCode, l.QtyRequested, l.QtyPicked, l.DifferenceReasonId, l.MinShelfLifeDays, l.GrossWeightKg, l.DeliveredQtyBase, l.DraftNoteQtyBase)).ToList();
        var picks = (await grid.ReadAsync<PickRow>().ConfigureAwait(false)).Select(p => new DeliveryOrderPickDto(p.Id, p.LineId, p.LotId, p.SerialId, p.LotCode,
            Dates.Of(p.ExpiryDate), p.QtyProposed, p.QtyPicked, p.LotOverrideReason, p.PickedBy, p.PickedAt, p.DeliveredQtyBase)).ToList();
        return new DeliveryOrderDetail(header, lines, picks);
    }

    public async Task<DeliveryOrderWritten> SaveAsync(int companyId, DeliveryOrderSave save, IReadOnlyList<DeliveryOrderLineSave>? lines, byte[]? rowVersion,
        int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryOrder_Save", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(save), Lines = lines is null ? null : JsonSerializer.Serialize(lines), RowVersion = rowVersion,
            UserId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(l => l.LineNo, l => l.Id);
        return new DeliveryOrderWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task<byte[]> SetStatusAsync(int companyId, long id, IReadOnlyCollection<DeliveryOrderStatus> from, DeliveryOrderStatus to, byte[]? rowVersion,
        int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_DeliveryOrder_SetStatus", new
        {
            CompanyId = companyId, Id = id, From = JsonSerializer.Serialize(from.Select(s => (byte)s)), To = (byte)to, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<DeliveryPickRow>> WritePicksAsync(int companyId, long id, IReadOnlyList<DeliveryPickLineWrite> lines,
        IReadOnlyList<DeliveryPickWrite> picks, int userId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<PickWrittenRow>(Command("sales.usp_DeliveryOrder_WritePicks", new
        {
            CompanyId = companyId, Id = id, Lines = JsonSerializer.Serialize(lines), Picks = JsonSerializer.Serialize(picks), UserId = userId,
        }, ct)).ConfigureAwait(false)).Select(p => new DeliveryPickRow(p.Id, p.LineId, p.LotId, p.SerialId, p.LotCode, Dates.Of(p.ExpiryDate), p.QtyProposed,
            p.QtyPicked))];

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_DeliveryOrder_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<long>> CloseOrderRestAsync(int companyId, IReadOnlyList<OrderLineRestClose> lines, int userId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ClosedRow>(Command("sales.usp_SalesOrder_CloseRest",
            new { CompanyId = companyId, Lines = JsonSerializer.Serialize(lines), UserId = userId }, ct)).ConfigureAwait(false)).Select(r => r.LineId)];

    public async Task<IReadOnlyList<long>> MarkReworkAsync(int companyId, IReadOnlyCollection<long> pickIds, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(new CommandDefinition("""
            UPDATE o SET NeedsRework = 1, ModifiedAt = SYSUTCDATETIME()
            OUTPUT inserted.Id
            FROM sales.DeliveryOrder AS o
            WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 5, 6) AND o.NeedsRework = 0
              AND EXISTS (SELECT 1 FROM sales.DeliveryOrderPick AS k JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId
                          WHERE l.DeliveryOrderId = o.Id AND k.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@PickIds)));
            """, new { CompanyId = companyId, PickIds = JsonSerializer.Serialize(pickIds) }, session.Transaction, cancellationToken: ct)).ConfigureAwait(false)];

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateTime? Day(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNo, long Id);

    private sealed record ClosedRow(long LineId, long SalesOrderId, decimal QtyBase);

    private sealed record ListRow(long Id, string Number, DateTime DocDate, int WarehouseId, DateTime PlannedDate, long? DeliveryPlanId, int? AssignedToUserId,
        string? AssignedToName, byte Priority, byte Status, bool NeedsRework, bool OrderChanged, decimal GrossWeightKg, int LineCount, int CustomerCount,
        decimal QtyRequested, decimal QtyPicked);

    private sealed record HeaderRow(long Id, string Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, int WarehouseId, int? DepotId,
        DateTime PlannedDate, long? DeliveryPlanId, string? DeliveryPlanNumber, int? AssignedToUserId, string? AssignedToName, byte Priority, byte Status,
        short? PackagesCount, short? PalletsCount, decimal GrossWeightKg, decimal? VolumeM3, string? NoteToWarehouse, bool NeedsRework, bool OrderChanged,
        DateTime? ReleasedAt, DateTime? CompletedAt, DateTime CreatedAt, int CreatedBy, string CreatedByName, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNo, long SalesOrderLineId, long SalesOrderId, string? SalesOrderNumber, int PartnerId, string PartnerName,
        int? DeliveryPointId, int ItemVariantId, string VariantCode, string VariantName, bool IsStockable, string UomCode, decimal QtyRequested,
        decimal QtyPicked, int? DifferenceReasonId, short? MinShelfLifeDays, decimal GrossWeightKg, decimal DeliveredQtyBase, decimal DraftNoteQtyBase);

    private sealed record PickRow(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateTime? ExpiryDate, decimal QtyProposed,
        decimal? QtyPicked, byte? LotOverrideReason, int? PickedBy, DateTime? PickedAt, decimal DeliveredQtyBase);

    private sealed record PickWrittenRow(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateTime? ExpiryDate, decimal QtyProposed,
        decimal? QtyPicked);
}

/// <summary>Dispozitia ca document sursa (V4 3.1, 3.3; Nucleu 3.6.2): avizul AV-DL consuma cantitatea pregatita a liniilor ei (grupul DELIVER).</summary>
public sealed class DeliveryOrderLinkSource(IDbSession session) : SalesLinkSource(session, 4), ITransactionUsageProbe
{
    public override string DocumentType => SalesDocumentTypes.DeliveryOrder;
}

/// <summary>
/// Rezervarea specifica a unei alegeri ramasa fara marfa (RezervareNeacoperita, S5): dispozitia deschisa e marcata „de refacut” (NeedsRework), ca depozitul
/// sa aleaga alt lot sau sa inregistreze diferenta.
/// </summary>
public sealed class ReworkDeliveryOrderOnReservation(IDbSession session, IDeliveryOrderStore store) : IIntegrationEventHandler<RezervareNeacoperita>
{
    public Task HandleAsync(RezervareNeacoperita evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return evt.SourceModule == SalesDocumentTypes.Module && evt.SourceDocumentType == SalesDocumentTypes.DeliveryOrder && evt.SourceLineId < 0
            ? store.MarkReworkAsync(evt.CompanyId, [-evt.SourceLineId], ct)
            : Task.CompletedTask;
    }
}
