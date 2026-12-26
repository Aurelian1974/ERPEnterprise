import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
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
  showScreen,
  writes,
} from '../testing/formHarness';
import { AdvanceInvoicesPage, BillingPlanFormPage, BillingPlanPage, BillingPlansPage, MassInvoicingPage } from './InvoicingPages';
import { InvoicingSettingsTab } from './InvoicingSettingsTab';

// Facturarea în masă, avansurile, planurile și setările facturării nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../inventory/LotPickers', () => ({
  PartnerPicker: ({ value, onChange }: { readonly value: { id: number } | undefined; readonly onChange: (v: { id: number; name: string }) => void }) => (
    <input aria-label="client" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), name: `Client ${e.target.value}` })} />
  ),
  VariantPicker: () => null,
}));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const sent = () => writes.map((w) => w.call);
const heading = () => screen.findByRole('heading', { name: 'Alt ecran' });
/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};

const me = { userId: 1, companyId: 1, modules: [], permissions: ['Sales.Invoice.Mass', 'Sales.Invoice.Advance', 'Sales.BillingPlan.Manage'] };
const lookups = { vatRates: [{ id: 9, code: 'S21', name: 'Standard', validTo: null }], units: [{ id: 2, code: 'BUC', isActive: true }] };
const base = { '/api/core/me': me, '/api/core/items/lookups': lookups };

describe('facturarea în masă', () => {
  const proposal = (key: string, issues: string[] = []) => ({
    groupKey: key,
    partnerName: `Client ${key}`,
    periodEnd: '2026-12-31',
    noteNumbers: [],
    noteIds: [],
    amount: '10.00',
    currencyCode: 'RON',
    issues,
  });
  const PREVIEW = 'POST /api/sales/mass-invoicing/preview';
  const RUN = 'POST /api/sales/mass-invoicing/runs';
  const open = async () => {
    showScreen(<MassInvoicingPage />, {
      reads: base,
      writes: {
        '/api/sales/mass-invoicing/preview': { proposals: [proposal('A'), proposal('B'), proposal('C', ['VIES'])], excluded: [] },
        '/api/sales/mass-invoicing/runs': { invoiceCount: 1, failedCount: 0 },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.mass.preview') }));
    return screen.findByRole('checkbox', { name: 'Client A' });
  };

  it('propunerea nu e o modificare; bifele schimbate rămân până la rularea reușită', async () => {
    const first = await open();
    expect(first).toBeChecked();
    await expectClean();
    fireEvent.click(first);
    await expectDirty();
    fireEvent.click(first);
    await expectClean();
    fireEvent.click(first);
    await expectSaveCycle(() => press(t('sales.mass.run')));
    expect(writes.at(-1)).toMatchObject({ call: RUN, body: { groupKeys: ['B'] } });
    expect(screen.queryByRole('checkbox', { name: 'Client A' })).toBeNull();
  });

  it('altă previzualizare întreabă de bifele schimbate; filtrele nu le pierd', async () => {
    fireEvent.click(await open());
    await expectDirty();
    type(screen.getByLabelText('client'), '7');
    type(screen.getByLabelText(t('sales.mass.upTo')), '2026-11-30');
    noQuestion();
    expect(screen.getByRole('checkbox', { name: 'Client A' })).not.toBeChecked();
    press(t('sales.mass.preview'));
    await answerLeave(false);
    expect(sent()).toEqual([PREVIEW]);
    expect(screen.getByRole('checkbox', { name: 'Client A' })).not.toBeChecked();
    press(t('sales.mass.preview'));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'Client A' })).toBeChecked());
    await expectClean();
    expect(sent()).toEqual([PREVIEW, PREVIEW]);
  });

  it('validarea automată aleasă e o modificare', async () => {
    await open();
    fireEvent.click(screen.getByRole('checkbox', { name: t('sales.mass.autoValidate') }));
    await expectDirty();
  });
});

