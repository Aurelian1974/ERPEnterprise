import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { ProfitTaxPage, SaftPage, TaxCalendarPage, VatReturnPage } from './DeclarationsPages';
import { DefinedReportsPage, FinancialStatementsPage, GroupBalancePage } from './ReportsPages';
import { YearClosePage } from './YearClosePage';

// Declarațiile, rapoartele și închiderea anului nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../inventory/LotPickers', () => ({
  PartnerPicker: ({ onChange }: { onChange: (p: { id: number; name: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 7, name: 'Asociat' })}>
      alege asociatul
    </button>
  ),
}));
vi.mock('./OpeningBalancesSection', () => ({ OpeningBalancesSection: () => null }));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const calls = () => writes.map((w) => w.call);
/** Răgazul în care o cerere sau o reîncărcare netrebuită ar fi plecat. */
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const unreachable = () => {
  throw new Error('Fără rețea');
};

/** „Rămân” nu trimite nimic, „Renunț” continuă acțiunea. */
async function expectAsks(button: string, call: string) {
  const before = writes.length;
  press(button);
  await answerLeave(false);
  await settle();
  expect(writes).toHaveLength(before);
  expect(unsavedChanges.any()).toBe(true);
  press(button);
  await answerLeave(true);
  await waitFor(() => expect(calls().slice(before)).toEqual([call]));
}

const taxReturn = (id: number, over: object = {}) => ({
  id,
  formCode: 'D300',
  formName: 'Decont',
  periodFrom: '2026-11-01',
  periodTo: '2026-11-30',
  status: 3,
  kind: 1,
  needsReview: false,
  amountDue: '10.00',
  amountRefundable: '0.00',
  refundRequested: false,
  files: [],
  obligations: [],
  invoiceSeries: [],
  comparison: [],
  lines: [],
  rowVersion: 'A',
  ...over,
});
const byId =
  (over: object = {}) =>
  (init: { params: { path: { id: number } } }) =>
    taxReturn(init.params.path.id, over);
const taxPermissions = ['Fin.Tax.Prepare', 'Fin.Tax.Generate', 'Fin.Tax.Submit'];
const submitCall = 'POST /api/finance/tax-returns/{id}/submit';

