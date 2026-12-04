using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;

namespace Erp.Sales.Infrastructure.Orders;

/// <summary>Comenzile prin sales.usp_SalesOrder_* (V3 3.4–3.9): antetul si liniile ca JSON (totalurile le calculeaza aplicatia, SP-13).</summary>
public sealed class SalesOrderStore(IDbSession session) : ISalesOrderStore
{
    public async Task<OrderSettings> LoadSettingsAsync(int companyId, int partnerId, CancellationToken ct, long? orderId = null) =>
        await session.Connection.QuerySingleOrDefaultAsync<OrderSettings>(Command("sales.usp_SalesOrder_Settings",
            new { CompanyId = companyId, PartnerId = partnerId == 0 ? (int?)null : partnerId, OrderId = orderId }, ct)).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_SETTINGS_INVALID", "Vânzările nu sunt inițializate pentru firmă.");

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, OrderSave order, int userId, DateOnly today, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_SalesOrder_Save", new
        {
            CompanyId = companyId, Header = Header(order), Lines = Lines(order), Today = Day(today), order.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (r.Id, r.RowVersion);
    }

    public async Task<SalesOrderDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_SalesOrder_Get",
            new { CompanyId = companyId, Id = id, UserId = userId, Today = Day(today) }, ct)).ConfigureAwait(false);
        if (grid.IsConsumed)
        {
            return null;
        }

        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var schedules = (await grid.ReadAsync<ScheduleRow>().ConfigureAwait(false)).ToLookup(s => s.LineId);
        var header = new SalesOrderHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TransactionTypeId, h.TransactionCode, h.SourceQuoteId, h.SourceQuoteNumber,
            h.PartnerId, h.PartnerName, h.DeliveryPointId, h.PayerPartnerId, h.SalesAgentId, h.SalesAgentName, h.SalesChannelId, h.CustomerOrderRef,
            Dates.Of(h.CustomerOrderDate), h.CurrencyCode.Trim(), h.ExchangeRate, h.PriceListId, h.PriceListCode, Of(h.PriceDate), h.PaymentTermDays,
            h.PaymentMethodId, h.ShippingMethodId, h.Incoterm, h.IncotermPlace, h.WarehouseId, Dates.Of(h.RequestedDate), h.AllowPartialDelivery,
            h.ReservationPriority, h.AdvancePct, h.AdvanceAmount, h.AdvanceHold, h.CreditHold, (CreditHoldReason?)h.CreditHoldReason, (SalesOrderStatus)h.Status,
            h.Revision, h.ListAmount, h.DiscountAmount, h.NetAmount, h.VatAmount, h.TotalAmount, h.NetAmountRon, h.TotalAmountRon, h.ApprovedNetAmountRon,
            h.ApprovalSourceQuoteId, h.ConfirmedAt, h.NoteToCustomer, h.NoteToWarehouse, h.InternalNote, h.ClosedAt, h.CancelledAt, h.CancelReasonId, h.CancelNote,
            h.ApprovalHold, h.RequiredApprovalLevel, h.ImportMessageId, h.AdvanceReleasedAt, h.CreatedBy, h.CreatedByName, h.RowVersion);
        var lineDtos = lines.Select(l => new SalesOrderLineDto(l.Id, l.LineNo, (QuoteLineKind)l.Kind, l.ItemVariantId, l.VariantCode, l.VariantName,
            l.IsStockable, l.UomId, l.UomCode, l.Qty, l.QtyBase, l.Description, l.ListPrice, l.UnitPrice, l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId,
            l.VatPercent, l.NetAmount, l.VatAmount, l.WarehouseId, l.QuoteLineId, l.CustomerItemCode, l.MinShelfLifeDays, l.ClosedQtyBase, l.ClosedReasonId,
            l.DeliveredQtyBase, l.ReversedQtyBase, l.DraftDeliveryQtyBase, l.PreparingQtyBase,
            [.. schedules[l.Id].Select(s => new SalesOrderScheduleDto(s.Id, s.Seq, Of(s.RequestedDate), s.Qty, s.QtyBase, Dates.Of(s.PromisedDate),
                s.IsPromiseManual, Dates.Of(s.PromiseRiskDate), s.IsInReservationHorizon))])).ToList();
        return new SalesOrderDetail(header, lineDtos);
    }

    public async Task<IReadOnlyList<SalesOrderRow>> ListAsync(int companyId, GetSalesOrders query, int userId, DateOnly today, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_SalesOrder_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId, query.SalesAgentId, query.Search,
            query.OnlyHolds, Attention = (byte?)query.Attention,
        }, ct)).ConfigureAwait(false)).Select(r => new SalesOrderRow(r.Id, r.Number, Of(r.DocDate), r.PartnerId, r.PartnerName, r.SalesAgentId,
            r.SalesAgentName, r.CustomerOrderRef, r.CurrencyCode.Trim(), r.NetAmount, r.TotalAmount, (SalesOrderStatus)r.Status, r.Revision, r.CreditHold,
            r.AdvanceHold, r.ApprovalHold, Dates.Of(r.FirstPromisedDate), r.IsFullyReserved, r.TransactionCode, r.AtRisk, r.IsLate)).ToList();

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_SalesOrder_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public Task<int> CountCustomerRefAsync(int companyId, int partnerId, string customerOrderRef, long exceptOrderId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("sales.usp_SalesOrder_Lookup",
            new { CompanyId = companyId, Mode = (byte)1, PartnerId = partnerId, Ref = customerOrderRef, Id = exceptOrderId }, ct));

    public Task<SalesOrderState> ConfirmAsync(int companyId, long id, OrderConfirmWrite write, byte[] rowVersion, int userId, CancellationToken ct) =>
        State("sales.usp_SalesOrder_Confirm", new
        {
            CompanyId = companyId, Id = id, write.Number, write.CreditHold, CreditHoldReason = (byte?)write.CreditHoldReason, write.AdvancePct, write.AdvanceAmount,
            write.AdvanceHold, write.ApprovedNetAmountRon, write.ApprovalSourceQuoteId, Schedules = JsonSerializer.Serialize(write.Schedules),
            RowVersion = rowVersion, UserId = userId,
        }, ct);

    public Task<SalesOrderState> ReviseAsync(int companyId, long id, string reason, OrderSave order, int userId, DateOnly today, CancellationToken ct) =>
        State("sales.usp_SalesOrder_Revise", new
        {
            CompanyId = companyId, Id = id, Reason = reason, Header = Header(order), Lines = Lines(order), Today = Day(today), order.RowVersion, UserId = userId,
        }, ct);

    public Task<SalesOrderState> ReleaseAdvanceAsync(int companyId, long id, string reason, byte[] rowVersion, int userId, CancellationToken ct) =>
        State("sales.usp_SalesOrder_ReleaseAdvance", new { CompanyId = companyId, Id = id, Reason = reason, RowVersion = rowVersion, UserId = userId }, ct);

    public Task SetPromisesAsync(int companyId, long id, IReadOnlyList<OrderSchedulePromise> schedules, CancellationToken ct) =>
        schedules.Count == 0
            ? Task.CompletedTask
            : session.Connection.ExecuteAsync(Command("sales.usp_SalesOrder_SetPromises",
                new { CompanyId = companyId, Id = id, Schedules = JsonSerializer.Serialize(schedules) }, ct));

    public Task<SalesOrderState> CloseLinesAsync(int companyId, long id, IReadOnlyList<long>? lineIds, int reasonId, byte[] rowVersion, int userId,
        CancellationToken ct) =>
        State("sales.usp_SalesOrder_CloseLines", new
        {
            CompanyId = companyId, Id = id, LineIds = lineIds is { Count: > 0 } ? JsonSerializer.Serialize(lineIds) : null, ReasonId = reasonId,
            RowVersion = rowVersion, UserId = userId,
        }, ct);

    public Task<SalesOrderState> ReopenLineAsync(int companyId, long id, long lineId, byte[] rowVersion, int userId, CancellationToken ct) =>
        State("sales.usp_SalesOrder_ReopenLine", new { CompanyId = companyId, Id = id, LineId = lineId, RowVersion = rowVersion, UserId = userId }, ct);

    public Task<SalesOrderState> CancelAsync(int companyId, CancelSalesOrder cancel, int userId, CancellationToken ct) =>
        State("sales.usp_SalesOrder_Cancel", new { CompanyId = companyId, cancel.Id, cancel.ReasonId, cancel.Note, cancel.RowVersion, UserId = userId }, ct);

    public Task<SalesOrderState> SetCreditHoldAsync(int companyId, long id, bool hold, CreditHoldReason? reason, int userId, CancellationToken ct) =>
        State("sales.usp_SalesOrder_SetCreditHold", new { CompanyId = companyId, Id = id, Hold = hold, Reason = (byte?)reason, UserId = userId }, ct);

    public async Task<IReadOnlyList<long>> HorizonCandidatesAsync(int companyId, DateOnly until, CancellationToken ct) =>
        (await session.Connection.QueryAsync<long>(Command("sales.usp_SalesOrder_Lookup", new { CompanyId = companyId, Mode = (byte)2, Until = Day(until) }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<long>> OpenOrdersAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<long>(Command("sales.usp_SalesOrder_Lookup", new { CompanyId = companyId, Mode = (byte)7 }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<long>> CreditHoldOrdersAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<long>(Command("sales.usp_SalesOrder_Lookup", new { CompanyId = companyId, Mode = (byte)3, PartnerId = partnerId }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<SalesRevisionRow>> ListRevisionsAsync(int companyId, long id, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesRevisionRow>(Command("sales.usp_SalesOrder_Lookup", new { CompanyId = companyId, Mode = (byte)4, Id = id }, ct))
            .ConfigureAwait(false)).ToList();

    public Task<string?> GetRevisionSnapshotAsync(int companyId, long id, short revision, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(Command("sales.usp_SalesOrder_Lookup",
            new { CompanyId = companyId, Mode = (byte)5, Id = id, Revision = revision }, ct));

    public Task<string?> ReasonCodeAsync(int companyId, int reasonId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(Command("sales.usp_SalesOrder_Lookup",
            new { CompanyId = companyId, Mode = (byte)6, ReasonId = reasonId }, ct));

    private async Task<SalesOrderState> State(string procedure, object parameters, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(Command(procedure, parameters, ct)).ConfigureAwait(false);
        return new SalesOrderState(r.Id, r.Number, (SalesOrderStatus)r.Status, r.Revision, r.RowVersion);
    }

    // Antetul fara linii si fara versiune (versiunea merge ca parametru binar).
    private static string Header(OrderSave o) => JsonSerializer.Serialize(o with { Lines = [], RowVersion = null });

    private static string Lines(OrderSave o) => JsonSerializer.Serialize(o.Lines);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record StateRow(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, long? SourceQuoteId,
        string? SourceQuoteNumber, int PartnerId, string PartnerName, int? DeliveryPointId, int? PayerPartnerId, int? SalesAgentId, string? SalesAgentName,
        int? SalesChannelId, string? CustomerOrderRef, DateTime? CustomerOrderDate, string CurrencyCode, decimal ExchangeRate, int? PriceListId,
        string? PriceListCode, DateTime PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace,
        int WarehouseId, DateTime? RequestedDate, bool AllowPartialDelivery, byte ReservationPriority, decimal AdvancePct, decimal AdvanceAmount, bool AdvanceHold,
        bool CreditHold, byte? CreditHoldReason, byte Status, short Revision, decimal ListAmount, decimal DiscountAmount, decimal NetAmount, decimal VatAmount,
        decimal TotalAmount, decimal NetAmountRon, decimal TotalAmountRon, decimal? ApprovedNetAmountRon, long? ApprovalSourceQuoteId, DateTime? ConfirmedAt,
        string? NoteToCustomer, string? NoteToWarehouse, string? InternalNote, DateTime? ClosedAt, DateTime? CancelledAt, int? CancelReasonId, string? CancelNote,
        bool ApprovalHold, byte? RequiredApprovalLevel, long? ImportMessageId, DateTime? AdvanceReleasedAt, int CreatedBy, string CreatedByName, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNo, byte Kind, int? ItemVariantId, string? VariantCode, string? VariantName, bool IsStockable, int? UomId,
        string? UomCode, decimal? Qty, decimal? QtyBase, string? Description, decimal? ListPrice, decimal? UnitPrice, decimal ManualDiscountPct,
        bool IsPriceOverridden, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount, int? WarehouseId, long? QuoteLineId,
        string? CustomerItemCode, short? MinShelfLifeDays, decimal ClosedQtyBase, int? ClosedReasonId, decimal DeliveredQtyBase, decimal ReversedQtyBase,
        decimal DraftDeliveryQtyBase, decimal PreparingQtyBase);

    private sealed record ScheduleRow(long Id, long LineId, short Seq, DateTime RequestedDate, decimal Qty, decimal QtyBase, DateTime? PromisedDate,
        bool IsPromiseManual, DateTime? PromiseRiskDate, bool IsInReservationHorizon);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, int PartnerId, string PartnerName, int? SalesAgentId, string? SalesAgentName,
        string? CustomerOrderRef, string CurrencyCode, decimal NetAmount, decimal TotalAmount, byte Status, short Revision, bool CreditHold, bool AdvanceHold,
        bool ApprovalHold, DateTime? FirstPromisedDate, bool IsFullyReserved, string TransactionCode, bool AtRisk, bool IsLate);
}
