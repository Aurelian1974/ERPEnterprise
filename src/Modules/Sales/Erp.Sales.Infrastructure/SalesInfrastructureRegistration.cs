using Erp.Core.Contracts;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Behaviors;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;
using Erp.Sales.Infrastructure.Pricing;
using Erp.Sales.Infrastructure.Quotes;
using Erp.Sales.Infrastructure.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Sales.Infrastructure;

public static class SalesInfrastructureRegistration
{
    /// <summary>
    /// Accesul la date al Vanzarilor, comportamentele tranzactiilor (V1 3.2) si codurile de eroare SQL ale modulului (52000–52999).
    /// Conexiunea si tranzactia sunt ale Nucleului.
    /// </summary>
    public static IServiceCollection AddSalesInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISqlErrorMap, SalesSqlErrors>();
        // Comportamentele se declara in cod si se inregistreaza ca singleton; Nucleul le aduna in catalog (3.6, regula 2).
        foreach (var behavior in SalesBehaviors.All)
        {
            services.AddSingleton<ITransactionBehavior>(behavior);
        }

        services.AddScoped<ISalesSettingsStore, SalesSettingsStore>();
        services.AddScoped<Application.Settings.IInvoicingNomenclatureStore, Settings.InvoicingNomenclatureStore>();
        services.AddScoped<ISalesDocumentSettingsStore, SalesDocumentSettingsStore>();
        services.AddScoped<ISalesSettingsProvider, SalesSettingsProvider>();
        services.AddScoped<ISalesNomenclatureStore, SalesNomenclatureStore>();
        services.AddScoped<ISalesAgentStore, SalesAgentStore>();
        services.AddScoped<ICustomerTermsStore, CustomerTermsStore>();
        services.AddScoped<ICustomerTermsProvider, CustomerTermsProvider>();
        services.AddScoped<IDeliveryPointStore, DeliveryPointStore>();
        services.AddScoped<ICustomerCatalogStore, CustomerCatalogStore>();
        services.AddScoped<ISalesCreditStore, SalesCreditStore>();
        services.AddScoped<ICreditCheck, CreditCheckService>();
        // Inlocuieste expunerea implicita 0 a Nucleului (pusa cu TryAdd), indiferent de ordinea inregistrarilor.
        services.Replace(ServiceDescriptor.Scoped<IPartnerExposureProvider, SalesPartnerExposure>());
        services.AddScoped<IPriceListStore, PriceListStore>();
        services.AddScoped<IPriceStore, PriceStore>();
        services.AddScoped<IPriceChangeStore, PriceChangeStore>();
        services.AddScoped<IDiscountStore, DiscountStore>();
        services.AddScoped<IRebateStore, RebateStore>();
        services.AddScoped<RebateSettler>();
        services.AddTransient<RebateJob>();
        services.AddScoped<Application.Analysis.ISalesAnalysisStore, Analysis.AnalysisStore>();
        services.AddScoped<Application.Analysis.ISalesCatalogReportStore, Analysis.CatalogReportStore>();
        // Rapoartele V7 programabile pe email (Nucleu A4.3): codul vizualizarii salvate e codul raportului.
        foreach (var code in Application.Analysis.SalesReportCodes.All)
        {
            services.AddScoped<IReportSource>(sp => new Application.Analysis.SalesReportSource(sp.GetRequiredService<MediatR.ISender>(), code));
        }
        services.AddScoped<Application.Analysis.ICommissionStore, Analysis.CommissionStore>();
        services.AddScoped<Application.Analysis.SalesAnalysisAccess>();
        services.AddScoped<Application.Analysis.CommissionRunner>();
        services.AddScoped<ISalesExceptionWriter, Application.Analysis.SalesExceptionWriter>();
        services.AddScoped<ICommissionQueries, Application.Analysis.CommissionQueries>();
        services.AddScoped<ICustomerSalesQueries, Application.Analysis.CustomerSalesQueries>();
        services.AddTransient<Analysis.SalesAnalysisJob>();
        services.AddScoped<Application.Orders.IDocumentPricingStore, DocumentPricingStore>();
        services.AddScoped<PriceEngine>();
        services.AddScoped<IPriceEngine>(sp => sp.GetRequiredService<PriceEngine>());
        services.AddScoped<IPriceListQueries, PriceListQueries>();
        services.AddTransient<PriceChangeApplyJob>();
        services.AddScoped<IQuoteStore, QuoteStore>();
        services.AddSingleton<IQuotePrinter, QuotePrinter>();
        services.AddScoped<QuoteBuilder>();
        services.AddScoped<Application.Orders.DraftPriceCheck>();
        services.AddScoped<QuoteReservations>();
        services.AddScoped<QuoteSender>();
        services.AddTransient<QuoteExpiryJob>();
        // Comanda (V3.2): store-ul, calculul, data promisa, rezervarea ferma, legaturile cu oferta, sursele de legaturi si cererea deschisa pentru alte module.
        services.AddScoped<Application.Orders.ISalesOrderStore, Orders.SalesOrderStore>();
        services.AddScoped<Application.Orders.OrderBuilder>();
        services.AddScoped<Application.Orders.OrderPromises>();
        services.AddScoped<Application.Orders.OrderRisk>();
        services.AddScoped<Application.Orders.OrderReservations>();
        services.AddScoped<Application.Orders.OrderLinks>();
        services.AddScoped<Application.Orders.CreditHoldRechecker>();
        services.AddScoped<ILinkableDocumentSource, Orders.QuoteLinkSource>();
        services.AddScoped<ILinkableDocumentSource, Orders.SalesOrderLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Orders.QuoteLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Orders.SalesOrderLinkSource>();
        services.AddScoped<Orders.SalesOrderDemand>();
        services.AddScoped<ISalesOrderDemand>(sp => sp.GetRequiredService<Orders.SalesOrderDemand>());
        services.AddScoped<ISalesOrderQueries>(sp => sp.GetRequiredService<Orders.SalesOrderDemand>());
        services.AddScoped<Erp.Inventory.Contracts.IProjectedFlowSource>(sp => sp.GetRequiredService<Orders.SalesOrderDemand>());
        services.AddTransient<Orders.ReserveHorizonJob>();
        // V3.3: aprobarea pe valoare, confirmarea comenzii (si trimiterea ei), proforma, prognoza incasarilor si importul comenzilor.
        services.AddScoped<Application.Approvals.ISalesApprovalStore, Approvals.SalesApprovalStore>();
        services.AddScoped<Application.Approvals.ApprovalPlanner>();
        services.AddScoped<Application.Orders.OrderConfirmer>();
        services.AddScoped<Application.Orders.OrderConfirmationSender>();
        services.AddScoped<Application.Orders.ISalesDocumentSendStore, Proformas.SalesDocumentSendStore>();
        services.AddSingleton<Application.Orders.IOrderPrinter, Orders.OrderPrinter>();
        services.AddScoped<Proformas.ProformaStore>();
        services.AddScoped<Application.Proformas.ISalesProformaStore>(sp => sp.GetRequiredService<Proformas.ProformaStore>());
        services.AddScoped<IProformaQueries>(sp => sp.GetRequiredService<Proformas.ProformaStore>());
        services.AddScoped<Application.Proformas.ProformaService>();
        services.AddSingleton<Application.Proformas.IProformaPrinter, Orders.ProformaPrinter>();
        services.AddSingleton<Application.Invoices.IInvoicePrinter, Invoices.InvoicePrinter>();
        services.AddScoped<Application.Invoices.InvoiceSender>();
        services.AddScoped<Application.EInvoices.EInvoiceSubmitter>();
        services.AddScoped<Application.EInvoices.EInvoiceResponses>();
        services.AddScoped<ISalesBacklogForecast, Proformas.SalesBacklogForecast>();
        services.AddScoped<Application.Imports.IOrderImportStore, Imports.OrderImportStore>();
        services.AddSingleton<Application.Imports.IOrderFileReader, Imports.OrderFileReader>();
        services.AddScoped<Application.Imports.ImportOrderWriter>();
        // V4.1: avizul (din comanda, fara comanda, stornarea), sursa lui de legaturi (REVERSE, INVOICE) si sincronizarea comenzilor livrate.
        services.AddScoped<Application.DeliveryNotes.IDeliveryNoteStore, DeliveryNotes.DeliveryNoteStore>();
        services.AddScoped<Application.DeliveryNotes.DeliveryNoteBuilder>();
        services.AddScoped<Application.DeliveryNotes.DeliveryOrderSync>();
        services.AddScoped<ILinkableDocumentSource, DeliveryNotes.DeliveryNoteLinkSource>();
        services.AddScoped<ITransactionUsageProbe, DeliveryNotes.DeliveryNoteLinkSource>();
        // V4.2: dispozitia de livrare, planul si vehiculele, e-Transport, confirmarea, consignatia, avizele nefacturate si setarile livrarii.
        services.AddScoped<IDeliveryNoteQueries>(sp => (DeliveryNotes.DeliveryNoteStore)sp.GetRequiredService<Application.DeliveryNotes.IDeliveryNoteStore>());
        services.AddScoped<Application.DeliveryNotes.DeliveryReversals>();
        services.AddScoped<Application.DeliveryNotes.DeliveryAutoClose>();
        services.AddScoped<Application.Settings.ISalesDeliverySettingsStore, Settings.SalesDeliverySettingsStore>();
        services.AddScoped<Application.Settings.DeliverySettingsReader>();
        services.AddScoped<Application.DeliveryOrders.IDeliveryOrderStore, DeliveryOrders.DeliveryOrderStore>();
        services.AddScoped<Application.DeliveryOrders.DeliveryOrderLines>();
        services.AddScoped<Application.DeliveryOrders.PickReservations>();
        services.AddScoped<Application.DeliveryOrders.DeliveryOrderClosing>();
        services.AddScoped<ILinkableDocumentSource, DeliveryOrders.DeliveryOrderLinkSource>();
        services.AddScoped<ITransactionUsageProbe, DeliveryOrders.DeliveryOrderLinkSource>();
        services.AddScoped<Application.ETransport.IETransportStore, DeliveryOrders.ETransportStore>();
        services.AddScoped<Application.ETransport.ETransportService>();
        services.TryAddSingleton<IETransportGateway, NotConfiguredETransportGateway>();
        services.AddScoped<Application.DeliveryPlans.IDeliveryPlanStore, DeliveryOrders.DeliveryPlanStore>();
        services.AddScoped<Application.DeliveryPlans.DeliveryPlanETransport>();
        services.AddScoped<Application.Consignment.IConsignmentStore, DeliveryOrders.ConsignmentStore>();
        services.AddScoped<Application.Consignment.ConsignmentStock>();
        // V5.1: factura (din avize, din comanda, fara sursa, cu livrare), validarea comuna a avizului si contarea facturii.
        services.AddScoped<Application.DeliveryNotes.DeliveryNoteValidation>();
        services.AddScoped<Invoices.InvoiceStore>();
        services.AddScoped<Application.Invoices.IInvoiceStore>(sp => sp.GetRequiredService<Invoices.InvoiceStore>());
        services.AddScoped<ISalesInvoiceQueries>(sp => sp.GetRequiredService<Invoices.InvoiceStore>());
        services.AddScoped<Application.Invoices.InvoiceBuilder>();
        services.AddScoped<Application.Invoices.AssetSaleInvoicing>();
        services.AddScoped<Application.Invoices.AssetSaleScope>();
        services.AddScoped<ILinkableDocumentSource, Invoices.InvoiceLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Invoices.InvoiceLinkSource>();
        // V5.2: avansul si regularizarea, facturarea in masa, planurile recurente, factura de consignatie.
        services.AddScoped<Application.Invoices.ConsignmentIssue>();
        services.AddScoped<Application.Invoices.IMassInvoicingStore, Invoices.MassInvoicingStore>();
        services.AddScoped<Application.Invoices.MassInvoicingPreviewer>();
        services.AddScoped<Application.Invoices.MassInvoicingRunner>();
        services.AddScoped<Application.BillingPlans.IBillingPlanStore, BillingPlans.BillingPlanStore>();
        services.AddScoped<Application.Invoices.IPenaltyInvoiceStore, Invoices.PenaltyInvoiceStore>();
        services.AddScoped<Application.Invoices.PenaltyInvoices>();
        // Soldurile F3 pe portofoliul agentului (F3 8): inlocuieste implementarea implicita a Finantelor, indiferent de ordinea inregistrarii.
        services.RemoveAll<Erp.Finance.Contracts.Settlement.IPartnerVisibility>();
        services.AddScoped<Erp.Finance.Contracts.Settlement.IPartnerVisibility, Customers.SalesPartnerVisibility>();
        services.AddScoped<Application.BillingPlans.BillingPlansRunner>();
        services.AddScoped<Application.BillingPlans.IConsumerPriceIndexStore, BillingPlans.ConsumerPriceIndexStore>();
        services.AddScoped<IBillingPlanForecast, Application.BillingPlans.BillingPlanForecastService>();
        services.AddTransient<BillingPlans.BillingPlansDueJob>();
        services.AddTransient<Invoices.MassInvoicingJob>();
        // V5.3: e-Factura emisa (XML-ul UBL CIUS-RO, incercarile, raspunsurile, corectia); portul fara transmitere pana la Integrari 02.14.
        services.AddScoped<Application.EInvoices.IEInvoiceStore, EInvoices.EInvoiceStore>();
        services.TryAddSingleton<IEInvoiceGateway, EInvoices.ManualEInvoiceGateway>();
        // Validarea ANAF a XML-ului (02.14 I4): Integrarile o inlocuiesc; fara ele, „Valideaza la ANAF” raspunde ca serviciul e indisponibil.
        services.TryAddScoped<Erp.Integrations.Contracts.IEInvoiceXmlTools, EInvoices.UnavailableEInvoiceXmlTools>();
        services.AddTransient<EInvoices.EInvoiceLateJob>();
        services.AddScoped<Application.Settings.ISalesInvoicingSettingsStore, Settings.SalesInvoicingSettingsStore>();
        // V6.1: returul de la client (receptia, deciziile de calitate, politica de retur) si notele de credit (storno, retur, reduceri, aprobare).
        services.AddScoped<Returns.CustomerReturnStore>();
        services.AddScoped<Application.Returns.ICustomerReturnStore>(sp => sp.GetRequiredService<Returns.CustomerReturnStore>());
        services.AddScoped<ICustomerReturnQueries>(sp => sp.GetRequiredService<Returns.CustomerReturnStore>());
        services.AddScoped<Application.Returns.ReturnProcessing>();
        services.AddScoped<Application.Credits.ICreditNoteStore, Returns.CreditNoteStore>();
        services.AddScoped<Application.Credits.CreditNoteBuilder>();
        services.AddScoped<Application.Credits.CreditNoteValidation>();
        services.AddScoped<Application.Credits.Reinvoicing>();
        return services;
    }
}

