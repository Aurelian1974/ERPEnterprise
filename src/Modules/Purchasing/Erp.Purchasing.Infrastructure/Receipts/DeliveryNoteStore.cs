using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>Avizele furnizorilor prin purch.usp_DeliveryNote_* (A4 7).</summary>
public sealed class SupplierDeliveryNoteStore(IDbSession session) : ISupplierDeliveryNoteStore
{
    public async Task<IReadOnlyList<DeliveryNoteRow>> ListAsync(int companyId, DeliveryNoteStatus? status, int? partnerId, bool onlyPending, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_DeliveryNote_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, OnlyPending = onlyPending,
        }, ct)).ConfigureAwait(false)).Select(r => new DeliveryNoteRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, r.SupplierDocNo, DateOnly.FromDateTime(r.SupplierDocDate),
            r.ArrivedAt, (DeliveryNoteStatus)r.Status, r.TransportUit, r.QtyBase, r.ReceivedBase, r.RowVersion))];

    public async Task<DeliveryNoteDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_DeliveryNote_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var orders = (await sets.ReadAsync<OrderRow>().ConfigureAwait(false)).Select(o => new DeliveryNoteOrderRef(o.OrderId, o.Number)).ToList();
        var receipts = (await sets.ReadAsync<ReceiptRow>().ConfigureAwait(false)).Select(r => new DeliveryNoteReceiptRef(r.ReceiptId, r.Number, (GoodsReceiptStatus)r.Status)).ToList();
        if (h is null)
        {
            return null;
        }

        var header = new DeliveryNoteHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, h.PartnerId, h.PartnerName, h.DepotId, h.WarehouseId, h.SupplierDocNo,
            DateOnly.FromDateTime(h.SupplierDocDate), h.ArrivedAt, h.VehicleNo, h.DriverName, h.CarrierPartnerId, h.TransportUit, (DeliveryNoteStatus)h.Status, h.Notes, h.CreatedBy,
            h.RowVersion);
        return new DeliveryNoteDetail(header, [.. lines.Select(l => new DeliveryNoteLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName, l.UomId, l.UomCode, l.Qty,
            l.QtyBase, l.SupplierItemCode, l.DeclaredLotCode, l.DeclaredExpiryDate is { } d ? DateOnly.FromDateTime(d) : null, l.UnitPrice, l.ReceivedBase, l.DraftBase, l.OrderLineId))],
            orders, receipts);
    }

    public async Task<DeliveryNoteWritten> SaveAsync(int companyId, DeliveryNoteSave n, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_DeliveryNote_Save", new
        {
            n.Id, CompanyId = companyId, n.TransactionTypeId, n.Number, n.PartnerId, n.DepotId, n.WarehouseId, n.SupplierDocNo, SupplierDocDate = n.SupplierDocDate.ToDateTime(TimeOnly.MinValue),
            n.ArrivedAt, n.VehicleNo, n.DriverName, n.CarrierPartnerId, n.TransportUit, n.Notes, Lines = n.Lines is null ? null : JsonSerializer.Serialize(n.Lines), n.RowVersion, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(r => (int)r.LineNumber, r => r.LineId);
        return new DeliveryNoteWritten(saved.Id, saved.RowVersion, ids);
    }

    public async Task<IReadOnlyList<long>> CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(Command("purch.usp_DeliveryNote_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct)).ConfigureAwait(false)];

    public Task RefreshStatesAsync(int companyId, IReadOnlyCollection<long> ids, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_DeliveryNote_RefreshState", new { CompanyId = companyId, Ids = JsonSerializer.Serialize(ids), ActorId = userId }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);

    private sealed record ListRow(long Id, string Number, int PartnerId, string PartnerName, int WarehouseId, string SupplierDocNo, DateTime SupplierDocDate, DateTime ArrivedAt, byte Status,
        string? TransportUit, decimal QtyBase, decimal ReceivedBase, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string Number, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName, int? DepotId, int WarehouseId,
        string SupplierDocNo, DateTime SupplierDocDate, DateTime ArrivedAt, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, byte Status, string? Notes,
        int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal Qty, decimal QtyBase,
        string? SupplierItemCode, string? DeclaredLotCode, DateTime? DeclaredExpiryDate, decimal? UnitPrice, decimal ReceivedBase, decimal DraftBase, long? OrderLineId);

    private sealed record OrderRow(long OrderId, string Number);

    private sealed record ReceiptRow(long ReceiptId, string? Number, byte Status);
}
