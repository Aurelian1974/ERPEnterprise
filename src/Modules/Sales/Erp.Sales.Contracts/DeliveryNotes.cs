using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Sales.Contracts;

/// <summary>Starea avizului (02.03, V4 3.2): Plecat si Livrat sunt optionale (V4.2); Inchis = facturat integral (V5); Stornat = stornat integral.</summary>
public enum DeliveryNoteStatus : byte
{
    Draft = 1,
    Validated = 3,
    Closed = 4,
    Dispatched = 6,
    Delivered = 7,
    Reversed = 8,
    Cancelled = 9,
}

/// <summary>O linie livrata (sau stornata): linia avizului, linia comenzii, cantitatea de baza, valorile in lei si costul iesirii (S3).</summary>
public sealed record DeliveryEventLine(long LineId, long? SalesOrderLineId, int ItemVariantId, decimal QtyBase, decimal NetAmountRon, decimal VatAmountRon,
    decimal CostAmountRon);

/// <summary>
/// Avizul validat (02.03, V4 3.3 pasul 8, 5.1), cu blocul de contare „418 = 707 + 4428” (C2; descarcarea de gestiune o conteaza miscarea de stoc).
/// Consumatori: C2 (contarea), V5 (de facturat), V3 (comanda), Raportare.
/// </summary>
public sealed record LivrareEfectuata(long DeliveryNoteId, string Number, int PartnerId, int WarehouseId, DateOnly DocDate, bool IsInvoiceDelivery,
    bool IsConsignment, IReadOnlyList<DeliveryEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Stornarea avizului nefacturat (AV-STO, V4 3.8, 5.1), cu blocul de contare invers („707 + 4428 = 418”). Consumatori: C2, V3, Raportare.</summary>
public sealed record AvizStornat(long DeliveryNoteId, long ReversalId, string ReversalNumber, int PartnerId, DateOnly DocDate, int? ReasonId, bool FullyReversed,
    IReadOnlyList<DeliveryEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
