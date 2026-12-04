using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;

namespace Erp.Sales.Infrastructure.Quotes;

/// <summary>Ofertele prin sales.usp_Quote_* (V3 3.1–3.3, 3.7): antetul si liniile ca JSON (totalurile le calculeaza aplicatia, SP-13).</summary>
public sealed class QuoteStore(IDbSession session) : IQuoteStore
{
    public async Task<QuoteLineData> LoadLineDataAsync(int companyId, int partnerId, DateOnly docDate, IReadOnlyList<(int ItemVariantId, int? UomId)> items,
        CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(items.Select(i => new { i.ItemVariantId, i.UomId }));
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Quote_LineData",
            new { CompanyId = companyId, PartnerId = partnerId, DocDate = Day(docDate), Items = json }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<ItemRow>().ConfigureAwait(false)).Select(r => new QuoteItemData(r.ItemVariantId, r.RequestedUomId, r.ItemId, r.VariantCode,
            r.IsActive, r.IsStockable, r.UomId, r.FactorToBase, r.VatRateId, r.VatPercent, r.CustomerItemCode)).ToList();
        var settings = (await grid.ReadAsync<QuoteSettings>().ConfigureAwait(false)).SingleOrDefault()
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_SETTINGS_INVALID", "Vânzările nu sunt inițializate pentru firmă.");
        var partner = (await grid.ReadAsync<QuotePartner>().ConfigureAwait(false)).SingleOrDefault();
        var contacts = (await grid.ReadAsync<QuoteContact>().ConfigureAwait(false)).ToList();
        return new QuoteLineData(rows, settings, partner, contacts);
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, QuoteSave quote, int userId, DateOnly today, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_Quote_Save", new
        {
            CompanyId = companyId, Header = Header(quote), Lines = Lines(quote), Today = Day(today), quote.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (r.Id, r.RowVersion);
    }

    public async Task<QuoteDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Quote_Get",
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
        var sends = (await grid.ReadAsync<SendRow>().ConfigureAwait(false))
            .Select(s => new SalesSendDto(s.Id, s.Revision, (SendChannel)s.Channel, s.Recipient, s.SentAt, s.SentByName, s.AttachmentId)).ToList();

