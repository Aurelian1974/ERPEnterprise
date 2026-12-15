using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Quotations;

/// <summary>Cererile de oferta, ofertele si atribuirea (02.04 A2 3.4–3.5.1) prin procedurile purch.usp_Rfq_*, usp_SupplierQuotation_*, usp_RfqAward_Save.</summary>
public sealed class QuotationStore(IDbSession session) : IRfqStore, IQuotationStore, IQuotationAwardStore
{
    private static string Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    // ---------- Cereri ----------

    public Task<long> SaveAsync(int companyId, RfqSave rfq, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_Rfq_Save", new
        {
            rfq.Id, CompanyId = companyId, rfq.TransactionTypeId, DocDate = rfq.DocDate.ToDateTime(TimeOnly.MinValue), rfq.BuyerUserId,
            ResponseDueAt = rfq.ResponseDueAt.ToDateTime(TimeOnly.MinValue), rfq.DeliveryWarehouseId, DeliveryDate = rfq.DeliveryDate?.ToDateTime(TimeOnly.MinValue),
            rfq.CurrencyCode, rfq.Incoterm, rfq.MessageToSuppliers, rfq.Language,
            Lines = JsonSerializer.Serialize(rfq.Lines.Select(l => new
            {
                l.LineNumber, l.ItemVariantId, l.Description, l.UomId, l.UomFactor, l.Qty, NeededBy = l.NeededBy is null ? null : Date(l.NeededBy), l.Specification, l.NeedLineId,
                l.EstimatedUnitPriceRon,
            })),
            Suppliers = JsonSerializer.Serialize(rfq.Suppliers), rfq.RowVersion, UserId = userId,
        }, ct));

    public async Task<RfqDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_Rfq_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<RfqHeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<RfqLineRow>().ConfigureAwait(false)).Select(l => new RfqLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName,
            l.Description, l.UomId, l.UomCode, l.UomFactor, l.Qty, ToDate(l.NeededBy), l.Specification, l.NeedLineId, l.NeedId, l.NeedWarehouseId, l.EstimatedUnitPriceRon)).ToList();
        var suppliers = (await grid.ReadAsync<RfqSupplierRow>().ConfigureAwait(false)).Select(s => new RfqSupplierDto(s.Id, s.PartnerId, s.PartnerName, s.FiscalCode,
            s.ContactEmail, s.Language.Trim(), s.Status, s.SentAt, s.RespondedAt, s.DeclineReason, s.QuotationId, s.IsBlocked)).ToList();
        return new RfqDetail(new RfqHeaderDto(h.Id, h.Number, DateOnly.FromDateTime(h.DocDate), h.TransactionTypeId, h.TransactionCode, h.BuyerUserId, h.BuyerName,
            DateOnly.FromDateTime(h.ResponseDueAt), h.DeliveryWarehouseId, ToDate(h.DeliveryDate), h.CurrencyCode?.Trim(), h.Incoterm?.Trim(), h.MessageToSuppliers,
            h.Language.Trim(), h.EstimatedValueRon, h.Status, h.SentAt, h.AwardedAt, h.CancelReason, h.RowVersion), lines, suppliers);
    }

    public async Task<IReadOnlyList<RfqRow>> ListAsync(int companyId, byte? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<RfqListRow>(Command("purch.usp_Rfq_List", new { CompanyId = companyId, Status = status }, ct)).ConfigureAwait(false))
            .Select(r => new RfqRow(r.Id, r.Number, DateOnly.FromDateTime(r.DocDate), r.BuyerName, DateOnly.FromDateTime(r.ResponseDueAt), r.Status, r.LineCount,
                r.SupplierCount, r.QuotationCount, r.EstimatedValueRon))];

    public async Task<IReadOnlyList<RfqNeedLine>> GetNeedLinesAsync(int companyId, long needId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<NeedLineRow>(Command("purch.usp_Rfq_NeedLines", new { CompanyId = companyId, NeedId = needId }, ct)).ConfigureAwait(false))
            .Select(r => new RfqNeedLine(r.NeedLineId, r.ItemVariantId, r.Description, r.WarehouseId, r.UomId, r.UomFactor, r.QtyBase, DateOnly.FromDateTime(r.NeededBy),
                r.BuyerUserId, r.UnitPrice, r.CurrencyCode?.Trim(), r.DiscountPct))];

    public async Task<IReadOnlyList<RfqSentSupplier>> SendAsync(int companyId, long id, string? number, DateOnly today, int userId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SentRow>(Command("purch.usp_Rfq_Send", new
            {
                CompanyId = companyId, Id = id, Number = number, Today = today.ToDateTime(TimeOnly.MinValue), UserId = userId,
            }, ct)).ConfigureAwait(false))
            .Select(r => new RfqSentSupplier(r.RfqSupplierId, r.PartnerId, r.PartnerName, r.ContactEmail, r.Language.Trim()))];

    public Task InviteSupplierAsync(int companyId, long id, RfqSupplierInput supplier, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_Rfq_InviteSupplier", new
        {
            CompanyId = companyId, Id = id, supplier.PartnerId, supplier.ContactEmail, Language = supplier.Language ?? "ro",
        }, ct));

    public Task SetSupplierStatusAsync(int companyId, long id, int partnerId, byte status, string? reason, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_Rfq_SetSupplierStatus", new { CompanyId = companyId, Id = id, PartnerId = partnerId, Status = status, Reason = reason }, ct));

    public Task CancelAsync(int companyId, long id, string reason, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_Rfq_Cancel", new { CompanyId = companyId, Id = id, Reason = reason, UserId = userId }, ct));

    public async Task<IReadOnlyList<ExpiredRfq>> ExpireResponsesAsync(int companyId, DateOnly today, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ExpiredRfq>(Command("purch.usp_Rfq_ExpireResponses", new { CompanyId = companyId, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<RfqResponseLine>> GetResponseLinesAsync(int companyId, long id, int partnerId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ResponseRow>(Command("purch.usp_Rfq_ResponseLines", new { CompanyId = companyId, Id = id, PartnerId = partnerId }, ct))
                .ConfigureAwait(false))
            .Select(r => new RfqResponseLine(r.RfqLineId, r.LineNumber, r.VariantCode, r.SupplierCode, r.Name, r.UomCode, r.Qty, ToDate(r.NeededBy), r.Specification))];

    // ---------- Oferte ----------

    public async Task<QuotationSaved> SaveAsync(int companyId, QuotationSave quotation, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("purch.usp_SupplierQuotation_Save", new
        {
            quotation.Id, CompanyId = companyId, quotation.TransactionTypeId, quotation.PartnerId, quotation.RfqId, quotation.Number, quotation.SupplierReference,
            QuoteDate = quotation.QuoteDate.ToDateTime(TimeOnly.MinValue), ValidUntil = quotation.ValidUntil.ToDateTime(TimeOnly.MinValue), quotation.CurrencyCode,
            quotation.PaymentTermDays, quotation.LeadTimeDays, quotation.Incoterm, quotation.IncotermPlace, quotation.FreightAmount, quotation.MinOrderAmount, quotation.Notes,
            quotation.Source, quotation.Register, quotation.ReplaceActive, Lines = JsonSerializer.Serialize(quotation.Lines), quotation.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new QuotationSaved(r.Id, r.Number, r.Version, r.ReplacedId);
    }

    async Task<QuotationDetail?> IQuotationStore.GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierQuotation_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<QuoteHeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<QuoteLineRow>().ConfigureAwait(false)).Select(l => new QuotationLineDto(l.Id, l.LineNumber, l.RfqLineId, l.ItemVariantId, l.VariantCode,
            l.VariantName, l.Description, l.UomId, l.UomCode, l.UomFactor, l.Qty, l.MinQty, l.UnitPrice, l.DiscountPct, l.LeadTimeDays, l.IsAlternative, l.Notes, l.Decision))
            .ToList();
        return new QuotationDetail(new QuotationHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.SupplierReference, h.PartnerId, h.PartnerName, h.RfqId, h.RfqNumber, h.Version,
            DateOnly.FromDateTime(h.QuoteDate), DateOnly.FromDateTime(h.ValidUntil), h.CurrencyCode.Trim(), h.PaymentTermDays, h.LeadTimeDays, h.Incoterm?.Trim(),
            h.IncotermPlace, h.FreightAmount, h.MinOrderAmount, h.Notes, h.Source, h.ReplacedById, h.Status, h.RowVersion), lines);
    }

    async Task<IReadOnlyList<QuotationRow>> IQuotationStore.ListAsync(int companyId, long? rfqId, int? partnerId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<QuoteListRow>(Command("purch.usp_SupplierQuotation_List", new { CompanyId = companyId, RfqId = rfqId, PartnerId = partnerId },
                ct)).ConfigureAwait(false))
            .Select(r => new QuotationRow(r.Id, r.Number, r.SupplierReference, r.PartnerId, r.PartnerName, r.RfqId, r.RfqNumber, r.Version, DateOnly.FromDateTime(r.QuoteDate),
                DateOnly.FromDateTime(r.ValidUntil), r.CurrencyCode.Trim(), r.Status, r.NetAmount))];

    public Task ExtendAsync(int companyId, long id, DateOnly validUntil, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierQuotation_Extend", new
        {
            CompanyId = companyId, Id = id, ValidUntil = validUntil.ToDateTime(TimeOnly.MinValue), UserId = userId,
        }, ct));

    // ---------- Comparare si atribuire ----------

    public async Task<ComparisonData?> GetComparisonDataAsync(int companyId, long rfqId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_QuotationComparison_Get", new { CompanyId = companyId, RfqId = rfqId }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<ComparisonHeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<ComparisonLineRow>().ConfigureAwait(false)).Select(l => new ComparisonRfqLine(l.Id, l.LineNumber, l.ItemVariantId, l.Label ?? string.Empty,
            l.Qty, l.UomFactor, l.NeedLineId, l.NeedId, l.NeedWarehouseId, l.IncumbentPartnerId)).ToList();
        var quotes = (await grid.ReadAsync<ComparisonQuoteRow>().ConfigureAwait(false)).Select(q => new ComparisonQuotation(q.Id, q.Number, q.SupplierReference, q.PartnerId,
            q.PartnerName, q.CurrencyCode.Trim(), q.FreightAmount, q.MinOrderAmount, q.LeadTimeDays, q.PaymentTermDays, q.Incoterm?.Trim(), q.IncotermPlace,
            DateOnly.FromDateTime(q.ValidUntil), q.Status, q.Rating)).ToList();
        var quoteLines = (await grid.ReadAsync<ComparisonQuoteLine>().ConfigureAwait(false)).ToList();
        var awards = (await grid.ReadAsync<SavedAward>().ConfigureAwait(false)).ToList();
        return new ComparisonData(h.RfqId, h.Number, h.Status, h.EstimatedValueRon, h.DeliveryWarehouseId, ToDate(h.DeliveryDate), lines, quotes, quoteLines, awards);
    }

    public Task<bool> HasOrdersAsync(int companyId, long rfqId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(Command("purch.usp_Rfq_HasOrders", new { CompanyId = companyId, RfqId = rfqId }, ct));

    public Task SaveAwardAsync(int companyId, long rfqId, IReadOnlyList<AwardSave> awards, decimal awardedValueRon, decimal? incumbentValueRon, int userId,
        CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_RfqAward_Save", new
        {
            CompanyId = companyId, RfqId = rfqId, Awards = JsonSerializer.Serialize(awards), AwardedValueRon = awardedValueRon, IncumbentValueRon = incumbentValueRon,
            UserId = userId,
        }, ct));

    public Task RefreshStatusAsync(long rfqId, CancellationToken ct) => session.Connection.ExecuteAsync(Command("purch.usp_Rfq_RefreshStatus", new { RfqId = rfqId }, ct));

    private static DateOnly? ToDate(DateTime? value) => value is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, null, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record RfqHeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, int BuyerUserId, string? BuyerName,
        DateTime ResponseDueAt, int? DeliveryWarehouseId, DateTime? DeliveryDate, string? CurrencyCode, string? Incoterm, string? MessageToSuppliers, string Language,
        decimal EstimatedValueRon, byte Status, DateTime? SentAt, DateTime? AwardedAt, string? CancelReason, byte[] RowVersion);

    private sealed record RfqLineRow(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, int UomId, string UomCode,
        decimal UomFactor, decimal Qty, DateTime? NeededBy, string? Specification, long? NeedLineId, long? NeedId, int? NeedWarehouseId, decimal? EstimatedUnitPriceRon);

    private sealed record RfqSupplierRow(long Id, int PartnerId, string PartnerName, string? FiscalCode, string? ContactEmail, string Language, byte Status, DateTime? SentAt,
        DateTime? RespondedAt, string? DeclineReason, long? QuotationId, bool IsBlocked);

    private sealed record RfqListRow(long Id, string? Number, DateTime DocDate, string? BuyerName, DateTime ResponseDueAt, byte Status, int LineCount, int SupplierCount,
        int QuotationCount, decimal EstimatedValueRon);

    private sealed record NeedLineRow(long NeedLineId, int? ItemVariantId, string? Description, int? WarehouseId, int UomId, decimal UomFactor, decimal QtyBase, DateTime NeededBy,
        int? BuyerUserId, decimal? UnitPrice, string? CurrencyCode, decimal DiscountPct);

    private sealed record SentRow(long RfqSupplierId, int PartnerId, string PartnerName, string? ContactEmail, string Language);

    private sealed record ResponseRow(long RfqLineId, short LineNumber, string? VariantCode, string? SupplierCode, string Name, string UomCode, decimal Qty, DateTime? NeededBy,
        string? Specification);

    private sealed record SavedRow(long Id, string? Number, short Version, long? ReplacedId);

    private sealed record QuoteHeaderRow(long Id, string? Number, int TransactionTypeId, string? SupplierReference, int PartnerId, string PartnerName, long? RfqId,
        string? RfqNumber, short Version, DateTime QuoteDate, DateTime ValidUntil, string CurrencyCode, short? PaymentTermDays, short? LeadTimeDays, string? Incoterm,
        string? IncotermPlace, decimal FreightAmount, decimal? MinOrderAmount, string? Notes, byte Source, long? ReplacedById, byte Status, byte[] RowVersion);

    private sealed record QuoteLineRow(long Id, short LineNumber, long? RfqLineId, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, int UomId,
        string UomCode, decimal UomFactor, decimal Qty, decimal MinQty, decimal UnitPrice, decimal DiscountPct, short? LeadTimeDays, bool IsAlternative, string? Notes,
        byte Decision);

    private sealed record QuoteListRow(long Id, string? Number, string? SupplierReference, int PartnerId, string PartnerName, long? RfqId, string? RfqNumber, short Version,
        DateTime QuoteDate, DateTime ValidUntil, string CurrencyCode, byte Status, decimal NetAmount);

    private sealed record ComparisonHeaderRow(long RfqId, string? Number, byte Status, decimal EstimatedValueRon, int? DeliveryWarehouseId, DateTime? DeliveryDate);

    private sealed record ComparisonLineRow(long Id, short LineNumber, int? ItemVariantId, string? Label, decimal Qty, decimal UomFactor, long? NeedLineId, long? NeedId,
        int? NeedWarehouseId, int? IncumbentPartnerId);

    private sealed record ComparisonQuoteRow(long Id, string? Number, string? SupplierReference, int PartnerId, string PartnerName, string CurrencyCode, decimal FreightAmount,
        decimal? MinOrderAmount, short? LeadTimeDays, short? PaymentTermDays, string? Incoterm, string? IncotermPlace, DateTime ValidUntil, byte Status, byte? Rating);
}