describe('calendarul declarațiilor', () => {
  const item = (formCode: string, returnId: number) => ({
    formCode,
    formName: `Nume ${formCode}`,
    periodFrom: '2026-11-01',
    periodTo: '2026-11-30',
    dueDate: '2026-12-28',
    status: 3,
    needsReview: false,
    amountDue: null,
    returnId,
  });
  const open = async () => {
    const view = showScreen(<TaxCalendarPage />, {
      reads: { '/api/finance/tax-calendar': [item('D300', 1), item('D390', 2)], '/api/finance/tax-returns/{id}': byId() },
      permissions: taxPermissions,
    });
    await screen.findByLabelText(t('tax.registrationNumber'));
    await expectClean();
    type(screen.getByLabelText(t('tax.registrationNumber')), 'INT-1');
    await expectDirty();
    return view;
  };

  it('numărul de înregistrare se încheie numai cu depunerea reușită, fără întrebare despre el însuși', async () => {
    await open();
    await expectSaveCycle(() => press(t('tax.submit')));
    noQuestion();
    expect(calls()).toEqual([submitCall, submitCall]);
    expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue('');
  });

  it('alt termen și altă lună întreabă', async () => {
    await open();
    fireEvent.click(screen.getByText('Nume D390'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue('INT-1');
    type(screen.getByLabelText(t('tax.month')), '2026-01');
    await answerLeave(false);
    expect(screen.getByLabelText(t('tax.month'))).not.toHaveValue('2026-01');
    expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue('INT-1');
    fireEvent.click(screen.getByText('Nume D390'));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue(''));
    expect(screen.getByText('Nume D390').closest('tr')).toHaveClass('picked');
    type(screen.getByLabelText(t('tax.month')), '2026-01');
    await waitFor(() => expect(screen.getByLabelText(t('tax.month'))).toHaveValue('2026-01'));
    noQuestion();
  });

  it('o reîncărcare eșuată a declarației se vede și păstrează numărul', async () => {
    const { client } = await open();
    changeReads({ '/api/finance/tax-returns/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue('INT-1');
  });
});

describe('decontul de TVA', () => {
  const manual = (rowCode: string) => ({
    rowCode,
    columnCode: 'VAT',
    label: `Rând ${rowCode}`,
    isManual: true,
    manualValue: null,
    manualReason: null,
    originalValue: null,
    calculatedValue: '0.00',
  });
  const difference = (rowCode: string) => ({
    rowCode,
    columnCode: 'VAT',
    isOverThreshold: true,
    explanation: null,
    declared: '1.00',
    precompleted: '2.00',
    difference: '1.00',
  });
  const rows = { lines: [manual('R30'), manual('R31')], comparison: [difference('L-1'), difference('L-2')] };
  const settings = { prorataPercent: '80.00', taxPaymentAccountId: null, budgetIban: null };
  const reads = (over: object = {}) => ({
    '/api/finance/tax-returns': 1,
    '/api/finance/tax-returns/{id}': byId({ ...rows, ...over }),
    '/api/finance/vat-settings': settings,
    '/api/finance/treasury-accounts': { accounts: [] },
  });
  const open = async (over: object = {}) => {
    const view = showScreen(<VatReturnPage />, { reads: reads(over), permissions: taxPermissions });
    await screen.findByLabelText(t('tax.prorata'));
    await waitFor(() => expect(screen.getAllByLabelText(t('tax.manualValue'))).toHaveLength(2));
    await expectClean();
    return view;
  };
  const field = (label: Parameters<typeof t>[0], i = 0) => screen.getAllByLabelText(t(label))[i] as HTMLElement;
  const saveRow = (i: number) =>
    void fireEvent.click(within(field('tax.manualValue', i).closest('tr') as HTMLElement).getByRole('button', { name: t('common.save') }));
  const explain = (i: number) => void fireEvent.click(screen.getAllByRole('button', { name: t('tax.explain') })[i] as HTMLElement);

  it('valoarea manuală se încheie numai cu salvarea ei reușită', async () => {
    await open();
    type(field('tax.manualValue'), '12');
    await expectSaveCycle(() => saveRow(0));
    type(field('tax.manualReason'), 'Regularizare');
    await expectDirty();
  });

  it('valoarea manuală neatinsă urmează reîncărcarea; cea scrisă, schimbată și de altcineva, păstrează versiunea veche', async () => {
    const { client } = await open();
    const changed = (value: string) => ({ lines: [{ ...manual('R30'), manualValue: value, manualReason: 'Coleg' }, manual('R31')], rowVersion: `V${value}` });
    changeReads({ '/api/finance/tax-returns/{id}': byId({ ...rows, ...changed('50') }) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(field('tax.manualValue')).toHaveValue('50'));
    expect(unsavedChanges.any()).toBe(false);
    type(field('tax.manualReason'), 'Regularizare');
    // Recitirea de după salvare aduce versiunea întoarsă de ea.
    changeReads({
      '/api/finance/tax-returns/{id}': byId({
        ...rows,
        lines: [{ ...manual('R30'), manualValue: '50.00', manualReason: 'Regularizare' }, manual('R31')],
        rowVersion: 'V51',
      }),
    });
    saveRow(0);
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ value: '50', reason: 'Regularizare', rowVersion: 'V50' });
    await expectClean();
    await waitFor(() => expect(field('tax.manualValue')).toHaveValue('50,00'));
    type(field('tax.manualValue'), '12');
    changeReads({ '/api/finance/tax-returns/{id}': byId({ ...rows, ...changed('60') }) });
    await act(() => client.invalidateQueries());
    await settle();
    expect(field('tax.manualValue')).toHaveValue('12');
    saveRow(0);
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ value: '12', rowVersion: 'V51' });
  });

  it('setările de TVA: după o recitire eșuată, salvarea următoare nu readuce valorile vechi', async () => {
    const { client } = await open();
    const card = within(screen.getByRole('region', { name: t('tax.vatSettings') }));
    const save = () => void fireEvent.click(card.getByRole('button', { name: t('common.save') }));
    type(field('tax.prorata'), '90');
    changeReads({ '/api/finance/vat-settings': unreachable });
    save();
    await expectClean();
    expect((await screen.findAllByText(/Fără rețea/)).length).toBeGreaterThan(0);
    expect(field('tax.prorata')).toHaveValue('90');
    type(field('tax.caen'), '4711');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ prorataPercent: '90', caen: '4711' });
    await expectClean();
    // Ce a schimbat altcineva intră în câmpurile neatinse și pleacă odată cu salvarea.
    type(field('tax.caen'), '4719');
    changeReads({ '/api/finance/vat-settings': { ...settings, prorataPercent: '70.00', caen: '4711' } });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(field('tax.prorata')).toHaveValue('70,00'));
    save();
    await waitFor(() => expect(writes).toHaveLength(3));
    expect(writes[2]?.body).toMatchObject({ prorataPercent: '70.00', caen: '4719' });
  });

  it('setările de TVA: codul schimbat și de un coleg oprește salvarea; după o recitire eșuată se vede ce e pe server', async () => {
    const { client } = await open();
    const card = within(screen.getByRole('region', { name: t('tax.vatSettings') }));
    const save = () => void fireEvent.click(card.getByRole('button', { name: t('common.save') }));
    const path = '/api/finance/vat-settings';
    type(field('tax.caen'), '4719');
    changeReads({ [path]: { ...settings, caen: '4711' } });
    await rereadAll(client);
    save();
    expect(await card.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(field('tax.caen'), '4711');
    await expectClean();
    type(field('tax.caen'), '4719');
    changeReads({ [path]: unreachable });
    save();
    await expectClean();
    changeReads({ [path]: { ...settings, caen: '4711' } });
    await rereadAll(client);
    await waitFor(() => expect(field('tax.caen')).toHaveValue('4711'));
  });

  it('documentele în așteptare rămân pe ecran lângă eroarea reîncărcării', async () => {
    const { client } = await open();
    changeReads({ '/api/finance/tax-waiting-documents': [{ queueId: 1, sourceDocumentNumber: 'FF-77', eventType: 'X', accountingDate: '2026-11-05' }] });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/FF-77/)).toBeInTheDocument();
    changeReads({ '/api/finance/tax-waiting-documents': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByText(/FF-77/)).toBeInTheDocument();
  });

  it('luna se schimbă pe loc când nu e nimic nesalvat, ca scrierea cifră cu cifră să nu se strice', async () => {
    await open();
    type(screen.getByLabelText(t('tax.month')), '2026-01');
    // Fără așteptare: după un `await`, React ar repune întâi luna veche în câmp.
    expect(screen.getByLabelText(t('tax.month'))).toHaveValue('2026-01');
  });

  it('salvarea unui rând manual nu le încheie pe celelalte', async () => {
    await open();
    type(field('tax.manualValue'), '12');
    type(field('tax.manualValue', 1), '13');
    saveRow(0);
    await waitFor(() => expect(writes).toHaveLength(1));
    await settle();
    expect(unsavedChanges.any()).toBe(true);
    expect(field('tax.manualValue', 1)).toHaveValue('13');
  });

  it('explicațiile se încheie una câte una', async () => {
    await open();
    type(field('tax.explanation'), 'Factură întârziată');
    await expectSaveCycle(() => explain(0));
    type(field('tax.explanation'), 'Factură stornată');
    type(field('tax.explanation', 1), 'Curs diferit');
    explain(0);
    await waitFor(() => expect(writes).toHaveLength(3));
    await settle();
    expect(unsavedChanges.any()).toBe(true);
    explain(1);
    await expectClean();
  });

  it('setările de TVA se încheie numai cu salvarea reușită', async () => {
    await open();
    type(field('tax.budgetIban'), 'RO49AAAA');
    await expectSaveCycle(
      () => void fireEvent.click(within(screen.getByRole('region', { name: t('tax.vatSettings') })).getByRole('button', { name: t('common.save') })),
    );
  });

  it('altă lună întreabă de rândurile scrise', async () => {
    await open();
    type(field('tax.manualValue'), '12');
    await expectDirty();
    type(field('tax.month'), '2026-01');
    await answerLeave(false);
    expect(field('tax.month')).not.toHaveValue('2026-01');
    expect(field('tax.manualValue')).toHaveValue('12');
  });

  it('altă lună întreabă de numărul scris în panou', async () => {
    await open();
    type(field('tax.registrationNumber'), 'INT-1');
    await expectDirty();
    type(field('tax.month'), '2026-01');
    await answerLeave(false);
    expect(field('tax.month')).not.toHaveValue('2026-01');
    expect(field('tax.registrationNumber')).toHaveValue('INT-1');
  });

  it('altă lună nu întreabă de setările care rămân pe ecran', async () => {
    await open();
    type(field('tax.budgetIban'), 'RO49AAAA');
    await expectDirty();
    type(field('tax.month'), '2026-01');
    await waitFor(() => expect(field('tax.month')).toHaveValue('2026-01'));
    noQuestion();
    expect(field('tax.budgetIban')).toHaveValue('RO49AAAA');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('verificarea întreabă de rândurile nesalvate', async () => {
    await open({ status: 1 });
    type(field('tax.manualValue'), '12');
    await expectDirty();
    await expectAsks(t('tax.verify'), 'POST /api/finance/tax-returns/{id}/verify');
    expect(field('tax.manualValue')).toHaveValue('');
    await expectClean();
  });

  it('generarea întreabă de explicațiile nesalvate', async () => {
    await open();
    type(field('tax.explanation'), 'Curs diferit');
    await expectDirty();
    await expectAsks(t('tax.generate'), 'POST /api/finance/tax-returns/{id}/generate');
    expect(field('tax.explanation')).toHaveValue('');
    await expectClean();
  });

  it('recalcularea întreabă de rândurile nesalvate', async () => {
    await open();
    type(field('tax.manualValue'), '12');
    await expectDirty();
    await expectAsks(t('tax.recalculate'), 'POST /api/finance/tax-returns');
    await expectClean();
  });

  it('depunerea întreabă de rândurile nesalvate, nu de numărul ei', async () => {
    await open();
    type(field('tax.registrationNumber'), 'INT-1');
    await expectSaveCycle(() => press(t('tax.submit')));
    noQuestion();
    writes.length = 0;
    type(field('tax.registrationNumber'), 'INT-2');
    type(field('tax.manualValue'), '12');
    await expectDirty();
    await expectAsks(t('tax.submit'), submitCall);
    await expectClean();
  });

  it('reîncărcările eșuate se văd și păstrează ce s-a scris', async () => {
    const { client } = await open();
    type(field('tax.manualValue'), '12');
    type(field('tax.explanation'), 'Curs diferit');
    type(field('tax.budgetIban'), 'RO49AAAA');
    changeReads({
      '/api/finance/tax-returns': unreachable,
      '/api/finance/tax-returns/{id}': unreachable,
      '/api/finance/vat-settings': unreachable,
      '/api/finance/treasury-accounts': unreachable,
    });
    await act(() => client.invalidateQueries());
    // Căutarea declarației, panoul ei, setările și conturile de trezorerie.
    await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(4));
    expect(field('tax.manualValue')).toHaveValue('12');
    expect(field('tax.explanation')).toHaveValue('Curs diferit');
    expect(field('tax.budgetIban')).toHaveValue('RO49AAAA');
  });
});

