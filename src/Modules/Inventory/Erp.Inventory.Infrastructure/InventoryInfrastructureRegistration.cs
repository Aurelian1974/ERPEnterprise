using Erp.Core.Contracts;
using Erp.Inventory.Application.Settings;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Infrastructure.Warehouses;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Inventory.Infrastructure;

public static class InventoryInfrastructureRegistration
{
    /// <summary>Accesul la date al Stocurilor si codurile de eroare SQL ale modulului (54000–54999). Conexiunea si tranzactia sunt ale Nucleului.</summary>
    public static IServiceCollection AddInventoryInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISqlErrorMap, InventorySqlErrors>();
        services.AddScoped<IWarehouseStore, WarehouseStore>();
        // Bonul de consum pe investitia in curs (02.15 M2.5b): sursa INC-BC si liniile citite de Mijloace fixe.
        services.AddScoped<Erp.Core.Contracts.ILinkableDocumentSource, Documents.ConsumptionLinkSource>();
        services.AddScoped<Contracts.IConstructionStockIssueReader, Documents.ConstructionStockIssueReader>();
        // Materialele recuperate la casarea mijloacelor fixe (02.15 M5.2): intrarea NIR-REC si stornarea ei, in tranzactia casarii.
        services.AddScoped<Contracts.IRecoveredMaterialIntakePort, Application.Documents.RecoveredMaterialIntakePort>();
        services.AddScoped<IStockSettingsStore, StockSettingsStore>();
        services.AddScoped<IStockCompanySetup, StockCompanySetup>();
        services.AddScoped<IWarehouseKeeperStore, WarehouseKeeperStore>();
        services.AddScoped<IDepotStore, DepotStore>();
        services.AddScoped<Contracts.IWarehouseLookup, WarehouseLookup>();
        // Unificarea articolelor (02.01, 5, D6; N5.3): refuzata cu stoc sau rezervari.
        services.AddScoped<Erp.Core.Contracts.IMergeCheck, Items.ItemMergeCheck>();
        services.AddScoped<Contracts.IRetailPriceReader, RetailPriceReader>();
        services.AddScoped<Contracts.IStockCostReader, StockCostReader>();
        services.AddScoped<Application.Movements.IStockMovementStore, Movements.StockMovementStore>();
        services.AddScoped<Application.Movements.StockLedger>();
        services.AddScoped<Application.Movements.ICostRecalcStore, Movements.CostRecalcStore>();
        services.AddScoped<Application.Movements.CostRecalculator>();
        services.AddTransient<Movements.CostRecalcJob>();
        services.AddScoped<Application.Costing.ILandedCostStore, Costing.LandedCostStore>();
        services.AddScoped<Application.Costing.LandedCostService>();
        services.AddScoped<Application.Costing.IRetailValuationStore, Costing.RetailValuationStore>();
        services.AddScoped<Application.Costing.IValuationViewStore, Costing.ValuationViewStore>();
        services.AddScoped<Application.Lots.ILotStore, Lots.LotStore>();
        services.AddScoped<Application.Lots.LotService>();
        services.AddScoped<Application.Lots.ISerialStore, Lots.SerialStore>();
        services.AddScoped<Application.Lots.ILotDocumentStore, Lots.LotDocumentStore>();
        services.AddScoped<Application.Reservations.IReservationStore, Reservations.ReservationStore>();
        services.AddScoped<Application.Reservations.ReservationService>();
        services.AddScoped<Application.Reservations.IReservationQueries, Reservations.ReservationQueries>();
        services.AddTransient<Reservations.ReservationExpiryJob>();
        services.AddScoped<Application.Reservations.IAvailabilityStore, Reservations.AvailabilityStore>();
        services.AddScoped<Application.Reservations.ProjectedAvailabilityService>();
        services.AddTransient<Reservations.AvailabilityPublishJob>();
        services.AddSingleton<Contracts.IGs1BarcodeParser, Domain.Lots.Gs1BarcodeParser>();
        services.AddTransient<Lots.LotExpiryJob>();
        services.AddTransient<Warehouses.KeeperLeavingJob>();
        // Lista de inchidere si concordanta C3 (S3 3.5–3.7): pasii Stocurilor si evidenta operativa a stocului.
        foreach (var (code, severity, allowOverride, ok, fail) in Costing.StockCloseCheck.Shipped)
        {
            services.AddScoped<Finance.Contracts.Periods.IPeriodCloseCheck>(sp => new Costing.StockCloseCheck(sp.GetRequiredService<IDbSession>(), code, severity,
                allowOverride, ok, fail));
        }

