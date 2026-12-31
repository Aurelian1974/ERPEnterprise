import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  noQuestion,
  refusedRow,
  showScreen,
  writes,
} from '../testing/formHarness';
import { expectStockGates, stockPermissions } from '../testing/stockRights';
import { ReservationsPage } from './ReservationsPage';
import { StockAgingPage, StockBelowMinPage, StockReconciliationPage } from './StockAnalysisPages';
import { TakeOverPage } from './TakeOverPage';
import { WaitingRequestsPage } from './WaitingRequestsPage';

// Rezervările, preluarea și rapoartele de analiză ale stocului nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
/** Alegerile căutate pe server, ca o casetă în care se scrie id-ul (lista Syncfusion nu se poate deschide în jsdom). */
vi.mock('./LotPickers', async (original) => {
  type Pick = { readonly id: number; readonly label: string; readonly name: string; readonly itemId: number };
  const picker = (label: string, value: Pick | undefined, onChange: (v: Pick | undefined) => void) => (
    <input
      aria-label={label}
      value={value?.id ?? ''}
      onChange={(e) => {
        const text = e.target.value;
        onChange(text === '' ? undefined : { id: Number(text), label: text, name: text, itemId: Number(text) + 1000 });
      }}
    />
  );
  type Props = { readonly value: Pick | undefined; readonly onChange: (v: Pick | undefined) => void; readonly placeholder?: string };
  return {
    ...(await original<object>()),
    VariantPicker: ({ value, onChange }: Props) => picker('varianta', value, onChange),
    PartnerPicker: ({ value, onChange, placeholder }: Props) => picker(placeholder ?? 'partener', value, onChange),
  };
});

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const button = (name: string) => screen.getByRole('button', { name });
const press = (name: string) => {
  fireEvent.click(button(name));
};
const field = (label: TextKey) => screen.getByLabelText(t(label));
const down = () => {
  throw new Error('Fără rețea');
};

const reservation = (id: number, patch: object = {}) => ({
  id,
  kind: 1,
  status: 2,
  warehouseId: 1,
  warehouseCode: 'G1',
  depotId: null,
  itemVariantId: 5,
  variantCode: `ART-${String(id)}`,
  variantName: 'Articol',
  lotId: null,
  lotCode: null,
  serialId: null,
  serialNo: null,
  sourceModule: 'SALES',
  sourceDocumentType: 'CV',
  sourceDocumentId: id,
  sourceLineId: 1,
  partnerId: 3,
  partnerName: 'Client',
  requiredDate: '2026-12-30',
  priority: 5,
  qtyRequested: '10',
  qtyReserved: '4',
  qtyWaiting: '6',
  qtyConsumed: '0',
  expiresAt: '2026-12-28T23:59:00Z',
  createdAt: '2026-12-20T10:00:00Z',
  reason: null,
  rowVersion: 'A',
  ...patch,
});
const warehouses = { warehouses: [{ id: 1, code: 'G1', name: 'Central', isActive: true }], lookups: { locations: [], costCenters: [], returnWarehouses: [] } };
const LIST = '/api/inventory/reservations';
const DETAIL = `${LIST}/{id}`;
type ById = { readonly params: { readonly path: { readonly id: number } } };