/// <summary>Cererile de oferta ca sursa a legaturilor QUOTE (OF-CO, informative): liniile, in UM de baza.</summary>
public sealed class RfqLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.RequestForQuotation;

    public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct) => Task.FromResult<IReadOnlyList<SourceDocumentRow>>([]);

    public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct) =>
        RfqSources.LinesAsync(session, companyId, 1, documentIds, ct);
}

/// <summary>Ofertele ca sursa a legaturilor ORDER (CF-OF): liniile acceptate cu cantitatea atribuita, in UM de baza.</summary>
public sealed class QuotationLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.SupplierQuotation;

    public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct) => Task.FromResult<IReadOnlyList<SourceDocumentRow>>([]);

    public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct) =>
        RfqSources.LinesAsync(session, companyId, 2, documentIds, ct);
}

internal static class RfqSources
{
    public static async Task<IReadOnlyList<SourceLineRow>> LinesAsync(IDbSession session, int companyId, byte kind, IReadOnlyCollection<long> ids, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string? Label, string Unit)>(new CommandDefinition(
                "purch.usp_Rfq_Source", new { CompanyId = companyId, Kind = kind, Ids = JsonSerializer.Serialize(ids) }, session.Transaction,
                commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
            .Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label ?? string.Empty, r.Unit))];
}
