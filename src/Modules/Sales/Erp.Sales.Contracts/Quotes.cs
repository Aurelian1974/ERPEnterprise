namespace Erp.Sales.Contracts;

/// <summary>Tipul ofertei (V3 3.1): standard sau cadru (acord de cantitate si pret pe o perioada, pana la 366 de zile, fara rezervare provizorie).</summary>
public enum QuoteKind : byte
{
    Standard = 1,
    Framework = 2,
}

/// <summary>Starile ofertei (V3 3.2).</summary>
public enum QuoteStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Closed = 4,
    Approved = 5,
    Sent = 6,
    Accepted = 7,
    Cancelled = 9,
    Lost = 10,
    Expired = 11,
}

/// <summary>Cum s-a incheiat o oferta (evenimentul OfertaInchisa).</summary>
public enum QuoteOutcome : byte
{
    Accepted = 1,
    Lost = 2,
    Expired = 3,
    Cancelled = 4,
}

/// <summary>
/// Trimiterea ofertei sau a unei revizii (V3 5.1). Consumatori: Raportare, CRM (OpportunityId, campul optional din 02.12).
/// </summary>
public sealed record OfertaTrimisa(long QuoteId, string Number, short Revision, int PartnerId, int? SalesAgentId, DateOnly ValidUntil, decimal NetAmountRon,
    decimal MaxNetAmountRon, long? OpportunityId) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>
/// Oferta acceptata, pierduta, expirata sau anulata (V3 5.1), cu motivul pierderii si concurentul. Consumatori: Raportare, CRM.
/// </summary>
public sealed record OfertaInchisa(long QuoteId, string? Number, QuoteOutcome Outcome, string? LostReasonCode, string? CompetitorName, decimal NetAmountRon,
    decimal MaxNetAmountRon, long? OpportunityId) : Erp.Core.Contracts.IntegrationEvent;
