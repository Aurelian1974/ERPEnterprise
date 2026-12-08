using Erp.Core.Contracts;

namespace Erp.Purchasing.Contracts;

// Cererile de oferta, ofertele furnizorilor si atribuirea (02.04 A2 3.4, 3.5, 5.1, 7).

/// <summary>Un rand al atribuirii (3.5.1): furnizorul, varianta, cantitatea, pretul comparabil ales si cel mai bun, la momentul deciziei.</summary>
public sealed record OfertaAtribuitaLine(long RfqLineId, int PartnerId, int? ItemVariantId, decimal AwardedQty, decimal ComparablePriceRon, decimal BestComparablePriceRon,
    bool IsBest);

/// <summary>
/// Atribuirea unei cereri de oferta a fost salvata (A2 5.1). SavingsVsIncumbentRon e diferenta fata de oferta furnizorului actual (furnizorul preferat al
/// variantelor) pentru aceleasi cantitati, cand acesta a ofertat toate liniile atribuite. Consumatori: Raportare (economii, A7).
/// </summary>
public sealed record OfertaAtribuita(long RfqId, string Number, decimal AwardedValueRon, decimal? SavingsVsIncumbentRon, IReadOnlyList<OfertaAtribuitaLine> Lines)
    : IntegrationEvent;

public static class QuotationErrorCodes
{
    public const string RfqNoSuppliers = "PURCH_RFQ_NO_SUPPLIERS";
    public const string SupplierNotInvited = "PURCH_RFQ_SUPPLIER_NOT_INVITED";
    public const string Duplicate = "PURCH_QUOTATION_DUPLICATE";
    public const string Expired = "PURCH_QUOTATION_EXPIRED";
    public const string ReasonRequired = "PURCH_AWARD_REASON_REQUIRED";
    public const string QtyExceeded = "PURCH_AWARD_QTY_EXCEEDED";
    public const string LineUncoded = "PURCH_AWARD_LINE_UNCODED";
    public const string DueDateInvalid = "PURCH_RFQ_DUE_DATE_INVALID";
    public const string AwardLocked = "PURCH_AWARD_LOCKED";
    public const string ResponseFileInvalid = "PURCH_RFQ_RESPONSE_INVALID";

    /// <summary>Oferta nu e acceptată sau nu are linii acceptate și codificate (lista de prețuri din ofertă).</summary>
    public const string NotAccepted = "PURCH_QUOTATION_NOT_ACCEPTED";
}
