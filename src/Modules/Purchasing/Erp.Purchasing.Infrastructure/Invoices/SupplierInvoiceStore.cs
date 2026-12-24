using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Facturile de furnizor prin purch.usp_SupplierInvoice_* (A5 7).</summary>
public sealed class SupplierInvoiceStore(IDbSession session) : ISupplierInvoiceStore
{
    public async Task<IReadOnlyList<SupplierInvoiceRow>> ListAsync(int companyId, SupplierInvoiceStatus? status, int? partnerId, DateOnly? from, DateOnly? to,
        CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(session.Proc("purch.usp_SupplierInvoice_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, PartnerId = partnerId, From = from,
            To = to,
        }, ct)).ConfigureAwait(false)).Select(r => new SupplierInvoiceRow(r.Id, (SupplierInvoiceKind)r.DocKind, r.Number, r.SupplierDocNo, r.PartnerId, r.PartnerName,
            r.DocumentDate, r.AccountingDate, (SupplierInvoiceStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.TotalAmount,
            r.TotalAmountRon, r.MatchStatus, r.ApprovalStatus, r.PaymentBlockReason, r.EInvoiceStatus, r.TransactionCode, r.RowVersion))];

    public async Task<CostSourcePage<SupplierInvoiceRow>> RegisterAsync(int companyId, SupplierInvoiceStatus? status, bool blockedOnly, CostSourceSearch search,
        CancellationToken ct)
    {
        // Două seturi: rândurile paginii și totalul pe filtru, numărat separat (o pagină de dincolo de capăt e goală, dar își păstrează totalul).
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_SupplierInvoice_Register", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status, BlockedOnly = blockedOnly, Search = search.Text, search.Skip, search.Take,
        }, ct)).ConfigureAwait(false);
        var rows = (await sets.ReadAsync<ListRow>().ConfigureAwait(false)).ToList();
        return new(await sets.ReadSingleAsync<int>().ConfigureAwait(false), [.. rows.Select(r => new SupplierInvoiceRow(r.Id, (SupplierInvoiceKind)r.DocKind, r.Number, r.SupplierDocNo,
            r.PartnerId, r.PartnerName, r.DocumentDate, r.AccountingDate, (SupplierInvoiceStatus)r.Status, r.CurrencyCode.Trim(), r.NetAmount, r.TotalAmount,
            r.TotalAmountRon, r.MatchStatus, r.ApprovalStatus, r.PaymentBlockReason, r.EInvoiceStatus, r.TransactionCode, r.RowVersion))]);
    }

    public async Task<SupplierInvoiceDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_SupplierInvoice_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var vat = (await sets.ReadAsync<InvoiceVatDto>().ConfigureAwait(false)).ToList();
        var schedule = (await sets.ReadAsync<InvoiceScheduleDto>().ConfigureAwait(false)).ToList();
        var splits = (await sets.ReadAsync<InvoiceSplitDto>().ConfigureAwait(false)).ToList();
        var matches = (await sets.ReadAsync<MatchRow>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        return new SupplierInvoiceDetail(
            new SupplierInvoiceHeaderDto(h.Id, (SupplierInvoiceKind)h.DocKind, h.Number, h.TransactionTypeId, h.TransactionCode, (TransactionMode)h.TransactionMode, h.Behavior,
                h.PartnerId, h.PartnerName, h.SupplierDocNo, h.DocumentDate, h.ReceivedDate, h.AccountingDate,
                h.CurrencyCode.Trim(), h.ExchangeRate, h.ExchangeRateDate, h.IsVatOnCollection, h.IsReverseCharge, h.EInvoiceStatus, h.EInvoiceIndexNo, h.ReversedInvoiceId,
                h.IsInternalReversal, h.MatchStatus, h.ApprovalStatus, h.PaymentBlockReason, (SupplierInvoiceStatus)h.Status, h.NetAmount, h.VatAmount, h.TotalAmount,
                h.NetAmountRon, h.VatAmountRon, h.TotalAmountRon, h.SupplierTotalAmount, h.CostCenterId, h.ProjectId, h.WarehouseId, h.ReceiptId, h.Notes, h.ValidatedAt,
                h.RowVersion, h.RequiredApprovalLevel, h.CurrentApprovalLevel, h.CreatedBy, h.SubmittedBy, h.CreditReason is { } reason ? (CreditNoteReason)reason : null),
            [.. lines.Select(l => new SupplierInvoiceLineDto(l.Id, l.LineNumber, (InvoiceLineKind)l.LineKind, l.ItemVariantId, l.VariantCode, l.VariantName, l.ItemId,
                l.IsStockable, l.UomId, l.UomCode, l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon, l.VatRateId, l.VatRateCode, l.VatPercent,
                l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType, l.SourceDocumentId,
                l.SourceLineId, l.SourceNumber, l.Notes, l.AdvanceInvoiceId, l.NonStockAssetKind, l.AssetReleaseReason, l.ReceiptNetAmountRon))],
            [.. vat],
            [.. schedule],
            [.. splits],
            [.. matches.Select(m => new InvoiceMatchDto(m.Id, m.LineId, m.OrderLineId, m.ReceiptLineId, m.MatchedQty, m.OrderPrice, m.ReceiptPrice, m.InvoicePrice, m.QtyDiff,
                m.PriceDiffAmountRon, (InvoiceMatchResult)m.Result, m.Decision is { } d ? (MatchDecision)d : null, m.Reason, m.DecidedBy, m.DecidedAt, m.LandedCostId))]);
    }

    public async Task<IReadOnlyList<InvoiceSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SourceRow>(session.Proc("purch.usp_SupplierInvoice_SourceLines", new
        {
            CompanyId = companyId, Picks = JsonSerializer.Serialize(picks.Select(p => new { p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, Qty = p.Qty ?? 0m })),
        }, ct)).ConfigureAwait(false)).Select(r => new InvoiceSourceLine(r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.PickQtyBase, r.ItemVariantId, r.UomId,
            r.UomFactor, r.UnitPrice, r.DiscountPct, r.VatRateId, r.CostCenterId, r.ProjectId, r.PartnerId, r.CurrencyCode.Trim(), r.ExchangeRate, r.IsStockable, r.SourceNumber,
            r.ReceiptVatPerBaseRon, r.AlreadyInvoicedAtReceipt == 1, r.VatOperationType, r.DeductiblePct, r.LineKind, r.NonStockAssetKind, r.ReceiptNetPerBaseRon))];

    public async Task<IReadOnlyList<CreditSourceQty>> GetCreditContextAsync(int companyId, IReadOnlyCollection<(string SourceDocumentType, long SourceLineId)> lines,
        long? excludeNoteId, bool lockSources, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CreditSourceQty>(session.Proc("purch.usp_SupplierInvoice_CreditContext", new
        {
            CompanyId = companyId,
            InvoiceLineIds = Tvp.Ids(lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(l => l.SourceLineId).Distinct(), "core.BigIdList"),
            ReturnLineIds = Tvp.Ids(lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierReturn).Select(l => l.SourceLineId).Distinct(), "core.BigIdList"),
            ExcludeId = excludeNoteId, Lock = lockSources,
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<ReceiptLineInvoice>> GetReceiptLineInvoicesAsync(int companyId, IReadOnlyCollection<long> receiptLineIds,
        IReadOnlyCollection<long> excludeInvoiceIds, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ReceiptLineInvoice>(session.Proc("purch.usp_SupplierInvoice_ReceiptLineInvoices", new
        {
            CompanyId = companyId, ReceiptLineIds = Tvp.Ids(receiptLineIds.Distinct(), "core.BigIdList"), ExcludeIds = Tvp.Ids(excludeInvoiceIds.Distinct(), "core.BigIdList"),
        }, ct)).ConfigureAwait(false)];

    public Task<bool> AreSourcesValidatedAsync(int companyId, long invoiceId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<bool>(session.Proc("purch.usp_SupplierInvoice_SourcesValidated", new { CompanyId = companyId, InvoiceId = invoiceId }, ct));

    public async Task<InvoicePartnerData?> GetPartnerAsync(int companyId, int partnerId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<PartnerRow>(session.Proc("purch.usp_SupplierInvoice_PartnerData", new { CompanyId = companyId, PartnerId = partnerId }, ct))
            .ConfigureAwait(false) is { } p
            ? new InvoicePartnerData(p.PartnerId, p.CountryCode.Trim(), p.IsEu, p.VatPayer, p.VatOnCollection, p.AnafInactive, p.IsActive, p.IsSupplier, p.IsBlocked,
                p.PaymentTermDays, p.TermsCurrencyCode?.Trim())
            : null;

    public async Task<IReadOnlyDictionary<int, decimal>> GetVatPercentsAsync(IReadOnlyCollection<int> vatRateIds, CancellationToken ct) =>
        vatRateIds.Count == 0
            ? new Dictionary<int, decimal>()
            : (await session.Connection.QueryAsync<(int Id, decimal Percent)>(session.Sql("SELECT Id, [Percent] FROM core.VatRate WHERE Id IN @Ids",
                new { Ids = vatRateIds }, ct)).ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.Percent);

    public async Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave s, int userId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_SupplierInvoice_Save", new
        {
            s.Id, CompanyId = companyId, DocKind = (byte)s.DocKind, s.TransactionTypeId, s.PartnerId, s.SupplierDocNo, DocumentDate = s.DocumentDate,
            ReceivedDate = s.ReceivedDate, AccountingDate = s.AccountingDate, s.CurrencyCode, s.ExchangeRate,
            ExchangeRateDate = s.ExchangeRateDate, s.IsVatOnCollection, s.EInvoiceStatus, s.EInvoiceIndexNo, s.SupplierTotalAmount, s.CostCenterId,
            s.ProjectId, s.WarehouseId, s.ReversedInvoiceId, s.Notes, s.NetAmount, s.VatAmount, s.NetAmountRon, s.VatAmountRon,
            Lines = JsonSerializer.Serialize(s.Lines.Select(l => new
            {
                l.LineNumber, LineKind = (byte)l.LineKind, l.ItemVariantId, l.UomId, l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon,
                l.VatRateId, l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType,
                l.SourceDocumentId, l.SourceLineId, l.Notes, l.AdvanceInvoiceId, l.NonStockAssetKind, l.ReceiptNetAmountRon,
            })),
            Vat = JsonSerializer.Serialize(s.Vat),
            Schedule = JsonSerializer.Serialize(s.Schedule.Select(x => new { x.Seq, DueDate = x.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), x.Amount })),
            s.RowVersion, ActorId = userId, s.AdvanceOrderId, CreditReason = (byte?)s.CreditReason,
            Splits = s.Splits is { Count: > 0 } ? JsonSerializer.Serialize(s.Splits) : null,
        }, ct)).ConfigureAwait(false);
        var saved = await sets.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await sets.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(x => (int)x.LineNumber, x => x.LineId);
        return new InvoiceWritten(saved.Id, saved.RowVersion, ids);
    }

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, byte? paymentBlockReason, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("purch.usp_SupplierInvoice_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number, Today = today, PaymentBlockReason = paymentBlockReason, ActorId = userId,
        }, ct));

    public Task CancelAsync(int companyId, long id, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierInvoice_Cancel", new { CompanyId = companyId, Id = id, ActorId = userId }, ct));

    public async Task<MatchData> GetMatchDataAsync(int companyId, long invoiceId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_SupplierInvoice_MatchData", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false);
        var lines = (await sets.ReadAsync<MatchSourceData>().ConfigureAwait(false)).ToList();
        var tracking = (await sets.ReadAsync<ReceiptTrackingRow>().ConfigureAwait(false)).ToList();
        return new MatchData(lines, tracking);
    }

    public async Task<IReadOnlyDictionary<int, int?>> GetCostCenterResponsiblesAsync(IReadOnlyCollection<int> costCenterIds, CancellationToken ct) =>
        costCenterIds.Count == 0
            ? new Dictionary<int, int?>()
            : (await session.Connection.QueryAsync<(int Id, int? ResponsibleUserId)>(session.Sql(
                "SELECT Id, ResponsibleUserId FROM core.DimensionValue WHERE Id IN @Ids", new { Ids = costCenterIds }, ct))
                .ConfigureAwait(false)).ToDictionary(r => r.Id, r => r.ResponsibleUserId);

    public Task<byte[]> SaveMatchesAsync(int companyId, long invoiceId, IReadOnlyList<MatchOutcome> outcomes, InvoiceMatchStatus status, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("purch.usp_SupplierInvoice_SaveMatches", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, MatchStatus = (byte)status,
            Matches = JsonSerializer.Serialize(outcomes.Select(o => new
            {
                o.LineId, o.OrderLineId, o.ReceiptLineId, o.MatchedQty, o.OrderPrice, o.ReceiptPrice, o.InvoicePrice, o.QtyDiff, o.PriceDiffAmountRon, Result = (byte)o.Result,
            })),
        }, ct));

    public async Task<InvoiceMatchStatus> DecideMatchAsync(int companyId, long invoiceId, long matchId, MatchDecision decision, string? reason, int? landedCostId, int userId,
        CancellationToken ct) =>
        (InvoiceMatchStatus)await session.Connection.QuerySingleAsync<byte>(session.Proc("purch.usp_SupplierInvoice_DecideMatch", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, MatchId = matchId, Decision = (byte)decision, Reason = reason, LandedCostId = landedCostId, ActorId = userId,
        }, ct)).ConfigureAwait(false);

    public Task SetPaymentBlockAsync(int companyId, long invoiceId, byte? reason, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierInvoice_SetBlock", new { CompanyId = companyId, InvoiceId = invoiceId, Reason = reason }, ct));

    public Task SetLineKindAsync(int companyId, long invoiceId, long lineId, InvoiceLineKind kind, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierInvoiceLine_SetKind",
            new { CompanyId = companyId, InvoiceId = invoiceId, LineId = lineId, LineKind = (byte)kind, UserId = userId }, ct));

    public Task ReleaseAssetLineAsync(int companyId, long invoiceId, long lineId, string reason, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_SupplierInvoiceLine_ReleaseAsset",
            new { CompanyId = companyId, InvoiceId = invoiceId, LineId = lineId, Reason = reason, UserId = userId }, ct));

    public Task<byte> ApprovalAsync(int companyId, long invoiceId, byte action, byte? decision, string? comment, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte>(session.Proc("purch.usp_SupplierInvoice_Approval", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, Action = action, Decision = decision, Comment = comment, ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<OpenAdvance>> GetOpenAdvancesAsync(int companyId, long invoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<OpenAdvance>(session.Proc("purch.usp_SupplierInvoice_OpenAdvances", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false)).Select(a => a with { CurrencyCode = a.CurrencyCode.Trim() })];

    public Task<long> ReverseAsync(int companyId, long id, string number, DateOnly accountingDate, string? reason, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(session.Proc("purch.usp_SupplierInvoice_Reverse", new
        {
            CompanyId = companyId, Id = id, Number = number, AccountingDate = accountingDate, Reason = reason, ActorId = userId,
        }, ct));

    public async Task<InvoiceMatchStatus> CloseCreditRequestsAsync(int companyId, long invoiceId, string reason, int userId, CancellationToken ct) =>
        (InvoiceMatchStatus)await session.Connection.QuerySingleAsync<byte>(session.Proc("purch.usp_SupplierInvoice_CloseCreditRequests", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, Reason = reason, ActorId = userId,
        }, ct)).ConfigureAwait(false);

    private sealed record ListRow(long Id, byte DocKind, string? Number, string SupplierDocNo, int PartnerId, string PartnerName, DateOnly DocumentDate, DateOnly AccountingDate,
        byte Status, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason,
        byte EInvoiceStatus, string TransactionCode, byte[] RowVersion);

    private sealed record HeaderRow(long Id, byte DocKind, string? Number, int TransactionTypeId, string TransactionCode, byte TransactionMode, string Behavior, int PartnerId,
        string PartnerName, string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate, DateOnly AccountingDate, string CurrencyCode, decimal ExchangeRate,
        DateOnly? ExchangeRateDate, bool IsVatOnCollection, bool IsReverseCharge, byte EInvoiceStatus, string? EInvoiceIndexNo, long? ReversedInvoiceId, bool IsInternalReversal,
        byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason, byte Status, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon,
        decimal VatAmountRon, decimal TotalAmountRon, decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId, int? WarehouseId, long? ReceiptId, string? Notes,
        DateTime? ValidatedAt, int CreatedBy, byte[] RowVersion, byte? RequiredApprovalLevel, byte? CurrentApprovalLevel, int? SubmittedBy, byte? CreditReason);

    private sealed record MatchRow(long Id, long LineId, long? OrderLineId, long? ReceiptLineId, decimal MatchedQty, decimal? OrderPrice, decimal? ReceiptPrice,
        decimal InvoicePrice, decimal QtyDiff, decimal PriceDiffAmountRon, byte Result, byte? Decision, string? Reason, int? DecidedBy, DateTime? DecidedAt, int? LandedCostId);

    private sealed record LineRow(long Id, short LineNumber, byte LineKind, int ItemVariantId, string VariantCode, string VariantName, int ItemId, bool IsStockable, int UomId,
        string UomCode, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, decimal NetAmount, decimal NetAmountRon, int VatRateId,
        string VatRateCode, decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon, decimal ReceiptVatAmountRon,
        int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber, string? Notes,
        long? AdvanceInvoiceId, byte NonStockAssetKind, string? AssetReleaseReason, decimal ReceiptNetAmountRon);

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
        var rows = await session.Connection.QueryAsync<FindRow>(session.Proc("purch.usp_SupplierInvoice_Source", new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = Tvp.Ids(query.Statuses.Select(s => (int)s), "core.IdList"), query.PartnerId, query.WarehouseId, query.CurrencyCode,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, r.DocDate, r.Status, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(session.Proc("purch.usp_SupplierInvoice_Source", new { CompanyId = companyId, Mode = (byte)2, Ids = Tvp.Ids(documentIds, "core.BigIdList") }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private sealed record FindRow(long DocumentId, string Number, DateOnly DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Câte facturi au fost create cu o tranzacție (Nucleu 3.6.1, 50047).</summary>
public sealed class SupplierInvoiceUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("purch.usp_SupplierInvoice_Source",
            new { CompanyId = 0, Mode = (byte)3, TransactionTypeId = transactionTypeId }, ct));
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
        var rows = await session.Connection.QueryAsync<Row>(session.Proc("purch.usp_SupplierInvoice_AssetLines",
            new { CompanyId = companyId, AllLines = lineIds is null, LineIds = Tvp.Ids(lineIds ?? [], "core.BigIdList") }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetPurchaseLineDto(r.InvoiceId, r.Number, r.DocumentDate, r.AccountingDate,
            r.PartnerId, r.PartnerName, r.LineId, r.LineNumber, r.NonStockAssetKind, r.ItemId, r.ItemVariantId, r.VariantCode, r.VariantName, r.QtyBase, r.NetAmountRon,
            Value(r), r.CostCenterId, r.ProjectId, r.InvoiceStatus, SupplierDocNo: r.SupplierDocNo))];
    }

    public async Task<IReadOnlyList<AssetPurchaseLineDto>> ListReceiptLinesAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ReceiptRow>(session.Proc("purch.usp_GoodsReceipt_AssetLines",
            new { CompanyId = companyId, AllLines = lineIds is null, LineIds = Tvp.Ids(lineIds ?? [], "core.BigIdList") }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetPurchaseLineDto(r.ReceiptId, r.Number, r.ReceiptDate, r.AccountingDate,
            r.PartnerId, r.PartnerName, r.LineId, r.LineNumber, r.NonStockAssetKind, r.ItemId, r.ItemVariantId, r.VariantCode, r.VariantName, r.QtyBase, r.NetAmountRon,
            r.ValueRon, r.CostCenterId, r.ProjectId, r.ReceiptStatus, PurchaseDocumentTypes.GoodsReceipt))];
    }

    // Ca SupplierInvoiceRules.CapitalizedValue, in lei: netul plus TVA-ul nedeductibil, fara taxarea inversa, cu aceeasi rotunjire (Derived).
    private static decimal Value(Row r) => IntraEuVatRules.ReverseChargeTypes.Contains(r.VatOperationType)
        ? r.NetAmountRon
        : r.NetAmountRon + r.VatAmountRon - SupplierInvoiceRules.Derived(r.VatAmountRon * r.DeductiblePct / 100m);

    private sealed record Row(long InvoiceId, string Number, DateOnly DocumentDate, DateOnly AccountingDate, int PartnerId, string PartnerName, long LineId, short LineNumber,
        byte NonStockAssetKind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase, decimal NetAmountRon, decimal VatAmountRon,
        decimal DeductiblePct, string VatOperationType, int? CostCenterId, int? ProjectId, byte InvoiceStatus, string? SupplierDocNo);

    private sealed record ReceiptRow(long ReceiptId, string Number, DateOnly ReceiptDate, DateOnly AccountingDate, int PartnerId, string PartnerName, long LineId,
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