describe('prima citire eșuată', () => {
  it('a documentelor în așteptare se vede', async () => {
    showScreen(<VatReturnPage />, { reads: { '/api/finance/tax-waiting-documents': unreachable }, permissions: taxPermissions });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });

  it('a planurilor grupului se vede, nu apare ca lipsă a lor', async () => {
    showScreen(<GroupBalancePage />, { reads: { '/api/finance/charts': unreachable } });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.queryByText(t('group.noCharts'))).toBeNull();
  });

  it('a balanței de grup și a diferențelor se vede', async () => {
    showScreen(<GroupBalancePage />, {
      reads: {
        '/api/finance/charts': [{ id: 3, kind: 2, code: 'IFRS', name: 'IFRS' }],
        '/api/finance/group-balance/{runId}': () => {
          throw new Error('Balanță necitită');
        },
        '/api/finance/intercompany-differences': () => {
          throw new Error('Diferențe necitite');
        },
      },
      writes: { '/api/finance/group-balance': 5 },
    });
    await screen.findByRole('option', { name: /IFRS/ });
    press(t('group.preview'));
    expect(await screen.findByText(/Balanță necitită/)).toBeInTheDocument();
    expect(await screen.findByText(/Diferențe necitite/)).toBeInTheDocument();
  });

  it('a setărilor de TVA se vede', async () => {
    showScreen(<VatReturnPage />, {
      reads: { '/api/finance/tax-returns': null, '/api/finance/vat-settings': unreachable, '/api/finance/treasury-accounts': { accounts: [] } },
    });
    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });

  it('a unui raport definit se vede', async () => {
    showScreen(<DefinedReportsPage />, {
      reads: {
        '/api/finance/report-definitions': [{ id: 1, code: 'R1', name: 'Raport 1', kind: 2, rows: 1 }],
        '/api/finance/report-definitions/{id}': unreachable,
      },
    });
    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });
});