describe('rezervările', () => {
  /** Rezervarea 1 deschisă; fiecare scriere reușită o schimbă și îi dă o versiune nouă, ca pe server. */
  const open = async (at = '/?id=1') => {
    let first = reservation(1);
    const change = (patch: object, version: string) => () => {
      first = { ...first, ...patch, rowVersion: version };
      return { reservation: first, log: [] };
    };
    const view = showScreen(<ReservationsPage />, {
      permissions: stockPermissions,
      at,
      reads: {
        '/api/inventory/warehouses': warehouses,
        [LIST]: [reservation(1), reservation(2)],
        [DETAIL]: (init: ById) => ({ reservation: init.params.path.id === 1 ? first : reservation(init.params.path.id), log: [] }),
      },
      writes: {
        [LIST]: { reservation: reservation(3), log: [] },
        [`${DETAIL}/extend`]: change({ expiresAt: '2027-01-15T23:59:00Z' }, 'B'),
        [`${DETAIL}/priority`]: change({ priority: 1 }, 'C'),
        [`${DETAIL}/allocate`]: change({ qtyReserved: '10', qtyWaiting: '0' }, 'D'),
        [`${DETAIL}/cancel`]: change({ status: 6 }, 'E'),
      },
    });
    await screen.findByText('CV 2');
    if (at !== '/') {
      await screen.findByRole('heading', { name: /CV 1/ });
    }
    await expectClean();
    return view;
  };
  const expires = () => screen.getByLabelText('data');
  const priority = () => within(button(t('common.save')).closest('label') as HTMLElement).getByRole('combobox');
  const row = (name: string) => fireEvent.click(screen.getByText(name, { selector: 'strong' }));

  it('data nouă de expirare rămâne nesalvată până la prelungirea reușită', async () => {
    await open();
    type(expires(), '2027-01-15');
    await expectSaveCycle(() => press(t('inv.res.extend')));
    expect(writes.at(-1)?.body).toMatchObject({ id: 1, expiresAt: '2027-01-15T23:59:00Z', rowVersion: 'A' });
    expect(notify).toHaveBeenCalledWith('Refuzat de server.', 'error');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.res.extended')));
  });

  it('prelungirea nu pierde prioritatea aleasă, care se salvează apoi cu versiunea nouă', async () => {
    await open();
    type(expires(), '2027-01-15');
    type(priority(), '1');
    await expectDirty();
    press(t('inv.res.extend'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.res.extended')));
    expect(priority()).toHaveValue('1');
    expect(unsavedChanges.any()).toBe(true);
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)).toMatchObject({ call: `POST ${DETAIL}/priority`, body: { priority: 1, rowVersion: 'B' } });
  });

  it('ce se scrie după o prelungire a cărei recitire a eșuat e nesalvat și pleacă cu versiunea primită', async () => {
    await open();
    type(expires(), '2027-01-15');
    await expectDirty();
    changeReads({ [DETAIL]: down });
    press(t('inv.res.extend'));
    await expectClean();
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
    type(expires(), '2027-01-20');
    await expectDirty();
    press(t('inv.res.extend'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ expiresAt: '2027-01-20T23:59:00Z', rowVersion: 'B' });
  });

  it('alocarea lasă pe ecran prioritatea aleasă', async () => {
    await open();
    type(priority(), '1');
    await expectDirty();
    press(t('inv.res.allocate'));
    noQuestion();
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.res.allocated')));
    expect(priority()).toHaveValue('1');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('anularea întreabă dacă fișa are modificări și închide apoi formularele', async () => {
    await open();
    type(field('inv.res.cancelReason'), 'Renunțat');
    // Motivul e singurul câmp al anulării.
    await expectClean();
    type(priority(), '1');
    await expectDirty();
    press(t('inv.res.cancel'));
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    press(t('inv.res.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${DETAIL}/cancel`, body: { reason: 'Renunțat', rowVersion: 'A' } }));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('inv.res.cancel') })).toBeNull());
    await expectClean();
  });

  it('altă rezervare și rezervarea nouă întreabă, cea deschisă nu', async () => {
    await open();
    type(priority(), '1');
    await expectDirty();
    row('CV 1');
    noQuestion();
    row('CV 2');
    await answerLeave(false);
    press(t('inv.res.newManual'));
    await answerLeave(false);
    expect(priority()).toHaveValue('1');
    row('CV 2');
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: /CV 2/ })).toBeInTheDocument();
    await expectClean();
  });

  it('rezervarea manuală întreabă la alegerea altui rând și se încheie la crearea reușită', async () => {
    const { router } = await open('/');
    press(t('inv.res.newManual'));
    await screen.findByRole('heading', { name: t('inv.res.newManual') });
    await expectClean();
    type(field('inv.prop.qty'), '3');
    await expectDirty();
    // A doua apăsare pe același buton nu ia nimic.
    press(t('inv.res.newManual'));
    noQuestion();
    row('CV 2');
    await answerLeave(false);
    expect(field('inv.prop.qty')).toHaveValue('3');
    const form = within(screen.getByRole('heading', { name: t('inv.res.newManual') }).closest('.node-form') as HTMLElement);
    type(form.getByLabelText(t('inv.col.warehouse')), '1');
    type(form.getByLabelText('varianta'), '5');
    type(field('inv.res.customer'), '3');
    type(field('inv.res.reasonRequired'), 'Târg');
    await expectSaveCycle(() => press(t('inv.res.reserve')));
    expect(writes.at(-1)?.body).toMatchObject({ warehouseId: 1, itemVariantId: 5, qty: '3', partnerId: 3, reason: 'Târg' });
    expect(await screen.findByRole('heading', { name: /CV 3/ })).toBeInTheDocument();
    expect(router.state.location.search).toBe('?id=3');
    expect(notify).toHaveBeenCalledWith(t('inv.res.created', { reserved: '4', waiting: '6' }));
  });

  it('rezervările și gestiunile necitite se văd ca eroare, nu ca listă goală', async () => {
    const { client } = await open('/');
    press(t('inv.res.newManual'));
    await screen.findByRole('heading', { name: t('inv.res.newManual') });
    changeReads({ '/api/inventory/warehouses': down });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'warehouses'] }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Fără rețea');
    changeReads({ '/api/inventory/warehouses': warehouses });
    press(t('app.retry'));
    await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
    changeReads({ [LIST]: down });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'reservations'] }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Fără rețea');
    expect(screen.queryByText(t('inv.res.empty'))).toBeNull();
  });

  it('cât se salvează, fișa nu primește modificări', async () => {
    await open();
    const { gate, open: release } = held();
    changeReads({ [LIST]: () => gate.then(() => [reservation(1), reservation(2)]) });
    type(expires(), '2027-01-15');
    press(t('inv.res.extend'));
    await expectLockedUntil(release);
  });
});

