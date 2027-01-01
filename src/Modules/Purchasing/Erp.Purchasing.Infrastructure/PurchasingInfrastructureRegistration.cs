using Erp.Core.Contracts;
using Erp.Purchasing.Application.Behaviors;
using Erp.Purchasing.Application.Buyers;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Catalog;
using Erp.Purchasing.Infrastructure.Orders;
using Erp.Purchasing.Infrastructure.Prices;
using Erp.Purchasing.Infrastructure.Receipts;
using Erp.Purchasing.Infrastructure.Settings;
using Erp.Purchasing.Infrastructure.Suppliers;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Infrastructure;

public static class PurchasingInfrastructureRegistration
{
    /// <summary>
    /// Accesul la date al Achizitiilor, comportamentele tranzactiilor (A1 3.2) si codurile de eroare SQL ale modulului (53000–53999).
    /// Conexiunea si tranzactia sunt ale Nucleului.
    /// </summary>
    public static IServiceCollection AddPurchasingInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISqlErrorMap, PurchasingSqlErrors>();
        // Comportamentele se declara in cod si se inregistreaza ca singleton; Nucleul le aduna in catalog (3.6, regula 2).
        foreach (var behavior in PurchaseBehaviors.All)
        {
            services.AddSingleton<ITransactionBehavior>(behavior);
        }

        services.AddScoped<Application.IPurchaseDocumentLock, PurchaseDocumentLock>();
        services.AddScoped<IPurchaseSettingsStore, PurchaseSettingsStore>();
        services.AddScoped<IItemPurchaseSettingsStore, ItemPurchaseSettingsStore>();
        services.AddScoped<IPurchaseSettingsProvider, PurchaseSettingsProvider>();
        services.AddScoped<IBuyerAssignmentStore, BuyerAssignmentStore>();
        services.AddScoped<ISupplierTermsStore, SupplierTermsStore>();
        services.AddScoped<Application.Suppliers.SupplierBlockGuard>();
        services.AddScoped<ISupplierCatalogStore, SupplierCatalogStore>();
        services.AddScoped<ISupplierCatalog, SupplierCatalogService>();
        services.AddScoped<ISupplierPriceStore, SupplierPriceStore>();
        services.AddScoped<ISupplierPriceProvider, SupplierPriceProvider>();
        services.AddScoped<IPurchaseOrderStore, PurchaseOrderStore>();
        services.AddScoped<IApprovalRecipientStore, ApprovalRecipientStore>();
        services.AddScoped<ApprovalNotifier>();
        services.AddScoped<Application.Quotations.RfqSupplierMails>();
        services.AddScoped<Application.Quotations.RfqSupplierDocuments>();
        services.AddSingleton<Application.Quotations.IRfqPrinter, Quotations.RfqPrinter>();
        services.AddSingleton<IPurchaseOrderPrinter, PurchaseOrderPrinter>();
        services.AddScoped<IPurchaseOrderSender, PurchaseOrderSender>();
        services.AddScoped<IPurchaseApprovalService, PurchaseApprovalService>();
        services.AddScoped<IPurchaseOrderSupply, PurchaseOrderSupply>();
        services.AddScoped<IPurchaseCommitments, PurchaseCommitments>();
        services.AddScoped<Erp.Inventory.Contracts.ISupplierInvoiceCheck, Invoices.SupplierInvoiceCheck>();
        services.AddScoped<ISupplierInvoiceDirectory, Invoices.SupplierInvoiceCheck>();
        services.AddScoped<PurchaseOrderBuilder>();
        services.AddScoped<PurchaseOrderReviser>();
        services.AddScoped<PurchaseOrderExceptions>();
        services.AddScoped<ILinkableDocumentSource, PurchaseOrderLinkSource>();
        services.AddScoped<ITransactionUsageProbe, PurchaseOrderUsageProbe>();
        services.AddTransient<PurchaseOrderFollowUpJob>();
        services.AddTransient<ApprovalReminderJob>();
        // Rapoartele A7 programabile pe email (A4.3): codul vizualizarii -> raportul din catalog.
        void Source(string code, Func<string?, string> catalog) =>
            services.AddScoped<IReportSource>(sp => new Application.Analysis.PurchaseReportSource(sp.GetRequiredService<MediatR.ISender>(), code, catalog));
        Source("purch.Spend", Application.Analysis.PurchaseReportSource.SpendCode);
        Source("purch.Dependency", _ => "dependency");
        Source("purch.Performance", _ => "performance");
        Source("purch.Exceptions", _ => "exceptions");
        Source("purch.Evaluations", _ => "evaluations");

