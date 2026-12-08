using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using D = Erp.Purchasing.Contracts.PurchaseDocumentTypes;
using G = Erp.Purchasing.Contracts.PurchaseConsumptionGroups;

namespace Erp.Purchasing.Application.Behaviors;

/// <summary>
/// Un comportament al achizitiilor (02.04, A1 3.2), declarat in cod si inregistrat in DI ca ITransactionBehavior (Nucleu 3.6, regula 2).
/// Tranzactiile livrate (seed-ul purch) si cele proprii ale clientului stau pe un comportament; sursele si grupul de consum vin de aici.
/// </summary>
public sealed record PurchaseBehavior(string Behavior, string DocumentType, TransactionMode Mode, string? ConsumptionGroup,
    IReadOnlyList<SourceSpec> Sources, IReadOnlyList<string> AllowedDefaults, bool ForbidsTolerance, bool LimitsConsumption = true) : ITransactionBehavior
{
    public string Module => D.Module;
}

/// <summary>O tranzactie livrata (A1 3.2): codul, denumirea si comportamentul ei. Ordinea e cea din specificatie.</summary>
public sealed record ShippedTransaction(string Code, string Name, string Behavior);

/// <summary>
/// Cele 28 de comportamente si tranzactii livrate ale achizitiilor (A1 3.2). Starile surselor: 3 Validat / Confirmat / Aprobat / Trimis,
/// 6 Trimisa la comanda, 5 Acceptata la oferta (A2, A3); starile avizului si ale facturilor se precizeaza la A4–A5.
/// </summary>
public static class PurchaseBehaviors
{
    private const string Warehouse = "warehouse";
    private const string CostCenter = "costCenter";
    private const string Project = "project";
    private const string PaymentTerm = "paymentTermDays";
    private const string BlindReceipt = "blindReceipt";

    private static readonly string[] Logistic = [Warehouse, CostCenter, Project];
    private static readonly string[] Invoicing = [Warehouse, CostCenter, Project, PaymentTerm];

    // Recepția permite și setarea explicită a recepției oarbe pe tranzacție (A4 3.6); fără ea decide setarea firmei.
    private static readonly string[] Receiving = [Warehouse, CostCenter, Project, BlindReceipt];
    private static readonly string[] None = [];
    private static readonly string[] ReceiptFilters = ["SAME_SUPPLIER", "SAME_WAREHOUSE", "STOCK_LINES_ONLY", "SERVICE_LINES_ONLY"];

    private static SourceSpec Line(string type, bool primary, byte[] statuses, params string[] filters) =>
        new(type, primary, LinkLevel.Line, LinkMeasure.Quantity, statuses, filters);

    private static SourceSpec Header(string type, bool primary, byte[] statuses, params string[] filters) =>
        new(type, primary, LinkLevel.Header, LinkMeasure.Amount, statuses, filters);

    private static PurchaseBehavior Manual(string behavior, string document, string[] defaults) =>
        new(behavior, document, TransactionMode.Manual, null, [], defaults, false);

    private static PurchaseBehavior From(string behavior, string document, string group, SourceSpec[] sources, string[] defaults, bool forbidsTolerance,
        bool limits = true) =>
        new(behavior, document, TransactionMode.FromSource, group, sources, defaults, forbidsTolerance, limits);

