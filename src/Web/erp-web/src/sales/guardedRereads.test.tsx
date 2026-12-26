import { fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, rereadAll, showScreen, writes } from '../testing/formHarness';
import { AgentsPage } from './AgentsPage';
import { CustomerCatalogPage } from './CustomerCatalogPage';
import { CustomerTermsPanel } from './CustomerTermsPanel';
import { DiscountRulesPage } from './DiscountRulesPage';
import { DocumentSettingsTab } from './DocumentSettingsTab';
import { InvoicingSettingsTab } from './InvoicingSettingsTab';
import { PriceChangesPage } from './PriceChangesPage';
import { PriceListsPage } from './PriceListsPage';
import { PriceSettingsTab } from './PriceSettingsTab';
import { RebatesPage } from './RebatesPages';
import { ReportSettingsTab } from './ReportSettingsTab';
import { SalesNomenclaturesTab } from './SalesNomenclaturesTab';
import { SalesSettingsTab } from './SalesSettingsTab';

// Recitirea eșuată (UI-18, R236-5): formularul rămâne pe ecran cu ce s-a scris în el, iar după o salvare reușită urmată de o recitire
// eșuată, ce se scrie în continuare e tot păzit, nu se pierde la recitirea reușită și se salvează cu versiunea primită la prima salvare.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../purchasing/UomSelect', () => ({ UomSelect: () => null }));
vi.mock('../inventory/LotPickers', async (original) => ({ ...(await original<object>()), VariantPicker: () => null, PartnerPicker: () => null }));

afterEach(() => unsavedChanges.clear());

const OLD = 'Text inițial';
const permissions = [
  'Sales.Discount.Manage',
  'Sales.Rebate.Manage',
  'Sales.PriceChange.Prepare',
  'Sales.PriceList.Manage',
  'Sales.Agent.Manage',
  'Core.Nomenclature.Manage',
  'Sales.Settings.Manage',
  'Sales.CustomerTerms.Manage',
  'Sales.CustomerItem.Manage',
];
const user = { companyId: 1, userId: 1, modules: ['Sales'], permissions } as unknown as CurrentUser;
const row = { id: 5, code: 'C5', name: OLD, status: 1, isActive: true, validFrom: '2026-01-01', rowVersion: 'V1' };

