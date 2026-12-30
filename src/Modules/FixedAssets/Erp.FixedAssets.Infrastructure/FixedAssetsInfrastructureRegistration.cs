using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Setup;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Configuration;
using Erp.FixedAssets.Infrastructure.Setup;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Infrastructure;

public static class FixedAssetsInfrastructureRegistration
{
    /// <summary>Accesul la date al Mijloacelor fixe, comportamentele tranzactiilor si codurile de eroare SQL ale modulului (65000–65999).</summary>
    public static IServiceCollection AddFixedAssetsInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISqlErrorMap, FixedAssetsSqlErrors>();
        // Comportamentele se declara in cod si se inregistreaza ca singleton; Nucleul le aduna in catalog (3.6, regula 2).
        foreach (var behavior in FixedAssetBehaviors.All)
        {
            services.AddSingleton<ITransactionBehavior>(behavior);
        }

        services.AddScoped<IFixedAssetCompanySetup, FixedAssetCompanySetup>();
        services.AddSingleton<Application.Operations.IRevaluationSpreadsheet, Operations.RevaluationSpreadsheet>();
        services.AddScoped<IAssetThresholdPolicy, AssetThresholdPolicy>();
        services.AddScoped<Events.AssetAccountAnalytics>();
        services.AddScoped<IAssetCatalogQueries, AssetCatalogQueries>();
        services.AddScoped<Application.Configuration.IFixedAssetConfigurationStore, FixedAssetConfigurationStore>();
        services.AddScoped<IAssetRegisterQueries, Register.AssetRegisterQueries>();
        services.AddScoped<Application.Register.IAssetRegisterStore, Register.AssetRegisterStore>();
        services.AddScoped<Application.Reports.IAssetReportStore, Reports.AssetReportStore>();
        services.AddScoped<Application.Reports.IDepreciationReportStore, Reports.DepreciationReportStore>();
        services.AddScoped<Application.Register.IAssetLabelStore, Register.AssetLabelStore>();
        services.AddScoped<Application.Register.IInUseLabelStore, Register.InUseLabelStore>();
        services.AddScoped<Application.Register.IAssetSubsidyStore, Register.AssetSubsidyStore>();
        services.AddSingleton<Application.Register.IAssetLabelPrinter, Register.AssetLabelPrinter>();
        services.AddScoped<Application.Register.IDocumentLookupsStore, Register.DocumentLookupsStore>();
        services.AddScoped<Application.Intakes.IAssetIntakeDetailsStore, Intakes.AssetIntakeStore>();
        services.AddScoped<Application.Register.IInventoryNumberStore, Register.InventoryNumberStore>();
        services.AddScoped<Application.Intakes.IAssetIntakeStore, Intakes.AssetIntakeStore>();
        services.AddScoped<Application.Intakes.IntakeLineBuilder>();
        services.AddScoped<Application.Intakes.IntakeLineChecker>();
        services.AddScoped<Application.Intakes.OpeningAssetsCheck>();
        services.AddScoped<Application.Intakes.IAssetOpeningStore, Intakes.AssetOpeningStore>();
        // Ajustarea de pret NIR -> factura, generarea automata si profilul de imobilizare al articolului (M2.4b).
        services.AddScoped<Application.Intakes.IAssetPriceAdjustmentStore, Intakes.PriceAdjustmentStore>();
        services.AddScoped<Application.Intakes.AssetPriceAdjustment>();
        services.AddScoped<Application.Intakes.AutoIntakeGeneration>();
        services.AddScoped<Application.Intakes.GroupInvoiceMatching>();
        services.AddScoped<Erp.Purchasing.Contracts.IGroupAssetIntakeReader>(sp => sp.GetRequiredService<Application.Intakes.GroupInvoiceMatching>());
        services.AddScoped<Application.Configuration.IItemAssetProfileStore, ItemAssetProfileStore>();
        services.AddScoped<Erp.Purchasing.Contracts.IAssetLineKindProposer, AssetLineKindProposer>();
        // Bonul de consum pe investitia in curs (M2.5b): Stocurile conteaza pe 231.INV liniile de pe proiectul unei investitii deschise.
        services.AddScoped<Erp.Inventory.Contracts.IConstructionProjectCheck, Constructions.ConstructionProjectCheck>();
        services.AddScoped<Application.Commissioning.IAssetCommissioningStore, Commissioning.AssetCommissioningStore>();
        services.AddScoped<Application.Commissioning.CommissioningWorkflow>();
        services.AddScoped<Application.Depreciation.IDepreciationPlanStore, Depreciation.DepreciationPlanStore>();
        services.AddScoped<Application.Depreciation.DepreciationPlanService>();
        services.AddScoped<Application.Depreciation.IUsageReadingStore, Depreciation.UsageReadingStore>();
        services.AddScoped<Application.Depreciation.IDepreciationRunStore, Depreciation.DepreciationRunStore>();
        // C3 (02.02 C3 3.3; M3 6): starea amortizarii lunii si pasul DEPRECIATION al listei de inchidere; jobul lunar al ciornei (M3.6).
        services.AddScoped<Contracts.IDepreciationStatusQuery, Depreciation.DepreciationStatusQuery>();
        services.AddScoped<Finance.Contracts.Periods.IPeriodCloseCheck, Depreciation.DepreciationCloseCheck>();
        services.AddScoped<Finance.Contracts.Periods.IPeriodCloseCheck, Counts.AssetCountCloseCheck>();
        services.AddTransient<Depreciation.DepreciationRunJob>();
        // Contabil vs fiscal (M3 3.6; pasul M3.7): ecranul m3-03 si IFiscalDepreciationQuery pentru D100/D101 (Finante).
        services.AddScoped<Application.Depreciation.ITaxDepreciationStore, Depreciation.TaxDepreciationStore>();
        services.AddScoped<Application.Depreciation.TaxDepreciationService>();
        services.AddScoped<Contracts.IFiscalDepreciationQuery>(sp => sp.GetRequiredService<Application.Depreciation.TaxDepreciationService>());
        // Proiectia (M3 3.7; pasul M3.8): ecranul m3-05 si IDepreciationForecast pentru buget (02.13) si F5.
        services.AddScoped<Application.Depreciation.IDepreciationForecastStore, Depreciation.DepreciationForecastStore>();
        services.AddScoped<Application.Depreciation.DepreciationForecastService>();
        services.AddScoped<Contracts.IDepreciationForecast>(sp => sp.GetRequiredService<Application.Depreciation.DepreciationForecastService>());
        // Operatiile M4 (pasul M4.1): bonul de miscare, locul la o data (IAssetPlacementQuery), perioada documentelor M4.
        services.AddScoped<Application.Operations.IAssetTransferStore, Operations.AssetTransferStore>();
        services.AddScoped<Application.Operations.IAssetConservationStore, Operations.AssetConservationStore>();
        services.AddScoped<Application.InUse.IInUseIssueStore, InUse.InUseIssueStore>();
        services.AddScoped<Application.InUse.InUseIssueService>();
        services.AddScoped<Application.InUse.InUseOpeningCheck>();
        services.AddScoped<Erp.Inventory.Contracts.IInUseIssuePort, Application.InUse.InUseStockIssuePort>();
        services.AddScoped<Erp.Inventory.Contracts.IRecoveredMaterialConfirmationPort, Application.Disposals.RecoveredMaterialConfirmation>();
        services.AddScoped<Application.InUse.IInUseOperationStore, InUse.InUseOperationStore>();
        // Fisa pe persoana si „Bunurile mele” (M6 3.4, pasul M6.5); IInUseQuery pentru HR si M7.
        services.AddScoped<Application.InUse.IInUseSheetStore, InUse.InUseSheetStore>();
        services.AddSingleton<Application.InUse.IInUseSheetPrinter, InUse.InUseSheetPrinter>();
        services.AddScoped<Contracts.IInUseQuery, Application.InUse.InUseQuery>();
        // Predarea la plecare (M6 3.5, pasul M6.6).
        services.AddScoped<Application.InUse.IEmployeeHandoverStore, InUse.EmployeeHandoverStore>();
        services.AddScoped<Application.InUse.IMinimumGrossWageStore, InUse.MinimumGrossWageStore>();
        services.AddSingleton<Application.InUse.IEmployeeHandoverPrinter, InUse.EmployeeHandoverPrinter>();
        // Bunurile tertilor (M6 3.6, pasul M6.7).
        services.AddScoped<Application.InUse.IThirdPartyAssetStore, InUse.ThirdPartyAssetStore>();
        // Inventarierea (M7 3.1, pasul M7.1).
        services.AddScoped<Application.Counts.IAssetCountStore, Counts.AssetCountStore>();
        services.AddScoped<Application.Counts.IAssetCountScanStore, Counts.AssetCountScanStore>();
        services.AddScoped<Application.Counts.IAssetCountResolutionStore, Counts.AssetCountResolutionStore>();
        services.AddScoped<Contracts.IAssetCountResultQuery, Counts.AssetCountResultQuery>();
        services.AddScoped<Contracts.IFixedAssetStatementQuery, Reports.FixedAssetStatementQuery>();
        services.AddScoped<Contracts.ISaftAssetsQuery, Reports.SaftAssetsQuery>();
        services.AddSingleton<Application.Counts.IAssetCountPrinter, Counts.AssetCountPrinter>();
        services.AddScoped<Erp.Finance.Contracts.Periods.ISubledgerBalanceProvider, InUse.InUseSubledgerBalanceProvider>();
        services.AddScoped<Application.Disposals.IAssetDisposalStore, Disposals.AssetDisposalStore>();
        // Vanzarea din factura FV-MF (M5 3.2, pasul M5.3): portul folosit de Vanzari in tranzactia facturii.
        services.AddScoped<Application.Disposals.GroupTransferIntakes>();
        services.AddScoped<IAssetDisposalPort, Application.Disposals.AssetDisposalPort>();
        services.AddScoped<Application.Operations.IAssetRestructureStore, Operations.AssetRestructureStore>();
        services.AddScoped<Application.Reports.IOperationReportStore, Reports.OperationReportStore>();
        services.AddScoped<Application.Reports.IRegisterReportStore, Reports.RegisterReportStore>();
        services.AddScoped<Application.Reports.IFixedAssetDashboardStore, Reports.FixedAssetDashboardStore>();
        services.AddSingleton<Application.Reports.IAssetSheetPrinter, Reports.AssetSheetPrinter>();
        services.AddSingleton<Application.Reports.INumberRegisterPrinter, Reports.NumberRegisterPrinter>();
        services.AddScoped<Application.Reports.IDisposalReportStore, Reports.DisposalReportStore>();
        services.AddScoped<Application.Operations.IOperationFormStore, Operations.OperationFormStore>();
        services.AddSingleton<Application.Operations.IOperationFormPrinter, Operations.OperationFormPrinter>();
        services.AddScoped<Application.Operations.IAnalyticAllocationStore, Operations.AnalyticAllocationStore>();
        services.AddScoped<Application.Operations.OperationPeriodGuard>();
        services.AddScoped<IAssetPlacementQuery, Application.Operations.AssetPlacementQuery>();
        // Documentul de modificare a valorii (pasul M4.2, modernizarea).
        services.AddScoped<Application.Operations.IAssetValueChangeStore, Operations.AssetValueChangeStore>();
        services.AddScoped<ILinkableDocumentSource, Commissioning.AssetIntakeLinkSource>();
        services.AddScoped<ILinkableDocumentSource, Commissioning.AssetRestructureLinkSource>();
        services.AddScoped<ITransactionUsageProbe, Commissioning.FixedAssetUsageProbe>();
        // Investitia in curs (M2.5a): fisa, costurile, sursa decontarii MFI-INC (SETTLE_CIP).
        services.AddScoped<Application.Constructions.IConstructionStore, Constructions.ConstructionStore>();
        services.AddScoped<ILinkableDocumentSource, Constructions.ConstructionLinkSource>();
        // Conturile grupelor in lantul cheilor C2 (02.15 M1 3.9), citite de contarea Finantelor.
        services.AddScoped<Erp.Finance.Contracts.Accounting.IAssetGroupAccountSource, AssetGroupAccountSource>();
        return services;
    }
}

