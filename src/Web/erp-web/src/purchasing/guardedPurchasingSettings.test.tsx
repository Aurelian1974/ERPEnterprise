import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useState, type ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { ItemPurchaseTab } from './ItemPurchaseTab';
import { PerformanceSettingsTab } from './PerformanceSettingsTab';
import { PurchaseSettingsTab } from './PurchaseSettingsTab';
import { SupplierTermsPanel } from './SupplierTermsPanel';

// Formularele care rămân pe ecran după salvare (UI-18, R236-6): ce se scrie după ea e păzit și pleacă de la versiunea primită, iar
// modificarea unui coleg nu se suprascrie.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../inventory/LotPickers', async (original) => ({
  ...(await original<object>()),
  VariantPicker: ({ kind }: { readonly kind?: string }) => <span data-kind={kind}>articol</span>,
}));

afterEach(() => unsavedChanges.clear());

const userWith = (...permissions: string[]) => ({ companyId: 1, userId: 1, modules: ['Purchasing'], permissions }) as unknown as CurrentUser;

const itemSettings = { itemId: 7, isStockable: false, invoiceLineKind: null, rowVersion: 'V1' };
const purchase = {
  allowInvoiceWithReceipt: true,
  receiptTolerancePct: '37',
  underDeliveryAutoClosePct: '1',
  requiresOrder: 0,
  requiresOrderAboveAmount: null,
  blindReceipt: false,
  receiptDateRule: 1,
  priceVarianceTolerancePct: '2',
  priceVarianceToleranceAmount: '3',
  qtyVarianceTolerancePct: '4',
  eInvoiceAutoMatch: true,
  eInvoiceAutoLearn: true,
  eInvoiceAutoDraft: false,
  defaultReceiptWarehouseId: null,
  orderPdfTemplateId: null,
  orderConfirmationRequired: false,
  orderConfirmationReminderDays: 5,
  overdueReminderDays: 6,
  orderReapprovalTolerancePct: '7',
  orderSendMode: 1,
  receiveServicesOnReceipt: false,
  needReviewDays: 8,
  rfqRequiredAboveRon: '9',
  minQuotesAboveRon: '10',
  minQuotesCount: 3,
  rfqResponseDays: 11,
  quoteComparisonBasis: 1,
  quoteWeightPrice: 25,
  quoteWeightLeadTime: 25,
  quoteWeightPaymentTerm: 25,
  quoteWeightRating: 25,
  approvalReminderHours: 12,
  freightItemVariantId: null,
  freightItemLabel: null,
  registrationDeadlineDays: 13,
  rowVersion: 'V1',
};
const performance = {
  otdEarlyDays: 2,
  otdLateDays: 0,
  completeTolerancePct: '37',
  scoreWeightDelivery: 40,
  scoreWeightQuality: 30,
  scoreWeightPrice: 15,
  scoreWeightInvoicing: 10,
  scoreWeightResponsiveness: 5,
  classAMin: '85',
  classBMin: '70',
  minDeliveriesForScore: 6,
  leadTimeProposalDays: '1',
  evaluationFrequencyMonths: 12,
  evaluationMinSpendRon: '10000',
  autoWeightPct: 80,
  buyerDataScope: 0,
  singleSourceSharePct: '81',
  rowVersion: 'V1',
};
const terms = {
  partnerId: 5,
  currencyCode: 'RON',
  paymentTermDays: 37,
  paymentMethodId: null,
  leadTimeDays: 7,
  minOrderAmount: null,
  incoterm: null,
  incotermPlace: null,
  transportModeCode: null,
  transactionNatureCode: null,
  defaultWarehouseId: null,
  buyerUserId: 4,
  defaultOrderTransactionTypeId: null,
  defaultReceiptTransactionTypeId: null,
  defaultInvoiceTransactionTypeId: null,
  orderChannel: 1,
  orderEmail: null,
  requiresOrder: null,
  receiptTolerancePct: null,
  receiptMinShelfLifePct: null,
  isBlocked: false,
  blockReason: null,
  isCritical: false,
  rating: null,
  notes: null,
  rowVersion: 'V1',
  confirmationRequired: null,
  autoEmailSupplier: true,
  partnerEmail: null,
};
const criterion = (id: number, code: string, name: string, patch: object = {}) => ({
  id,
  code,
  name,
  isRequired: true,
  hasExpiry: false,
  sortOrder: id,
  isActive: true,
  usedCount: 0,
  ...patch,
});
const criteriaPath = '/api/purchasing/evaluation-criteria';
const criteria = [criterion(1, 'CERTIFICARI', 'Certificări'), criterion(2, 'FLEX', 'Flexibilitate')];

