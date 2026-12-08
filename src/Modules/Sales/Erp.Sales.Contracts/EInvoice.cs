using Erp.Core.Contracts;

namespace Erp.Sales.Contracts;

// Vanzari V5.3 (02.03, V5 3.7, 6): documentul e-Factura (datele UBL CIUS-RO ale facturii emise), portul de transmitere implementat de Integrari 02.14,
// problemele e-Factura citite de alte module si evenimentul schimbarii starii.

/// <summary>O parte a facturii (BG-4 vanzatorul, BG-7 cumparatorul): codul de TVA (BT-31/48, cu prefixul tarii), identificatorul legal (BT-30/47), adresa.</summary>
public sealed record EInvoicePartyDto(string Name, string? VatId, string? LegalId, string? Street, string? City, string? PostalCode, string? CountySubentity,
    string CountryCode, string? Email, string? Phone);

/// <summary>
/// O linie (BG-25): cantitatea in codul UN/ECE, pretul (inainte de discount), discountul ca valoare, valoarea neta, categoria si cota de TVA; codul NC
/// si codul CPV al articolului (BT-158, V5.5).
/// </summary>
public sealed record EInvoiceLineDto(short LineNo, string Name, string? SellerItemCode, string? BuyerItemCode, string UneceCode, decimal Qty, decimal UnitPrice,
    decimal AllowanceAmount, decimal NetAmount, string VatCategoryCode, decimal VatPercent, string? CnCode = null, string? CpvCode = null,
    decimal? GrossPrice = null);

/// <summary>
/// Reducerea la nivel de document (BG-20, V2 3.7 prezentarea 3): discounturile regulilor, pe categorie si cota de TVA, cu motivul (BT-97) si codul 95.
/// </summary>
public sealed record EInvoiceAllowanceDto(string Reason, decimal Amount, string VatCategoryCode, decimal VatPercent);

/// <summary>Rezumatul TVA pe categorie si cota (BG-23), cu motivul de scutire (BT-121) pe categoriile scutite.</summary>
public sealed record EInvoiceVatBreakdownDto(string VatCategoryCode, decimal VatPercent, decimal TaxableAmount, decimal VatAmount, string? ExemptionReasonCode,
    string? ExemptionReason);

/// <summary>Factura de avans regularizata pe aceasta factura (BG-3, referinta la factura anterioara).</summary>
public sealed record EInvoicePrepaidDto(string Number, DateOnly IssueDate);

/// <summary>
/// Documentul e-Factura al unei facturi emise (V5 6, completat cu vanzatorul, perioada facturata si TVA-ul in lei, BT-111): tipul (380), numarul si datele,
/// moneda si cursul, partile, referintele, liniile, rezumatul TVA, avansurile regularizate, modalitatea de plata (UNCL 4461) si contul, mentiunile.
/// </summary>
public sealed record EInvoiceDocumentDto(int CompanyId, string SourceModule, long InvoiceId, string InvoiceTypeCode, string Number, DateOnly IssueDate,
    DateOnly? TaxPointDate, DateOnly? DueDate, string CurrencyCode, decimal? ExchangeRate, decimal VatAmountRon, EInvoicePartyDto Seller, EInvoicePartyDto Buyer,
    string? BuyerReference, string? OrderReference, string? ContractReference, DateOnly? PeriodFrom, DateOnly? PeriodTo, IReadOnlyList<EInvoiceLineDto> Lines,
    IReadOnlyList<EInvoiceVatBreakdownDto> VatBreakdown, IReadOnlyList<EInvoicePrepaidDto> Prepaid, string PaymentMeansCode, string? PayeeIban,
    IReadOnlyList<string> Notes, EInvoiceAttachmentDto? Pdf = null, IReadOnlyList<EInvoiceAllowanceDto>? Allowances = null);

/// <summary>Documentul atasat in UBL (BG-24, AdditionalDocumentReference): PDF-ul facturii cand EInvoiceAttachPdf e pornit (V5 3.10, V5.6).</summary>
public sealed record EInvoiceAttachmentDto(string FileName, string MimeCode, byte[] Content);

/// <summary>
/// Rezultatul trimiterii prin port (02.14 decizia 3): cu Integrarile cererea doar intra in coada (UploadIndex null, RequestId dat), iar raspunsul vine prin
/// EFacturaTrimisa/Validata/Respinsa/EroareTransmitere; un port care incarca imediat intoarce indexul.
/// </summary>
public sealed record EInvoiceUploadResult(long? UploadIndex, Guid? RequestId = null);

/// <summary>
/// Portul de transmitere in SPV (V5 3.7), implementat de Integrari 02.14 pe firma: pornit cand firma are serviciul e-Factura si o conexiune ANAF activa.
/// Fara el (sau cu serviciul oprit), XML-ul se descarca, se incarca manual in SPV, iar indexul si raspunsul se inregistreaza pe factura. SubmitAsync se
/// apeleaza in tranzactia Vanzarilor si nu face apeluri HTTP (pune cererea in coada).
/// </summary>
public interface IEInvoiceGateway
{
    Task<bool> IsEnabledAsync(int companyId, CancellationToken ct);

    Task<EInvoiceUploadResult> SubmitAsync(EInvoiceDocumentDto document, string xml, short attempt, CancellationToken ct);
}

// Raspunsurile e-Factura ale Integrarilor (02.14, 5 si 6; decizia 4): pe documentul sursa si incercarea lui, idempotente pe RequestId.

/// <summary>Factura a fost incarcata in SPV (indexul de incarcare).</summary>
public sealed record EFacturaTrimisa(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long UploadIndex) : IntegrationEvent;

/// <summary>ANAF a validat factura: id-ul de descarcare si ZIP-ul raspunsului (factura si semnatura MF), atasament al cererii.</summary>
public sealed record EFacturaValidata(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long UploadIndex, long DownloadId,
    int SignedZipAttachmentId) : IntegrationEvent;

/// <summary>ANAF a respins factura (XML nepreluat la incarcare sau stareMesaj nok), cu mesajele si ZIP-ul cu erorile cand exista.</summary>
public sealed record EFacturaRespinsa(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long? UploadIndex,
    IReadOnlyList<string> Messages, int? ErrorZipAttachmentId) : IntegrationEvent;

/// <summary>Incarcarea nu a reusit (retea, 5xx, conexiune expirata): o data pe cerere, apoi la abandon (dupa MaxAttempts).</summary>
public sealed record EFacturaEroareTransmitere(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, string Error, int Attempts,
    bool Abandoned) : IntegrationEvent;

/// <summary>O factura cu problema e-Factura (respinsa, cu eroare de transmitere, intarziata sau aproape de termen).</summary>
public sealed record EInvoiceIssueDto(long InvoiceId, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, SalesEInvoiceStatus Status,
    DateOnly? Deadline, string? LastMessage);

/// <summary>Schimbarea starii e-Factura (V5 5.1). Consumatori: F3 (afisarea pe partida), Notificari, Raportare.</summary>
public sealed record FacturaEFacturaStare(long InvoiceId, string? Number, SalesEInvoiceStatus Status, long? UploadIndex, IReadOnlyList<string> Messages)
    : IntegrationEvent;