const rule = { ...row, kind: 1, level: 1, calc: 1, value: '5', priority: 100, documentTypes: 31, targets: [], tiers: [], roleIds: [], tierCount: 0 };
const change = { ...row, number: 'MP5', priceListId: 7, priceListCode: 'L7', effectiveFrom: '2027-01-01', method: 1, value: '5', lineCount: 0 };
const agreement = {
  ...row,
  partnerId: 3,
  partnerName: 'Client',
  periodKind: 2,
  basis: 1,
  isRetroactive: true,
  validTo: '2026-12-31',
  accrual: null,
  targets: [],
  tiers: [{ threshold: '100', value: '2' }],
};
const priceSettings = {
  priceDateBasis: 1,
  lineDiscountCombination: 1,
  defaultDiscountPresentation: 1,
  belowMarginAction: 1,
  belowCostAction: 2,
  promotionsExclusive: true,
  requireOverrideReason: true,
  rebateAccrualEnabled: true,
  maxTotalDiscountPct: '37',
  minMarginPct: '5',
  rowVersion: 'V1',
};
const salesSettings = {
  deliveryTolerancePct: '37',
  underDeliveryAutoClosePct: '1',
  reservationExpiryDays: 1,
  overdueBlockDays: 1,
  creditReleaseValidHours: 1,
  quoteValidityDays: 1,
  uninvoicedDeliveryAlertDays: 1,
  maxPaymentTermDays: 1,
  eInvoiceSendDeadlineDays: 1,
  allowInvoiceWithDelivery: true,
  allowAdvanceInvoices: true,
  reserveOnConfirm: true,
  creditExposureIncludesOrders: true,
  requiresCustomerOrderRef: true,
  defaultInvoiceGrouping: 1,
  creditCheckMode: 1,
  eInvoiceDeadlineKind: 1,
  eInvoiceCreditNoteFormat: 1,
  rowVersion: 'V1',
};
const documentSettings = {
  quoteMaxValidityDays: 37,
  quoteFollowUpDays: 7,
  quoteExpiryReminderDays: 3,
  reservationHorizonDays: 14,
  promiseHorizonDays: 60,
  pickLeadDays: 1,
  reapprovalTolerancePct: '2',
  newCustomerAdvancePct: '30',
  proformaDueDays: 5,
  importPriceTolerancePct: '4',
  quoteSendOnApproval: true,
  orderValueApproval: true,
  autoProformaOnAdvance: true,
  importAutoConfirm: false,
  promiseMode: 1,
  duplicateCustomerRefAction: 1,
  orderConfirmationSendMode: 1,
  rowVersion: 'V1',
};
const invoicingSettings = {
  massInvoicingMode: 0,
  massInvoicingTime: '06:00',
  massInvoicingAutoValidate: false,
  emailOnValidation: false,
  eInvoiceSendMode: 1,
  eInvoiceSendTimes: null,
  eInvoiceForeignPartners: false,
  eInvoiceAttachPdf: false,
  eInvoiceSendDeadlineDays: 5,
  uninvoicedVatAtMonthEnd: 1,
  publicAuthorityMaxTermDays: 37,
  cashPaymentLimitCheck: true,
  cashPaymentLimitAmount: '5000.00',
  rowVersion: 'V1',
};
const reportSettings = {
  serviceCompleteTolerancePct: '1',
  serviceOnTimeLateDays: 0,
  commissionCalcDay: 5,
  inactiveCustomerDays: 90,
  decliningCustomerPct: '37',
  classAPct: '80',
  classBPct: '95',
  rowVersion: 'V1',
};
const terms = {
  partnerId: 3,
  isCustomer: true,
  isBlocked: false,
  customerGroupId: 1,
  currencyCode: 'RON',
  invoiceGrouping: 1,
  reservationPriority: 5,
  notes: OLD,
  rowVersion: 'V1',
};
const customerItem = {
  id: 9,
  itemVariantId: 5,
  variantCode: 'ART',
  variantName: 'Articol',
  customerCode: 'X',
  customerName: OLD,
  orderUomId: 1,
  isListed: true,
  isActive: true,
  source: 1,
  rowVersion: 'V1',
};

