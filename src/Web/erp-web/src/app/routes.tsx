import { createBrowserRouter } from 'react-router';
import { DefinedReportsPage, FinancialStatementsPage, GroupBalancePage } from '../finance/ReportsPages';
import { ProfitTaxPage, SaftPage, TaxCalendarPage, VatJournalPage, VatReturnPage } from '../finance/DeclarationsPages';
import { InboxPage, InvoicePage, InvoicesPage } from '../purchasing/InvoicePages';
import { EditInvoicePage, NewInvoicePage } from '../purchasing/InvoiceEditPage';
import { HomePage } from '../home/HomePage';
import { AssetGroupsPage } from '../fixedAssets/AssetGroupsPage';
import { AssetsPage } from '../fixedAssets/AssetsPage';
import { CommissioningsPage } from '../fixedAssets/CommissioningsPage';
import { ConstructionsPage } from '../fixedAssets/ConstructionsPage';
import { FixedAssetReportsPage } from '../fixedAssets/FixedAssetReportsPage';
import { FixedAssetDashboardPage } from '../fixedAssets/FixedAssetDashboardPage';
import { DepreciationForecastPage } from '../fixedAssets/DepreciationForecastPage';
import { DepreciationRunsPage } from '../fixedAssets/DepreciationRunsPage';
import { TaxDepreciationPage } from '../fixedAssets/TaxDepreciationPage';
import { TransfersPage } from '../fixedAssets/TransfersPage';
import { ValueChangesPage } from '../fixedAssets/ValueChangesPage';
import { ConservationsPage } from '../fixedAssets/ConservationsPage';
import { RestructuresPage } from '../fixedAssets/RestructuresPage';
import { DisposalsPage } from '../fixedAssets/DisposalsPage';
import { AssetSaleInvoicePage, AssetSaleInvoicesPage } from '../fixedAssets/AssetSaleInvoicesPage';
import { InUseIssuesPage } from '../fixedAssets/InUseIssuesPage';
import { InUseOperationsPage } from '../fixedAssets/InUseOperationsPage';
import { InUseSheetPage } from '../fixedAssets/InUseSheetPage';
import { MyInUsePage } from '../fixedAssets/MyInUsePage';
import { HandoversPage } from '../fixedAssets/HandoversPage';
import { ThirdPartyAssetsPage } from '../fixedAssets/ThirdPartyAssetsPage';
import { AssetCountScanPage } from '../fixedAssets/AssetCountScanPage';
import { AssetCountsPage } from '../fixedAssets/AssetCountsPage';
import { InUsePage } from '../fixedAssets/InUsePage';
import { EstimatesPage } from '../fixedAssets/EstimatesPage';
import { ImpairmentsPage } from '../fixedAssets/ImpairmentsPage';
import { RevaluationsPage } from '../fixedAssets/RevaluationsPage';
import { UsageReadingsPage } from '../fixedAssets/UsageReadingsPage';
import { IntakesPage } from '../fixedAssets/IntakesPage';
import { PendingIntakesPage } from '../fixedAssets/PendingIntakesPage';
import { OpeningAssetsPage } from '../fixedAssets/OpeningAssetsPage';
import { ClassificationCatalogPage } from '../fixedAssets/ClassificationCatalogPage';
import { DepreciationProfilesPage } from '../fixedAssets/DepreciationProfilesPage';
import { AppShell } from '../shell/AppShell';
import { ConfigPage } from '../config/ConfigPage';
import { CONFIG_TABS } from '../config/configTabs';
import { TwoFactorPage } from '../account/TwoFactorPage';
import { OrgPage } from '../org/OrgPage';
import { PartnersPage } from '../partners/PartnersPage';
import { ItemFamiliesPage } from '../items/ItemFamiliesPage';
import { HelpCenterPage } from '../help/HelpCenterPage';
import { ItemsPage } from '../items/ItemsPage';
import { UsersPage } from '../users/UsersPage';
import { EmployeesPage } from '../employees/EmployeesPage';
import { TreasuryAccountsPage } from '../finance/TreasuryAccountsPage';
import { DepotsPage } from '../inventory/DepotsPage';
import { MovementsPage } from '../inventory/MovementsPage';
import { ReceiptsPage } from '../inventory/ReceiptsPage';
import { LandedCostsPage } from '../inventory/LandedCostsPage';
import { RetailPriceChangesPage } from '../inventory/RetailPriceChangesPage';
import { ExpiriesPage } from '../inventory/ExpiriesPage';
import { LotChangesPage } from '../inventory/LotChangesPage';
import { LotProposalPage } from '../inventory/LotProposalPage';
import { AvailabilityPage } from '../inventory/AvailabilityPage';
import { ReservationsPage } from '../inventory/ReservationsPage';
import { InventoryCountsPage } from '../inventory/InventoryCountsPage';
import { CountListPage } from '../inventory/CountListPage';
import { CountDifferencesPage } from '../inventory/CountDifferencesPage';
import { CountFinalizePage } from '../inventory/CountFinalizePage';
import { CountNormsPage } from '../inventory/CountNormsPage';
import { CountReportsPage } from '../inventory/CountReportsPage';
import { StockAgingPage, StockBelowMinPage, StockReconciliationPage, StockRotationPage } from '../inventory/StockAnalysisPages';
import { StockAtDatePage, StockCardPage, StockIntervalPage } from '../inventory/StockBalancePages';
import { WaitingRequestsPage } from '../inventory/WaitingRequestsPage';
import { ProjectedAvailabilityPage } from '../inventory/ProjectedAvailabilityPage';
import { TakeOverPage } from '../inventory/TakeOverPage';
import { LotsPage } from '../inventory/LotsPage';
import { LotTracePage } from '../inventory/LotTracePage';
import { RecallsPage } from '../inventory/RecallsPage';
import { SerialsPage } from '../inventory/SerialsPage';
import { RetailDischargePage } from '../inventory/RetailDischargePage';
import { CostLayersPage } from '../inventory/CostLayersPage';
import { CostRecalcPage } from '../inventory/CostRecalcPage';
import { ValuationChangePage } from '../inventory/ValuationChangePage';
import { StockDocumentsPage } from '../inventory/StockDocumentsPage';
import { WarehousesPage } from '../inventory/WarehousesPage';
import { CashDeskPage } from '../finance/CashDeskPage';
import { CashDocumentPage } from '../finance/CashDocumentPage';
import { CashRegisterPage } from '../finance/CashRegisterPage';
import { AdvancesPage } from '../finance/AdvancesPage';
import { ExpenseReportsPage } from '../finance/ExpenseReportsPage';
import { BankStatementsPage } from '../finance/BankStatementsPage';
import { BankReconcilePage } from '../finance/BankReconcilePage';
import { PenaltiesPage } from '../finance/PenaltiesPage';
import { FxDifferencesPage } from '../finance/FxDifferencesPage';
import { FxExposurePage } from '../finance/FxExposurePage';
import { ChartOfAccountsPage } from '../finance/ChartOfAccountsPage';
import { AltChartsPage } from '../finance/AltChartsPage';
import { MappingRulesPage } from '../finance/MappingRulesPage';
import { MappingCheckPage } from '../finance/MappingCheckPage';
import { JournalEntriesPage } from '../finance/JournalEntriesPage';
import { ManualEntryPage } from '../finance/ManualEntryPage';
import { RecurringEntriesPage } from '../finance/RecurringEntriesPage';
import { PostingQueuePage } from '../finance/PostingQueuePage';
import { PostingModelsPage } from '../finance/PostingModelsPage';
import { DefaultAccountsPage } from '../finance/DefaultAccountsPage';
import { TrialBalancePage } from '../finance/TrialBalancePage';
import { AccountLedgerPage } from '../finance/AccountLedgerPage';
import { GeneralLedgerPage } from '../finance/GeneralLedgerPage';
import { MonthClosePage } from '../finance/MonthClosePage';
import { ClosingEntriesPage, ReconciliationPage } from '../finance/ClosingReportsPages';
import { YearClosePage } from '../finance/YearClosePage';
import { AccountingPeriodsPage } from '../finance/AccountingPeriodsPage';
import { FxRevaluationPage } from '../finance/FxRevaluationPage';
import { PaymentOrdersPage } from '../finance/PaymentOrdersPage';
import { MatchingRulesPage } from '../finance/MatchingRulesPage';
import { PartnerBalancesPage } from '../finance/PartnerBalancesPage';
import { PartnerFinancePage } from '../finance/PartnerFinancePage';
import { AllocationPage } from '../finance/AllocationPage';
import { DueSchedulePage } from '../finance/DueSchedulePage';
import { CompensationsPage } from '../finance/CompensationsPage';
import { CashFlowForecastPage } from '../finance/CashFlowForecastPage';
import { CashFlowPlanItemsPage } from '../finance/CashFlowPlanItemsPage';
import { PaymentApprovalsPage, PaymentProposalsPage } from '../finance/PaymentProposalsPage';
import { BalanceConfirmationsPage } from '../finance/BalanceConfirmationsPage';
import { CommercialPapersPage } from '../finance/CommercialPapersPage';
import { CatalogPage } from '../purchasing/CatalogPage';
import { PricesPage } from '../purchasing/PricesPage';
import { OrdersPage } from '../purchasing/OrdersPage';
import { OrderPage } from '../purchasing/OrderPage';
import { EditOrderPage, NewOrderPage } from '../purchasing/OrderEditPage';
import { OrderSendPage } from '../purchasing/OrderSendPage';
import { OrderConfirmationPage } from '../purchasing/OrderConfirmationPage';
import { OrderRevisionsPage } from '../purchasing/OrderRevisionsPage';
import { PurchaseReceiptsPage } from '../purchasing/ReceiptsPage';
import { ReceiptPage } from '../purchasing/ReceiptPage';
import { ReceiptPrintPage } from '../purchasing/ReceiptPrintPage';
import { ReturnPage, ReturnsPage } from '../purchasing/ReturnPage';
import { DeliveryNotePage } from '../purchasing/DeliveryNotePage';
import {
  ApprovalRulesPage,
  PurchaseNeedPage,
  PurchaseNeedsPage,
  PurchaseRequestPage,
  PurchaseRequestsPage,
  QuotationComparisonPage,
  QuotationPage,
  QuotationsPage,
  RfqPage,
  RfqsPage,
} from '../purchasing/NeedsPages';
import {
  DocumentTracePage,
  ExceptionLogPage,
  PurchaseAnalysisPage,
  PurchaseReportsPage,
  PurchasingDashboardPage,
  SupplierEvaluationPage,
  SupplierEvaluationsPage,
  SupplierPerformancePage,
  SupplierRankingPage,
} from '../purchasing/ReportsPages';
import { AddressCityPage } from '../org/AddressCityPage';
import {
  CnCodesPage,
  CustomsDeclarationPage,
  CustomsDeclarationsPage,
  ImportShipmentsPage,
  LandedCostPage,
  NomenclatureImportPage,
  TradeNomenclaturesPage,
} from '../purchasing/ImportPages';
import { CustomsTariffPage, ImportShipmentPage } from '../purchasing/ImportForms';
import { NewManualNotePage, NewManualReceiptPage } from '../purchasing/ManualDocPages';
import { EditPurchaseRequestPage, NewPurchaseRequestPage, NewQuotationPage, NewRfqPage } from '../purchasing/NeedsFormPages';
import { AgentsPage } from '../sales/AgentsPage';
import { CustomerCatalogPage } from '../sales/CustomerCatalogPage';
import { CustomersPage } from '../sales/CustomersPage';
import { PriceChangesPage } from '../sales/PriceChangesPage';
import { PriceListsPage } from '../sales/PriceListsPage';
import { PriceQuotePage } from '../sales/PriceQuotePage';
import { SalesApprovalsPage } from '../sales/ApprovalsPage';
import { ConsignmentPage, ConsignmentReportPage } from '../sales/ConsignmentPage';
import {
  DeliveryNotePage as SalesDeliveryNotePage,
  DeliveryNotesPage as SalesDeliveryNotesPage,
  NewDeliveryNotePage as NewSalesDeliveryNotePage,
  UninvoicedNotesPage,
} from '../sales/DeliveryNotesPages';
import { DeliveryOrderPage, DeliveryOrdersPage } from '../sales/DeliveryOrdersPages';
import { InvoicePage as SalesInvoicePage, InvoicesPage as SalesInvoicesPage, NewInvoicePage as NewSalesInvoicePage } from '../sales/InvoicesPages';
import { CreditNotesPage, PriceDifferencePage, ValueCreditPage } from '../sales/CreditNotesPages';
import { DiscountRulesPage } from '../sales/DiscountRulesPage';
import { RebatesPage, RebateSettlementPage } from '../sales/RebatesPages';
import {
  CommissionStatementsPage,
  SalesDashboardPage,
  SalesExceptionLogPage,
  SalesMarginPage,
  SalesTargetsPage,
  SalesTracePage,
  ServiceLevelPage,
} from '../sales/ReportsPages';
import { SalesCatalogReportsPage } from '../sales/CatalogReportsPage';
import { NewReturnPage as NewSalesReturnPage, ReturnPage as SalesReturnPage, ReturnsPage as SalesReturnsPage } from '../sales/ReturnsPages';
import { AdvanceInvoicesPage, BillingPlanFormPage, BillingPlanPage, BillingPlansPage, EInvoicesPage, MassInvoicingPage } from '../sales/InvoicingPages';
import { DeliveryPlanPage, DeliveryPlansPage, EditDeliveryPlanPage, NewDeliveryPlanPage } from '../sales/DeliveryPlansPages';
import { OrderImportPage, OrderImportsPage } from '../sales/OrderImportPages';
import { ConfirmSalesOrderPage, EditSalesOrderPage, NewSalesOrderPage, ReviseSalesOrderPage, SalesOrderPage, SalesOrdersPage } from '../sales/OrdersPages';
import { EditProformaPage, NewProformaPage, ProformaPage, ProformasPage } from '../sales/ProformasPages';
import { EditQuotePage, NewQuotePage, QuotePage, QuotesPage, ReviseQuotePage } from '../sales/QuotesPages';
import { SpvMessagesPage } from '../integrations/SpvMessagesPage';
import { XmlValidationPage } from '../integrations/XmlValidationPage';
import { NotFoundPage } from './NotFoundPage';
import { RouteErrorPage } from './RouteErrorPage';

