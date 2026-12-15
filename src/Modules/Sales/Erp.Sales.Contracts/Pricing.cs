namespace Erp.Sales.Contracts;

// Contractele publice ale Vanzarilor, partea V2 (02.03, V2 6): listele de preturi, motorul de pret si evenimentul preturilor noi. V2.1 calculeaza
// pretul de lista (lantul de liste, praguri, linii temporare, rotunjire, TVA, UM, curs) si pretul scris manual; discounturile, marja si aprobarile
// exceptiilor completeaza acelasi rezultat in V2.2.

/// <summary>Felul listei (V2 3.1): 1 vanzare · 2 cu amanuntul (pretul de raft, cu TVA, in lei).</summary>
public enum PriceListKind : byte
{
    Sales = 1,
    Retail = 2,
}

/// <summary>Sensul rotunjirii (V2 3.2): 1 la cel mai apropiat (jumatatea in sus) · 2 in sus · 3 in jos.</summary>
public enum RoundingDirection : byte
{
    Nearest = 1,
    Up = 2,
    Down = 3,
}

/// <summary>Tinta liniei de lista (V2 regula 3): varianta (cea mai specifica) sau modelul; 2, grupa de valori a modelului, vine cu Nucleul.</summary>
public enum PriceTargetKind : byte
{
    Variant = 1,
    ValueGroup = 2,
    Item = 3,
}

/// <summary>Felul regulii de discount (V2 3.6): 1 automata (se aplica singura) · 2 optionala (o adauga utilizatorul, daca rolul lui e in lista regulii).</summary>
public enum DiscountKind : byte
{
    Automatic = 1,
    Optional = 2,
}

/// <summary>Starea regulii de discount: 1 ciorna · 2 activa · 3 suspendata · 4 expirata (dupa ValidTo).</summary>
public enum DiscountRuleStatus : byte
{
    Draft = 1,
    Active = 2,
    Suspended = 3,
    Expired = 4,
}

public enum DiscountLevel : byte
{
    Line = 1,
    Document = 2,
}

public enum DiscountCalc : byte
{
    Percent = 1,
    AmountPerUnit = 2,
    AmountPerDocument = 3,
    FreeGoods = 4,
}

public enum DiscountPresentation : byte
{
    IncludedInPrice = 1,
    ShownOnLine = 2,
    SeparateLine = 3,
}

public enum PriceExceptionKind : byte
{
    ManualDiscountCap = 1,
    TotalDiscountCap = 2,
    BelowMargin = 3,
    BelowCost = 4,
    MissingPrice = 5,
}

/// <summary>
/// Cererea de pret a unui document (V2 3.4 si 3.7). PriceListId e lista documentului (propusa de <see cref="IPriceEngine.ResolvePriceListAsync"/>).
/// DocumentPricesIncludeVat: documentul are preturi cu TVA (vanzarea cu amanuntul); documentele en-gros sunt fara TVA.
/// </summary>
public sealed record PriceRequest(int CompanyId, int PartnerId, int? DeliveryPointId, SalesDocumentType DocumentType, int TransactionTypeId, int PriceListId,
    DateOnly DocumentDate, string CurrencyCode, int? PaymentMethodId, int? SalesAgentId, int UserId, decimal? HeaderManualDiscountPct,
    IReadOnlyList<int> HeaderOptionalRuleIds, IReadOnlyList<PriceRequestLine> Lines, bool DocumentPricesIncludeVat = false)
{
    /// <summary>Doar discounturile pe linie: documentele care nu pastreaza inca discounturile pe document (regulile de nivel document nu se aplica).</summary>
    public bool LineDiscountsOnly { get; init; }
}

/// <summary>O linie de pret: UomId e UM-ul liniei (gol = UM de baza); RequestedDate conteaza cu setarea PriceDateBasis = 2.</summary>
public sealed record PriceRequestLine(int LineKey, int ItemVariantId, int? UomId, decimal Qty, int? WarehouseId, DateOnly? RequestedDate,
    decimal? ManualDiscountPct, decimal? OverrideUnitPrice, IReadOnlyList<int> OptionalRuleIds);

/// <summary>
/// De unde vine pretul de lista (V2 3.4, macheta v2-06): lista si linia gasita, nivelul tintei, adancimea in lant (0 lista documentului), ajustarea
/// cumulata, conversia de moneda cu cursul (lei pentru o unitate din moneda listei, impartit la cel al monedei documentului) si data pretului.
/// </summary>
public sealed record PriceSourceDto(int PriceListId, long PriceListLineId, PriceTargetKind Level, byte Depth, decimal CumulativeAdjustPct, bool IsConverted,
    decimal? ExchangeRate, DateOnly PriceDate, decimal BaseQty, decimal UomFactor, decimal? VatPercent);

public sealed record AppliedDiscountDto(int? DiscountRuleId, string Code, DiscountLevel Level, DiscountCalc Calc, decimal Pct, decimal AmountPerUnit,
    decimal Amount, short Sequence, bool IsPromotion, bool IsManual);

public sealed record PriceExceptionDto(int LineKey, PriceExceptionKind Kind, decimal Value, decimal Limit, byte RequiredLevel);

