import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';
import { describe, expect, it } from 'vitest';

/**
 * Pazeste garda modificarilor nesalvate (UI-18, R236): o componenta care are campuri, stare proprie si o scriere pe server isi anunta
 * modificarile printr-un ajutor comun sau e in lista de mai jos, cu motivul. Schimbarea firmei din antet intreaba numai cand exista
 * modificari anuntate, deci un formular fara garda ar pierde fara intrebare ce s-a scris in el.
 */
const src = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'src');

const GUARDS = /^(useUnsavedChanges|useDraftGuard|useMergedDraft|useMergedForm|useRowForm|useRecordForm|useActionForm|useTableRows)$/;
const STATE = /^(useState|useReducer|useForm)$/;
/** Si campurile desenate de un copil, care isi trimite valoarea parintelui sub alt nume (`onToggle`, `onPick`). */
const FIELDS = /^(control|on(Change|Toggle|Pick|Choose|Patch|Amount|Qty|Text|Date|Code|Employee|Recount))$/;
/** Si trimiterea prin parinte (`onSave(…)`, `onSubmit(…)`): scrierea e a lui, dar ce s-a scris sta in formularul copil. */
const WRITES = /^(run|send|submitWith|exclusive|mutate|mutateAsync|act|announce)$|^on(?!Cancel|Close|Change|Open|Select|Gone)[A-Z]/;

/** Fara garda, cu motivul. „Un singur camp” si fisierele de import: hotararea lui Aurelian din 25.12.2026. */
const EXCEPTIONS: Readonly<Record<string, readonly string[]>> = {
  'numai filtre, căutare sau perioada unui raport': [
    'config/OutboxTab.tsx OutboxTab',
    'finance/BalanceConfirmationsPage.tsx BalanceConfirmationsPage',
    'finance/CashFlowForecastPage.tsx CashFlowForecastPage',
    'finance/CashRegisterPage.tsx CashRegisterPage',
    'finance/CompensationsPage.tsx CompensationsPage',
    'finance/DeclarationsPages.tsx SaftPage',
    'finance/DeclarationsPages.tsx TaxCalendarPage',
    'finance/DeclarationsPages.tsx VatReturnPage',
    'finance/FxRevaluationPage.tsx FxRevaluationPage',
    'finance/PaymentOrdersPage.tsx PaymentOrdersPage',
    'finance/ReportsPages.tsx GroupBalancePage',
    'fixedAssets/FixedAssetReportsPage.tsx FixedAssetReportsPage',
    'fixedAssets/RegisterReports.tsx GroupBalanceReport',
    'fixedAssets/TaxDepreciationPage.tsx TaxDepreciationPage',
    'integrations/SpvMessagesPage.tsx SpvMessagesPage',
    'inventory/LotTracePage.tsx LotTracePage',
    'inventory/RetailDischargePage.tsx RetailDischargePage',
    'inventory/StockAnalysisPages.tsx StockAgingPage',
    'inventory/WaitingRequestsPage.tsx WaitingRequestsPage',
    'items/ItemCpvField.tsx ItemCpvField',
    'org/AddressCityPage.tsx CityChooser',
    'purchasing/CostPickers.tsx ReceiptsPicker',
    'purchasing/OrderRevisionsPage.tsx RevisionsBody',
    'purchasing/ReportsPages.tsx ExceptionLogPage',
    'purchasing/ReportsPages.tsx PurchaseAnalysisPage',
    'purchasing/ReportsPages.tsx PurchaseReportsPage',
    'reports/SavedViews.tsx SavedViews',
    'sales/InvoicesPages.tsx AssetLines',
    'sales/InvoicingPages.tsx BillingPlansPage',
    'sales/PriceListsPage.tsx LinesSection',
    'sales/ReportsPages.tsx CommissionStatementsPage',
    'sales/ReportsPages.tsx SalesMarginPage',
  ],
  'motivul, comentariul sau alegerea unei acțiuni, un singur câmp': [
    'finance/MonthClosePage.tsx StepDetail',
    'finance/PartnerFinancePage.tsx AllocationTable',
    'finance/PostingQueuePage.tsx QueueDetail',
    'fixedAssets/DepreciationRunsPage.tsx DepreciationRunsPage',
    'inventory/InventoryCountsPage.tsx CountCard',
    'inventory/WarehousesPage.tsx WarehouseActions',
    'purchasing/ImportPages.tsx InvoiceTradePanel',
    'purchasing/InvoicePages.tsx IgnoreInbox',
    'purchasing/InvoicePages.tsx InvoiceBody',
    'purchasing/InvoicePages.tsx RegisterInbox',
    'purchasing/ReverseForm.tsx ReverseForm',
    'sales/CreditNotesPages.tsx CreditCard',
    'sales/DocumentParts.tsx ApprovalPanel',
    'sales/DocumentParts.tsx TextForm',
    'sales/RebatesPages.tsx SettlementBody',
  ],
  'alegerea unui fișier de import sau atașat, cu parametrii lui': [
    'finance/BankStatementsPage.tsx ImportPanel',
    'finance/ChartOfAccountsPage.tsx ImportPanel',
    'finance/ExpenseReceipts.tsx ExpenseReceipts',
    'finance/MappingRulesPage.tsx MappingRulesPage',
    'finance/OpeningBalancesSection.tsx OpeningBalancesSection',
    'finance/OpeningBalancesTab.tsx OpeningBalancesTab',
    'fixedAssets/AssetCountsPage.tsx CountPanel',
    'fixedAssets/ImpairmentsPage.tsx JustificationAttachments',
    'fixedAssets/InUseIssuesPage.tsx OpeningImport',
    'integrations/XmlValidationPage.tsx XmlValidationPage',
    'purchasing/ImportPanel.tsx ImportRunner',
    'sales/OrderImportPages.tsx OrderImportsPage',
    'sales/ReportsPages.tsx TargetImport',
  ],
  'alegerea se salvează pe loc': [
    'finance/BankConfigSections.tsx BankProfiles',
    'rates/ExchangeRatesTab.tsx ExchangeRatesTab',
    'reports/ReportSchedules.tsx ReportSchedules',
    'shell/Header.tsx Header',
  ],
  'perioada previzualizată pe loc, trimisă și la recalculare': ['finance/AltRecalculationSection.tsx AltRecalculationSection'],
  'nu salvează nimic: simulare sau tipărire': [
    'finance/MappingRulesPage.tsx Simulator',
    'fixedAssets/AssetLabelsTab.tsx AssetLabelsTab',
    'fixedAssets/InUsePage.tsx InUsePage',
    'purchasing/PricesPage.tsx Simulation',
  ],
  'câmpul de scanare': ['fixedAssets/TransfersPage.tsx TransferActions'],
  'câmpul e în formularul copil, care are garda': ['purchasing/InboxLines.tsx InboxLines', 'sales/QuotesPages.tsx QuoteBody'],
  'parola și codul de confirmare se scriu din nou de fiecare dată': [
    'account/TwoFactorPage.tsx DisableForm',
    'account/TwoFactorPage.tsx EnableForm',
    'account/TwoFactorPage.tsx RecoveryCodesForm',
  ],
};

