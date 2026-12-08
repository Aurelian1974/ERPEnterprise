using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.EInvoices;

/// <summary>e-Factura emisa prin sales.usp_EInvoice_* (V5 3.7).</summary>
public sealed class EInvoiceStore(IDbSession session) : IEInvoiceStore
{
    public async Task<EInvoiceSource?> GetSourceAsync(int companyId, long invoiceId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_EInvoice_Document", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var s = await grid.ReadSingleAsync<SellerRow>().ConfigureAwait(false);
        var b = await grid.ReadSingleAsync<BuyerRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new EInvoiceLineRow(l.LineNo, l.Name, l.SellerItemCode, l.CustomerItemCode,
            l.UneceCode.Trim(), l.Qty, l.UnitPrice, l.NetAmount, l.VatCategoryCode.Trim(), l.VatPercent, l.CnCode?.Trim(), l.CpvCode, l.UneceKnown, l.ListPrice)).ToList();
        var vat = (await grid.ReadAsync<VatRow>().ConfigureAwait(false)).Select(v => new EInvoiceVatRow(v.VatCategoryCode.Trim(), v.VatRate, v.TaxableAmount,
            v.VatAmount, v.ExemptionReasonCode, v.ExemptionReasonText)).ToList();
        var prepaid = (await grid.ReadAsync<PrepaidRow>().ConfigureAwait(false)).Select(p => new EInvoicePrepaidRow(p.Number, DateOnly.FromDateTime(p.DocDate)))
            .ToList();
        return new EInvoiceSource(
            new EInvoiceHeaderRow(h.Id, (SalesInvoiceKind)h.InvoiceKind, h.Number, Of(h.DocDate), OfN(h.TaxPointDate), Of(h.DueDate), h.CurrencyCode.Trim(),
                h.ExchangeRate, h.VatAmountRon, h.BuyerReference, h.CustomerOrderRef, h.ContractRef, OfN(h.BillingPeriodFrom), OfN(h.BillingPeriodTo), h.Notes,
                h.LegalMentions, h.PaymentMeansCode, h.PayeeIban, (SalesInvoiceStatus)h.Status, (SalesEInvoiceStatus)h.EInvoiceStatus, h.PartnerId, h.RowVersion,
                h.IsReversal, h.CreditNoteFormat, OfN(h.CreditPeriodFrom), OfN(h.CreditPeriodTo), (DiscountPresentation)h.DiscountPresentation),
            new EInvoiceSellerRow(s.Name, s.FiscalCode, s.VatPayer, s.TradeRegisterNo, s.Address, s.City, s.PostalCode, s.CountyCode, s.CountryCode.Trim()),
            new EInvoiceBuyerRow(b.Name, b.FiscalCode, b.VatPayer, b.PartnerType, b.Address, b.City, b.PostalCode, b.CountyCode, b.CountryCode.Trim(), b.Email, b.Phone),
            lines, vat, prepaid);
    }

    public Task<short> EnqueueAsync(int companyId, long invoiceId, string xml, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<short>(Command("sales.usp_EInvoice_Enqueue",
            new { CompanyId = companyId, InvoiceId = invoiceId, Xml = xml, UserId = userId }, ct));

    public async Task<EInvoiceResponseSaved> SaveResponseAsync(int companyId, long invoiceId, short? attempt, SalesEInvoiceStatus status, long? uploadIndex,
        long? downloadId, IReadOnlyList<string>? messages, string? signedXml, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ResponseRow>(Command("sales.usp_EInvoice_SaveResponse", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, Attempt = attempt, Status = (byte)status, UploadIndex = uploadIndex, DownloadId = downloadId,
            Messages = EInvoiceMessages.ToJson(messages), SignedXml = signedXml, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new EInvoiceResponseSaved(r.Number, r.Attempt, (SalesEInvoiceStatus)r.EInvoiceStatus, r.EInvoiceUploadIndex);
    }

    public Task<byte[]> CorrectAsync(int companyId, long invoiceId, string? buyerReference, IReadOnlyList<EInvoiceLineCorrection> lines, byte[] rowVersion,
        int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_EInvoice_Correct", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, BuyerReference = buyerReference,
            Lines = JsonSerializer.Serialize(lines.Select(l => new { l.LineId, l.CustomerItemCode })), RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<EInvoiceSubmissionDto>> SubmissionsAsync(int companyId, long invoiceId, short? attempt, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SubmissionRow>(Command("sales.usp_EInvoice_Submissions",
            new { CompanyId = companyId, InvoiceId = invoiceId, Attempt = attempt }, ct)).ConfigureAwait(false))
            .Select(s => new EInvoiceSubmissionDto(s.Id, s.Attempt, Status(s.Status), s.UploadIndex, s.DownloadId, EInvoiceMessages.FromJson(s.Messages), s.CreatedAt,
                s.CreatedByName, s.SentAt, s.RespondedAt, s.XmlContent, s.SignedXml))];

    public async Task<IReadOnlyList<EInvoiceLate>> MarkLateAsync(int companyId, DateOnly today, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<EInvoiceLate>(Command("sales.usp_EInvoice_MarkLate",
            new { CompanyId = companyId, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)];

    /// <summary>Starea incercarii: 1 Generat se arata ca „De trimis”.</summary>
    private static SalesEInvoiceStatus Status(byte s) => s == 1 ? SalesEInvoiceStatus.ToSend : (SalesEInvoiceStatus)s;

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private static DateOnly? OfN(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HeaderRow(long Id, byte InvoiceKind, string? Number, DateTime DocDate, DateTime? TaxPointDate, DateTime DueDate, string CurrencyCode,
        decimal ExchangeRate, decimal VatAmountRon, string? BuyerReference, string? CustomerOrderRef, string? ContractRef, DateTime? BillingPeriodFrom,
        DateTime? BillingPeriodTo, string? Notes, string? LegalMentions, string PaymentMeansCode, string? PayeeIban, byte Status, byte EInvoiceStatus,
        int PartnerId, byte[] RowVersion, bool IsReversal, short CreditNoteFormat, DateTime? CreditPeriodFrom, DateTime? CreditPeriodTo, byte DiscountPresentation);

    private sealed record SellerRow(string Name, string FiscalCode, bool VatPayer, string? TradeRegisterNo, string Address, string City, string? PostalCode,
        string? CountyCode, string CountryCode);

    private sealed record BuyerRow(string Name, string? FiscalCode, bool VatPayer, byte PartnerType, string? Address, string? City, string? PostalCode,
        string? CountyCode, string CountryCode, string? Email, string? Phone);

    private sealed record LineRow(short LineNo, string? Name, string? SellerItemCode, string? CustomerItemCode, string UneceCode, decimal Qty, decimal UnitPrice,
        decimal NetAmount, string VatCategoryCode, decimal VatPercent, string? CnCode, string? CpvCode, bool UneceKnown, decimal? ListPrice);

    private sealed record VatRow(string VatCategoryCode, decimal VatRate, decimal TaxableAmount, decimal VatAmount, string? ExemptionReasonCode,
        string? ExemptionReasonText);

    private sealed record PrepaidRow(string Number, DateTime DocDate);

    private sealed record ResponseRow(string Number, short Attempt, byte EInvoiceStatus, long? EInvoiceUploadIndex);

    private sealed record SubmissionRow(long Id, short Attempt, byte Status, long? UploadIndex, long? DownloadId, string? Messages, DateTime CreatedAt,
        string CreatedByName, DateTime? SentAt, DateTime? RespondedAt, string? XmlContent, string? SignedXml);
}

/// <summary>
/// Portul e-Factura fara transmitere: instalarile fara modulul Integrari (02.14) incarca XML-ul manual in SPV si inregistreaza indexul si raspunsul pe
/// factura. Integrarile il inlocuiesc cu transmiterea prin coada, pornita pe firma.
/// </summary>
public sealed class ManualEInvoiceGateway : IEInvoiceGateway
{
    public Task<bool> IsEnabledAsync(int companyId, CancellationToken ct) => Task.FromResult(false);

    public Task<EInvoiceUploadResult> SubmitAsync(EInvoiceDocumentDto document, string xml, short attempt, CancellationToken ct) =>
        throw new NotSupportedException("Transmiterea în SPV vine cu modulul Integrări ANAF (02.14).");
}

/// <summary>Jobul zilnic al termenului e-Factura (V5 3.7): facturile netrimise, respinse sau cu eroare trecute de termen devin Intarziate.</summary>
public sealed class EInvoiceLateJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<EInvoiceLateJob> log)
{
    public const string JobId = "sales-einvoice-late";

    public const string Schedule = "0 7 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition(
                "SELECT DISTINCT CompanyId FROM sales.SalesInvoice WHERE EInvoiceStatus IN (1, 4, 5)", transaction: session.Transaction, cancellationToken: ct))
                .ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var late = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            late += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new MarkLateEInvoices(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("e-Factura: {Count} facturi trecute în Întârziată.", late);
        return late;
    }
}