describe('factura de avans', () => {
  const open = async () => {
    const view = showScreen(<AdvanceInvoicesPage />, { reads: base });
    type(await screen.findByLabelText('client'), '7');
    fireEvent.click(await screen.findByRole('button', { name: t('sales.adv.new') }));
    await screen.findByRole('option', { name: /S21/ });
    return view;
  };

  it('clientul preluat din filtru nu e o modificare; câmpurile rămân până la emitere', async () => {
    const { router } = await open();
    await expectClean();
    type(screen.getByLabelText(t('sales.adv.amount')), '100');
    await expectDirty();
    // Alt client în filtrul listei nu atinge formularul.
    type(screen.getAllByLabelText('client')[1] as HTMLElement, '8');
    noQuestion();
    expect(screen.getAllByLabelText('client')[0]).toHaveValue('7');
    type(screen.getByRole('combobox'), '9');
    await expectSaveCycle(() => press(t('sales.adv.issue')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi/900');
    noQuestion();
  });

  it('„Anulează” închide formularul fără întrebare', async () => {
    await open();
    type(screen.getByLabelText(t('sales.adv.amount')), '100');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });
});

describe('planurile de facturare', () => {
  const plan = (status: number, header: object = {}) => ({
    header: {
      id: 1,
      number: 'PL-1',
      partnerId: 7,
      partnerName: 'Client 7',
      contractRef: 'C-1',
      currencyCode: 'RON',
      frequency: 1,
      intervalCount: 1,
      billingDay: 1,
      billingMode: 1,
      startDate: '2026-01-01',
      endDate: null,
      indexation: 0,
      autoValidate: false,
      paymentTermDays: null,
      notes: null,
      status,
      rowVersion: 'A',
      ...header,
    },
    lines: [{ id: 5, lineNo: 1, itemVariantId: null, lineText: 'Abonament', uomId: 2, uomCode: 'BUC', qty: '1', unitPrice: '50', vatRateId: 9 }],
    indexations: [],
    invoices: [],
    periodAmount: '50',
  });
  const PLAN = '/api/sales/billing-plans/{id}';
  const settled = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));

  it('indicele de preț rămâne până la salvare; rularea planurilor nu îl atinge', async () => {
    showScreen(<BillingPlansPage />, { reads: base, writes: { '/api/sales/billing-plans/run-due': { plans: 0, invoices: 0, errors: [] } } });
    const pct = await screen.findByLabelText(`${t('sales.bp.cpiPct')} *`);
    await expectClean();
    type(pct, '5');
    await expectDirty();
    press(t('sales.bp.runDue'));
    noQuestion();
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/billing-plans/run-due']));
    await settled();
    expect(pct).toHaveValue('5');
    type(screen.getByLabelText(`${t('sales.bp.cpiYear')} *`), '2024');
    await expectSaveCycle(() => press(t('common.save')));
    expect(pct).toHaveValue('');
  });

  it('planul nou: curat la deschidere, păzit după editare, liber după salvare', async () => {
    const { router } = showScreen(<BillingPlanFormPage />, { reads: base, path: '/vanzari/facturare-recurenta/nou' });
    await screen.findByRole('option', { name: /S21/ });
    await settled();
    expect(unsavedChanges.any()).toBe(false);
    type(screen.getByLabelText('client'), '7');
    await expectDirty();
    type(screen.getByLabelText(t('sales.bp.lineText')), 'Abonament');
    type(screen.getByLabelText(t('sales.bp.uom')), '2');
    type(screen.getByLabelText(t('sales.doc.col.price')), '50');
    type(screen.getByLabelText(t('sales.inv.col.vatRate')), '9');
    await expectSaveCycle(() => press(t('common.save')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturare-recurenta/900');
    noQuestion();
  });

  it('planul modificat: recitirea eșuată îl păstrează, „Anulează” nu întreabă', async () => {
    const { client, router } = showScreen(<BillingPlanFormPage />, {
      reads: { ...base, [PLAN]: plan(1) },
      path: '/vanzari/facturare-recurenta/:id/editeaza',
      at: '/vanzari/facturare-recurenta/1/editeaza',
    });
    const contract = await screen.findByLabelText(t('sales.bp.contractRef'));
    await settled();
    expect(unsavedChanges.any()).toBe(false);
    type(contract, 'C-2');
    await expectDirty();
    changeReads({ [PLAN]: unreachable });
    await act(() => client.invalidateQueries());
    expect(screen.getByLabelText(t('sales.bp.contractRef'))).toHaveValue('C-2');
    press(t('common.cancel'));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturare-recurenta/1');
    noQuestion();
  });

  const openPlan = async (status: number, answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<BillingPlanPage />, {
      reads: { ...base, [PLAN]: plan(status) },
      writes: answers,
      path: '/vanzari/facturare-recurenta/:id',
      at: '/vanzari/facturare-recurenta/1',
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.bp.index') }));
    await expectClean();
    type(screen.getByLabelText(`${t('sales.bp.indexationPct')} *`), '3');
    await expectDirty();
    return view;
  };
  const pct = () => screen.getByLabelText(`${t('sales.bp.indexationPct')} *`);

  it('indexarea începută rămâne până la reușită', async () => {
    await openPlan(3);
    press(t('sales.bp.close'));
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(pct()).toHaveValue('3');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getAllByRole('button', { name: t('sales.bp.index') })[1] as HTMLElement);
    });
    expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/billing-plans/{id}/index', body: { rowVersion: 'A' } });
    await waitFor(() => expect(screen.queryByLabelText(`${t('sales.bp.indexationPct')} *`)).toBeNull());
  });

  it('după o indexare nerecitită, suspendarea pleacă cu versiunea întoarsă de ea', async () => {
    await openPlan(3);
    changeReads({
      [PLAN]: () => {
        throw new Error('Fără rețea');
      },
    });
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.bp.index') })[1] as HTMLElement);
    await waitFor(() => expect(screen.queryByLabelText(`${t('sales.bp.indexationPct')} *`)).toBeNull());
    press(t('sales.bp.suspend'));
    type(await screen.findByLabelText(`${t('sales.bp.suspendReason')} *`), 'pauză');
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.bp.suspend') })[1] as HTMLElement);
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/billing-plans/{id}/suspend', body: { rowVersion: 'NOU' } }));
  });

  it('suspendarea deschisă peste indexare întreabă', async () => {
    await openPlan(3);
    press(t('sales.bp.suspend'));
    await answerLeave(false);
    expect(pct()).toHaveValue('3');
    press(t('sales.bp.suspend'));
    await answerLeave(true);
    expect(await screen.findByLabelText(`${t('sales.bp.suspendReason')} *`)).toBeInTheDocument();
    await expectClean();
  });

  it.each([
    { status: 1, name: 'sales.bp.activate', action: 'activate' },
    { status: 3, name: 'sales.bp.close', action: 'close' },
    { status: 1, name: 'sales.doc.delete', action: 'delete' },
  ] as const)('$action: „Rămân” nu trimite nimic, „Renunț” continuă', async ({ status, name, action }) => {
    await openPlan(status);
    press(t(name));
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(pct()).toHaveValue('3');
    press(t(name));
    await answerLeave(true);
    await waitFor(() => expect(sent()).toEqual([`POST /api/sales/billing-plans/{id}/${action}`]));
    expect(screen.queryByLabelText(`${t('sales.bp.indexationPct')} *`)).toBeNull();
  });

  it('ștergerea cu răspuns întârziat duce la listă fără a doua întrebare: planul nu mai există', async () => {
    const { gate, open } = held();
    const { router } = await openPlan(1, { '/api/sales/billing-plans/{id}/delete': () => gate });
    press(t('sales.doc.delete'));
    await answerLeave(true);
    await expectLockedUntil(open);
    noQuestion();
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/facturare-recurenta'));
  });

  it('procentul scris pentru un plan nu trece pe altul', async () => {
    const { router, client } = await openPlan(3);
    client.setQueryData(['sales', 'docs', 'billing-plan', 2], plan(3, { id: 2, number: 'PL-2', rowVersion: 'B' }));
    changeReads({ [PLAN]: plan(3, { id: 2, number: 'PL-2', rowVersion: 'B' }) });
    act(() => void router.navigate('/vanzari/facturare-recurenta/2'));
    await answerLeave(true);
    await screen.findByRole('heading', { name: t('sales.bp.heading', { number: 'PL-2' }) });
    expect(pct()).toHaveValue('');
    await expectClean();
  });
});

