import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, refusedRow, showScreen, writes } from '../testing/formHarness';
import { CommissioningsPage } from './CommissioningsPage';
import { ConservationsPage } from './ConservationsPage';
import { ConstructionsPage } from './ConstructionsPage';
import { DisposalsPage } from './DisposalsPage';
import { EstimatesPage } from './EstimatesPage';
import { ImpairmentsPage } from './ImpairmentsPage';
import { InUseIssuesPage } from './InUseIssuesPage';
import { InUseOperationsPage } from './InUseOperationsPage';
import { IntakesPage } from './IntakesPage';
import { RestructuresPage } from './RestructuresPage';
import { RevaluationsPage } from './RevaluationsPage';
import { TransfersPage } from './TransfersPage';
import { ValueChangesPage } from './ValueChangesPage';

// Documentele de mijloace fixe nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

const FA = '/api/fixed-assets';
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
type Area = Pick<typeof screen, 'getByLabelText' | 'getByRole'>;
const press = (name: string, area: Area = screen) => {
  fireEvent.click(area.getByRole('button', { name }));
};
/** Zona cu titlul dat (fieldset + legend). */
const area = async (legend: string): Promise<Area> => within(await screen.findByRole('group', { name: legend }));
/** O acțiune la care s-a răspuns „Rămân” s-a încheiat: abia acum lipsa scrierilor dovedește ceva. */
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const calls = () => writes.map((w) => w.call);

const permissions = [
  ...['Commissioning.Manage', 'Conservation.Manage', 'Construction.Manage', 'Operation.Reverse', 'Revaluation.Import'],
  ...['Disposal.Create', 'Disposal.Validate', 'Intake.Create', 'Intake.Validate', 'InUse.Issue', 'InUse.Transfer'],
  ...['Restructure.Create', 'Restructure.Validate', 'Transfer.Create', 'Transfer.Validate', 'ValueChange.Create', 'ValueChange.Validate'],
].map((p) => `FixedAssets.${p}`);
const transaction = (id: number, documentType: string, behavior: string) => ({ id, code: `T${String(id)}`, name: behavior, documentType, behavior });
const common = {
  '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] },
  [`${FA}/groups`]: [
    { id: 1, code: 'INV', name: 'Investiții', nature: 4, isActive: true },
    { id: 2, code: 'ECH', name: 'Echipamente', nature: 1, isActive: true },
  ],
  [`${FA}/nomenclatures`]: { items: [], labelFormats: [], inventoryNumberSeries: [] },
  [`${FA}/document-lookups`]: {
    transactions: [
      transaction(1, 'FixedAssets.ConstructionCost', 'Construction.AddInvoice'),
      transaction(2, 'FixedAssets.ConstructionCost', 'Construction.AddStockIssue'),
      transaction(5, 'FixedAssets.AssetValueChange', 'ValueChange.MassRevaluation'),
    ],
    locations: [],
    employees: [],
    dimensions: [
      { id: 7, code: 'P1', name: 'Hala', dimensionType: 'PROJECT' },
      { id: 8, code: 'CC1', name: 'Producție', dimensionType: 'COST_CENTER' },
    ],
  },
};
const show = (element: ReactElement, reads: Readonly<Record<string, unknown>>, at = '/', answers: Readonly<Record<string, unknown>> = {}) =>
  showScreen(element, { reads: { ...common, ...reads }, at, writes: answers });

/** Ciorna goală a oricărui document din modul; fiecare ecran citește numai câmpurile lui. */
const document = {
  id: 1,
  transactionTypeId: 1,
  transactionCode: 'DOC',
  number: null,
  status: 1,
  documentDate: '2026-12-10',
  commissioningDate: '2026-12-10',
  effectiveMonth: '2026-12-01',
  amount: '0.00',
  notes: null,
  rowVersion: 'A',
  lines: [],
  books: [],
  members: [],
  charges: [],
  recoveries: [],
  inUseItems: [],
  records: [],
  sources: [],
  targets: [],
  effects: [],
};

