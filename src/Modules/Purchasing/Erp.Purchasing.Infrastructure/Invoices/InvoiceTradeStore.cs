using System.Data;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Datele de comert exterior ale facturii si verificarile VIES prin purch.usp_SupplierInvoiceTrade_* si purch.usp_ViesCheck_* (02.04 A6 4.1).</summary>
public sealed class InvoiceTradeStore(IDbSession session) : IInvoiceTradeStore
{
    public Task<InvoiceTradeDto?> EnsureAsync(int companyId, long invoiceId, int userId, CancellationToken ct) =>
        Read("purch.usp_SupplierInvoiceTrade_Ensure", new { CompanyId = companyId, InvoiceId = invoiceId, UserId = userId }, ct);

    public Task<InvoiceTradeDto?> GetAsync(int companyId, long invoiceId, CancellationToken ct) =>
        Read("purch.usp_SupplierInvoiceTrade_Get", new { CompanyId = companyId, InvoiceId = invoiceId }, ct);

    public Task SaveAsync(int companyId, long invoiceId, InvoiceTradeSave save, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("LineId", typeof(long));
        table.Columns.Add("OriginCountryCode", typeof(string));
        table.Columns.Add("CnCode", typeof(string));
        table.Columns.Add("NetMassKg", typeof(decimal));
        table.Columns.Add("SupplementaryQty", typeof(decimal));
        foreach (var l in save.Lines)
        {
            table.Rows.Add(l.LineId, (object?)l.OriginCountryCode ?? DBNull.Value, (object?)l.CnCode ?? DBNull.Value, (object?)l.NetMassKg ?? DBNull.Value,
                (object?)l.SupplementaryQty ?? DBNull.Value);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, InvoiceId = invoiceId, save.Incoterm, save.IncotermPlace, save.TransportModeCode, save.TransactionNatureCode,
            save.ContainerOrVehicleNo, save.DispatchCountryCode, SupplyDate = save.SupplyDate?.ToDateTime(TimeOnly.MinValue), UserId = userId,
        });
        parameters.Add("Lines", table.AsTableValuedParameter("purch.InvoiceLineTradeList"));
        return session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoiceTrade_Save", parameters, ct));
    }

    public Task SetComputedAsync(long invoiceId, DateOnly? exigibility, long? viesCheckId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoiceTrade_SetComputed",
            new { InvoiceId = invoiceId, VatExigibilityDate = exigibility?.ToDateTime(TimeOnly.MinValue), ViesCheckId = viesCheckId }, ct));

    public async Task SetReverseChargeReasonAsync(long invoiceId, string reason, int userId, CancellationToken ct)
    {
        var current = await session.Connection.QuerySingleOrDefaultAsync<(DateTime? Exigibility, long? ViesCheckId)>(new CommandDefinition(
            "SELECT VatExigibilityDate, ViesCheckId FROM purch.SupplierInvoiceTrade WHERE InvoiceId = @invoiceId", new { invoiceId }, session.Transaction,
            cancellationToken: ct)).ConfigureAwait(false);
        await session.Connection.ExecuteAsync(Command("purch.usp_SupplierInvoiceTrade_SetComputed", new
        {
            InvoiceId = invoiceId, VatExigibilityDate = current.Exigibility, current.ViesCheckId, ReverseChargeReason = reason, ApprovedBy = userId,
        }, ct)).ConfigureAwait(false);
    }

    public Task<ViesPartner?> GetViesPartnerAsync(int partnerId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<ViesPartner>(new CommandDefinition(
            "SELECT p.Id AS PartnerId, p.CountryCode, c.IsEu, p.FiscalCode FROM core.Partner AS p JOIN core.Country AS c ON c.Code = p.CountryCode WHERE p.Id = @partnerId",
            new { partnerId }, session.Transaction, cancellationToken: ct));

    public Task<long> AddViesCheckAsync(int companyId, int partnerId, string countryCode, string vatNumber, ViesResult result, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_ViesCheck_Save", new
        {
            CompanyId = companyId, PartnerId = partnerId, CountryCode = countryCode, VatNumber = vatNumber, RequestDate = result.RequestDate.ToDateTime(TimeOnly.MinValue),
            result.IsValid, result.TraderName, result.TraderAddress, result.ConsultationNumber, ErrorMessage = result.Error, UserId = userId,
        }, ct));

    public async Task<ViesCheckDto?> GetViesCheckAsync(long id, CancellationToken ct)
    {
        var companyId = await session.Connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CompanyId FROM purch.ViesCheck WHERE Id = @id", new { id },
            session.Transaction, cancellationToken: ct)).ConfigureAwait(false);
        return (await List(companyId, null, id, ct).ConfigureAwait(false)).FirstOrDefault();
    }

    public Task<IReadOnlyList<ViesCheckDto>> ListViesChecksAsync(int companyId, int? partnerId, CancellationToken ct) => List(companyId, partnerId, null, ct);

    private async Task<IReadOnlyList<ViesCheckDto>> List(int companyId, int? partnerId, long? id, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ViesRow>(Command("purch.usp_ViesCheck_List", new { CompanyId = companyId, PartnerId = partnerId, Id = id }, ct))
                .ConfigureAwait(false))
            .Select(r => new ViesCheckDto(r.Id, r.PartnerId, r.CountryCode, r.VatNumber, DateOnly.FromDateTime(r.RequestDate), r.IsValid, r.TraderName, r.TraderAddress,
                r.ConsultationNumber, r.ErrorMessage, r.CheckedAt))];

    private async Task<InvoiceTradeDto?> Read(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<InvoiceLineTradeDto>().ConfigureAwait(false)).ToList();
        if (h is null)
        {
            return null;
        }

        ViesCheckDto? vies = h.ViesId is { } viesId
            ? new ViesCheckDto(viesId, h.ViesPartnerId!.Value, h.ViesCountryCode!, h.ViesVatNumber!, DateOnly.FromDateTime(h.ViesRequestDate!.Value), h.ViesIsValid,
                h.ViesTraderName, h.ViesTraderAddress, h.ViesConsultationNumber, h.ViesErrorMessage, h.ViesCheckedAt!.Value)
            : null;
        return new InvoiceTradeDto(h.InvoiceId, h.PartnerCountryCode, h.PartnerIsEu, DateOnly.FromDateTime(h.DocumentDate), h.Incoterm?.Trim(), h.IncotermPlace,
            h.TransportModeCode, h.TransactionNatureCode, h.ContainerOrVehicleNo, h.DispatchCountryCode, h.SupplyDate is { } s ? DateOnly.FromDateTime(s) : null,
            h.VatExigibilityDate is { } e ? DateOnly.FromDateTime(e) : null, h.ReverseChargeReason, vies, lines);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HeaderRow(long InvoiceId, string PartnerCountryCode, bool PartnerIsEu, DateTime DocumentDate, string? Incoterm, string? IncotermPlace,
        string? TransportModeCode, string? TransactionNatureCode, string? ContainerOrVehicleNo, string? DispatchCountryCode, DateTime? SupplyDate,
        DateTime? VatExigibilityDate, string? ReverseChargeReason, long? ViesId, int? ViesPartnerId, string? ViesCountryCode, string? ViesVatNumber,
        DateTime? ViesRequestDate, bool? ViesIsValid, string? ViesTraderName, string? ViesTraderAddress, string? ViesConsultationNumber, string? ViesErrorMessage,
        DateTime? ViesCheckedAt);

    private sealed record ViesRow(long Id, int PartnerId, string CountryCode, string VatNumber, DateTime RequestDate, bool? IsValid, string? TraderName,
        string? TraderAddress, string? ConsultationNumber, string? ErrorMessage, DateTime CheckedAt);
}