        services.AddScoped<Finance.Contracts.Periods.ISubledgerBalanceProvider, Costing.StockSubledgerBalanceProvider>();
        services.AddScoped<Application.Documents.IStockDocumentStore, Documents.StockDocumentStore>();
        services.AddScoped<Application.Documents.TransferService>();
        services.AddScoped<Application.Movements.IStockMovementQueries, Movements.StockMovementQueries>();
        services.AddScoped<Application.Movements.IStockVariantSearch, Movements.StockVariantSearch>();
        // Portul de stoc al Nucleului (02.05, S2 6): Stocurile inlocuiesc implementarea goala.
        services.Replace(ServiceDescriptor.Scoped<IStockLedger>(sp => sp.GetRequiredService<Application.Movements.StockLedger>()));
        services.AddScoped<Application.Items.IItemStockSettingsStore, Items.ItemStockSettingsStore>();
        services.AddScoped<Contracts.IStockPolicyProvider, Items.StockPolicyProvider>();
        // Inventarele (02.05, S6); portul de citire al Nucleului (IInventoryCountQuery) inlocuieste implementarea goala.
        services.AddScoped<Counting.InventoryCountStore>();
        services.AddScoped<Application.Counting.IInventoryCountStore>(sp => sp.GetRequiredService<Counting.InventoryCountStore>());
        services.Replace(ServiceDescriptor.Scoped<IInventoryCountQuery>(sp => sp.GetRequiredService<Counting.InventoryCountStore>()));
        services.AddScoped<Application.Counting.IInventorySettlementStore, Counting.InventorySettlementStore>();
        services.AddScoped<Application.Counting.IInventoryFinalizeStore, Counting.InventoryFinalizeStore>();
        services.AddScoped<Application.Counting.IInventoryTerminalStore, Counting.InventoryTerminalStore>();
        services.AddSingleton<Application.Counting.IInventoryCountPrinter, Counting.InventoryCountPrinter>();
        services.AddScoped<Application.Reports.IStockReportStore, Reports.StockReportStore>();
        // Concordanta stoc–contabilitate (S7 3.3); portul de citire al Nucleului (IStockReportQuery) inlocuieste implementarea goala.
        services.AddScoped<Application.Reports.IStockReconciliationStore, Reports.StockReconciliationStore>();
        services.AddScoped<Application.Reports.StockReconciliationService>();
        services.Replace(ServiceDescriptor.Scoped<IStockReportQuery, Reports.StockReportQuery>());
        services.Replace(ServiceDescriptor.Scoped<IStockValuationQuery, Reports.StockValuationQuery>());
        services.AddTransient<Reports.StockReconciliationJob>();
        services.AddScoped<Application.Reports.IStockAnalysisStore, Reports.StockAnalysisStore>();
        return services;
    }
}

