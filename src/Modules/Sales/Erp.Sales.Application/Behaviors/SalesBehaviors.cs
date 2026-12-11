using Erp.Core.Contracts;
using D = Erp.Sales.Contracts.SalesDocumentTypes;
using G = Erp.Sales.Contracts.SalesConsumptionGroups;

namespace Erp.Sales.Application.Behaviors;

/// <summary>
/// Un comportament al vanzarilor (02.03, V1 3.2), declarat in cod si inregistrat in DI ca ITransactionBehavior (Nucleu 3.6, regula 2).
/// Tranzactiile livrate (seed-ul sales) si cele proprii ale clientului stau pe un comportament; sursele si grupul de consum vin de aici.
/// </summary>
public sealed record SalesBehavior(string Behavior, string DocumentType, TransactionMode Mode, string? ConsumptionGroup,
    IReadOnlyList<SourceSpec> Sources, IReadOnlyList<string> AllowedDefaults, bool ForbidsTolerance, bool LimitsConsumption = true) : ITransactionBehavior
{
    public string Module => D.Module;
}

/// <summary>O tranzactie livrata (V1 3.2): codul, denumirea si comportamentul ei. Ordinea e cea din specificatie.</summary>
public sealed record ShippedTransaction(string Code, string Name, string Behavior);

/// <summary>
/// Cele 27 de comportamente si tranzactii livrate ale vanzarilor (V1 3.2, cu RC-SGR din V6 si FV-MF din 02.15 M5). Starile surselor: oferta 6 Trimisa, 7 Acceptata (V3 3.2);
/// comanda 3 Confirmata, 4 Inchisa (facturarea continua, V3 3.5); dispozitia 6 Pregatita (V4 3.1); avizul 3 Validat, 6 Plecat, 7 Livrat, 4 Inchis (V4 3.2);
/// factura, returul si planul de facturare 3 Validat / Activ.
/// </summary>
public static class SalesBehaviors
{
    private const string Warehouse = "warehouse";
    private const string NumberSeries = "numberSeries";
    private const string ShippingMethod = "shippingMethod";
    private const string PaymentTerm = "paymentTermDays";
    private const string CostCenter = "costCenter";
    private const string Project = "project";

    private static readonly string[] Commercial = [Warehouse, NumberSeries, ShippingMethod, CostCenter, Project];
    private static readonly string[] Logistic = [Warehouse, NumberSeries, ShippingMethod];
    private static readonly string[] Invoicing = [Warehouse, NumberSeries, ShippingMethod, PaymentTerm, CostCenter, Project];
    private static readonly string[] Series = [NumberSeries];

    private static readonly byte[] QuoteSent = [6, 7];
    private static readonly byte[] OrderConfirmed = [3];
    private static readonly byte[] OrderInvoiceable = [3, 4];
    private static readonly byte[] Prepared = [6];
    private static readonly byte[] DeliveryValidated = [3, 6, 7];
    private static readonly byte[] DeliveryAny = [3, 6, 7, 4];
    private static readonly byte[] Validated = [3];

    private static SourceSpec Line(string type, bool primary, byte[] statuses, params string[] filters) =>
        new(type, primary, LinkLevel.Line, LinkMeasure.Quantity, statuses, filters);

    private static SourceSpec Header(string type, bool primary, byte[] statuses, params string[] filters) =>
        new(type, primary, LinkLevel.Header, LinkMeasure.Amount, statuses, filters);

    private static SalesBehavior Manual(string behavior, string document, string[] defaults) =>
        new(behavior, document, TransactionMode.Manual, null, [], defaults, false);

    private static SalesBehavior From(string behavior, string document, string group, SourceSpec[] sources, string[] defaults, bool forbidsTolerance,
        bool limits = true) =>
        new(behavior, document, TransactionMode.FromSource, group, sources, defaults, forbidsTolerance, limits);