describe('SAF-T', () => {
  it('altă lună întreabă de numărul de înregistrare', async () => {
    showScreen(<SaftPage />, {
      reads: { '/api/finance/tax-returns': 1, '/api/finance/tax-returns/{id}': byId({ formCode: 'D406' }) },
      permissions: taxPermissions,
    });
    type(await screen.findByLabelText(t('tax.registrationNumber')), 'INT-1');
    await expectDirty();
    type(screen.getByLabelText(t('tax.month')), '2026-01');
    await answerLeave(false);
    expect(screen.getByLabelText(t('tax.month'))).not.toHaveValue('2026-01');
    expect(screen.getByLabelText(t('tax.registrationNumber'))).toHaveValue('INT-1');
    type(screen.getByLabelText(t('tax.month')), '2026-01');
    await answerLeave(true);
    await waitFor(() => expect(screen.getByLabelText(t('tax.month'))).toHaveValue('2026-01'));
  });

  it('căutarea eșuată a declarației se vede', async () => {
    showScreen(<SaftPage />, { reads: { '/api/finance/tax-returns': unreachable }, permissions: taxPermissions });
    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });
});

describe('impozitul pe profit', () => {
  const row = (rowCode: string, amount: string) => ({ rowCode, label: `Rând ${rowCode}`, isManual: true, amount, reason: null });
  const manualRow = '/api/finance/profit-tax/{year}/{quarter}/manual-row';
  const open = async (writeAnswers: Record<string, unknown> = {}) => {
    const view = showScreen(<ProfitTaxPage />, {
      writes: writeAnswers,
      reads: {
        '/api/finance/profit-tax/{year}/{quarter}': { lines: [row('LOSS', '10.00'), row('OTHER', '20.00')], taxDue: '1.00', taxRate: '16', entryNumber: null },
        '/api/finance/profit-tax/settings': { regimes: [], rules: [] },
      },
      permissions: ['Fin.ProfitTax.Manage'],
    });
    await screen.findByText('Rând LOSS');
    return view;
  };
  const editRow = async () => {
    fireEvent.click(screen.getAllByRole('button', { name: t('tax.edit') })[0] as HTMLElement);
    const amount = await screen.findByLabelText(t('tax.amount'));
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    type(amount, '15');
    type(screen.getByLabelText(t('period.reason')), 'Pierdere recuperată');
    await expectDirty();
  };
  const sheet = () => within(screen.getByRole('region', { name: t('menu.profitTax') }));

  it('rândul manual pornește curat și se încheie numai cu salvarea reușită', async () => {
    await open();
    await editRow();
    await expectSaveCycle(() => void fireEvent.click(sheet().getByRole('button', { name: t('tax.save') })));
    expect(screen.queryByLabelText(t('tax.amount'))).toBeNull();
  });

  it('rândul: ecranul e blocat până la răspuns, apoi rândul se închide', async () => {
    const answer = held();
    await open({ [manualRow]: () => answer.gate });
    await editRow();
    fireEvent.click(sheet().getByRole('button', { name: t('tax.save') }));
    await expectLockedUntil(answer.open);
    expect(screen.queryByLabelText(t('tax.amount'))).toBeNull();
  });

  it('alt rând, alt trimestru și alt an întreabă', async () => {
    await open();
    await editRow();
    const kept = async () => {
      await answerLeave(false);
      expect(screen.getByLabelText(t('tax.amount'))).toHaveValue('15');
    };
    press(t('tax.edit'));
    await kept();
    press(t('tax.annual'));
    await kept();
    type(screen.getByLabelText(t('tax.year')), '2020');
    await kept();
    expect(screen.getByLabelText(t('tax.year'))).not.toHaveValue(2020);

    press(t('tax.edit'));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByLabelText(t('tax.amount'))).toHaveValue('20,00'));
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    // La altă perioadă rândul deschis se închide: altfel s-ar salva pe ea.
    press(t('tax.annual'));
    await waitFor(() => expect(screen.queryByLabelText(t('tax.amount'))).toBeNull());
    noQuestion();
  });

  it('recalcularea și contarea întreabă de rândul nesalvat', async () => {
    await open();
    await editRow();
    await expectAsks(t('tax.recalculate'), 'POST /api/finance/profit-tax/{year}/{quarter}/calculate');
    await expectClean();
    await settle();
    await editRow();
    await expectAsks(t('tax.post'), 'POST /api/finance/profit-tax/{year}/{quarter}/post');
    await expectClean();
  });

  it('regimul se încheie numai cu salvarea reușită și rămâne pe ecran la alt trimestru', async () => {
    await open();
    await expectClean();
    type(screen.getByLabelText(t('tax.regimeNote')), 'Opțiune');
    await expectDirty();
    press(t('tax.annual'));
    await settle();
    noQuestion();
    expect(screen.getByLabelText(t('tax.regimeNote'))).toHaveValue('Opțiune');
    const card = within(screen.getByRole('region', { name: t('tax.regimeTitle') }));
    await expectSaveCycle(() => void fireEvent.click(card.getByRole('button', { name: t('tax.save') })));
  });
});

