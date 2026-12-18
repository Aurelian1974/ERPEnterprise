using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;
using Erp.Sales.Infrastructure.Orders;

namespace Erp.Sales.Infrastructure.DeliveryNotes;

/// <summary>Avizele prin sales.usp_DeliveryNote_* (V4 3.2, 3.3, 3.8): antetul, liniile si loturile ca JSON (valorile le calculeaza aplicatia, SP-13).</summary>
public sealed class DeliveryNoteStore(IDbSession session) : IDeliveryNoteStore, IDeliveryNoteQueries
{
    public async Task<IReadOnlyList<DeliverySourceLine>> GetOrderLinesAsync(int companyId, IReadOnlyCollection<long> lineIds, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceRow>(Command("sales.usp_DeliveryNote_OrderLines",
            new { CompanyId = companyId, LineIds = JsonSerializer.Serialize(lineIds) }, ct)).ConfigureAwait(false))
            .Select(r => new DeliverySourceLine(r.SalesOrderId, r.SalesOrderNumber, (SalesOrderStatus)r.OrderStatus, r.PartnerId, r.DeliveryPointId,
                r.PayerPartnerId, r.WarehouseId, r.CurrencyCode.Trim(), r.ExchangeRate, r.CustomerOrderRef, r.ShippingMethodId, r.CreditHold, r.AdvanceHold,
                r.ApprovalHold, r.LineId, r.ItemVariantId, r.IsStockable, r.UomId, r.Qty, r.QtyBase, r.ListPrice, r.UnitPrice, r.ManualDiscountPct, r.VatRateId,
                r.VatPercent ?? 0m, r.NetAmount, r.VatAmount, r.CustomerItemCode, r.MinShelfLifeDays, r.OpenQtyBase, r.DraftQtyBase, r.PreparingQtyBase,
                r.AllowPartialDelivery, r.ReservationPriority, r.UnitGrossWeightKg))];

    public async Task<DeliveryNoteWritten> SaveAsync(int companyId, DeliveryNoteSave save, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(save);
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryNote_Save", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(save with { Lines = [], RowVersion = null }), Lines = JsonSerializer.Serialize(save.Lines),
            save.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(l => l.LineNo, l => l.Id);
        return new DeliveryNoteWritten(saved.Id, saved.RowVersion, lines);
    }

    public async Task<SalesDeliveryNoteDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryNote_Get",
            new { CompanyId = companyId, Id = id, UserId = userId, Today = Day(today) }, ct)).ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new SalesDeliveryNoteHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TransactionTypeId, h.TransactionCode, h.Behavior, h.IsInvoiceDelivery,
            h.IsReversal, h.ReversalOfId, h.ReversalOfNumber, h.ReasonId, h.ReasonNote, h.PartnerId, h.PartnerName, h.DeliveryPointId, h.PayerPartnerId,
            h.WarehouseId, h.DepotId, h.CustomerOrderRef, h.CurrencyCode.Trim(), h.ExchangeRate, h.ShippingMethodId, h.CarrierPartnerId, h.VehicleNo,
            h.TrailerNo, h.DriverName, h.DelegateName, h.DelegateIdDocument, h.DispatchAt, h.PackagesCount, h.NetWeightKg, h.GrossWeightKg,
            h.ETransportStatus, h.Uit, Dates.Of(h.UitValidUntil), h.NetAmount, h.VatAmount, h.TotalAmount, h.NetAmountRon, h.VatAmountRon, h.TotalAmountRon,
            h.CostAmountRon, h.PrintValues, (SalesDeliveryNoteStatus)h.Status, h.NoteToCustomer, h.CreatedAt, h.CreatedBy, h.CreatedByName, h.ValidatedAt,
            h.RowVersion, h.DeliveryOrderId, h.DeliveryOrderNumber, h.ConsignmentWarehouseId, h.DeliveryPlanId, h.DeliveryPlanNumber, h.DeliveredAt,
            h.ReceivedByName, h.PodAttachmentId, h.ConfirmedAt, h.DestinationCountryCode?.Trim());
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new SalesDeliveryNoteLineDto(l.Id, l.LineNo, l.SalesOrderLineId,
            l.SalesOrderId, l.SalesOrderNumber, l.ReversalOfLineId, l.ItemVariantId, l.VariantCode, l.VariantName, l.IsStockable, l.UomId, l.UomCode, l.Qty,
            l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.NetAmountRon, l.VatAmountRon,
            l.UnitCostRon, l.CostAmountRon, l.CustomerItemCode, l.MinShelfLifeDays, l.ReversedQtyBase, l.InvoicedQtyBase, l.DeliveryOrderLineId,
            l.ReceivedQtyBase, l.ReceiveDifferenceReasonId, l.PendingReversalQtyBase, l.UnitGrossWeightKg, l.UnitNetWeightKg, l.CnCode)).ToList();
        var lots = (await grid.ReadAsync<LotRow>().ConfigureAwait(false)).Select(t => new SalesDeliveryNoteLotDto(t.Id, t.LineId, t.LotId, t.SerialId, t.LotCode,
            Dates.Of(t.ExpiryDate), t.QtyBase, t.ReversalOfLotId, t.StockMovementId, t.UnitCostRon, t.CostAmountRon, t.ReversedQtyBase,
            t.DeliveryOrderPickId)).ToList();
        return new SalesDeliveryNoteDetail(header, lines, lots);
    }

    public async Task<IReadOnlyList<SalesDeliveryNoteRow>> ListAsync(int companyId, GetDeliveryNotes query, int userId, DateOnly today, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return [.. (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_DeliveryNote_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId, query.SalesOrderId,
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(), query.DeliveryOrderId, query.DeliveryPlanId,
        }, ct)).ConfigureAwait(false)).Select(r => new SalesDeliveryNoteRow(r.Id, r.Number, Of(r.DocDate), r.TransactionCode, r.IsReversal, r.ReversalOfId,
            r.PartnerId, r.PartnerName, r.WarehouseId, r.CurrencyCode.Trim(), r.NetAmount, r.TotalAmount, r.TotalAmountRon, (SalesDeliveryNoteStatus)r.Status,
            r.ETransportStatus, r.Uit, r.DeliveryOrderId, r.DeliveryPlanId, r.IsConsignment, r.DeliveredAt))];
    }

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_DeliveryNote_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<DeliveryLotRow>> ValidateAsync(int companyId, long id, string number, IReadOnlyList<DeliveryLotWrite> lots,
        byte[] rowVersion, int userId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<DeliveryLotRow>(Command("sales.usp_DeliveryNote_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Lots = JsonSerializer.Serialize(lots), RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false)];

    public Task<byte[]> SetMovementsAsync(int companyId, long id, IReadOnlyList<DeliveryMovement> movements, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_DeliveryNote_SetMovements",
            new { CompanyId = companyId, Id = id, Movements = JsonSerializer.Serialize(movements) }, ct));

    public async Task<DeliveryReversalWritten> ReverseAsync(int companyId, DeliveryReversalSave save, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(save);
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryNote_Reverse", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(save with { Lines = [] }), Lines = JsonSerializer.Serialize(save.Lines), UserId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(l => l.LineNo, l => l.Id);
        var lots = (await grid.ReadAsync<ReversalLotRow>().ConfigureAwait(false)).ToList();
        return new DeliveryReversalWritten(saved.Id, saved.RowVersion, lines, lots);
    }

    public async Task<SalesDeliveryNoteStatus> MarkReversedAsync(int companyId, long id, int userId, CancellationToken ct) =>
        (SalesDeliveryNoteStatus)await session.Connection.QuerySingleAsync<byte>(Command("sales.usp_DeliveryNote_MarkReversed",
            new { CompanyId = companyId, Id = id, UserId = userId }, ct)).ConfigureAwait(false);

    public async Task<IReadOnlyList<(long Id, SalesOrderStatus Status)>> SyncOrdersAsync(int companyId, IReadOnlyCollection<long> orderIds, int userId,
        CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<StatusRow>(Command("sales.usp_SalesOrder_SyncDelivered",
            new { CompanyId = companyId, OrderIds = JsonSerializer.Serialize(orderIds), UserId = userId }, ct)).ConfigureAwait(false))
            .Select(r => (r.Id, (SalesOrderStatus)r.Status))];

    public async Task<byte[]> ValidateReversalAsync(int companyId, long id, string number, byte[] rowVersion, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryNote_ValidateReversal",
            new { CompanyId = companyId, Id = id, Number = number, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false);
        return (await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false)).RowVersion;
    }

    public async Task<IReadOnlyList<long>> DispatchAsync(int companyId, IReadOnlyCollection<long> ids, string? vehicleNo, string? trailerNo, string? driverName,
        DateTime dispatchAt, int userId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(Command("sales.usp_DeliveryNote_Dispatch", new
        {
            CompanyId = companyId, Ids = JsonSerializer.Serialize(ids), VehicleNo = vehicleNo, TrailerNo = trailerNo, DriverName = driverName,
            DispatchAt = dispatchAt, UserId = userId,
        }, ct)).ConfigureAwait(false)];

    public Task<byte[]> ConfirmAsync(int companyId, long id, DateTime deliveredAt, string? receivedByName, int? podAttachmentId,
        IReadOnlyList<DeliveryReceiptLine> lines, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_DeliveryNote_Confirm", new
        {
            CompanyId = companyId, Id = id, DeliveredAt = deliveredAt, ReceivedByName = receivedByName, PodAttachmentId = podAttachmentId,
            Lines = JsonSerializer.Serialize(lines), RowVersion = rowVersion, UserId = userId,
        }, ct));

    public Task<byte[]> SetTransportAsync(int companyId, SetDeliveryNoteTransport transport, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transport);
        return session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_DeliveryNote_SetTransport", new
        {
            CompanyId = companyId, transport.Id, transport.CarrierPartnerId, transport.VehicleNo, transport.TrailerNo, transport.DriverName,
            transport.DelegateName, transport.DelegateIdDocument, transport.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<UninvoicedDeliveryDto>> GetUninvoicedAsync(int companyId, int? partnerId, DateOnly upToDate, DateOnly today, int userId,
        CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<UninvoicedRow>(Command("sales.usp_DeliveryNote_Uninvoiced", new
        {
            CompanyId = companyId, PartnerId = partnerId, UpToDate = Day(upToDate), Today = Day(today), UserId = userId,
        }, ct)).ConfigureAwait(false)).Select(r => new UninvoicedDeliveryDto(r.DeliveryNoteId, r.Number, Of(r.DocDate), r.PartnerId, r.PartnerName, r.Status,
            r.DeliveredAt, r.AgeDays, r.NetAmountRon, r.VatAmountRon, r.TotalAmountRon, Of(r.LegalDeadline), r.AlertKind))];

    public Task<IReadOnlyList<UninvoicedDeliveryDto>> GetUninvoicedAsync(int companyId, int? partnerId, DateOnly upToDate, CancellationToken ct) =>
        GetUninvoicedAsync(companyId, partnerId, upToDate, upToDate, 0, ct);

    public Task<int?> FindReasonAsync(byte kind, string code, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "SELECT Id FROM sales.ReasonCode WHERE Kind = @Kind AND CodeKey = UPPER(@Code) AND IsActive = 1;",
            new { Kind = kind, Code = code }, session.Transaction, cancellationToken: ct));

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNo, long Id);

    private sealed record StatusRow(long Id, byte Status);

    private sealed record UninvoicedRow(long DeliveryNoteId, string Number, DateTime DocDate, int PartnerId, string PartnerName, byte Status,
        DateTime? DeliveredAt, int AgeDays, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, DateTime LegalDeadline, byte AlertKind);

    private sealed record SourceRow(long SalesOrderId, string? SalesOrderNumber, byte OrderStatus, int PartnerId, int? DeliveryPointId, int? PayerPartnerId,
        int WarehouseId, string CurrencyCode, decimal ExchangeRate, string? CustomerOrderRef, int? ShippingMethodId, bool CreditHold, bool AdvanceHold,
        bool ApprovalHold, long LineId, int ItemVariantId, bool IsStockable, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal? UnitPrice,
        decimal ManualDiscountPct, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount, string? CustomerItemCode, short? MinShelfLifeDays,
        decimal OpenQtyBase, decimal DraftQtyBase, decimal PreparingQtyBase, bool AllowPartialDelivery, byte ReservationPriority, decimal UnitGrossWeightKg);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, string Behavior,
        bool IsInvoiceDelivery, bool IsReversal, long? ReversalOfId, string? ReversalOfNumber, int? ReasonId, string? ReasonNote, int PartnerId,
        string PartnerName, int? DeliveryPointId, int? PayerPartnerId, int WarehouseId, int? DepotId, string? CustomerOrderRef, string CurrencyCode,
        decimal ExchangeRate, int? ShippingMethodId, int? CarrierPartnerId, string? VehicleNo, string? TrailerNo, string? DriverName, string? DelegateName,
        string? DelegateIdDocument, DateTime? DispatchAt, short? PackagesCount, decimal NetWeightKg, decimal GrossWeightKg, byte ETransportStatus, string? Uit,
        DateTime? UitValidUntil, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon,
        decimal CostAmountRon, bool PrintValues, byte Status, string? NoteToCustomer, DateTime CreatedAt, int CreatedBy, string CreatedByName,
        DateTime? ValidatedAt, byte[] RowVersion, long? DeliveryOrderId, string? DeliveryOrderNumber, int? ConsignmentWarehouseId, long? DeliveryPlanId,
        string? DeliveryPlanNumber, DateTime? DeliveredAt, string? ReceivedByName, int? PodAttachmentId, DateTime? ConfirmedAt,
        string? DestinationCountryCode);

    private sealed record LineRow(long Id, short LineNo, long? SalesOrderLineId, long? SalesOrderId, string? SalesOrderNumber, long? ReversalOfLineId,
        int ItemVariantId, string VariantCode, string VariantName, bool IsStockable, int UomId, string UomCode, decimal Qty, decimal QtyBase, decimal? ListPrice,
        decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount, decimal NetAmountRon,
        decimal VatAmountRon, decimal? UnitCostRon, decimal? CostAmountRon, string? CustomerItemCode, short? MinShelfLifeDays, decimal ReversedQtyBase,
        decimal InvoicedQtyBase, long? DeliveryOrderLineId, decimal? ReceivedQtyBase, int? ReceiveDifferenceReasonId, decimal PendingReversalQtyBase,
        decimal UnitGrossWeightKg, decimal UnitNetWeightKg, string? CnCode);

    private sealed record LotRow(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateTime? ExpiryDate, decimal QtyBase, long? ReversalOfLotId,
        long? StockMovementId, decimal? UnitCostRon, decimal? CostAmountRon, decimal ReversedQtyBase, long? DeliveryOrderPickId);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, string TransactionCode, bool IsReversal, long? ReversalOfId, int PartnerId,
        string PartnerName, int WarehouseId, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, byte Status,
        byte ETransportStatus, string? Uit, long? DeliveryOrderId, long? DeliveryPlanId, bool IsConsignment, DateTime? DeliveredAt);
}

