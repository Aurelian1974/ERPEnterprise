using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Orders;

namespace Erp.Sales.Infrastructure.Invoices;

/// <summary>Facturile prin sales.usp_Invoice_* (V5 3.1, 3.2): antetul, liniile, rezumatul TVA si scadentele ca JSON (valorile le calculeaza aplicatia, SP-13).</summary>
public sealed class InvoiceStore(IDbSession session, IWorkingCalendar calendar) : IInvoiceStore, ISalesInvoiceQueries
{
    public async Task<IReadOnlyList<InvoiceDeliverySource>> GetDeliverySourcesAsync(int companyId, IReadOnlyCollection<long> noteIds,
        IReadOnlyCollection<long> lineIds, long? excludeInvoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<DeliveryRow>(Command("sales.usp_Invoice_DeliverySources", new
        {
            CompanyId = companyId, NoteIds = JsonSerializer.Serialize(noteIds), LineIds = JsonSerializer.Serialize(lineIds), ExcludeInvoiceId = excludeInvoiceId,
        }, ct)).ConfigureAwait(false)).Select(r => new InvoiceDeliverySource(r.DeliveryNoteId, r.Number, Of(r.DocDate), (SalesDeliveryNoteStatus)r.NoteStatus,
            r.IsInvoiceDelivery, r.IsConsignment, r.PartnerId, r.PayerPartnerId, r.DeliveryPointId, r.CurrencyCode.Trim(), r.ExchangeRate, r.CustomerOrderRef,
            r.DeliveredAt, r.LineId, r.LineNo, r.SalesOrderLineId, r.SalesOrderId, r.ItemVariantId, r.IsStockable, r.UomId, r.Qty, r.QtyBase, r.ListPrice,
            r.UnitPrice, r.DiscountPct, r.VatRateId, r.VatPercent, r.NetAmount, r.VatAmount, r.NetAmountRon, r.VatAmountRon, r.CustomerItemCode, r.UnitCostRon,
            r.CnCode, r.OpenQtyBase))];

    public async Task<IReadOnlyList<InvoiceOrderSource>> GetOrderSourcesAsync(int companyId, IReadOnlyCollection<long> orderIds, IReadOnlyCollection<long> lineIds,
        long? excludeInvoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<OrderRow>(Command("sales.usp_Invoice_OrderSources", new
        {
            CompanyId = companyId, OrderIds = JsonSerializer.Serialize(orderIds), LineIds = JsonSerializer.Serialize(lineIds), ExcludeInvoiceId = excludeInvoiceId,
        }, ct)).ConfigureAwait(false)).Select(r => new InvoiceOrderSource(r.SalesOrderId, r.Number, (SalesOrderStatus)r.OrderStatus, r.PartnerId,
            r.PayerPartnerId, r.DeliveryPointId, r.CurrencyCode.Trim(), r.CustomerOrderRef, r.PaymentTermDays, r.PaymentMethodId, r.SalesAgentId, r.LineId,
            r.ItemVariantId, r.IsStockable, r.UomId, r.Qty, r.QtyBase, r.ListPrice, r.UnitPrice, r.DiscountPct, r.VatRateId, r.VatPercent, r.NetAmount,
            r.VatAmount, r.CustomerItemCode, r.OpenQtyBase))];

    public async Task<InvoiceContext> GetContextAsync(int companyId, int partnerId, DateOnly docDate, IReadOnlyCollection<int> variantIds,
        int? scheduleTemplateId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Invoice_Context", new
        {
            CompanyId = companyId, PartnerId = partnerId, DocDate = Day(docDate), VariantIds = JsonSerializer.Serialize(variantIds),
            ScheduleTemplateId = scheduleTemplateId,
        }, ct)).ConfigureAwait(false);
        var p = (await grid.ReadAsync<ContextRow>().ConfigureAwait(false)).SingleOrDefault()
            ?? throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_REFERENCE", "Clientul facturii nu există.");
        var items = (await grid.ReadAsync<InvoiceItemInfo>().ConfigureAwait(false)).ToList();
        var rates = (await grid.ReadAsync<RateRow>().ConfigureAwait(false))
            .Select(r => new InvoiceVatRateInfo(r.Id, r.Code, r.Category.Trim(), r.Percent, Of(r.ValidFrom), r.ValidTo is { } to ? Of(to) : null)).ToList();
        var exemptions = (await grid.ReadAsync<ExemptionRow>().ConfigureAwait(false))
            .Select(e => new InvoiceExemptionInfo(e.Id, e.Code, e.Category.Trim(), e.MentionText, e.IsDefault)).ToList();
        var schedule = (await grid.ReadAsync<ScheduleRow>().ConfigureAwait(false)).Select(s => (s.Pct, s.DaysAfter)).ToList();
        var cash = (await grid.ReadAsync<int>().ConfigureAwait(false)).ToList();
        var unit = (await grid.ReadAsync<int>().ConfigureAwait(false)).Select(u => (int?)u).FirstOrDefault();
        var rules = (await grid.ReadAsync<ScopeRuleRow>().ConfigureAwait(false))
            .Select(r => new EInvoiceScopeRuleInfo(r.PartnerScope, r.Mode, Of(r.ValidFrom), r.ValidTo is { } to ? Of(to) : null, r.IsCompanyRule)).ToList();
        return new InvoiceContext(p.PartnerId, p.PartnerName, p.PartnerType, p.FiscalCode, p.CountryCode.Trim(), p.PartnerIsEu, p.PartnerVatPayer,
            p.HasPersonalId, p.IsPublicAuthority, p.AuthorityLongerTermAllowed, p.PaymentScheduleTemplateId, p.MaxPaymentTermDays, p.PublicAuthorityMaxTermDays,
            p.CashPaymentLimitCheck, p.CashPaymentLimitAmount, p.EInvoiceSendDeadlineDays, p.EInvoiceForeignPartners, p.PodRequiredForInvoice,
            p.DefaultPaymentMethodId, items, rates, exemptions, schedule, cash, p.AdvanceInvoiceSeriesId, unit, rules);
    }

    public Task<decimal> GetCashTotalAsync(int companyId, int partnerId, DateOnly docDate, long excludeInvoiceId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<decimal>(Command("sales.usp_Invoice_CashTotal",
            new { CompanyId = companyId, PartnerId = partnerId, DocDate = Day(docDate), ExcludeInvoiceId = excludeInvoiceId }, ct));

    public Task<AssetSaleItem?> GetAssetSaleItemAsync(CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<AssetSaleItem?>(Command("sales.usp_Invoice_AssetSaleItem", new { }, ct));

    public async Task<IReadOnlyList<AssetSaleLineRow>> GetAssetSaleLinesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<AssetSaleLineDbRow>(Command("sales.usp_Invoice_AssetSaleLines",
            new { CompanyId = companyId, From = Day(from), To = Day(to) }, ct)).ConfigureAwait(false))
            .Select(r => new AssetSaleLineRow(r.InvoiceId, r.Number, Of(r.DocDate), r.LineId, r.AssetId, r.InventoryNumber, r.NetAmountRon))];

    public async Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave save, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(save);
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Invoice_Save", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(save with { Lines = [], Vat = [], DueDates = [], RowVersion = null }),
            Lines = JsonSerializer.Serialize(save.Lines), Vat = JsonSerializer.Serialize(save.Vat), Dues = JsonSerializer.Serialize(save.DueDates),
            save.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(l => l.LineNo, l => l.Id);
        return new InvoiceWritten(saved.Id, saved.RowVersion, lines);
    }

    public async Task<SalesInvoiceDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Invoice_Get",
            new { CompanyId = companyId, Id = id, UserId = userId, Today = Day(today) }, ct)).ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new SalesInvoiceHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TaxPointDate is { } tp ? Of(tp) : null, h.TransactionTypeId, h.TransactionCode,
            h.Behavior, (SalesInvoiceKind)h.InvoiceKind, h.PartnerId, h.PartnerName, h.PartnerFiscalCode, h.PayerPartnerId, h.DeliveryPointId, h.WarehouseId,
            h.InternalDeliveryNoteId, h.CurrencyCode.Trim(), h.ExchangeRate, h.ExchangeRateDate is { } rd ? Of(rd) : null, h.VatOnCollection, h.PaymentMethodId,
            h.PaymentTermDays, h.PaymentScheduleTemplateId, Of(h.DueDate), h.CustomerOrderRef, h.ContractRef, h.BuyerReference, h.SalesAgentId, h.CostCenterId,
            h.ProjectId, h.NetAmount, h.VatAmount, h.TotalAmount, h.AdvanceSettledAmount, h.AmountDue, h.NetAmountRon, h.VatAmountRon, h.TotalAmountRon,
            h.CostAmountRon, (SalesEInvoiceStatus)h.EInvoiceStatus, h.EInvoiceDeadline is { } ed ? Of(ed) : null, (SalesInvoiceStatus)h.Status, h.Notes,
            h.LegalMentions, h.CreatedAt, h.CreatedByName, h.ValidatedAt, h.RowVersion, h.BillingPlanId, h.BillingPeriodFrom is { } bf ? Of(bf) : null,
            h.BillingPeriodTo is { } bt ? Of(bt) : null, h.AdvanceOrderId, h.ConsignmentReportId, h.EmailedAt, h.EmailTo, h.IsReversal,
            (SalesCreditKind?)h.CreditKind, h.ReversedInvoiceId, h.ReversedInvoiceNumber, h.ReasonId, h.ReasonName, h.ReasonNote, h.CustomerReturnId,
            h.CustomerReturnNumber, h.CreditPeriodFrom is { } cf ? Of(cf) : null, h.CreditPeriodTo is { } ct2 ? Of(ct2) : null, h.ReplacesInvoiceId,
            h.ReplacesInvoiceNumber, (SalesCreditApprovalStatus?)h.ApprovalStatus, h.RequiredApprovalLevel, h.CreditedAmount);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new SalesInvoiceLineDto(l.Id, l.LineNo,
            (SalesInvoiceLineSource)l.SourceKind, l.DeliveryNoteLineId, l.DeliveryNoteId, l.DeliveryNoteNumber, l.SalesOrderLineId, l.SalesOrderId,
            l.SalesOrderNumber, l.ItemVariantId, l.VariantCode, l.Description, l.IsStockable, l.UomId, l.UomCode, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice,
            l.DiscountPct, l.VatRateId, l.VatPercent, l.VatCategoryCode.Trim(), l.VatExemptionReasonId, l.VatExemptionReasonCode, l.NetAmount, l.VatAmount,
            l.NetAmountRon, l.VatAmountRon, l.CustomerItemCode, l.CnCode, l.DeliveryDate is { } dd ? Of(dd) : null, l.UnitCostRon, l.CostAmountRon,
            l.ServiceText, l.DeliveryPointId, l.BillingPlanLineId, l.ConsignmentReportLineId, l.AdvanceInvoiceId, l.AdvanceInvoiceNumber,
            l.OriginalInvoiceLineId, l.OriginalInvoiceId, l.OriginalInvoiceNumber, l.ReturnLineId, l.AssetId, l.AssetInventoryNumber)).ToList();
        var vat = (await grid.ReadAsync<VatRow>().ConfigureAwait(false)).Select(v => new SalesInvoiceVatDto(v.VatCategoryCode.Trim(), v.VatRate,
            v.TaxableAmount, v.VatAmount, v.TaxableAmountRon, v.VatAmountRon, v.ExemptionReasonCode, v.ExemptionReasonText)).ToList();
        var dues = (await grid.ReadAsync<DueRow>().ConfigureAwait(false)).Select(d => new SalesInvoiceDueDto(d.Seq, Of(d.DueDate), d.Amount)).ToList();
        return new SalesInvoiceDetail(header, lines, vat, dues);
    }

    public async Task<IReadOnlyList<SalesInvoiceRow>> ListAsync(int companyId, GetInvoices query, int userId, DateOnly today, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return [.. (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_Invoice_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId,
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(), From = query.From is { } f ? Day(f) : (DateTime?)null,
            To = query.To is { } t ? Day(t) : (DateTime?)null, Kind = (byte?)query.Kind, query.Credit, Approval = (byte?)query.Approval,
        }, ct)).ConfigureAwait(false)).Select(r => new SalesInvoiceRow(r.Id, r.Number, Of(r.DocDate), r.TransactionCode, (SalesInvoiceKind)r.InvoiceKind,
            r.PartnerId, r.PartnerName, r.CurrencyCode.Trim(), r.NetAmount, r.VatAmount, r.TotalAmount, r.AmountDue, r.TotalAmountRon, Of(r.DueDate),
            (SalesInvoiceStatus)r.Status, (SalesEInvoiceStatus)r.EInvoiceStatus, r.EInvoiceDeadline is { } d ? Of(d) : null, r.IsReversal,
            (SalesCreditKind?)r.CreditKind, (SalesCreditApprovalStatus?)r.ApprovalStatus, r.ReversedInvoiceNumber, r.ReasonName))];
    }

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_Invoice_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<(byte[] RowVersion, IReadOnlyList<long> ClosedNoteIds)> ValidateAsync(int companyId, long id, DocumentNumber number,
        IReadOnlyList<InvoiceLineCost> costs, SalesEInvoiceStatus eInvoiceStatus, DateOnly? eInvoiceDeadline, byte[] rowVersion, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(number);
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Invoice_Validate", new
        {
            CompanyId = companyId, Id = id, Number = number.Formatted, number.Prefix, Year = (short)number.Year, Costs = JsonSerializer.Serialize(costs),
            EInvoiceStatus = (byte)eInvoiceStatus, EInvoiceDeadline = eInvoiceDeadline is { } d ? Day(d) : (DateTime?)null, RowVersion = rowVersion,
            UserId = userId,
        }, ct)).ConfigureAwait(false);
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        var closed = (await grid.ReadAsync<long>().ConfigureAwait(false)).ToList();
        return (version, closed);
    }

    public async Task<SalesInvoiceSummaryDto?> GetAsync(long invoiceId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<SummaryRow>(Command("sales.usp_Invoice_Summary", new { Id = invoiceId }, ct))
            .ConfigureAwait(false);
        return r is null
            ? null
            : new SalesInvoiceSummaryDto(r.Id, r.CompanyId, r.Number, Of(r.DocDate), (SalesInvoiceKind)r.Kind, r.PartnerId, r.CurrencyCode.Trim(), r.TotalAmount,
                r.AmountDue, r.TotalAmountRon, Of(r.DueDate), (SalesInvoiceStatus)r.Status, (SalesEInvoiceStatus)r.EInvoiceStatus);
    }

    public async Task<IReadOnlyList<InvoiceAdvanceOpen>> GetOpenAdvancesAsync(int companyId, int partnerId, long? excludeInvoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<AdvanceRow>(Command("sales.usp_Invoice_OpenAdvances",
            new { CompanyId = companyId, PartnerId = partnerId, ExcludeInvoiceId = excludeInvoiceId }, ct)).ConfigureAwait(false))
            .Select(r => new InvoiceAdvanceOpen(r.AdvanceInvoiceId, r.Number, Of(r.DocDate), r.PartnerId, r.SalesOrderId, r.SalesOrderNumber, r.CurrencyCode.Trim(),
                r.VatRateId, r.VatCategoryCode.Trim(), r.VatPercent, r.UomId, r.Base, r.Vat, r.SettledBase, r.OpenBase))];

    public async Task<IReadOnlyList<AdvanceBalanceDto>> GetOpenAdvancesAsync(int companyId, int partnerId, CancellationToken ct) =>
        [.. (await GetOpenAdvancesAsync(companyId, partnerId, null, ct).ConfigureAwait(false)).Select(a => new AdvanceBalanceDto(a.AdvanceInvoiceId, a.Number,
            a.DocDate, a.SalesOrderId, a.SalesOrderNumber, a.CurrencyCode, a.VatCategoryCode, a.VatPercent, a.Base, a.Vat, a.SettledBase, a.OpenBase))];

    /// <summary>Problemele e-Factura (V5 3.7): alerta cu o zi lucratoare inainte de termen (fara sambete, duminici si sarbatorile legale, V5.5).</summary>
    public async Task<IReadOnlyList<EInvoiceIssueDto>> GetEInvoiceIssuesAsync(int companyId, DateOnly today, CancellationToken ct)
    {
        var holidays = await calendar.GetHolidaysAsync(today, today.AddDays(20), ct).ConfigureAwait(false);
        var alert = Application.Invoices.InvoiceCalculator.AddWorkingDays(today, 1, holidays.Contains);

        return [.. (await session.Connection.QueryAsync<IssueRow>(Command("sales.usp_EInvoice_Issues",
            new { CompanyId = companyId, AlertBefore = alert.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
            .Select(r => new EInvoiceIssueDto(r.InvoiceId, r.Number, DateOnly.FromDateTime(r.DocDate), r.PartnerId, r.PartnerName, (SalesEInvoiceStatus)r.Status,
                r.Deadline is { } d ? DateOnly.FromDateTime(d) : null, Application.EInvoices.EInvoiceMessages.FromJson(r.LastMessage).LastOrDefault()))];
    }

    private sealed record ScopeRuleRow(byte PartnerScope, byte Mode, DateTime ValidFrom, DateTime? ValidTo, bool IsCompanyRule);

    private sealed record IssueRow(long InvoiceId, string? Number, DateTime DocDate, int PartnerId, string PartnerName, byte Status, DateTime? Deadline,
        string? LastMessage);

    public Task<decimal> GetOrderAdvancedAsync(int companyId, long salesOrderId, long? excludeInvoiceId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<decimal>(Command("sales.usp_Invoice_OrderAdvanced",
            new { CompanyId = companyId, SalesOrderId = salesOrderId, ExcludeInvoiceId = excludeInvoiceId }, ct));

    public async Task<IReadOnlyList<InvoiceConsignmentSource>> GetConsignmentSourceAsync(int companyId, long reportId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ConsignmentRow>(Command("sales.usp_Invoice_ConsignmentSource",
            new { CompanyId = companyId, ReportId = reportId }, ct)).ConfigureAwait(false))
            .Select(r => new InvoiceConsignmentSource(r.ReportId, r.Number, (ConsignmentReportStatusCode)r.Status, r.PartnerId, r.WarehouseId, Of(r.PeriodTo),
                r.InvoiceId, r.LineId, r.LineNo, r.ItemVariantId, r.UomId, r.QtyBase))];

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNo, long Id);

    private sealed record DeliveryRow(long DeliveryNoteId, string? Number, DateTime DocDate, byte NoteStatus, bool IsInvoiceDelivery, bool IsConsignment,
        int PartnerId, int? PayerPartnerId, int? DeliveryPointId, string CurrencyCode, decimal ExchangeRate, string? CustomerOrderRef, DateTime? DeliveredAt,
        long LineId, short LineNo, long? SalesOrderLineId, long? SalesOrderId, int ItemVariantId, bool IsStockable, int UomId, decimal Qty, decimal QtyBase,
        decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount,
        decimal NetAmountRon, decimal VatAmountRon, string? CustomerItemCode, decimal? UnitCostRon, string? CnCode, decimal OpenQtyBase);

    private sealed record OrderRow(long SalesOrderId, string? Number, byte OrderStatus, int PartnerId, int? PayerPartnerId, int? DeliveryPointId,
        string CurrencyCode, string? CustomerOrderRef, short PaymentTermDays, int? PaymentMethodId, int? SalesAgentId, long LineId, int ItemVariantId,
        bool IsStockable, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal? UnitPrice, decimal DiscountPct, int? VatRateId,
        decimal VatPercent, decimal NetAmount, decimal VatAmount, string? CustomerItemCode, decimal OpenQtyBase);

    private sealed record ContextRow(int PartnerId, string PartnerName, byte PartnerType, string? FiscalCode, string CountryCode, bool PartnerIsEu,
        bool PartnerVatPayer, bool HasPersonalId, bool IsPublicAuthority, bool AuthorityLongerTermAllowed, int? PaymentScheduleTemplateId,
        short MaxPaymentTermDays, short PublicAuthorityMaxTermDays, bool CashPaymentLimitCheck, decimal CashPaymentLimitAmount, byte EInvoiceSendDeadlineDays,
        bool EInvoiceForeignPartners, bool PodRequiredForInvoice, int? DefaultPaymentMethodId, int? AdvanceInvoiceSeriesId);

    private sealed record AdvanceRow(long AdvanceInvoiceId, string Number, DateTime DocDate, int PartnerId, long? SalesOrderId, string? SalesOrderNumber,
        string CurrencyCode, int VatRateId, string VatCategoryCode, decimal VatPercent, int UomId, decimal Base, decimal Vat, decimal SettledBase, decimal OpenBase);

    private sealed record ConsignmentRow(long ReportId, string? Number, byte Status, int PartnerId, int WarehouseId, DateTime PeriodTo, long? InvoiceId,
        long LineId, short LineNo, int ItemVariantId, int UomId, decimal QtyBase);

    private sealed record RateRow(int Id, string Code, string Category, decimal Percent, DateTime ValidFrom, DateTime? ValidTo);

    private sealed record ExemptionRow(int Id, string Code, string Category, string MentionText, bool IsDefault);

    private sealed record ScheduleRow(decimal Pct, short DaysAfter);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, DateTime? TaxPointDate, int TransactionTypeId, string TransactionCode,
        string Behavior, byte InvoiceKind, int PartnerId, string PartnerName, string? PartnerFiscalCode, int? PayerPartnerId, int? DeliveryPointId,
        int? WarehouseId, long? InternalDeliveryNoteId, string CurrencyCode, decimal ExchangeRate, DateTime? ExchangeRateDate, bool VatOnCollection,
        int? PaymentMethodId, short PaymentTermDays, int? PaymentScheduleTemplateId, DateTime DueDate, string? CustomerOrderRef, string? ContractRef,
        string? BuyerReference, int? SalesAgentId, int? CostCenterId, int? ProjectId, decimal NetAmount, decimal VatAmount, decimal TotalAmount,
        decimal AdvanceSettledAmount, decimal AmountDue, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal CostAmountRon,
        byte EInvoiceStatus, DateTime? EInvoiceDeadline, byte Status, string? Notes, string? LegalMentions, DateTime CreatedAt, string CreatedByName,
        DateTime? ValidatedAt, byte[] RowVersion, long? BillingPlanId, DateTime? BillingPeriodFrom, DateTime? BillingPeriodTo, long? AdvanceOrderId,
        long? ConsignmentReportId, DateTime? EmailedAt, string? EmailTo, bool IsReversal, byte? CreditKind, long? ReversedInvoiceId,
        string? ReversedInvoiceNumber, int? ReasonId, string? ReasonName, string? ReasonNote, long? CustomerReturnId, string? CustomerReturnNumber,
        DateTime? CreditPeriodFrom, DateTime? CreditPeriodTo, long? ReplacesInvoiceId, string? ReplacesInvoiceNumber, byte? ApprovalStatus,
        byte? RequiredApprovalLevel, decimal CreditedAmount);

    private sealed record AssetSaleLineDbRow(long InvoiceId, string Number, DateTime DocDate, long LineId, long AssetId, string InventoryNumber,
        decimal NetAmountRon);

    private sealed record LineRow(long Id, short LineNo, byte SourceKind, long? DeliveryNoteLineId, long? DeliveryNoteId, string? DeliveryNoteNumber,
        long? SalesOrderLineId, long? SalesOrderId, string? SalesOrderNumber, int? ItemVariantId, string? VariantCode, string? Description, bool IsStockable,
        int UomId, string UomCode, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent,
        string VatCategoryCode, int? VatExemptionReasonId, string? VatExemptionReasonCode, decimal NetAmount, decimal VatAmount, decimal NetAmountRon,
        decimal VatAmountRon, string? CustomerItemCode, string? CnCode, DateTime? DeliveryDate, decimal? UnitCostRon, decimal? CostAmountRon,
        string? ServiceText, int? DeliveryPointId, long? BillingPlanLineId, long? ConsignmentReportLineId, long? AdvanceInvoiceId, string? AdvanceInvoiceNumber,
        long? OriginalInvoiceLineId, long? OriginalInvoiceId, string? OriginalInvoiceNumber, long? ReturnLineId, long? AssetId, string? AssetInventoryNumber);

    private sealed record VatRow(string VatCategoryCode, decimal VatRate, decimal TaxableAmount, decimal VatAmount, decimal TaxableAmountRon,
        decimal VatAmountRon, string? ExemptionReasonCode, string? ExemptionReasonText);

    private sealed record DueRow(byte Seq, DateTime DueDate, decimal Amount);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, string TransactionCode, byte InvoiceKind, int PartnerId, string PartnerName,
        string CurrencyCode, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal AmountDue, decimal TotalAmountRon, DateTime DueDate, byte Status,
        byte EInvoiceStatus, DateTime? EInvoiceDeadline, bool IsReversal, byte? CreditKind, byte? ApprovalStatus, string? ReversedInvoiceNumber,
        string? ReasonName);

    private sealed record SummaryRow(long Id, int CompanyId, string? Number, DateTime DocDate, byte Kind, int PartnerId, string CurrencyCode,
        decimal TotalAmount, decimal AmountDue, decimal TotalAmountRon, DateTime DueDate, byte Status, byte EInvoiceStatus);
}

/// <summary>Factura ca document sursa (V5; Nucleu 3.6.2): regularizarea avansului (V5.2) o consuma pe antet; numara facturile unei tranzactii (50047).</summary>
public sealed class InvoiceLinkSource(IDbSession session) : SalesLinkSource(session, 5), ITransactionUsageProbe
{
    public override string DocumentType => SalesDocumentTypes.Invoice;
}
