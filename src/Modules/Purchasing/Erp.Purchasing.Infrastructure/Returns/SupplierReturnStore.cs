using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Returns;

/// <summary>Retururile la furnizor prin purch.usp_SupplierReturn_* (A4 3.5, 7).</summary>
public sealed class SupplierReturnStore(IDbSession session) : ISupplierReturnStore
{
    public async Task<IReadOnlyList<SupplierReturnRow>> ListAsync(int companyId, SupplierReturnStatus? status, int? partnerId, long? receiptId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_SupplierReturn_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, ReceiptId = receiptId,
        }, ct)).ConfigureAwait(false)).Select(r => new SupplierReturnRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.WarehouseId, DateOnly.FromDateTime(r.ReturnDate),
            (SupplierReturnStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.ExpectCreditNote, r.RowVersion))];

    public async Task<SupplierReturnDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierReturn_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        return new SupplierReturnDetail(
            new SupplierReturnHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, (TransactionMode)h.TransactionMode, h.PartnerId, h.PartnerName, h.DepotId,
                h.WarehouseId, DateOnly.FromDateTime(h.ReturnDate), h.CurrencyCode.Trim(), h.ExchangeRate, h.ReasonId, h.Reason, h.ExpectCreditNote, h.TransportUit, h.VehicleNo,
                h.DriverName, (SupplierReturnStatus)h.Status, h.NetAmount, h.NetAmountRon, h.VatAmountRon, h.CostAmountRon, h.ValidatedAt, h.Notes, h.RowVersion),
            [.. lines.Select(l => new SupplierReturnLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName, l.UomId, l.UomCode, l.UomFactor, l.Qty, l.QtyBase,
                l.LotId, l.LotCode, l.SerialId, l.SerialNo, l.SourceReceiptLineId, l.SourceTrackingId, l.SourceReceiptId, l.SourceReceiptNumber, l.UnitPrice, l.DiscountPct,
                l.VatRateId, l.VatPercent, l.NetAmount, l.NetAmountRon, l.VatAmountRon, l.UnitCostRon, l.CostAmountRon, l.CostCenterId, l.ProjectId, l.StockMovementId))]);
    }

    public async Task<IReadOnlyList<ReturnReceiptLine>> GetReceiptLinesAsync(int companyId, IReadOnlyCollection<long> receiptLineIds, CancellationToken ct) =>
        receiptLineIds.Count == 0
            ? []
            : [.. (await session.Connection.QueryAsync<ReceiptLineRow>(Command("purch.usp_SupplierReturn_ReceiptLines",
                new { CompanyId = companyId, LineIds = JsonSerializer.Serialize(receiptLineIds) }, ct)).ConfigureAwait(false))
                .Select(r => new ReturnReceiptLine(r.ReceiptId, r.ReceiptNumber, r.PartnerId, r.DepotId, r.WarehouseId, r.CurrencyCode.Trim(), r.ExchangeRate, r.LineId,
                    r.ItemVariantId, r.UomId, r.UomFactor, r.AcceptedQtyBase, r.UnitPrice, r.DiscountPct, r.VatRateId, r.VatPercent, r.UnitCostRon, r.CostCenterId, r.ProjectId,
                    r.TrackingId, r.Seq, r.TrackingQtyBase, r.LotId, r.LotCode, r.SerialId, r.SerialNo, r.ReturnedBase, r.LineReturnedValidatedBase, r.InvoicedBase))];

    public async Task<ReturnWritten> SaveAsync(int companyId, ReturnSave s, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierReturn_Save", new
        {
            s.Id, CompanyId = companyId, s.TransactionTypeId, s.PartnerId, s.DepotId, s.WarehouseId, ReturnDate = s.ReturnDate.ToDateTime(TimeOnly.MinValue), s.CurrencyCode,
            s.ExchangeRate, s.ReasonId, s.Reason, s.ExpectCreditNote, s.TransportUit, s.VehicleNo, s.DriverName, s.Notes, s.NetAmount, s.NetAmountRon, s.VatAmountRon,
            s.CostAmountRon, Lines = JsonSerializer.Serialize(s.Lines), s.RowVersion, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(x => (int)x.LineNumber, x => x.LineId);
        return new ReturnWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_SupplierReturn_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Today = today.ToDateTime(TimeOnly.MinValue), ActorId = userId,
        }, ct));

    public Task SetMovementsAsync(int companyId, long id, IReadOnlyList<ReturnMovement> movements, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierReturn_SetMovements", new
        {
            CompanyId = companyId, Id = id,
            Rows = JsonSerializer.Serialize(movements.Select(m => new { m.LineId, StockMovementId = m.StockMovementId == 0 ? (long?)null : m.StockMovementId, m.CostAmountRon })),
        }, ct));

    public Task CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierReturn_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateTime ReturnDate, byte Status, string CurrencyCode,
        decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, bool ExpectCreditNote, byte[] RowVersion);

    private sealed record HeaderRow(long Id, string? Number, int TransactionTypeId, string TransactionCode, byte TransactionMode, int PartnerId, string PartnerName, int? DepotId,
        int WarehouseId, DateTime ReturnDate, string CurrencyCode, decimal ExchangeRate, int? ReasonId, string? Reason, bool ExpectCreditNote, string? TransportUit,
        string? VehicleNo, string? DriverName, byte Status, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, decimal CostAmountRon, DateTime? ValidatedAt,
        int? ValidatedBy, string? Notes, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal UomFactor, decimal Qty,
        decimal QtyBase, int? LotId, string? LotCode, int? SerialId, string? SerialNo, long? SourceReceiptLineId, long? SourceTrackingId, long? SourceReceiptId,
        string? SourceReceiptNumber, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon,
        decimal? UnitCostRon, decimal? CostAmountRon, int? CostCenterId, int? ProjectId, long? StockMovementId);

    private sealed record ReceiptLineRow(long ReceiptId, string ReceiptNumber, int PartnerId, int? DepotId, int WarehouseId, string CurrencyCode, decimal ExchangeRate,
        long LineId, int ItemVariantId, int UomId, decimal UomFactor, decimal AcceptedQtyBase, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent,
        decimal UnitCostRon, int? CostCenterId, int? ProjectId, long TrackingId, short Seq, decimal TrackingQtyBase, int? LotId, string? LotCode, int? SerialId,
        string? SerialNo, decimal ReturnedBase, decimal LineReturnedValidatedBase, decimal InvoicedBase);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);
}

/// <summary>Returul ca document sursă pentru factura de stornare FS-RT (A5): grupul CREDIT pe linie, în cantitate de bază.</summary>
public sealed class SupplierReturnLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.SupplierReturn;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(Command(new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses), query.PartnerId, query.WarehouseId, query.CurrencyCode,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocDate), r.Status, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(Command(new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("purch.usp_SupplierReturn_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(long DocumentId, string Number, DateTime DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Câte retururi au fost create cu o tranzacție (Nucleu 3.6.1, 50047).</summary>
public sealed class SupplierReturnUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(new CommandDefinition("purch.usp_SupplierReturn_Source",
            new { CompanyId = 0, Mode = (byte)3, Ids = transactionTypeId.ToString(CultureInfo.InvariantCulture) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>Contarea returului (A4 4.7): TVA-ul nefacturat (și, fără Stocuri, marfa) prin modelul ReturFurnizorValidat din C2; ieșirea din stoc o contează mișcarea.</summary>
public sealed class PostReturnEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<ReturFurnizorValidat>
{
    public Task HandleAsync(ReturFurnizorValidat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(ReturFurnizorValidat), evt.CompanyId, evt.Accounting, ct);
    }
}