/// <summary>Avizul ca document sursa (V4 3.8; Nucleu 3.6.2): stornarea (grupul REVERSE) si, din V5, facturarea (INVOICE) consuma liniile lui.</summary>
public sealed class DeliveryNoteLinkSource(IDbSession session) : SalesLinkSource(session, 3), ITransactionUsageProbe
{
    public override string DocumentType => SalesDocumentTypes.DeliveryNote;
}

/// <summary>Contarea avizului si a stornarii lui (V4 3.3 pasul 8, 3.8): blocul „418 = 707 + 4428” (sau inversul) prin modelele LivrareEfectuata si AvizStornat din C2.</summary>
public sealed class PostDeliveryEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting)
    : IIntegrationEventHandler<LivrareEfectuata>, IIntegrationEventHandler<AvizStornat>, IIntegrationEventHandler<ReturClientReceptionat>
{
    /// <summary>Returul marfii livrate si inca nefacturate (V6 5.2): aceeasi nota ca la stornarea avizului, pe partea nefacturata.</summary>
    public Task HandleAsync(ReturClientReceptionat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(AvizStornat), evt.CompanyId, evt.Accounting, ct);
    }

    public Task HandleAsync(LivrareEfectuata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(LivrareEfectuata), evt.CompanyId, evt.Accounting, ct);
    }

    public Task HandleAsync(AvizStornat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(AvizStornat), evt.CompanyId, evt.Accounting, ct);
    }
}