/// <summary>
/// Linia calculata: pretul de lista pe UM-ul liniei, in moneda documentului; pretul unitar final; valoarea neta dupa partea repartizata din discounturile
/// pe document (HeaderDiscountAmount); MinPrice al liniei gasite. Linia de bonus in marfa (V2 3.6.1) are cheia negativa, ParentLineKey = linia sursa,
/// Qty in UM de baza, ItemVariantId = articolul gratuit si pretul unitar 0. RequiredLevel 255 pe o exceptie = blocata (52113, 52114), nu se aproba.
/// </summary>
public sealed record PricedLineDto(int LineKey, int? ParentLineKey, decimal? ListPrice, PriceSourceDto? Source, IReadOnlyList<AppliedDiscountDto> Discounts,
    decimal? UnitPrice, decimal NetAmount, decimal? UnitCostRon, decimal? MarginPct, DiscountPresentation Presentation, bool IsPriceOverridden = false,
    decimal? MinPrice = null, decimal HeaderDiscountAmount = 0m, decimal? Qty = null, int? ItemVariantId = null);

public sealed record PricingResult(IReadOnlyList<PricedLineDto> Lines, IReadOnlyList<AppliedDiscountDto> HeaderDiscounts, decimal ListAmount,
    decimal DiscountAmount, decimal NetAmount, IReadOnlyList<PriceExceptionDto> Exceptions, byte RequiredApprovalLevel, IReadOnlyList<string> Hints);

/// <summary>Motorul de pret (V2 3.4–3.7), folosit de V3–V6 la ciorna, salvare si validare; de POS si e-commerce la sincronizare.</summary>
public interface IPriceEngine
{
    Task<PricingResult> PriceAsync(PriceRequest request, CancellationToken ct);

    /// <summary>
    /// Lista propusa pe document (regula 1): lista proprie a clientului in moneda documentului, lista din conditii, lista grupei, lista implicita a firmei
    /// in moneda documentului, apoi cea in lei. Fara lista: null. (Specificatia cerea tranzactia; moneda decide lista proprie, deci e parametrul.)
    /// </summary>
    Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct);
}

/// <summary>Datele unei liste pentru celelalte module (Stocuri: gestiunea cu amanuntul accepta doar o lista Retail a firmei).</summary>
public sealed record PriceListInfo(int Id, int CompanyId, string Code, string Name, PriceListKind Kind, string CurrencyCode, bool PricesIncludeVat, bool IsActive);

public sealed record PriceListExportRow(int ItemVariantId, string Sku, decimal MinQty, decimal Price, string CurrencyCode, bool PricesIncludeVat,
    DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Folosit de Stocuri (S1 intrarea in gestiunea cu amanuntul, S3 MP) si de POS.</summary>
public interface IPriceListQueries
{
    Task<PriceListInfo?> GetAsync(int companyId, int priceListId, CancellationToken ct);

    /// <summary>Pretul de lista pe UM de baza, in moneda listei, pentru prima unitate (lantul de liste inclus); fara pret: null.</summary>
    Task<decimal?> GetListPriceAsync(int companyId, int priceListId, int itemVariantId, DateOnly date, CancellationToken ct);

    /// <summary>Liniile proprii ale listei in vigoare la data, pe variante (liniile de pe model se desfac pe variantele active fara linie proprie).</summary>
    Task<IReadOnlyList<PriceListExportRow>> ExportAsync(int companyId, int priceListId, DateOnly date, CancellationToken ct);
}

/// <summary>Un pret nou dintr-o lista: tinta (varianta sau model), pragul, pretul si sfarsitul liniei temporare.</summary>
public sealed record PriceChangedItem(int? ItemVariantId, int? ItemId, decimal MinQty, decimal Price, DateOnly? ValidTo);

/// <summary>
/// Preturi noi intrate in vigoare pe o lista (V2 5.1): scrise direct sau dintr-o modificare aprobata, in loturi de cel mult 1.000.
/// Consumatori: POS, e-commerce, Stocuri (MP pentru listele cu amanuntul), CRM.
/// </summary>
public sealed record PreturiVanzareModificate(int PriceListId, PriceListKind Kind, DateOnly EffectiveFrom, IReadOnlyList<PriceChangedItem> Prices)
    : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Activarea, suspendarea, expirarea sau schimbarea unei reguli de discount (V2 5.1). Consumatori: POS (promotiile), e-commerce.</summary>
public sealed record RegulaDiscountModificata(int DiscountRuleId, string Code, DiscountRuleStatus Status, DateOnly ValidFrom, DateOnly? ValidTo)
    : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Aprobarea sau respingerea exceptiilor de pret ale unui document (V2 5.1). Consumator: raportarea (jurnalul de exceptii, V7).</summary>
public sealed record ExceptiePretAprobata(SalesDocumentType DocumentType, long DocumentId, string? Number, bool Approved, byte Level, int DecidedBy,
    IReadOnlyList<PriceExceptionDto> Exceptions) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Perioada acordului de rabat (V2 3.11): 1 luna · 2 trimestru · 3 an.</summary>
public enum RebatePeriodKind : byte
{
    Month = 1,
    Quarter = 2,
    Year = 3,
}

/// <summary>Baza rabatului: 1 valoarea neta facturata (dupa storno si retururi) · 2 cantitatea in UM de baza.</summary>
public enum RebateBasis : byte
{
    NetAmount = 1,
    Quantity = 2,
}

public enum RebateAgreementStatus : byte
{
    Draft = 1,
    Active = 2,
    Closed = 3,
}

/// <summary>Starea decontului de rabat (V6 3.5): 1 calculat · 2 aprobat · 3 nota emisa.</summary>
public enum RebateSettlementStatus : byte
{
    Calculated = 1,
    Approved = 2,
    Credited = 3,
}

/// <summary>Decontul de rabat calculat pentru o perioada incheiata (V6 5.1). Consumatori: notificari (seful de vanzari), F5.</summary>
public sealed record DecontRabatCalculat(long SettlementId, int AgreementId, int PartnerId, DateOnly PeriodFrom, DateOnly PeriodTo, decimal Amount)
    : Erp.Core.Contracts.IntegrationEvent;
