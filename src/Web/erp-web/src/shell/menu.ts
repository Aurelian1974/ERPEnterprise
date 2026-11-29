import type { TextKey } from '../i18n';

/** O intrare de meniu: apare numai daca modulul e activ in licenta si utilizatorul are permisiunea (UI-07). */
export interface MenuItem {
  readonly id: string;
  readonly label: TextKey;
  readonly path: string;
  readonly icon: string;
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
  readonly icon: string;
  readonly items: readonly MenuItem[];
}

export interface MenuAccess {
  readonly modules: readonly string[];
  readonly permissions: readonly string[];
}

/** Permisiunile tab-urilor din Administrare › Configurare: intrarea de meniu apare cu oricare dintre ele. */
export const CONFIG_PERMISSIONS = [
  'Core.NumberSeries.Manage', 'Core.Precision.Manage', 'Core.Nomenclature.Manage', 'Core.ExchangeRate.ManageManual', 'Core.Dimension.Manage',
  'Core.Company.Manage', 'Core.Property.Manage', 'Core.Role.Manage', 'Core.Audit.View', 'Core.Settings.Manage', 'Core.Import.Run',
  'Core.License.Manage', 'Core.Partner.Manage', 'Core.Item.Manage', 'Fin.Treasury.Configure', 'Fin.CashLimit.Manage', 'Fin.BankFormat.Manage',
  'Fin.OpeningBalance.Import', 'Fin.Fx.Settings',
] as const;

export const homeItem: MenuItem = { id: 'home', label: 'menu.home', path: '/', icon: '⌂' };