describe('cererile în așteptare', () => {
  it('alocarea spune cât a mai rămas, iar refuzul se vede', async () => {
    showScreen(<WaitingRequestsPage />, {
      permissions: stockPermissions,
      reads: { [LIST]: [reservation(1)] },
      writes: { [`${DETAIL}/allocate`]: { reservation: reservation(1, { qtyWaiting: '2' }), log: [] } },
    });
    await screen.findByText('CV 1');
    failWrites(true);
    press(t('inv.res.allocate'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith('Refuzat de server.', 'error'));
    failWrites(false);
    press(t('inv.res.allocate'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.wait.partly', { qty: '2' })));
    expect(writes.at(-1)?.call).toBe(`POST ${DETAIL}/allocate`);
  });
});

describe('preluarea unei rezervări', () => {
  const open = async (list: unknown = [reservation(7, { qtyReserved: '4' }), reservation(8, { qtyReserved: '9', requiredDate: '2027-02-01' })]) => {
    const view = showScreen(<TakeOverPage />, {
      permissions: stockPermissions,
      path: '/preluare',
      at: '/preluare?target=1',
      reads: { [DETAIL]: { reservation: reservation(1), log: [] }, [LIST]: list },
    });
    await screen.findByRole('heading', { name: t('inv.take.candidates') });
    await expectClean();
    return view;
  };
  const choose = async (name: string) => fireEvent.click(await screen.findByRole('radio', { name }));

  it('rămâne nesalvată până la reușită, apoi deschide rezervarea', async () => {
    const { router } = await open();
    await choose('CV 7');
    // Se propune cât are rezervarea aleasă, cel mult cât lipsește.
    expect(field('inv.take.qty')).toHaveValue('4');
    await choose('CV 8');
    expect(field('inv.take.qty')).toHaveValue('6');
    type(field('inv.take.reason'), 'Urgent');
    await expectSaveCycle(() => press(t('inv.take.submit')));
    expect(writes.at(-1)?.body).toMatchObject({ sourceId: 8, targetId: 1, qty: '6', reason: 'Urgent' });
    await waitFor(() => expect(router.state.location.search).toBe('?id=1'));
    expect(notify).toHaveBeenCalledWith(t('inv.take.done', { qty: '6', from: 'CV 8' }));
    noQuestion();
  });

  it('cantitatea scrisă de mână rămâne la alegerea altei rezervări', async () => {
    await open();
    await choose('CV 8');
    type(field('inv.take.qty'), '2');
    await choose('CV 7');
    expect(field('inv.take.qty')).toHaveValue('2');
    type(field('inv.take.qty'), '');
    await choose('CV 8');
    expect(field('inv.take.qty')).toHaveValue('');
  });

  it('rezervarea aleasă care iese din listă nu mai e o modificare și nu se mai trimite', async () => {
    const { client } = await open();
    await choose('CV 7');
    await expectDirty();
    changeReads({ [LIST]: [reservation(8, { qtyReserved: '9' })] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.queryByRole('radio', { name: 'CV 7' })).toBeNull());
    await expectClean();
    type(field('inv.take.reason'), 'Urgent');
    expect(screen.queryByRole('button', { name: t('inv.take.submit') })).toBeNull();
  });

  it('„Anulează” pleacă fără întrebare, alt ecran întreabă', async () => {
    const { router } = await open();
    await choose('CV 7');
    await expectDirty();
    await act(() => router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(field('inv.take.qty')).toHaveValue('4');
    press(t('common.cancel'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/stocuri/rezervari'));
    noQuestion();
  });

  it('rezervările care nu s-au putut citi se văd ca eroare, nu ca listă goală', async () => {
    await open(down);
    expect(await screen.findByText('Fără rețea', { exact: false })).toBeInTheDocument();
    expect(screen.queryByText(t('inv.take.none'))).toBeNull();
  });
});

describe('concordanța stoc–contabilitate', () => {
  const line = (id: number, patch: object = {}) => ({
    id,
    warehouseId: id,
    warehouseCode: `G${String(id)}`,
    warehouseName: 'Gestiune',
    accounts: '371',
    stockValue: '100.00',
    ledgerValue: '90.00',
    difference: '-10.00',
    causes: [],
    isExplained: false,
    explanationReason: null,
    explanationDocument: null,
    explainedByName: null,
    explainedAt: null,
    rowVersion: 'A',
    ...patch,
  });
  const report = (...lines: readonly object[]) => ({
    id: 1,
    atDate: '2026-12-25',
    runKind: 1,
    isBalanced: false,
    stockTotal: '200.00',
    ledgerTotal: '180.00',
    createdAt: '2026-12-26T02:00:00Z',
    lines,
  });
  const REPORT = '/api/inventory/reconciliation';
  const open = async () => {
    const view = showScreen(<StockReconciliationPage />, { permissions: ['Inv.Reconciliation.Explain'], reads: { [REPORT]: report(line(1), line(2)) } });
    await screen.findByText('G1 · Gestiune');
    fireEvent.click(screen.getAllByRole('button', { name: t('inv.sr.recExplain') })[0] as HTMLElement);
    await expectClean();
    type(field('inv.sr.reason'), 'Factură în drum');
    await expectDirty();
    return view;
  };

  it('explicația rămâne nesalvată până la reușită', async () => {
    await open();
    type(field('inv.sr.document'), 'F 12');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toEqual({ lineId: 1, reason: 'Factură în drum', document: 'F 12', rowVersion: 'A' });
    await waitFor(() => expect(screen.queryByLabelText(t('inv.sr.reason'))).toBeNull());
    expect(notify).toHaveBeenCalledWith(t('inv.sr.recExplained'));
  });

  it('alt rând, altă dată și rularea întreabă; „Rămân” nu trimite nimic', async () => {
    await open();
    const date = () => screen.getAllByLabelText('data')[1] as HTMLElement;
    press(t('inv.sr.recExplain'));
    await answerLeave(false);
    type(date(), '2026-11-30');
    await answerLeave(false);
    expect(date()).toHaveValue('');
    press(t('inv.sr.recRun'));
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(field('inv.sr.reason')).toHaveValue('Factură în drum');
    press(t('inv.sr.recRun'));
    await answerLeave(true);
    await waitFor(() => expect(writes.at(-1)?.call).toBe(`POST ${REPORT}/run`));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.sr.recRan')));
    expect(screen.queryByLabelText(t('inv.sr.reason'))).toBeNull();
    await expectClean();
  });

  it('explicația altui rând și cea reluată după „Renunță” încep goale', async () => {
    await open();
    press(t('inv.sr.recExplain'));
    await answerLeave(true);
    await waitFor(() => expect(field('inv.sr.reason')).toHaveValue(''));
    type(field('inv.sr.reason'), 'Alta');
    press(t('inv.sr.cancel'));
    await expectClean();
    noQuestion();
    fireEvent.click(screen.getAllByRole('button', { name: t('inv.sr.recExplain') })[1] as HTMLElement);
    expect(field('inv.sr.reason')).toHaveValue('');
  });

  it('rândul explicat între timp de altcineva nu se suprascrie: pleacă versiunea de la deschidere', async () => {
    const { client } = await open();
    changeReads({ [REPORT]: report(line(1, { isExplained: true, explanationReason: 'Colegul', rowVersion: 'B' }), line(2)) });
    await act(() => client.invalidateQueries());
    await screen.findByText(/Colegul/);
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'A' }));
  });

  it('rândul ieșit din raport la o rulare nouă nu mai ține garda', async () => {
    const { client } = await open();
    changeReads({ [REPORT]: report(line(11), line(12)) });
    await act(() => client.invalidateQueries());
    await screen.findByText('G11 · Gestiune');
    await expectClean();
  });

  it('cât se citește raportul altei date, rândurile celui vechi nu se pot explica', async () => {
    const { gate, open: release } = held();
    showScreen(<StockReconciliationPage />, {
      permissions: ['Inv.Reconciliation.Explain'],
      reads: {
        [REPORT]: (init: { params: { query: { AtDate?: string } } }) =>
          init.params.query.AtDate === undefined ? report(line(1)) : gate.then(() => report(line(11))),
      },
    });
    await screen.findByText('G1 · Gestiune');
    expect(button(t('inv.sr.recExplain'))).toBeEnabled();
    type(screen.getAllByLabelText('data')[1] as HTMLElement, '2026-11-30');
    await waitFor(() => expect(button(t('inv.sr.recExplain'))).toBeDisabled());
    expect(screen.getByText('G1 · Gestiune')).toBeInTheDocument();
    await release();
    await screen.findByText('G11 · Gestiune');
    expect(button(t('inv.sr.recExplain'))).toBeEnabled();
  });

  it('rulării refuzate i se vede cauza', async () => {
    await open();
    press(t('inv.sr.cancel'));
    failWrites(true);
    press(t('inv.sr.recRun'));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });
});

describe('stocul sub minim', () => {
  const low = (id: number) => ({
    warehouseId: 1,
    warehouseCode: 'G1',
    warehouseName: 'Central',
    itemVariantId: id,
    variantCode: `ART-${String(id)}`,
    variantName: 'Articol',
    baseUomCode: 'BUC',
    onHand: '1',
    available: '1',
    lowestProjected: '0',
    minQty: '5',
    maxQty: '10',
    proposedQty: '9',
    neededDate: '2026-12-30',
  });
  const ROWS = '/api/inventory/reports/stock-below-min';
  const open = async (rows: unknown = [low(1), low(2)], answer: unknown = 1) => {
    const view = showScreen(<StockBelowMinPage />, {
      permissions: stockPermissions,
      reads: { '/api/inventory/warehouses': warehouses, [ROWS]: rows },
      writes: { '/api/inventory/replenishment-proposals': answer },
    });
    await screen.findByRole('checkbox', { name: 'ART-1' });
    await screen.findByRole('option', { name: 'G1 · Central' });
    await expectClean();
    return view;
  };
  const check = (name: string) => fireEvent.click(screen.getByRole('checkbox', { name }));
  const send = (count: number) => t('inv.sr.replenishSend', { count });

  it('bifele rămân nesalvate până la trimiterea reușită', async () => {
    await open();
    check('ART-2');
    await expectSaveCycle(() => press(send(1)));
    expect(writes.at(-1)?.body).toEqual({ lines: [{ warehouseId: 1, itemVariantId: 2, qty: '9', neededDate: '2026-12-30' }] });
    expect(notify).toHaveBeenCalledWith(t('inv.sr.replenishSent', { count: 1 }));
    expect(button(send(0))).toBeDisabled();
  });

  it('pleacă numai rândurile bifate, iar tabelul n-are numere: refuzul numește articolul și gestiunea (R260)', async () => {
    await open([low(1), { ...low(2), warehouseCode: 'G2' }], refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea: valoarea trebuie să fie mai mare decât 0.' }));
    check('ART-2');
    press(send(1));
    expect(await screen.findByText(/ART-2, G2: Cantitatea: valoarea trebuie să fie mai mare decât 0\./)).toBeInTheDocument();
  });

  it('gestiunea și orizontul întreabă cât există bife; fără ele, se aplică pe loc', async () => {
    await open();
    check(t('inv.sr.selectAll'));
    await expectDirty();
    type(field('inv.col.warehouse'), '1');
    await answerLeave(false);
    expect(field('inv.col.warehouse')).toHaveValue('');
    type(field('inv.sr.horizon'), '30');
    await answerLeave(false);
    expect(field('inv.sr.horizon')).toHaveValue('14');
    expect(screen.getByRole('checkbox', { name: 'ART-1' })).toBeChecked();
    type(field('inv.sr.horizon'), '30');
    await answerLeave(true);
    await waitFor(() => expect(field('inv.sr.horizon')).toHaveValue('30'));
    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'ART-1' })).not.toBeChecked());
    await expectClean();
    type(field('inv.sr.horizon'), '3');
    expect(field('inv.sr.horizon')).toHaveValue('3');
    noQuestion();
  });

  it('cât se citesc rândurile altui filtru, cele vechi nu se pot bifa', async () => {
    const { gate, open: release } = held();
    await open((init: { params: { query: { Days: number } } }) => (init.params.query.Days === 14 ? [low(1), low(2)] : gate.then(() => [low(2), low(3)])));
    type(field('inv.sr.horizon'), '30');
    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'ART-1' })).toBeDisabled());
    expect(screen.getByRole('checkbox', { name: t('inv.sr.selectAll') })).toBeDisabled();
    await release();
    expect(await screen.findByRole('checkbox', { name: 'ART-3' })).toBeEnabled();
  });

  it('rândul ieșit din raport nu mai e bifat', async () => {
    const { client } = await open();
    check('ART-1');
    await expectDirty();
    changeReads({ [ROWS]: [low(2)] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'ART-1' })).toBeNull());
    await expectClean();
    expect(button(send(0))).toBeDisabled();
  });
});

