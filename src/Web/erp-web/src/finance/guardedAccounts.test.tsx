import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { screenLock } from '../components/screenLock';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  held,
  noQuestion,
  refusedRow,
  notifierMock,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AltChartsPage } from './AltChartsPage';
import { CashFlowPlanItemsPage } from './CashFlowPlanItemsPage';
import { ChartOfAccountsPage } from './ChartOfAccountsPage';
import { DefaultAccountsPage } from './DefaultAccountsPage';
import { TreasurySettingsTab } from './TreasurySettingsTab';

// Conturile și configurările din Finanțe nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
// Utilizatorul din harness nu are firme; planurile alternative le bifează.
vi.mock('react-router', async (original) => {
  const real = await original<typeof import('react-router')>();
  return {
    ...real,
    useOutletContext: () => ({
      ...real.useOutletContext<object>(),
      companies: [
        { id: 1, name: 'Firma Unu' },
        { id: 2, name: 'Firma Doi' },
      ],
    }),
  };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string, scope: HTMLElement = document.body) => {
  fireEvent.click(within(scope).getByRole('button', { name }));
};
const field = (label: string, scope: HTMLElement = document.body) => within(scope).getByLabelText(label);
const tab = (label: string) => fireEvent.click(screen.getByRole('tab', { name: label }));
const row = (text: string) => {
  const found = screen.getAllByText(text).find((e) => e.closest('tr') !== null);
  if (found === undefined) throw new Error(`Nu există rândul ${text}`);
  return found;
};
/** Butonul din rândul care conține textul. */
const rowButton = (text: string, name: string) => fireEvent.click(within(row(text).closest('tr') as HTMLElement).getByRole('button', { name }));
/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};
const reload = async (client: { invalidateQueries: () => Promise<void> }) => {
  await act(() => client.invalidateQueries());
};

describe('planurile alternative', () => {
  const chart = (id: number, code: string) => ({
    id,
    code,
    name: `Plan ${code}`,
    kind: 2,
    purpose: 1,
    languageCode: 'en',
    isActive: true,
    requireCompleteMapping: false,
    accountCount: 0,
    ruleCount: 0,
    companyCount: 0,
    companies: [],
    rowVersion: 'A',
  });
  const reads = {
    '/api/finance/charts': [chart(1, 'IFRS'), chart(2, 'GRUP')],
    '/api/finance/charts/{id}': (init: { params: { path: { id: number } } }) => chart(init.params.path.id, init.params.path.id === 1 ? 'IFRS' : 'GRUP'),
    '/api/finance/gl-accounts': [{ id: 71, code: 'A1', name: 'Active', parentId: null, isPostable: true, isActive: true }],
  };
  const permissions = ['Fin.Chart.Manage'];
  const openChart = async () => {
    const view = showScreen(<AltChartsPage />, { reads, permissions });
    fireEvent.click(await screen.findByText('IFRS'));
    await screen.findByRole('tab', { name: t('alt.tab.data') });
    return view;
  };

  it('planul nou: „Rămân” păstrează datele, salvarea le încheie și deschide planul', async () => {
    showScreen(<AltChartsPage />, { reads, permissions, writes: { '/api/finance/charts': { id: 2, rowVersion: 'B' } } });
    await screen.findByText('IFRS');
    press(t('alt.new'));
    type(await screen.findByLabelText(t('alt.code')), 'NOU');
    type(field(t('alt.name')), 'Plan nou');
    await expectDirty();
    fireEvent.click(row('IFRS'));
    await answerLeave(false);
    expect(field(t('alt.code'))).toHaveValue('NOU');
    press(t('alt.new'));
    noQuestion();
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'GRUP Plan GRUP' })).toBeInTheDocument();
  });

  it('„Renunț” deschide celălalt plan', async () => {
    showScreen(<AltChartsPage />, { reads, permissions });
    await screen.findByText('IFRS');
    press(t('alt.new'));
    type(await screen.findByLabelText(t('alt.code')), 'NOU');
    await expectDirty();
    fireEvent.click(row('IFRS'));
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: 'IFRS Plan IFRS' })).toBeInTheDocument();
    await expectClean();
  });

  it('datele planului: bifa pusă și scoasă e curată, tabul le păstrează, „+ Plan nou” întreabă, salvarea le încheie', async () => {
    await openChart();
    tab(t('alt.tab.data'));
    const firm = await screen.findByRole('checkbox', { name: 'Firma Unu' });
    await expectClean();
    fireEvent.click(firm);
    await expectDirty();
    fireEvent.click(firm);
    await expectClean();
    fireEvent.click(firm);
    await expectDirty();
    tab(t('alt.tab.accounts'));
    noQuestion();
    tab(t('alt.tab.data'));
    expect(screen.getByRole('checkbox', { name: 'Firma Unu' })).toBeChecked();
    press(t('alt.new'));
    await answerLeave(false);
    expect(screen.getByRole('checkbox', { name: 'Firma Unu' })).toBeChecked();
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('datele neatinse ale planului urmează reîncărcările: salvarea nu readuce firmele vechi', async () => {
    const { client } = await openChart();
    tab(t('alt.tab.data'));
    await screen.findByLabelText(t('alt.language'));
    tab(t('alt.tab.accounts'));
    changeReads({ '/api/finance/charts/{id}': { ...chart(1, 'IFRS'), companies: [{ companyId: 2 }], rowVersion: 'B' } });
    await reload(client);
    tab(t('alt.tab.data'));
    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'Firma Doi' })).toBeChecked());
    expect(unsavedChanges.any()).toBe(false);
    type(field(t('alt.language')), 'fr');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ languageCode: 'fr', companies: [2], rowVersion: 'B' });
  });

  it('contul nou: rămâne la alt tab și la alt plan, se încheie la adăugare', async () => {
    await openChart();
    const accounts = () => screen.getByRole('heading', { name: t('alt.addAccount') }).parentElement as HTMLElement;
    type(field(t('alt.code'), accounts()), 'A2');
    type(field(t('alt.name'), accounts()), 'Datorii');
    type(field(t('alt.parent'), accounts()), '71');
    await expectDirty();
    tab(t('alt.tab.data'));
    tab(t('alt.tab.accounts'));
    expect(field(t('alt.code'), accounts())).toHaveValue('A2');
    fireEvent.click(row('GRUP'));
    await answerLeave(false);
    expect(field(t('alt.code'), accounts())).toHaveValue('A2');
    await expectSaveCycle(() => press(t('common.add')));
    expect(field(t('alt.code'), accounts())).toHaveValue('');
  });

  it('verificarea fișierului de import nu încheie contul început', async () => {
    const counts = { totalRows: 1, validRows: 1, existingRows: 0, errorRows: 0, importedRows: 0, errorFile: null };
    showScreen(<AltChartsPage />, { reads, permissions, writes: { '/api/finance/charts/{id}/accounts/import': counts } });
    fireEvent.click(await screen.findByText('IFRS'));
    const heading = await screen.findByRole('heading', { name: t('alt.addAccount') });
    type(field(t('alt.code'), heading.parentElement as HTMLElement), 'A2');
    await expectDirty();
    fireEvent.change(field(t('chart.file')), { target: { files: [new File(['x'], 'conturi.xlsx')] } });
    press(t('chart.check'));
    expect(await screen.findByText(t('chart.importResult', { total: 1, valid: 1, existing: 0, errors: 0, imported: 0 }))).toBeInTheDocument();
    expect(unsavedChanges.any()).toBe(true);
    expect(field(t('alt.code'), heading.parentElement as HTMLElement)).toHaveValue('A2');
  });

  it('o reîncărcare eșuată se vede și nu ia datele planului', async () => {
    const { client } = await openChart();
    tab(t('alt.tab.data'));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Firma Unu' }));
    await expectDirty();
    changeReads({ '/api/finance/charts': unreachable, '/api/finance/charts/{id}': unreachable });
    await reload(client);
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
    expect(screen.getByRole('checkbox', { name: 'Firma Unu' })).toBeChecked();
    expect(unsavedChanges.any()).toBe(true);
  });

  it('conturile necitite arată eroarea, nu „fără conturi”', async () => {
    showScreen(<AltChartsPage />, { reads: { ...reads, '/api/finance/gl-accounts': unreachable }, permissions });
    fireEvent.click(await screen.findByText('IFRS'));
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.queryByText(t('alt.noAccounts'))).toBeNull();
  });
});

