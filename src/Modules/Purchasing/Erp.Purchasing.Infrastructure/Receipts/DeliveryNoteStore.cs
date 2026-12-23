using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>Avizele furnizorilor prin purch.usp_DeliveryNote_* (A4 7).</summary>
public sealed class SupplierDeliveryNoteStore(IDbSession session) : ISupplierDeliveryNoteStore
{
    public async Task<IReadOnlyList<DeliveryNoteRow>> ListAsync(int companyId, DeliveryNoteStatus? status, int? partnerId, bool onlyPending, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(session.Proc("purch.usp_DeliveryNote_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, OnlyPending = onlyPending,
        }, ct)).ConfigureAwait(false)).Select(r => new DeliveryNoteRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, r.SupplierDocNo, r.SupplierDocDate,
            r.ArrivedAt, (DeliveryNoteStatus)r.Status, r.TransportUit, r.QtyBase, r.ReceivedBase, r.RowVersion))];

    public async Task<DeliveryNoteDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_DeliveryNote_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<DeliveryNoteLineDto>().ConfigureAwait(false)).ToList();
        var orders = (await sets.ReadAsync<DeliveryNoteOrderRef>().ConfigureAwait(false)).ToList();
        var receipts = (await sets.ReadAsync<DeliveryNoteReceiptRef>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        var header = new DeliveryNoteHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, h.PartnerId, h.PartnerName, h.DepotId, h.WarehouseId, h.SupplierDocNo,
            h.SupplierDocDate, h.ArrivedAt, h.VehicleNo, h.DriverName, h.CarrierPartnerId, h.TransportUit, (DeliveryNoteStatus)h.Status, h.Notes, h.CreatedBy,
            h.RowVersion);
        return new DeliveryNoteDetail(header, [.. lines],
            orders, receipts);
    }

    public async Task<DeliveryNoteWritten> SaveAsync(int companyId, DeliveryNoteSave n, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_DeliveryNote_Save", new
        {
            n.Id, CompanyId = companyId, n.TransactionTypeId, n.Number, n.PartnerId, n.DepotId, n.WarehouseId, n.SupplierDocNo, SupplierDocDate = n.SupplierDocDate,
            n.ArrivedAt, n.VehicleNo, n.DriverName, n.CarrierPartnerId, n.TransportUit, n.Notes, Lines = n.Lines is null ? null : JsonSerializer.Serialize(n.Lines), n.RowVersion, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(r => (int)r.LineNumber, r => r.LineId);
        return new DeliveryNoteWritten(saved.Id, saved.RowVersion, ids);
    }

    public async Task<IReadOnlyList<long>> CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(session.Proc("purch.usp_DeliveryNote_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct)).ConfigureAwait(false)];

    public Task RefreshStatesAsync(int companyId, IReadOnlyCollection<long> ids, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_DeliveryNote_RefreshState", new { CompanyId = companyId, Ids = Tvp.Ids(ids, "core.BigIdList"), ActorId = userId }, ct));

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);

    private sealed record ListRow(long Id, string Number, int PartnerId, string PartnerName, int WarehouseId, string SupplierDocNo, DateOnly SupplierDocDate, DateTime ArrivedAt, byte Status,
        string? TransportUit, decimal QtyBase, decimal ReceivedBase, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string Number, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName, int? DepotId, int WarehouseId,
        string SupplierDocNo, DateOnly SupplierDocDate, DateTime ArrivedAt, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, byte Status, string? Notes,
        int CreatedBy, byte[] RowVersion);
}
