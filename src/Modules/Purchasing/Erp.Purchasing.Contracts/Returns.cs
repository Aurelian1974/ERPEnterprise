using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

/// <summary>Starea returului la furnizor (02.04, A4 3.5): 1 Ciornă · 3 Validat · 4 Stornat · 9 Anulat.</summary>
public enum SupplierReturnStatus : byte
{
    Draft = 1,
    Validated = 3,
    Reversed = 4,
    Cancelled = 9,
}

/// <summary>O linie a returului în eveniment: varianta, lotul, cantitatea în UM de bază, prețul cerut furnizorului și costul ieșirii.</summary>
public sealed record ReturnEventLine(long LineId, int ItemVariantId, string? LotCode, decimal QtyBase, decimal UnitPrice, decimal UnitCostRon, decimal NetAmountRon,
    decimal VatAmountRon, long? SourceReceiptLineId);

/// <summary>
/// ReturFurnizorValidat v1 (02.04, A4 5.1): returul validat. Consumatori: A5 (așteaptă factura de stornare FS-RT când ExpectCreditNote), A7, C2. Blocul contabil poartă
/// TVA-ul liniilor NIR încă nefacturate (408 = 4428) și, fără Stocuri licențiate, valoarea mărfii (408 = 371); restul notei îl trimite mișcarea RETURN_TO_SUPPLIER.
/// </summary>
public sealed record ReturFurnizorValidat(long ReturnId, string Number, int PartnerId, int WarehouseId, DateOnly ReturnDate, bool ExpectCreditNote,
    IReadOnlyList<ReturnEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// ReturFurnizorStornat v1 (02.04, A4 5.1; R216): returul validat, stornat întreg printr-un retur nou (ReversalReturnId), cu număr din seria RT; liniile sunt ale stornării,
/// cu cantități pozitive. Consumator: C2 (nota returului se inversează cu sumele ei); ieșirea din stoc o inversează mișcarea stornată.
/// </summary>
public sealed record ReturFurnizorStornat(long ReturnId, long ReversalReturnId, string ReversalNumber, int PartnerId, int WarehouseId, DateOnly ReversalDate,
    IReadOnlyList<ReturnEventLine> Lines) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Codurile de eroare ale returului (A4 7).</summary>
public static class PurchaseReturnErrorCodes
{
    public const string ReturnTrackingMismatch = "PURCH_RETURN_TRACKING_MISMATCH";
    public const string ReturnStockInsufficient = "PURCH_RETURN_STOCK_INSUFFICIENT";
    public const string ReturnReasonRequired = "PURCH_RETURN_REASON_REQUIRED";
    public const string ReturnHasCreditNote = "PURCH_RETURN_HAS_CREDIT_NOTE";
}
