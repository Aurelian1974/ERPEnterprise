namespace Erp.Purchasing.Contracts;

// Contractele publice ale Achizitiilor, partea A1 (02.04, A1 6). Cresc pe masura pasilor: setarile in A1.1, catalogul si preturile in A1.2–A1.3.

/// <summary>
/// Tipurile de documente ale achizitiilor (A1 3.1), cu codurile din core.DocumentType, core.TransactionType si core.DocumentLink:
/// „Purchasing.” + numele din enumerare. Numarul din enumerare e cel din specificatie.
/// </summary>
public enum PurchaseDocumentType : byte
{
    PurchaseRequest = 1,
    PurchaseNeed = 2,
    RequestForQuotation = 3,
    SupplierQuotation = 4,
    PurchaseOrder = 5,
    SupplierDeliveryNote = 6,
    GoodsReceipt = 7,
    SupplierReturn = 8,
    SupplierInvoice = 9,
    SupplierCreditNote = 10,
    SupplierProforma = 11,
    ImportCustomsDeclaration = 12,
    LandedCostAllocation = 13,
    ReceiptReport = 14,
    SupplierEvaluation = 15,
}

/// <summary>Codurile tipurilor de documente, ca in core.DocumentType (comparate exact, SQL-21).</summary>
public static class PurchaseDocumentTypes
{
    public const string Module = "purch";

    public const string PurchaseRequest = "Purchasing.PurchaseRequest";
    public const string PurchaseNeed = "Purchasing.PurchaseNeed";
    public const string RequestForQuotation = "Purchasing.RequestForQuotation";
    public const string SupplierQuotation = "Purchasing.SupplierQuotation";
    public const string PurchaseOrder = "Purchasing.PurchaseOrder";
    public const string SupplierDeliveryNote = "Purchasing.SupplierDeliveryNote";
    public const string GoodsReceipt = "Purchasing.GoodsReceipt";
    public const string ReceiptReport = "Purchasing.ReceiptReport";
    public const string SupplierReturn = "Purchasing.SupplierReturn";
    public const string SupplierInvoice = "Purchasing.SupplierInvoice";
    public const string SupplierCreditNote = "Purchasing.SupplierCreditNote";
    public const string SupplierProforma = "Purchasing.SupplierProforma";
    public const string ImportCustomsDeclaration = "Purchasing.ImportCustomsDeclaration";
    public const string LandedCostAllocation = "Purchasing.LandedCostAllocation";
    public const string SupplierEvaluation = "Purchasing.SupplierEvaluation";

    public static string CodeOf(PurchaseDocumentType type) => "Purchasing." + type;
}

/// <summary>Grupurile de consum ale achizitiilor (A1 3.3).</summary>
public static class PurchaseConsumptionGroups
{
    public const string Need = "NEED";
    public const string Rfq = "RFQ";
    public const string Quote = "QUOTE";
    public const string Order = "ORDER";
    public const string Deliver = "DELIVER";
    public const string Receive = "RECEIVE";
    public const string Invoice = "INVOICE";
    public const string Return = "RETURN";
    public const string Credit = "CREDIT";
    public const string Customs = "CUSTOMS";
    public const string Landed = "LANDED";

    /// <summary>Linia de mijloc fix și cea de investiție în curs, preluate în registrul Mijloacelor fixe (FixedAssetConsumptionGroups, 02.15 M2).</summary>
    public const string AssetIn = "ASSET_IN";
    public const string CipIn = "CIP_IN";
}

/// <summary>Comanda cerută pentru facturile cu articole stocabile: 0 nu · 1 avertizare · 2 blocare.</summary>
public enum RequiresOrderPolicy : byte
{
    No = 0,
    Warn = 1,
    Block = 2,
}