// Rutele ecranelor; modulele isi adauga rutele aici odata cu intrarile din meniu (shell/menu.ts).
export const routes = [
  {
    path: '/',
    element: <AppShell />,
    errorElement: <RouteErrorPage />,
    children: [
      {
        // O eroare a unui ecran se arata in locul lui, cu meniul pastrat, nu ca pagina goala.
        errorElement: <RouteErrorPage />,
        children: [
          { index: true, element: <HomePage /> },
          { path: 'ajutor', element: <HelpCenterPage /> },
          { path: 'ajutor/:chapter', element: <HelpCenterPage /> },
          { path: 'admin/firme', element: <OrgPage /> },
          { path: 'admin/utilizatori', element: <UsersPage /> },
          { path: 'admin/angajati', element: <EmployeesPage /> },
          { path: 'integrari/mesaje-spv', element: <SpvMessagesPage /> },
          { path: 'integrari/validare-xml', element: <XmlValidationPage /> },
          { path: 'mijloace-fixe/fise', element: <AssetsPage /> },
          { path: 'mijloace-fixe/intrari', element: <IntakesPage /> },
          { path: 'mijloace-fixe/de-preluat', element: <PendingIntakesPage /> },
          { path: 'mijloace-fixe/preluare-initiala', element: <OpeningAssetsPage /> },
          { path: 'mijloace-fixe/pif', element: <CommissioningsPage /> },
          { path: 'mijloace-fixe/investitii', element: <ConstructionsPage /> },
          { path: 'mijloace-fixe/bonuri-miscare', element: <TransfersPage /> },
          { path: 'mijloace-fixe/modernizari', element: <ValueChangesPage /> },
          { path: 'mijloace-fixe/deprecieri', element: <ImpairmentsPage /> },
          { path: 'mijloace-fixe/estimari', element: <EstimatesPage /> },
          { path: 'mijloace-fixe/conservare', element: <ConservationsPage /> },
          { path: 'mijloace-fixe/restructurari', element: <RestructuresPage /> },
          { path: 'mijloace-fixe/iesiri', element: <DisposalsPage /> },
          { path: 'mijloace-fixe/facturi-vanzare', element: <AssetSaleInvoicesPage /> },
          { path: 'mijloace-fixe/facturi-vanzare/nou', element: <NewSalesInvoicePage narrow /> },
          { path: 'mijloace-fixe/facturi-vanzare/:id', element: <AssetSaleInvoicePage /> },
          { path: 'mijloace-fixe/obiecte-folosinta', element: <InUsePage /> },
          { path: 'mijloace-fixe/dare-folosinta', element: <InUseIssuesPage /> },
          { path: 'mijloace-fixe/miscari-folosinta', element: <InUseOperationsPage /> },
          { path: 'mijloace-fixe/fisa-folosinta', element: <InUseSheetPage /> },
          { path: 'mijloace-fixe/bunurile-mele', element: <MyInUsePage /> },
          { path: 'mijloace-fixe/predari-plecare', element: <HandoversPage /> },
          { path: 'mijloace-fixe/bunuri-terti', element: <ThirdPartyAssetsPage /> },
          { path: 'mijloace-fixe/inventarieri', element: <AssetCountsPage /> },
          { path: 'mijloace-fixe/scanare', element: <AssetCountScanPage /> },
          { path: 'mijloace-fixe/reevaluari', element: <RevaluationsPage /> },
          { path: 'mijloace-fixe/tablou-de-bord', element: <FixedAssetDashboardPage /> },
          { path: 'mijloace-fixe/rapoarte', element: <FixedAssetReportsPage /> },
          { path: 'mijloace-fixe/amortizare', element: <DepreciationRunsPage /> },
          { path: 'mijloace-fixe/proiectie', element: <DepreciationForecastPage /> },
          { path: 'mijloace-fixe/contabil-fiscal', element: <TaxDepreciationPage /> },
          { path: 'mijloace-fixe/citiri', element: <UsageReadingsPage /> },
          { path: 'mijloace-fixe/catalog', element: <ClassificationCatalogPage /> },
          { path: 'mijloace-fixe/grupe', element: <AssetGroupsPage /> },
          { path: 'mijloace-fixe/profiluri', element: <DepreciationProfilesPage /> },
          { path: 'nomenclatoare/parteneri', element: <PartnersPage /> },
          { path: 'finante/trezorerie/conturi', element: <TreasuryAccountsPage /> },
          { path: 'stocuri/gestiuni', element: <WarehousesPage /> },
          { path: 'stocuri/depozite', element: <DepotsPage /> },
          { path: 'stocuri/note-predare', element: <StockDocumentsPage key="np" types={['NP']} title="menu.transferNotes" /> },
          { path: 'stocuri/de-primit', element: <ReceiptsPage /> },
          { path: 'stocuri/incarcari-descarcari', element: <StockDocumentsPage key="ni" types={['NI', 'ND', 'RC']} title="menu.loadUnload" /> },
          { path: 'stocuri/bonuri-consum', element: <StockDocumentsPage key="bc" types={['BC']} title="menu.consumption" /> },
          { path: 'stocuri/custodie', element: <StockDocumentsPage key="cu" types={['CI', 'CE']} title="menu.custody" /> },
          { path: 'stocuri/predare-produse', element: <StockDocumentsPage key="pf" types={['PF']} title="menu.productionNotes" /> },
          { path: 'stocuri/registru', element: <MovementsPage /> },
          { path: 'stocuri/loturi', element: <LotsPage /> },
          { path: 'stocuri/loturi/alegere', element: <LotProposalPage /> },
          { path: 'stocuri/disponibil', element: <AvailabilityPage /> },
          { path: 'stocuri/disponibil/proiectat', element: <ProjectedAvailabilityPage /> },
          { path: 'stocuri/rezervari', element: <ReservationsPage /> },
          { path: 'stocuri/rezervari/preluare', element: <TakeOverPage /> },
          { path: 'stocuri/inventar', element: <InventoryCountsPage /> },
          { path: 'stocuri/inventar/lista', element: <CountListPage /> },
          { path: 'stocuri/inventar/diferente', element: <CountDifferencesPage /> },
          { path: 'stocuri/inventar/finalizare', element: <CountFinalizePage /> },
          { path: 'stocuri/inventar/norme', element: <CountNormsPage /> },
          { path: 'stocuri/inventar/rapoarte', element: <CountReportsPage /> },
          { path: 'stocuri/cereri-asteptare', element: <WaitingRequestsPage /> },
          { path: 'stocuri/serii', element: <SerialsPage /> },
          { path: 'stocuri/trasabilitate', element: <LotTracePage /> },
          { path: 'stocuri/retrageri', element: <RecallsPage /> },
          { path: 'stocuri/schimbari-lot', element: <LotChangesPage /> },
          { path: 'stocuri/rapoarte/expirari', element: <ExpiriesPage /> },
          { path: 'stocuri/rapoarte/balanta', element: <StockIntervalPage key="balance" balance /> },
          { path: 'stocuri/rapoarte/stoc-la-data', element: <StockAtDatePage /> },
          { path: 'stocuri/rapoarte/stoc-pe-interval', element: <StockIntervalPage key="interval" /> },
          { path: 'stocuri/rapoarte/fisa-magazie', element: <StockCardPage /> },
          { path: 'stocuri/rapoarte/concordanta', element: <StockReconciliationPage /> },
          { path: 'stocuri/rapoarte/vechime', element: <StockAgingPage /> },
          { path: 'stocuri/rapoarte/sub-minim', element: <StockBelowMinPage /> },
          { path: 'stocuri/rapoarte/rotatie', element: <StockRotationPage /> },
          { path: 'stocuri/evaluare/costuri-adaugate', element: <LandedCostsPage /> },
          { path: 'stocuri/evaluare/modificari-pret', element: <RetailPriceChangesPage /> },
          { path: 'stocuri/evaluare/descarcare-amanunt', element: <RetailDischargePage /> },
          { path: 'stocuri/evaluare/straturi', element: <CostLayersPage /> },
          { path: 'stocuri/evaluare/schimbare-metoda', element: <ValuationChangePage /> },
          { path: 'stocuri/evaluare/recalculare', element: <CostRecalcPage /> },
          { path: 'finante/trezorerie/casa', element: <CashDeskPage /> },
          { path: 'finante/trezorerie/casa/document', element: <CashDocumentPage /> },
          { path: 'finante/trezorerie/registru', element: <CashRegisterPage /> },
          { path: 'finante/trezorerie/avansuri', element: <AdvancesPage /> },
          { path: 'finante/trezorerie/deconturi', element: <ExpenseReportsPage /> },
          { path: 'finante/banca/extrase', element: <BankStatementsPage /> },
          { path: 'finante/banca/extras-de-cont', element: <BankReconcilePage /> },
          { path: 'finante/banca/ordine-de-plata', element: <PaymentOrdersPage /> },
          { path: 'finante/banca/reguli', element: <MatchingRulesPage /> },
          { path: 'finante/decontari/solduri', element: <PartnerBalancesPage /> },
          { path: 'finante/decontari/parteneri/:id', element: <PartnerFinancePage /> },
          { path: 'finante/decontari/alocare', element: <AllocationPage /> },
          { path: 'finante/decontari/scadentar', element: <DueSchedulePage /> },
          { path: 'finante/decontari/compensari', element: <CompensationsPage /> },
          { path: 'finante/planificare/propuneri', element: <PaymentProposalsPage /> },
          { path: 'finante/planificare/propuneri/:id', element: <PaymentProposalsPage /> },
          { path: 'finante/planificare/de-aprobat', element: <PaymentApprovalsPage /> },
          { path: 'finante/planificare/prognoza', element: <CashFlowForecastPage /> },
          { path: 'finante/planificare/sume', element: <CashFlowPlanItemsPage /> },
          { path: 'finante/decontari/efecte', element: <CommercialPapersPage /> },
          { path: 'finante/decontari/confirmari', element: <BalanceConfirmationsPage /> },
          { path: 'finante/decontari/penalitati', element: <PenaltiesPage /> },
          { path: 'finante/valuta/reevaluare', element: <FxRevaluationPage /> },
          { path: 'finante/valuta/diferente', element: <FxDifferencesPage /> },
          { path: 'finante/valuta/pozitie', element: <FxExposurePage /> },
          { path: 'finante/contabilitate/note', element: <JournalEntriesPage /> },
          { path: 'finante/contabilitate/note/noua', element: <ManualEntryPage /> },
          { path: 'finante/contabilitate/note/:id', element: <ManualEntryPage /> },
          { path: 'finante/contabilitate/de-contat', element: <PostingQueuePage /> },
          { path: 'finante/contabilitate/note-recurente', element: <RecurringEntriesPage /> },
          { path: 'finante/contabilitate/modele-contare', element: <PostingModelsPage /> },
          { path: 'finante/contabilitate/conturi-implicite', element: <DefaultAccountsPage /> },
          { path: 'finante/contabilitate/plan-de-conturi', element: <ChartOfAccountsPage /> },
          { path: 'finante/contabilitate/planuri-alternative', element: <AltChartsPage /> },
          { path: 'finante/contabilitate/reguli-mapare', element: <MappingRulesPage /> },
          { path: 'finante/contabilitate/verificare-mapare', element: <MappingCheckPage /> },
          { path: 'finante/contabilitate/perioade', element: <AccountingPeriodsPage /> },
          { path: 'finante/inchideri/luna', element: <MonthClosePage /> },
          { path: 'finante/inchideri/concordante', element: <ReconciliationPage /> },
          { path: 'finante/inchideri/note', element: <ClosingEntriesPage /> },
          { path: 'finante/inchideri/anul', element: <YearClosePage /> },
          { path: 'finante/rapoarte/balanta', element: <TrialBalancePage /> },
          { path: 'finante/rapoarte/fisa-contului', element: <AccountLedgerPage /> },
          { path: 'finante/rapoarte/cartea-mare', element: <GeneralLedgerPage /> },
          { path: 'finante/rapoarte/situatii-financiare', element: <FinancialStatementsPage /> },
          { path: 'finante/rapoarte/balanta-de-grup', element: <GroupBalancePage /> },
          { path: 'finante/rapoarte/rapoarte-definite', element: <DefinedReportsPage /> },
          { path: 'finante/declaratii/calendar', element: <TaxCalendarPage /> },
          { path: 'finante/declaratii/decont-tva', element: <VatReturnPage /> },
          { path: 'finante/declaratii/jurnale-tva', element: <VatJournalPage /> },
          { path: 'finante/declaratii/saf-t', element: <SaftPage /> },
          { path: 'finante/declaratii/impozit-profit', element: <ProfitTaxPage /> },
          { path: 'achizitii/comenzi', element: <OrdersPage /> },
          { path: 'achizitii/comenzi/nou', element: <NewOrderPage /> },
          { path: 'achizitii/comenzi/:id', element: <OrderPage /> },
          { path: 'achizitii/comenzi/:id/editeaza', element: <EditOrderPage /> },
          { path: 'achizitii/comenzi/:id/trimite', element: <OrderSendPage /> },
          { path: 'achizitii/comenzi/:id/confirmare', element: <OrderConfirmationPage /> },
          { path: 'achizitii/comenzi/:id/revizii', element: <OrderRevisionsPage /> },
          { path: 'achizitii/receptii', element: <PurchaseReceiptsPage /> },
          { path: 'achizitii/receptii/nou', element: <NewManualReceiptPage /> },
          { path: 'achizitii/receptii/avize/nou', element: <NewManualNotePage /> },
          { path: 'achizitii/receptii/avize/:id', element: <DeliveryNotePage /> },
          { path: 'achizitii/receptii/:id', element: <ReceiptPage /> },
          { path: 'achizitii/receptii/:id/tipar', element: <ReceiptPrintPage /> },
          { path: 'achizitii/retururi', element: <ReturnsPage /> },
          { path: 'achizitii/referate', element: <PurchaseRequestsPage /> },
          { path: 'achizitii/referate/nou', element: <NewPurchaseRequestPage /> },
          { path: 'achizitii/referate/:id', element: <PurchaseRequestPage /> },
          { path: 'achizitii/referate/:id/modifica', element: <EditPurchaseRequestPage /> },
          { path: 'achizitii/necesar', element: <PurchaseNeedsPage /> },
          { path: 'achizitii/necesar/:id', element: <PurchaseNeedPage /> },
          { path: 'achizitii/cereri-oferta', element: <RfqsPage /> },
          { path: 'achizitii/cereri-oferta/noua', element: <NewRfqPage /> },
          { path: 'achizitii/cereri-oferta/:id', element: <RfqPage /> },
          { path: 'achizitii/cereri-oferta/:id/comparare', element: <QuotationComparisonPage /> },
          { path: 'achizitii/oferte', element: <QuotationsPage /> },
          { path: 'achizitii/oferte/noua', element: <NewQuotationPage /> },
          { path: 'achizitii/oferte/:id', element: <QuotationPage /> },
          { path: 'achizitii/reguli-aprobare', element: <ApprovalRulesPage /> },
          { path: 'achizitii/rapoarte', element: <PurchaseReportsPage /> },
          { path: 'achizitii/rapoarte/tablou', element: <PurchasingDashboardPage /> },
          { path: 'achizitii/rapoarte/performanta', element: <SupplierRankingPage /> },
          { path: 'achizitii/rapoarte/performanta/:id', element: <SupplierPerformancePage /> },
          { path: 'achizitii/rapoarte/evaluari', element: <SupplierEvaluationsPage /> },
          { path: 'achizitii/rapoarte/evaluari/:id', element: <SupplierEvaluationPage /> },
          { path: 'achizitii/rapoarte/drum', element: <DocumentTracePage /> },
          { path: 'achizitii/rapoarte/analiza', element: <PurchaseAnalysisPage /> },
          { path: 'achizitii/rapoarte/exceptii', element: <ExceptionLogPage /> },
          { path: 'achizitii/dvi', element: <CustomsDeclarationsPage /> },
          { path: 'achizitii/dvi/:id', element: <CustomsDeclarationPage /> },
          { path: 'achizitii/repartizari', element: <LandedCostPage /> },
          { path: 'achizitii/importuri', element: <ImportShipmentsPage /> },
          { path: 'achizitii/importuri/:id', element: <ImportShipmentPage /> },
          { path: 'achizitii/rate-vamale', element: <CustomsTariffPage /> },
          { path: 'configurare/nomenclatoare/nc8', element: <CnCodesPage /> },
          { path: 'configurare/adrese-siruta', element: <AddressCityPage /> },
          { path: 'configurare/nomenclatoare/import-ins', element: <NomenclatureImportPage /> },
          { path: 'configurare/nomenclatoare/comert-exterior', element: <TradeNomenclaturesPage /> },
          { path: 'achizitii/retururi/:id', element: <ReturnPage /> },
          { path: 'achizitii/facturi', element: <InvoicesPage /> },
          { path: 'achizitii/facturi/inbox', element: <InboxPage /> },
          { path: 'achizitii/facturi/nou', element: <NewInvoicePage /> },
          { path: 'achizitii/facturi/:id', element: <InvoicePage /> },
          { path: 'achizitii/facturi/:id/modifica', element: <EditInvoicePage /> },
          { path: 'achizitii/furnizori/catalog', element: <CatalogPage /> },
          { path: 'achizitii/furnizori/preturi', element: <PricesPage /> },
          { path: 'nomenclatoare/articole', element: <ItemsPage /> },
          { path: 'nomenclatoare/familii-articole', element: <ItemFamiliesPage /> },
          { path: 'vanzari/clienti', element: <CustomersPage /> },
          { path: 'vanzari/catalog-clienti', element: <CustomerCatalogPage /> },
          { path: 'vanzari/agenti', element: <AgentsPage /> },
          { path: 'vanzari/preturi', element: <PriceListsPage /> },
          { path: 'vanzari/modificari-pret', element: <PriceChangesPage /> },
          { path: 'vanzari/pret-articol', element: <PriceQuotePage /> },
          { path: 'vanzari/oferte', element: <QuotesPage /> },
          { path: 'vanzari/oferte/nou', element: <NewQuotePage /> },
          { path: 'vanzari/oferte/:id', element: <QuotePage /> },
          { path: 'vanzari/oferte/:id/editeaza', element: <EditQuotePage /> },
          { path: 'vanzari/oferte/:id/revizie', element: <ReviseQuotePage /> },
          { path: 'vanzari/comenzi', element: <SalesOrdersPage /> },
          { path: 'vanzari/comenzi/nou', element: <NewSalesOrderPage /> },
          { path: 'vanzari/comenzi/:id', element: <SalesOrderPage /> },
          { path: 'vanzari/comenzi/:id/editeaza', element: <EditSalesOrderPage /> },
          { path: 'vanzari/comenzi/:id/revizie', element: <ReviseSalesOrderPage /> },
          { path: 'vanzari/comenzi/:id/confirmare', element: <ConfirmSalesOrderPage /> },
          { path: 'vanzari/proforme', element: <ProformasPage /> },
          { path: 'vanzari/proforme/nou', element: <NewProformaPage /> },
          { path: 'vanzari/proforme/:id', element: <ProformaPage /> },
          { path: 'vanzari/proforme/:id/editeaza', element: <EditProformaPage /> },
          { path: 'vanzari/aprobari', element: <SalesApprovalsPage /> },
          { path: 'vanzari/import-comenzi', element: <OrderImportsPage /> },
          { path: 'vanzari/import-comenzi/:id', element: <OrderImportPage /> },
          { path: 'vanzari/avize', element: <SalesDeliveryNotesPage /> },
          { path: 'vanzari/avize/nou', element: <NewSalesDeliveryNotePage /> },
          { path: 'vanzari/avize/nefacturate', element: <UninvoicedNotesPage /> },
          { path: 'vanzari/avize/:id', element: <SalesDeliveryNotePage /> },
          { path: 'vanzari/dispozitii', element: <DeliveryOrdersPage /> },
          { path: 'vanzari/dispozitii/:id', element: <DeliveryOrderPage /> },
          { path: 'vanzari/livrari', element: <DeliveryPlansPage /> },
          { path: 'vanzari/livrari/nou', element: <NewDeliveryPlanPage /> },
          { path: 'vanzari/livrari/:id', element: <DeliveryPlanPage /> },
          { path: 'vanzari/livrari/:id/editeaza', element: <EditDeliveryPlanPage /> },
          { path: 'vanzari/consignatie', element: <ConsignmentPage /> },
          { path: 'vanzari/consignatie/rapoarte/:id', element: <ConsignmentReportPage /> },
          { path: 'vanzari/facturi', element: <SalesInvoicesPage /> },
          { path: 'vanzari/facturi/nou', element: <NewSalesInvoicePage /> },
          { path: 'vanzari/facturi/:id', element: <SalesInvoicePage /> },
          { path: 'vanzari/facturi/:id/diferenta-pret', element: <PriceDifferencePage /> },
          { path: 'vanzari/retururi', element: <SalesReturnsPage /> },
          { path: 'vanzari/retururi/nou', element: <NewSalesReturnPage /> },
          { path: 'vanzari/retururi/:id', element: <SalesReturnPage /> },
          { path: 'vanzari/note-credit', element: <CreditNotesPage /> },
          { path: 'vanzari/note-credit/reducere', element: <ValueCreditPage /> },
          { path: 'vanzari/discounturi', element: <DiscountRulesPage /> },
          { path: 'vanzari/rabaturi', element: <RebatesPage /> },
          { path: 'vanzari/rabaturi/deconturi/:id', element: <RebateSettlementPage /> },
          { path: 'vanzari/rapoarte', element: <SalesDashboardPage /> },
          { path: 'vanzari/rapoarte/marja', element: <SalesMarginPage /> },
          { path: 'vanzari/rapoarte/servire', element: <ServiceLevelPage /> },
          { path: 'vanzari/rapoarte/catalog', element: <SalesCatalogReportsPage /> },
          { path: 'vanzari/tinte', element: <SalesTargetsPage /> },
          { path: 'vanzari/comisioane', element: <CommissionStatementsPage /> },
          { path: 'vanzari/drumul-documentului', element: <SalesTracePage /> },
          { path: 'vanzari/jurnal-exceptii', element: <SalesExceptionLogPage /> },
          { path: 'vanzari/facturare-masa', element: <MassInvoicingPage /> },
          { path: 'vanzari/facturi-avans', element: <AdvanceInvoicesPage /> },
          { path: 'vanzari/e-factura', element: <EInvoicesPage /> },
          { path: 'vanzari/facturare-recurenta', element: <BillingPlansPage /> },
          { path: 'vanzari/facturare-recurenta/nou', element: <BillingPlanFormPage /> },
          { path: 'vanzari/facturare-recurenta/:id', element: <BillingPlanPage /> },
          { path: 'vanzari/facturare-recurenta/:id/editeaza', element: <BillingPlanFormPage /> },
          { path: 'admin/config', element: <ConfigPage /> },
          // Fiecare tab din registru are ruta lui: un tab nou nu mai cere o ruta scrisa separat.
          ...CONFIG_TABS.map((tab) => ({ path: `admin/config/${tab.slug}`, element: <ConfigPage /> })),
          { path: 'cont/2fa', element: <TwoFactorPage /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
];

export const createRouter = () => createBrowserRouter(routes);