const screens = (folder: string): string[] =>
  readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);
    if (entry.isDirectory()) return screens(path);
    return entry.name.endsWith('.tsx') && !entry.name.includes('.test.') ? [path] : [];
  });

/** Componentele dintr-un fisier care au un camp editabil, stare proprie si o scriere, dar nicio garda. */
function unguarded(name: string, text: string): string[] {
  const file = ts.createSourceFile(name, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);
  const components = file.statements.flatMap((statement): [string, ts.Node][] => {
    if (ts.isFunctionDeclaration(statement) && statement.name !== undefined) return [[statement.name.text, statement]];
    if (!ts.isVariableStatement(statement)) return [];
    return statement.declarationList.declarations.flatMap((d): [string, ts.Node][] =>
      ts.isIdentifier(d.name) && d.initializer !== undefined ? [[d.name.text, d.initializer]] : [],
    );
  });
  return components.flatMap(([component, body]) => {
    if (!/^[A-Z]/.test(component)) return [];
    const has = { field: false, state: false, write: false, guard: false };
    const visit = (node: ts.Node) => {
      if (ts.isCallExpression(node)) {
        const called = ts.isIdentifier(node.expression)
          ? node.expression.text
          : ts.isPropertyAccessExpression(node.expression)
            ? node.expression.name.text
            : '';
        has.state ||= STATE.test(called);
        has.write ||= WRITES.test(called);
        has.guard ||= GUARDS.test(called);
        has.field ||= called === 'register';
      } else if (ts.isJsxAttribute(node) && FIELDS.test(node.name.getText(file))) {
        has.field = true;
      }
      ts.forEachChild(node, visit);
    };
    visit(body);
    return has.field && has.state && has.write && !has.guard ? [`${name} ${component}`] : [];
  });
}

describe('garda modificărilor nesalvate', () => {
  it('orice formular care salvează are gardă sau un motiv scris; excepțiile rămase fără obiect se scot', () => {
    const found = screens(src).flatMap((path) => unguarded(relative(src, path).replaceAll('\\', '/'), readFileSync(path, 'utf8')));
    expect(found.sort()).toEqual(Object.values(EXCEPTIONS).flat().sort());
    // Citește și analizează toate ecranele: 2-3 secunde, dar peste cele 5 implicite pe un calculator încărcat.
  }, 30_000);

  it('vede un formular fără gardă și îl acceptă pe cel păzit', () => {
    const form = (write: string, guard: string) =>
      `export function Form() { const [name, setName] = useState(''); ${guard} return <input value={name} onChange={(e) => setName(e.target.value)} onBlur={() => ${write}} />; }`;
    for (const write of ['void run(save)', 'onSave(name)', 'props.onReverse(name)']) {
      expect(unguarded('a.tsx', form(write, ''))).toEqual(['a.tsx Form']);
      expect(unguarded('a.tsx', form(write, 'useDraftGuard(name);'))).toEqual([]);
    }
    expect(unguarded('a.tsx', form('onCancel()', ''))).toEqual([]);
    // Campul desenat de un copil si cel legat numai prin `register`.
    for (const field of ['<Ticks picked={name} onToggle={setName} />', "<input {...form.register('name')} />"]) {
      const parent = (guard: string) =>
        `export function Form() { const [name, setName] = useState(''); ${guard} return <>${field}<button onClick={() => void run(save)} /></>; }`;
      expect(unguarded('a.tsx', parent(''))).toEqual(['a.tsx Form']);
      expect(unguarded('a.tsx', parent('useDraftGuard(name);'))).toEqual([]);
    }
  });
});