/** Citirile de care are nevoie ecranul pe lângă formularul lui. */
const lookups = {
  '/api/core/currencies': [{ code: 'RON', name: 'Leu', isActive: true }],
  '/api/core/payment-methods': { methods: [], meansCodes: [] },
  '/api/inventory/warehouses': { warehouses: [] },
  '/api/core/trade-nomenclatures': { deliveryTerms: [], transactionNatures: [], transportModes: [] },
  [criteriaPath]: criteria,
};

interface Case {
  readonly render: (canSave: boolean) => ReactElement;
  readonly path: string;
  readonly data: Readonly<Record<string, unknown>>;
  /** Răspunsul salvării, cu versiunea V2. */
  readonly answer: unknown;
  /** Câmpul scris aici și cel schimbat de un coleg, cu numele lor din cerere. */
  readonly mine: string;
  readonly other: string;
  readonly otherValue: unknown;
}
const cases: readonly (readonly [string, Case])[] = [
  [
    'setările Achizițiilor',
    {
      render: (can) => <PurchaseSettingsTab user={userWith(...(can ? ['Purch.Settings.Manage'] : []))} />,
      path: '/api/purchasing/settings',
      data: purchase,
      answer: { id: 1, rowVersion: 'V2' },
      mine: 'receiptTolerancePct',
      other: 'registrationDeadlineDays',
      otherValue: 20,
    },
  ],
  [
    'setările performanței',
    {
      render: (can) => <PerformanceSettingsTab user={userWith(...(can ? ['Purch.Performance.Settings'] : []))} />,
      path: '/api/purchasing/performance-settings',
      data: performance,
      answer: 'V2',
      mine: 'completeTolerancePct',
      other: 'otdEarlyDays',
      otherValue: 9,
    },
  ],
  [
    'condițiile furnizorului',
    {
      render: (can) => <SupplierTermsPanel partnerId={5} user={userWith(...(can ? ['Purch.SupplierTerms.Manage'] : []))} />,
      path: '/api/purchasing/supplier-terms/{partnerId}',
      data: terms,
      answer: { id: 1, rowVersion: 'V2' },
      mine: 'paymentTermDays',
      other: 'leadTimeDays',
      otherValue: 9,
    },
  ],
];

const down = () => {
  throw new Error('Fără rețea');
};
const write = (from: string, to: string) => fireEvent.change(screen.getByDisplayValue(from), { target: { value: to } });
const press = (key: TextKey, index = 0) => {
  fireEvent.click(screen.getAllByRole('button', { name: t(key) })[index] as HTMLElement);
};
const save = () => press('common.save');
const sent = () => writes.at(-1)?.body as Record<string, unknown>;
/** Dreptul de scriere luat cât ecranul e deschis. */
function Rights({ render }: { readonly render: (canSave: boolean) => ReactElement }) {
  const [can, setCan] = useState(true);
  return (
    <>
      <button type="button" onClick={() => setCan(false)}>
        fără drept
      </button>
      {render(can)}
    </>
  );
}
const show = async (c: Case, data: unknown = c.data) => {
  const view = showScreen(<Rights render={c.render} />, { reads: { ...lookups, [c.path]: data }, writes: { [c.path]: c.answer } });
  await screen.findByDisplayValue('37');
  await expectClean();
  return view;
};