    /// <summary>Comportamentele, in ordinea din A1 3.2.</summary>
    public static IReadOnlyList<PurchaseBehavior> All { get; } =
    [
        Manual("PurchaseRequest.Manual", D.PurchaseRequest, None),
        From("PurchaseNeed.FromRequests", D.PurchaseNeed, G.Need, [Line(D.PurchaseRequest, true, [3])], None, true),
        Manual("Rfq.Manual", D.RequestForQuotation, None),
        From("Rfq.FromNeed", D.RequestForQuotation, G.Rfq, [Line(D.PurchaseNeed, true, [3])], None, true, limits: false),
        Manual("Quotation.Manual", D.SupplierQuotation, None),
        From("Quotation.FromRfq", D.SupplierQuotation, G.Quote, [Line(D.RequestForQuotation, true, [3])], None, false, limits: false),
        Manual("PurchaseOrder.Manual", D.PurchaseOrder, Logistic),
        // CF-OF consuma ORDER si pe linia de necesar de la originea cererii, pana la restul ei (A2 4.6, decizia 13). Toleranta e permisa, implicit 0 (A1 decizia 11).
        From("PurchaseOrder.FromQuotation", D.PurchaseOrder, G.Order, [Line(D.SupplierQuotation, true, [5]), Line(D.PurchaseNeed, false, [3])], Logistic, false),
        From("PurchaseOrder.FromNeed", D.PurchaseOrder, G.Order, [Line(D.PurchaseNeed, true, [3])], Logistic, true),
        From("DeliveryNote.FromOrder", D.SupplierDeliveryNote, G.Deliver, [Line(D.PurchaseOrder, true, [6, 3], "SAME_SUPPLIER")], Logistic, false),
        Manual("DeliveryNote.Manual", D.SupplierDeliveryNote, Logistic),
        Manual("GoodsReceipt.Manual", D.GoodsReceipt, Receiving),
        From("GoodsReceipt.FromOrder", D.GoodsReceipt, G.Receive, [Line(D.PurchaseOrder, true, [6, 3], ReceiptFilters)], Receiving, false),
        // Avizul: 1 Sosit, 2 In receptie (A4 3.1); comanda din spatele lui se consuma prin acelasi NIR (A1 3.2, A4 4.2 pasul 3).
        From("GoodsReceipt.FromDeliveryNote", D.GoodsReceipt, G.Receive, [Line(D.SupplierDeliveryNote, true, [1, 2], ReceiptFilters), Line(D.PurchaseOrder, false, [6, 3])],
            Receiving, false),
        From("GoodsReceipt.FromInvoice", D.GoodsReceipt, G.Receive, [Line(D.SupplierInvoice, true, [3], "SAME_SUPPLIER", "STOCK_LINES_ONLY")], Logistic, true),
        // Sursele auxiliare ale importului sunt tot facturi de furnizor (filtrul ITEM_KIND:SERVICE); un tip de sursa apare o singura data pe tranzactie.
        From("GoodsReceipt.FromImport", D.GoodsReceipt, G.Receive, [Line(D.SupplierInvoice, true, [3], "SAME_SUPPLIER", "ITEM_KIND:SERVICE"),
            Line(D.ImportCustomsDeclaration, false, [3])], Logistic, true),
        From("SupplierReturn.FromReceipt", D.SupplierReturn, G.Return, [Line(D.GoodsReceipt, true, [3], "SAME_SUPPLIER")], Logistic, true),
        Manual("SupplierReturn.Manual", D.SupplierReturn, Logistic),
        Manual("SupplierInvoice.Manual", D.SupplierInvoice, Invoicing),
        From("SupplierInvoice.FromReceipts", D.SupplierInvoice, G.Invoice, [Line(D.GoodsReceipt, true, [3], "SAME_SUPPLIER")], Invoicing, true),
        From("SupplierInvoice.FromOrder", D.SupplierInvoice, G.Invoice, [Line(D.PurchaseOrder, true, [6, 3, 4], "SAME_SUPPLIER")], Invoicing, false),
        // Factura cu recepție: manuală sau din comandă (sursa e opțională); NIR-ul generat consumă RECEIVE în A5, cu grupul declarat aici pe factură.
        From("SupplierInvoice.WithReceipt", D.SupplierInvoice, G.Invoice, [Line(D.PurchaseOrder, false, [6, 3], "SAME_SUPPLIER")], Invoicing, false),
        From("SupplierInvoice.FromEInvoice", D.SupplierInvoice, G.Invoice, [Line(D.PurchaseOrder, false, [6, 3, 4], "SAME_SUPPLIER"),
            Line(D.GoodsReceipt, false, [3], "SAME_SUPPLIER")], Invoicing, true),
        From("CreditNote.FromInvoice", D.SupplierCreditNote, G.Credit, [Line(D.SupplierInvoice, true, [3], "SAME_SUPPLIER")], Invoicing, true),
        From("CreditNote.FromReturn", D.SupplierCreditNote, G.Credit, [Line(D.SupplierReturn, true, [3], "SAME_SUPPLIER")], Invoicing, true),
        Manual("CreditNote.Discount", D.SupplierCreditNote, Invoicing),
        From("Customs.FromImportInvoice", D.ImportCustomsDeclaration, G.Customs, [Line(D.SupplierInvoice, true, [3], "SAME_SUPPLIER")], None, true),
        From("LandedCost.FromReceipts", D.LandedCostAllocation, G.Landed, [Header(D.SupplierInvoice, true, [3], "SAME_SUPPLIER", "ITEM_KIND:TRANSPORT",
            "LANDED_COST_LINES"), Header(D.GoodsReceipt, false, [3])], None, true),
    ];