/// <summary>
/// Codurile THROW ale Stocurilor (02.05, S1 7): plaja 54000–54999, impartita pe parti (S1 54000–54099, S2 54100–54299, S3 54300–54449,
/// S4 54450–54549, S5 54550–54649, S6 54650–54799, S7 54800–54899). 54018–54023 si 54118–54119 sunt adaugate la implementare.
/// </summary>
public sealed class InventorySqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [54001] = (ErpErrorKind.NotFound, "INV_WAREHOUSE_NOT_FOUND"),
        [54002] = (ErpErrorKind.Conflict, "INV_WAREHOUSE_CODE_EXISTS"),
        [54003] = (ErpErrorKind.Validation, "INV_WAREHOUSE_LOCATION_INVALID"),
        [54004] = (ErpErrorKind.Conflict, "INV_WAREHOUSE_LOCKED_FIELD"),
        [54005] = (ErpErrorKind.Conflict, "INV_WAREHOUSE_BLOCKED"),
        [54006] = (ErpErrorKind.Conflict, "INV_WAREHOUSE_NOT_EMPTY"),
        [54007] = (ErpErrorKind.Validation, "INV_WAREHOUSE_RETAIL_PRICELIST_REQUIRED"),
        [54008] = (ErpErrorKind.Validation, "INV_RETAIL_PRICE_MISSING"),
        [54009] = (ErpErrorKind.Conflict, "INV_KEEPER_OVERLAP"),
        [54010] = (ErpErrorKind.Conflict, "INV_TRACKING_CHANGE_WITH_STOCK"),
        [54011] = (ErpErrorKind.Conflict, "INV_VALUATION_CHANGE_INVALID"),
        [54012] = (ErpErrorKind.Validation, "INV_NEGATIVE_POLICY_NOT_ALLOWED"),
        [54013] = (ErpErrorKind.Conflict, "INV_HANDOVER_COUNT_REQUIRED"),
        [54014] = (ErpErrorKind.Conflict, "INV_CONCURRENCY_CONFLICT"),
        [54015] = (ErpErrorKind.Validation, "INV_SPECIFIC_ID_REQUIRES_TRACKING"),
        [54016] = (ErpErrorKind.Conflict, "INV_STOCK_LEVEL_CHANGE_WITH_STOCK"),
        [54017] = (ErpErrorKind.Validation, "INV_DEPOT_LOCATION_INVALID"),
        [54018] = (ErpErrorKind.Validation, "INV_INVALID_REFERENCE"),
        [54019] = (ErpErrorKind.Conflict, "INV_HANDOVER_IN_PROGRESS"),
        [54020] = (ErpErrorKind.Conflict, "INV_HANDOVER_NOT_OPEN"),
        [54021] = (ErpErrorKind.Conflict, "INV_ITEM_WAREHOUSE_SETTINGS_EXISTS"),
        [54022] = (ErpErrorKind.Conflict, "INV_DEPOT_CODE_EXISTS"),
        [54023] = (ErpErrorKind.NotFound, "INV_DEPOT_NOT_FOUND"),
        [54101] = (ErpErrorKind.Conflict, "INV_STOCK_INSUFFICIENT"),
        [54102] = (ErpErrorKind.Conflict, "INV_SOURCE_ALREADY_POSTED"),
        [54103] = (ErpErrorKind.Forbidden, "INV_BACKDATE_NOT_ALLOWED"),
        [54104] = (ErpErrorKind.Validation, "INV_LINE_QTY_INVALID"),
        [54105] = (ErpErrorKind.Validation, "INV_VARIANT_NOT_STOCKABLE"),
        [54106] = (ErpErrorKind.Validation, "INV_WAREHOUSE_PAIR_INVALID"),
        [54107] = (ErpErrorKind.Conflict, "INV_TRANSFER_MODE_MISMATCH"),
        [54108] = (ErpErrorKind.Validation, "INV_TRANSIT_DIRECT_USE"),
        [54109] = (ErpErrorKind.Validation, "INV_RECEIPT_EXCEEDS_SHIPMENT"),
        [54110] = (ErpErrorKind.Validation, "INV_REASON_REQUIRED"),
        [54111] = (ErpErrorKind.Validation, "INV_ATTACHMENT_REQUIRED"),
        [54112] = (ErpErrorKind.Conflict, "INV_APPROVAL_REQUIRED"),
        [54113] = (ErpErrorKind.Forbidden, "INV_APPROVER_IS_AUTHOR"),
        [54114] = (ErpErrorKind.Conflict, "INV_REVERSAL_INVALID"),
        [54115] = (ErpErrorKind.Validation, "INV_COST_CENTER_REQUIRED"),
        [54116] = (ErpErrorKind.Validation, "INV_CUSTODY_MISUSE"),
        [54117] = (ErpErrorKind.Conflict, "INV_DOCUMENT_CONCURRENCY"),
        [54118] = (ErpErrorKind.Conflict, "INV_DOCUMENT_NOT_DRAFT"),
        [54119] = (ErpErrorKind.Validation, "INV_UNIT_COST_REQUIRED"),
        [54199] = (ErpErrorKind.Conflict, "INV_MOVEMENT_IMMUTABLE"),
        [54302] = (ErpErrorKind.Conflict, "INV_COST_REVERSAL_LAYER_CONSUMED"),
        [54303] = (ErpErrorKind.Validation, "INV_LANDED_COST_TARGET_INVALID"),
        [54304] = (ErpErrorKind.Validation, "INV_LANDED_COST_ALLOCATION_MISMATCH"),
        [54307] = (ErpErrorKind.Conflict, "INV_RETAIL_DISCHARGE_EXISTS"),
        [54308] = (ErpErrorKind.Conflict, "INV_RECALC_PENDING"),
        [54451] = (ErpErrorKind.Validation, "INV_LOT_EXPIRY_REQUIRED"),
        [54452] = (ErpErrorKind.Conflict, "INV_LOT_EXPIRY_MISMATCH"),
        [54453] = (ErpErrorKind.Validation, "INV_LOT_REQUIRED"),
        [54454] = (ErpErrorKind.NotFound, "INV_LOT_NOT_FOUND"),
        [54455] = (ErpErrorKind.Conflict, "INV_LOT_INSUFFICIENT_QTY"),
        [54456] = (ErpErrorKind.Conflict, "INV_LOT_STATUS_FORBIDS_ISSUE"),
        [54457] = (ErpErrorKind.Conflict, "INV_LOT_EXPIRED"),
        [54458] = (ErpErrorKind.Conflict, "INV_LOT_SHELF_LIFE_TOO_SHORT"),
        [54459] = (ErpErrorKind.Validation, "INV_LOT_OVERRIDE_REASON_REQUIRED"),
        [54460] = (ErpErrorKind.Validation, "INV_SERIAL_REQUIRED"),
        [54461] = (ErpErrorKind.Conflict, "INV_SERIAL_NOT_IN_STOCK"),
        [54462] = (ErpErrorKind.Conflict, "INV_SERIAL_STATUS_INVALID"),
        [54463] = (ErpErrorKind.Conflict, "INV_SERIAL_DUPLICATE"),
        [54464] = (ErpErrorKind.Conflict, "INV_LOT_STATUS_TRANSITION_INVALID"),
        [54465] = (ErpErrorKind.Validation, "INV_LOT_CHANGE_VARIANT_MISMATCH"),
        [54466] = (ErpErrorKind.Conflict, "INV_RECALL_OPEN_STOCK"),
        [54467] = (ErpErrorKind.Conflict, "INV_UNIDENTIFIED_LOT_OPEN"),
        [54471] = (ErpErrorKind.Validation, "INV_SERIAL_IDENTIFIER_INVALID"),
        [54472] = (ErpErrorKind.Conflict, "INV_SERIAL_IDENTIFIER_DUPLICATE"),
        [54473] = (ErpErrorKind.Validation, "INV_SERIAL_IDENTIFIER_REQUIRED"),
        [54474] = (ErpErrorKind.Validation, "INV_LOT_NOT_TRACKED"),
        [54551] = (ErpErrorKind.Conflict, "INV_RESERVATION_EXCEEDS_AVAILABLE"),
        [54552] = (ErpErrorKind.Conflict, "INV_ISSUE_TAKES_RESERVED_STOCK"),
        [54553] = (ErpErrorKind.Validation, "INV_RESERVATION_WAREHOUSE_INVALID"),
        [54554] = (ErpErrorKind.Conflict, "INV_RESERVATION_LOT_UNAVAILABLE"),
        [54555] = (ErpErrorKind.NotFound, "INV_RESERVATION_NOT_FOUND"),
        [54556] = (ErpErrorKind.Conflict, "INV_RESERVATION_TAKEOVER_FORBIDDEN"),
        [54557] = (ErpErrorKind.Conflict, "INV_RESERVATION_STATUS_INVALID"),
        [54558] = (ErpErrorKind.Validation, "INV_RESERVATION_SERIAL_QTY"),
        [54651] = (ErpErrorKind.Conflict, "INV_COUNT_SCOPE_OVERLAP"),
        [54652] = (ErpErrorKind.Validation, "INV_COUNT_WAREHOUSE_INVALID"),
        [54653] = (ErpErrorKind.Conflict, "INV_COUNT_STATUS_INVALID"),
        [54654] = (ErpErrorKind.Conflict, "INV_COUNT_LINES_INCOMPLETE"),
        [54655] = (ErpErrorKind.Conflict, "INV_COUNT_RECOUNT_PENDING"),
        [54656] = (ErpErrorKind.Conflict, "INV_COUNT_DIFF_UNSETTLED"),
        [54657] = (ErpErrorKind.Conflict, "INV_COUNT_SHRINKAGE_EXCEEDED"),
        [54658] = (ErpErrorKind.Conflict, "INV_COUNT_COMPENSATION_INVALID"),
        [54659] = (ErpErrorKind.Validation, "INV_COUNT_COMMISSION_INVALID"),
        [54660] = (ErpErrorKind.Conflict, "INV_COUNT_SERIAL_DUPLICATE"),
        [54661] = (ErpErrorKind.Conflict, "INV_COUNT_LOT_EXPIRY_CONFIRM"),
        [54662] = (ErpErrorKind.Conflict, "INV_COUNT_PERIOD_CLOSED"),
        [54663] = (ErpErrorKind.Validation, "INV_COUNT_ATTACHMENT_REQUIRED"),
        [54664] = (ErpErrorKind.Validation, "INV_COUNT_IMPUTATION_PERSON_REQUIRED"),
        [54665] = (ErpErrorKind.Conflict, "INV_COUNT_APPROVAL_REQUIRED"),
        [54666] = (ErpErrorKind.Conflict, "INV_COUNT_ITEM_FROZEN"),
        [54667] = (ErpErrorKind.Conflict, "INV_SHRINKAGE_NORM_EXISTS"),
        [54668] = (ErpErrorKind.Conflict, "INV_CONFUSABLE_GROUP_CODE_EXISTS"),
        [54809] = (ErpErrorKind.Validation, "INV_AGING_BUCKETS_INVALID"),
        [54811] = (ErpErrorKind.Conflict, "INV_DEPRECIATION_ALREADY_DECIDED"),
        [54311] = (ErpErrorKind.Validation, "INV_RETAIL_PRICE_MISSING"),
        [54312] = (ErpErrorKind.Validation, "INV_RETAIL_WAREHOUSE_REQUIRED"),
        [54313] = (ErpErrorKind.Conflict, "INV_RETAIL_PRICE_CHANGE_BACKDATED"),
        [54314] = (ErpErrorKind.Conflict, "INV_RETAIL_DISCHARGE_NOT_APPLICABLE"),
        [54315] = (ErpErrorKind.Conflict, "INV_RETAIL_METHOD_CHANGE_NOT_ALLOWED"),
    };
}
