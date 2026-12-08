using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Sales.Contracts;

/// <summary>Starea avizului (02.03, V4 3.2): Plecat si Livrat sunt optionale (V4.2); Inchis = facturat integral (V5); Stornat = stornat integral.</summary>
public enum SalesDeliveryNoteStatus : byte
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

/// <summary>Starea dispozitiei de livrare (02.03, V4 3.1).</summary>
public enum DeliveryOrderStatus : byte
{
    Draft = 1,
    Released = 3,
    Closed = 4,
    Picking = 5,
    Picked = 6,
    Cancelled = 9,
}

/// <summary>Un lot propus la lansare pe o linie a dispozitiei.</summary>
public sealed record DeliveryOrderEventPick(long LineId, long SalesOrderLineId, int ItemVariantId, int? LotId, decimal QtyBase);

/// <summary>Lansarea dispozitiei (V4 5.1), cu loturile propuse. Consumatori: WMS (viitor), Notificari.</summary>
public sealed record DispozitieLivrareLansata(long DeliveryOrderId, string Number, int WarehouseId, DateOnly PlannedDate,
    IReadOnlyList<DeliveryOrderEventPick> Picks) : IntegrationEvent;

/// <summary>O diferenta la primire: linia avizului, cantitatea livrata si cea primita, motivul.</summary>
public sealed record DeliveryReceiptDifference(long LineId, decimal QtyBase, decimal ReceivedQtyBase, int? ReasonId);

/// <summary>Confirmarea livrarii (V4 3.8, 5.1). Consumatori: V5 (cu PodRequiredForInvoice), CRM.</summary>
public sealed record LivrareConfirmata(long DeliveryNoteId, string Number, int PartnerId, DateTime DeliveredAt, IReadOnlyList<DeliveryReceiptDifference> Differences)
    : IntegrationEvent;

/// <summary>Plecarea planului de livrare (V4 3.4, 5.1). Consumatori: TMS (viitor), Notificari.</summary>
public sealed record PlanLivrarePlecat(long DeliveryPlanId, string Number, string? VehicleNo, IReadOnlyList<long> DeliveryNoteIds) : IntegrationEvent;

// ---------- e-Transport (V4 3.7, 6): portul implementat de Integrari 02.14; folosit si de Stocuri S2 si Achizitii A4 ----------

public sealed record ETransportPartyDto(string? TaxId, string Name, string CountryCode);

/// <summary>
/// Locul de incarcare sau descarcare: in Romania adresa (judetul cu indicativul Nucleului); in afara ei, punctul de trecere a frontierei (codPtf) sau biroul
/// vamal (codBirouVamal) din nomenclatoarele ANAF e-Transport.
/// </summary>
public sealed record ETransportPlaceDto(string CountryCode, string? CountyCode, string? City, string? Street, string? BorderPointCode = null,
    string? CustomsOfficeCode = null);

public sealed record ETransportLineDto(string CnCode, string Name, decimal Qty, string UneceUomCode, decimal NetWeightKg, decimal GrossWeightKg, decimal ValueRon);

public sealed record ETransportDeclarationDto(int CompanyId, string SourceModule, string SourceDocumentType, long SourceDocumentId, string OperationTypeCode,
    string PurposeCode, ETransportPartyDto Partner, ETransportPlaceDto? Loading, ETransportPlaceDto? Unloading, string? VehicleNo, string? TrailerNo,
    ETransportPartyDto? Carrier, DateOnly TransportDate, IReadOnlyList<ETransportLineDto> Lines, string? DocumentNumber = null, DateOnly? DocumentDate = null);

public sealed record ETransportCorrectionDto(string? VehicleNo, string? TrailerNo, DateOnly? TransportDate);

/// <summary>
/// Trimiterea declaratiilor e-Transport la ANAF (Integrari 02.14, 4.7). Raspunsul vine asincron prin <see cref="ETransportRaspuns"/>, cu identificatorul
/// cererii. IsEnabledAsync = false: integrarea nu e instalata sau firma nu are serviciul e-Transport pornit; declaratia ramane „Necesara” si UIT-ul se cere
/// manual. Corectia, stergerea, confirmarea si schimbarea vehiculului privesc un UIT obtinut prin integrare.
/// </summary>
public interface IETransportGateway
{
    Task<bool> IsEnabledAsync(int companyId, CancellationToken ct);

    Task<Guid> SubmitAsync(ETransportDeclarationDto declaration, CancellationToken ct);

    Task<Guid> CorrectAsync(string uit, ETransportCorrectionDto correction, CancellationToken ct);

    Task<Guid> CancelAsync(string uit, string reason, CancellationToken ct);

    Task<Guid> ConfirmArrivalAsync(string uit, DateTime arrivedAt, CancellationToken ct);

    /// <summary>Schimbarea vehiculului pe drum (modifVehicul), cu momentul schimbarii.</summary>
    Task<Guid> ChangeVehicleAsync(string uit, string vehicleNo, string? trailerNo, DateTime changedAt, CancellationToken ct);
}

/// <summary>Poarta implicita, fara integrare: nu trimite nimic (IsEnabledAsync = false).</summary>
public sealed class NotConfiguredETransportGateway : IETransportGateway
{
    public Task<bool> IsEnabledAsync(int companyId, CancellationToken ct) => Task.FromResult(false);

    public Task<Guid> SubmitAsync(ETransportDeclarationDto declaration, CancellationToken ct) => throw NotConfigured();

    public Task<Guid> CorrectAsync(string uit, ETransportCorrectionDto correction, CancellationToken ct) => throw NotConfigured();

    public Task<Guid> CancelAsync(string uit, string reason, CancellationToken ct) => throw NotConfigured();

    public Task<Guid> ConfirmArrivalAsync(string uit, DateTime arrivedAt, CancellationToken ct) => throw NotConfigured();

    public Task<Guid> ChangeVehicleAsync(string uit, string vehicleNo, string? trailerNo, DateTime changedAt, CancellationToken ct) => throw NotConfigured();

    private static ErpException NotConfigured() =>
        new(ErpErrorKind.Conflict, "SALES_ETRANSPORT_NOT_CONFIGURED", "Integrarea e-Transport nu este configurată; cereți codul UIT din SPV și introduceți-l pe aviz.");
}

/// <summary>Raspunsul ANAF la o declaratie e-Transport (Integrari 02.14, V4 5.2): codul UIT si valabilitatea sau erorile.</summary>
public sealed record ETransportRaspuns(Guid RequestId, string? Uit, DateOnly? UitValidUntil, string? Errors) : IntegrationEvent;

// ---------- Avizele nefacturate (V4 3.9, 6): citite de V5 si V7 ----------

/// <summary>Un aviz cu rest de facturat: vechimea, valorile ramase in lei, termenul legal si alerta (0 nu · 1 peste zilele de alerta · 2 rosie, luna trecuta).</summary>
public sealed record UninvoicedDeliveryDto(long DeliveryNoteId, string Number, DateOnly DocDate, int PartnerId, string PartnerName, byte Status,
    DateTime? DeliveredAt, int AgeDays, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, DateOnly LegalDeadline, byte AlertKind);

public interface IDeliveryNoteQueries
{
    Task<IReadOnlyList<UninvoicedDeliveryDto>> GetUninvoicedAsync(int companyId, int? partnerId, DateOnly upToDate, CancellationToken ct);
}