type Case = readonly [name: string, screen: ReactElement, reads: Readonly<Record<string, unknown>>, value: string, next: string, open?: string];
/** Formularele care rămân deschise după salvare. */
const staying: readonly Case[] = [
  ['regula de discount', <DiscountRulesPage key="r" />, { '/api/sales/discount-rules': [rule], '/api/sales/discount-rules/{id}': rule }, OLD, 'Alt nume'],
  [
    'modificarea de prețuri',
    <PriceChangesPage key="p" />,
    { '/api/sales/price-changes': [change], '/api/sales/price-changes/{id}': { header: change, lines: [] } },
    OLD,
    'Alt nume',
  ],
  [
    'acordul de rabat',
    <RebatesPage key="b" />,
    { '/api/sales/rebate-agreements': [agreement], '/api/sales/rebate-agreements/{id}': agreement },
    OLD,
    'Alt nume',
  ],
  ['agentul', <AgentsPage key="a" />, { '/api/sales/agents': [{ ...row, agentKind: 1, openPortfolioRows: 0 }] }, OLD, 'Alt nume'],
  [
    'lista de prețuri',
    <PriceListsPage key="l" />,
    { '/api/sales/price-lists': [{ ...row, kind: 1, currencyCode: 'RON', pricesIncludeVat: false, parentAdjustPct: '0', lineCount: 0 }] },
    OLD,
    'Alt nume',
  ],
  ['setările de preț', <PriceSettingsTab key="s" user={user} />, { '/api/sales/price-settings': priceSettings }, '37', '38'],
  ['setările Vânzărilor', <SalesSettingsTab key="v" user={user} />, { '/api/sales/settings': salesSettings }, '37', '38'],
  ['setările ofertelor și comenzilor', <DocumentSettingsTab key="d" user={user} />, { '/api/sales/document-settings': documentSettings }, '37', '38'],
  ['setările facturării', <InvoicingSettingsTab key="i" user={user} />, { '/api/sales/invoicing-settings': invoicingSettings }, '37', '38'],
  ['setările rapoartelor', <ReportSettingsTab key="o" user={user} />, { '/api/sales/report-settings': reportSettings }, '37', '38'],
];
/** Starea în care înregistrarea nu se mai poate modifica: regula expirată, modificarea aprobată, acordul închis. */
const finalStatus = [4, 3, 3] as const;
/** Formularele cu altă urmare a salvării: se închid sau au testul lor. */
const others: readonly Case[] = [
  ['condițiile clientului', <CustomerTermsPanel key="t" partnerId={3} user={user} />, { '/api/sales/customers/{partnerId}/terms': terms }, OLD, 'Altă notă'],
  [
    'metoda de plată din nomenclatoare',
    <SalesNomenclaturesTab key="n" user={user} />,
    { '/api/core/payment-methods': { methods: [{ ...row, isSystem: false, isUsed: false, kind: 1 }], meansCodes: [{ code: '10', name: 'Numerar' }] } },
    OLD,
    'Alt nume',
    OLD,
  ],
  [
    'codul clientului',
    <CustomerCatalogPage key="c" />,
    { '/api/sales/customers': [{ partnerId: 3, partnerCode: 'C3', partnerName: 'Client' }], '/api/sales/customer-items': [customerItem] },
    OLD,
    'Alt nume',
    'ART',
  ],
];

/** Serverul întoarce aceeași înregistrare, cu versiunea nouă. */
const answer = { id: 5, rowVersion: 'V2' };
const saved = Object.fromEntries(
  [
    ...['discount-rules', 'price-changes', 'rebate-agreements', 'agents', 'price-lists'].map((path) => `${path}/{id}`),
    ...['price-settings', 'settings', 'document-settings', 'invoicing-settings', 'report-settings'],
  ].map((path) => [`/api/sales/${path}`, answer]),
);
/** Citirile de după salvare: valoarea trimisă, la versiunea întoarsă de server. */
const reread = (reads: Case[2], value: string, next: string) =>
  JSON.parse(
    JSON.stringify(reads).replaceAll(JSON.stringify(value), JSON.stringify(next)).replaceAll(/:37\b/g, `:${next}`).replaceAll('"V1"', '"V2"'),
  ) as Case[2];

const down = () => {
  throw new Error('Fără rețea');
};
const named = (cases: readonly Case[]) => cases.map((c) => [c[0], c] as const);
const edit = async ([, element, reads, value, next, open]: Case) => {
  const { client } = showScreen(element, { reads: { '/api/core/me': user, '/api/core/payment-methods': { methods: [] }, ...reads }, writes: saved });
  if (open !== undefined) fireEvent.click(await screen.findByText(open));
  const field = await screen.findByDisplayValue(value);
  await expectClean();
  fireEvent.change(field, { target: { value: next } });
  await expectDirty();
  changeReads(Object.fromEntries(Object.keys(reads).map((path) => [path, down])));
  await client.invalidateQueries();
  return { client, next };
};
const save = () => {
  fireEvent.click(screen.getAllByRole('button', { name: t('common.save') })[0] as HTMLElement);
};