describe('situațiile financiare', () => {
  const statement = (over: object = {}) => ({
    id: 1,
    status: 2,
    variant: 'BS',
    entityCategory: 1,
    categoryConfirmed: true,
    isBalanced: true,
    failedChecks: 0,
    checks: [],
    lines: [{ formCode: 'F10', rowCode: 'F10.01', label: 'Imobilizări', isTotal: false, priorYear: null, currentYear: null }],
    manualValues: [{ elementCode: 'F30_0001', amount: '1.00', reason: 'x' }],
    rowVersion: 'A',
    ...over,
  });
  const open = async (over: object = {}) => {
    const view = showScreen(<FinancialStatementsPage />, {
      reads: { '/api/finance/financial-statements/{year}': statement(over) },
      permissions: ['Fin.Report.Statements', 'Fin.Report.StatementsSubmit'],
    });
    await screen.findByLabelText(t('stmt.categoryLabel'));
    await expectClean();
    return view;
  };
  const writeManual = async () => {
    press(t('stmt.form.F30'));
    type(screen.getByLabelText(t('stmt.element')), 'F30_0171');
    type(screen.getByLabelText(t('stmt.amount')), '5');
    type(screen.getByLabelText(t('stmt.reason')), 'Din evidență');
    await expectDirty();
  };

  it('categoria se încheie numai cu confirmarea reușită', async () => {
    await open();
    type(screen.getByLabelText(t('stmt.categoryLabel')), '2');
    await expectSaveCycle(() => press(t('stmt.confirmCategory')));
    noQuestion();
  });

  it('datele F30 rămân scrise după o salvare eșuată și se golesc după cea reușită', async () => {
    await open();
    await writeManual();
    let attempt = 0;
    await expectSaveCycle(() => {
      if (attempt++ > 0) expect(screen.getByLabelText(t('stmt.element'))).toHaveValue('F30_0171');
      press(t('stmt.addManual'));
    });
    expect(screen.getByLabelText(t('stmt.element'))).toHaveValue('');
  });

  it('scoaterea unui element F30 nu încheie rândul scris', async () => {
    await open();
    await writeManual();
    press(t('stmt.remove'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await settle();
    expect(unsavedChanges.any()).toBe(true);
    expect(screen.getByLabelText(t('stmt.element'))).toHaveValue('F30_0171');
  });

  it('alt formular al situației păstrează datele F30 scrise', async () => {
    await open();
    await writeManual();
    press(t('stmt.form.F10'));
    noQuestion();
    expect(unsavedChanges.any()).toBe(true);
    expect(screen.getByLabelText(t('stmt.element'))).not.toBeVisible();
    press(t('stmt.form.F30'));
    expect(screen.getByLabelText(t('stmt.element'))).toHaveValue('F30_0171');
    expect(screen.getByLabelText(t('stmt.element'))).toBeVisible();
  });

  it('alt an și alt tip întreabă, inclusiv de numărul de înregistrare', async () => {
    await open({ status: 3 });
    type(screen.getByLabelText(t('stmt.registrationNumber')), 'INT-1');
    await expectDirty();
    type(screen.getByLabelText(t('stmt.year')), '2020');
    await answerLeave(false);
    expect(screen.getByLabelText(t('stmt.year'))).not.toHaveValue(2020);
    press(t('stmt.semiannual'));
    await answerLeave(false);
    expect(screen.getByRole('button', { name: t('stmt.annual') })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByLabelText(t('stmt.registrationNumber'))).toHaveValue('INT-1');
    press(t('stmt.semiannual'));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByRole('button', { name: t('stmt.semiannual') })).toHaveAttribute('aria-pressed', 'true'));
    expect(await screen.findByLabelText(t('stmt.registrationNumber'))).toHaveValue('');
    await expectClean();
  });

  it('calculul și generarea întreabă de datele nesalvate', async () => {
    await open();
    await writeManual();
    await expectAsks(t('stmt.recalculate'), 'POST /api/finance/financial-statements/{year}/calculate');
    expect(screen.getByLabelText(t('stmt.element'))).toHaveValue('');
    await expectClean();
    await settle();
    type(screen.getByLabelText(t('stmt.categoryLabel')), '2');
    await expectDirty();
    await expectAsks(t('stmt.generate'), 'POST /api/finance/financial-statements/{year}/generate');
    expect(screen.getByLabelText(t('stmt.categoryLabel'))).toHaveValue('1');
    await expectClean();
  });

  it('depunerea întreabă de datele nesalvate, nu de numărul ei', async () => {
    await open({ status: 3 });
    type(screen.getByLabelText(t('stmt.registrationNumber')), 'INT-1');
    await expectSaveCycle(() => press(t('stmt.submit')));
    noQuestion();
    expect(screen.getByLabelText(t('stmt.registrationNumber'))).toHaveValue('');
    type(screen.getByLabelText(t('stmt.registrationNumber')), 'INT-2');
    await writeManual();
    await expectAsks(t('stmt.submit'), 'POST /api/finance/financial-statements/{year}/submit');
    await expectClean();
  });
});