        // Recepția (A4.1): avizul furnizorului, NIR-ul, sursele lor de legături, „recepționat și nefacturat” (408) și contarea NIR-ului.
        services.AddScoped<ISupplierDeliveryNoteStore, SupplierDeliveryNoteStore>();
        services.AddScoped<IGoodsReceiptStore, GoodsReceiptStore>();
        services.AddScoped<IGoodsReceiptReader, GoodsReceiptReader>();
        services.AddScoped<GoodsReceiptBuilder>();
        services.AddScoped<ReceiptLinker>();
        services.AddScoped<ReceiptWarehouseAccess>();
        services.AddScoped<ReceiptRetailService>();
        services.AddScoped<ReceiptLineResolver>();
        services.AddScoped<SourceStateRefresher>();
        services.AddScoped<ReceiptDiscrepancyService>();
        services.AddScoped<GoodsReceiptGenerator>();
        services.AddScoped<GoodsReceiptPosting>();
        services.AddScoped<IReceiptCommitteeStore, ReceiptCommitteeStore>();
        services.AddScoped<ILinkableDocumentSource, DeliveryNoteLinkSource>();
        services.AddScoped<ILinkableDocumentSource, GoodsReceiptLinkSource>();
        services.AddScoped<ITransactionUsageProbe, DeliveryNoteUsageProbe>();
        services.AddScoped<ITransactionUsageProbe, GoodsReceiptUsageProbe>();
        // Returul la furnizor (A4.3): store-ul, liniile calculate, sursa pentru factura de stornare (A5) si proba de folosire a tranzactiilor.
        services.AddScoped<Application.Returns.ISupplierReturnStore, Returns.SupplierReturnStore>();
        services.AddScoped<Application.Returns.SupplierReturnBuilder>();
        services.AddScoped<ILinkableDocumentSource, Returns.SupplierReturnLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Returns.SupplierReturnUsageProbe>();
        // Facturile de furnizor (A5.1): store-ul, calculul, sursa pentru nota de credit si NIR-ul din factura, proba de folosire a tranzactiilor.
        services.AddScoped<Application.Invoices.ISupplierInvoiceStore, Invoices.SupplierInvoiceStore>();
        // Liniile de imobilizare (02.15 M2.4): citite de Mijloace fixe pentru coada „Imobilizări de preluat”, „Nu e imobilizare” reîncadrează linia pe cheltuială.
        services.AddScoped<IAssetPurchaseLineReader, Invoices.AssetPurchaseLineReader>();
        services.AddScoped<IAssetPurchaseLineRelease, Application.Invoices.AssetPurchaseLineRelease>();
        services.AddScoped<Application.Invoices.SupplierInvoiceBuilder>();
        services.AddScoped<Application.Invoices.PriceRebates>();
        services.AddScoped<Application.Invoices.InvoiceCorrections>();
        services.AddScoped<Application.Invoices.AssetLineKinds>();
        services.AddScoped<Application.Invoices.AssetLineRegister>();
        services.AddScoped<Application.Invoices.AssetLineRest>();
        services.AddScoped<Application.Invoices.InvoiceMatching>();
        services.AddScoped<Application.Invoices.SupplierInvoiceGenerator>();
        services.AddScoped<Application.Invoices.InvoiceReceiptService>();
        services.AddScoped<Application.Invoices.InvoiceLineDrafter>();
        services.AddScoped<Application.Invoices.IInvoiceTradeStore, Invoices.InvoiceTradeStore>();
        services.AddScoped<Application.Invoices.InvoiceTradeService>();
        services.AddScoped<Application.Import.ICustomsStore, Import.CustomsStore>();
        services.AddScoped<Import.LandedCostStore>();
        services.AddScoped<Application.Import.ILandedCostStore>(sp => sp.GetRequiredService<Import.LandedCostStore>());
        services.AddScoped<Application.Import.ICostSourceReader, Import.CostSourceReader>();
        services.AddScoped<IImportCostReader>(sp => sp.GetRequiredService<Import.LandedCostStore>());
        services.AddScoped<Application.Import.CustomsCalculator>();
        services.AddScoped<Application.Import.ImportReceiptCosts>();
        services.AddScoped<Application.Import.LandedCostReceiptAccess>();
        services.AddScoped<Application.Requests.IPurchaseRequestStore, Requests.PurchaseRequestStore>();
        services.AddScoped<Needs.PurchaseNeedStore>();
        services.AddScoped<Application.Needs.IPurchaseNeedStore>(sp => sp.GetRequiredService<Needs.PurchaseNeedStore>());
        services.AddScoped<IPurchaseNeedReader>(sp => sp.GetRequiredService<Needs.PurchaseNeedStore>());
        services.AddScoped<ILinkableDocumentSource, Needs.PurchaseRequestLinkSource>();
        services.AddScoped<ILinkableDocumentSource, Needs.PurchaseNeedLinkSource>();
        services.AddScoped<Analysis.PurchaseTraceStore>();
        services.AddScoped<Application.Analysis.ISupplierPerformanceStore, Analysis.SupplierPerformanceStore>();
        services.AddScoped<Application.Analysis.IPerformanceSettingsStore, Analysis.PerformanceSettingsStore>();
        services.AddScoped<Application.Analysis.BuyerVisibility>();
        services.AddScoped<Application.Analysis.ISupplierEvaluationStore, Analysis.SupplierEvaluationStore>();
        services.AddScoped<Application.Analysis.EvaluationIndicatorSource>();
        services.AddScoped<Application.Analysis.IPurchaseAnalysisStore, Analysis.PurchaseAnalysisStore>();
        services.AddScoped<Application.Analysis.IPurchaseControlReportStore, Analysis.PurchaseControlReportStore>();
        services.AddScoped<ISupplierPerformanceReader, Application.Analysis.SupplierPerformanceReader>();
        services.AddScoped<Application.Analysis.IPurchaseTraceStore>(sp => sp.GetRequiredService<Analysis.PurchaseTraceStore>());
        services.AddScoped<IPurchaseExceptionWriter>(sp => sp.GetRequiredService<Analysis.PurchaseTraceStore>());
        services.AddScoped<Quotations.QuotationStore>();
        services.AddScoped<Application.Quotations.IRfqStore>(sp => sp.GetRequiredService<Quotations.QuotationStore>());
        services.AddScoped<Application.Quotations.IQuotationStore>(sp => sp.GetRequiredService<Quotations.QuotationStore>());
        services.AddScoped<Application.Quotations.IQuotationAwardStore>(sp => sp.GetRequiredService<Quotations.QuotationStore>());
        services.AddSingleton<Application.Quotations.IRfqResponseFile, Quotations.RfqResponseWorkbook>();
        services.AddScoped<Application.Quotations.QuotationWriter>();
        services.AddScoped<Application.Quotations.QuotationComparer>();
        services.AddScoped<ILinkableDocumentSource, Quotations.RfqLinkSource>();
        services.AddScoped<ILinkableDocumentSource, Quotations.QuotationLinkSource>();
        services.AddScoped<Application.Invoices.IEInvoiceInboxStore, Invoices.EInvoiceInboxStore>();
        services.AddScoped<Application.Invoices.InboxProcessor>();
        services.AddScoped<Application.Invoices.InboxRegistration>();
        services.AddScoped<Application.Invoices.InboxImporter>();
        services.AddScoped<ILinkableDocumentSource, Invoices.SupplierInvoiceLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Invoices.SupplierInvoiceUsageProbe>();
        services.AddScoped<ReceivedNotInvoiced>();
        services.AddScoped<IReceivedNotInvoiced>(sp => sp.GetRequiredService<ReceivedNotInvoiced>());
        services.AddScoped<Erp.Finance.Contracts.Periods.ISubledgerBalanceProvider>(sp => sp.GetRequiredService<ReceivedNotInvoiced>());
        return services;
    }
}

