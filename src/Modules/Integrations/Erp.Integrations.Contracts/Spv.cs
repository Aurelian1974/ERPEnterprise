namespace Erp.Integrations.Contracts;

/// <summary>Sensul facturilor e-Factura din SPV (02.14, 4.6): primite (mesajele <c>P</c>) sau trimise si validate (mesajele <c>T</c>).</summary>
public enum SpvDirection : byte
{
    Received = 1,
    Sent = 2,
}

/// <summary>
/// O factura e-Factura din SPV, cu valorile din XML (02.14, 4.6; I5): CIF-ul partenerului (furnizorul la primite, clientul la trimise, fara prefixul RO),
/// numarul, data, moneda si valorile; nota de credit (UBL 381) are valorile negative. Indexul de incarcare si id-ul mesajului ANAF leaga factura de SPV.
/// </summary>
public sealed record SpvInvoiceDto(long MessageId, long AnafId, long? UploadIndex, SpvDirection Direction, string? PartnerFiscalCode, string? PartnerName,
    string InvoiceNumber, DateOnly IssueDate, string CurrencyCode, decimal TaxExclusiveAmount, decimal VatAmount, decimal TotalAmount, bool IsCreditNote);

/// <summary>
/// Facturile e-Factura din SPV ale unei perioade (02.14, 4.6; I5), pentru Finante (C4 3.4: comparatia cu P300). Perioada e data emiterii din XML; se
/// intorc doar mesajele descarcate. Fara modulul Integrari, Finantele folosesc o implementare care intoarce lista goala.
/// </summary>
public interface IEInvoiceSpvQueries
{
    Task<IReadOnlyList<SpvInvoiceDto>> ListAsync(int companyId, DateOnly from, DateOnly to, SpvDirection direction, CancellationToken ct);
}