describe('rapoartele definite', () => {
  const item = (id: number) => ({ id, code: `R${String(id)}`, name: `Raport ${String(id)}`, kind: 2, rows: 1 });
  const reads = {
    '/api/finance/report-definitions': [item(1), item(2)],
    '/api/finance/report-definitions/{id}': (init: { params: { path: { id: number } } }) => ({
      ...item(init.params.path.id),
      rows: [{ rowCode: '1', label: 'Venituri', formula: 'SF(7)', isTotal: false, indent: 0 }],
      columns: [],
      chartId: null,
      rowVersion: 'A',
    }),
    '/api/finance/report-definitions/{id}/run': { columns: [], rows: [] },
  };
  const open = async (created: unknown = 2) => {
    const view = showScreen(<DefinedReportsPage />, {
      reads,
      permissions: ['Fin.Report.Define'],
      writes: { '/api/finance/report-definitions': created, '/api/finance/report-definitions/{id}': 1 },
    });
    await screen.findByRole('button', { name: t('rep.edit') });
    return view;
  };
  const edit = async () => {
    press(t('rep.edit'));
    await screen.findByLabelText(t('rep.name'));
    await expectClean();
    type(screen.getByLabelText(t('rep.formula')), 'SF(70)');
    await expectDirty();
  };

  it('raportul modificat se încheie numai cu salvarea reușită', async () => {
    await open();
    await edit();
    await expectSaveCycle(() => press(t('rep.save')));
    expect(await screen.findByRole('button', { name: t('rep.edit') })).toBeInTheDocument();
  });

  it('raportul nou deschide fișa lui după salvare', async () => {
    await open();
    press(t('rep.new'));
    type(await screen.findByLabelText(t('rep.code')), 'NOU');
    type(screen.getByLabelText(t('rep.name')), 'Raport nou');
    await expectSaveCycle(() => press(t('rep.save')));
    noQuestion();
    expect(await screen.findByRole('region', { name: 'Raport 2' })).toBeInTheDocument();
  });

  it('raportul nou: ecranul e blocat până la răspuns, apoi se deschide raportul salvat', async () => {
    const answer = held();
    await open(async () => {
      await answer.gate;
      return 2;
    });
    press(t('rep.new'));
    type(await screen.findByLabelText(t('rep.code')), 'NOU');
    type(screen.getByLabelText(t('rep.name')), 'Raport nou');
    press(t('rep.save'));
    await expectLockedUntil(answer.open);
    expect(await screen.findByRole('region', { name: 'Raport 2' })).toBeInTheDocument();
  });

  it('alt raport și „nou” întreabă', async () => {
    await open();
    await edit();
    fireEvent.click(screen.getByText('Raport 2'));
    await answerLeave(false);
    press(t('rep.new'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('rep.formula'))).toHaveValue('SF(70)');
    fireEvent.click(screen.getByText('Raport 2'));
    await answerLeave(true);
    expect(await screen.findByRole('region', { name: 'Raport 2' })).toBeInTheDocument();
    await expectClean();
  });

  it('o reîncărcare eșuată se vede și păstrează raportul început', async () => {
    const { client } = await open();
    changeReads({ '/api/finance/report-definitions/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    changeReads(reads);
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
    await edit();
    changeReads({ '/api/finance/report-definitions/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.getByLabelText(t('rep.formula'))).toHaveValue('SF(70)');
  });
});

describe('închiderea anului', () => {
  const year = (y: number, status: number) => ({ id: y, year: y, status, periods: [] });
  const reads = (status: number) => ({
    '/api/finance/periods': [year(2026, status), year(2025, status)],
    '/api/finance/fiscal-years/{year}/close': {
      status,
      grossProfit: '1000.00',
      shareCapital: '200.00',
      existingReserve: '0.00',
      proposedReserve: '40.00',
      openMonths: 0,
      nextYearExists: true,
    },
    '/api/finance/fiscal-years/{year}/close-steps': {},
    '/api/finance/journals': [
      { id: 5, code: 'DV', name: 'Diverse' },
      { id: 6, code: 'SAL', name: 'Salarii' },
    ],
    '/api/finance/gl-accounts': [{ id: 11, code: '457', name: 'Dividende', isPostable: true, isActive: true }],
  });
  const open = (status: number) => showScreen(<YearClosePage />, { reads: reads(status), permissions: ['Fin.FiscalYear.Close', 'Fin.FiscalYear.Lock'] });
  const amount = () => screen.findByLabelText(t('year.reserveAmount'));

  it('suma rezervei intră numai dacă diferă de cea propusă și se încheie cu contarea', async () => {
    open(1);
    type(await amount(), '30');
    await expectDirty();
    type(await amount(), '40.00');
    await expectClean();
    type(await amount(), '30');
    await expectSaveCycle(() => press(t('year.postReserve')));
    expect(writes.at(-1)?.body).toMatchObject({ amount: '30' });
    expect(await amount()).toHaveValue('40,00');
  });

  it('alt an și închiderea întreabă de suma scrisă', async () => {
    open(1);
    // „1.500”, scriere ambiguă (R239), nu oprește acțiunea: după „Renunț” nu mai pleacă nicăieri.
    type(await amount(), '1.500');
    await expectDirty();
    fireEvent.click(screen.getByText('2025'));
    await answerLeave(false);
    expect(await amount()).toHaveValue('1.500');
    await expectAsks(t('year.close'), 'POST /api/finance/fiscal-years/{year}/close');
    expect(await amount()).toHaveValue('40,00');
    await expectClean();
    fireEvent.click(screen.getByText('2025'));
    expect(await screen.findByRole('region', { name: '2025' })).toBeInTheDocument();
  });

  it('o reîncărcare eșuată a anului se vede și păstrează suma', async () => {
    const { client } = open(1);
    type(await amount(), '30');
    changeReads({ '/api/finance/fiscal-years/{year}/close': unreachable, '/api/finance/fiscal-years/{year}/close-steps': unreachable });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(2));
    expect(await amount()).toHaveValue('30');
  });

  const openAppropriation = async () => {
    const view = open(2);
    await screen.findByLabelText(t('appropriation.decisionNumber'));
    await waitFor(() => expect(document.querySelectorAll('datalist option')).toHaveLength(1));
    await expectClean();
    return view;
  };

  it('fiecare câmp al repartizării e păzit', async () => {
    await openAppropriation();
    press(t('appropriation.addLine'));
    await expectDirty();
    fireEvent.click(screen.getAllByRole('button', { name: t('appropriation.removeLine') })[0] as HTMLElement);
    await expectClean();
    for (const label of ['appropriation.decisionDate', 'entry.account', 'appropriation.amount'] as const) {
      type(screen.getByLabelText(t(label)), '2026-05-10');
      await expectDirty();
      type(screen.getByLabelText(t(label)), '');
      await expectClean();
    }
    press('alege asociatul');
    await expectDirty();
  });

  it('jurnalul ales pentru repartizare e păzit', async () => {
    await openAppropriation();
    type(screen.getByLabelText(t('appropriation.journal')), '6');
    await expectDirty();
  });

  it('repartizarea se încheie numai cu nota reușită', async () => {
    await openAppropriation();
    type(screen.getByLabelText(t('appropriation.decisionDate')), '2026-05-10');
    type(screen.getByLabelText(t('appropriation.decisionNumber')), '12');
    type(screen.getByLabelText(t('entry.account')), '457');
    type(screen.getByLabelText(t('appropriation.amount')), '100');
    fireEvent.change(screen.getByLabelText(t('appropriation.file')), { target: { files: [new File(['x'], 'aga.pdf', { type: 'application/pdf' })] } });
    await expectSaveCycle(() => press(t('appropriation.draftEntry')));
    expect(screen.getByLabelText(t('appropriation.decisionNumber'))).toHaveValue('');
  });

  it('blocarea anului și alt an întreabă de repartizarea începută', async () => {
    await openAppropriation();
    type(screen.getByLabelText(t('appropriation.decisionNumber')), '12');
    type(screen.getByLabelText(t('appropriation.amount')), '1.500');
    await expectDirty();
    fireEvent.click(screen.getByText('2025'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('appropriation.decisionNumber'))).toHaveValue('12');
    // După blocare pasul rămâne pe ecran numai pentru citire, fără formular și fără modificări.
    changeReads(reads(3));
    await expectAsks(t('year.lock'), 'POST /api/finance/fiscal-years/{year}/lock');
    await waitFor(() => expect(screen.queryByLabelText(t('appropriation.decisionNumber'))).toBeNull());
    await expectClean();
  });

  it('reîncărcările eșuate ale repartizării se văd și o păstrează', async () => {
    const { client } = await openAppropriation();
    type(screen.getByLabelText(t('appropriation.decisionNumber')), '12');
    changeReads({
      '/api/finance/fiscal-years/{year}/profit-appropriations': unreachable,
      '/api/finance/journals': unreachable,
      '/api/finance/gl-accounts': unreachable,
    });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(3));
    expect(screen.getByLabelText(t('appropriation.decisionNumber'))).toHaveValue('12');
  });
});