describe('sumele planificate', () => {
  const item = (id: number, description: string) => ({
    id,
    description,
    categoryId: 3,
    categoryName: 'Chirii',
    direction: 2,
    currencyCode: 'RON',
    amount: '100.00',
    treasuryAccountId: null,
    firstDate: '2026-12-01',
    recurrence: 1,
    recurrenceDay: 5,
    endDate: null,
    isActive: true,
    probability: 100,
    rowVersion: 'A',
  });
  const reads = {
    '/api/finance/cash-flow/plan-items': [item(1, 'Chirie sediu'), item(2, 'Chirie depozit')],
    '/api/finance/cash-flow/categories': [{ id: 3, name: 'Chirii', isActive: true, direction: 2 }],
    '/api/finance/treasury-accounts': { accounts: [] },
  };
  const permissions = ['Fin.CashFlow.Plan'];
  const amount = () => screen.getByLabelText(t('cfp.f.amount'));
  const open = async () => {
    const view = showScreen(<CashFlowPlanItemsPage />, { reads, permissions });
    fireEvent.click(await screen.findByText('Chirie sediu'));
    await screen.findByRole('option', { name: 'Chirii' });
    await expectClean();
    type(amount(), '250.00');
    await expectDirty();
    return view;
  };

  it('alt rând sau „Sumă nouă” întreabă, filtrul nu, iar salvarea încheie', async () => {
    await open();
    fireEvent.click(row('Chirie depozit'));
    await answerLeave(false);
    expect(amount()).toHaveValue('250.00');
    press(t('cfp.new'));
    await answerLeave(false);
    expect(amount()).toHaveValue('250.00');
    fireEvent.click(row('Chirie sediu'));
    noQuestion();
    press(t('cfp.filter.inactive'));
    noQuestion();
    expect(amount()).toHaveValue('250.00');
    await expectSaveCycle(() => press(t('common.save')));
    expect(screen.getByText(t('cfp.pick'))).toBeInTheDocument();
  });

  it('„Renunț” deschide celălalt rând cu datele lui', async () => {
    await open();
    fireEvent.click(row('Chirie depozit'));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByLabelText(t('cfp.f.description'))).toHaveValue('Chirie depozit'));
    expect(amount()).toHaveValue('100,00');
    await expectClean();
  });

  it('ștergerea și „Anulează” închid fișa fără întrebare', async () => {
    await open();
    await expectSaveCycle(() => press(t('cfp.delete')));
    noQuestion();
    expect(screen.getByText(t('cfp.pick'))).toBeInTheDocument();
    press(t('cfp.new'));
    type(await screen.findByLabelText(t('cfp.f.description')), 'Nouă');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });

  it('un număr ambiguu oprește salvarea, nu și ștergerea', async () => {
    await open();
    type(amount(), '1.500');
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
    press(t('cfp.delete'));
    expect(await screen.findByText(t('cfp.pick'))).toBeInTheDocument();
    expect(writes.map((w) => w.call)).toEqual(['DELETE /api/finance/cash-flow/plan-items/{id}']);
  });

  it('reîncărcările eșuate se văd și nu iau ce s-a scris', async () => {
    const { client } = await open();
    changeReads({
      '/api/finance/cash-flow/plan-items': unreachable,
      '/api/finance/cash-flow/categories': unreachable,
      '/api/finance/treasury-accounts': unreachable,
    });
    await reload(client);
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(3));
    expect(amount()).toHaveValue('250.00');
    expect(unsavedChanges.any()).toBe(true);
  });
});