/// <summary>
/// Setarile de achizitii ale firmei (A1 3.7). Sumele si procentele sunt decimal; RowVersion pentru editarea concurenta (SQL-11).
/// DefaultReceiptWarehouseId e verificat de recepție (A4), nu de schema (gestiunile sunt ale Stocurilor).
/// </summary>
public sealed record PurchaseSettingsDto(bool AllowInvoiceWithReceipt, decimal ReceiptTolerancePct, decimal UnderDeliveryAutoClosePct,
    RequiresOrderPolicy RequiresOrder, decimal? RequiresOrderAboveAmount, bool BlindReceipt, byte ReceiptDateRule, decimal PriceVarianceTolerancePct,
    decimal PriceVarianceToleranceAmount, decimal QtyVarianceTolerancePct, bool EInvoiceAutoMatch, bool EInvoiceAutoLearn, bool EInvoiceAutoDraft,
    int? DefaultReceiptWarehouseId, int? OrderPdfTemplateId, byte[] RowVersion, bool OrderConfirmationRequired = false, byte OrderConfirmationReminderDays = 2,
    byte OverdueReminderDays = 1, decimal OrderReapprovalTolerancePct = 0m, byte OrderSendMode = 1, bool ReceiveServicesOnReceipt = false,
    decimal InvoiceApprovalWithoutOrderAboveRon = 5000m, bool PaymentBlockOnDifferences = true, byte DomesticEInvoiceRequired = 1, decimal VatRoundingToleranceRon = 1m,
    bool GoodsInTransitReclass = true, byte InboxAssignment = 1, byte RegistrationDeadlineDays = 5, byte ImportCostRate = 1, byte IntraEuCostRate = 1, bool WaitForCostsOnImportReceipt = false,
    bool ViesCheckOnInvoice = true, int? DefaultCustomsBrokerId = null, decimal LandedCostAutoValidateBelowRon = 500m, short NeedReviewDays = 7,
    decimal RfqRequiredAboveRon = 20000m, decimal MinQuotesAboveRon = 20000m, byte MinQuotesCount = 3, byte RfqResponseDays = 5, byte QuoteComparisonBasis = 1,
    byte QuoteWeightPrice = 70, byte QuoteWeightLeadTime = 15, byte QuoteWeightPaymentTerm = 10, byte QuoteWeightRating = 5, short ApprovalReminderHours = 24,
    int? FreightItemVariantId = null, string? FreightItemLabel = null);

/// <summary>Setarile firmei, pentru A2–A6 si Integrari; firma fara rand primeste valorile implicite (3.7).</summary>
public interface IPurchaseSettingsProvider
{
    Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct);
}

/// <summary>Cat de sigura e o potrivire: doar „sigura” se aplica automat (A1 4.3).</summary>
public enum MatchConfidence : byte
{
    None = 0,
    Probable = 1,
    Certain = 2,
}

/// <summary>
/// Pasul din 4.3 care a gasit potrivirea (OpenOrderLine vine cu comenzile, A3); numarul se pastreaza pe linie. Pana la 7 e numarul din specificatie; CatalogNamePartial e pasul 6b,
/// OtherSupplierName pasul 8, SupplierDefaultItem pasul 9.
/// </summary>
public enum MatchStep : byte
{
    BuyerCode = 1,
    Gtin = 2,
    SupplierCodeAndUom = 3,
    SupplierCode = 4,
    NameRule = 5,
    CatalogName = 6,
    OpenOrderLine = 7,
    CatalogNamePartial = 8,
    OtherSupplierName = 9,
    SupplierDefaultItem = 10,
}

/// <summary>Conditiile comerciale ale furnizorului in firma (A1 3.4), in forma citita de celelalte parti si module.</summary>
public sealed record SupplierTermsDto(int CompanyId, int PartnerId, string CurrencyCode, short PaymentTermDays, int? PaymentMethodId,
    short LeadTimeDays, decimal? MinOrderAmount, string? Incoterm, int? DefaultWarehouseId, int? BuyerUserId,
    RequiresOrderPolicy? RequiresOrder, decimal? ReceiptTolerancePct, bool IsBlocked);

/// <summary>Un rand din catalogul furnizorului (A1 3.5).</summary>
public sealed record SupplierItemDto(int Id, int? CompanyId, int PartnerId, int ItemVariantId, string? SupplierCode, string? SupplierName,
    string? Gtin, int PurchaseUomId, decimal? MinOrderQty, decimal? OrderMultiple, short? LeadTimeDays, bool IsPreferred, decimal? LastPrice,
    string? LastPriceCurrency, DateOnly? LastPurchaseDate);

/// <summary>O linie primita (e-Factura, import): codurile si denumirea ca la furnizor, UM-ul ca cod UN/ECE sau text.</summary>
public sealed record IncomingLine(string? SellerCode, string? BuyerCode, string? Gtin, string Name, string? UomCode, decimal Qty, decimal? UnitPrice,
    string? OrderReference);

/// <summary>Rezultatul potrivirii unei linii: varianta, UM-ul, increderea si pasul care a gasit-o (afisat langa linie).</summary>
public sealed record MatchResult(int? ItemVariantId, int? UomId, MatchConfidence Confidence, MatchStep? Step, int? SupplierItemId,
    int? SuggestedCostCenterId, int? SuggestedProjectId);

