using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Facturile de furnizor prin purch.usp_SupplierInvoice_* (A5 7).</summary>
public sealed class SupplierInvoiceStore(IDbSession session) : ISupplierInvoiceStore
{
    public async Task<IReadOnlyList<SupplierInvoiceRow>> ListAsync(int companyId, SupplierInvoiceStatus? status, int? partnerId, DateOnly? from, DateOnly? to,
        CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_SupplierInvoice_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, From = from?.ToDateTime(TimeOnly.MinValue),
            To = to?.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)).Select(r => new SupplierInvoiceRow(r.Id, (SupplierInvoiceKind)r.DocKind, r.Number, r.SupplierDocNo, r.PartnerId, r.PartnerName,
            DateOnly.FromDateTime(r.DocumentDate), DateOnly.FromDateTime(r.AccountingDate), (SupplierInvoiceStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.TotalAmount,
            r.TotalAmountRon, r.MatchStatus, r.ApprovalStatus, r.PaymentBlockReason, r.EInvoiceStatus, r.TransactionCode, r.RowVersion))];

    public async Task<SupplierInvoiceDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierInvoice_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var vat = (await sets.ReadAsync<VatRow>().ConfigureAwait(false)).ToList();
        var schedule = (await sets.ReadAsync<ScheduleRow>().ConfigureAwait(false)).ToList();
        var splits = (await sets.ReadAsync<SplitRow>().ConfigureAwait(false)).ToList();
        var matches = (await sets.ReadAsync<MatchRow>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        return new SupplierInvoiceDetail(
            new SupplierInvoiceHeaderDto(h.Id, (SupplierInvoiceKind)h.DocKind, h.Number, h.TransactionTypeId, h.TransactionCode, (TransactionMode)h.TransactionMode, h.Behavior,
                h.PartnerId, h.PartnerName, h.SupplierDocNo, DateOnly.FromDateTime(h.DocumentDate), Date(h.ReceivedDate), DateOnly.FromDateTime(h.AccountingDate),
                h.CurrencyCode.Trim(), h.ExchangeRate, Date(h.ExchangeRateDate), h.IsVatOnCollection, h.IsReverseCharge, h.EInvoiceStatus, h.EInvoiceIndexNo, h.ReversedInvoiceId,
                h.IsInternalReversal, h.MatchStatus, h.ApprovalStatus, h.PaymentBlockReason, (SupplierInvoiceStatus)h.Status, h.NetAmount, h.VatAmount, h.TotalAmount,
                h.NetAmountRon, h.VatAmountRon, h.TotalAmountRon, h.SupplierTotalAmount, h.CostCenterId, h.ProjectId, h.WarehouseId, h.ReceiptId, h.Notes, h.ValidatedAt,
                h.RowVersion, h.RequiredApprovalLevel, h.CurrentApprovalLevel, h.CreatedBy, h.SubmittedBy),
            [.. lines.Select(l => new SupplierInvoiceLineDto(l.Id, l.LineNumber, (InvoiceLineKind)l.LineKind, l.ItemVariantId, l.VariantCode, l.VariantName, l.ItemId,
                l.IsStockable, l.UomId, l.UomCode, l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon, l.VatRateId, l.VatRateCode, l.VatPercent,
                l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType, l.SourceDocumentId,
                l.SourceLineId, l.SourceNumber, l.Notes, l.AdvanceInvoiceId, l.NonStockAssetKind, l.AssetReleaseReason, l.ReceiptNetAmountRon))],
            [.. vat.Select(v => new InvoiceVatDto(v.VatRateId, v.VatRateCode, v.VatPercent, v.VatOperationType, v.BaseAmount, v.VatCalculated, v.VatDocument, v.VatAmount))],
            [.. schedule.Select(s => new InvoiceScheduleDto(s.Seq, DateOnly.FromDateTime(s.DueDate), s.Amount))],
            [.. splits.Select(x => new InvoiceSplitDto(x.LineId, x.CostCenterId, x.ProjectId, x.Pct, x.Amount, x.AmountRon))],
            [.. matches.Select(m => new InvoiceMatchDto(m.Id, m.LineId, m.OrderLineId, m.ReceiptLineId, m.MatchedQty, m.OrderPrice, m.ReceiptPrice, m.InvoicePrice, m.QtyDiff,
                m.PriceDiffAmountRon, (InvoiceMatchResult)m.Result, m.Decision is { } d ? (MatchDecision)d : null, m.Reason, m.DecidedBy, m.DecidedAt, m.LandedCostId))]);
    }

    public async Task<IReadOnlyList<InvoiceSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceRow>(Command("purch.usp_SupplierInvoice_SourceLines", new
        {
            CompanyId = companyId, Picks = JsonSerializer.Serialize(picks.Select(p => new { p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, Qty = p.Qty ?? 0m })),
        }, ct)).ConfigureAwait(false)).Select(r => new InvoiceSourceLine(r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.PickQtyBase, r.ItemVariantId, r.UomId,
            r.UomFactor, r.UnitPrice, r.DiscountPct, r.VatRateId, r.CostCenterId, r.ProjectId, r.PartnerId, r.CurrencyCode.Trim(), r.ExchangeRate, r.IsStockable, r.SourceNumber,
            r.ReceiptVatPerBaseRon, r.AlreadyInvoicedAtReceipt == 1, r.VatOperationType, r.DeductiblePct, r.LineKind, r.NonStockAssetKind, r.ReceiptNetPerBaseRon))];

    public async Task<InvoicePartnerData?> GetPartnerAsync(int companyId, int partnerId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<PartnerRow>(Command("purch.usp_SupplierInvoice_PartnerData", new { CompanyId = companyId, PartnerId = partnerId }, ct))
            .ConfigureAwait(false) is { } p
            ? new InvoicePartnerData(p.PartnerId, p.CountryCode.Trim(), p.IsEu, p.VatPayer, p.VatOnCollection, p.AnafInactive, p.IsActive, p.IsSupplier, p.IsBlocked,
                p.PaymentTermDays, p.TermsCurrencyCode?.Trim())
            : null;

    public async Task<IReadOnlyDictionary<int, decimal>> GetVatPercentsAsync(IReadOnlyCollection<int> vatRateIds, CancellationToken ct) =>
        vatRateIds.Count == 0
            ? new Dictionary<int, decimal>()
            : (await session.Connection.QueryAsync<(int Id, decimal Percent)>(new CommandDefinition("SELECT Id, [Percent] FROM core.VatRate WHERE Id IN @Ids",
                new { Ids = vatRateIds }, session.Transaction, cancellationToken: ct)).ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.Percent);

    public async Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave s, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierInvoice_Save", new
        {
            s.Id, CompanyId = companyId, DocKind = (byte)s.DocKind, s.TransactionTypeId, s.PartnerId, s.SupplierDocNo, DocumentDate = s.DocumentDate.ToDateTime(TimeOnly.MinValue),
            ReceivedDate = s.ReceivedDate?.ToDateTime(TimeOnly.MinValue), AccountingDate = s.AccountingDate.ToDateTime(TimeOnly.MinValue), s.CurrencyCode, s.ExchangeRate,
            ExchangeRateDate = s.ExchangeRateDate?.ToDateTime(TimeOnly.MinValue), s.IsVatOnCollection, s.EInvoiceStatus, s.EInvoiceIndexNo, s.SupplierTotalAmount, s.CostCenterId,
            s.ProjectId, s.WarehouseId, s.ReversedInvoiceId, s.Notes, s.NetAmount, s.VatAmount, s.NetAmountRon, s.VatAmountRon,
            Lines = JsonSerializer.Serialize(s.Lines.Select(l => new
            {
                l.LineNumber, LineKind = (byte)l.LineKind, l.ItemVariantId, l.UomId, l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon,
                l.VatRateId, l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType,
                l.SourceDocumentId, l.SourceLineId, l.Notes, l.AdvanceInvoiceId, l.NonStockAssetKind, l.ReceiptNetAmountRon,
            })),
            Vat = JsonSerializer.Serialize(s.Vat),
            Schedule = JsonSerializer.Serialize(s.Schedule.Select(x => new { x.Seq, DueDate = x.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), x.Amount })),
            s.RowVersion, ActorId = userId, s.AdvanceOrderId,
            Splits = s.Splits is { Count: > 0 } ? JsonSerializer.Serialize(s.Splits) : null,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(x => (int)x.LineNumber, x => x.LineId);
        return new InvoiceWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, byte? paymentBlockReason, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_SupplierInvoice_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Today = today.ToDateTime(TimeOnly.MinValue), PaymentBlockReason = paymentBlockReason, ActorId = userId,
        }, ct));

    public Task CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoice_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public async Task<MatchData> GetMatchDataAsync(int companyId, long invoiceId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierInvoice_MatchData", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false);
        var lines = (await sets.ReadAsync<MatchSourceData>().ConfigureAwait(false)).ToList();
        var tracking = (await sets.ReadAsync<ReceiptTrackingRow>().ConfigureAwait(false)).ToList();
        return new MatchData(lines, tracking);
    }

    public async Task<IReadOnlyDictionary<int, int?>> GetCostCenterResponsiblesAsync(IReadOnlyCollection<int> costCenterIds, CancellationToken ct) =>
        costCenterIds.Count == 0
            ? new Dictionary<int, int?>()
            : (await session.Connection.QueryAsync<(int Id, int? ResponsibleUserId)>(new CommandDefinition(
                "SELECT Id, ResponsibleUserId FROM core.DimensionValue WHERE Id IN @Ids", new { Ids = costCenterIds }, session.Transaction, cancellationToken: ct))
                .ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.ResponsibleUserId);

    public Task<byte[]> SaveMatchesAsync(int companyId, long invoiceId, IReadOnlyList<MatchOutcome> outcomes, InvoiceMatchStatus status, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_SupplierInvoice_SaveMatches", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, MatchStatus = (byte)status,
            Matches = JsonSerializer.Serialize(outcomes.Select(o => new
            {
                o.LineId, o.OrderLineId, o.ReceiptLineId, o.MatchedQty, o.OrderPrice, o.ReceiptPrice, o.InvoicePrice, o.QtyDiff, o.PriceDiffAmountRon, Result = (byte)o.Result,
            })),
        }, ct));

    public async Task<InvoiceMatchStatus> DecideMatchAsync(int companyId, long invoiceId, long matchId, MatchDecision decision, string? reason, int? landedCostId, int userId,
        CancellationToken ct) =>
        (InvoiceMatchStatus)await session.Connection.QuerySingleAsync<byte>(Command("purch.usp_SupplierInvoice_DecideMatch", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, MatchId = matchId, Decision = (byte)decision, Reason = reason, LandedCostId = landedCostId, ActorId = userId,
        }, ct)).ConfigureAwait(false);

    public Task SetPaymentBlockAsync(int companyId, long invoiceId, byte? reason, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoice_SetBlock", new { CompanyId = companyId, InvoiceId = invoiceId, Reason = reason }, ct));

    public Task SetLineKindAsync(int companyId, long invoiceId, long lineId, InvoiceLineKind kind, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoiceLine_SetKind",
            new { CompanyId = companyId, InvoiceId = invoiceId, LineId = lineId, LineKind = (byte)kind, UserId = userId }, ct));

    public Task ReleaseAssetLineAsync(int companyId, long invoiceId, long lineId, string reason, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoiceLine_ReleaseAsset",
            new { CompanyId = companyId, InvoiceId = invoiceId, LineId = lineId, Reason = reason, UserId = userId }, ct));

    public Task<byte> ApprovalAsync(int companyId, long invoiceId, byte action, byte? decision, string? comment, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte>(Command("purch.usp_SupplierInvoice_Approval", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, Action = action, Decision = decision, Comment = comment, ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<OpenAdvance>> GetOpenAdvancesAsync(int companyId, long invoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<OpenAdvance>(Command("purch.usp_SupplierInvoice_OpenAdvances", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false)).Select(a => a with { CurrencyCode = a.CurrencyCode.Trim() })];

    public Task<long> ReverseAsync(int companyId, long id, string number, DateOnly accountingDate, string? reason, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(Command("purch.usp_SupplierInvoice_Reverse", new
        {
            CompanyId = companyId, Id = id, Number = number, AccountingDate = accountingDate.ToDateTime(TimeOnly.MinValue), Reason = reason, ActorId = userId,
        }, ct));

    public async Task<InvoiceMatchStatus> CloseCreditRequestsAsync(int companyId, long invoiceId, string reason, int userId, CancellationToken ct) =>
        (InvoiceMatchStatus)await session.Connection.QuerySingleAsync<byte>(Command("purch.usp_SupplierInvoice_CloseCreditRequests", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, Reason = reason, ActorId = userId,
        }, ct)).ConfigureAwait(false);

    private static DateOnly? Date(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(long Id, byte DocKind, string? Number, string SupplierDocNo, int PartnerId, string PartnerName, DateTime DocumentDate, DateTime AccountingDate,
        byte Status, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason,
        byte EInvoiceStatus, string TransactionCode, byte[] RowVersion);

    private sealed record HeaderRow(long Id, byte DocKind, string? Number, int TransactionTypeId, string TransactionCode, byte TransactionMode, string Behavior, int PartnerId,
        string PartnerName, string SupplierDocNo, DateTime DocumentDate, DateTime? ReceivedDate, DateTime AccountingDate, string CurrencyCode, decimal ExchangeRate,
        DateTime? ExchangeRateDate, bool IsVatOnCollection, bool IsReverseCharge, byte EInvoiceStatus, string? EInvoiceIndexNo, long? ReversedInvoiceId, bool IsInternalReversal,
        byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason, byte Status, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon,
        decimal VatAmountRon, decimal TotalAmountRon, decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId, int? WarehouseId, long? ReceiptId, string? Notes,
        DateTime? ValidatedAt, int CreatedBy, byte[] RowVersion, byte? RequiredApprovalLevel, byte? CurrentApprovalLevel, int? SubmittedBy);

    private sealed record SplitRow(long LineId, int? CostCenterId, int? ProjectId, decimal? Pct, decimal? Amount, decimal AmountRon);

    private sealed record MatchRow(long Id, long LineId, long? OrderLineId, long? ReceiptLineId, decimal MatchedQty, decimal? OrderPrice, decimal? ReceiptPrice,
        decimal InvoicePrice, decimal QtyDiff, decimal PriceDiffAmountRon, byte Result, byte? Decision, string? Reason, int? DecidedBy, DateTime? DecidedAt, int? LandedCostId);

    private sealed record LineRow(long Id, short LineNumber, byte LineKind, int ItemVariantId, string VariantCode, string VariantName, int ItemId, bool IsStockable, int UomId,
        string UomCode, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, decimal NetAmount, decimal NetAmountRon, int VatRateId,
        string VatRateCode, decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon, decimal ReceiptVatAmountRon,
        int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber, string? Notes,
        long? AdvanceInvoiceId, byte NonStockAssetKind, string? AssetReleaseReason, decimal ReceiptNetAmountRon);

    private sealed record VatRow(int VatRateId, string VatRateCode, decimal VatPercent, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal? VatDocument,
        decimal VatAmount);

    private sealed record ScheduleRow(short Seq, DateTime DueDate, decimal Amount);

    private sealed record SourceRow(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
        decimal UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, decimal ExchangeRate, bool IsStockable,
        string? SourceNumber, decimal ReceiptVatPerBaseRon, int AlreadyInvoicedAtReceipt, string? VatOperationType, decimal? DeductiblePct, byte? LineKind,
        byte NonStockAssetKind, decimal ReceiptNetPerBaseRon);

    private sealed record PartnerRow(int PartnerId, string CountryCode, bool IsEu, bool VatPayer, bool VatOnCollection, bool AnafInactive, bool IsActive, bool IsSupplier,
        bool IsBlocked, short? PaymentTermDays, string? TermsCurrencyCode);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long LineId);
}

/// <summary>Factura ca document sursă: nota de credit FS-FF (CREDIT), NIR-ul din factură NIR-FF (RECEIVE), DVI-ul și NIR-ul de import (A6).</summary>
public sealed class SupplierInvoiceLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.SupplierInvoice;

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
        new("purch.usp_SupplierInvoice_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(long DocumentId, string Number, DateTime DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Câte facturi au fost create cu o tranzacție (Nucleu 3.6.1, 50047).</summary>
public sealed class SupplierInvoiceUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(new CommandDefinition("purch.usp_SupplierInvoice_Source",
            new { CompanyId = 0, Mode = (byte)3, Ids = transactionTypeId.ToString(CultureInfo.InvariantCulture) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>Contarea diferențelor acceptate pe factura de furnizor (A5 4.4): cantitatea în plus pe cheltuială, diferența de preț fără Stocuri pe marfă.</summary>
public sealed class PostInvoiceDifferenceEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<DiferentaFacturaFurnizorAcceptata>
{
    public Task HandleAsync(DiferentaFacturaFurnizorAcceptata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(DiferentaFacturaFurnizorAcceptata), evt.CompanyId, evt.Accounting, ct);
    }
}

/// <summary>Liniile de imobilizare ale facturilor validate (02.15 M2.4), pentru Mijloace fixe; valoarea capitalizată cu regulile contării (SupplierInvoiceRules).</summary>
public sealed class AssetPurchaseLineReader(IDbSession session) : IAssetPurchaseLineReader
{
    public async Task<IReadOnlyList<AssetPurchaseLineDto>> ListAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("purch.usp_SupplierInvoice_AssetLines",
            new { CompanyId = companyId, LineIds = lineIds is null ? null : JsonSerializer.Serialize(lineIds) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetPurchaseLineDto(r.InvoiceId, r.Number, DateOnly.FromDateTime(r.DocumentDate), DateOnly.FromDateTime(r.AccountingDate),
            r.PartnerId, r.PartnerName, r.LineId, r.LineNumber, r.NonStockAssetKind, r.ItemId, r.ItemVariantId, r.VariantCode, r.VariantName, r.QtyBase, r.NetAmountRon,
            Value(r), r.CostCenterId, r.ProjectId, r.InvoiceStatus, SupplierDocNo: r.SupplierDocNo))];
    }

    public async Task<IReadOnlyList<AssetPurchaseLineDto>> ListReceiptLinesAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ReceiptRow>(new CommandDefinition("purch.usp_GoodsReceipt_AssetLines",
            new { CompanyId = companyId, LineIds = lineIds is null ? null : JsonSerializer.Serialize(lineIds) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetPurchaseLineDto(r.ReceiptId, r.Number, DateOnly.FromDateTime(r.ReceiptDate), DateOnly.FromDateTime(r.AccountingDate),
            r.PartnerId, r.PartnerName, r.LineId, r.LineNumber, r.NonStockAssetKind, r.ItemId, r.ItemVariantId, r.VariantCode, r.VariantName, r.QtyBase, r.NetAmountRon,
            r.ValueRon, r.CostCenterId, r.ProjectId, r.ReceiptStatus, PurchaseDocumentTypes.GoodsReceipt))];
    }

    // Ca SupplierInvoiceRules.CapitalizedValue, in lei: netul plus TVA-ul nedeductibil, fara taxarea inversa.
    private static decimal Value(Row r) => IntraEuVatRules.ReverseChargeTypes.Contains(r.VatOperationType)
        ? r.NetAmountRon
        : r.NetAmountRon + r.VatAmountRon - decimal.Round(r.VatAmountRon * r.DeductiblePct / 100m, 2, MidpointRounding.AwayFromZero);

    private sealed record Row(long InvoiceId, string Number, DateTime DocumentDate, DateTime AccountingDate, int PartnerId, string PartnerName, long LineId, short LineNumber,
        byte NonStockAssetKind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase, decimal NetAmountRon, decimal VatAmountRon,
        decimal DeductiblePct, string VatOperationType, int? CostCenterId, int? ProjectId, byte InvoiceStatus, string? SupplierDocNo);

    private sealed record ReceiptRow(long ReceiptId, string Number, DateTime ReceiptDate, DateTime AccountingDate, int PartnerId, string PartnerName, long LineId,
        short LineNumber, byte NonStockAssetKind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase, decimal NetAmountRon,
        decimal ValueRon, int? CostCenterId, int? ProjectId, byte ReceiptStatus);
}

/// <summary>Nota „Nu e imobilizare” (ImobilizareReincadrata, M2.4): „6xx = 231.PRL”.</summary>
public sealed class PostAssetReleaseEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<ImobilizareReincadrata>
{
    public Task HandleAsync(ImobilizareReincadrata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(ImobilizareReincadrata), evt.CompanyId, evt.Accounting, ct);
    }
}