        var header = new QuoteHeaderDto(h.Id, h.Number, Of(h.DocDate), h.TransactionTypeId, h.TransactionCode, (QuoteKind)h.Kind, h.PartnerId, h.PartnerName,
            h.IsProspect, h.ContactId, h.ContactName, h.QuoteEmail, h.DeliveryPointId, h.SalesAgentId, h.SalesAgentName, h.SalesChannelId, h.CustomerRfqRef,
            Dates.Of(h.CustomerRfqDate), (RfqSource?)h.RfqSource, h.CurrencyCode, h.PriceListId, h.PriceListCode, Of(h.PriceDate), h.PaymentTermDays,
            h.PaymentMethodId, h.ShippingMethodId, h.Incoterm, h.IncotermPlace, h.WarehouseId, Dates.Of(h.RequestedDate), Of(h.ValidUntil), h.TentativeReserve,
            (QuoteStatus)h.Status, h.Revision, h.ListAmount, h.DiscountAmount, h.NetAmount, h.VatAmount, h.TotalAmount, h.NetAmountRon, h.MaxNetAmount,
            h.MaxNetAmountRon, h.SentAt, Dates.Of(h.AcceptedAt), h.AcceptedByContact, h.AcceptanceRef, h.LostAt, h.LostReasonId, h.LostReasonName,
            h.CompetitorName, h.CompetitorPriceNote, h.CancelledAt, h.CancelReasonId, h.CancelNote, Dates.Of(h.NextFollowUpDate), h.NoteToCustomer,
            h.InternalNote, h.CreatedBy, h.CreatedByName, h.RowVersion);
        var lineDtos = lines.Select(l => new QuoteLineDto(l.Id, l.LineNo, (QuoteLineKind)l.Kind, l.ItemVariantId, l.VariantCode, l.VariantName, l.IsStockable,
            l.UomId, l.UomCode, l.Qty, l.QtyBase, l.Description, l.AlternativeGroup, l.IsPrincipal, l.IsOptional, l.ListPrice, l.UnitPrice, l.ManualDiscountPct,
            l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.CustomerItemCode, l.LeadTimeText, l.IsAccepted, l.AcceptedQty,
            [.. schedules[l.Id].Select(s => new QuoteScheduleDto(s.Id, s.Seq, Of(s.RequestedDate), s.Qty))])).ToList();
        return new QuoteDetail(header, lineDtos, sends);
    }

    public async Task<IReadOnlyList<QuoteRow>> ListAsync(int companyId, GetQuotes query, int userId, DateOnly today, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_Quote_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId, query.SalesAgentId, query.Search,
            query.ExpiringSoon, query.Unanswered,
        }, ct)).ConfigureAwait(false)).Select(r => new QuoteRow(r.Id, r.Number, Of(r.DocDate), (QuoteKind)r.Kind, r.PartnerId, r.PartnerName, r.IsProspect,
            r.SalesAgentId, r.SalesAgentName, r.CurrencyCode, r.NetAmount, r.MaxNetAmount, Of(r.ValidUntil), (QuoteStatus)r.Status, r.Revision, r.CustomerRfqRef,
            r.SentAt, Dates.Of(r.NextFollowUpDate), r.DaysToExpiry, r.DaysWithoutAnswer, r.ExpiringSoon)).ToList();

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_Quote_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public Task<QuoteState> SubmitAsync(int companyId, long id, string? number, byte[] rowVersion, Application.Approvals.ApprovalNeed? approval, int userId,
        CancellationToken ct) =>
        State("sales.usp_Quote_Submit", new
        {
            CompanyId = companyId, Id = id, Number = number, RowVersion = rowVersion, RequiredLevel = approval?.Level, ExtraDays = approval?.ExtraDays ?? 0,
            UserId = userId,
        }, ct);

    public Task<QuoteState> MarkSentAsync(int companyId, long id, SendChannel channel, string? recipient, int? attachmentId, DateOnly today, byte[]? rowVersion,
        int userId, CancellationToken ct) =>
        State("sales.usp_Quote_MarkSent", new
        {
            CompanyId = companyId, Id = id, Channel = (byte)channel, Recipient = recipient, AttachmentId = attachmentId, Today = Day(today), RowVersion = rowVersion,
            UserId = userId,
        }, ct);

    public Task<QuoteState> ReviseAsync(int companyId, long id, string reason, QuoteSave quote, Application.Approvals.ApprovalNeed? approval, int userId, DateOnly today,
        CancellationToken ct) =>
        State("sales.usp_Quote_Revise", new
        {
            CompanyId = companyId, Id = id, Reason = reason, Header = Header(quote), Lines = Lines(quote), Today = Day(today), quote.RowVersion,
            RequiredLevel = approval?.Level, ExtraDays = approval?.ExtraDays ?? 0, UserId = userId,
        }, ct);

    public Task<QuoteState> AcceptAsync(int companyId, RecordQuoteAcceptance a, DateOnly today, int userId, CancellationToken ct) =>
        State("sales.usp_Quote_RecordAcceptance", new
        {
            CompanyId = companyId, a.Id, AcceptedAt = Dates.To(a.AcceptedAt), a.AcceptedByContact, a.AcceptanceRef,
            Lines = JsonSerializer.Serialize(a.Lines), Today = Day(today), a.RowVersion, UserId = userId,
        }, ct);

    public Task<QuoteState> MarkLostAsync(int companyId, MarkQuoteLost lost, int userId, CancellationToken ct) =>
        State("sales.usp_Quote_MarkLost", new
        {
            CompanyId = companyId, lost.Id, lost.ReasonId, lost.CompetitorName, lost.CompetitorPriceNote, lost.RowVersion, UserId = userId,
        }, ct);

    public Task<QuoteState> CancelAsync(int companyId, CancelQuote cancel, int userId, CancellationToken ct) =>
        State("sales.usp_Quote_Cancel", new { CompanyId = companyId, cancel.Id, cancel.ReasonId, cancel.Note, cancel.RowVersion, UserId = userId }, ct);

    public async Task<IReadOnlyList<QuoteExpired>> ExpireAsync(int companyId, DateOnly today, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ExpiredRow>(Command("sales.usp_Quote_ExpireScan", new { CompanyId = companyId, Today = Day(today) }, ct))
            .ConfigureAwait(false)).Select(r => new QuoteExpired(r.Id, r.Number, (QuoteStatus)r.NewStatus, r.NetAmountRon, r.MaxNetAmountRon, r.OpportunityId))
        .ToList();

    public async Task<IReadOnlyList<SalesRevisionRow>> ListRevisionsAsync(int companyId, long id, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesRevisionRow>(Command("sales.usp_Quote_Revisions", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)).ToList();

    public Task<string?> GetRevisionSnapshotAsync(int companyId, long id, short revision, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(Command("sales.usp_Quote_Revisions",
            new { CompanyId = companyId, Id = id, Revision = revision }, ct));

    private async Task<QuoteState> State(string procedure, object parameters, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(Command(procedure, parameters, ct)).ConfigureAwait(false);
        return new QuoteState(r.Id, r.Number, (QuoteStatus)r.Status, r.Revision, r.RowVersion);
    }

    // Antetul fara linii si fara versiune (versiunea merge ca parametru binar).
    private static string Header(QuoteSave q) => JsonSerializer.Serialize(q with { Lines = [], RowVersion = null });

    private static string Lines(QuoteSave q) => JsonSerializer.Serialize(q.Lines);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ItemRow(int ItemVariantId, int? RequestedUomId, int ItemId, string VariantCode, bool IsActive, bool IsStockable, int UomId,
        decimal? FactorToBase, int VatRateId, decimal VatPercent, string? CustomerItemCode);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record StateRow(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

    private sealed record ExpiredRow(long Id, string? Number, byte NewStatus, decimal NetAmountRon, decimal MaxNetAmountRon, long? OpportunityId);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, byte Kind, int PartnerId,
        string PartnerName, bool IsProspect, int? ContactId, string? ContactName, string? QuoteEmail, int? DeliveryPointId, int? SalesAgentId, string? SalesAgentName,
        int? SalesChannelId, string? CustomerRfqRef, DateTime? CustomerRfqDate, byte? RfqSource, string CurrencyCode, int? PriceListId, string? PriceListCode,
        DateTime PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace, int? WarehouseId,
        DateTime? RequestedDate, DateTime ValidUntil, bool TentativeReserve, byte Status, short Revision, decimal ListAmount, decimal DiscountAmount,
        decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal MaxNetAmount, decimal MaxNetAmountRon, DateTime? SentAt,
        DateTime? AcceptedAt, string? AcceptedByContact, string? AcceptanceRef, DateTime? LostAt, int? LostReasonId, string? LostReasonName, string? CompetitorName,
        string? CompetitorPriceNote, DateTime? CancelledAt, int? CancelReasonId, string? CancelNote, DateTime? NextFollowUpDate, string? NoteToCustomer,
        string? InternalNote, int CreatedBy, string CreatedByName, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNo, byte Kind, int? ItemVariantId, string? VariantCode, string? VariantName, bool IsStockable, int? UomId,
        string? UomCode, decimal? Qty, decimal? QtyBase, string? Description, string? AlternativeGroup, bool IsPrincipal, bool IsOptional, decimal? ListPrice,
        decimal? UnitPrice, decimal ManualDiscountPct, bool IsPriceOverridden, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount,
        string? CustomerItemCode, string? LeadTimeText, bool? IsAccepted, decimal? AcceptedQty);

    private sealed record ScheduleRow(long Id, long LineId, short Seq, DateTime RequestedDate, decimal Qty);

    private sealed record SendRow(long Id, short Revision, byte Channel, string? Recipient, DateTime SentAt, string SentByName, int? AttachmentId);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, byte Kind, int PartnerId, string PartnerName, bool IsProspect, int? SalesAgentId,
        string? SalesAgentName, string CurrencyCode, decimal NetAmount, decimal MaxNetAmount, DateTime ValidUntil, byte Status, short Revision,
        string? CustomerRfqRef, DateTime? SentAt, DateTime? NextFollowUpDate, int? DaysToExpiry, int? DaysWithoutAnswer, bool ExpiringSoon);
}