describe('vechimea stocului', () => {
  it('propunerile de depreciere care nu s-au putut citi se văd ca eroare', async () => {
    showScreen(<StockAgingPage />, {
      permissions: ['Inv.Report.ViewValue'],
      reads: {
        '/api/inventory/reports/stock-aging': { atDate: '2026-12-25', noMovementDays: 180, buckets: [], rows: [] },
        '/api/inventory/depreciation-proposals': down,
      },
    });
    expect(await screen.findByText('Fără rețea', { exact: false })).toBeInTheDocument();
    expect(screen.queryByText(t('inv.sr.propNone'))).toBeNull();
  });
});

describe('drepturile rezervărilor', () => {
  it('fiecare acțiune a rezervării are dreptul ei', async () => {
    await expectStockGates(
      async () => {
        showScreen(<ReservationsPage />, {
          permissions: stockPermissions,
          at: '/?id=1',
          reads: { '/api/inventory/warehouses': warehouses, [LIST]: [reservation(1)], [DETAIL]: { reservation: reservation(1), log: [] } },
        });
        await screen.findByRole('heading', { name: /CV 1/ });
      },
      {
        [t('inv.res.newManual')]: 'Reservation.Manual',
        [t('inv.res.extend')]: 'Reservation.Extend',
        [t('inv.res.priority')]: 'Reservation.Priority',
        [t('inv.res.allocate')]: 'Reservation.AllocateManual',
        [t('inv.res.takeOver')]: 'Reservation.Override',
        [t('inv.res.cancelReason')]: 'Reservation.Manual',
        [t('inv.res.cancel')]: 'Reservation.Manual',
      },
    );
  });

  it('cererile în așteptare și preluarea', async () => {
    await expectStockGates(
      async () => {
        showScreen(<WaitingRequestsPage />, { permissions: stockPermissions, reads: { [LIST]: [reservation(1)] } });
        await screen.findByText('CV 1');
      },
      { [t('inv.res.allocate')]: 'Reservation.AllocateManual' },
    );
    await expectStockGates(
      async () => {
        showScreen(<TakeOverPage />, {
          permissions: stockPermissions,
          path: '/preluare',
          at: '/preluare?target=1',
          reads: { [DETAIL]: { reservation: reservation(1), log: [] }, [LIST]: [reservation(7, { qtyReserved: '4' })] },
        });
        fireEvent.click(await screen.findByRole('radio', { name: 'CV 7' }));
      },
      { [t('inv.take.submit')]: 'Reservation.Override' },
    );
  });
});
