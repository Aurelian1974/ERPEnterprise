using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

// Importul si costurile de achizitie (02.04 A6 6): componentele costului, DVI-ul, repartizarea costurilor sosite dupa receptie si citirea lor de catre Stocuri (S7).

/// <summary>Componenta costului pe linia NIR-ului (A6 3.2).</summary>
public enum LandedCostComponent : byte
{
    GoodsValue = 1,
    CustomsDuty = 2,
    Excise = 3,
    FreightExternal = 4,
    FreightDomestic = 5,
    CustomsBrokerage = 6,
    Insurance = 7,
    Handling = 8,
    Other = 9,
}

/// <summary>Modul de plata a TVA-ului de import (A6 decizia 2): platit in vama sau cu certificat de amanare (autolichidare).</summary>
public enum ImportVatPaymentMode : byte
{
    PaidAtCustoms = 1,
    DeferralCertificate = 2,
}

public enum ImportShipmentStatus : byte
{
    Ordered = 1,
    Shipped = 2,
    InCustoms = 3,
    Arrived = 4,
    Received = 5,
    CostsComplete = 6,
}

public sealed record ReceiptLineCostDto(long ReceiptLineId, LandedCostComponent Component, string SourceType, long SourceLineId, decimal AmountRon);

/// <summary>Valoarea facturata si cea statistica a unei linii de NIR de la un furnizor din UE (Intrastat, S7 3.7).</summary>
public sealed record IntrastatPurchaseValueDto(long ReceiptLineId, decimal InvoicedValueRon, decimal StatisticalValueRon, string? Incoterm, string? TransportModeCode,
    string? TransactionNatureCode, string? OriginCountryCode);

/// <summary>Citit de Stocuri S7 (Intrastat) si de Raportare (marja pe import), A6 6.</summary>
public interface IImportCostReader
{
    Task<IReadOnlyList<ReceiptLineCostDto>> GetReceiptLineCostsAsync(int companyId, long receiptId, CancellationToken ct);

    Task<IReadOnlyList<IntrastatPurchaseValueDto>> GetIntrastatValuesAsync(int companyId, DateOnly month, CancellationToken ct);
}

/// <summary>O linie validata a DVI-ului in eveniment (A6 5.1).</summary>
public sealed record CustomsEventLine(string NcCode, string? OriginCountryCode, decimal CustomsValueRon, decimal DutyRon, decimal AdditionalDutyRon, decimal ExciseRon,
    decimal VatBaseRon, decimal VatRon);

/// <summary>
/// DVI-ul a fost validat (A6 5.1). Blocul Accounting: taxele vamale „408 = 446” (componenta CustomsDuty) si TVA-ul de import „4426 = 446” (platit in vama,
/// CustomsVat) sau „4426 = 4427” (certificat de amanare, CustomsVatDeferred), iar InvoiceVatLines are randurile jurnalului de TVA (R211). Importul scutit, fara
/// nicio taxa, are numai randurile de jurnal. Consumatori: C2, C4, Raportare.
/// </summary>
public sealed record DVIValidat(long DeclarationId, string Number, string Mrn, DateOnly DeclarationDate, ImportVatPaymentMode VatPaymentMode, IReadOnlyList<CustomsEventLine> Lines)
    : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>DVI-ul a fost stornat (A6 5.1): blocul Accounting cu semn opus.</summary>
public sealed record DVIStornat(long DeclarationId, string Number, string Mrn) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Un CA-NIR a fost validat (A6 5.1): factura sursa, NIR-urile tinta si sumele.</summary>
public sealed record CostAchizitieRepartizat(long LandedCostId, long SourceInvoiceId, LandedCostComponent Component, decimal AmountRon,
    IReadOnlyList<LandedCostEventTarget> Targets) : IntegrationEvent;

public sealed record LandedCostEventTarget(long ReceiptId, long ReceiptLineId, decimal AmountRon);

/// <summary>Codurile API ale partii A6 (A6 7).</summary>
public static class ImportErrorCodes
{
    public const string MrnDuplicate = "PURCH_CUSTOMS_MRN_DUPLICATE";
    public const string MrnInvalid = "PURCH_CUSTOMS_MRN_INVALID";
    public const string LineAlreadyDeclared = "PURCH_CUSTOMS_LINE_ALREADY_DECLARED";
    public const string CustomsNotValidated = "PURCH_CUSTOMS_NOT_VALIDATED";
    public const string LandedCostConsumed = "PURCH_LANDED_COST_ALREADY_CONSUMED";
    public const string LandedCostSumMismatch = "PURCH_LANDED_COST_SUM_MISMATCH";
    public const string LandedCostNoBasis = "PURCH_LANDED_COST_NO_BASIS";
    public const string LandedCostTargetInvalid = "PURCH_LANDED_COST_TARGET_INVALID";
    public const string ImportCostsPending = "PURCH_IMPORT_COSTS_PENDING";
    public const string CustomsReversalHasReceipt = "PURCH_CUSTOMS_REVERSAL_HAS_RECEIPT";
    public const string CustomsValueMismatch = "PURCH_CUSTOMS_VALUE_MISMATCH";
    public const string CustomsCnInvalid = "PURCH_CUSTOMS_CN_INVALID";
    public const string ItemCnMissing = "PURCH_ITEM_CN_MISSING";
    public const string ProofOfOriginMissing = "PURCH_CUSTOMS_PROOF_OF_ORIGIN_MISSING";
    public const string CountryMissing = "PURCH_CUSTOMS_COUNTRY_MISSING";
    public const string CustomsVatRateInvalid = "PURCH_CUSTOMS_VAT_RATE_INVALID";
    public const string LineKindInvalid = "PURCH_INVOICE_LINE_KIND_INVALID";
}