describe('formularele care rămân deschise după salvare', () => {
  it.each(cases)('%s: salvarea eșuată păstrează ce s-a scris, cea reușită îl încheie, iar ecranul e blocat cât durează', async (_, c) => {
    const slow = held();
    const { router } = showScreen(c.render(true), {
      reads: { ...lookups, [c.path]: c.data },
      writes: { [c.path]: () => slow.gate.then(() => c.answer) },
    });
    await screen.findByDisplayValue('37');
    await expectClean();
    write('37', '38');
    await expectDirty();
    failWrites(true);
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeTruthy();
    expect(screen.getByDisplayValue('38')).toBeTruthy();
    expect(unsavedChanges.any()).toBe(true);
    failWrites(false);
    save();
    await expectLockedUntil(slow.open);
    await expectClean();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    await router.navigate('/alt-ecran');
    expect(await screen.findByText('Alt ecran')).toBeTruthy();
  });

  it.each(cases)('%s: după o recitire eșuată, a doua salvare pleacă de la versiunea primită', async (_, c) => {
    const { client } = await show(c);
    write('37', '38');
    changeReads({ [c.path]: down });
    await expectSaveCycle(save);
    expect(sent()).toMatchObject({ rowVersion: 'V1' });
    write('38', '39');
    await expectDirty();
    await rereadAll(client);
    expect(screen.getByDisplayValue('39')).toBeTruthy();
    save();
    await expectClean();
    expect(String(sent()[c.mine])).toBe('39');
    expect(sent()).toMatchObject({ rowVersion: 'V2' });
  });

  it.each(cases)('%s: ce s-a scris după salvare nu se pierde la recitirea ei', async (_, c) => {
    const { client } = await show(c);
    write('37', '38');
    changeReads({ [c.path]: down });
    await expectSaveCycle(save);
    write('38', '39');
    const value = typeof c.data[c.mine] === 'number' ? 38 : '38.000000';
    changeReads({ [c.path]: { ...c.data, [c.mine]: value, rowVersion: 'V2' } });
    await rereadAll(client);
    expect(screen.getByDisplayValue('39')).toBeTruthy();
    await expectDirty();
    save();
    await expectClean();
    expect(sent()).toMatchObject({ rowVersion: 'V2' });
  });

  it.each(cases)('%s: câmpul schimbat de un coleg ajunge în formular și în salvare, lângă ce s-a scris', async (_, c) => {
    const { client } = await show(c);
    write('37', '38');
    changeReads({ [c.path]: { ...c.data, [c.other]: c.otherValue, rowVersion: 'V7' } });
    await rereadAll(client);
    expect(screen.getByDisplayValue('38')).toBeTruthy();
    save();
    await expectClean();
    expect(String(sent()[c.mine])).toBe('38');
    expect(sent()).toMatchObject({ rowVersion: 'V7', [c.other]: c.otherValue });
  });

  it.each(cases)('%s: același câmp schimbat de un coleg pleacă cu versiunea veche; „Anulează” aduce valoarea lui', async (_, c) => {
    const { client } = await show(c);
    write('37', '38');
    changeReads({ [c.path]: { ...c.data, [c.mine]: typeof c.data[c.mine] === 'number' ? 36 : '36', rowVersion: 'V7' } });
    await rereadAll(client);
    failWrites(true);
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeTruthy();
    expect(sent()).toMatchObject({ rowVersion: 'V1' });
    press('common.cancel');
    expect(screen.getByDisplayValue('36')).toBeTruthy();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    await expectClean();
  });

  it.each(cases.slice(0, 2))('%s: zecimalele scrise altfel decât le întoarce serverul nu rămân o modificare după salvare', async (_, c) => {
    await show(c);
    write('37', '38,50');
    save();
    await waitFor(() => expect(sent()).toMatchObject({ [c.mine]: '38.5' }));
    await expectClean();
    expect(screen.getByDisplayValue('38,5')).toBeTruthy();
  });

  it.each(cases)('%s: fără dreptul de scriere, ce s-a scris nu se mai vede și nu se mai întreabă de el', async (_, c) => {
    await show(c);
    write('37', '38');
    await expectDirty();
    fireEvent.click(screen.getByText('fără drept'));
    expect(screen.getByDisplayValue('37')).toBeDisabled();
    await expectClean();
  });
});

it('articolul transportului se alege numai dintre cele care nu țin stoc', async () => {
  const [, c] = cases[0] as (typeof cases)[number];
  await show(c);
  expect(screen.getByText('articol')).toHaveAttribute('data-kind', 'expense');
});