describe('planul de conturi', () => {
  const account = (id: number, code: string, name: string, parentId: number | null, level = 3) => ({
    id,
    code,
    name,
    parentId,
    level,
    accountType: 1,
    companyId: null,
    isSystem: parentId === null,
    isActive: true,
    isPostable: true,
    manualPosting: true,
    taxTreatment: 0,
    validFrom: null,
  });
  const accounts = [account(1, '401', 'Furnizori', null), account(2, '411', 'Clienti', null), account(3, '401.01', 'Interni', 1, 5)];
  const detail = (id: number, extra: object = {}) => ({
    ...accounts.find((a) => a.id === id),
    isSystem: false,
    parentCode: null,
    saftAccountCode: null,
    closingTarget: 0,
    currencyMode: 0,
    currencyCode: null,
    partyRequirement: 0,
    statutoryReporting: true,
    validTo: null,
    roles: [],
    nameHistory: [],
    dimensions: [],
    rowVersion: 'A',
    ...extra,
  });
  const reads = {
    '/api/finance/gl-accounts': accounts,
    '/api/finance/gl-accounts/{id}': (init: { params: { path: { id: number } } }) => detail(init.params.path.id),
    '/api/finance/journals': [
      { id: 5, code: 'DV', name: 'Diverse', isActive: true },
      { id: 6, code: 'BC', name: 'Banca', isActive: true },
    ],
  };
  const permissions = ['Fin.Account.Manage'];
  const name = () => screen.getByLabelText(t('chart.name'));
  const pick = async (code = '401') => {
    fireEvent.click(await screen.findByText(code));
    await screen.findByRole('tab', { name: t('chart.tab.general') });
  };
  const show = async () => {
    const view = showScreen(<ChartOfAccountsPage />, { reads, permissions });
    await pick();
    return view;
  };

  it('datele contului: alt cont, din clic sau tastatură, și panourile din antet întreabă; salvarea încheie', async () => {
    await show();
    await expectClean();
    type(name(), 'Furnizori interni');
    await expectDirty();
    fireEvent.click(row('411'));
    await answerLeave(false);
    fireEvent.keyDown(row('411').closest('tr') as HTMLElement, { key: 'Enter' });
    await answerLeave(false);
    for (const button of ['chart.import', 'chart.split', 'chart.newAnalytic'] as const) {
      press(t(button));
      await answerLeave(false);
      expect(name()).toHaveValue('Furnizori interni');
    }
    fireEvent.keyDown(screen.getByRole('button', { name: t('chart.expand') }), { key: 'Enter' });
    fireEvent.click(row('401'));
    noQuestion();
    await expectSaveCycle(() => press(t('common.save')));
    expect(name()).toHaveValue('Furnizori interni');
  });

  it('„Renunț” deschide celălalt cont', async () => {
    await show();
    type(name(), 'De aruncat');
    await expectDirty();
    fireEvent.click(row('411'));
    await answerLeave(true);
    await waitFor(() => expect(name()).toHaveValue('Clienti'));
    await expectClean();
  });

  it('dezactivarea nu ia datele scrise și nu le socotește salvate; salvarea trimite versiunea nouă', async () => {
    await show();
    type(name(), 'Furnizori interni');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts/{id}': detail(1, { isActive: false, rowVersion: 'B' }) });
    press(t('chart.deactivate'));
    await screen.findByRole('button', { name: t('chart.activate') });
    expect(name()).toHaveValue('Furnizori interni');
    expect(unsavedChanges.any()).toBe(true);
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ name: 'Furnizori interni', rowVersion: 'B' });
  });

  it('datele neatinse ale contului urmează reîncărcările: salvarea nu suprascrie denumirea schimbată de altcineva', async () => {
    await show();
    tab(t('chart.tab.dimensions'));
    changeReads({ '/api/finance/gl-accounts/{id}': detail(1, { name: 'Redenumit', rowVersion: 'B' }) });
    press(t('common.save'));
    await screen.findByRole('heading', { name: /Redenumit/ });
    tab(t('chart.tab.general'));
    expect(name()).toHaveValue('Redenumit');
    expect(unsavedChanges.any()).toBe(false);
    type(field(t('chart.currencyOnly')), 'EUR');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ name: 'Redenumit', currencyCode: 'EUR', rowVersion: 'B' });
  });

  it('același câmp schimbat și de altcineva: textul rămâne, iar versiunea veche face serverul să refuze', async () => {
    const { client } = await show();
    type(name(), 'Furnizori interni');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts/{id}': detail(1, { name: 'Redenumit', rowVersion: 'B' }) });
    await reload(client);
    await screen.findByRole('heading', { name: /Redenumit/ });
    expect(name()).toHaveValue('Furnizori interni');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ name: 'Furnizori interni', rowVersion: 'A' });
  });

  it('regula pusă de altcineva pe altă dimensiune pleacă odată cu salvarea', async () => {
    const { client } = await show();
    tab(t('chart.tab.dimensions'));
    type(screen.getAllByRole('combobox')[0] as HTMLElement, '2');
    await expectDirty();
    changeReads({
      '/api/finance/gl-accounts/{id}': detail(1, { dimensions: [{ dimensionType: 'PROJECT', mode: 1, isInherited: false, fromCode: '401' }], rowVersion: 'B' }),
    });
    await reload(client);
    await waitFor(() => expect(screen.getAllByRole('combobox')[1]).toHaveValue('1'));
    expect(screen.getAllByRole('combobox')[0]).toHaveValue('2');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect((writes[0]?.body as { rules: unknown[] }).rules).toEqual(
      expect.arrayContaining([
        { dimensionType: 'COST_CENTER', mode: 2 },
        { dimensionType: 'PROJECT', mode: 1 },
      ]),
    );
  });

  it('regula schimbată de un coleg pe aceeași dimensiune oprește salvarea', async () => {
    const { client } = await show();
    tab(t('chart.tab.dimensions'));
    type(screen.getAllByRole('combobox')[0] as HTMLElement, '2');
    await expectDirty();
    changeReads({
      '/api/finance/gl-accounts/{id}': detail(1, {
        dimensions: [{ dimensionType: 'COST_CENTER', mode: 1, isInherited: false, fromCode: '401' }],
        rowVersion: 'B',
      }),
    });
    await rereadAll(client);
    press(t('common.save'));
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    expect(screen.getAllByRole('combobox')[0]).toHaveValue('2');
  });

  it('regula scoasă de un coleg după o recitire eșuată se vede scoasă', async () => {
    const { client } = await show();
    tab(t('chart.tab.dimensions'));
    type(screen.getAllByRole('combobox')[0] as HTMLElement, '2');
    changeReads({ '/api/finance/gl-accounts/{id}': unreachable });
    press(t('common.save'));
    await expectClean();
    changeReads({ '/api/finance/gl-accounts/{id}': detail(1) });
    await rereadAll(client);
    await waitFor(() => expect(screen.getAllByRole('combobox')[0]).toHaveValue(''));
  });

  it('dimensiunile și datele generale rămân la schimbarea tabului; fiecare se încheie cu salvarea ei', async () => {
    await show();
    type(name(), 'Furnizori interni');
    tab(t('chart.tab.dimensions'));
    const modes = () => screen.getAllByRole('combobox');
    type(modes()[0] as HTMLElement, '2');
    tab(t('chart.tab.history'));
    noQuestion();
    tab(t('chart.tab.general'));
    expect(name()).toHaveValue('Furnizori interni');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(true);
    tab(t('chart.tab.dimensions'));
    expect(modes()[0]).toHaveValue('2');
    writes.length = 0;
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.call).toBe('PUT /api/finance/gl-accounts/{id}/dimension-rules');
  });

  it('dimensiunile: alt cont întreabă', async () => {
    await show();
    tab(t('chart.tab.dimensions'));
    await expectClean();
    type(screen.getAllByRole('combobox')[0] as HTMLElement, '2');
    await expectDirty();
    fireEvent.click(row('411'));
    await answerLeave(false);
    expect(screen.getAllByRole('combobox')[0]).toHaveValue('2');
  });

  it('analiticul nou: codul propus e curat, alt cont întreabă, salvarea deschide contul salvat', async () => {
    showScreen(<ChartOfAccountsPage />, { reads, permissions, writes: { '/api/finance/gl-accounts': { id: 3, rowVersion: 'B' } } });
    await pick();
    press(t('chart.newAnalytic'));
    await screen.findByRole('heading', { name: t('chart.newUnder', { code: '401', name: 'Furnizori' }) });
    expect(screen.getByLabelText(t('chart.code'))).toHaveValue('401.02');
    await expectClean();
    type(name(), 'Externi');
    await expectDirty();
    fireEvent.click(row('411'));
    await answerLeave(false);
    // Rândul contului părinte închide formularul, deci întreabă și el.
    fireEvent.click(row('401'));
    await answerLeave(false);
    expect(name()).toHaveValue('Externi');
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: /401\.01 Interni/ })).toBeInTheDocument();
  });

  it('analiticul nou și eroarea rămân pe ecran când alt filtru nu se poate citi', async () => {
    await show();
    press(t('chart.newAnalytic'));
    await screen.findByRole('heading', { name: t('chart.newUnder', { code: '401', name: 'Furnizori' }) });
    type(name(), 'Externi');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts': unreachable });
    press(t('chart.filter.inactive'));
    expect(name()).toHaveValue('Externi');
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(name()).toHaveValue('Externi');
    expect(unsavedChanges.any()).toBe(true);
    noQuestion();
  });

  it('analiticul nou rămâne deschis și când contul părinte iese din plan la reîncărcare', async () => {
    const { client } = await show();
    press(t('chart.newAnalytic'));
    await screen.findByRole('heading', { name: t('chart.newUnder', { code: '401', name: 'Furnizori' }) });
    type(name(), 'Externi');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts': [accounts[1]] });
    await reload(client);
    await waitFor(() => expect(screen.queryByText('401')).toBeNull());
    expect(name()).toHaveValue('Externi');
  });

  it('împărțirea contului: data, jurnalul și procentele se păzesc până la nota creată', async () => {
    showScreen(<ChartOfAccountsPage />, { reads, permissions, writes: { '/api/finance/gl-accounts/{id}/split': { lineCount: 2, movedRon: '10.00' } } });
    await pick();
    press(t('chart.split'));
    const percent = await screen.findByLabelText(`${t('chart.splitPercent')} 401.01`);
    await waitFor(() => expect(screen.getByLabelText(t('chart.splitJournal'))).toHaveValue('5'));
    await expectClean();
    type(percent, '100');
    await expectDirty();
    type(percent, '');
    await expectClean();
    type(screen.getByLabelText(t('chart.splitJournal')), '6');
    await expectDirty();
    type(percent, '100');
    type(screen.getByLabelText(t('chart.splitDate')), '2026-12-31');
    fireEvent.click(row('411'));
    await answerLeave(false);
    expect(screen.getByLabelText(`${t('chart.splitPercent')} 401.01`)).toHaveValue('100');
    await expectSaveCycle(() => press(t('chart.splitRun')));
    expect(await screen.findByRole('tab', { name: t('chart.tab.general') })).toBeInTheDocument();
  });

  it('refuzul unui procent numește analiticul: pleacă numai cele completate, iar tabelul nu are numere (R260)', async () => {
    showScreen(<ChartOfAccountsPage />, {
      reads: { ...reads, '/api/finance/gl-accounts': [...accounts, account(4, '401.02', 'Externi', 1, 5)] },
      permissions,
      writes: { '/api/finance/gl-accounts/{id}/split': refusedRow({ 'targets[0].percent': 'Rândul 1: Procentul e între 0 și 100.' }) },
    });
    await pick();
    press(t('chart.split'));
    type(await screen.findByLabelText(`${t('chart.splitPercent')} 401.02`), '100');
    type(screen.getByLabelText(t('chart.splitDate')), '2026-12-31');
    await waitFor(() => expect(screen.getByRole('button', { name: t('chart.splitRun') })).toBeEnabled());
    press(t('chart.splitRun'));
    expect(await screen.findByText('401.02: Procentul e între 0 și 100.')).toBeInTheDocument();
    expect(writes.at(-1)?.body).toMatchObject({ targets: [{ accountId: 4 }] });
  });

  it('procentele rămân când alt filtru sau jurnalele nu se pot citi', async () => {
    const { client } = await show();
    press(t('chart.split'));
    type(await screen.findByLabelText(`${t('chart.splitPercent')} 401.01`), '100');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts': unreachable, '/api/finance/journals': unreachable });
    press(t('chart.filter.inactive'));
    await reload(client);
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
    expect(screen.getByLabelText(`${t('chart.splitPercent')} 401.01`)).toHaveValue('100');
  });

  it('o reîncărcare eșuată a contului se vede și nu ia datele scrise', async () => {
    const { client } = await show();
    type(name(), 'Furnizori interni');
    await expectDirty();
    changeReads({ '/api/finance/gl-accounts/{id}': unreachable });
    await reload(client);
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(name()).toHaveValue('Furnizori interni');
    expect(unsavedChanges.any()).toBe(true);
  });
});

