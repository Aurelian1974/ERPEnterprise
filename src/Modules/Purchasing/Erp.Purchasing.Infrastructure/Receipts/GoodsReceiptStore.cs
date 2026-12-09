using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>NIR-urile prin purch.usp_GoodsReceipt_*, usp_ReceivedNotInvoiced (A4 7).</summary>
public sealed class GoodsReceiptStore(IDbSession session) : IGoodsReceiptStore
{
    public async Task<IReadOnlyList<GoodsReceiptRow>> ListAsync(int companyId, GoodsReceiptStatus? status, int? partnerId, int? warehouseId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_GoodsReceipt_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, WarehouseId = warehouseId, From = from?.ToDateTime(TimeOnly.MinValue),
            To = to?.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)).Select(r => new GoodsReceiptRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, DateOnly.FromDateTime(r.ReceiptDate),
            (GoodsReceiptStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.SupplierDocNo, r.InvoicedPct, r.RowVersion))];

    public async Task<GoodsReceiptDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_GoodsReceipt_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var tracking = (await sets.ReadAsync<TrackingRow>().ConfigureAwait(false)).ToList();
        var sources = (await sets.ReadAsync<SourceRow>().ConfigureAwait(false)).ToList();
        var discrepancies = (await sets.ReadAsync<DiscrepancyRow>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        var header = new GoodsReceiptHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, (TransactionMode)h.TransactionMode, h.Behavior, h.PartnerId, h.PartnerName, h.DepotId,
            h.WarehouseId, DateOnly.FromDateTime(h.ReceiptDate), DateOnly.FromDateTime(h.AccountingDate), h.CurrencyCode.Trim(), h.ExchangeRate, Date(h.ExchangeRateDate),
            (SupplierDocKind)h.SupplierDocKind, h.SupplierDocNo, Date(h.SupplierDocDate), (GoodsReceiptStatus)h.Status, h.IsReversal, h.ReversalOfId, h.ReversedById, h.NetAmount,
            h.NetAmountRon, h.VatAmountRon, h.ValidatedAt, h.ValidatedBy, h.Notes, h.CreatedBy, h.RowVersion, h.IsBlind, h.CountingClosedAt, h.RecountUsed);
        return new GoodsReceiptDetail(header,
            [.. lines.Select(l => new GoodsReceiptLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName, l.UomId, l.UomCode, l.UomFactor, l.DocQty, l.ExpectedQty,
                l.CountedQty, l.AcceptedQty, l.RefusedQty, l.AcceptedQtyBase, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent, l.NetAmount, l.NetAmountRon, l.VatAmountRon,
                l.UnitCostRon, l.CostCenterId, l.ProjectId, l.CloseSourceRemainder, l.OverToleranceReason, l.Notes, l.InvoicedBase, l.PreviousCountedQty, l.IsReversed,
                l.IsStockable, l.NonStockAssetKind))],
            [.. tracking.Select(t => new ReceiptTrackingDto(t.Id, t.LineId, t.Seq, t.Qty, t.QtyBase, t.LotCode, Date(t.ProductionDate), Date(t.ExpiryDate), t.SerialNo, t.Gs1Raw, t.LotId,
                t.SerialId, t.StockMovementId))],
            [.. sources.Select(s => new ReceiptSourceDto(s.LineId, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, s.SourceNumber))],
            [.. discrepancies.Select(d => new ReceiptDiscrepancyDto(d.Id, d.LineId, (DiscrepancyKind)d.Kind, d.Qty, (DiscrepancyDecision)d.Decision, d.ReasonId, d.Notes, d.IsAuto))]);
    }

    public async Task<IReadOnlyList<ReceiptSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceLineRow>(Command("purch.usp_GoodsReceipt_SourceLines", new
        {
            CompanyId = companyId, Picks = JsonSerializer.Serialize(picks.Select(p => new { p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, Qty = p.Qty ?? 0m })),
        }, ct)).ConfigureAwait(false)).Select(r => new ReceiptSourceLine(r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.PickQtyBase, r.ItemVariantId, r.UomId, r.UomFactor,
            r.UnitPrice, r.DiscountPct, r.VatRateId, r.CostCenterId, r.ProjectId, r.PartnerId, r.CurrencyCode.Trim(), r.WarehouseId, r.DepotId, r.OrderId, r.OrderLineId,
            DateOnly.FromDateTime(r.SourceDate), r.NoteId, r.SupplierDocNo, Date(r.SupplierDocDate), r.DeclaredLotCode, Date(r.DeclaredExpiryDate), r.IsStockable))];

    public async Task<ReceiptWritten> SaveAsync(int companyId, ReceiptSave r, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_GoodsReceipt_Save", new
        {
            r.Id, CompanyId = companyId, r.TransactionTypeId, r.PartnerId, r.DepotId, r.WarehouseId, ReceiptDate = r.ReceiptDate.ToDateTime(TimeOnly.MinValue), r.CurrencyCode, r.ExchangeRate,
            ExchangeRateDate = r.ExchangeRateDate?.ToDateTime(TimeOnly.MinValue), SupplierDocKind = r.SupplierDocKind, r.SupplierDocNo,
            SupplierDocDate = r.SupplierDocDate?.ToDateTime(TimeOnly.MinValue), r.Notes, r.NetAmount, r.NetAmountRon, r.VatAmountRon, Lines = JsonSerializer.Serialize(r.Lines), r.RowVersion,
            ActorId = userId, r.IsBlind,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(x => (int)x.LineNumber, x => x.LineId);
        return new ReceiptWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task SetSourcesAsync(int companyId, long receiptId, IReadOnlyList<ReceiptLineSource> sources, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_GoodsReceipt_SetSources", new { CompanyId = companyId, Id = receiptId, Rows = JsonSerializer.Serialize(sources) }, ct));

    public async Task<IReadOnlyList<ReceiptSourceRow>> GetSourcesAsync(int companyId, long receiptId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceDraftRow>(Command("purch.usp_GoodsReceipt_Sources", new { CompanyId = companyId, Id = receiptId }, ct)).ConfigureAwait(false))
            .Select(r => new ReceiptSourceRow(r.DestLineId, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.DraftQty))];

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_GoodsReceipt_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Today = today.ToDateTime(TimeOnly.MinValue), ActorId = userId,
        }, ct));

    public Task SetMovementsAsync(int companyId, IReadOnlyList<ReceiptMovementRow> rows, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_GoodsReceipt_SetMovements", new { CompanyId = companyId, Rows = JsonSerializer.Serialize(rows) }, ct));

    public Task CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_GoodsReceipt_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public async Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetReceivedNotInvoicedAsync(int companyId, DateOnly asOf, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<NotInvoicedRow>(Command("purch.usp_ReceivedNotInvoiced", new { CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, ct))
            .ConfigureAwait(false)).Select(r => new ReceivedNotInvoicedRow(r.PartnerId, r.DocumentId, r.DocumentType, r.Number, DateOnly.FromDateTime(r.Date), r.NetAmountRon, r.VatAmountRon))];

    public async Task<ReceiptRuleData> GetRuleDataAsync(int companyId, int partnerId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<RuleRow>(Command("purch.usp_GoodsReceipt_RuleData", new { CompanyId = companyId, PartnerId = partnerId }, ct)).ConfigureAwait(false);
        return new ReceiptRuleData(r.BlindReceipt, r.BlindRecountAllowed, r.ReceiptCommitteeMode, r.ReceiptCommitteeAboveRon, r.ReceiptMinShelfLifePct);
    }

    public Task<byte[]> FinishCountingAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_GoodsReceipt_SetCounting", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public Task<byte[]> RecountAsync(int companyId, long id, IReadOnlyList<long> lineIds, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_GoodsReceipt_Recount", new { CompanyId = companyId, Id = id, LineIds = JsonSerializer.Serialize(lineIds), ActorId = userId }, ct));

    public Task SaveDiscrepanciesAsync(int companyId, long id, IReadOnlyList<ReceiptDiscrepancyDto> rows, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_GoodsReceipt_SaveDiscrepancies", new
        {
            CompanyId = companyId, Id = id, ActorId = userId,
            Rows = JsonSerializer.Serialize(rows.Select(d => new { d.LineId, Kind = (byte)d.Kind, d.Qty, Decision = (byte)d.Decision, d.ReasonId, d.Notes, d.IsAuto })),
        }, ct));

    public async Task<ReceiptReversalWritten> ReverseAsync(int companyId, long id, IReadOnlyList<long>? lineIds, string number, DateOnly reversalDate, DateOnly today, string? reason,
        int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_GoodsReceipt_Reverse", new
        {
            CompanyId = companyId, Id = id, LineIds = lineIds is null ? null : JsonSerializer.Serialize(lineIds), Number = number,
            ReversalDate = reversalDate.ToDateTime(TimeOnly.MinValue), Today = today.ToDateTime(TimeOnly.MinValue), Reason = reason, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        var head = await sets.ReadSingleAsync<ReversalRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<ReversalLineRow>().ConfigureAwait(false)).ToDictionary(x => x.OldLineId, x => x.NewLineId);
        var tracking = (await sets.ReadAsync<ReversalTrackingRow>().ConfigureAwait(false)).Select(x => new ReceiptTrackingMap(x.OldTrackingId, x.NewTrackingId, x.OldMovementId)).ToList();
        return new ReceiptReversalWritten(head.Id, head.RowVersion, head.FullyReversed, lines, tracking);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateOnly? Date(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);

    private sealed record ReversalRow(long Id, byte[] RowVersion, bool FullyReversed);

    private sealed record ReversalLineRow(long OldLineId, long NewLineId);

    private sealed record ReversalTrackingRow(long OldTrackingId, long NewTrackingId, long? OldMovementId);

    private sealed record ListRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateTime ReceiptDate, byte Status, string CurrencyCode, decimal NetAmount,
        decimal NetAmountRon, decimal VatAmountRon, string? SupplierDocNo, decimal InvoicedPct, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string? Number, int TransactionTypeId, string TransactionCode, byte TransactionMode, string Behavior, int PartnerId, string PartnerName,
        int? DepotId, int WarehouseId, DateTime ReceiptDate, DateTime AccountingDate, string CurrencyCode, decimal ExchangeRate, DateTime? ExchangeRateDate, byte SupplierDocKind,
        string? SupplierDocNo, DateTime? SupplierDocDate, byte Status, bool IsReversal, long? ReversalOfId, long? ReversedById, decimal NetAmount, decimal NetAmountRon,
        decimal VatAmountRon, DateTime? ValidatedAt, int? ValidatedBy, string? Notes, int CreatedBy, byte[] RowVersion, bool IsBlind, DateTime? CountingClosedAt, bool RecountUsed);

    private sealed record LineRow(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal UomFactor, decimal? DocQty,
        decimal? ExpectedQty, decimal CountedQty, decimal AcceptedQty, decimal RefusedQty, decimal AcceptedQtyBase, decimal UnitPrice, decimal DiscountPct, int VatRateId,
        decimal VatPercent, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, decimal UnitCostRon, int? CostCenterId, int? ProjectId, bool CloseSourceRemainder,
        string? OverToleranceReason, string? Notes, decimal? PreviousCountedQty, bool IsReversed, decimal InvoicedBase, bool IsStockable, byte NonStockAssetKind);

    private sealed record TrackingRow(long Id, long LineId, short Seq, decimal Qty, decimal QtyBase, string? LotCode, DateTime? ProductionDate, DateTime? ExpiryDate, string? SerialNo,
        string? Gs1Raw, int? LotId, int? SerialId, long? StockMovementId);

    private sealed record DiscrepancyRow(long Id, long LineId, byte Kind, decimal Qty, byte Decision, int? ReasonId, string? Notes, bool IsAuto);

    private sealed record RuleRow(bool BlindReceipt, bool BlindRecountAllowed, byte ReceiptCommitteeMode, decimal? ReceiptCommitteeAboveRon, decimal ReceiptMinShelfLifePct);

    private sealed record SourceRow(long LineId, string SourceDocumentType, long SourceDocumentId, long SourceLineId, string? SourceNumber);

    private sealed record SourceDraftRow(long DestLineId, string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal DraftQty);

    private sealed record SourceLineRow(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
        decimal? UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, int? WarehouseId, int? DepotId, long? OrderId,
        long? OrderLineId, DateTime SourceDate, long? NoteId, string? SupplierDocNo, DateTime? SupplierDocDate, string? DeclaredLotCode, DateTime? DeclaredExpiryDate, bool IsStockable);

    private sealed record NotInvoicedRow(int PartnerId, long DocumentId, string DocumentType, string Number, DateTime Date, decimal NetAmountRon, decimal VatAmountRon);
}