describe('condițiile furnizorului fără rând salvat', () => {
  it('prima salvare pleacă fără versiune și fără modificări; după ea, cu recitirea eșuată, a doua are versiunea primită', async () => {
    const [, c] = cases[2] as (typeof cases)[number];
    await show(c, { ...terms, rowVersion: null });
    expect(screen.getByText(t('purch.st.firstSave'))).toBeTruthy();
    changeReads({ [c.path]: down });
    save();
    await waitFor(() => expect(screen.queryByText(t('purch.st.firstSave'))).toBeNull());
    expect(sent()).toMatchObject({ rowVersion: null, buyerUserId: 4 });
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
    write('37', '38');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(sent()).toMatchObject({ rowVersion: 'V2', paymentTermDays: 38 });
    await expectClean();
  });
});

describe('felul liniei propus pentru articol', () => {
  const path = '/api/purchasing/items/{itemId}/purchase-settings';
  const answer = (invoiceLineKind: number | null, rowVersion: string | null) => ({ ...itemSettings, invoiceLineKind, rowVersion });
  const show = async (reply: unknown) => {
    const view = showScreen(<Rights render={(can) => <ItemPurchaseTab itemId={7} active canManage={can} />} />, {
      reads: { [path]: itemSettings },
      writes: { [path]: reply },
    });
    await screen.findByLabelText(t('purch.item.kind.service'));
    await expectClean();
    return view;
  };
  const pick = (key: TextKey) => fireEvent.click(screen.getByLabelText(t(key)));

  it('alegerea e păzită; după salvarea cu recitirea eșuată, a doua pleacă de la versiunea primită', async () => {
    const { client } = await show(answer(3, 'V2'));
    pick('purch.item.kind.landed');
    changeReads({ [path]: down });
    await expectSaveCycle(save);
    expect(sent()).toMatchObject({ rowVersion: 'V1', invoiceLineKind: 3 });
    pick('purch.item.kind.reinvoice');
    await expectDirty();
    await rereadAll(client);
    expect(screen.getByLabelText(t('purch.item.kind.reinvoice'))).toBeChecked();
    save();
    await expectClean();
    expect(sent()).toMatchObject({ rowVersion: 'V2', invoiceLineKind: 6 });
  });

  it('marcajul șters nu mai are versiune: alegerea următoare pleacă fără ea', async () => {
    const { client } = await show(answer(null, null));
    changeReads({ [path]: { ...itemSettings, invoiceLineKind: 3 } });
    await rereadAll(client);
    pick('purch.item.kind.service');
    save();
    await expectClean();
    expect(sent()).toMatchObject({ rowVersion: 'V1', invoiceLineKind: null });
    pick('purch.item.kind.landed');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(sent()).toMatchObject({ rowVersion: null, invoiceLineKind: 3 });
  });

  it('alegerea unui coleg nu se suprascrie; fără drept, alegerea nesalvată se pierde', async () => {
    const { client } = await show(answer(3, 'V2'));
    pick('purch.item.kind.landed');
    changeReads({ [path]: { ...itemSettings, invoiceLineKind: 6, rowVersion: 'V7' } });
    await rereadAll(client);
    expect(screen.getByLabelText(t('purch.item.kind.landed'))).toBeChecked();
    failWrites(true);
    save();
    await screen.findByText('Refuzat de server.');
    expect(sent()).toMatchObject({ rowVersion: 'V1' });
    fireEvent.click(screen.getByText('fără drept'));
    expect(screen.getByLabelText(t('purch.item.kind.reinvoice'))).toBeChecked();
    await expectClean();
  });
});