/// <summary>
/// Codurile THROW ale Vanzarilor (02.03, V1 7): plaja 52000–52999, impartita pe parti (V1 52000–52099, V2 52100–52199, V3 52200–52349,
/// V4 52350–52499, V5 52500–52699, V6 52700–52799, V7 52800–52899). 52001–52016 sunt cele din V1 7; 52017–52021 sunt adaugate la implementarea V1.1
/// (concurenta, referinta invalida, date invalide, inexistent, cod duplicat). 52101–52120 sunt ale preturilor (V2 7); V2.1 le foloseste pe cele
/// ale listelor si modificarilor, iar 52109–52115 si 52117 vin cu discounturile si aprobarile (V2.2). 52200–52225 sunt ale ofertelor si
/// comenzilor (V3 7); 52226 (linie de oferta fara pret la iesirea din ciorna) e adaugat la implementarea V3.1, iar 52227 (nivelul aprobatorului nu acopera
/// documentul) la V3.3.
/// </summary>
public sealed class SalesSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [52001] = (ErpErrorKind.Conflict, "SALES_PARTNER_NOT_CUSTOMER"),
        [52002] = (ErpErrorKind.Conflict, "SALES_CUSTOMER_ITEM_DUPLICATE"),
        [52003] = (ErpErrorKind.Validation, "SALES_UOM_NOT_IN_ITEM_SET"),
        [52004] = (ErpErrorKind.Conflict, "SALES_CUSTOMER_BLOCKED"),
        [52005] = (ErpErrorKind.Conflict, "SALES_CREDIT_LIMIT_EXCEEDED"),
        [52006] = (ErpErrorKind.Conflict, "SALES_CREDIT_OVERDUE"),
        [52007] = (ErpErrorKind.Conflict, "SALES_CREDIT_RELEASE_INVALID"),
        [52008] = (ErpErrorKind.Validation, "SALES_PAYER_INVALID"),
        [52009] = (ErpErrorKind.Validation, "SALES_DELIVERY_POINT_INVALID"),
        [52010] = (ErpErrorKind.Conflict, "SALES_AGENT_PRIMARY_DUPLICATE"),
        [52011] = (ErpErrorKind.Validation, "SALES_SETTINGS_INVALID"),
        [52012] = (ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION"),
        [52013] = (ErpErrorKind.Validation, "SALES_REASON_REQUIRED"),
        [52014] = (ErpErrorKind.Conflict, "SALES_CODE_LOCKED"),
        [52015] = (ErpErrorKind.Conflict, "SALES_STOCK_ITEM_NOT_ALLOWED"),
        [52016] = (ErpErrorKind.Conflict, "SALES_DELIVERY_ALREADY_INVOICED"),
        [52017] = (ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT"),
        [52018] = (ErpErrorKind.Validation, "SALES_INVALID_REFERENCE"),
        [52019] = (ErpErrorKind.Validation, "SALES_INVALID_DATA"),
        [52020] = (ErpErrorKind.NotFound, "SALES_NOT_FOUND"),
        [52021] = (ErpErrorKind.Conflict, "SALES_CODE_DUPLICATE"),
        [52101] = (ErpErrorKind.Conflict, "SALES_PRICE_LINE_DUPLICATE"),
        [52102] = (ErpErrorKind.Validation, "SALES_PRICELIST_PARENT_INVALID"),
        [52103] = (ErpErrorKind.Validation, "SALES_PRICELIST_PARENT_MISMATCH"),
        [52104] = (ErpErrorKind.Validation, "SALES_PRICE_TARGET_INVALID"),
        [52105] = (ErpErrorKind.Conflict, "SALES_PRICE_LINE_IN_EFFECT"),
        [52106] = (ErpErrorKind.Conflict, "SALES_PRICE_MISSING"),
        [52107] = (ErpErrorKind.Validation, "SALES_RETAIL_LIST_INVALID"),
        [52108] = (ErpErrorKind.Conflict, "SALES_PRICE_CHANGE_INVALID"),
        [52109] = (ErpErrorKind.Validation, "SALES_DISCOUNT_RULE_INVALID"),
        [52110] = (ErpErrorKind.Forbidden, "SALES_DISCOUNT_NOT_ALLOWED"),
        [52111] = (ErpErrorKind.Conflict, "SALES_DISCOUNT_MANDATORY"),
        [52112] = (ErpErrorKind.Conflict, "SALES_DISCOUNT_OVER_LIMIT"),
        [52113] = (ErpErrorKind.Conflict, "SALES_PRICE_BELOW_MARGIN"),
        [52114] = (ErpErrorKind.Conflict, "SALES_PRICE_BELOW_COST"),
        [52115] = (ErpErrorKind.Conflict, "SALES_PRICE_APPROVAL_PENDING"),
        [52116] = (ErpErrorKind.Forbidden, "SALES_APPROVAL_SELF"),
        [52117] = (ErpErrorKind.Validation, "SALES_REBATE_INVALID"),
        [52118] = (ErpErrorKind.Conflict, "SALES_PRICELIST_IN_USE"),
        [52119] = (ErpErrorKind.Conflict, "SALES_PRICE_TEMP_OVERLAP"),
        [52120] = (ErpErrorKind.Conflict, "SALES_PARTNER_PRICELIST_INVALID"),
        [52200] = (ErpErrorKind.Conflict, "SALES_QUOTE_EXPIRED"),
        [52201] = (ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED"),
        [52202] = (ErpErrorKind.Validation, "SALES_VARIANT_NOT_SELLABLE"),
        [52203] = (ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID"),
        [52204] = (ErpErrorKind.Validation, "SALES_QUOTE_LOST_REASON"),
        [52205] = (ErpErrorKind.Validation, "SALES_QUOTE_VALIDITY_INVALID"),
        [52206] = (ErpErrorKind.Conflict, "SALES_QUOTE_STATE_FOR_ORDER"),
        [52207] = (ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_REQUIRED"),
        [52208] = (ErpErrorKind.Conflict, "SALES_CUSTOMER_REF_DUPLICATE"),
        [52209] = (ErpErrorKind.Validation, "SALES_CONTACT_INVALID"),
        [52210] = (ErpErrorKind.Validation, "SALES_REQUESTED_DATE_INVALID"),
        [52211] = (ErpErrorKind.Validation, "SALES_WAREHOUSE_INVALID"),
        [52212] = (ErpErrorKind.Conflict, "SALES_IMPORT_UNRESOLVED"),
        [52213] = (ErpErrorKind.Validation, "SALES_SCHEDULE_QTY_MISMATCH"),
        [52214] = (ErpErrorKind.Conflict, "SALES_ORDER_KEY_LOCKED"),
        [52215] = (ErpErrorKind.Conflict, "SALES_LINE_BELOW_DOWNSTREAM"),
        [52216] = (ErpErrorKind.Conflict, "SALES_ORDER_HAS_DOWNSTREAM"),
        [52217] = (ErpErrorKind.Validation, "SALES_ALTERNATIVE_MULTIPLE"),
        [52218] = (ErpErrorKind.Forbidden, "SALES_PROMISE_TOO_EARLY"),
        [52219] = (ErpErrorKind.Conflict, "SALES_PROFORMA_OVER_SOURCE"),
        [52220] = (ErpErrorKind.Conflict, "SALES_PROFORMA_ISSUED"),
        [52221] = (ErpErrorKind.Conflict, "SALES_PROFORMA_HAS_PAYMENTS"),
        [52222] = (ErpErrorKind.Conflict, "SALES_ORDER_ADVANCE_HOLD"),
        [52223] = (ErpErrorKind.Validation, "SALES_REVISION_REASON"),
        [52224] = (ErpErrorKind.Forbidden, "SALES_TENTATIVE_NOT_ALLOWED"),
        [52225] = (ErpErrorKind.Validation, "SALES_IMPORT_PROFILE_INVALID"),
        [52226] = (ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING"),
        [52227] = (ErpErrorKind.Forbidden, "SALES_APPROVAL_LEVEL"),
        [52350] = (ErpErrorKind.Validation, "SALES_DO_WAREHOUSE_MIXED"),
        [52351] = (ErpErrorKind.Conflict, "SALES_DO_LOCKED"),
        [52352] = (ErpErrorKind.Conflict, "SALES_DELIVERY_OVER_PICKED"),
        [52353] = (ErpErrorKind.Validation, "SALES_PICK_DIFFERENCE_REASON"),
        [52354] = (ErpErrorKind.Validation, "SALES_DN_MIXED_CUSTOMERS"),
        [52355] = (ErpErrorKind.Validation, "SALES_DN_TRANSPORT_DATA"),
        [52358] = (ErpErrorKind.Conflict, "SALES_CUSTOMER_ITEM_CODE_MISSING"),
        [52359] = (ErpErrorKind.Conflict, "SALES_DN_VALIDATED_LOCKED"),
        [52360] = (ErpErrorKind.Conflict, "SALES_DN_NOT_DISPATCHABLE"),
        [52361] = (ErpErrorKind.Validation, "SALES_CONSIGNMENT_WAREHOUSE_INVALID"),
        [52362] = (ErpErrorKind.Conflict, "SALES_CONSIGNMENT_OVER_STOCK"),
        [52363] = (ErpErrorKind.Validation, "SALES_RECEIVED_OVER_DELIVERED"),
        [52364] = (ErpErrorKind.Conflict, "SALES_REFUSAL_AFTER_INVOICE"),
        [52365] = (ErpErrorKind.Conflict, "SALES_PLAN_VEHICLE_BUSY"),
        [52366] = (ErpErrorKind.Conflict, "SALES_PLAN_OVER_CAPACITY"),
        [52367] = (ErpErrorKind.Conflict, "SALES_POD_REQUIRED"),
        // V5 (V5 7): factura, avansul, plafonul de numerar, planurile, e-Factura.
        [52500] = (ErpErrorKind.Validation, "SALES_INV_MIXED_SOURCES"),
        [52501] = (ErpErrorKind.Validation, "SALES_INV_MIXED_MONTHS"),
        [52502] = (ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED"),
        [52503] = (ErpErrorKind.Conflict, "SALES_INV_DATE_BEFORE_LAST"),
        [52504] = (ErpErrorKind.Conflict, "SALES_INV_LOCKED"),
        [52505] = (ErpErrorKind.Conflict, "SALES_INV_PERIOD_CLOSED"),
        [52506] = (ErpErrorKind.Validation, "SALES_INV_VAT_MENTION_MISSING"),
        [52507] = (ErpErrorKind.Conflict, "SALES_INV_VIES_INVALID"),
        [52508] = (ErpErrorKind.Validation, "SALES_INV_BUYER_ID_MISSING"),
        [52509] = (ErpErrorKind.Validation, "SALES_INV_NONSTOCK_ONLY"),
        [52510] = (ErpErrorKind.Conflict, "SALES_INV_PRICE_CHANGED"),
        [52511] = (ErpErrorKind.Validation, "SALES_INV_DUE_SPLIT"),
        [52512] = (ErpErrorKind.Conflict, "SALES_INV_AUTHORITY_TERM"),
        [52513] = (ErpErrorKind.Conflict, "SALES_INV_POD_REQUIRED"),
        [52520] = (ErpErrorKind.Conflict, "SALES_ADVANCE_OVER_BALANCE"),
        [52521] = (ErpErrorKind.Validation, "SALES_ADVANCE_CURRENCY"),
        [52522] = (ErpErrorKind.Conflict, "SALES_ADVANCE_NOT_COLLECTED"),
        [52530] = (ErpErrorKind.Conflict, "SALES_CASH_LIMIT"),
        [52540] = (ErpErrorKind.Conflict, "SALES_BILLING_PERIOD_BILLED"),
        [52541] = (ErpErrorKind.Validation, "SALES_BILLING_PLAN_STOCK_ITEM"),
        [52550] = (ErpErrorKind.Conflict, "SALES_EINV_NOT_CORRECTABLE"),
        [52551] = (ErpErrorKind.Conflict, "SALES_EINV_ALREADY_VALID"),
        [52560] = (ErpErrorKind.Validation, "SALES_EINV_RULE_INVALID"),
        [52561] = (ErpErrorKind.NotFound, "SALES_EINV_RULE_NOT_FOUND"),
        [52562] = (ErpErrorKind.Conflict, "SALES_EINV_RULE_DUPLICATE"),
        [52563] = (ErpErrorKind.Conflict, "SALES_EINV_RULE_SYSTEM"),
        [52564] = (ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT"),
        [52570] = (ErpErrorKind.Validation, "SALES_PAYMENT_TEMPLATE_INVALID"),
        [52571] = (ErpErrorKind.NotFound, "SALES_PAYMENT_TEMPLATE_NOT_FOUND"),
        [52572] = (ErpErrorKind.Conflict, "SALES_PAYMENT_TEMPLATE_DUPLICATE"),
        [52573] = (ErpErrorKind.Conflict, "SALES_PAYMENT_TEMPLATE_SYSTEM"),
        [52574] = (ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT"),
        [52700] = (ErpErrorKind.Conflict, "SALES_RET_SOURCE_INVALID"),
        [52701] = (ErpErrorKind.Conflict, "SALES_RET_OVER_DELIVERED"),
        [52702] = (ErpErrorKind.Forbidden, "SALES_RET_MANUAL_RIGHT"),
        [52703] = (ErpErrorKind.Conflict, "SALES_RET_POLICY_DAYS"),
        [52704] = (ErpErrorKind.Conflict, "SALES_RET_REASON_NOT_ALLOWED"),
        [52705] = (ErpErrorKind.Conflict, "SALES_RET_LOT_NOT_DELIVERED"),
        [52706] = (ErpErrorKind.Conflict, "SALES_RET_APPROVAL_EXPIRED"),
        [52710] = (ErpErrorKind.Conflict, "SALES_RET_LOCKED"),
        [52711] = (ErpErrorKind.Conflict, "SALES_RET_DISPOSITION_PENDING"),
        [52712] = (ErpErrorKind.Validation, "SALES_RET_DISPOSITION_QTY"),
        [52720] = (ErpErrorKind.Conflict, "SALES_CREDIT_OVER_INVOICED"),
        [52721] = (ErpErrorKind.Validation, "SALES_CREDIT_MIXED_CUSTOMERS"),
        [52722] = (ErpErrorKind.Validation, "SALES_CREDIT_VAT_CHANGED"),
        [52723] = (ErpErrorKind.Conflict, "SALES_CREDIT_APPROVAL_REQUIRED"),
        [52724] = (ErpErrorKind.Conflict, "SALES_CREDIT_SELF_APPROVAL"),
        [52725] = (ErpErrorKind.Validation, "SALES_CREDIT_REFERENCE_MISSING"),
        [52730] = (ErpErrorKind.Conflict, "SALES_REBATE_PERIOD_OPEN"),
        [52731] = (ErpErrorKind.Conflict, "SALES_REBATE_ALREADY_SETTLED"),
        [52740] = (ErpErrorKind.Conflict, "SALES_SGR_OVER_DELIVERED"),
        [52800] = (ErpErrorKind.Conflict, "SALES_FACT_ALREADY_WRITTEN"),
        [52801] = (ErpErrorKind.Conflict, "SALES_FACT_PERIOD_FINAL"),
        [52802] = (ErpErrorKind.Forbidden, "SALES_REASSIGN_RIGHT"),
        [52803] = (ErpErrorKind.Conflict, "SALES_EXCEPTION_LOG_IMMUTABLE"),
        [52810] = (ErpErrorKind.Conflict, "SALES_TARGET_DUPLICATE"),
        [52811] = (ErpErrorKind.Validation, "SALES_TARGET_INVALID"),
        [52820] = (ErpErrorKind.Conflict, "SALES_COMMISSION_STATEMENT_LOCKED"),
        [52821] = (ErpErrorKind.Conflict, "SALES_COMMISSION_SCHEME_IN_USE"),
        [52822] = (ErpErrorKind.Conflict, "SALES_COMMISSION_PERIOD_OPEN"),
        [52823] = (ErpErrorKind.Conflict, "SALES_COMMISSION_SELF_APPROVAL"),
        [52824] = (ErpErrorKind.Validation, "SALES_COMMISSION_SCHEME_INVALID"),
    };
}
