namespace Erp.Sales.Contracts;

/// <summary>Starea facturii de vanzare (V5 3.1): 4 Incasata vine din alocarile F3, 8 Stornata din V6; ciorna se sterge (9 nefolosit).</summary>
public enum SalesInvoiceStatus : byte
{
    Draft = 1,
    Validated = 3,
    Paid = 4,
    Reversed = 8,
    Cancelled = 9,
}

/// <summary>Felul facturii (V5 3.1): standard (din avize, din comanda, fara sursa), avans, recurenta, consignatie, cu livrare.</summary>
public enum SalesInvoiceKind : byte
{
    Standard = 1,
    Advance = 2,
    Recurring = 3,
    Consignment = 4,
    WithDelivery = 5,
}

/// <summary>Sursa liniei de factura (V5 3.1): avizul (si avizul intern al facturii cu livrare), comanda, planul, raportul de consum, manuala, regularizarea avansului.</summary>
public enum SalesInvoiceLineSource : byte
{
    DeliveryNote = 1,
    Order = 2,
    BillingPlan = 3,
    ConsignmentReport = 4,
    Manual = 5,
    AdvanceSettlement = 6,

    /// <summary>Nota de credit (V6 3.3): linia de factura stornata sau diferenta de pret pe ea.</summary>
    CreditedInvoiceLine = 7,

    /// <summary>Nota de credit a unui retur: linia de retur.</summary>
    ReturnLine = 8,

    /// <summary>Nota de credit pe valoare: reducerea pe o factura sau pe o perioada.</summary>
    ValueCredit = 9,
}

/// <summary>Starea e-Factura a facturii (V5 3.7).</summary>
public enum SalesEInvoiceStatus : byte
{
    NotSent = 0,
    ToSend = 1,
    Sent = 2,
    Valid = 3,
    Rejected = 4,
    TransmissionError = 5,
    Late = 6,
}

/// <summary>Factura emisa, pentru celelalte module (V5 6): F3 (afisarea pe partida), CRM, portalul B2B.</summary>
public sealed record SalesInvoiceSummaryDto(long Id, int CompanyId, string? Number, DateOnly DocDate, SalesInvoiceKind Kind, int PartnerId, string CurrencyCode,
    decimal TotalAmount, decimal AmountDue, decimal TotalAmountRon, DateOnly DueDate, SalesInvoiceStatus Status, SalesEInvoiceStatus EInvoiceStatus);

/// <summary>
/// Restul unui avans facturat pe o cota de TVA (V5 3.3): baza si TVA-ul facturate pe cota, cat s-a regularizat pe facturile validate si ce a ramas; comanda
/// avansului, daca exista.
/// </summary>
public sealed record AdvanceBalanceDto(long AdvanceInvoiceId, string Number, DateOnly DocDate, long? SalesOrderId, string? SalesOrderNumber, string CurrencyCode,
    string VatCategoryCode, decimal VatPercent, decimal Base, decimal Vat, decimal SettledBase, decimal OpenBase);

/// <summary>Citirea facturilor de vanzare de catre alte module (V5 6); problemele e-Factura vin cu V5.3.</summary>
public interface ISalesInvoiceQueries
{
    Task<SalesInvoiceSummaryDto?> GetAsync(long invoiceId, CancellationToken ct);

    /// <summary>Avansurile facturate si neregularizate ale clientului, pe cote (V5 3.3).</summary>
    Task<IReadOnlyList<AdvanceBalanceDto>> GetOpenAdvancesAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>Facturile cu probleme e-Factura: respinse, cu eroare, intarziate sau cu termenul in urmatoarea zi lucratoare (V5 3.7).</summary>
    Task<IReadOnlyList<EInvoiceIssueDto>> GetEInvoiceIssuesAsync(int companyId, DateOnly today, CancellationToken ct);
}

/// <summary>
/// Factura a plecat pe email catre client (V5 5.1, V5.6): adresa si ora trimiterii (emailul iese din outbox dupa commit). Consumatori: CRM (istoricul
/// clientului), Raportare.
/// </summary>
public sealed record FacturaTrimisaEmail(long InvoiceId, string Number, int PartnerId, string Recipient, DateTime SentAt) : Erp.Core.Contracts.IntegrationEvent;
