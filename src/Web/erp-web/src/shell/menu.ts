import { Boxes, BookOpen, Building2, Calculator, CircleHelp, House, Landmark, Settings, ShoppingCart, Store, Wallet, type LucideIcon } from 'lucide-react';
import type { TextKey } from '../i18n';

/** O intrare de meniu: apare numai daca modulul e activ in licenta si utilizatorul are permisiunea (UI-07). */
export interface MenuItem {
  readonly id: string;
  readonly label: TextKey;
  readonly path: string;
  /** Iconita Lucide (ST6); numai Acasa o are, ecranele din grupuri raman text. */
  readonly icon?: LucideIcon;
  /** Codul modulului din licenta; lipsa = disponibila oricarui utilizator autentificat. */
  readonly module?: string;
  /** Submeniul din grup (de ex. Trezorerie); lipsa = intrarea sta direct in grup. */
  readonly section?: TextKey;
  /** Permisiunea de vizualizare a ecranului (o lista = oricare dintre ele); lipsa = fara permisiune speciala. */
  readonly permission?: string | readonly string[];
}

/** Un grup de meniu pe modul; apare numai daca are cel putin o intrare vizibila. */
export interface MenuGroup {
  readonly module: string;
  /** Eticheta grupului; implicit numele modulului. */
  readonly label?: TextKey;
  /** Iconita Lucide a modulului (ST6). */
  readonly icon: LucideIcon;
  readonly items: readonly MenuItem[];
}

export interface MenuAccess {
  readonly modules: readonly string[];
  readonly permissions: readonly string[];
}

/** Deconturile de cheltuieli le vede oricine le întocmește, le aprobă sau le validează (F1 8), ca pe server. */
export const EXPENSE_REPORT_PERMISSIONS = ['Fin.ExpenseReport.Create', 'Fin.ExpenseReport.Approve', 'Fin.ExpenseReport.Validate'] as const;

/** Un document de stoc il vede in meniu oricine il intocmeste sau il valideaza (drepturi care se acorda separat, R249); `more` = alt drept pe el. */
const documentRights = (group: string, ...more: readonly string[]): readonly string[] => ['Edit', 'Validate', ...more].map((right) => `Inv.${group}.${right}`);

/** Permisiunile tab-urilor din Administrare › Configurare: intrarea de meniu apare cu oricare dintre ele. */
export const CONFIG_PERMISSIONS = [
  'Core.NumberSeries.Manage',
  'Core.Precision.Manage',
  'Core.Nomenclature.Manage',
  'Core.ExchangeRate.ManageManual',
  'Core.Dimension.Manage',
  'Core.Company.Manage',
  'Core.Property.Manage',
  'Core.Role.Manage',
  'Core.Audit.View',
  'Core.Settings.Manage',
  'Core.Import.Run',
  'Core.License.Manage',
  'Core.Partner.Manage',
  'Core.Item.Manage',
  'Fin.Treasury.Configure',
  'Fin.CashLimit.Manage',
  'Fin.BankFormat.Manage',
  'Fin.OpeningBalance.Import',
  'Fin.Fx.Settings',
  'Inv.Settings.Manage',
  'Purch.Settings.Manage',
  'Sales.Settings.Manage',
  'Sales.Nomenclature.Manage',
  'Intg.Connection.View',
  'Intg.Connection.Manage',
  'FixedAssets.Configuration.View',
  'FixedAssets.Nomenclature.Manage',
] as const;

export const homeItem: MenuItem = { id: 'home', label: 'menu.home', path: '/', icon: House };

/** Manualul aplicatiei (ajutorul, nivelul 3): disponibil oricarui utilizator; capitolele modulelor nelicentiate nu apar. */
export const helpItem: MenuItem = { id: 'help', label: 'menu.help', path: '/ajutor', icon: CircleHelp };