    /// <summary>Comportamentele, in ordinea din V1 3.2.</summary>
    public static IReadOnlyList<SalesBehavior> All { get; } =
    [
        Manual("Quote.Manual", D.Quote, Commercial),
        Manual("SalesOrder.Manual", D.Order, Commercial),
        // Oferta e informativa fata de comanda (decizia 4): legaturile se scriu, depasirea nu ridica 50045.
        From("SalesOrder.FromQuote", D.Order, G.Order, [Line(D.Quote, true, QuoteSent, "SAME_CUSTOMER")], Commercial, false, limits: false),
        Manual("SalesOrder.Import", D.Order, Commercial),
        Manual("Proforma.Manual", D.Proforma, Series),
        From("Proforma.FromOrder", D.Proforma, G.Proforma, [Line(D.Order, true, OrderConfirmed, "SAME_CUSTOMER")], Series, false, limits: false),
        From("Proforma.FromQuote", D.Proforma, G.Proforma, [Line(D.Quote, true, QuoteSent, "SAME_CUSTOMER")], Series, false, limits: false),
        From("DeliveryOrder.FromOrders", D.DeliveryOrder, G.Prepare, [Line(D.Order, true, OrderConfirmed, "SAME_WAREHOUSE", "NO_CREDIT_HOLD")], Logistic, true),
        Manual("SalesDeliveryNote.Manual", D.DeliveryNote, Logistic),
        From("SalesDeliveryNote.FromOrder", D.DeliveryNote, G.Deliver, [Line(D.Order, true, OrderConfirmed, "SAME_CUSTOMER", "SAME_WAREHOUSE", "NO_CREDIT_HOLD")],
            Logistic, false),
        // Comanda din spatele dispozitiei se consuma prin acelasi aviz (V1 3.2, nota „comanda, prin legatura dispozitiei”).
        From("DeliveryNote.FromDeliveryOrder", D.DeliveryNote, G.Deliver, [Line(D.DeliveryOrder, true, Prepared, "SAME_CUSTOMER"), Line(D.Order, false, OrderConfirmed)],
            Logistic, true),
        // Consignatia: manuala sau din comanda (sursa optionala, fara principala).
        From("DeliveryNote.Consignment", D.DeliveryNote, G.Deliver, [Line(D.Order, false, OrderConfirmed, "SAME_CUSTOMER", "NO_CREDIT_HOLD")], Logistic, true),
        From("DeliveryNote.Reversal", D.DeliveryNote, G.Reverse, [Line(D.DeliveryNote, true, DeliveryValidated)], Series, true),
        Manual("Invoice.Manual", D.Invoice, Invoicing),
        // Factura din avize consuma INVOICE si pe comanda, prin legatura avizului; avansurile se regularizeaza pe antet (SETTLE).
        From("Invoice.FromDeliveryNotes", D.Invoice, G.Invoice, [Line(D.DeliveryNote, true, DeliveryValidated, "SAME_CUSTOMER"), Line(D.Order, false, OrderInvoiceable),
            Header(D.Invoice, false, Validated, "SAME_CUSTOMER", "ADVANCE_INVOICES")], Invoicing, true),
        From("Invoice.FromOrder", D.Invoice, G.Invoice, [Line(D.Order, true, OrderInvoiceable, "SAME_CUSTOMER", "NON_STOCK_LINES"),
            Header(D.Invoice, false, Validated, "SAME_CUSTOMER", "ADVANCE_INVOICES")], Invoicing, false),
        // Factura cu livrare: manuala sau din comanda; avizul intern generat consuma DELIVER pe comanda (V5).
        From("Invoice.WithDelivery", D.Invoice, G.Invoice, [Line(D.Order, false, OrderConfirmed, "SAME_CUSTOMER", "NO_CREDIT_HOLD"),
            Header(D.Invoice, false, Validated, "SAME_CUSTOMER", "ADVANCE_INVOICES")], Invoicing, false),
        From("Invoice.Advance", D.Invoice, G.Advance, [Header(D.Order, false, OrderConfirmed, "SAME_CUSTOMER")], Invoicing, true),
        From("Invoice.FromBillingPlan", D.Invoice, G.Billing, [Line(D.BillingPlan, true, Validated, "SAME_CUSTOMER")], Invoicing, true),
        From("Invoice.FromConsignment", D.Invoice, G.Invoice, [Line(D.DeliveryNote, true, DeliveryValidated, "SAME_CUSTOMER", "CONSIGNMENT")], Invoicing, true),
        // Vanzarea mijloacelor fixe (02.15 M5 3.2, pasul M5.3): fara sursa, doar linii MF-VANZARE legate de o fisa; validarea genereaza iesirea IMF-VZ.
        Manual("Invoice.AssetSale", D.Invoice, Invoicing),
        From("Return.FromDeliveryNote", D.CustomerReturn, G.Return, [Line(D.DeliveryNote, true, DeliveryAny, "SAME_CUSTOMER")], Logistic, true),
        Manual("Return.Manual", D.CustomerReturn, Logistic),
        Manual("Return.Deposit", D.CustomerReturn, Logistic),
        From("SalesCreditNote.FromInvoice", D.CreditNote, G.Credit, [Line(D.Invoice, true, Validated, "SAME_CUSTOMER")], Series, true),
        From("SalesCreditNote.FromReturn", D.CreditNote, G.Credit, [Line(D.CustomerReturn, true, Validated, "SAME_CUSTOMER")], Series, true),
        Manual("SalesCreditNote.Discount", D.CreditNote, Invoicing),
    ];