const construction = {
  id: 1,
  number: 'INV-1',
  name: 'Hala nouă',
  startDate: '2026-01-10',
  assetGroupId: 1,
  assetGroupCode: 'INV',
  projectId: 7,
  projectCode: 'P1',
  projectName: 'Hala',
  targetAssetGroupId: 2,
  targetClassificationId: null,
  budget: '1000.00',
  accumulatedAmount: '500.00',
  settledAmount: '0.00',
  remainingAmount: '500.00',
  ifrsOnlyAmount: '0.00',
  ifrsOnlySettled: '0.00',
  budgetExceeded: false,
  status: 1,
  notes: null,
  costs: [],
  rowVersion: 'A',
};
describe('investițiile în curs', () => {
  const reads = {
    [`${FA}/constructions`]: [construction, { ...construction, id: 2, number: 'INV-2', name: 'Depozit' }],
    [`${FA}/constructions/{id}`]: construction,
    [`${FA}/pending-intakes`]: [
      {
        invoiceId: 101,
        invoiceNumber: 'FF-1',
        invoiceDate: '2026-12-01',
        partnerName: 'Furnizor',
        lineId: 1,
        kind: 2,
        variantName: 'Proiectare',
        remainingQty: '1.000000',
        valueRon: '200.00',
        projectId: 7,
      },
    ],
    [`${FA}/constructions/{id}/stock-issues`]: [
      {
        documentId: 50,
        number: 'BC-1',
        documentDate: '2026-12-02',
        lineId: 51,
        lineNumber: 1,
        variantCode: 'CIM',
        itemName: 'Ciment',
        warehouseCode: 'MP',
        remainingQty: '10.000000',
        remainingAmount: '100.00',
      },
    ],
  };
  const open = async (more: object = {}, answers: Readonly<Record<string, unknown>> = {}) => {
    const view = show(<ConstructionsPage />, { ...reads, ...more }, '/?id=1', answers);
    await area(t('fa.inc.stockIssues'));
    await area(t('fa.inc.invoices'));
    await expectClean();
    return view;
  };
  const amount = (form: Area, value: string) => type(form.getByLabelText(t('fa.inc.amount')), value);

  it('antetul se încheie numai cu salvarea reușită', async () => {
    await open();
    type((await area(t('fa.doc.header'))).getByLabelText(t('fa.asset.name')), 'Hala mare');
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('un cost adăugat lasă antetul scris pe loc, iar salvarea lui pleacă de la versiunea nouă', async () => {
    const added = () => {
      changeReads({ [`${FA}/constructions/{id}`]: { ...construction, accumulatedAmount: '600.00', rowVersion: 'B' } });
      return { id: 9 };
    };
    await open({}, { [`${FA}/constructions/{id}/labor`]: added });
    const name = (await area(t('fa.doc.header'))).getByLabelText(t('fa.asset.name'));
    type(name, 'Hala mare');
    const labor = await area(t('fa.inc.labor'));
    amount(labor, '100');
    type(labor.getByLabelText(t('fa.asset.costCenter')), '8');
    press(t('fa.inc.addLabor'), labor);
    expect(await screen.findByText(/600,00/)).toBeInTheDocument();
    noQuestion();
    expect(name).toHaveValue('Hala mare');
    expect(unsavedChanges.any()).toBe(true);
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${FA}/constructions/{id}`, body: { name: 'Hala mare', rowVersion: 'B' } });
  });

  it('investiția nouă se deschide după salvare fără întrebare', async () => {
    const { router } = show(<ConstructionsPage />, reads, '/?nou=1');
    const form = await area(t('fa.inc.newTitle'));
    await expectClean();
    type(form.getByLabelText(t('fa.asset.name')), 'Atelier');
    type(form.getByLabelText(t('fa.inc.project')), '7');
    await expectSaveCycle(() => press(t('common.save')));
    await waitFor(() => expect(router.state.location.search).toBe('?id=900'));
    noQuestion();
  });

  it.each<readonly [TextKey, TextKey, (form: Area) => void]>([
    ['fa.inc.interest', 'fa.inc.addInterest', (form) => amount(form, '50')],
    [
      'fa.inc.labor',
      'fa.inc.addLabor',
      (form) => {
        amount(form, '100');
        type(form.getByLabelText(t('fa.asset.costCenter')), '8');
      },
    ],
    ['fa.inc.invoices', 'fa.inc.addInvoices', (form) => fireEvent.click(form.getByRole('checkbox'))],
    [
      'fa.inc.stockIssues',
      'fa.inc.addInvoices',
      (form) => {
        fireEvent.click(form.getByRole('checkbox'));
        type(form.getByLabelText(t('fa.inc.qtyToAdd')), '4');
      },
    ],
  ])('%s: ce s-a scris se încheie numai cu adăugarea reușită', async (legend, button, fill) => {
    await open();
    const form = await area(t(legend));
    fill(form);
    await expectSaveCycle(() => press(t(button), form));
  });

  it.each<readonly [TextKey, string, string]>([
    ['fa.inc.invoices', 'invoices', 'FF-2, Dirigenție'],
    ['fa.inc.stockIssues', 'stock-issues', 'BC-2, NIS'],
  ])('%s: pleacă numai liniile alese, iar tabelul n-are numere: refuzul numește documentul și articolul (R260)', async (legend, action, name) => {
    const [invoice] = reads[`${FA}/pending-intakes`] as readonly object[];
    const [issue] = reads[`${FA}/constructions/{id}/stock-issues`] as readonly object[];
    await open(
      {
        [`${FA}/pending-intakes`]: [invoice, { ...invoice, lineId: 2, invoiceNumber: 'FF-2', variantName: 'Dirigenție' }],
        [`${FA}/constructions/{id}/stock-issues`]: [issue, { ...issue, lineId: 52, number: 'BC-2', variantCode: 'NIS' }],
      },
      { [`${FA}/constructions/{id}/${action}`]: refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea: valoarea trebuie să fie mai mare decât 0.' }) },
    );
    const form = await area(t(legend));
    fireEvent.click(within(form.getByRole('table')).getAllByRole('checkbox')[1] as HTMLElement);
    press(t('fa.inc.addInvoices'), form);
    expect(await screen.findByText(new RegExp(`${name}: Cantitatea: valoarea trebuie să fie mai mare decât 0\\.`))).toBeInTheDocument();
  });

  it('bonul de consum cu o cantitate care nu se poate citi nu se adaugă cu zero', async () => {
    await open();
    const form = await area(t('fa.inc.stockIssues'));
    fireEvent.click(form.getByRole('checkbox'));
    const qty = form.getByLabelText(t('fa.inc.qtyToAdd'));
    for (const text of ['abc', '1.500', '0']) {
      type(qty, text);
      expect(qty).toBeInvalid();
      expect(form.getByRole('button', { name: t('fa.inc.addInvoices') })).toBeDisabled();
    }
    type(qty, '1.500,5');
    press(t('fa.inc.addInvoices'), form);
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ lines: [{ lineId: 51, qty: '1500.5' }] });
  });

  it('decontarea deschide intrarea creată fără întrebare', async () => {
    await open();
    const form = await area(t('fa.inc.settle'));
    type(form.getByLabelText(t('fa.asset.name'), { exact: false }), 'Hala');
    await expectSaveCycle(() => press(t('fa.inc.settleAction'), form));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('stornarea unui cost ține motivul până la reușită', async () => {
    const cost = { id: 31, transactionCode: 'INC', costKind: 1, costDate: '2026-12-01', amount: '500.00', status: 2, ifrsOnly: false };
    await open({ [`${FA}/constructions/{id}`]: { ...construction, costs: [cost] } });
    press(t('fa.doc.reverse'));
    press(t('fa.inc.reverseCost'));
    const form = await area(t('fa.inc.reverseCost'));
    type(form.getByLabelText(t('fa.doc.reason')), 'Dublură');
    await expectSaveCycle(() => press(t('fa.inc.reverseCost'), form));
  });

  it('altă investiție și anularea întreabă; „Rămân” nu trimite nimic', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await open();
    const labor = await area(t('fa.inc.labor'));
    amount(labor, '100');
    await expectDirty();
    press('INV-2 Depozit');
    await answerLeave(false);
    press(t('fa.inc.cancel'));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(labor.getByLabelText(t('fa.inc.amount'))).toHaveValue('100');
    press(t('fa.inc.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST ${FA}/constructions/{id}/cancel`]));
  });
});