    /// <summary>Tranzactiile livrate, cu denumirile din A1 3.2; seed-ul (Seed/04_TransactionTypes.sql) trebuie sa le contina pe toate.</summary>
    public static IReadOnlyList<ShippedTransaction> Shipped { get; } =
    [
        new("RF-MAN", "Înregistrare referat", "PurchaseRequest.Manual"),
        new("NC-GEN", "Necesar din referate și stoc sub minim", "PurchaseNeed.FromRequests"),
        new("CO-MAN", "Cerere de ofertă", "Rfq.Manual"),
        new("CO-NC", "Cerere de ofertă din necesar", "Rfq.FromNeed"),
        new("OF-MAN", "Înregistrare ofertă furnizor", "Quotation.Manual"),
        new("OF-CO", "Ofertă furnizor din cerere de ofertă", "Quotation.FromRfq"),
        new("CF-MAN", "Emitere comandă la furnizor", "PurchaseOrder.Manual"),
        new("CF-OF", "Comandă din oferta câștigătoare", "PurchaseOrder.FromQuotation"),
        new("CF-NC", "Comandă din necesar", "PurchaseOrder.FromNeed"),
        new("AV-CF", "Aviz furnizor din comandă", "DeliveryNote.FromOrder"),
        new("AV-MAN", "Înregistrare aviz furnizor", "DeliveryNote.Manual"),
        new("NIR-MAN", "Înregistrare NIR fără document sursă", "GoodsReceipt.Manual"),
        new("NIR-CF", "NIR din comanda furnizorului", "GoodsReceipt.FromOrder"),
        new("NIR-AV", "NIR din avizul furnizorului", "GoodsReceipt.FromDeliveryNote"),
        new("NIR-FF", "NIR din factura furnizorului", "GoodsReceipt.FromInvoice"),
        new("NIR-IMP", "NIR din factura de import cu DVI și facturi auxiliare", "GoodsReceipt.FromImport"),
        new("RT-NIR", "Retur la furnizor din NIR", "SupplierReturn.FromReceipt"),
        new("RT-MAN", "Retur la furnizor fără NIR", "SupplierReturn.Manual"),
        new("FF-MAN", "Factură de furnizor fără sursă (servicii, utilități, chirii)", "SupplierInvoice.Manual"),
        new("FF-NIR", "Factură din NIR-uri", "SupplierInvoice.FromReceipts"),
        new("FF-CF", "Factură din comandă (servicii, avansuri, „factura înaintea mărfii”)", "SupplierInvoice.FromOrder"),
        new("FF-REC", "Factură cu recepție (generează și NIR-ul)", "SupplierInvoice.WithReceipt"),
        new("FF-EF", "Factură din e-Factura primită", "SupplierInvoice.FromEInvoice"),
        new("FS-FF", "Storno din factura furnizorului", "CreditNote.FromInvoice"),
        new("FS-RT", "Factură de stornare pentru un retur", "CreditNote.FromReturn"),
        new("FS-MAN", "Reducere comercială primită (fără retur)", "CreditNote.Discount"),
        new("DVI-FF", "DVI din factura de import", "Customs.FromImportInvoice"),
        new("CA-NIR", "Repartizare costuri de achiziție pe NIR-uri", "LandedCost.FromReceipts"),
    ];
}
