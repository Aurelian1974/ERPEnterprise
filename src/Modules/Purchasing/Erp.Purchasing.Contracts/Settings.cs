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
    public const string SupplierReturn = "Purchasing.SupplierReturn";
    public const string SupplierInvoice = "Purchasing.SupplierInvoice";
    public const string SupplierCreditNote = "Purchasing.SupplierCreditNote";
    public const string SupplierProforma = "Purchasing.SupplierProforma";
    public const string ImportCustomsDeclaration = "Purchasing.ImportCustomsDeclaration";
    public const string LandedCostAllocation = "Purchasing.LandedCostAllocation";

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
    int? DefaultReceiptWarehouseId, int? OrderPdfTemplateId, byte[] RowVersion);

/// <summary>Setarile firmei, pentru A2–A6 si Integrari; firma fara rand primeste valorile implicite (3.7).</summary>
public interface IPurchaseSettingsProvider
{
    Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct);
}