/// <summary>Erorile THROW din procedurile fa (02.15 M1 7; plaja 65000–65999, M1 65000–65099).</summary>
public sealed class FixedAssetsSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [65001] = (ErpErrorKind.Validation, "FA_TAX_LIFE_OUT_OF_RANGE"),
        [65002] = (ErpErrorKind.Validation, "FA_CLASSIFICATION_NOT_SELECTABLE"),
        [65003] = (ErpErrorKind.Validation, "FA_GROUP_ACCOUNT_INVALID"),
        [65004] = (ErpErrorKind.Validation, "FA_TAX_METHOD_NOT_ALLOWED"),
        [65005] = (ErpErrorKind.Conflict, "FA_TAX_METHOD_LOCKED"),
        [65006] = (ErpErrorKind.Conflict, "FA_THRESHOLD_DATE_CONFLICT"),
        [65007] = (ErpErrorKind.Validation, "FA_BELOW_THRESHOLD"),
        [65008] = (ErpErrorKind.Conflict, "FA_SYSTEM_PROFILE_READONLY"),
        [65009] = (ErpErrorKind.Conflict, "FA_BOOK_IN_USE"),
        [65010] = (ErpErrorKind.Conflict, "FA_LATER_DOCUMENT_EXISTS"),
        [65011] = (ErpErrorKind.Conflict, "FA_GROUP_IN_USE"),
        [65012] = (ErpErrorKind.Validation, "FA_USEFUL_LIFE_REASON_REQUIRED"),
        [65013] = (ErpErrorKind.Validation, "FA_CATALOG_INVALID"),
        [65014] = (ErpErrorKind.NotFound, "FA_COMPANY_NOT_FOUND"),
        [65015] = (ErpErrorKind.NotFound, "FA_NOT_FOUND"),
        [65016] = (ErpErrorKind.Conflict, CoreErrorCodes.ConcurrencyConflict),
        [65017] = (ErpErrorKind.Conflict, "FA_CODE_DUPLICATE"),
        [65018] = (ErpErrorKind.Conflict, "FA_SERIES_NUMBER_BACKWARDS"),

        // M2 Registrul si intrarile (65100–65249, M2 7).
        [65101] = (ErpErrorKind.Validation, "FA_CLASSIFICATION_REQUIRED"),
        [65102] = (ErpErrorKind.Validation, "FA_PLACEMENT_REQUIRED"),
        [65103] = (ErpErrorKind.Validation, "FA_SERIAL_REQUIRED"),
        [65104] = (ErpErrorKind.Conflict, "FA_INVENTORY_NUMBER_DUPLICATE"),
        [65105] = (ErpErrorKind.Conflict, "FA_OPENING_BALANCE_MISMATCH"),
        [65106] = (ErpErrorKind.Conflict, "FA_CONSTRUCTION_OVERSETTLED"),
        [65107] = (ErpErrorKind.Conflict, "FA_NOT_COMMISSIONED"),
        [65108] = (ErpErrorKind.Conflict, "FA_COMMISSIONING_LOCKED"),
        [65109] = (ErpErrorKind.Conflict, "FA_BOOK_LOCKED"),
        [65110] = (ErpErrorKind.Conflict, "FA_COMPONENTS_OPEN"),
        [65111] = (ErpErrorKind.Validation, "FA_PRIOR_DEPRECIATION_INVALID"),
        [65112] = (ErpErrorKind.Conflict, "FA_INVENTORY_SERIES_MISSING"),
        [65113] = (ErpErrorKind.Conflict, "FA_PARENT_NOT_NUMBERED"),
        [65114] = (ErpErrorKind.Conflict, "FA_TRANSACTION_REQUIRED"),
        [65115] = (ErpErrorKind.Conflict, "FA_INTAKE_STATUS"),
        [65116] = (ErpErrorKind.Validation, "FA_INTAKE_INVALID"),
        [65117] = (ErpErrorKind.Validation, "FA_COMMISSIONING_INVALID"),
        [65118] = (ErpErrorKind.Conflict, "FA_COMMISSIONING_STATUS"),
        [65119] = (ErpErrorKind.Validation, "FA_ITEM_PROFILE_INVALID"),
        [65120] = (ErpErrorKind.Conflict, "FA_CONSTRUCTION_STATUS"),
        [65121] = (ErpErrorKind.Validation, "FA_CONSTRUCTION_INVALID"),
        [65122] = (ErpErrorKind.Conflict, "FA_ASSET_STATUS"),
        [65123] = (ErpErrorKind.Validation, "FA_PROPERTY_VAT_INVALID"),

        // M3 Amortizarea (65250–65399, M3 7; 65257 adaugat la M3.2, 65258–65259 la M3.3, 65260 la M3.4, 65261 la M3.5).
        [65251] = (ErpErrorKind.Conflict, "FA_PREVIOUS_MONTH_OPEN"),
        [65252] = (ErpErrorKind.Conflict, "FA_COST_CENTER_MISSING"),
        [65253] = (ErpErrorKind.Conflict, "FA_RUN_REVERSE_BLOCKED"),
        [65254] = (ErpErrorKind.Validation, "FA_UNITS_EXCEED_TOTAL"),
        [65255] = (ErpErrorKind.Conflict, "FA_RUN_EXISTS"),
        [65256] = (ErpErrorKind.Conflict, "FA_RUN_PERIOD_CLOSED"),
        [65257] = (ErpErrorKind.Validation, "FA_PLAN_INVALID"),
        [65258] = (ErpErrorKind.Validation, "FA_READING_INVALID"),
        [65259] = (ErpErrorKind.Conflict, "FA_READING_LOCKED"),
        [65260] = (ErpErrorKind.Conflict, "FA_RUN_NOT_DRAFT"),
        [65261] = (ErpErrorKind.Conflict, "FA_RUN_NOT_VALIDATED"),

        // M4 Operatiile (65400–65599, M4 7; 65405 si 65406 adaugate la M4.1).
        [65401] = (ErpErrorKind.Conflict, "FA_ASSET_STATE_INVALID"),
        [65402] = (ErpErrorKind.Conflict, "FA_OPERATION_IN_CLOSED_MONTH"),
        [65403] = (ErpErrorKind.Conflict, "FA_ASSET_CONCURRENT_CHANGE"),
        [65404] = (ErpErrorKind.Validation, "FA_TRANSFER_SAME_PLACE"),
        [65405] = (ErpErrorKind.Conflict, "FA_OPERATION_STATUS"),
        [65406] = (ErpErrorKind.Validation, "FA_OPERATION_INVALID"),
        [65407] = (ErpErrorKind.Conflict, "FA_ANALYTIC_ALLOCATION_ACTIVE"),
        [65410] = (ErpErrorKind.Validation, "FA_IMPROVEMENT_AMOUNT_INVALID"),
        [65411] = (ErpErrorKind.Conflict, "FA_SOURCE_LINE_CONSUMED"),
        [65412] = (ErpErrorKind.Validation, "FA_NEW_LIFE_REQUIRED"),
        [65420] = (ErpErrorKind.Validation, "FA_IMPAIRMENT_EXCEEDS_NET"),
        [65421] = (ErpErrorKind.Validation, "FA_REVERSAL_EXCEEDS_IMPAIRMENT"),
        [65422] = (ErpErrorKind.Validation, "FA_REVERSAL_EXCEEDS_UNIMPAIRED_NET"),
        [65430] = (ErpErrorKind.Validation, "FA_JUSTIFICATION_REQUIRED"),
        [65431] = (ErpErrorKind.Validation, "FA_REVALUATION_IMPORT_UNKNOWN_ASSET"),
        [65440] = (ErpErrorKind.Validation, "FA_TAX_LIFE_OUT_OF_RANGE"),
        [65450] = (ErpErrorKind.Validation, "FA_RECLASS_SAME_GROUP"),
        [65460] = (ErpErrorKind.Conflict, "FA_CONSERVATION_OPEN"),
        [65470] = (ErpErrorKind.Validation, "FA_MERGE_MIN_SOURCES"),
        [65471] = (ErpErrorKind.Validation, "FA_MERGE_TAX_METHOD_MIXED"),
        [65472] = (ErpErrorKind.Conflict, "FA_MERGE_SOURCE_BLOCKED"),
        [65473] = (ErpErrorKind.Conflict, "FA_MERGE_TOTALS_MISMATCH"),
        [65480] = (ErpErrorKind.Validation, "FA_SPLIT_SHARES_INVALID"),
        [65481] = (ErpErrorKind.Validation, "FA_SPLIT_MIN_TARGETS"),
        [65482] = (ErpErrorKind.Conflict, "FA_SPLIT_TOTALS_MISMATCH"),
        [65490] = (ErpErrorKind.Conflict, "FA_REVERSE_BLOCKED"),

        // M5 Iesirile (65600–65749, M5 7; 65604 adaugat la M5.1, 65651 la M5.4, 65631 la M5.6).
        [65601] = (ErpErrorKind.Conflict, "FA_ASSET_CANNOT_EXIT"),
        [65602] = (ErpErrorKind.Conflict, "FA_EXIT_BEFORE_LAST_OPERATION"),
        [65603] = (ErpErrorKind.Conflict, "FA_ASSET_RESERVED_BY_INVOICE"),
        [65604] = (ErpErrorKind.Conflict, "FA_ASSET_ON_OTHER_DISPOSAL"),
        [65610] = (ErpErrorKind.Validation, "FA_SALE_ONLY_FROM_SALES"),
        [65620] = (ErpErrorKind.Validation, "FA_COMMITTEE_REQUIRED"),
        [65630] = (ErpErrorKind.Validation, "FA_CHARGE_PERSON_REQUIRED"),
        [65631] = (ErpErrorKind.Validation, "FA_CHARGE_BELOW_NET"),
        [65650] = (ErpErrorKind.Validation, "FA_GROUP_PARTNER_NOT_COMPANY"),
        [65651] = (ErpErrorKind.Conflict, "FA_GROUP_TARGET_NOT_READY"),
        [65660] = (ErpErrorKind.Conflict, "FA_SALE_CREDIT_INVALID"),
        [65690] = (ErpErrorKind.Conflict, "FA_EXIT_REVERSE_BLOCKED"),

        // M6 Obiectele de inventar in folosinta (65750–65849, M6 7; pasul M6.1).
        [65750] = (ErpErrorKind.Conflict, "FA_INUSE_STATUS"),
        [65751] = (ErpErrorKind.Validation, "FA_INUSE_RECEIVER_REQUIRED"),
        [65752] = (ErpErrorKind.Conflict, "FA_INUSE_PERSON_INACTIVE"),
        [65753] = (ErpErrorKind.Validation, "FA_INUSE_ITEM_NOT_OB"),
        [65754] = (ErpErrorKind.Conflict, "FA_INUSE_QTY_EXCEEDS"),
        [65755] = (ErpErrorKind.Validation, "FA_INUSE_INDIVIDUAL_QTY"),
        [65756] = (ErpErrorKind.Validation, "FA_INUSE_INVALID"),
        [65757] = (ErpErrorKind.Conflict, "FA_INUSE_NOT_YOURS"),
        [65760] = (ErpErrorKind.Conflict, "FA_HANDOVER_OPEN_ITEMS"),
        [65761] = (ErpErrorKind.Conflict, "FA_HANDOVER_EXISTS"),
        [65762] = (ErpErrorKind.Validation, "FA_HANDOVER_DOCUMENT_MISMATCH"),
        [65763] = (ErpErrorKind.Conflict, "FA_HANDOVER_STATUS"),
        [65764] = (ErpErrorKind.Conflict, "FA_THIRD_PARTY_STATUS"),
        [65765] = (ErpErrorKind.Conflict, "FA_HANDOVER_NEW_ITEMS"),
        [65766] = (ErpErrorKind.Validation, "FA_HANDOVER_WITHHOLDING_BASIS"),
        [65768] = (ErpErrorKind.Conflict, "FA_MINIMUM_WAGE_MISSING"),
        [65769] = (ErpErrorKind.Conflict, "FA_MINIMUM_WAGE_DATE_CONFLICT"),
        // M7 Inventarierea (M7 7; pasul M7.1).
        [65850] = (ErpErrorKind.Conflict, "FA_COUNT_STATUS"),
        [65851] = (ErpErrorKind.Conflict, "FA_COUNT_OVERLAP"),
        [65852] = (ErpErrorKind.Conflict, "FA_COUNT_NOT_RUNNING"),
        [65853] = (ErpErrorKind.Forbidden, "FA_COUNT_LOCATION_NOT_ASSIGNED"),
        [65854] = (ErpErrorKind.Validation, "FA_COUNT_INVALID"),
        [65860] = (ErpErrorKind.Conflict, "FA_COUNT_UNRESOLVED_DIFFERENCES"),
        // Subventiile pe fisa (M7.8, raspunsul 14).
        [65870] = (ErpErrorKind.Validation, "FA_SUBSIDY_INVALID"),
        [65871] = (ErpErrorKind.Conflict, "FA_SUBSIDY_PERIOD_DEPRECIATED"),
        [65861] = (ErpErrorKind.Conflict, "FA_COUNT_DOCUMENTS_PENDING"),
        [65862] = (ErpErrorKind.Conflict, "FA_COUNT_LOCATIONS_UNFINISHED"),
        [65770] = (ErpErrorKind.Validation, "FA_INUSE_COMMITTEE_REQUIRED"),
        [65780] = (ErpErrorKind.Conflict, "FA_INUSE_REVERSE_BLOCKED"),
    };
}
