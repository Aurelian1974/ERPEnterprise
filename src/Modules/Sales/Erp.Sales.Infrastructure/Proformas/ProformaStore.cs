using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Treasury;
using Erp.Sales.Application;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Proformas;

/// <summary>Proformele prin sales.usp_Proforma_* (V3 3.11): antetul si liniile ca JSON (valorile le calculeaza aplicatia, SP-13).</summary>
public sealed class ProformaStore(IDbSession session) : ISalesProformaStore, IProformaQueries
{
    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, ProformaSave proforma, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proforma);
        var header = JsonSerializer.Serialize(proforma with { Lines = [], RowVersion = null });
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_Proforma_Save", new
        {
            CompanyId = companyId, Header = header, Lines = JsonSerializer.Serialize(proforma.Lines), proforma.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (r.Id, r.RowVersion);
    }

    public async Task<ProformaDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Proforma_Get",
            new { CompanyId = companyId, Id = id, UserId = userId, Today = Day(today) }, ct)).ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new ProformaLineDto(l.Id, l.LineNo, l.SourceLineId, l.ItemVariantId,
            l.VariantCode, l.UomId, l.UomCode, l.Qty, l.UnitPrice, l.Description, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount)).ToList();
        var payments = (await grid.ReadAsync<PaymentRow>().ConfigureAwait(false)).Select(Payment).ToList();
        var header = new ProformaHeaderDto(h.Id, h.Number, Of(h.DocDate), Of(h.DueDate), h.TransactionTypeId, h.TransactionCode, (ProformaKind)h.Kind, h.PartnerId,
            h.PartnerName, h.SalesOrderId, h.SalesOrderNumber, h.SalesQuoteId, h.SalesQuoteNumber, h.AdvancePct, h.AdvanceAmount, h.CurrencyCode.Trim(),
            h.ExchangeRate, h.NetAmount, h.VatAmount, h.TotalAmount, h.TotalAmountRon, h.PaidAmount, (ProformaStatus)h.Status, h.Email, h.Note, h.IssuedAt,
            h.CancelledAt, h.CancelNote, h.CreatedBy, h.CreatedByName, h.RowVersion);
        return new ProformaDetail(header, lines, payments);
    }

    public async Task<IReadOnlyList<ProformaRow>> ListAsync(int companyId, GetProformas query, int userId, DateOnly today, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_Proforma_List", new
        {
            CompanyId = companyId, UserId = userId, Today = Day(today), Status = (byte?)query.Status, query.PartnerId, query.SalesOrderId, query.Search,
        }, ct)).ConfigureAwait(false)).Select(r => new ProformaRow(r.Id, r.Number, Of(r.DocDate), Of(r.DueDate), (ProformaKind)r.Kind, r.PartnerId, r.PartnerName,
            r.SalesOrderId, r.SalesOrderNumber, r.CurrencyCode.Trim(), r.TotalAmount, r.PaidAmount, (ProformaStatus)r.Status)).ToList();
    }

    public async Task<ProformaState> SetStatusAsync(int companyId, long id, byte action, string? number, string? note, byte[]? rowVersion, int userId,
        CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(Command("sales.usp_Proforma_SetStatus", new
        {
            CompanyId = companyId, Id = id, Action = action, Number = number, Note = note, RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new ProformaState(r.Id, r.Number, (ProformaStatus)r.Status, r.RowVersion);
    }

    public Task<ProformaPaymentResult> LinkAsync(int companyId, long id, ProformaPaymentWrite payment, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return PaymentAsync(new
        {
            CompanyId = companyId, Id = id, Link = true, payment.SourceModule, payment.SourceDocumentId, payment.SourceLineId, payment.Number,
            PaymentDate = Day(payment.PaymentDate), payment.Amount, payment.AmountRon, payment.MatchedBy, UserId = userId,
        }, ct);
    }

    public Task<ProformaPaymentResult> UnlinkAsync(int companyId, long id, long paymentId, int userId, CancellationToken ct) =>
        PaymentAsync(new { CompanyId = companyId, Id = id, Link = false, PaymentId = paymentId, UserId = userId }, ct);

    public async Task<(long Id, string CurrencyCode, decimal ExchangeRate)?> FindByReferenceAsync(int companyId, int partnerId, string reference, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<FoundRow>(Command("sales.usp_Proforma_Lookup",
            new { CompanyId = companyId, Mode = (byte)1, PartnerId = partnerId, Ref = reference }, ct)).ConfigureAwait(false);
        return r is null ? null : (r.Id, r.CurrencyCode.Trim(), r.ExchangeRate);
    }

    public async Task<IReadOnlyList<long>> OpenForOrderAsync(int companyId, long salesOrderId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<long>(Command("sales.usp_Proforma_Lookup",
            new { CompanyId = companyId, Mode = (byte)2, SalesOrderId = salesOrderId }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<ProformaDto>> GetOpenAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<OpenRow>(Command("sales.usp_Proforma_Lookup", new { CompanyId = companyId, Mode = (byte)3, PartnerId = partnerId }, ct))
            .ConfigureAwait(false)).Select(r => new ProformaDto(r.Id, r.Number, Of(r.DocDate), Of(r.DueDate), (ProformaKind)r.Kind, r.PartnerId, r.SalesOrderId,
            r.CurrencyCode.Trim(), r.TotalAmount, r.PaidAmount)).ToList();

    public async Task<IReadOnlyList<ProformaPaymentDto>> GetPaymentsAsync(int companyId, long proformaId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<PaymentRow>(Command("sales.usp_Proforma_Lookup", new { CompanyId = companyId, Mode = (byte)4, Id = proformaId }, ct))
            .ConfigureAwait(false)).Select(Payment).ToList();

    private async Task<ProformaPaymentResult> PaymentAsync(object parameters, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<PaymentResultRow>(Command("sales.usp_Proforma_Payment", parameters, ct)).ConfigureAwait(false);
        return new ProformaPaymentResult(new ProformaState(r.Id, r.Number, (ProformaStatus)r.Status, r.RowVersion), r.SalesOrderId, r.AdvanceReleased);
    }

    private static ProformaPaymentDto Payment(PaymentRow r) => new(r.Id, r.ProformaId, r.SourceModule, r.SourceDocumentId, r.SourceLineId, r.Number,
        Of(r.PaymentDate), r.Amount, r.AmountRon, r.MatchedBy, r.LinkedAt);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record StateRow(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

    private sealed record PaymentResultRow(long Id, string? Number, byte Status, decimal PaidAmount, decimal TotalAmount, long? SalesOrderId, bool AdvanceReleased,
        byte[] RowVersion);

    private sealed record FoundRow(long Id, string CurrencyCode, decimal ExchangeRate);

    private sealed record OpenRow(long Id, string Number, DateTime DocDate, DateTime DueDate, byte Kind, int PartnerId, long? SalesOrderId, string CurrencyCode,
        decimal TotalAmount, decimal PaidAmount);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, DateTime DueDate, int TransactionTypeId, string TransactionCode, byte Kind,
        int PartnerId, string PartnerName, long? SalesOrderId, string? SalesOrderNumber, long? SalesQuoteId, string? SalesQuoteNumber, decimal? AdvancePct,
        decimal? AdvanceAmount, string CurrencyCode, decimal ExchangeRate, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal TotalAmountRon,
        decimal PaidAmount, byte Status, string? Email, string? Note, DateTime? IssuedAt, DateTime? CancelledAt, string? CancelNote, int CreatedBy,
        string CreatedByName, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNo, long? SourceLineId, int? ItemVariantId, string? VariantCode, int? UomId, string? UomCode, decimal? Qty,
        decimal? UnitPrice, string Description, int? VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount);

    private sealed record PaymentRow(long Id, long ProformaId, string SourceModule, long SourceDocumentId, long SourceLineId, string? Number, DateTime PaymentDate,
        decimal Amount, decimal AmountRon, byte MatchedBy, DateTime LinkedAt);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, DateTime DueDate, byte Kind, int PartnerId, string PartnerName, long? SalesOrderId,
        string? SalesOrderNumber, string CurrencyCode, decimal TotalAmount, decimal PaidAmount, byte Status);
}

/// <summary>Jurnalul trimiterilor comenzii si proformei (sales.usp_SalesDocument_MarkSent, sales.usp_SalesDocument_Sends).</summary>
public sealed class SalesDocumentSendStore(IDbSession session) : ISalesDocumentSendStore
{
    public async Task<(long Id, string? Number, byte Status, short Revision, byte[] RowVersion)> MarkSentAsync(int companyId, SalesDocumentType documentType,
        long id, SendChannel channel, string? recipient, int? attachmentId, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(new CommandDefinition("sales.usp_SalesDocument_MarkSent", new
        {
            CompanyId = companyId, DocumentType = (byte)documentType, Id = id, Channel = (byte)channel, Recipient = recipient, AttachmentId = attachmentId,
            UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return (r.Id, r.Number, r.Status, r.Revision, r.RowVersion);
    }

    public async Task<IReadOnlyList<SalesDocumentSendDto>> ListAsync(int companyId, SalesDocumentType documentType, long id, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SendRow>(new CommandDefinition("sales.usp_SalesDocument_Sends",
            new { CompanyId = companyId, DocumentType = (byte)documentType, Id = id }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false))
        .Select(r => new SalesDocumentSendDto(r.Id, r.Revision, (SendChannel)r.Channel, r.Recipient, r.SentAt, r.SentBy, r.SentByName, r.AttachmentId)).ToList();

    private sealed record StateRow(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

    private sealed record SendRow(long Id, short Revision, byte Channel, string? Recipient, DateTime SentAt, int SentBy, string SentByName, int? AttachmentId);
}

/// <summary>
/// Incasarile asteptate din comenzi si proforme pentru F5 (V3 6; sales.usp_SalesBacklog_Forecast). Liniile comenzii se socotesc cu TVA, pe restul deschis
/// al fiecarei livrari; partea acoperita de proformele emise ale comenzii se asteapta pe proforma, la scadenta ei.
/// </summary>
public sealed class SalesBacklogForecast(IDbSession session) : ISalesBacklogForecast
{
    public async Task<IReadOnlyList<SalesBacklogRow>> GetOpenAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<Row>(new CommandDefinition("sales.usp_SalesBacklog_Forecast",
            new { CompanyId = companyId, From = from.ToDateTime(TimeOnly.MinValue), To = to.ToDateTime(TimeOnly.MinValue) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
        .Select(r => new SalesBacklogRow(r.DocumentId, (SalesDocumentType)r.DocumentType, r.Number, r.PartnerId, r.CurrencyCode.Trim(), r.AmountWithVat,
            r.AmountWithVatRon, DateOnly.FromDateTime(r.ExpectedReceiptDate), r.IsAdvance, r.IsOnHold)).ToList();

    private sealed record Row(long DocumentId, byte DocumentType, string Number, int PartnerId, string CurrencyCode, decimal AmountWithVat, decimal AmountWithVatRon,
        DateTime ExpectedReceiptDate, bool IsAdvance, bool IsOnHold);
}

/// <summary>
/// Consumatorul IncasareInregistrata (V3 5.2, 3.11): pe fiecare linie a incasarii de la un client, referinta (SettlementRef) care contine numarul unei
/// proforme emise a lui leaga suma (in moneda proformei; din lei la cursul proformei cand monedele difera). Incasarea care acopera avansul ridica
/// AdvanceHold-ul comenzii. In contextul de sistem al firmei mesajului; linia deja legata se ignora in procedura (redistribuirea mesajului).
/// </summary>
public sealed class LinkProformaOnReceipt(IDbSession session, ISalesProformaStore store, ProformaService proformas, IPrecisionService precision,
    ICurrentContext context, ILogger<LinkProformaOnReceipt> log)
    : IIntegrationEventHandler<IncasareInregistrata>
{
    public async Task HandleAsync(IncasareInregistrata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.PartnerId is not { } partnerId)
        {
            return;
        }

        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        foreach (var line in evt.Lines.Where(l => !string.IsNullOrWhiteSpace(l.SettlementRef) && l.Amount > 0))
        {
            var found = await store.FindByReferenceAsync(context.CompanyId, partnerId, line.SettlementRef!, ct).ConfigureAwait(false);
            if (found is not { } proforma)
            {
                continue;
            }

            var amount = string.Equals(proforma.CurrencyCode, evt.CurrencyCode, StringComparison.OrdinalIgnoreCase)
                ? line.Amount
                : PrecisionRounding.Amount(line.AmountRon / (proforma.ExchangeRate == 0 ? 1m : proforma.ExchangeRate), amounts);
            await proformas.LinkAsync(proforma.Id, new ProformaPaymentWrite(evt.DocumentType, evt.DocumentId, line.LineId, evt.Number, evt.DocumentDate, amount,
                line.AmountRon, 1), ct).ConfigureAwait(false);
            log.LogInformation("Încasarea {Document} linia {Line} s-a legat de proforma {Proforma}.", evt.Number, line.LineId, proforma.Id);
        }
    }
}