/** Ecranele modulelor se adauga aici pe masura ce sunt implementate (etapele 4-10 ale Nucleului, apoi celelalte module). */
export const menuGroups: readonly MenuGroup[] = [
  {
    module: 'Core',
    label: 'menu.nomenclatures',
    icon: '▤',
    items: [
      { id: 'partners', label: 'menu.partners', path: '/nomenclatoare/parteneri', icon: '', module: 'Core', permission: 'Core.Partner.View' },
      { id: 'items', label: 'menu.items', path: '/nomenclatoare/articole', icon: '', module: 'Core', permission: 'Core.Item.View' },
    ],
  },
  // Finanțe (F1-F5) si Contabilitate (C1-C5) sunt acelasi modul licentiat, dar meniuri separate:
  // un utilizator cu drepturi numai pe una dintre parti vede numai meniul ei (grupul fara intrari permise dispare).
  {
    module: 'Finance',
    label: 'menu.finance',
    icon: '▥',
    items: [
      {
        id: 'treasury-accounts', label: 'menu.treasuryAccounts', path: '/finante/trezorerie/conturi', icon: '', section: 'menu.treasury', module: 'Finance',
        permission: 'Fin.TreasuryAccount.View',
      },
      { id: 'cash-desk', label: 'menu.cashDesk', path: '/finante/trezorerie/casa', icon: '', section: 'menu.treasury', module: 'Finance', permission: 'Fin.Cash.View' },
      { id: 'cash-register', label: 'menu.cashRegister', path: '/finante/trezorerie/registru', icon: '', section: 'menu.treasury', module: 'Finance', permission: 'Fin.Cash.View' },
      { id: 'advances', label: 'menu.advances', path: '/finante/trezorerie/avansuri', icon: '', section: 'menu.treasury', module: 'Finance', permission: 'Fin.Advance.Manage' },
      {
        id: 'expense-reports', label: 'menu.expenseReports', path: '/finante/trezorerie/deconturi', icon: '', section: 'menu.treasury', module: 'Finance',
        permission: 'Fin.ExpenseReport.Create',
      },
      { id: 'bank-statements', label: 'menu.bankStatements', path: '/finante/banca/extrase', icon: '', section: 'menu.bank', module: 'Finance', permission: 'Fin.Bank.View' },
      { id: 'bank-reconcile', label: 'menu.bankReconcile', path: '/finante/banca/extras-de-cont', icon: '', section: 'menu.bank', module: 'Finance', permission: 'Fin.Bank.View' },
      { id: 'payment-orders', label: 'menu.paymentOrders', path: '/finante/banca/ordine-de-plata', icon: '', section: 'menu.bank', module: 'Finance', permission: 'Fin.Bank.View' },
      { id: 'matching-rules', label: 'menu.matchingRules', path: '/finante/banca/reguli', icon: '', section: 'menu.bank', module: 'Finance', permission: 'Fin.Bank.View' },
      {
        id: 'partner-balances', label: 'menu.partnerBalances', path: '/finante/decontari/solduri', icon: '', section: 'menu.settlements', module: 'Finance',
        permission: 'Fin.PartnerBalance.View',
      },
      { id: 'allocation', label: 'menu.allocation', path: '/finante/decontari/alocare', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'due-schedule', label: 'menu.dueSchedule', path: '/finante/decontari/scadentar', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'compensations', label: 'menu.compensations', path: '/finante/decontari/compensari', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'commercial-papers', label: 'menu.commercialPapers', path: '/finante/decontari/efecte', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'balance-confirmations', label: 'menu.balanceConfirmations', path: '/finante/decontari/confirmari', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'penalties', label: 'menu.penalties', path: '/finante/decontari/penalitati', icon: '', section: 'menu.settlements', module: 'Finance', permission: 'Fin.PartnerBalance.View' },
      { id: 'fx-revaluation', label: 'menu.fxRevaluation', path: '/finante/valuta/reevaluare', icon: '', section: 'menu.fx', module: 'Finance', permission: 'Fin.Fx.View' },
      { id: 'fx-differences', label: 'menu.fxDifferences', path: '/finante/valuta/diferente', icon: '', section: 'menu.fx', module: 'Finance', permission: 'Fin.Fx.View' },
      { id: 'fx-exposure', label: 'menu.fxExposure', path: '/finante/valuta/pozitie', icon: '', section: 'menu.fx', module: 'Finance', permission: 'Fin.Fx.View' },
    ],
  },
  {
    module: 'Finance',
    label: 'menu.accounting',
    icon: '▧',
    items: [
      { id: 'chart-of-accounts', label: 'menu.chartOfAccounts', path: '/finante/contabilitate/plan-de-conturi', icon: '', section: 'menu.chartsSection', module: 'Finance', permission: 'Fin.Account.View' },
      { id: 'alt-charts', label: 'menu.altCharts', path: '/finante/contabilitate/planuri-alternative', icon: '', section: 'menu.chartsSection', module: 'Finance', permission: 'Fin.Account.View' },
      { id: 'mapping-rules', label: 'menu.mappingRules', path: '/finante/contabilitate/reguli-mapare', icon: '', section: 'menu.chartsSection', module: 'Finance', permission: 'Fin.Account.View' },
      { id: 'mapping-check', label: 'menu.mappingCheck', path: '/finante/contabilitate/verificare-mapare', icon: '', section: 'menu.chartsSection', module: 'Finance', permission: 'Fin.Account.View' },
      { id: 'journal-entries', label: 'menu.journalEntries', path: '/finante/contabilitate/note', icon: '', section: 'menu.entriesSection', module: 'Finance', permission: 'Fin.JournalEntry.View' },
      { id: 'posting-models', label: 'menu.postingModels', path: '/finante/contabilitate/modele-contare', icon: '', section: 'menu.entriesSection', module: 'Finance', permission: 'Fin.PostingModel.View' },
      { id: 'posting-queue', label: 'menu.postingQueue', path: '/finante/contabilitate/de-contat', icon: '', section: 'menu.entriesSection', module: 'Finance', permission: 'Fin.JournalEntry.View' },
      { id: 'default-accounts', label: 'menu.defaultAccounts', path: '/finante/contabilitate/conturi-implicite', icon: '', section: 'menu.entriesSection', module: 'Finance', permission: 'Fin.Account.View' },
      { id: 'periods', label: 'menu.periods', path: '/finante/contabilitate/perioade', icon: '', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      { id: 'month-close', label: 'menu.monthClose', path: '/finante/inchideri/luna', icon: '', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      { id: 'reconciliation', label: 'menu.reconciliation', path: '/finante/inchideri/concordante', icon: '', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      { id: 'closing-entries', label: 'menu.closingEntries', path: '/finante/inchideri/note', icon: '', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      { id: 'year-close', label: 'menu.yearClose', path: '/finante/inchideri/anul', icon: '', section: 'menu.closing', module: 'Finance', permission: 'Fin.Period.View' },
      { id: 'trial-balance', label: 'menu.trialBalance', path: '/finante/rapoarte/balanta', icon: '', section: 'menu.reports', module: 'Finance', permission: 'Fin.Report.TrialBalance' },
      { id: 'account-ledger', label: 'menu.accountLedger', path: '/finante/rapoarte/fisa-contului', icon: '', section: 'menu.reports', module: 'Finance', permission: 'Fin.Report.TrialBalance' },
      { id: 'statements', label: 'menu.statements', path: '/finante/rapoarte/situatii-financiare', icon: '', section: 'menu.reports', module: 'Finance', permission: 'Fin.Report.Statements' },
      { id: 'group-balance', label: 'menu.groupBalance', path: '/finante/rapoarte/balanta-de-grup', icon: '', section: 'menu.reports', module: 'Finance', permission: 'Fin.Report.Group' },
      { id: 'defined-reports', label: 'menu.definedReports', path: '/finante/rapoarte/rapoarte-definite', icon: '', section: 'menu.reports', module: 'Finance', permission: 'Fin.Report.TrialBalance' },
      { id: 'tax-calendar', label: 'menu.taxCalendar', path: '/finante/declaratii/calendar', icon: '', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
      { id: 'vat-return', label: 'menu.vatReturn', path: '/finante/declaratii/decont-tva', icon: '', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
      { id: 'vat-journal', label: 'menu.vatJournal', path: '/finante/declaratii/jurnale-tva', icon: '', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
      { id: 'saft', label: 'menu.saft', path: '/finante/declaratii/saf-t', icon: '', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
      { id: 'profit-tax', label: 'menu.profitTax', path: '/finante/declaratii/impozit-profit', icon: '', section: 'menu.declarations', module: 'Finance', permission: 'Fin.Tax.View' },
    ],
  },
  {
    module: 'Inventory',
    icon: '▦',
    items: [
      { id: 'warehouses', label: 'menu.warehouses', path: '/stocuri/gestiuni', icon: '', module: 'Inventory', permission: 'Inv.Warehouse.View' },
      { id: 'depots', label: 'menu.depots', path: '/stocuri/depozite', icon: '', module: 'Inventory', permission: 'Inv.Warehouse.View' },
      { id: 'transfer-notes', label: 'menu.transferNotes', path: '/stocuri/note-predare', icon: '', module: 'Inventory', permission: 'Inv.Transfer.Edit' },
      { id: 'receipts', label: 'menu.receipts', path: '/stocuri/de-primit', icon: '', module: 'Inventory', permission: 'Inv.Transfer.Edit' },
      { id: 'load-unload', label: 'menu.loadUnload', path: '/stocuri/incarcari-descarcari', icon: '', module: 'Inventory', permission: 'Inv.LoadUnload.Edit' },
      { id: 'consumption', label: 'menu.consumption', path: '/stocuri/bonuri-consum', icon: '', module: 'Inventory', permission: 'Inv.Consumption.Edit' },
      { id: 'custody', label: 'menu.custody', path: '/stocuri/custodie', icon: '', module: 'Inventory', permission: 'Inv.Custody.Edit' },
      { id: 'production-notes', label: 'menu.productionNotes', path: '/stocuri/predare-produse', icon: '', module: 'Inventory', permission: 'Inv.ProductionNote.Edit' },
      { id: 'movements', label: 'menu.movements', path: '/stocuri/registru', icon: '', module: 'Inventory', permission: 'Inv.Document.View' },
      { id: 'lots', label: 'menu.lots', path: '/stocuri/loturi', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-proposal', label: 'menu.lotProposal', path: '/stocuri/loturi/alegere', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'serials', label: 'menu.serials', path: '/stocuri/serii', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-trace', label: 'menu.lotTrace', path: '/stocuri/trasabilitate', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'recalls', label: 'menu.recalls', path: '/stocuri/retrageri', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'lot-changes', label: 'menu.lotChanges', path: '/stocuri/schimbari-lot', icon: '', module: 'Inventory', permission: 'Inv.LotChange.Edit' },
      { id: 'expiries', label: 'menu.expiries', path: '/stocuri/rapoarte/expirari', icon: '', module: 'Inventory', permission: 'Inv.Lot.View' },
      { id: 'landed-costs', label: 'menu.landedCosts', path: '/stocuri/evaluare/costuri-adaugate', icon: '', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'retail-price-changes', label: 'menu.retailPriceChanges', path: '/stocuri/evaluare/modificari-pret', icon: '', module: 'Inventory', permission: 'Inv.RetailPrice.Edit' },
      { id: 'retail-discharge', label: 'menu.retailDischarge', path: '/stocuri/evaluare/descarcare-amanunt', icon: '', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'cost-layers', label: 'menu.costLayers', path: '/stocuri/evaluare/straturi', icon: '', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'valuation-change', label: 'menu.valuationChange', path: '/stocuri/evaluare/schimbare-metoda', icon: '', module: 'Inventory', permission: 'Inv.Cost.View' },
      { id: 'cost-recalc', label: 'menu.costRecalc', path: '/stocuri/evaluare/recalculare', icon: '', module: 'Inventory', permission: 'Inv.Cost.View' },
    ],
  },
  {
    module: 'Core',
    label: 'menu.admin',
    icon: '⛭',
    items: [
      { id: 'users', label: 'menu.users', path: '/admin/utilizatori', icon: '', module: 'Core', permission: 'Core.User.Manage' },
      { id: 'employees', label: 'menu.employees', path: '/admin/angajati', icon: '', module: 'Core', permission: 'Core.Employee.View' },
      { id: 'companies', label: 'menu.companies', path: '/admin/firme', icon: '', module: 'Core', permission: 'Core.Company.View' },
      { id: 'config', label: 'menu.config', path: '/admin/config', icon: '', module: 'Core', permission: CONFIG_PERMISSIONS },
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
