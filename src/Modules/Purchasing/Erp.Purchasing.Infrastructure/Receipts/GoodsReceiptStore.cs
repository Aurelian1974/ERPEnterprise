using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>NIR-urile prin purch.usp_GoodsReceipt_*, usp_ReceivedNotInvoiced (A4 7).</summary>
public sealed class GoodsReceiptStore(IDbSession session) : IGoodsReceiptStore
{
    public async Task<IReadOnlyList<GoodsReceiptRow>> ListAsync(int companyId, GoodsReceiptStatus? status, int? partnerId, int? warehouseId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        [.. (await KeysetPages.ReadAllAsync<ListRow>(last => session.Connection.QueryAsync<ListRow>(session.Proc("purch.usp_GoodsReceipt_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, WarehouseId = warehouseId, From = from,
            To = to, AfterDate = last?.ReceiptDate, AfterId = last?.Id, Take = KeysetPages.Size,
        }, ct))).ConfigureAwait(false)).Select(r => new GoodsReceiptRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, r.ReceiptDate,
            (GoodsReceiptStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.SupplierDocNo, r.InvoicedPct, r.RowVersion))];

    public async Task<IReadOnlyList<int>> GetWarehousesAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<int>(session.Proc("purch.usp_GoodsReceipt_Warehouses", new { CompanyId = companyId }, ct)).ConfigureAwait(false)];

    public async Task<GoodsReceiptToday> GetTodayAsync(int companyId, IReadOnlyCollection<int> warehouseIds, DateOnly today, CancellationToken ct)
    {
        var parameters = new DynamicParameters(new { CompanyId = companyId, Today = today });
        parameters.Add("WarehouseIds", Tvp.Ids(warehouseIds, "core.IdList"));
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_GoodsReceipt_Today", parameters, ct)).ConfigureAwait(false);
        var working = (await sets.ReadAsync<WorkingRow>().ConfigureAwait(false)).ToList();
        var totals = (await sets.ReadAsync<ReceiptCurrencyTotal>().ConfigureAwait(false)).Select(t => t with { CurrencyCode = t.CurrencyCode.Trim() }).ToList();
        var recent = (await sets.ReadAsync<ListRow>().ConfigureAwait(false)).ToList();
        return new GoodsReceiptToday(
            [.. working.Select(r => new GoodsReceiptRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, r.ReceiptDate, (GoodsReceiptStatus)r.Status,
                r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.SupplierDocNo, r.InvoicedPct, r.RowVersion))],
            working.Count == 0 ? 0 : working[0].Total, working.Count == 0 ? 0 : working[0].CountingTotal, totals.Sum(t => t.ReceiptCount), totals,
            [.. recent.Select(r => new GoodsReceiptRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, r.ReceiptDate, (GoodsReceiptStatus)r.Status,
                r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.SupplierDocNo, r.InvoicedPct, r.RowVersion))]);
    }

    public async Task<GoodsReceiptDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_GoodsReceipt_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var tracking = (await sets.ReadAsync<ReceiptTrackingDto>().ConfigureAwait(false)).ToList();
        var sources = (await sets.ReadAsync<ReceiptSourceDto>().ConfigureAwait(false)).ToList();
        var discrepancies = (await sets.ReadAsync<ReceiptDiscrepancyDto>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        var header = new GoodsReceiptHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, (TransactionMode)h.TransactionMode, h.Behavior, h.PartnerId, h.PartnerName, h.DepotId,
            h.WarehouseId, h.ReceiptDate, h.AccountingDate, h.CurrencyCode.Trim(), h.ExchangeRate, h.ExchangeRateDate,
            (SupplierDocKind)h.SupplierDocKind, h.SupplierDocNo, h.SupplierDocDate, (GoodsReceiptStatus)h.Status, h.IsReversal, h.ReversalOfId, h.ReversedById, h.NetAmount,
            h.NetAmountRon, h.VatAmountRon, h.ValidatedAt, h.ValidatedBy, h.Notes, h.CreatedBy, h.RowVersion, h.IsBlind, h.CountingClosedAt, h.RecountUsed);
        return new GoodsReceiptDetail(header,
            [.. lines.Select(l => new GoodsReceiptLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName, l.UomId, l.UomCode, l.UomFactor, l.DocQty, l.ExpectedQty,
                l.CountedQty, l.AcceptedQty, l.RefusedQty, l.AcceptedQtyBase, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent, l.NetAmount, l.NetAmountRon, l.VatAmountRon,
                l.UnitCostRon, l.CostCenterId, l.ProjectId, l.CloseSourceRemainder, l.OverToleranceReason, l.Notes, l.InvoicedBase, l.PreviousCountedQty, l.IsReversed,
                l.IsStockable, l.NonStockAssetKind))],
            [.. tracking],
            [.. sources],
            [.. discrepancies]);
    }

    public async Task<IReadOnlyList<ReceiptSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceLineRow>(session.Proc("purch.usp_GoodsReceipt_SourceLines", new
        {
            CompanyId = companyId, Picks = JsonSerializer.Serialize(picks.Select(p => new { p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, Qty = p.Qty ?? 0m })),
        }, ct)).ConfigureAwait(false)).Select(r => new ReceiptSourceLine(r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.PickQtyBase, r.ItemVariantId, r.UomId, r.UomFactor,
            r.UnitPrice, r.DiscountPct, r.VatRateId, r.CostCenterId, r.ProjectId, r.PartnerId, r.CurrencyCode.Trim(), r.WarehouseId, r.DepotId, r.OrderId, r.OrderLineId,
            r.SourceDate, r.NoteId, r.SupplierDocNo, r.SupplierDocDate, r.DeclaredLotCode, r.DeclaredExpiryDate, r.IsStockable, r.BaseUomId))];

    public async Task<ReceiptWritten> SaveAsync(int companyId, ReceiptSave r, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_GoodsReceipt_Save", new
        {
            r.Id, CompanyId = companyId, r.TransactionTypeId, r.PartnerId, r.DepotId, r.WarehouseId, ReceiptDate = r.ReceiptDate, r.CurrencyCode, r.ExchangeRate,
            ExchangeRateDate = r.ExchangeRateDate, SupplierDocKind = r.SupplierDocKind, r.SupplierDocNo,
            SupplierDocDate = r.SupplierDocDate, r.Notes, r.NetAmount, r.NetAmountRon, r.VatAmountRon, Lines = JsonSerializer.Serialize(r.Lines), r.RowVersion,
            ActorId = userId, r.IsBlind,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(x => (int)x.LineNumber, x => x.LineId);
        return new ReceiptWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task SetSourcesAsync(int companyId, long receiptId, IReadOnlyList<ReceiptLineSource> sources, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_GoodsReceipt_SetSources", new { CompanyId = companyId, Id = receiptId, Rows = JsonSerializer.Serialize(sources) }, ct));

    public async Task<IReadOnlyList<ReceiptSourceRow>> GetSourcesAsync(int companyId, long receiptId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ReceiptSourceRow>(session.Proc("purch.usp_GoodsReceipt_Sources", new { CompanyId = companyId, Id = receiptId }, ct)).ConfigureAwait(false))
        .ToList();

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("purch.usp_GoodsReceipt_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Today = today, ActorId = userId,
        }, ct));

    public Task SetMovementsAsync(int companyId, IReadOnlyList<ReceiptMovementRow> rows, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_GoodsReceipt_SetMovements", new { CompanyId = companyId, Rows = JsonSerializer.Serialize(rows) }, ct));

    public Task CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_GoodsReceipt_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public async Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetReceivedNotInvoicedAsync(int companyId, DateOnly asOf, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ReceivedNotInvoicedRow>(session.Proc("purch.usp_ReceivedNotInvoiced", new { CompanyId = companyId, AsOf = asOf }, ct))
            .ConfigureAwait(false))];

    public Task<ReceiptOfInvoice?> FindOfInvoiceAsync(int companyId, int partnerId, string supplierDocNo, DateOnly documentDate, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<ReceiptOfInvoice>(session.Proc("purch.usp_GoodsReceipt_OfSupplierInvoice", new
        {
            CompanyId = companyId, PartnerId = partnerId, SupplierDocNo = supplierDocNo, DocumentDate = documentDate,
        }, ct));

    public Task<UninvoicedReceipt?> FindUninvoicedAsync(int companyId, int partnerId, DateOnly documentDate, IReadOnlyCollection<int> variantIds, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<UninvoicedReceipt>(session.Proc("purch.usp_GoodsReceipt_UninvoicedOfSupplier", new
        {
            CompanyId = companyId, PartnerId = partnerId, DocumentDate = documentDate, Variants = Tvp.Ids(variantIds, "core.IdList"),
        }, ct));

    public async Task<ReceiptRuleData> GetRuleDataAsync(int companyId, int partnerId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ReceiptRuleData>(session.Proc("purch.usp_GoodsReceipt_RuleData", new { CompanyId = companyId, PartnerId = partnerId }, ct)).ConfigureAwait(false);
        return r;
    }

    public Task<byte[]> FinishCountingAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("purch.usp_GoodsReceipt_SetCounting", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public Task<byte[]> RecountAsync(int companyId, long id, IReadOnlyList<long> lineIds, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("purch.usp_GoodsReceipt_Recount", new { CompanyId = companyId, Id = id, LineIds = Tvp.Ids(lineIds, "core.BigIdList"), ActorId = userId }, ct));

    public Task SaveDiscrepanciesAsync(int companyId, long id, IReadOnlyList<ReceiptDiscrepancyDto> rows, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_GoodsReceipt_SaveDiscrepancies", new
        {
            CompanyId = companyId, Id = id, ActorId = userId,
            Rows = JsonSerializer.Serialize(rows.Select(d => new { d.LineId, Kind = (byte)d.Kind, d.Qty, Decision = (byte)d.Decision, d.ReasonId, d.Notes, d.IsAuto })),
        }, ct));

    public async Task<ReceiptReversalWritten> ReverseAsync(int companyId, long id, IReadOnlyList<long>? lineIds, string number, DateOnly reversalDate, DateOnly today, string? reason,
        int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_GoodsReceipt_Reverse", new
        {
            CompanyId = companyId, Id = id, AllLines = lineIds is null, LineIds = Tvp.Ids(lineIds ?? [], "core.BigIdList"), Number = number,
            ReversalDate = reversalDate, Today = today, Reason = reason, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        var head = await sets.ReadSingleAsync<ReversalRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<ReversalLineRow>().ConfigureAwait(false)).ToDictionary(x => x.OldLineId, x => x.NewLineId);
        var tracking = (await sets.ReadAsync<ReceiptTrackingMap>().ConfigureAwait(false)).ToList();
        return new ReceiptReversalWritten(head.Id, head.RowVersion, head.FullyReversed, lines, tracking);
    }

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);

    private sealed record ReversalRow(long Id, byte[] RowVersion, bool FullyReversed);

    private sealed record ReversalLineRow(long OldLineId, long NewLineId);

    private sealed record ListRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateOnly ReceiptDate, byte Status, string CurrencyCode, decimal NetAmount,
        decimal NetAmountRon, decimal VatAmountRon, string? SupplierDocNo, decimal InvoicedPct, byte[] RowVersion);

    private sealed record WorkingRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateOnly ReceiptDate, byte Status, string CurrencyCode,
        decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, string? SupplierDocNo, decimal InvoicedPct, byte[] RowVersion, int Total, int CountingTotal);

    private sealed record HeaderRow(long Id, string? Number, int TransactionTypeId, string TransactionCode, byte TransactionMode, string Behavior, int PartnerId, string PartnerName,
        int? DepotId, int WarehouseId, DateOnly ReceiptDate, DateOnly AccountingDate, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate, byte SupplierDocKind,
        string? SupplierDocNo, DateOnly? SupplierDocDate, byte Status, bool IsReversal, long? ReversalOfId, long? ReversedById, decimal NetAmount, decimal NetAmountRon,
        decimal VatAmountRon, DateTime? ValidatedAt, int? ValidatedBy, string? Notes, int CreatedBy, byte[] RowVersion, bool IsBlind, DateTime? CountingClosedAt, bool RecountUsed);

    private sealed record LineRow(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal UomFactor, decimal? DocQty,
        decimal? ExpectedQty, decimal CountedQty, decimal AcceptedQty, decimal RefusedQty, decimal AcceptedQtyBase, decimal UnitPrice, decimal DiscountPct, int VatRateId,
        decimal VatPercent, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, decimal UnitCostRon, int? CostCenterId, int? ProjectId, bool CloseSourceRemainder,
        string? OverToleranceReason, string? Notes, decimal? PreviousCountedQty, bool IsReversed, decimal InvoicedBase, bool IsStockable, byte NonStockAssetKind);

    private sealed record SourceLineRow(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
        decimal? UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, int? WarehouseId, int? DepotId, long? OrderId,
        long? OrderLineId, DateOnly SourceDate, long? NoteId, string? SupplierDocNo, DateOnly? SupplierDocDate, string? DeclaredLotCode, DateOnly? DeclaredExpiryDate, bool IsStockable,
        int BaseUomId);
}
