namespace Erp.Sales.Contracts;

// Contractele V3.3 (02.03, V3 3.11, 5.1, 6): proforma (totala sau de avans) cu incasarile legate si incasarile asteptate din comenzi si proforme (F5).

public enum ProformaKind : byte
{
    Full = 1,
    Advance = 2,
}

/// <summary>Starile proformei (V3 3.11).</summary>
public enum ProformaStatus : byte
{
    Draft = 1,
    Issued = 3,
    Paid = 4,
    Cancelled = 9,
}

/// <summary>Proforma emisa si neincasata integral (V5 factura de avans, F3 incasarile).</summary>
public sealed record ProformaDto(long Id, string Number, DateOnly DocDate, DateOnly DueDate, ProformaKind Kind, int PartnerId, long? SalesOrderId,
    string CurrencyCode, decimal TotalAmount, decimal PaidAmount);

/// <summary>O incasare legata de proforma: documentul de trezorerie si linia lui, suma, automat (1) sau manual (2).</summary>
public sealed record ProformaPaymentDto(long Id, long ProformaId, string SourceModule, long SourceDocumentId, long SourceLineId, string? Number,
    DateOnly PaymentDate, decimal Amount, decimal AmountRon, byte MatchedBy, DateTime LinkedAt);

/// <summary>Proformele pentru V5 (factura de avans) si ecranul incasarilor din F3.</summary>
public interface IProformaQueries
{
    Task<IReadOnlyList<ProformaDto>> GetOpenAsync(int companyId, int partnerId, CancellationToken ct);

    Task<IReadOnlyList<ProformaPaymentDto>> GetPaymentsAsync(int companyId, long proformaId, CancellationToken ct);
}

/// <summary>Emiterea proformei (V3 5.1). SourceDocumentRef: comanda sau oferta sursa, daca exista. Consumatori: F5 (incasare asteptata), Notificari.</summary>
public sealed record ProformaEmisa(long ProformaId, string Number, int PartnerId, string? SourceDocumentRef, string CurrencyCode, decimal Total, DateOnly DueDate,
    ProformaKind Kind) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>
/// O incasare asteptata (V3 6): pe livrare pentru comenzi (data promisa sau ceruta + termenul de plata), la scadenta pentru proformele emise. IsAdvance:
/// proforma de avans; IsOnHold: comanda cu CreditHold (F5 o arata pe rand separat).
/// </summary>
public sealed record SalesBacklogRow(long DocumentId, SalesDocumentType DocumentType, string Number, int PartnerId, string CurrencyCode, decimal AmountWithVat,
    decimal AmountWithVatRon, DateOnly ExpectedReceiptDate, bool IsAdvance, bool IsOnHold);

/// <summary>Incasarile asteptate din comenzile confirmate si nefacturate si din proformele emise (F5, prognoza de trezorerie).</summary>
public interface ISalesBacklogForecast
{
    Task<IReadOnlyList<SalesBacklogRow>> GetOpenAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