describe('reevaluările', () => {
  const mass = { ...document, changeKind: 'REVALUATION', behavior: 'ValueChange.MassRevaluation' };
  const reads = { [`${FA}/value-changes/{id}`]: mass };

  it('reevaluarea în masă se încheie cu crearea și deschide ciorna fără întrebare', async () => {
    const { router } = show(<RevaluationsPage />, reads, '/?nou=masa');
    const filter = await area(t('fa.rev.filter'));
    await expectClean();
    type(filter.getByLabelText(t('fa.doc.group')), '2');
    await expectSaveCycle(() => press(t('fa.rev.createMass')));
    await waitFor(() => expect(router.state.location.search).toBe('?id=900'));
    noQuestion();
  });

  it('importul raportului întreabă de ciorna modificată', async () => {
    show(<RevaluationsPage />, reads, '/?id=1', { [`${FA}/value-changes/{id}/revaluation-import`]: { importedRows: 1, linesWithoutValue: 0 } });
    const notes = await screen.findByLabelText(t('fa.pif.notes'));
    const pick = () => fireEvent.change(screen.getByLabelText(t('fa.rev.importFile')), { target: { files: [new File(['1;2'], 'raport.csv')] } });
    type(notes, 'Raport 12');
    await expectDirty();
    pick();
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(notes).toHaveValue('Raport 12');
    pick();
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST ${FA}/value-changes/{id}/revaluation-import`]));
  });
});

describe('stornarea (ReversePanel)', () => {
  const detail = `${FA}/commissionings/{id}`;
  const open = async () => {
    const reversed = () => {
      changeReads({ [detail]: { ...document, status: 3, rowVersion: 'B' } });
      return {};
    };
    const view = show(<CommissioningsPage />, { [detail]: { ...document, status: 2 } }, '/?id=1', { [`${detail}/reverse`]: reversed });
    fireEvent.click(await screen.findByRole('button', { name: t('fa.doc.reverse') }));
    return { ...view, form: await area(t('fa.doc.reverse')) };
  };

  it('motivul se încheie cu stornarea reușită, care nu întreabă de el', async () => {
    const { form } = await open();
    await expectClean();
    type(form.getByLabelText(t('fa.doc.reason')), 'Greșeală');
    await expectSaveCycle(() => {
      press(t('fa.doc.reverse'), form);
      noQuestion();
    });
  });

  it('plecarea întreabă și pentru dată; „Anulează” nu întreabă', async () => {
    const { form, router } = await open();
    type(form.getByLabelText(t('fa.doc.reversalDate')), '2026-12-01');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(form.getByLabelText(t('fa.doc.reversalDate'))).toHaveValue('2026-12-01');
    press(t('common.cancel'), form);
    await expectClean();
    noQuestion();
  });
});

describe('validarea unui document cu ciorna modificată', () => {
  it.each<readonly [string, ReactElement, string, object]>([
    ['punerea în funcțiune', <CommissioningsPage />, 'commissionings', {}],
    ['conservarea', <ConservationsPage />, 'conservations', { conservationKind: 'START' }],
    ['ieșirea', <DisposalsPage />, 'disposals', { disposalKind: 'SCRAP' }],
    ['estimarea', <EstimatesPage />, 'value-changes', { changeKind: 'ESTIMATE' }],
    ['deprecierea', <ImpairmentsPage />, 'value-changes', { changeKind: 'IMPAIRMENT' }],
    ['darea în folosință', <InUseIssuesPage />, 'in-use/issues', {}],
    ['operația pe obiecte', <InUseOperationsPage />, 'in-use/operations', { kind: 1 }],
    ['intrarea manuală', <IntakesPage />, 'intakes', { behavior: 'Intake.OwnProduction' }],
    ['intrarea generată', <IntakesPage />, 'intakes', { behavior: 'Intake.FromReceipt' }],
    ['comasarea', <RestructuresPage />, 'restructures', { restructureKind: 'MERGE' }],
    ['reevaluarea', <RevaluationsPage />, 'value-changes', { changeKind: 'REVALUATION' }],
    ['transferul', <TransfersPage />, 'transfers', {}],
    ['modernizarea', <ValueChangesPage />, 'value-changes', { changeKind: 'IMPROVEMENT' }],
  ])('%s: „Rămân” nu trimite nimic, „Renunț” validează', async (_name, page, path, extra) => {
    const detail = `${FA}/${path}/{id}`;
    show(page, { [detail]: { ...document, ...extra } }, '/?id=1');
    const validate = await screen.findByRole('button', { name: t('fa.doc.validate') });
    await expectClean();
    const notes = window.document.querySelector('textarea') as HTMLTextAreaElement;
    type(notes, 'De verificat');
    await expectDirty();
    fireEvent.click(validate);
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(notes).toHaveValue('De verificat');
    fireEvent.click(validate);
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST ${detail}/validate`]));
  });
});