describe('setările facturării', () => {
  const user = { permissions: ['Sales.Settings.Manage'] } as unknown as CurrentUser;
  const SETTINGS = '/api/sales/invoicing-settings';
  const RULES = '/api/sales/e-invoice/scope-rules';
  const settings = {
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
    publicAuthorityMaxTermDays: 30,
    cashPaymentLimitCheck: true,
    cashPaymentLimitAmount: '5000.00',
    rowVersion: 'A',
  };
  const rule = (id: number) => ({
    id,
    code: `R${id}`,
    name: `Regula ${id}`,
    partnerScope: 1,
    mode: 1,
    validFrom: '2026-01-01',
    validTo: null,
    legalBasis: null,
    isActive: true,
    isSystem: false,
    rowVersion: `A${id}`,
  });
  const template = (id: number) => ({
    id,
    code: `S${id}`,
    name: `Șablon ${id}`,
    isActive: true,
    isSystem: false,
    customerCount: 0,
    rowVersion: `A${id}`,
    lines: [{ pct: '100', daysAfter: 0 }],
  });
  const reads = { [SETTINGS]: settings, [RULES]: [rule(1), rule(2)], '/api/sales/payment-schedule-templates': [template(1), template(2)] };
  const card = (title: string) => within(screen.getByRole('region', { name: title }));
  const rules = () => card(t('sales.erule.title'));
  const templates = () => card(t('sales.tpl.title'));
  const edit = (region: ReturnType<typeof card>, index: number) => {
    fireEvent.click(region.getAllByRole('button', { name: t('sales.doc.edit') })[index] as HTMLElement);
  };
  const name = (region: ReturnType<typeof card>) => region.getByLabelText(`${t('sales.lcfg.name')} *`);
  const open = async () => {
    const view = showScreen(<InvoicingSettingsTab user={user} />, { reads });
    await screen.findByLabelText(t('sales.icfg.massInvoicingTime'));
    await screen.findByText('Regula 1');
    await screen.findByText('Șablon 1');
    await expectClean();
    return view;
  };
  const saveSettings = () => {
    fireEvent.click(screen.getAllByRole('button', { name: t('common.save') })[0] as HTMLElement);
  };

  it('setările rămân nesalvate până la reușită; „Anulează” le readuce', async () => {
    await open();
    const time = screen.getByLabelText(t('sales.icfg.massInvoicingTime'));
    type(time, '07:00');
    await expectDirty();
    press(t('common.cancel'));
    expect(time).toHaveValue('06:00');
    await expectClean();
    type(time, '07:00');
    await expectSaveCycle(saveSettings);
  });

  it('după o salvare cu recitirea eșuată, a doua editare e păzită și pleacă cu versiunea nouă', async () => {
    await open();
    const time = () => screen.getByLabelText(t('sales.icfg.massInvoicingTime'));
    type(time(), '07:00');
    changeReads({ [SETTINGS]: unreachable });
    saveSettings();
    await expectClean();
    expect(time()).toHaveValue('07:00');
    type(time(), '08:00');
    await expectDirty();
    saveSettings();
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'NOU', massInvoicingTime: '08:00' });
  });

  it('regula: rămâne până la reușită, „Anulează” nu întreabă', async () => {
    await open();
    edit(rules(), 0);
    await expectClean();
    type(name(rules()), 'Regula mea');
    await expectDirty();
    fireEvent.click(rules().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    noQuestion();
    fireEvent.click(rules().getByRole('button', { name: t('sales.erule.new') }));
    await expectClean();
    type(rules().getByLabelText(`${t('sales.lcfg.code')} *`), 'R9');
    type(name(rules()), 'Regula nouă');
    await expectSaveCycle(() => {
      fireEvent.click(rules().getByRole('button', { name: t('common.save') }));
    });
    expect(rules().queryByLabelText(`${t('sales.lcfg.name')} *`)).toBeNull();
  });

  it('altă regulă la „Modifică” întreabă; rândul deschis nu se reîncarcă', async () => {
    await open();
    edit(rules(), 0);
    type(name(rules()), 'Regula mea');
    await expectDirty();
    edit(rules(), 0);
    noQuestion();
    expect(name(rules())).toHaveValue('Regula mea');
    edit(rules(), 1);
    await answerLeave(false);
    expect(name(rules())).toHaveValue('Regula mea');
    edit(rules(), 1);
    await answerLeave(true);
    await waitFor(() => expect(name(rules())).toHaveValue('Regula 2'));
    await expectClean();
  });

  it('șablonul: „Modifică” pe alt rând întreabă, salvarea reușită îl încheie', async () => {
    await open();
    edit(templates(), 0);
    await expectClean();
    type(templates().getByLabelText(t('sales.tpl.daysOf', { n: 1 })), '15');
    await expectDirty();
    edit(templates(), 0);
    noQuestion();
    edit(templates(), 1);
    await answerLeave(false);
    expect(templates().getByLabelText(t('sales.tpl.daysOf', { n: 1 }))).toHaveValue('15');
    await expectSaveCycle(() => {
      fireEvent.click(templates().getByRole('button', { name: t('common.save') }));
    });
    edit(templates(), 0);
    type(name(templates()), 'Al meu');
    await expectDirty();
    edit(templates(), 1);
    await answerLeave(true);
    await waitFor(() => expect(name(templates())).toHaveValue('Șablon 2'));
    await expectClean();
    type(name(templates()), 'Al meu');
    await expectDirty();
    fireEvent.click(templates().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    noQuestion();
    fireEvent.click(templates().getByRole('button', { name: t('sales.tpl.new') }));
    await expectClean();
  });

  it('deschiderea unei reguli nu întreabă de setările începute, care rămân pe ecran', async () => {
    await open();
    type(screen.getByLabelText(t('sales.icfg.massInvoicingTime')), '07:00');
    await expectDirty();
    for (const card of [rules, templates]) {
      edit(card(), 0);
      edit(card(), 1);
      noQuestion();
    }
    expect(name(rules())).toHaveValue('Regula 2');
    expect(name(templates())).toHaveValue('Șablon 2');
    expect(screen.getByLabelText(t('sales.icfg.massInvoicingTime'))).toHaveValue('07:00');
  });

  it('regula și șablonul stau deschise deodată: fiecare card întreabă numai de formularul lui', async () => {
    await open();
    edit(rules(), 0);
    edit(templates(), 0);
    type(name(rules()), 'Regula mea');
    await expectDirty();
    edit(templates(), 1);
    noQuestion();
    expect(name(templates())).toHaveValue('Șablon 2');
    type(name(templates()), 'Al meu');
    edit(rules(), 1);
    await answerLeave(true);
    await waitFor(() => expect(name(rules())).toHaveValue('Regula 2'));
    expect(name(templates())).toHaveValue('Al meu');
    await expectDirty();
  });

  it('salvarea unei reguli recitește setările schimbate de altcineva fără să ia ce s-a scris în ele', async () => {
    await open();
    type(screen.getByLabelText(t('sales.icfg.massInvoicingTime')), '07:00');
    edit(rules(), 0);
    type(name(rules()), 'Regula mea');
    changeReads({ [SETTINGS]: { ...settings, publicAuthorityMaxTermDays: 45, rowVersion: 'B' } });
    fireEvent.click(rules().getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(rules().queryByLabelText(`${t('sales.lcfg.name')} *`)).toBeNull());
    expect(screen.getByLabelText(t('sales.icfg.massInvoicingTime'))).toHaveValue('07:00');
    await expectDirty();
    saveSettings();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ massInvoicingTime: '07:00', publicAuthorityMaxTermDays: 45, rowVersion: 'B' }));
  });

  it('regula începută rămâne când recitirea listei eșuează', async () => {
    const { client } = await open();
    edit(rules(), 0);
    type(name(rules()), 'Regula mea');
    changeReads({ [RULES]: unreachable });
    await act(() => client.invalidateQueries());
    expect(name(rules())).toHaveValue('Regula mea');
  });

  it('cât se salvează regula, cu recitirea listei, ecranul e blocat', async () => {
    await open();
    edit(rules(), 0);
    type(name(rules()), 'Regula mea');
    const { gate, open: release } = held();
    changeReads({ [RULES]: () => gate.then(() => [rule(1)]) });
    fireEvent.click(rules().getByRole('button', { name: t('common.save') }));
    await expectLockedUntil(release);
    await expectClean();
  });
});