describe('modificarea de prețuri', () => {
  it('anularea după trimiterea la aprobare nerecitită pleacă cu versiunea întoarsă de ea, iar textul la care s-a renunțat nu revine', async () => {
    const path = '/api/sales/price-changes/{id}';
    const reads = { '/api/sales/price-changes': [{ ...change, lineCount: 1 }], [path]: { header: { ...change, lineCount: 1 }, lines: [] } };
    showScreen(<PriceChangesPage />, { reads: { '/api/core/me': user, ...reads } });
    const name = await screen.findByDisplayValue(OLD);
    changeReads(Object.fromEntries(Object.keys(reads).map((key) => [key, down])));
    fireEvent.click(screen.getByRole('button', { name: t('sales.pc.submit') }));
    await waitFor(() => expect(writes).toHaveLength(1));
    fireEvent.change(name, { target: { value: 'Alt nume' } });
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: t('sales.pc.cancel') }));
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => [w.call, w.body])).toMatchObject([
      [`POST ${path}/submit`, { rowVersion: 'V1' }],
      [`POST ${path}/cancel`, { rowVersion: 'NOU' }],
    ]);
    expect(screen.getByDisplayValue(OLD)).toBeTruthy();
    await expectClean();
  });
});

describe('recitirea eșuată', () => {
  it.each(named([...staying, ...others]))('%s: ce s-a scris rămâne pe ecran', async (_, scenario) => {
    const { next } = await edit(scenario);
    expect(await screen.findByDisplayValue(next)).toBeTruthy();
    expect(unsavedChanges.any()).toBe(true);
  });

  it.each(named(staying))('%s: după salvare, ce se scrie în continuare e păzit, rămâne la recitirea reușită și se salvează', async (_, scenario) => {
    const { client, next } = await edit(scenario);
    const [, , reads, value] = scenario;
    await expectSaveCycle(save);
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V1' });
    const again = value === '37' ? '39' : `${next} iar`;
    fireEvent.change(screen.getByDisplayValue(next), { target: { value: again } });
    await expectDirty();
    changeReads(reread(reads, value, next));
    await rereadAll(client);
    expect(screen.getByDisplayValue(again)).toBeTruthy();
    await expectDirty();
    save();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V2' }));
    await expectClean();
  });

  it.each(named(staying))('%s: câmpul schimbat între timp și de altcineva se salvează cu versiunea veche, deci serverul îl refuză', async (_, scenario) => {
    const { client, next } = await edit(scenario);
    const [, , reads, value] = scenario;
    changeReads(reread(reads, value, value === '37' ? '36' : 'Al colegului'));
    await rereadAll(client);
    expect(screen.getByDisplayValue(next)).toBeTruthy();
    save();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V1' }));
  });

  it.each(finalStatus.map((status, i) => [staying[i]?.[0], staying[i] as Case, status] as const))(
    '%s: după ce altcineva o închide, ce s-a scris nu se mai poate salva, deci nu se mai vede și nu se mai întreabă de el',
    async (_, scenario, status) => {
      const { client, next } = await edit(scenario);
      const [, , reads, value] = scenario;
      const closed = (answer: unknown): unknown => JSON.parse(JSON.stringify(answer).replaceAll('"status":1', `"status":${status}`).replaceAll('"V1"', '"V2"'));
      // Lista filtrată pe stare o mai are: altfel regula expirată iese din ea și fișa se închide oricum.
      changeReads(Object.fromEntries(Object.entries(reads).map(([path, answer]) => [path, path.endsWith('{id}') ? closed(answer) : answer])));
      await rereadAll(client);
      expect(screen.queryByDisplayValue(next)).toBeNull();
      expect(screen.getByDisplayValue(value)).toBeDisabled();
      await expectClean();
    },
  );

  it.each(named(staying))('%s: a doua salvare, cu recitirea încă eșuată, pleacă de la versiunea primită', async (_, scenario) => {
    const { next } = await edit(scenario);
    save();
    await expectClean();
    fireEvent.change(screen.getByDisplayValue(next), { target: { value: scenario[3] === '37' ? '39' : `${next} iar` } });
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V2' });
    await expectClean();
  });
});