    /// <summary>Tranzactiile livrate, cu denumirile din V1 3.2; seed-ul (Seed/04_TransactionTypes.sql) trebuie sa le contina pe toate.</summary>
    public static IReadOnlyList<ShippedTransaction> Shipped { get; } =
    [
        new("OV-MAN", "Emitere ofertă către client", "Quote.Manual"),
        new("CV-MAN", "Înregistrare comandă de la client", "SalesOrder.Manual"),
        new("CV-OV", "Comandă din oferta către client", "SalesOrder.FromQuote"),
        new("CV-IMP", "Comandă importată (Excel, EDI, e-mail)", "SalesOrder.Import"),
        new("PF-MAN", "Proformă fără sursă", "Proforma.Manual"),
        new("PF-CV", "Proformă din comandă", "Proforma.FromOrder"),
        new("PF-OV", "Proformă din ofertă", "Proforma.FromQuote"),
        new("DL-CV", "Dispoziție de livrare din comenzi", "DeliveryOrder.FromOrders"),
        new("AV-MAN", "Aviz fără comandă", "SalesDeliveryNote.Manual"),
        new("AV-CV", "Aviz din comanda clientului", "SalesDeliveryNote.FromOrder"),
        new("AV-DL", "Aviz din dispoziția de livrare", "DeliveryNote.FromDeliveryOrder"),
        new("AV-CSG", "Aviz de consignație", "DeliveryNote.Consignment"),
        new("AV-STO", "Stornare aviz nefacturat", "DeliveryNote.Reversal"),
        new("FV-MAN", "Factură fără sursă (servicii, refacturări, chirii)", "Invoice.Manual"),
        new("FV-AV", "Factură din avize", "Invoice.FromDeliveryNotes"),
        new("FV-CV", "Factură din comandă (servicii și linii nestocabile)", "Invoice.FromOrder"),
        new("FV-LIV", "Factură cu livrare (generează avizul intern)", "Invoice.WithDelivery"),
        new("FV-AVS", "Factură de avans", "Invoice.Advance"),
        new("FV-REC", "Factură din planul de facturare recurentă", "Invoice.FromBillingPlan"),
        new("FV-CSG", "Factură din consumul raportat în consignație", "Invoice.FromConsignment"),
        new("FV-MF", "Factură de vânzare a mijloacelor fixe", "Invoice.AssetSale"),
        new("RC-AV", "Retur de la client din aviz", "Return.FromDeliveryNote"),
        new("RC-MAN", "Retur de la client fără document sursă", "Return.Manual"),
        new("RC-SGR", "Retur de ambalaje SGR goale", "Return.Deposit"),
        new("FS-FV", "Storno din factura de vânzare", "SalesCreditNote.FromInvoice"),
        new("FS-RC", "Factură de stornare pentru un retur", "SalesCreditNote.FromReturn"),
        new("FS-RED", "Reducere comercială ulterioară (rabat, bonus de volum)", "SalesCreditNote.Discount"),
    ];
}