describe('criteriile de evaluare', () => {
  const performancePath = '/api/purchasing/performance-settings';
  const show = async () => {
    const [, c] = cases[1] as (typeof cases)[number];
    const view = showScreen(<Rights render={c.render} />, {
      reads: { ...lookups, [performancePath]: performance },
      writes: { [criteriaPath]: 2, [performancePath]: 'V2' },
    });
    await screen.findByDisplayValue('Flexibilitate');
    await expectClean();
    return view;
  };
  const saveCriteria = () => press('common.save', 1);
  const list = () =>
    (sent().criteria as { id: number | null; code: string; name: string; sortOrder: number }[]).map((c) => [c.id, c.code, c.name, c.sortOrder]);
  const names = () => screen.getAllByLabelText<HTMLInputElement>(t('purch.perfcfg.col.name')).map((i) => i.value);
  const add = (code: string, name: string) => {
    press('purch.perfcfg.addCriterion');
    fireEvent.change(screen.getByLabelText(t('purch.perfcfg.col.code'), { selector: 'input' }), { target: { value: code } });
    fireEvent.change(screen.getAllByLabelText(t('purch.perfcfg.col.name')).at(-1) as HTMLElement, { target: { value: name } });
  };

  it('recitirea nu șterge ce s-a scris și aduce criteriul schimbat de un coleg', async () => {
    const { client } = await show();
    write('Flexibilitate', 'Scris');
    await rereadAll(client);
    expect(names()).toEqual(['Certificări', 'Scris']);
    changeReads({ [criteriaPath]: [criterion(1, 'CERTIFICARI', 'Al colegului'), criteria[1], criterion(3, 'ESG', 'Nou al colegului')] });
    await rereadAll(client);
    expect(names()).toEqual(['Al colegului', 'Scris', 'Nou al colegului']);
    await expectSaveCycle(saveCriteria);
    expect(list()).toEqual([
      [1, 'CERTIFICARI', 'Al colegului', 1],
      [2, 'FLEX', 'Scris', 2],
      [3, 'ESG', 'Nou al colegului', 3],
    ]);
  });

  it('criteriul schimbat și de un coleg nu se trimite; „Anulează” aduce valoarea lui', async () => {
    const { client } = await show();
    write('Flexibilitate', 'Scris');
    changeReads({ [criteriaPath]: [criteria[0], criterion(2, 'FLEX', 'Al colegului')] });
    await rereadAll(client);
    saveCriteria();
    expect(await screen.findByText(t('purch.perfcfg.criteriaChanged'))).toBeTruthy();
    expect(writes).toEqual([]);
    expect(names()).toEqual(['Certificări', 'Scris']);
    press('common.cancel', 1);
    expect(names()).toEqual(['Certificări', 'Al colegului']);
    expect(screen.queryByText(t('purch.perfcfg.criteriaChanged'))).toBeNull();
    await expectClean();
  });

  it('criteriul nou, salvat cu recitirea eșuată, nu apare de două ori când sosește, iar ce s-a scris apoi rămâne', async () => {
    const { client } = await show();
    add('esg', ' Sustenabilitate ');
    changeReads({ [criteriaPath]: down });
    await expectSaveCycle(saveCriteria);
    expect(list().at(-1)).toEqual([null, 'ESG', 'Sustenabilitate', 3]);
    expect(screen.queryByRole('button', { name: t('purch.perfcfg.removeNew') })).toBeNull();
    write('Sustenabilitate', 'Mediu');
    changeReads({ [criteriaPath]: [...criteria, criterion(9, 'ESG', 'Sustenabilitate', { sortOrder: 3 })] });
    await rereadAll(client);
    expect(names()).toEqual(['Certificări', 'Flexibilitate', 'Mediu']);
    await expectDirty();
    saveCriteria();
    await expectClean();
    expect(list().at(-1)).toEqual([9, 'ESG', 'Mediu', 3]);
  });

  it('a doua salvare după un criteriu nou necitit înapoi: întâi îi citește identificatorul, iar fără el se oprește cu motivul', async () => {
    await show();
    add('ESG', 'Sustenabilitate');
    changeReads({ [criteriaPath]: down });
    saveCriteria();
    await expectClean();
    write('Sustenabilitate', 'Mediu');
    saveCriteria();
    expect(await screen.findAllByText(t('app.reloadError'))).not.toHaveLength(0);
    expect(writes).toHaveLength(1);
    expect(names()).toEqual(['Certificări', 'Flexibilitate', 'Mediu']);
    changeReads({ [criteriaPath]: [...criteria, criterion(9, 'ESG', 'Sustenabilitate', { sortOrder: 3 })] });
    saveCriteria();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(list().at(-1)).toEqual([9, 'ESG', 'Mediu', 3]);
  });

  it('recitirea dinaintea salvării aduce și modificarea unui coleg: ea se vede întâi, apoi se salvează', async () => {
    await show();
    add('ESG', 'Sustenabilitate');
    changeReads({ [criteriaPath]: down });
    saveCriteria();
    await expectClean();
    write('Sustenabilitate', 'Mediu');
    changeReads({ [criteriaPath]: [criteria[0], criterion(2, 'FLEX', 'Al colegului'), criterion(9, 'ESG', 'Sustenabilitate', { sortOrder: 3 })] });
    saveCriteria();
    expect(await screen.findByText(t('purch.perfcfg.criteriaReread'))).toBeTruthy();
    expect(writes).toHaveLength(1);
    expect(names()).toEqual(['Certificări', 'Al colegului', 'Mediu']);
    saveCriteria();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(list()).toEqual([
      [1, 'CERTIFICARI', 'Certificări', 1],
      [2, 'FLEX', 'Al colegului', 2],
      [9, 'ESG', 'Mediu', 3],
    ]);
  });

  it('același criteriu schimbat și de un coleg după o recitire eșuată: recitirea se vede întâi, iar a doua salvare se oprește', async () => {
    await show();
    add('ESG', 'Sustenabilitate');
    changeReads({ [criteriaPath]: down });
    saveCriteria();
    await expectClean();
    write('Sustenabilitate', 'Mediu');
    changeReads({ [criteriaPath]: [...criteria, criterion(9, 'ESG', 'Al colegului', { sortOrder: 3 })] });
    saveCriteria();
    expect(await screen.findByText(t('purch.perfcfg.criteriaReread'))).toBeTruthy();
    saveCriteria();
    expect(await screen.findByText(t('purch.perfcfg.criteriaChanged'))).toBeTruthy();
    expect(writes).toHaveLength(1);
    expect(names()).toEqual(['Certificări', 'Flexibilitate', 'Mediu']);
  });

  it('criteriul adus de un coleg la valoarea dinaintea propriei salvări, după o recitire eșuată, nu se suprascrie', async () => {
    const { client } = await show();
    write('Flexibilitate', 'Prima');
    changeReads({ [criteriaPath]: down });
    saveCriteria();
    await expectClean();
    write('Prima', 'A doua');
    changeReads({ [criteriaPath]: criteria });
    await rereadAll(client);
    saveCriteria();
    expect(await screen.findByText(t('purch.perfcfg.criteriaChanged'))).toBeTruthy();
    expect(writes).toHaveLength(1);
    expect(names()).toEqual(['Certificări', 'A doua']);
  });

  it('ordinea nouă se vede după recitire, iar rândul adăugat și scos nu lasă o modificare', async () => {
    await show();
    add('ESG', 'Mediu');
    await expectDirty();
    press('purch.perfcfg.removeNew');
    await expectClean();
    fireEvent.change(screen.getAllByLabelText(t('purch.perfcfg.col.sort'))[1] as HTMLElement, { target: { value: '0' } });
    changeReads({ [criteriaPath]: [criterion(2, 'FLEX', 'Flexibilitate', { sortOrder: 0 }), criteria[0]] });
    saveCriteria();
    await waitFor(() => expect(names()).toEqual(['Flexibilitate', 'Certificări']));
    await expectClean();
  });

  it('salvarea setărilor nu atinge criteriile începute, nici invers', async () => {
    await show();
    write('Flexibilitate', 'Scris');
    write('37', '38');
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('common.save') })[0]).toBeDisabled());
    expect(names()).toEqual(['Certificări', 'Scris']);
    await expectDirty();
    write('38', '39');
    saveCriteria();
    await waitFor(() => expect(writes).toHaveLength(2));
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('common.save') })[1]).toBeDisabled());
    expect(screen.getByDisplayValue('39')).toBeTruthy();
    await expectDirty();
  });

  it('fără dreptul de scriere, criteriile revin la cele citite', async () => {
    await show();
    write('Flexibilitate', 'Scris');
    add('ESG', 'Mediu');
    fireEvent.click(screen.getByText('fără drept'));
    expect(names()).toEqual(['Certificări', 'Flexibilitate']);
    await expectClean();
  });
});