/// <summary>
/// Verificarea VIES prin serviciul REST public al Comisiei Europene (check-vat-number), pana cand modulul Integrari (02.14) preia apelul pe acelasi port.
/// Raspunsul neasteptat sau lipsa raspunsului lasa verificarea nedecisa (IsValid null), cu motivul.
/// </summary>
public sealed class ViesRestClient : IViesClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct)
    {
        var url = new Uri($"https://ec.europa.eu/taxation_customs/vies/rest-api/ms/{Uri.EscapeDataString(countryCode)}/vat/{Uri.EscapeDataString(vatNumber)}");
        var today = DateOnly.FromDateTime(DateTime.Today);
        try
        {
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ViesResult(null, today, null, null, null, $"VIES a răspuns {(int)response.StatusCode}.");
            }

            var body = await response.Content.ReadFromJsonAsync<ViesResponse>(ct).ConfigureAwait(false);
            if (body?.IsValid is null)
            {
                return new ViesResult(null, today, null, null, null, body?.UserError ?? "Răspuns VIES necunoscut.");
            }

            var date = body.RequestDate is { } d && DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? DateOnly.FromDateTime(parsed) : today;
            return new ViesResult(body.IsValid, date, Clean(body.Name), Clean(body.Address), body.RequestIdentifier, null);
        }
        catch (HttpRequestException e)
        {
            return new ViesResult(null, today, null, null, null, "VIES nu răspunde: " + e.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ViesResult(null, today, null, null, null, "VIES nu a răspuns în timp util.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "---" ? null : value.Trim();

    private sealed record ViesResponse(
        [property: JsonPropertyName("isValid")] bool? IsValid,
        [property: JsonPropertyName("requestDate")] string? RequestDate,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("address")] string? Address,
        [property: JsonPropertyName("requestIdentifier")] string? RequestIdentifier,
        [property: JsonPropertyName("userError")] string? UserError);
}