/// <summary>Catalogul furnizorului, citit de Achizitii (A2–A6), Integrari (pre-potrivire la descarcare) si MRP.</summary>
public interface ISupplierCatalog
{
    /// <summary>Conditiile furnizorului; fara rand, valorile implicite ale firmei (fara a scrie).</summary>
    Task<SupplierTermsDto> GetTermsAsync(int companyId, int partnerId, CancellationToken ct);

    Task<IReadOnlyList<SupplierItemDto>> ListForVariantAsync(int companyId, int itemVariantId, CancellationToken ct);

    /// <summary>Potrivirea in cascada din A1 4.3; rezultatele sunt in ordinea liniilor.</summary>
    Task<IReadOnlyList<MatchResult>> MatchAsync(int companyId, int partnerId, IReadOnlyList<IncomingLine> lines, CancellationToken ct);

    /// <summary>
    /// Tine minte potrivirea aleasa de om pentru linii, ca data viitoare sa fie sigura: randul de catalog invatat (Source = 3), dupa cod sau denumire, ori regula pe denumire.
    /// Unitatile liniilor se iau de pe randul care ducea la alt articol sau UM; randul invatat ramas fara unitati se dezactiveaza, cel scris de om sau importat ramane
    /// (53001 la acelasi cod si UM).
    /// </summary>
    Task RememberAsync(int companyId, int partnerId, IReadOnlyList<IncomingLine> lines, MatchMemory memory, CancellationToken ct);
}

/// <summary>Ce se tine minte la o potrivire facuta de om; Pattern gol = dupa codul sau denumirea liniei, altfel regula cu acest tipar, cu centrul de cost si proiectul ei.</summary>
public sealed record MatchMemory(int ItemVariantId, int UomId, string? Pattern = null, int? CostCenterId = null, int? ProjectId = null);

/// <summary>
/// Salvarea, importul sau invatarea unui rand de catalog (A1 5.1). CompanyId din anvelopa e firma care a facut modificarea.
/// Consumatori: MRP (furnizorul preferat si termenul de livrare), Raportare.
/// </summary>
public sealed record CatalogFurnizorModificat(int PartnerId, int ItemVariantId, string? SupplierCode, int PurchaseUomId, bool IsPreferred, bool IsActive)
    : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Blocarea sau deblocarea furnizorului in firma (A1 5.1). Consumatori: Finante (avertizare la plati), MRP, Raportare.</summary>
public sealed record FurnizorBlocat(int PartnerId, bool IsBlocked, string? BlockReason) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>
/// Pretul propus pe o linie de comanda (A1 3.6). Source: 1 contract-cadru (A3, inca neimplementat), 2 lista de preturi, 3 ultimul pret de achizitie
/// (cu data lui in PriceDate). IsConverted: pretul a fost convertit in alta moneda sau in alta UM decat cea din sursa; DiscountPct se afiseaza separat.
/// </summary>
public sealed record ProposedPrice(decimal UnitPrice, string CurrencyCode, decimal DiscountPct, byte Source, int? PriceListId, bool IsConverted, DateOnly? PriceDate);

/// <summary>Propunerea de pret pentru liniile unei comenzi, citita de Achizitii (A3) si de MRP.</summary>
public interface ISupplierPriceProvider
{
    /// <summary>
    /// Rezultatul e indexat dupa pozitia liniei in <paramref name="lines"/> (aceeasi varianta poate aparea de mai multe ori, cu cantitati diferite);
    /// null = linie fara pret, de completat de om. Pretul e fara TVA, in moneda ceruta, la cursul zilei <paramref name="date"/>.
    /// </summary>
    Task<IReadOnlyDictionary<int, ProposedPrice?>> ProposeAsync(int companyId, int partnerId, DateOnly date, string currencyCode,
        IReadOnlyList<(int ItemVariantId, int UomId, decimal Qty)> lines, CancellationToken ct);
}

/// <summary>
/// Activarea, inlocuirea sau inchiderea unei liste de preturi (A1 5.1). CompanyId din anvelopa e firma listei. Consumatori: MRP (costul planificat),
/// Raportare.
/// </summary>
public sealed record PreturiFurnizorModificate(int PartnerId, int PriceListId, DateOnly ValidFrom, DateOnly? ValidTo, string CurrencyCode, int LineCount)
    : Erp.Core.Contracts.IntegrationEvent;