/** Ecranele modulelor se adauga aici pe masura ce sunt implementate (etapele 4-10 ale Nucleului, apoi celelalte module). */
export const menuGroups: readonly MenuGroup[] = [
  {
    module: 'Core',
    label: 'menu.nomenclatures',
    icon: BookOpen,
    items: [
      { id: 'partners', label: 'menu.partners', path: '/nomenclatoare/parteneri', module: 'Core', permission: 'Core.Partner.View' },
      { id: 'items', label: 'menu.items', path: '/nomenclatoare/articole', module: 'Core', permission: 'Core.Item.View' },
      { id: 'item-families', label: 'menu.itemFamilies', path: '/nomenclatoare/familii-articole', module: 'Core', permission: 'Core.Item.View' },
      { id: 'cn-codes', label: 'menu.cnCodes', path: '/configurare/nomenclatoare/nc8', module: 'Core', permission: 'Core.Item.View' },
      {
        id: 'trade-nomenclatures',
        label: 'menu.tradeNomenclatures',
        path: '/configurare/nomenclatoare/comert-exterior',
        module: 'Core',
        permission: 'Core.Item.View',
      },
      { id: 'ins-import', label: 'menu.insImport', path: '/configurare/nomenclatoare/import-ins', module: 'Core', permission: 'Core.CnNomenclature.Manage' },
      {
        id: 'address-city',
        label: 'menu.addressCity',
        path: '/configurare/adrese-siruta',
        module: 'Core',
        permission: ['Core.Company.Manage', 'Core.Partner.Manage'],
      },
    ],
  },
  // Finanțe (F1-F5) si Contabilitate (C1-C5) sunt acelasi modul licentiat, dar meniuri separate:
  // un utilizator cu drepturi numai pe una dintre parti vede numai meniul ei (grupul fara intrari permise dispare).
  {
    module: 'Finance',
    label: 'menu.finance',
    icon: Wallet,
    items: [
      {
        id: 'treasury-accounts',
        label: 'menu.treasuryAccounts',
        path: '/finante/trezorerie/conturi',
        section: 'menu.treasury',
        module: 'Finance',
        permission: 'Fin.TreasuryAccount.View',
      },
      { id: 'cash-desk', label: 'menu.cashDesk', path: '/finante/trezorerie/casa', section: 'menu.treasury', module: 'Finance', permission: 'Fin.Cash.View' },
      {
        id: 'cash-register',
        label: 'menu.cashRegister',
        path: '/finante/trezorerie/registru',
        section: 'menu.treasury',
        module: 'Finance',
        permission: 'Fin.Cash.View',
      },
      {
        id: 'advances',
        label: 'menu.advances',
        path: '/finante/trezorerie/avansuri',
        section: 'menu.treasury',
        module: 'Finance',
        permission: 'Fin.Advance.Manage',
      },
      {
        id: 'expense-reports',
        label: 'menu.expenseReports',
        path: '/finante/trezorerie/deconturi',
        section: 'menu.treasury',
        module: 'Finance',
        permission: EXPENSE_REPORT_PERMISSIONS,
      },
      {
        id: 'bank-statements',
        label: 'menu.bankStatements',
        path: '/finante/banca/extrase',
        section: 'menu.bank',
        module: 'Finance',
        permission: 'Fin.Bank.View',
      },
      {
        id: 'bank-reconcile',
        label: 'menu.bankReconcile',
        path: '/finante/banca/extras-de-cont',
        section: 'menu.bank',
        module: 'Finance',
        permission: 'Fin.Bank.View',
      },
      {
        id: 'payment-orders',
        label: 'menu.paymentOrders',
        path: '/finante/banca/ordine-de-plata',
        section: 'menu.bank',
        module: 'Finance',
        permission: 'Fin.Bank.View',
      },
      {
        id: 'matching-rules',
        label: 'menu.matchingRules',
        path: '/finante/banca/reguli',
        section: 'menu.bank',
        module: 'Finance',
        permission: 'Fin.Bank.View',
      },
      {
        id: 'partner-balances',
        label: 'menu.partnerBalances',
        path: '/finante/decontari/solduri',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'allocation',
        label: 'menu.allocation',
        path: '/finante/decontari/alocare',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'due-schedule',
        label: 'menu.dueSchedule',
        path: '/finante/decontari/scadentar',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'compensations',
        label: 'menu.compensations',
        path: '/finante/decontari/compensari',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'commercial-papers',
        label: 'menu.commercialPapers',
        path: '/finante/decontari/efecte',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'balance-confirmations',
        label: 'menu.balanceConfirmations',
        path: '/finante/decontari/confirmari',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'penalties',
        label: 'menu.penalties',
        path: '/finante/decontari/penalitati',
        section: 'menu.settlements',
        module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      {
        id: 'payment-proposals',
        label: 'menu.paymentProposals',
        path: '/finante/planificare/propuneri',
        section: 'menu.planning',
        module: 'Finance',
        permission: 'Fin.PaymentProposal.View',
      },
      {
        id: 'payment-approvals',
        label: 'menu.paymentApprovals',
        path: '/finante/planificare/de-aprobat',
        section: 'menu.planning',
        module: 'Finance',
        permission: 'Fin.PaymentProposal.Approve',
      },
      {
        id: 'cash-flow-forecast',
        label: 'menu.cashFlow',
        path: '/finante/planificare/prognoza',
        section: 'menu.planning',
        module: 'Finance',
        permission: 'Fin.CashFlow.View',
      },
      {
        id: 'cash-flow-plan',
        label: 'menu.plannedAmounts',
        path: '/finante/planificare/sume',
        section: 'menu.planning',
        module: 'Finance',
        permission: 'Fin.CashFlow.View',
      },
      {
        id: 'fx-revaluation',
        label: 'menu.fxRevaluation',
        path: '/finante/valuta/reevaluare',
        section: 'menu.fx',
        module: 'Finance',
        permission: 'Fin.Fx.View',
      },
      {
        id: 'fx-differences',
        label: 'menu.fxDifferences',
        path: '/finante/valuta/diferente',
        section: 'menu.fx',
        module: 'Finance',
        permission: 'Fin.Fx.View',
      },
      { id: 'fx-exposure', label: 'menu.fxExposure', path: '/finante/valuta/pozitie', section: 'menu.fx', module: 'Finance', permission: 'Fin.Fx.View' },
    ],
  },
  {
    module: 'Finance',
    label: 'menu.accounting',
    icon: Calculator,
    items: [
      {
        id: 'chart-of-accounts',
        label: 'menu.chartOfAccounts',
        path: '/finante/contabilitate/plan-de-conturi',
        section: 'menu.chartsSection',
        module: 'Finance',
        permission: 'Fin.Account.View',
      },
      {
        id: 'alt-charts',
        label: 'menu.altCharts',
        path: '/finante/contabilitate/planuri-alternative',
        section: 'menu.chartsSection',
        module: 'Finance',
        permission: 'Fin.Account.View',
      },
      {
        id: 'mapping-rules',
        label: 'menu.mappingRules',
        path: '/finante/contabilitate/reguli-mapare',
        section: 'menu.chartsSection',
        module: 'Finance',
        permission: 'Fin.Account.View',
      },
      {
        id: 'mapping-check',
        label: 'menu.mappingCheck',
        path: '/finante/contabilitate/verificare-mapare',
        section: 'menu.chartsSection',
        module: 'Finance',
        permission: 'Fin.Account.View',
      },
      {
        id: 'journal-entries',
        label: 'menu.journalEntries',
        path: '/finante/contabilitate/note',
        section: 'menu.entriesSection',
        module: 'Finance',
        permission: 'Fin.JournalEntry.View',
      },
      {
        id: 'posting-models',
        label: 'menu.postingModels',
        path: '/finante/contabilitate/modele-contare',
        section: 'menu.entriesSection',
        module: 'Finance',
        permission: 'Fin.PostingModel.View',
      },
      {
        id: 'posting-queue',
        label: 'menu.postingQueue',
        path: '/finante/contabilitate/de-contat',
        section: 'menu.entriesSection',
        module: 'Finance',
        permission: 'Fin.JournalEntry.View',
      },
      {
        id: 'recurring-entries',
        label: 'menu.recurringEntries',
        path: '/finante/contabilitate/note-recurente',
        section: 'menu.entriesSection',
        module: 'Finance',
        permission: 'Fin.JournalEntry.View',
      },
      {
        id: 'default-accounts',
        label: 'menu.defaultAccounts',
        path: '/finante/contabilitate/conturi-implicite',
        section: 'menu.entriesSection',
        module: 'Finance',
        permission: 'Fin.Account.View',
      },
      {
        id: 'periods',
        label: 'menu.periods',
        path: '/finante/contabilitate/perioade',
        section: 'menu.closing',
        module: 'Finance',
        permission: 'Fin.Period.View',
      },
      {
        id: 'month-close',
        label: 'menu.monthClose',
        path: '/finante/inchideri/luna',
        section: 'menu.closing',
        module: 'Finance',
        permission: 'Fin.Period.View',
      },
      {
        id: 'reconciliation',
        label: 'menu.reconciliation',
        path: '/finante/inchideri/concordante',
        section: 'menu.closing',
        module: 'Finance',
        permission: 'Fin.Period.View',
      },
      {
        id: 'closing-entries',
        label: 'menu.closingEntries',
        path: '/finante/inchideri/note',
        section: 'menu.closing',
        module: 'Finance',
        permission: 'Fin.Period.View',
      },
      { id: 'year-close', label: 'menu.yearClose', path: '/finante/inchideri/anul', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      {
        id: 'trial-balance',
        label: 'menu.trialBalance',
        path: '/finante/rapoarte/balanta',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.TrialBalance',
      },
      {
        id: 'account-ledger',
        label: 'menu.accountLedger',
        path: '/finante/rapoarte/fisa-contului',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.TrialBalance',
      },
      {
        id: 'general-ledger',
        label: 'menu.generalLedger',
        path: '/finante/rapoarte/cartea-mare',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.TrialBalance',
      },
      {
        id: 'statements',
        label: 'menu.statements',
        path: '/finante/rapoarte/situatii-financiare',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.Statements',
      },
      {
        id: 'group-balance',
        label: 'menu.groupBalance',
        path: '/finante/rapoarte/balanta-de-grup',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.Group',
      },
      {
        id: 'defined-reports',
        label: 'menu.definedReports',
        path: '/finante/rapoarte/rapoarte-definite',
        section: 'menu.reports',
        module: 'Finance',
        permission: 'Fin.Report.TrialBalance',
      },
      {
        id: 'tax-calendar',
        label: 'menu.taxCalendar',
        path: '/finante/declaratii/calendar',
        section: 'menu.declarations',
        module: 'Finance',
        permission: 'Fin.Tax.View',
      },
      {
        id: 'vat-return',
        label: 'menu.vatReturn',
        path: '/finante/declaratii/decont-tva',
        section: 'menu.declarations',
        module: 'Finance',
        permission: 'Fin.Tax.View',
      },
      {
        id: 'vat-journal',
        label: 'menu.vatJournal',
        path: '/finante/declaratii/jurnale-tva',
        section: 'menu.declarations',
        module: 'Finance',
        permission: 'Fin.Tax.View',
      },
      { id: 'saft', label: 'menu.saft', path: '/finante/declaratii/saf-t', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
      {
        id: 'profit-tax',
        label: 'menu.profitTax',
        path: '/finante/declaratii/impozit-profit',
        section: 'menu.declarations',
        module: 'Finance',
        permission: 'Fin.Tax.View',
      },
    ],
  },
  {
    module: 'Inventory',
    icon: Boxes,
    items: [
      { id: 'warehouses', label: 'menu.warehouses', path: '/stocuri/gestiuni', module: 'Inventory', permission: 'Inv.Warehouse.View' },
      { id: 'depots', label: 'menu.depots', path: '/stocuri/depozite', module: 'Inventory', permission: 'Inv.Warehouse.View' },
      { id: 'transfer-notes', label: 'menu.transferNotes', path: '/stocuri/note-predare', module: 'Inventory', permission: documentRights('Transfer') },
      { id: 'receipts', label: 'menu.receipts', path: '/stocuri/de-primit', module: 'Inventory', permission: documentRights('Transfer') },
      {
        id: 'load-unload',
        label: 'menu.loadUnload',
        path: '/stocuri/incarcari-descarcari',
        module: 'Inventory',
        permission: documentRights('LoadUnload', 'Approve'),
      },
      { id: 'consumption', label: 'menu.consumption', path: '/stocuri/bonuri-consum', module: 'Inventory', permission: documentRights('Consumption') },
      { id: 'custody', label: 'menu.custody', path: '/stocuri/custodie', module: 'Inventory', permission: documentRights('Custody') },
      {
        id: 'production-notes',
        label: 'menu.productionNotes',
        path: '/stocuri/predare-produse',
        module: 'Inventory',
        permission: documentRights('ProductionNote'),
      },
      { id: 'movements', label: 'menu.movements', path: '/stocuri/registru', module: 'Inventory', permission: 'Inv.Document.View' },
      { id: 'availability', label: 'menu.availability', path: '/stocuri/disponibil', module: 'Inventory', permission: 'Inv.Availability.View' },
      { id: 'projected', label: 'menu.projected', path: '/stocuri/disponibil/proiectat', module: 'Inventory', permission: 'Inv.Availability.View' },
      { id: 'reservations', label: 'menu.reservations', path: '/stocuri/rezervari', module: 'Inventory', permission: 'Inv.Reservation.View' },
      { id: 'waiting-requests', label: 'menu.waitingRequests', path: '/stocuri/cereri-asteptare', module: 'Inventory', permission: 'Inv.Reservation.View' },
      { id: 'counts', label: 'menu.counts', path: '/stocuri/inventar', module: 'Inventory', permission: 'Inv.Count.View' },
      { id: 'count-lists', label: 'menu.countLists', path: '/stocuri/inventar/lista', module: 'Inventory', permission: 'Inv.Count.Enter' },
      { id: 'count-differences', label: 'menu.countDifferences', path: '/stocuri/inventar/diferente', module: 'Inventory', permission: 'Inv.Count.View' },
      { id: 'count-norms', label: 'menu.countNorms', path: '/stocuri/inventar/norme', module: 'Inventory', permission: 'Inv.Count.View' },
      { id: 'count-reports', label: 'menu.countReports', path: '/stocuri/inventar/rapoarte', module: 'Inventory', permission: 'Inv.Count.View' },
      { id: 'lots', label: 'menu.lots', path: '/stocuri/loturi', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-proposal', label: 'menu.lotProposal', path: '/stocuri/loturi/alegere', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'serials', label: 'menu.serials', path: '/stocuri/serii', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-trace', label: 'menu.lotTrace', path: '/stocuri/trasabilitate', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'recalls', label: 'menu.recalls', path: '/stocuri/retrageri', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-changes', label: 'menu.lotChanges', path: '/stocuri/schimbari-lot', module: 'Inventory', permission: documentRights('LotChange') },
      { id: 'expiries', label: 'menu.expiries', path: '/stocuri/rapoarte/expirari', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'landed-costs', label: 'menu.landedCosts', path: '/stocuri/evaluare/costuri-adaugate', module: 'Inventory', permission: 'Inv.Cost.View' },
      {
        id: 'retail-price-changes',
        label: 'menu.retailPriceChanges',
        path: '/stocuri/evaluare/modificari-pret',
        module: 'Inventory',
        permission: documentRights('RetailPrice'),
      },
      { id: 'retail-discharge', label: 'menu.retailDischarge', path: '/stocuri/evaluare/descarcare-amanunt', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'cost-layers', label: 'menu.costLayers', path: '/stocuri/evaluare/straturi', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'valuation-change', label: 'menu.valuationChange', path: '/stocuri/evaluare/schimbare-metoda', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'cost-recalc', label: 'menu.costRecalc', path: '/stocuri/evaluare/recalculare', module: 'Inventory', permission: 'Inv.Cost.View' },
      {
        id: 'stock-balance',
        label: 'menu.stockBalance',
        path: '/stocuri/rapoarte/balanta',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-at-date',
        label: 'menu.stockAtDate',
        path: '/stocuri/rapoarte/stoc-la-data',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-interval',
        label: 'menu.stockInterval',
        path: '/stocuri/rapoarte/stoc-pe-interval',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-card',
        label: 'menu.stockCard',
        path: '/stocuri/rapoarte/fisa-magazie',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-reconciliation',
        label: 'menu.stockReconciliation',
        path: '/stocuri/rapoarte/concordanta',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.ViewValue',
      },
      {
        id: 'stock-aging',
        label: 'menu.stockAging',
        path: '/stocuri/rapoarte/vechime',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-below-min',
        label: 'menu.stockBelowMin',
        path: '/stocuri/rapoarte/sub-minim',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.View',
      },
      {
        id: 'stock-rotation',
        label: 'menu.stockRotation',
        path: '/stocuri/rapoarte/rotatie',
        section: 'menu.stockReports',
        module: 'Inventory',
        permission: 'Inv.Report.ViewValue',
      },
    ],
  },
  // Vanzari (02.03): ecranele se adauga pe masura ce pasii planului le livreaza (V1.4: clienti, catalog, agenti; V3+: oferte, comenzi, avize, facturi).
  {
    module: 'Sales',
    icon: Store,
    items: [
      { id: 'sales-quotes', label: 'menu.salesQuotes', path: '/vanzari/oferte', module: 'Sales', permission: 'Sales.Quote.View' },
      { id: 'sales-orders', label: 'menu.salesOrders', path: '/vanzari/comenzi', module: 'Sales', permission: 'Sales.Order.View' },
      { id: 'sales-proformas', label: 'menu.salesProformas', path: '/vanzari/proforme', module: 'Sales', permission: 'Sales.Proforma.View' },
      { id: 'sales-delivery-notes', label: 'menu.salesDeliveryNotes', path: '/vanzari/avize', module: 'Sales', permission: 'Sales.DeliveryNote.View' },
      { id: 'sales-delivery-orders', label: 'menu.salesDeliveryOrders', path: '/vanzari/dispozitii', module: 'Sales', permission: 'Sales.DeliveryOrder.View' },
      { id: 'sales-delivery-plans', label: 'menu.salesDeliveryPlans', path: '/vanzari/livrari', module: 'Sales', permission: 'Sales.DeliveryPlan.Manage' },
      { id: 'sales-consignment', label: 'menu.salesConsignment', path: '/vanzari/consignatie', module: 'Sales', permission: 'Sales.Consignment.Manage' },
      { id: 'sales-uninvoiced', label: 'menu.salesUninvoiced', path: '/vanzari/avize/nefacturate', module: 'Sales', permission: 'Sales.DeliveryNote.View' },
      { id: 'sales-invoices', label: 'menu.salesInvoices', path: '/vanzari/facturi', module: 'Sales', permission: 'Sales.Invoice.View' },
      { id: 'sales-mass-invoicing', label: 'menu.salesMassInvoicing', path: '/vanzari/facturare-masa', module: 'Sales', permission: 'Sales.Invoice.Mass' },
      { id: 'sales-advances', label: 'menu.salesAdvances', path: '/vanzari/facturi-avans', module: 'Sales', permission: 'Sales.Invoice.View' },
      {
        id: 'sales-billing-plans',
        label: 'menu.salesBillingPlans',
        path: '/vanzari/facturare-recurenta',
        module: 'Sales',
        permission: 'Sales.BillingPlan.Manage',
      },
      { id: 'sales-e-invoices', label: 'menu.salesEInvoices', path: '/vanzari/e-factura', module: 'Sales', permission: 'Sales.EInvoice.View' },
      { id: 'sales-returns', label: 'menu.salesReturns', path: '/vanzari/retururi', module: 'Sales', permission: 'Sales.Return.View' },
      { id: 'sales-credit-notes', label: 'menu.salesCreditNotes', path: '/vanzari/note-credit', module: 'Sales', permission: 'Sales.Invoice.View' },
      { id: 'sales-approvals', label: 'menu.salesApprovals', path: '/vanzari/aprobari', module: 'Sales', permission: 'Sales.Approval.Value' },
      { id: 'sales-order-import', label: 'menu.salesOrderImport', path: '/vanzari/import-comenzi', module: 'Sales', permission: 'Sales.Order.Import' },
      { id: 'sales-customers', label: 'menu.salesCustomers', path: '/vanzari/clienti', module: 'Sales', permission: 'Sales.CustomerTerms.View' },
      { id: 'sales-catalog', label: 'menu.salesCatalog', path: '/vanzari/catalog-clienti', module: 'Sales', permission: 'Sales.CustomerTerms.View' },
      { id: 'sales-agents', label: 'menu.salesAgents', path: '/vanzari/agenti', module: 'Sales', permission: 'Sales.CustomerTerms.View' },
      { id: 'sales-price-lists', label: 'menu.salesPriceLists', path: '/vanzari/preturi', module: 'Sales', permission: 'Sales.PriceList.View' },
      { id: 'sales-price-changes', label: 'menu.salesPriceChanges', path: '/vanzari/modificari-pret', module: 'Sales', permission: 'Sales.PriceList.View' },
      { id: 'sales-price-quote', label: 'menu.salesPriceQuote', path: '/vanzari/pret-articol', module: 'Sales', permission: 'Sales.PriceList.View' },
      { id: 'sales-discounts', label: 'menu.salesDiscounts', path: '/vanzari/discounturi', module: 'Sales', permission: 'Sales.Discount.View' },
      { id: 'sales-rebates', label: 'menu.salesRebates', path: '/vanzari/rabaturi', module: 'Sales', permission: 'Sales.Discount.View' },
      {
        id: 'sales-dashboard',
        label: 'menu.salesDashboard',
        path: '/vanzari/rapoarte',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-margin',
        label: 'menu.salesMargin',
        path: '/vanzari/rapoarte/marja',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-targets',
        label: 'menu.salesTargets',
        path: '/vanzari/tinte',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-commissions',
        label: 'menu.salesCommissions',
        path: '/vanzari/comisioane',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Commission.View',
      },
      {
        id: 'sales-service-level',
        label: 'menu.salesServiceLevel',
        path: '/vanzari/rapoarte/servire',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-catalog-reports',
        label: 'menu.salesCatalogReports',
        path: '/vanzari/rapoarte/catalog',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-trace',
        label: 'menu.salesTrace',
        path: '/vanzari/drumul-documentului',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.Report.View',
      },
      {
        id: 'sales-exception-log',
        label: 'menu.salesExceptionLog',
        path: '/vanzari/jurnal-exceptii',
        section: 'sales.menu.reports',
        module: 'Sales',
        permission: 'Sales.ExceptionLog.View',
      },
    ],
  },
  // Achizitii (02.04): ecranele se adauga pe masura ce pasii planului le livreaza (A1.4: furnizori; A3+: comenzi, receptii, facturi).
  {
    module: 'Purchasing',
    icon: ShoppingCart,
    items: [
      { id: 'purchase-orders', label: 'menu.purchaseOrders', path: '/achizitii/comenzi', module: 'Purchasing', permission: 'Purch.Order.View' },
      { id: 'purchase-receipts', label: 'menu.receipts.purch', path: '/achizitii/receptii', module: 'Purchasing', permission: 'Purch.Receipt.View' },
      { id: 'purchase-returns', label: 'menu.returns.purch', path: '/achizitii/retururi', module: 'Purchasing', permission: 'Purch.Receipt.View' },
      { id: 'purchase-invoices', label: 'menu.invoices.purch', path: '/achizitii/facturi', module: 'Purchasing', permission: 'Purch.Invoice.View' },
      { id: 'purchase-inbox', label: 'menu.inbox.purch', path: '/achizitii/facturi/inbox', module: 'Purchasing', permission: 'Purch.Inbox.View' },
      {
        id: 'purchase-requests',
        label: 'menu.purchaseRequests',
        path: '/achizitii/referate',
        section: 'purch.menu.need',
        module: 'Purchasing',
        permission: 'Purch.Request.Create',
      },
      {
        id: 'purchase-needs',
        label: 'menu.purchaseNeeds',
        path: '/achizitii/necesar',
        section: 'purch.menu.need',
        module: 'Purchasing',
        permission: 'Purch.Need.Manage',
      },
      { id: 'rfqs', label: 'menu.rfqs', path: '/achizitii/cereri-oferta', section: 'purch.menu.need', module: 'Purchasing', permission: 'Purch.Rfq.Manage' },
      {
        id: 'quotations',
        label: 'menu.quotations',
        path: '/achizitii/oferte',
        section: 'purch.menu.need',
        module: 'Purchasing',
        permission: 'Purch.Rfq.Manage',
      },
      {
        id: 'approval-rules',
        label: 'menu.approvalRules',
        path: '/achizitii/reguli-aprobare',
        section: 'purch.menu.need',
        module: 'Purchasing',
        permission: 'Purch.Approval.Manage',
      },
      {
        id: 'purch-dashboard',
        label: 'menu.purchDashboard',
        path: '/achizitii/rapoarte/tablou',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Dashboard.View',
      },
      {
        id: 'supplier-performance',
        label: 'menu.supplierPerformance',
        path: '/achizitii/rapoarte/performanta',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Performance.View',
      },
      {
        id: 'supplier-evaluations',
        label: 'menu.supplierEvaluations',
        path: '/achizitii/rapoarte/evaluari',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Performance.View',
      },
      {
        id: 'document-trace',
        label: 'menu.documentTrace',
        path: '/achizitii/rapoarte/drum',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Report.View',
      },
      {
        id: 'purchase-analysis',
        label: 'menu.purchaseAnalysis',
        path: '/achizitii/rapoarte/analiza',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Report.ViewValue',
      },
      {
        id: 'exception-log',
        label: 'menu.exceptionLog',
        path: '/achizitii/rapoarte/exceptii',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.ExceptionLog.View',
      },
      {
        id: 'purchase-reports',
        label: 'menu.purchaseReports',
        path: '/achizitii/rapoarte',
        section: 'purch.menu.reports',
        module: 'Purchasing',
        permission: 'Purch.Report.View',
      },
      { id: 'customs', label: 'menu.customs', path: '/achizitii/dvi', section: 'purch.menu.import', module: 'Purchasing', permission: 'Purch.Customs.View' },
      {
        id: 'purchase-landed-costs',
        label: 'menu.landedCosts.purch',
        path: '/achizitii/repartizari',
        section: 'purch.menu.import',
        module: 'Purchasing',
        permission: 'Purch.LandedCost.Edit',
      },
      {
        id: 'import-shipments',
        label: 'menu.importShipments',
        path: '/achizitii/importuri',
        section: 'purch.menu.import',
        module: 'Purchasing',
        permission: 'Purch.ImportShipment.Manage',
      },
      {
        id: 'customs-tariff',
        label: 'menu.customsTariff',
        path: '/achizitii/rate-vamale',
        section: 'purch.menu.import',
        module: 'Purchasing',
        permission: 'Purch.Customs.View',
      },
      {
        id: 'supplier-catalog',
        label: 'menu.supplierCatalog',
        path: '/achizitii/furnizori/catalog',
        section: 'purch.menu.suppliers',
        module: 'Purchasing',
        permission: 'Purch.SupplierTerms.View',
      },
      {
        id: 'supplier-prices',
        label: 'menu.supplierPrices',
        path: '/achizitii/furnizori/preturi',
        section: 'purch.menu.suppliers',
        module: 'Purchasing',
        permission: 'Purch.PriceList.View',
      },
    ],
  },
  // Mijloace fixe (02.15): M2 registrul (fisele, m2-01/m2-02) si documentele (m2-03…m2-06); M3 amortizarea (amortizarea lunii m3-01, citirile m3-04); M4 operatiile (bonul de miscare m4-01); M1 clasificarea (catalogul HG 2139/2004, grupele, profilurile); setarile si nomenclatoarele sunt in Administrare › Configurare.
  {
    module: 'FixedAssets',
    icon: Building2,
    items: [
      {
        id: 'fa-assets',
        label: 'menu.faAssets',
        path: '/mijloace-fixe/fise',
        section: 'fa.menu.register',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-intakes',
        label: 'menu.faIntakes',
        path: '/mijloace-fixe/intrari',
        section: 'fa.menu.documents',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-pending',
        label: 'menu.faPending',
        path: '/mijloace-fixe/de-preluat',
        section: 'fa.menu.documents',
        module: 'FixedAssets',
        permission: 'FixedAssets.Intake.Create',
      },
      {
        id: 'fa-opening',
        label: 'menu.faOpening',
        path: '/mijloace-fixe/preluare-initiala',
        section: 'fa.menu.documents',
        module: 'FixedAssets',
        permission: 'FixedAssets.Opening.Import',
      },
      {
        id: 'fa-commissionings',
        label: 'menu.faCommissionings',
        path: '/mijloace-fixe/pif',
        section: 'fa.menu.documents',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-constructions',
        label: 'menu.faConstructions',
        path: '/mijloace-fixe/investitii',
        section: 'fa.menu.documents',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-transfers',
        label: 'menu.faTransfers',
        path: '/mijloace-fixe/bonuri-miscare',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-value-changes',
        label: 'menu.faValueChanges',
        path: '/mijloace-fixe/modernizari',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-impairments',
        label: 'menu.faImpairments',
        path: '/mijloace-fixe/deprecieri',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-revaluations',
        label: 'menu.faRevaluations',
        path: '/mijloace-fixe/reevaluari',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-estimates',
        label: 'menu.faEstimates',
        path: '/mijloace-fixe/estimari',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-conservations',
        label: 'menu.faConservations',
        path: '/mijloace-fixe/conservare',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-restructures',
        label: 'menu.faRestructures',
        path: '/mijloace-fixe/restructurari',
        section: 'fa.menu.operations',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-disposals',
        label: 'menu.faDisposals',
        path: '/mijloace-fixe/iesiri',
        section: 'fa.menu.disposals',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-asset-sale-invoices',
        label: 'menu.faAssetSaleInvoices',
        path: '/mijloace-fixe/facturi-vanzare',
        section: 'fa.menu.disposals',
        module: 'Sales',
        permission: 'Sales.Invoice.AssetSale',
      },
      {
        id: 'fa-in-use',
        label: 'menu.faInUse',
        path: '/mijloace-fixe/obiecte-folosinta',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.View',
      },
      {
        id: 'fa-in-use-issues',
        label: 'menu.faInUseIssues',
        path: '/mijloace-fixe/dare-folosinta',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.View',
      },
      {
        id: 'fa-in-use-operations',
        label: 'menu.faInUseOperations',
        path: '/mijloace-fixe/miscari-folosinta',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.View',
      },
      {
        id: 'fa-in-use-sheet',
        label: 'menu.faInUseSheet',
        path: '/mijloace-fixe/fisa-folosinta',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.View',
      },
      {
        id: 'fa-handovers',
        label: 'menu.faHandovers',
        path: '/mijloace-fixe/predari-plecare',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.Handover.Manage',
      },
      {
        id: 'fa-third-party',
        label: 'menu.faThirdParty',
        path: '/mijloace-fixe/bunuri-terti',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.View',
      },
      {
        id: 'fa-my-items',
        label: 'menu.faMyItems',
        path: '/mijloace-fixe/bunurile-mele',
        section: 'fa.menu.inventoryObjects',
        module: 'FixedAssets',
        permission: 'FixedAssets.InUse.ConfirmReceipt',
      },
      {
        id: 'fa-counts',
        label: 'menu.faCounts',
        path: '/mijloace-fixe/inventarieri',
        section: 'fa.menu.counting',
        module: 'FixedAssets',
        permission: 'FixedAssets.Count.View',
      },
      {
        id: 'fa-scan',
        label: 'menu.faScan',
        path: '/mijloace-fixe/scanare',
        section: 'fa.menu.counting',
        module: 'FixedAssets',
        permission: 'FixedAssets.Count.Scan',
      },
      {
        id: 'fa-depreciation',
        label: 'menu.faDepreciation',
        path: '/mijloace-fixe/amortizare',
        section: 'fa.menu.depreciation',
        module: 'FixedAssets',
        permission: 'FixedAssets.Depreciation.View',
      },
      {
        id: 'fa-readings',
        label: 'menu.faReadings',
        path: '/mijloace-fixe/citiri',
        section: 'fa.menu.depreciation',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-tax',
        label: 'menu.faTaxDepreciation',
        path: '/mijloace-fixe/contabil-fiscal',
        section: 'fa.menu.depreciation',
        module: 'FixedAssets',
        permission: 'FixedAssets.Depreciation.View',
      },
      {
        id: 'fa-forecast',
        label: 'menu.faForecast',
        path: '/mijloace-fixe/proiectie',
        section: 'fa.menu.depreciation',
        module: 'FixedAssets',
        permission: 'FixedAssets.Forecast.View',
      },
      {
        id: 'fa-dashboard',
        label: 'menu.faDashboard',
        path: '/mijloace-fixe/tablou-de-bord',
        section: 'fa.menu.register',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.ViewValues',
      },
      {
        id: 'fa-reports',
        label: 'menu.faReports',
        path: '/mijloace-fixe/rapoarte',
        section: 'fa.menu.register',
        module: 'FixedAssets',
        permission: 'FixedAssets.Asset.View',
      },
      {
        id: 'fa-catalog',
        label: 'menu.faCatalog',
        path: '/mijloace-fixe/catalog',
        section: 'fa.menu.classification',
        module: 'FixedAssets',
        permission: 'FixedAssets.Configuration.View',
      },
      {
        id: 'fa-groups',
        label: 'menu.faGroups',
        path: '/mijloace-fixe/grupe',
        section: 'fa.menu.classification',
        module: 'FixedAssets',
        permission: 'FixedAssets.Configuration.View',
      },
      {
        id: 'fa-profiles',
        label: 'menu.faProfiles',
        path: '/mijloace-fixe/profiluri',
        section: 'fa.menu.classification',
        module: 'FixedAssets',
        permission: 'FixedAssets.Configuration.View',
      },
    ],
  },
  // Integrari ANAF (02.14): ecranele de urmarire (i2-01) si validarea XML (i4-01); conexiunile si setarile sunt in Administrare › Configurare.
  {
    module: 'Integrations',
    icon: Landmark,
    items: [
      { id: 'spv-messages', label: 'menu.spvMessages', path: '/integrari/mesaje-spv', module: 'Integrations', permission: 'Intg.Message.View' },
      { id: 'xml-validation', label: 'menu.xmlValidation', path: '/integrari/validare-xml', module: 'Integrations', permission: 'Intg.Validator.Use' },
    ],
  },
  {
    module: 'Core',
    label: 'menu.admin',
    icon: Settings,
    items: [
      { id: 'users', label: 'menu.users', path: '/admin/utilizatori', module: 'Core', permission: 'Core.User.Manage' },
      { id: 'employees', label: 'menu.employees', path: '/admin/angajati', module: 'Core', permission: 'Core.Employee.View' },
      { id: 'companies', label: 'menu.companies', path: '/admin/firme', module: 'Core', permission: 'Core.Company.View' },
      { id: 'config', label: 'menu.config', path: '/admin/config', module: 'Core', permission: CONFIG_PERMISSIONS },
    ],
  },
];

/**
 * Accentul fiecarui modul (10 Interfata si tema vizuala, secțiunea 5): banda de sub antet si marcajul
 * intrarii active din meniu. Modulele fara accent propriu il iau pe cel al familiei lor.
 */
const moduleAccents: Readonly<Record<string, string>> = {
  Core: '--accent-core',
  Finance: '--accent-finance',
  Reporting: '--accent-finance',
  Sales: '--accent-sales',
  Pos: '--accent-sales',
  Crm: '--accent-sales',
  Purchasing: '--accent-purchasing',
  Inventory: '--accent-stock',
  Wms: '--accent-stock',
  Tms: '--accent-stock',
  Manufacturing: '--accent-production',
  Construction: '--accent-production',
  Hr: '--accent-hr',
  Integrations: '--accent-integrations',
  FixedAssets: '--accent-finance',
};

/** Tokenul de accent al modulului; un modul necunoscut primeste accentul Nucleului. */
export function moduleAccent(module: string): string {
  return moduleAccents[module] ?? '--accent-core';
}

/** Modulul ecranului deschis, pentru banda de accent din antet. Potrivirea cea mai lunga castiga. */
export function moduleForPath(groups: readonly MenuGroup[], pathname: string): string {
  let bestModule: string | undefined;
  let bestLength = -1;
  for (const group of groups) {
    for (const item of group.items) {
      const matches = pathname === item.path || pathname.startsWith(`${item.path}/`);
      if (matches && item.path.length > bestLength) {
        bestModule = item.module ?? group.module;
        bestLength = item.path.length;
      }
    }
  }
  return bestModule ?? 'Core';
}

/** Intrarile grupului pe submeniuri, in ordinea primei aparitii; `section` lipsa = intrari directe in grup. */
export function menuSections(items: readonly MenuItem[]): { readonly section: TextKey | undefined; readonly items: MenuItem[] }[] {
  const result: { section: TextKey | undefined; items: MenuItem[] }[] = [];
  for (const item of items) {
    const existing = result.find((entry) => entry.section === item.section);
    if (existing === undefined) {
      result.push({ section: item.section, items: [item] });
    } else {
      existing.items.push(item);
    }
  }
  return result;
}

export function canSee(item: MenuItem, access: MenuAccess): boolean {
  return (
    (item.module === undefined || access.modules.includes(item.module)) &&
    (item.permission === undefined || (typeof item.permission === 'string' ? [item.permission] : item.permission).some((p) => access.permissions.includes(p)))
  );
}

/** Grupurile vizibile, fiecare doar cu intrarile permise; serverul ramane autoritatea pentru drepturi si licenta. */
export function visibleGroups(groups: readonly MenuGroup[], access: MenuAccess): MenuGroup[] {
  return groups
    .filter((group) => access.modules.includes(group.module))
    .map((group) => ({ ...group, items: group.items.filter((item) => canSee(item, access)) }))
    .filter((group) => group.items.length > 0);
}
