using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.Returns;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Returns;

/// <summary>Retururile prin sales.usp_Return_* si politicile de retur prin sales.usp_ReturnPolicy_* (V6 3.1, 3.2, 3.6); listele merg ca JSON (SP-13).</summary>
public sealed class CustomerReturnStore(IDbSession session) : ICustomerReturnStore, ICustomerReturnQueries
{
    public async Task<ReturnWritten> SaveAsync(int companyId, ReturnSave header, IReadOnlyList<ReturnLineSave> lines, IReadOnlyList<ReturnLotSave> lots,
        byte[]? rowVersion, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Return_Save", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(header), Lines = JsonSerializer.Serialize(lines), Lots = JsonSerializer.Serialize(lots),
            RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var lineIds = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(l => l.LineNo, l => l.Id);
        var lotRows = (await grid.ReadAsync<ReturnLotRow>().ConfigureAwait(false)).ToList();
        return new ReturnWritten(saved.Id, saved.RowVersion, lineIds, lotRows);
    }

    public async Task<CustomerReturnDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Return_Get",
            new { CompanyId = companyId, Id = id, UserId = userId, Today = Day(today) }, ct)).ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new CustomerReturnHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TransactionTypeId, h.TransactionCode, h.PartnerId, h.PartnerName,
            h.DeliveryPointId, h.DeliveryNoteId, h.DeliveryNoteNumber, OfN(h.DeliveryNoteDate), h.DeliveredAt, h.CustomerDocRef, OfN(h.CustomerDocDate),
            h.WarehouseId, h.TargetWarehouseId, h.DepotId, h.ReasonId, h.ReasonCode, h.ReasonName, h.ReasonNote, h.ComplaintRef, h.RequiresPickup, h.ReturnPolicyId,
            h.PolicyOverride, h.CurrencyCode.Trim(), h.QualityCheck, (CustomerReturnStatus)h.Status, h.ApprovedAt, OfN(h.ApprovalValidUntil), h.ReceivedAt,
            h.VerifiedAt, h.ClosedAt, h.CreditNoteId, h.CreditNoteNumber, (SalesInvoiceStatus?)h.CreditNoteStatus, h.CostAmountRon, h.Notes, h.CreatedAt,
            h.CreatedBy, h.CreatedByName, h.RowVersion, h.IsDeposit);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new CustomerReturnLineDto(l.Id, l.LineNo, l.DeliveryNoteLineId,
            l.ItemVariantId, l.VariantCode, l.VariantName, l.IsStockable, l.UomId, l.UomCode, l.QtyAnnounced, l.QtyReceived, l.ReasonId,
            (ReturnDisposition)l.Disposition, l.DispositionQty, l.DispositionByName, l.DispositionAt, l.DispositionNote, l.CreditQty, l.UninvoicedQty, l.UnitPrice,
            l.DiscountPct, l.VatRateId, l.VatPercent, l.UnitCostRon, l.CostAmountRon)).ToList();
        var lots = (await grid.ReadAsync<LotRow>().ConfigureAwait(false)).Select(t => new CustomerReturnLotDto(t.Id, t.LineId, t.DeliveryNoteLotId, t.LotId,
            t.SerialId, t.LotCode, OfN(t.ExpiryDate), t.QtyBase, t.UnitCostRon, t.StockMovementId)).ToList();
        return new CustomerReturnDetail(header, lines, lots);
    }

    public async Task<IReadOnlyList<CustomerReturnRow>> ListAsync(int companyId, GetReturns query, int userId, DateOnly today, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return [.. (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_Return_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId,
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(), From = query.From is { } f ? Day(f) : (DateTime?)null,
            To = query.To is { } t ? Day(t) : (DateTime?)null, query.Pending,
        }, ct)).ConfigureAwait(false)).Select(r => new CustomerReturnRow(r.Id, r.Number, Of(r.DocDate), r.TransactionCode, r.PartnerId, r.PartnerName,
            r.DeliveryNoteId, r.DeliveryNoteNumber, r.ReasonName, (CustomerReturnStatus)r.Status, r.QtyAnnounced, r.QtyReceived, r.PendingLines, r.CostAmountRon,
            r.ReceivedAt, r.CreditNoteId, r.CreditNoteNumber, OfN(r.ApprovalValidUntil)))];
    }

    public Task<byte[]> SetStatusAsync(int companyId, long id, byte action, DateOnly? validUntil, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_Return_SetStatus", new
        {
            CompanyId = companyId, Id = id, Action = action, ValidUntil = validUntil is { } d ? Day(d) : (DateTime?)null, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<byte[]> ReceiveAsync(int companyId, long id, IReadOnlyList<ReturnReceivedLine> lines, IReadOnlyList<ReturnReceivedLot> lots, DateOnly today,
        byte[] rowVersion, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Return_Receive", new
        {
            CompanyId = companyId, Id = id, Lines = JsonSerializer.Serialize(lines), Lots = JsonSerializer.Serialize(lots), Today = Day(today),
            RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
    }

    public Task<byte[]> SetMovementsAsync(int companyId, long id, IReadOnlyList<ReturnMovement> movements, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_Return_SetMovements",
            new { CompanyId = companyId, Id = id, Movements = JsonSerializer.Serialize(movements) }, ct));

    public async Task<(byte[] RowVersion, CustomerReturnStatus Status)> DispositionAsync(int companyId, long id, IReadOnlyList<ReturnDispositionSave> lines,
        byte[] rowVersion, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(Command("sales.usp_Return_Disposition", new
        {
            CompanyId = companyId, Id = id, Lines = JsonSerializer.Serialize(lines), RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (r.RowVersion, (CustomerReturnStatus)r.Status);
    }

    public Task<byte[]> SetCreditAsync(int companyId, long id, long? creditNoteId, bool close, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_Return_SetCredit",
            new { CompanyId = companyId, Id = id, CreditNoteId = creditNoteId, Close = close, UserId = userId }, ct));

    public async Task<(IReadOnlyDictionary<long, decimal> Lines, IReadOnlyDictionary<long, decimal> Lots)> GetNoteStateAsync(int companyId, long deliveryNoteId,
        long? excludeReturnId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Return_NoteState",
            new { CompanyId = companyId, DeliveryNoteId = deliveryNoteId, ExcludeReturnId = excludeReturnId }, ct)).ConfigureAwait(false);
        var lines = (await grid.ReadAsync<QtyRow>().ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.ReturnedQtyBase);
        var lots = (await grid.ReadAsync<QtyRow>().ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.ReturnedQtyBase);
        return (lines, lots);
    }

    public async Task<IReadOnlyList<ReturnPolicyDto>> GetPoliciesAsync(int companyId, int? partnerId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_ReturnPolicy_List", new { CompanyId = companyId, PartnerId = partnerId }, ct))
            .ConfigureAwait(false);
        var policies = (await grid.ReadAsync<PolicyRow>().ConfigureAwait(false)).ToList();
        var reasons = (await grid.ReadAsync<PolicyReasonRow>().ConfigureAwait(false)).ToLookup(r => r.PolicyId, r => r.ReasonId);
        return [.. policies.Select(p => new ReturnPolicyDto(p.Id, p.Code, p.Name, p.MaxDays, p.RequiresApproval, p.ApprovalValidDays, p.RestockingFeePct,
            p.CreditMode, p.IsDefault, p.IsActive, p.RowVersion, [.. reasons[p.Id]]))];
    }

    public Task<int> SavePolicyAsync(int companyId, SaveReturnPolicy policy, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return session.Connection.QuerySingleAsync<int>(Command("sales.usp_ReturnPolicy_Save", new
        {
            CompanyId = companyId, policy.Id, Code = policy.Code.Trim(), Name = policy.Name.Trim(), policy.MaxDays, policy.RequiresApproval,
            policy.ApprovalValidDays, policy.RestockingFeePct, policy.CreditMode, policy.IsDefault, policy.IsActive,
            Reasons = JsonSerializer.Serialize(policy.ReasonIds ?? []), policy.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<ReturnSettings> GetSettingsAsync(int companyId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<ReturnSettings>(Command("sales.usp_Return_Settings", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false) ?? new ReturnSettings(true, true, null, 381);

    public Task<ReturnSettingsDto> GetSettingsFormAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<ReturnSettingsDto>(Command("sales.usp_ReturnSettings_Get", new { CompanyId = companyId }, ct));

    public Task<Application.SalesSaved> SaveSettingsAsync(int companyId, SaveReturnSettings s, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(s);
        return session.Connection.QuerySingleAsync<Application.SalesSaved>(Command("sales.usp_ReturnSettings_Save", new
        {
            CompanyId = companyId, s.ReturnQualityCheck, s.AutoCreditOnReturn, s.CreditNoteSeriesId, s.EInvoiceCreditNoteFormat, s.SgrReturnLookbackDays,
            s.RebateSettlementDay, s.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<PendingSupplierReturnDto>> GetPendingSupplierReturnsAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<PendingSupplierReturnDto>(Command("sales.usp_Return_PendingSupplier", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)];

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private static DateOnly? OfN(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNo, long Id);

    private sealed record StateRow(byte[] RowVersion, byte Status);

    private sealed record QtyRow(long Id, decimal ReturnedQtyBase);

    private sealed record PolicyRow(int Id, string Code, string Name, short MaxDays, bool RequiresApproval, short ApprovalValidDays, decimal RestockingFeePct,
        byte CreditMode, bool IsDefault, bool IsActive, byte[] RowVersion);

    private sealed record PolicyReasonRow(int PolicyId, int ReasonId);

    private sealed record HeaderRow(long Id, string Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName,
        int? DeliveryPointId, long? DeliveryNoteId, string? DeliveryNoteNumber, DateTime? DeliveryNoteDate, DateTime? DeliveredAt, string? CustomerDocRef,
        DateTime? CustomerDocDate, int WarehouseId, int? TargetWarehouseId, int? DepotId, int ReasonId, string ReasonCode, string ReasonName, string? ReasonNote,
        string? ComplaintRef, bool RequiresPickup, int? ReturnPolicyId, bool PolicyOverride, string CurrencyCode, bool QualityCheck, byte Status,
        DateTime? ApprovedAt, DateTime? ApprovalValidUntil, DateTime? ReceivedAt, DateTime? VerifiedAt, DateTime? ClosedAt, long? CreditNoteId,
        string? CreditNoteNumber, byte? CreditNoteStatus, decimal CostAmountRon, string? Notes, DateTime CreatedAt, int CreatedBy, string CreatedByName,
        byte[] RowVersion, bool IsDeposit);

    private sealed record LineRow(long Id, short LineNo, long? DeliveryNoteLineId, int ItemVariantId, string VariantCode, string VariantName, bool IsStockable,
        int UomId, string UomCode, decimal QtyAnnounced, decimal QtyReceived, int? ReasonId, byte Disposition, decimal? DispositionQty,
        string? DispositionByName, DateTime? DispositionAt, string? DispositionNote, decimal CreditQty, decimal UninvoicedQty, decimal UnitPrice,
        decimal DiscountPct, int VatRateId, decimal VatPercent, decimal? UnitCostRon, decimal? CostAmountRon);

    private sealed record LotRow(long Id, long LineId, long? DeliveryNoteLotId, int? LotId, int? SerialId, string? LotCode, DateTime? ExpiryDate, decimal QtyBase,
        decimal? UnitCostRon, long? StockMovementId);

    private sealed record ListRow(long Id, string Number, DateTime DocDate, string TransactionCode, int PartnerId, string PartnerName, long? DeliveryNoteId,
        string? DeliveryNoteNumber, string ReasonName, byte Status, decimal QtyAnnounced, decimal QtyReceived, int PendingLines, decimal CostAmountRon,
        DateTime? ReceivedAt, long? CreditNoteId, string? CreditNoteNumber, DateTime? ApprovalValidUntil);
}

/// <summary>Notele de credit prin sales.usp_Credit_* (V6 3.3–3.5, 3.8).</summary>
public sealed class CreditNoteStore(IDbSession session) : ICreditNoteStore
{
    public async Task<IReadOnlyList<CreditSourceLine>> GetSourcesAsync(int companyId, IReadOnlyCollection<long> invoiceIds,
        IReadOnlyCollection<long>? deliveryNoteLineIds, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceRow>(Command("sales.usp_Credit_Remaining", new
        {
            CompanyId = companyId, InvoiceIds = JsonSerializer.Serialize(invoiceIds),
            NoteLineIds = deliveryNoteLineIds is null ? null : JsonSerializer.Serialize(deliveryNoteLineIds),
        }, ct)).ConfigureAwait(false)).Select(r => new CreditSourceLine(r.InvoiceId, r.Number, DateOnly.FromDateTime(r.DocDate), (SalesInvoiceStatus)r.Status,
            r.IsReversal, (SalesInvoiceKind)r.InvoiceKind, r.PartnerId, r.PayerPartnerId, r.DeliveryPointId, r.CurrencyCode.Trim(), r.ExchangeRate,
            r.ExchangeRateDate is { } d ? DateOnly.FromDateTime(d) : null, r.VatOnCollection, r.PaymentMethodId, r.SalesAgentId, r.CostCenterId, r.ProjectId,
            r.InvoiceNetAmount, r.InvoiceTotalAmount, r.LineId, r.LineNo, (SalesInvoiceLineSource)r.SourceKind, r.DeliveryNoteLineId, r.ItemVariantId,
            r.ServiceText, r.UomId, r.Qty, r.QtyBase, r.ListPrice, r.UnitPrice, r.DiscountPct, r.VatRateId, r.VatPercent, r.VatCategoryCode.Trim(),
            r.VatExemptionReasonId, r.NetAmount, r.VatAmount, r.NetAmountRon, r.VatAmountRon, r.CustomerItemCode, r.CnCode, r.UnitCostRon, r.CostAmountRon,
            r.CreditedQtyBase, r.CreditedNet, r.CreditedVat))];

    public async Task<IReadOnlyList<CreditPeriodBase>> GetPeriodBaseAsync(int companyId, int partnerId, DateOnly from, DateOnly to, string currencyCode,
        CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CreditPeriodBase>(Command("sales.usp_Credit_PeriodBase", new
        {
            CompanyId = companyId, PartnerId = partnerId, From = from.ToDateTime(TimeOnly.MinValue), To = to.ToDateTime(TimeOnly.MinValue),
            CurrencyCode = currencyCode,
        }, ct)).ConfigureAwait(false)];

    public async Task<(byte[] RowVersion, IReadOnlyList<long> ReopenedNoteIds)> ValidateAsync(int companyId, long id, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Credit_Validate", new { CompanyId = companyId, Id = id, UserId = userId }, ct))
            .ConfigureAwait(false);
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        var reopened = (await grid.ReadAsync<long>().ConfigureAwait(false)).ToList();
        return (version, reopened);
    }

    public async Task<CreditApprovalState> ApprovalAsync(int companyId, long id, byte action, string? comment, byte[] rowVersion, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ApprovalRow>(Command("sales.usp_Credit_Approval", new
        {
            CompanyId = companyId, Id = id, Action = action, Comment = comment, RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new CreditApprovalState(r.Id, r.Number, (SalesInvoiceStatus)r.Status, (SalesCreditApprovalStatus?)r.ApprovalStatus, r.RequiredApprovalLevel,
            r.RowVersion);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ApprovalRow(long Id, string? Number, byte Status, byte? ApprovalStatus, byte? RequiredApprovalLevel, byte[] RowVersion);

    private sealed record SourceRow(long InvoiceId, string? Number, DateTime DocDate, byte Status, bool IsReversal, byte InvoiceKind, int PartnerId,
        int? PayerPartnerId, int? DeliveryPointId, string CurrencyCode, decimal ExchangeRate, DateTime? ExchangeRateDate, bool VatOnCollection,
        int? PaymentMethodId, int? SalesAgentId, int? CostCenterId, int? ProjectId, decimal InvoiceNetAmount, decimal InvoiceTotalAmount, long LineId,
        short LineNo, byte SourceKind, long? DeliveryNoteLineId, int? ItemVariantId, string? ServiceText, int UomId, decimal Qty, decimal QtyBase,
        decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId,
        decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon, string? CustomerItemCode, string? CnCode, decimal? UnitCostRon,
        decimal? CostAmountRon, decimal CreditedQtyBase, decimal CreditedNet, decimal CreditedVat);
}