/// <summary>
/// Codurile THROW ale Achizitiilor (02.04, A1 7): plaja 53000–53999, impartita pe parti (A1 53000–53099, A2 53100–53199, A3 53200–53299,
/// A4 53300–53449, A5 53450–53649, A6 53650–53799, A7 53800–53899). 53011–53015 sunt adaugate la implementarea A1.1, 53016–53017 la A1.2 (A1.3 nu adauga coduri noi), 53018 la R312. A3.1 adauga 53103–53104 si 53106 (aprobari, comune cu A2) si 53201–53213 (comenzi); A3.2 foloseste 53205, 53206, 53208, 53211 si 53213. A4.1 adauga 53301–53304, 53313, 53315–53317 (receptia); 53302, 53303 si 53313 le arunca handlerele.
/// </summary>
public sealed class PurchasingSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [53001] = (ErpErrorKind.Conflict, "PURCH_SUPPLIER_ITEM_DUPLICATE"),
        [53002] = (ErpErrorKind.Conflict, "PURCH_PARTNER_NOT_SUPPLIER"),
        [53003] = (ErpErrorKind.Conflict, "PURCH_PREFERRED_SUPPLIER_DUPLICATE"),
        [53004] = (ErpErrorKind.Conflict, "PURCH_PRICE_LIST_OVERLAP"),
        [53005] = (ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET"),
        [53006] = (ErpErrorKind.Validation, "PURCH_PRICE_BREAK_INVALID"),
        [53007] = (ErpErrorKind.Validation, "PURCH_MATCH_RULE_INVALID"),
        [53008] = (ErpErrorKind.Validation, "PURCH_SETTINGS_INVALID"),
        [53009] = (ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION"),
        [53010] = (ErpErrorKind.Conflict, "PURCH_SUPPLIER_BLOCKED"),
        [53011] = (ErpErrorKind.Validation, "PURCH_BUYER_ASSIGNMENT_INVALID"),
        [53012] = (ErpErrorKind.Conflict, "PURCH_BUYER_PRIMARY_DUPLICATE"),
        [53013] = (ErpErrorKind.NotFound, "PURCH_BUYER_ASSIGNMENT_NOT_FOUND"),
        [53014] = (ErpErrorKind.Conflict, "PURCH_CONCURRENCY_CONFLICT"),
        [53015] = (ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE"),
        [53016] = (ErpErrorKind.Validation, "PURCH_INVALID_DATA"),
        [53017] = (ErpErrorKind.NotFound, "PURCH_NOT_FOUND"),
        [53018] = (ErpErrorKind.Conflict, "PURCH_MATCH_RULE_DUPLICATE"),
        [53103] = (ErpErrorKind.Forbidden, "PURCH_APPROVER_NOT_ALLOWED"),
        [53104] = (ErpErrorKind.Conflict, "PURCH_APPROVAL_NOT_PENDING"),
        [53101] = (ErpErrorKind.Validation, PurchaseRequestErrorCodes.FieldRequired),
        [53102] = (ErpErrorKind.Conflict, PurchaseRequestErrorCodes.NotEditable),
        [53105] = (ErpErrorKind.Validation, PurchaseRequestErrorCodes.ApprovedQtyInvalid),
        [53107] = (ErpErrorKind.Conflict, "PURCH_NEED_LINE_UNCODED"),
        [53108] = (ErpErrorKind.Conflict, "PURCH_NEED_LINE_NO_SUPPLIER"),
        [53109] = (ErpErrorKind.Conflict, "PURCH_NEED_CALC_BUSY"),
        [53110] = (ErpErrorKind.Conflict, QuotationErrorCodes.RfqNoSuppliers),
        [53111] = (ErpErrorKind.Conflict, QuotationErrorCodes.SupplierNotInvited),
        [53112] = (ErpErrorKind.Conflict, QuotationErrorCodes.Duplicate),
        [53113] = (ErpErrorKind.Conflict, QuotationErrorCodes.Expired),
        [53114] = (ErpErrorKind.Validation, QuotationErrorCodes.ReasonRequired),
        [53115] = (ErpErrorKind.Conflict, QuotationErrorCodes.QtyExceeded),
        [53116] = (ErpErrorKind.Conflict, QuotationErrorCodes.LineUncoded),
        [53117] = (ErpErrorKind.Validation, QuotationErrorCodes.DueDateInvalid),
        [53118] = (ErpErrorKind.Conflict, QuotationErrorCodes.AwardLocked),
        [53801] = (ErpErrorKind.Conflict, "PURCH_PERFORMANCE_MONTH_FROZEN"),
        [53802] = (ErpErrorKind.Conflict, "PURCH_EVALUATION_DUPLICATE"),
        [53807] = (ErpErrorKind.Conflict, "PURCH_EVALUATION_NOT_EDITABLE"),
        [53808] = (ErpErrorKind.Conflict, "PURCH_EXCEPTION_LOG_IMMUTABLE"),
        [53811] = (ErpErrorKind.Conflict, "PURCH_EVALUATION_CRITERION_DUPLICATE"),
        [53106] = (ErpErrorKind.Validation, "PURCH_APPROVAL_RULE_INVALID"),
        [53201] = (ErpErrorKind.Conflict, "PURCH_ORDER_NOT_EDITABLE"),
        [53202] = (ErpErrorKind.Validation, "PURCH_ORDER_LINE_NO_VARIANT"),
        [53203] = (ErpErrorKind.Conflict, "PURCH_ORDER_NOT_APPROVED"),
        [53204] = (ErpErrorKind.Validation, "PURCH_ORDER_PRICE_REASON_REQUIRED"),
        [53205] = (ErpErrorKind.Conflict, "PURCH_ORDER_QTY_BELOW_LINKED"),
        [53206] = (ErpErrorKind.Conflict, "PURCH_ORDER_CANCEL_NOT_ALLOWED"),
        [53207] = (ErpErrorKind.Validation, "PURCH_ORDER_SCHEDULE_MISMATCH"),
        [53208] = (ErpErrorKind.Validation, "PURCH_ORDER_CONFIRMATION_INVALID"),
        [53209] = (ErpErrorKind.Conflict, "PURCH_ORDER_NO_RECIPIENT"),
        [53210] = (ErpErrorKind.Conflict, "PURCH_ORDER_HEADER_LOCKED"),
        [53211] = (ErpErrorKind.Conflict, "PURCH_ORDER_DIFFERENCES_PENDING"),
        [53212] = (ErpErrorKind.Conflict, "PURCH_ORDER_WAREHOUSE_INVALID"),
        [53213] = (ErpErrorKind.Conflict, "PURCH_ORDER_REAPPROVAL_PENDING"),
        [53301] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_NOT_EDITABLE"),
        [53302] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_WAREHOUSE_INVALID"),
        [53303] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_OVER_TOLERANCE"),
        [53304] = (ErpErrorKind.Validation, "PURCH_RECEIPT_TRACKING_INCOMPLETE"),
        [53305] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_COUNT_NOT_FINISHED"),
        [53306] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_DISCREPANCY_UNDECIDED"),
        [53307] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_COMMITTEE_REQUIRED"),
        [53310] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_REVERSAL_INVOICED"),
        [53311] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_REVERSAL_RETURNED"),
        [53312] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_SHELF_LIFE_SHORT"),
        [53313] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_EXCHANGE_RATE_MISSING"),
        [53315] = (ErpErrorKind.Validation, "PURCH_RECEIPT_DATE_INVALID"),
        [53316] = (ErpErrorKind.Conflict, "PURCH_DELIVERY_NOTE_DUPLICATE"),
        [53317] = (ErpErrorKind.Conflict, "PURCH_DELIVERY_NOTE_HAS_RECEIPT"),
        [53318] = (ErpErrorKind.Conflict, "PURCH_RETURN_TRACKING_MISMATCH"),
        [53319] = (ErpErrorKind.Conflict, "PURCH_RETURN_STOCK_INSUFFICIENT"),
        [53320] = (ErpErrorKind.Validation, "PURCH_RETURN_REASON_REQUIRED"),
        [53324] = (ErpErrorKind.Conflict, PurchaseReturnErrorCodes.ReturnHasCreditNote),
        [53325] = (ErpErrorKind.Conflict, "PURCH_RECEIPT_HAS_REBATE"),
        [53401] = (ErpErrorKind.Conflict, "PURCH_INVOICE_DUPLICATE"),
        [53403] = (ErpErrorKind.Conflict, "PURCH_INVOICE_NOT_EDITABLE"),
        [53404] = (ErpErrorKind.Validation, "PURCH_INVOICE_LINE_NO_VARIANT"),
        [53405] = (ErpErrorKind.Conflict, "PURCH_INVOICE_TOTAL_MISMATCH"),
        [53407] = (ErpErrorKind.Conflict, "PURCH_INVOICE_SUPPLIER_INVALID"),
        [53412] = (ErpErrorKind.Conflict, "PURCH_INVOICE_ADVANCE_EXCEEDED"),
        [53416] = (ErpErrorKind.Validation, "PURCH_INVOICE_DATE_INVALID"),
        [53419] = (ErpErrorKind.Forbidden, "PURCH_INVOICE_APPROVER_INVALID"),
        [53421] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceErrorCodes.HasCreditNote),
        [53422] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceErrorCodes.CreditInvoiceNotValidated),
        [53423] = (ErpErrorKind.Validation, Application.Invoices.InvoiceErrorCodes.CreditReasonRequired),
        [53428] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceErrorCodes.HasReturnedGoods),
        [53431] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceErrorCodes.AssetLineHasCreditNote),
        [53450] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceErrorCodes.AssetLineNotPending),
        [53651] = (ErpErrorKind.Conflict, ImportErrorCodes.MrnDuplicate),
        [53653] = (ErpErrorKind.Conflict, ImportErrorCodes.LineAlreadyDeclared),
        [53655] = (ErpErrorKind.Conflict, ImportErrorCodes.LandedCostConsumed),
        [53660] = (ErpErrorKind.Conflict, Application.Invoices.InvoiceTradeErrorCodes.ViesInvalid),
        [53667] = (ErpErrorKind.Conflict, ImportErrorCodes.LineKindInvalid),
    };
}