describe('conturile implicite', () => {
  const groupRow = {
    id: 1,
    itemGroupId: 8,
    itemGroupCode: 'MARFA',
    itemGroupName: 'Mărfuri',
    accountKey: 'Revenue',
    accountCode: '707',
    accountName: 'Venituri',
  };
  const warehouseRow = { id: 1, warehouseId: 9, warehouseCode: 'DEP', warehouseName: 'Depozit', accountCode: '371', accountName: 'Mărfuri', isOverride: false };
  const reads = {
    '/api/finance/gl-account-roles': [
      { id: 1, role: 'SupplierPayable', companyId: 1, accountCode: '401', accountName: 'Furnizori', partnerKind: null, currencyCode: null, validTo: null },
    ],
    '/api/finance/gl-accounts': [
      { id: 11, code: '401', name: 'Furnizori', isPostable: true, isActive: true },
      { id: 12, code: '404', name: 'Furnizori de imobilizări', isPostable: true, isActive: true },
    ],
    '/api/finance/posting-defaults': { defaultCostCenterId: null, costCenters: [{ id: 4, code: 'ADM', name: 'Administrativ' }] },
    '/api/finance/item-group-accounts': [groupRow],
    '/api/finance/warehouse-accounts': [warehouseRow],
    '/api/core/items/lookups': { groups: [{ id: 8, code: 'MARFA', name: 'Mărfuri' }] },
    '/api/core/dimensions': { values: [{ id: 9, code: 'DEP', name: 'Depozit' }] },
  };
  const permissions = ['Fin.Account.Manage'];
  const region = (label: string) => screen.getByRole('region', { name: label });
  const account = (label: string) => field(t('entry.account'), region(label));
  const own = t('roles.own');
  const groups = t('roles.groups');
  const warehouses = t('roles.warehouses');
  const show = async () => {
    const view = showScreen(<DefaultAccountsPage />, { reads, permissions });
    await waitFor(() => expect(account(own)).toHaveValue('401'));
    await screen.findByRole('option', { name: 'ADM · Administrativ' });
    await screen.findByRole('option', { name: 'MARFA · Mărfuri' });
    await screen.findByRole('option', { name: 'DEP · Depozit' });
    await expectClean();
    return view;
  };

  it('atribuirile firmei se încheie numai cu salvarea reușită', async () => {
    await show();
    type(account(own), '404');
    const save = () => press(t('common.save'), document.querySelector('.head') as HTMLElement);
    await expectSaveCycle(save);
    expect(document.querySelector('.head button')).toBeNull();
  });

  it('după o recitire eșuată, salvarea următoare pleacă de la ce s-a salvat, nu de la lista veche', async () => {
    const { client } = await show();
    type(account(own), '404');
    changeReads({ '/api/finance/gl-account-roles': unreachable });
    const save = () => press(t('common.save'), document.querySelector('.head') as HTMLElement);
    save();
    await expectClean();
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(account(own)).toHaveValue('404');
    press(t('roles.add'));
    const added = within(region(own)).getAllByLabelText(t('entry.account'))[1] as HTMLElement;
    type(added, '401');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect((writes[1]?.body as { roles: { accountId: number }[] }).roles.map((r) => r.accountId)).toEqual([12, 11]);
    await expectClean();
    // Lista sosită ia locul rândurilor salvate.
    changeReads({ '/api/finance/gl-account-roles': [{ ...reads['/api/finance/gl-account-roles'][0], id: 9, accountCode: '404' }] });
    await reload(client);
    await waitFor(() => expect(within(region(own)).getAllByLabelText(t('entry.account'))).toHaveLength(1));
    expect(account(own)).toHaveValue('404');
  });

  it('un rând adăugat sau șters e o modificare', async () => {
    const { router } = await show();
    press(t('entry.delete'), region(own));
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(within(region(own)).queryByLabelText(t('entry.account'))).toBeNull();
    press(t('roles.add'));
    expect(account(own)).toHaveValue('');
  });

  it('centrul de cost implicit', async () => {
    await show();
    const costCenter = region(t('roles.costCenter'));
    type(within(costCenter).getByRole('combobox'), '4');
    await expectSaveCycle(() => press(t('common.save'), costCenter));
  });

  it('centrul de cost ales și de un coleg oprește salvarea; după o recitire eșuată se vede ce e pe server', async () => {
    const { client } = await show();
    const costCenter = region(t('roles.costCenter'));
    const chosen = () => within(costCenter).getByRole('combobox');
    const path = '/api/finance/posting-defaults';
    const costCenters = [
      { id: 4, code: 'ADM', name: 'Administrativ' },
      { id: 5, code: 'PROD', name: 'Producție' },
    ];
    type(chosen(), '4');
    changeReads({ [path]: { defaultCostCenterId: 5, costCenters } });
    await rereadAll(client);
    press(t('common.save'), costCenter);
    expect(await within(costCenter).findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(chosen(), '5');
    await expectClean();
    expect(within(costCenter).queryByText(t('app.changedByOther'))).toBeNull();
    type(chosen(), '4');
    changeReads({ [path]: unreachable });
    press(t('common.save'), costCenter);
    await expectClean();
    changeReads({ [path]: { defaultCostCenterId: 5, costCenters } });
    await rereadAll(client);
    await waitFor(() => expect(chosen()).toHaveValue('5'));
  });

  it('contul grupei: ștergerea unui rând nu îl atinge, salvarea îl încheie', async () => {
    await show();
    type(field(t('roles.group'), region(groups)), '8');
    await expectDirty();
    type(account(groups), '704');
    press(t('entry.delete'), region(groups));
    await waitFor(() => expect(writes).toHaveLength(1));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(account(groups)).toHaveValue('704');
    expect(unsavedChanges.any()).toBe(true);
    writes.length = 0;
    await expectSaveCycle(() => press(t('common.save'), region(groups)));
    expect(account(groups)).toHaveValue('');
  });

  it('contul gestiunii: ștergerea unui rând nu îl atinge, salvarea îl încheie', async () => {
    await show();
    type(field(t('roles.warehouse'), region(warehouses)), '9');
    await expectDirty();
    type(account(warehouses), '357');
    fireEvent.click(within(region(warehouses)).getByRole('checkbox'));
    press(t('entry.delete'), region(warehouses));
    await waitFor(() => expect(writes).toHaveLength(1));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(account(warehouses)).toHaveValue('357');
    expect(unsavedChanges.any()).toBe(true);
    writes.length = 0;
    await expectSaveCycle(() => press(t('common.save'), region(warehouses)));
    expect(account(warehouses)).toHaveValue('');
  });

  it('reîncărcările eșuate se văd toate și nu iau nimic din ce s-a scris', async () => {
    const { client } = await show();
    type(account(own), '404');
    type(within(region(t('roles.costCenter'))).getByRole('combobox'), '4');
    type(account(groups), '704');
    type(account(warehouses), '357');
    changeReads(Object.fromEntries(Object.keys(reads).map((path) => [path, unreachable])));
    await reload(client);
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(7));
    expect(account(own)).toHaveValue('404');
    expect(within(region(t('roles.costCenter'))).getByRole('combobox')).toHaveValue('4');
    expect(account(groups)).toHaveValue('704');
    expect(account(warehouses)).toHaveValue('357');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('atribuiri necitite: nu se poate adăuga un rând, a cărui salvare le-ar șterge pe celelalte', async () => {
    showScreen(<DefaultAccountsPage />, { reads: { ...reads, '/api/finance/gl-account-roles': unreachable }, permissions });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(within(region(own)).queryByRole('button', { name: t('roles.add') })).toBeNull();
  });

  it('prima citire eșuată a centrului de cost se vede', async () => {
    showScreen(<DefaultAccountsPage />, { reads: { ...reads, '/api/finance/posting-defaults': unreachable }, permissions });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });
});

describe('configurarea trezoreriei', () => {
  const operation = (id: number, code: string) => ({
    id,
    code,
    name: `Operațiune ${code}`,
    direction: 1,
    requiresPartner: false,
    requiresEmployee: false,
    requiresCounterAccount: false,
    settlementKind: 0,
    counterGlAccountCode: null,
    cashLimitCategory: null,
    cashFlowCategoryId: null,
    appliesToCash: true,
    appliesToBank: false,
    isActive: true,
    isSystem: false,
    rowVersion: 'A',
  });
  const expense = (id: number, code: string) => ({
    id,
    code,
    name: `Cheltuială ${code}`,
    isPerDiem: false,
    dailyAmount: null,
    nonTaxableDailyLimit: null,
    vatDeductibleOnReceipt: false,
    vatDeductionPercent: '100.00',
    validFrom: '2026-01-01',
    validTo: null,
    counterGlAccountCode: null,
    isSystem: false,
    isActive: true,
    rowVersion: 'A',
  });
  const limit = (id: number, category: string) => ({
    id,
    category,
    amount: `${String(id)}000.00`,
    action: 1,
    validFrom: '2026-01-01',
    validTo: null,
    isLegal: false,
    legalReference: null,
    rowVersion: 'A',
  });
  const settings = {
    requireApproval: false,
    autoValidateLevel: 2,
    cardFeeTolerancePercent: '3.00',
    cardSettlementDays: 2,
    requireSpvInvoice: 1,
    writeOffMaxAmountRon: '1.00',
    advanceSettlementWorkingDays: 3,
    separateExpenseReportDuties: true,
  };
  const profile = (id: number, code: string) => ({
    id,
    code,
    name: `Profil ${code}`,
    bankBic: null,
    statementFormat: 3,
    csvMapping: '{}',
    paymentFormat: 1,
    paymentMapping: null,
    maxRemittanceLength: 140,
    isActive: true,
    isSystem: false,
    accountCount: 0,
    rowVersion: 'A',
  });
  const acquirer = (id: number, code: string) => ({ id, code, name: `Procesator ${code}`, counterpartyIban: null, isActive: true, rowVersion: 'A' });
  const reads = {
    '/api/finance/operation-types': [operation(1, 'APORT'), operation(2, 'CHIRIE')],
    '/api/finance/cash-flow/categories': [],
    '/api/finance/expense-types': [expense(1, 'CAZARE'), expense(2, 'TRANSPORT')],
    '/api/finance/cash-limits': [limit(1, 'PlataPJ'), limit(2, 'SoldCasa')],
    '/api/finance/settings': settings,
    '/api/finance/bank-format-profiles': [profile(1, 'CSV1'), profile(2, 'CSV2')],
    '/api/finance/bank-accounts': [],
    '/api/finance/card-acquirers': [acquirer(1, 'NETOPIA'), acquirer(2, 'EURONET')],
  };
  const user = {
    companyId: 1,
    permissions: ['Fin.Treasury.Configure', 'Fin.CashLimit.Manage', 'Fin.BankFormat.Manage'],
  } as unknown as CurrentUser;
  const show = async (section: string, writeAnswers: Record<string, unknown> = {}) => {
    const view = showScreen(<TreasurySettingsTab user={user} />, { reads, writes: writeAnswers });
    await screen.findByText('APORT');
    if (section !== t('settings.operations')) tab(section);
    await waitFor(() => expect(screen.getByRole('tab', { name: section })).toHaveAttribute('aria-selected', 'true'));
    return view;
  };
  const code = t('treasury.field.code');
  const name = t('treasury.field.name');

  /** Formularele cu listă deasupra: cum se deschide un rând, ce câmp se scrie și ce arată el la fiecare rând. */
  const editors = [
    {
      form: 'operațiunile',
      section: t('settings.operations'),
      path: '/api/finance/operation-types',
      open: (second: boolean) => void fireEvent.click(row(second ? 'CHIRIE' : 'APORT')),
      label: name,
      second: 'Operațiune CHIRIE',
      start: t('settings.newRow'),
      other: t('settings.expenses'),
    },
    {
      form: 'cheltuielile',
      section: t('settings.expenses'),
      path: '/api/finance/expense-types',
      open: (second: boolean) => rowButton(second ? 'TRANSPORT' : 'CAZARE', t('settings.edit')),
      label: name,
      second: 'Cheltuială TRANSPORT',
      start: t('settings.newRow'),
      other: t('settings.operations'),
    },
    {
      form: 'plafoanele',
      section: t('settings.limits'),
      path: '/api/finance/cash-limits',
      open: (second: boolean) => void fireEvent.click(row(second ? 'SoldCasa' : 'PlataPJ')),
      label: t('settings.amount'),
      second: '2000,00',
      start: t('settings.newOwnLimit'),
      other: t('settings.operations'),
    },
    {
      form: 'profilele bancare',
      section: t('cfg.bank.profiles'),
      path: '/api/finance/bank-format-profiles',
      open: (second: boolean) => rowButton(second ? 'CSV2' : 'CSV1', t('cfg.bank.edit')),
      label: t('cfg.bank.name'),
      second: 'Profil CSV2',
      start: t('cfg.bank.newProfile'),
      other: t('settings.operations'),
    },
    {
      form: 'procesatorii de carduri',
      section: t('cfg.bank.acquirers'),
      path: '/api/finance/card-acquirers',
      open: (second: boolean) => rowButton(second ? 'EURONET' : 'NETOPIA', t('cfg.bank.edit')),
      label: t('cfg.bank.name'),
      second: 'Procesator EURONET',
      start: undefined,
      other: t('settings.operations'),
    },
  ];

  const openFirst = async (e: (typeof editors)[number], writeAnswers: Record<string, unknown> = {}) => {
    const view = await show(e.section, writeAnswers);
    await waitFor(() => e.open(false));
    await waitFor(() => expect(field(e.label)).not.toHaveValue(''));
    await expectClean();
    type(field(e.label), '77');
    await expectDirty();
    return view;
  };

  it.each(editors)('$form: alt rând și altă secțiune întreabă, salvarea încheie', async (e) => {
    await openFirst(e);
    e.open(false);
    noQuestion();
    e.open(true);
    await answerLeave(false);
    expect(field(e.label)).toHaveValue('77');
    tab(e.other);
    await answerLeave(false);
    expect(field(e.label)).toHaveValue('77');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.call).toBe(`PUT ${e.path}/{id}`);
    expect(screen.queryByDisplayValue('77')).toBeNull();
  });

  it.each(editors)('$form: „Renunț” încarcă rândul cerut, curat, apoi păzit din nou', async (e) => {
    await openFirst(e);
    e.open(true);
    await answerLeave(true);
    await waitFor(() => expect(field(e.label)).toHaveValue(e.second));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
    type(field(e.label), '88');
    await expectDirty();
    tab(e.other);
    await answerLeave(true);
    await waitFor(() => expect(screen.getByRole('tab', { name: e.other })).toHaveAttribute('aria-selected', 'true'));
    await expectClean();
  });

  it.each(editors)('$form: ecranul e blocat până la răspuns, apoi formularul e curat', async (e) => {
    const answer = held();
    await openFirst(e, { [`${e.path}/{id}`]: () => answer.gate });
    press(t('common.save'));
    await expectLockedUntil(answer.open);
    await expectClean();
  });

  it.each(editors)('$form: o reîncărcare eșuată se vede și nu ia ce s-a scris', async (e) => {
    const { client } = await openFirst(e);
    changeReads({ [e.path]: unreachable });
    await reload(client);
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(field(e.label)).toHaveValue('77');
    expect(unsavedChanges.any()).toBe(true);
  });

  it.each(editors.flatMap((e) => (e.start === undefined ? [] : [{ ...e, start: e.start }])))(
    '$form: rândul nou pornește curat, „Renunță” nu întreabă',
    async (e) => {
      await show(e.section);
      fireEvent.click(await screen.findByRole('button', { name: e.start }));
      await screen.findByLabelText(e.label);
      await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
      expect(unsavedChanges.any()).toBe(false);
      type(field(e.label), '77');
      await expectDirty();
      press(e.start === t('cfg.bank.newProfile') ? t('order.cancel') : t('common.cancel'));
      await expectClean();
      noQuestion();
      expect(screen.queryByLabelText(e.label)).toBeNull();
    },
  );

  it('diurna și deducerea se citesc cu punct sau cu virgulă; ce nu se poate citi se refuză, nu pleacă drept 100% ori fără plafon', async () => {
    const perDiem = { ...expense(1, 'CAZARE'), isPerDiem: true, dailyAmount: '57.50', nonTaxableDailyLimit: '20.00' };
    showScreen(<TreasurySettingsTab user={user} />, { reads: { ...reads, '/api/finance/expense-types': [perDiem, expense(2, 'TRANSPORT')] } });
    await screen.findByText('APORT');
    tab(t('settings.expenses'));
    await screen.findByText('CAZARE');
    const save = () => press(t('common.save'));

    rowButton('CAZARE', t('settings.edit'));
    const daily = await screen.findByLabelText(t('settings.daily'));
    expect(daily).toHaveValue('57,50');
    type(daily, '1.5');
    type(screen.getByLabelText(t('settings.nonTaxable')), 'abc');
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ dailyAmount: '1.5', nonTaxableDailyLimit: '„abc”' });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));

    rowButton('TRANSPORT', t('settings.edit'));
    type(await screen.findByLabelText(t('settings.vatDeduction')), 'x');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ vatDeductionPercent: '„x”' });
  });

  it('versiunea nouă a unei cheltuieli întreabă de editorul deschis', async () => {
    await openFirst(editors[1] as (typeof editors)[number]);
    rowButton('CAZARE', t('settings.newVersion'));
    await answerLeave(false);
    expect(field(name)).toHaveValue('77');
    rowButton('CAZARE', t('settings.newVersion'));
    await answerLeave(true);
    await waitFor(() => expect(field(name)).toHaveValue('Cheltuială CAZARE'));
    expect(field(code)).toBeEnabled();
    await expectClean();
  });

  it('profilul nou întreabă de profilul deschis', async () => {
    await openFirst(editors[3] as (typeof editors)[number]);
    press(t('cfg.bank.newProfile'));
    await answerLeave(false);
    expect(field(t('cfg.bank.name'))).toHaveValue('77');
    press(t('cfg.bank.newProfile'));
    await answerLeave(true);
    await waitFor(() => expect(field(t('cfg.bank.name'))).toHaveValue(''));
  });

  it('procesatorul nou se încheie la salvare', async () => {
    await show(t('cfg.bank.acquirers'));
    type(await screen.findByLabelText(t('cfg.bank.code')), 'PAYU');
    await expectSaveCycle(() => press(t('common.save')));
    expect(field(t('cfg.bank.code'))).toHaveValue('');
  });

  it('erorile citirilor de lângă liste se văd', async () => {
    const { client } = await show(t('settings.operations'));
    changeReads({ '/api/finance/cash-flow/categories': unreachable, '/api/finance/bank-accounts': unreachable });
    await reload(client);
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    changeReads({ '/api/finance/bank-accounts': [] });
    tab(t('cfg.bank.profiles'));
    await screen.findByText('CSV1');
    changeReads({ '/api/finance/bank-accounts': unreachable });
    await reload(client);
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });

  describe('setările băncii', () => {
    const tolerance = () => screen.getByLabelText(t('settings.bank.tolerance'));
    const open = async () => {
      const view = await show(t('settings.bank'));
      await waitFor(() => expect(tolerance()).toHaveValue('3,00'));
      await expectClean();
      return view;
    };

    it('altă secțiune întreabă, salvarea încheie și păstrează valorile salvate', async () => {
      await open();
      type(tolerance(), '4,5');
      await expectDirty();
      tab(t('settings.operations'));
      await answerLeave(false);
      expect(tolerance()).toHaveValue('4,5');
      changeReads({ '/api/finance/settings': unreachable });
      await expectSaveCycle(() => press(t('common.save')));
      // Recitirea de după salvare a eșuat: eroarea se vede, iar formularul arată ce s-a salvat.
      expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
      expect(tolerance()).toHaveValue('4,5');
      expect(unsavedChanges.any()).toBe(false);
    });

    it('setarea schimbată de altcineva nu e readusă la valoarea veche de salvarea alteia', async () => {
      const { client } = await open();
      type(tolerance(), '4,5');
      await expectDirty();
      changeReads({ '/api/finance/settings': { ...settings, cardSettlementDays: 7 } });
      await reload(client);
      await waitFor(() => expect(field(t('settings.bank.settlementDays'))).toHaveValue(7));
      expect(tolerance()).toHaveValue('4,5');
      press(t('common.save'));
      await waitFor(() => expect(writes).toHaveLength(1));
      expect(writes[0]?.body).toMatchObject({ cardFeeTolerancePercent: '4.5', cardSettlementDays: 7 });
    });

    it('toleranța schimbată și de un coleg oprește salvarea; după o recitire eșuată se vede ce e pe server', async () => {
      const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
      const { client } = await open();
      type(tolerance(), '4,5');
      changeReads({ '/api/finance/settings': { ...settings, cardFeeTolerancePercent: '6.00' } });
      await rereadAll(client);
      press(t('common.save'));
      expect(notify).toHaveBeenLastCalledWith(t('app.changedByOther'), 'error');
      expect(writes).toHaveLength(0);
      type(tolerance(), '6,00');
      await expectClean();
      type(tolerance(), '4,5');
      changeReads({ '/api/finance/settings': unreachable });
      press(t('common.save'));
      await expectClean();
      changeReads({ '/api/finance/settings': { ...settings, cardFeeTolerancePercent: '6.00' } });
      await rereadAll(client);
      await waitFor(() => expect(tolerance()).toHaveValue('6,00'));
      notify.mockRestore();
    });

    it('setările recitite nu șterg ce s-a scris; fără modificări intră în formular', async () => {
      const { client } = await open();
      changeReads({ '/api/finance/settings': { ...settings, cardFeeTolerancePercent: '5.00' } });
      await reload(client);
      await waitFor(() => expect(tolerance()).toHaveValue('5,00'));
      expect(unsavedChanges.any()).toBe(false);
      type(tolerance(), '4,5');
      await expectDirty();
      changeReads({ '/api/finance/settings': { ...settings, cardFeeTolerancePercent: '6.00' } });
      await reload(client);
      await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
      expect(tolerance()).toHaveValue('4,5');
      expect(unsavedChanges.any()).toBe(true);
    });
  });
});
