namespace Erp.Sales.Contracts;

// Contractele publice ale Vanzarilor, partea V1 (02.03, V1 6). Cresc pe masura pasilor: setarile si nomenclatoarele in V1.1,
// conditiile clientului, catalogul si agentii in V1.2, creditul in V1.3.

/// <summary>Tipurile de documente ale vanzarilor (V1 3.1); numarul din enumerare e cel din specificatie.</summary>
public enum SalesDocumentType : byte
{
    SalesQuote = 1,
    SalesOrder = 2,
    SalesProforma = 3,
    DeliveryOrder = 4,
    SalesDeliveryNote = 5,
    SalesInvoice = 6,
    SalesCreditNote = 7,
    CustomerReturn = 8,
    BillingPlan = 9,
}

/// <summary>
/// Codurile tipurilor de documente, ca in core.DocumentType, core.TransactionType si core.DocumentLink (comparate exact, SQL-21). Sunt codurile scurte
/// „Sales.*” folosite deja de Nucleu si de Finante (FacturaEmisa.DocumentType = „Sales.Invoice”), decizia 1 din planul modulului.
/// </summary>
public static class SalesDocumentTypes
{
    public const string Module = "sales";

    /// <summary>
    /// Modulul sursa al rezervarilor provizorii ale ofertelor in S5: rezervarea e cheiata pe (modul, linie), iar liniile ofertei si ale comenzii au
    /// numerotari separate.
    /// </summary>
    public const string QuoteReservationModule = "sales-quote";

    public const string Quote = "Sales.Quote";
    public const string Order = "Sales.Order";
    public const string Proforma = "Sales.Proforma";
    public const string DeliveryOrder = "Sales.DeliveryOrder";
    public const string DeliveryNote = "Sales.DeliveryNote";
    public const string Invoice = "Sales.Invoice";
    public const string CreditNote = "Sales.CreditNote";
    public const string CustomerReturn = "Sales.CustomerReturn";
    public const string BillingPlan = "Sales.BillingPlan";
    public const string DeliveryPlan = "Sales.DeliveryPlan";
    public const string ConsignmentReport = "Sales.ConsignmentReport";

    /// <summary>Modificarea de pret (V2 3.3, seria interna MPV): numerotata, dar nu e un document de vanzare cu tranzactie.</summary>
    public const string PriceChange = "Sales.PriceChange";

    public static string CodeOf(SalesDocumentType type) => type switch
    {
        SalesDocumentType.SalesQuote => Quote,
        SalesDocumentType.SalesOrder => Order,
        SalesDocumentType.SalesProforma => Proforma,
        SalesDocumentType.DeliveryOrder => DeliveryOrder,
        SalesDocumentType.SalesDeliveryNote => DeliveryNote,
        SalesDocumentType.SalesInvoice => Invoice,
        SalesDocumentType.SalesCreditNote => CreditNote,
        SalesDocumentType.CustomerReturn => CustomerReturn,
        SalesDocumentType.BillingPlan => BillingPlan,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>Grupurile de consum ale vanzarilor (V1 3.3).</summary>
public static class SalesConsumptionGroups
{
    public const string Order = "ORDER";
    public const string Proforma = "PROFORMA";
    public const string Prepare = "PREPARE";
    public const string Deliver = "DELIVER";
    public const string Invoice = "INVOICE";
    public const string Advance = "ADVANCE";
    public const string Settle = "SETTLE";
    public const string Billing = "BILLING";
    public const string Reverse = "REVERSE";
    public const string Return = "RETURN";
    public const string Credit = "CREDIT";
}

/// <summary>Verificarea limitei de credit: 0 fara · 1 avertizare · 2 blocare (V1 4.3, decizia 7).</summary>
public enum CreditCheckMode : byte
{
    None = 0,
    Warn = 1,
    Block = 2,
}

/// <summary>Momentele verificarii de credit (V1 3.9), ca bife.</summary>
[Flags]
public enum CreditCheckPoint : byte
{
    None = 0,
    OrderConfirm = 1,
    DeliveryOrder = 2,
    Delivery = 4,
}

/// <summary>Gruparea avizelor in facturi la facturarea in masa (V1 3.4, V5).</summary>
public enum InvoiceGrouping : byte
{
    PerDeliveryNote = 1,
    PerOrder = 2,
    Daily = 3,
    Weekly = 4,
    Monthly = 5,
}

/// <summary>Vizibilitatea pe portofoliu, pe rol (V1 3.7): toti clientii firmei, echipa mea sau doar portofoliul meu.</summary>
public enum SalesDataScope : byte
{
    All = 1,
    Team = 2,
    Own = 3,
}

/// <summary>
/// Setarile de vanzari ale firmei (V1 3.9). Sumele si procentele sunt decimal; RowVersion pentru editarea concurenta (SQL-11). Setarile partilor V2–V7
/// se adauga la sfarsitul inregistrarii, cu valori implicite, odata cu partile lor. DefaultDeliveryWarehouseId e verificat la salvare (gestiunile sunt ale
/// Stocurilor, fara cheie straina intre module).
/// </summary>
public sealed record SalesSettingsDto(bool AllowInvoiceWithDelivery, bool AllowAdvanceInvoices, decimal DeliveryTolerancePct, decimal UnderDeliveryAutoClosePct,
    bool ReserveOnConfirm, short ReservationExpiryDays, CreditCheckMode CreditCheckMode, CreditCheckPoint CreditCheckPoints, bool CreditExposureIncludesOrders,
    short OverdueBlockDays, short CreditReleaseValidHours, short QuoteValidityDays, bool RequiresCustomerOrderRef, InvoiceGrouping DefaultInvoiceGrouping,
    short UninvoicedDeliveryAlertDays, short MaxPaymentTermDays, int? DefaultDeliveryWarehouseId, int? DefaultPaymentMethodId, byte EInvoiceSendDeadlineDays,
    byte EInvoiceDeadlineKind, short EInvoiceCreditNoteFormat, byte[] RowVersion, PriceDateBasis PriceDateBasis = PriceDateBasis.DocumentDate);

/// <summary>Data pretului de lista (V2 3.10): data documentului sau data de livrare ceruta pe linie.</summary>
public enum PriceDateBasis : byte
{
    DocumentDate = 1,
    RequestedDate = 2,
}

/// <summary>Setarile firmei pentru celelalte parti si module (V1 6); firma fara rand primeste valorile implicite.</summary>
public interface ISalesSettingsProvider
{
    Task<SalesSettingsDto> GetAsync(int companyId, CancellationToken ct);
}

/// <summary>Nomenclatoarele vanzarilor (V1 3.8), editate in Configurare › Nomenclatoare › Vânzări (v1-08).</summary>
public enum SalesNomenclatureKind : byte
{
    CustomerGroup = 1,
    SalesChannel = 2,
    ShippingMethod = 3,
    ReasonCode = 4,
}

/// <summary>Tipul motivului (V1 3.8): ce actiune il cere.</summary>
public enum ReasonKind : byte
{
    QuoteLost = 1,
    OrderLineClose = 2,
    Return = 3,
    Reversal = 4,
    CreditRelease = 5,
    PriceException = 6,
    DocumentCancel = 7,
    DeliveryDifference = 8,
}

/// <summary>Felul modului de livrare (V1 3.8): 1 ridicare de client · 2 transport propriu · 3 curier · 4 transportator tert.</summary>
public enum ShippingKind : byte
{
    CustomerPickup = 1,
    OwnTransport = 2,
    Courier = 3,
    Carrier = 4,
}
