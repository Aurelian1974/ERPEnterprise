import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { expectStockGates, stockPermissions } from '../testing/stockRights';
import { CostRecalcPage } from './CostRecalcPage';
import { LotsPage } from './LotsPage';
import { LotTracePage } from './LotTracePage';
import { ReceiptsPage } from './ReceiptsPage';
import { RetailDischargePage } from './RetailDischargePage';

// Loturile, notele de primire și acțiunile fără formular din Stocuri (UI-18, R236-4).

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
// Lista Syncfusion nu se poate folosi în jsdom; aici e numai filtru.
vi.mock('./LotPickers', async (original) => ({ ...(await original<object>()), VariantPicker: () => null }));

beforeEach(() => notify.mockReset());
afterEach(() => unsavedChanges.clear());

const INV = '/api/inventory';
const type = (label: string, value: string) => {
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
};
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const calls = () => writes.map((w) => w.call);
const broken = () => {
  throw new ApiError(400, { detail: 'Citirea a eșuat.' });
};
const wasNotified = (text: string) => waitFor(() => expect(notify).toHaveBeenLastCalledWith(text));

const lot = {
  lotId: 1,
  itemVariantId: 50,
  variantCode: 'V50',
  variantName: 'Ciment',
  lotCode: 'L1',
  ckuCode: 'CKU-L1',
  ckuUid: 'u',
  supplierLotCode: 'F1',
  productionDate: '2026-01-01',
  expiryDate: '2027-01-01',
  expiryKind: 1,
  status: 2,
  isTechnical: false,
  history: [],
  stock: [],
  rowVersion: 'A',
};
const item = (id: number, warehouseId = 1) => ({
  ...lot,
  lotId: id,
  lotCode: `L${id}`,
  warehouseId,
  warehouseCode: `G${warehouseId}`,
  qtyOnHand: '5',
  daysLeft: 300,
});
const card = `${INV}/lots/{id}`;
const status = `${INV}/lots/{id}/status`;

describe('fișa lotului', () => {
  const open = async (more: object = {}, answers: Readonly<Record<string, unknown>> = {}) => {
    const byId = (init: { params: { path: { id: number } } }) => ({ ...lot, lotId: init.params.path.id, lotCode: `L${init.params.path.id}`, ...more });
    showScreen(<LotsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/lots`]: [item(1), item(1, 2), item(2)], [card]: byId, [`${INV}/warehouses`]: { warehouses: [] } },
      writes: answers,
    });
    fireEvent.click(await screen.findByText(/V50 · G1 .*/, { selector: 'tr:first-child *' }));
    await screen.findByRole('heading', { level: 2, name: /^L1 / });
    await expectClean();
  };
  const supplierLot = () => screen.getByLabelText(t('inv.lot.supplierLot'));
  /** Răspunsul unei scrieri, urmat de versiunea B la recitire. */
  const saved = (more: object) => () => {
    changeReads({ [card]: { ...lot, ...more, rowVersion: 'B' } });
    return { id: 1, rowVersion: 'B' };
  };

  it.each([
    ['inv.lot.supplierLot', 'F2'],
    ['inv.lot.production', '2026-02-01'],
    ['inv.lot.expiry', '2027-02-01'],
  ] as const)('%s intră în gardă', async (label, value) => {
    await open();
    // Etichetele datelor sunt în <label>; câmpul de dată din harness are propriul aria-label.
    type(t(label), value);
    await expectDirty();
  });

  it('motivul singur nu cere confirmare', async () => {
    await open();
    type(t('inv.lot.reason'), 'Verificat');
    await settled();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('atributele se încheie numai cu salvarea reușită; cu recitirea picată, ce se scrie după e din nou păzit', async () => {
    const stored = () => {
      changeReads({ [card]: broken });
      return { id: 1, rowVersion: 'B' };
    };
    await open({}, { [card]: stored });
    type(t('inv.lot.supplierLot'), 'F2');
    type(t('inv.lot.reason'), 'Corecție');
    await expectSaveCycle(() => press(t('inv.lot.saveAttributes')));
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${card}`, body: { supplierLotCode: 'F2', reason: 'Corecție', rowVersion: 'A' } });
    await wasNotified(t('common.saved'));
    expect(screen.getByLabelText(t('inv.lot.reason'))).toHaveValue('');
    type(t('inv.lot.supplierLot'), 'F3');
    await expectDirty();
  });

  it('alt lot întreabă; același lot din altă gestiune nu face nimic', async () => {
    await open();
    type(t('inv.lot.supplierLot'), 'F2');
    await expectDirty();
    const rows = within(screen.getByRole('region', { name: t('menu.lots') })).getAllByRole('row');
    fireEvent.click(rows[1] as HTMLElement);
    noQuestion();
    fireEvent.click(rows[2] as HTMLElement);
    await answerLeave(false);
    expect(supplierLot()).toHaveValue('F2');
    fireEvent.click(rows[2] as HTMLElement);
    await answerLeave(true);
    await screen.findByRole('heading', { level: 2, name: /^L2 / });
    await expectClean();
    expect(supplierLot()).toHaveValue('F1');
  });

  it.each([
    ['blocarea', 'inv.lot.block', 3],
    ['eliberarea', 'inv.lot.release', 1],
  ] as const)('%s întreabă de atributele nesalvate', async (_name, button, toStatus) => {
    await open({}, { [status]: saved({ status: toStatus }) });
    type(t('inv.lot.supplierLot'), 'F2');
    type(t('inv.lot.reason'), 'Verificat');
    await expectDirty();
    press(t(button));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(supplierLot()).toHaveValue('F2');
    press(t(button));
    await answerLeave(true);
    await waitFor(() => expect(writes).toMatchObject([{ call: `POST ${status}`, body: { toStatus, reason: 'Verificat', rowVersion: 'A' } }]));
    await waitFor(() => expect(supplierLot()).toHaveValue('F1'));
    await expectClean();
  });

  it('schimbarea stării refuzată după „Renunț” lasă atributele pe ecran, păzite', async () => {
    await open();
    type(t('inv.lot.supplierLot'), 'F2');
    await expectDirty();
    failWrites(true);
    press(t('inv.lot.release'));
    await answerLeave(true);
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Refuzat de server.', 'error'));
    expect(supplierLot()).toHaveValue('F2');
    await expectDirty();
  });

  it('lotul tehnic nu are gardă', async () => {
    await open({ isTechnical: true });
    type(t('inv.lot.supplierLot'), 'F2');
    await settled();
    expect(unsavedChanges.any()).toBe(false);
  });
});

describe('notele de primire', () => {
  const shipment = (id: number) => ({
    id,
    npDocumentId: id,
    npNumber: `NP${id}`,
    fromWarehouseCode: 'A',
    toWarehouseCode: 'B',
    shippedDate: '2026-12-01',
    status: 1,
    ageDays: 2,
    draftReceiptId: null as number | null,
    canReceive: true,
  });
  const detail = `${INV}/documents/{id}`;
  const create = `${INV}/transit-shipments/{id}/receipt`;
  const receipt = (id: number, more: object = {}) => ({
    id,
    number: `R${id}`,
    status: 1,
    lines: [{ id: 5, variantCode: 'V50', itemName: 'Ciment', qtyBase: '10', receivedQtyBase: '10', differenceResolution: null }],
    rowVersion: 'A',
    ...more,
  });
  const receive = (index: number) => fireEvent.click(screen.getAllByRole('button', { name: t('inv.receipts.receive') })[index] as HTMLElement);
  const received = () => screen.getByLabelText(t('inv.receipts.received'));
  const open = async (answers: Readonly<Record<string, unknown>> = {}) => {
    let next = 20;
    const byId = (init: { params: { path: { id: number } } }) => receipt(init.params.path.id);
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [shipment(1), shipment(2)], [detail]: byId },
      writes: { [create]: () => ({ id: ++next, rowVersion: 'A' }), ...answers },
    });
    await screen.findByText('NP1');
    receive(0);
    await screen.findByRole('heading', { level: 2, name: /^NR R21 / });
    await settled();
    await expectClean();
  };

  it('un dublu clic pe „Primește” creează o singură notă', async () => {
    const { gate, open: release } = held();
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [shipment(1)], [detail]: receipt(900) },
      writes: { [create]: () => gate },
    });
    await screen.findByText('NP1');
    receive(0);
    receive(0);
    await expectLockedUntil(release);
    await screen.findByRole('heading', { level: 2, name: /^NR R900 / });
    expect(calls()).toEqual([`POST ${create}`]);
  });

  it('cine a predat vede expediția, dar o primește numai cine are dreptul pe gestiunea care primește (R247)', async () => {
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), canReceive: false }, shipment(2)] },
    });
    const row = async (note: string) => within((await screen.findByText(note)).closest('tr') as HTMLElement);
    expect((await row('NP1')).queryByRole('button')).toBeNull();
    expect((await row('NP2')).getByRole('button', { name: t('inv.receipts.receive') })).toBeEnabled();
  });

  it('nota începută se redeschide din expediția ei, cu întrebare numai peste cantități nesalvate (R240)', async () => {
    const byId = (init: { params: { path: { id: number } } }) => receipt(init.params.path.id);
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }, { ...shipment(2), draftReceiptId: 32 }, shipment(3)], [detail]: byId },
    });
    await screen.findByText('NP1');
    const reopen = (index: number) => fireEvent.click(screen.getAllByRole('button', { name: t('inv.receipts.continue') })[index] as HTMLElement);
    expect(screen.getAllByRole('button', { name: t('inv.receipts.receive') })).toHaveLength(1);
    reopen(0);
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    reopen(0);
    noQuestion();
    reopen(1);
    await answerLeave(false);
    expect(received()).toHaveValue('8');
    reopen(1);
    await answerLeave(true);
    await screen.findByRole('heading', { level: 2, name: /^NR R32 / });
    await expectClean();
    expect(writes).toEqual([]);
  });

  it('ciorna anulată se închide, cu întrebare peste cantitățile nesalvate, iar expediția se poate primi din nou (R240)', async () => {
    const cancelled = () => {
      changeReads({ [`${INV}/transit-shipments`]: [shipment(1)], [detail]: receipt(31, { status: 4, rowVersion: 'B' }) });
      return { id: 31, rowVersion: 'B' };
    };
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31) },
      writes: { [`${INV}/documents/{id}/cancel`]: cancelled },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    press(t('inv.doc.cancel'));
    await answerLeave(false);
    expect(received()).toHaveValue('8');
    expect(writes).toEqual([]);
    press(t('inv.doc.cancel'));
    await answerLeave(true);
    await screen.findByText(t('inv.receipts.select'));
    await screen.findByRole('button', { name: t('inv.receipts.receive') });
    expect(writes).toEqual([{ call: `POST ${INV}/documents/{id}/cancel`, body: { rowVersion: 'A' } }]);
  });

  it('nota anulată între timp, odată cu stornarea notei de predare, nu trece drept validată (R240)', async () => {
    const { client } = showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31) },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    changeReads({ [detail]: receipt(31, { status: 4, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.getByRole('heading', { level: 2 })).toHaveTextContent(t('inv.status.cancelled'));
    expect(received()).toBeDisabled();
    expect(screen.queryByRole('button', { name: t('inv.doc.cancel') })).toBeNull();
  });

  it('expediția primită arată pe loc nota ei în ciornă, nu încă o primire (R240)', async () => {
    const created = () => {
      changeReads({ [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 21 }] });
      return { id: 21, rowVersion: 'A' };
    };
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [shipment(1)], [detail]: receipt(21) },
      writes: { [create]: created },
    });
    await screen.findByText('NP1');
    receive(0);
    await screen.findByRole('button', { name: t('inv.receipts.continue') });
    expect(screen.queryByRole('button', { name: t('inv.receipts.receive') })).toBeNull();
  });

  it('„Primește” refuzat, fiindcă un coleg a început nota între timp, arată „Continuă nota” (R240)', async () => {
    const refused = () => {
      changeReads({ [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 44 }] });
      throw new ApiError(409, { detail: 'Expediția are deja o notă în lucru.' });
    };
    showScreen(<ReceiptsPage />, { permissions: stockPermissions, reads: { [`${INV}/transit-shipments`]: [shipment(1)] }, writes: { [create]: refused } });
    await screen.findByText('NP1');
    receive(0);
    await screen.findByRole('button', { name: t('inv.receipts.continue') });
    expect(screen.queryByRole('button', { name: t('inv.receipts.receive') })).toBeNull();
    expect(screen.getByText(t('inv.receipts.select'))).toBeInTheDocument();
  });

  it('nota anulată de un coleg, redeschisă din lista veche, se arată anulată, iar expediția se poate primi din nou (R240)', async () => {
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31, { status: 4, rowVersion: 'B' }) },
    });
    const again = await screen.findByRole('button', { name: t('inv.receipts.continue') });
    changeReads({ [`${INV}/transit-shipments`]: [shipment(1)] });
    fireEvent.click(again);
    await screen.findByRole('button', { name: t('inv.receipts.receive') });
    expect(await screen.findByRole('heading', { level: 2 })).toHaveTextContent(t('inv.status.cancelled'));
    expect(screen.queryByRole('button', { name: t('inv.receipts.continue') })).toBeNull();
  });

  it.each([
    ['salvarea', 'common.save', `${detail}/receipt`],
    ['anularea', 'inv.doc.cancel', `${INV}/documents/{id}/cancel`],
  ] as const)('%s refuzată, fiindcă un coleg a anulat nota, arată din nou „Primește” (R240)', async (_, button, call) => {
    const refused = () => {
      changeReads({ [`${INV}/transit-shipments`]: [shipment(1)] });
      throw new ApiError(409, { detail: 'Documentul a fost modificat între timp.' });
    };
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31) },
      writes: { [call]: refused },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    await settled();
    press(t(button));
    await screen.findByRole('button', { name: t('inv.receipts.receive') });
    expect(screen.queryByRole('button', { name: t('inv.receipts.continue') })).toBeNull();
  });

  /** Nota în ciornă, deschisă din „Continuă nota”; anularea răspunde ce spune testul. */
  const openDraft = async (cancelled: () => unknown) => {
    showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31) },
      writes: { [`${INV}/documents/{id}/cancel`]: cancelled },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    await settled();
  };

  it('anularea refuzată, fiindcă un coleg a salvat cantitățile, reia de la versiunea lui', async () => {
    let refused = true;
    await openDraft(() => {
      if (!refused) return { id: 31, rowVersion: 'C' };
      changeReads({ [detail]: receipt(31, { rowVersion: 'B', lines: [{ ...receipt(31).lines[0], receivedQtyBase: '6' }] }) });
      throw new ApiError(409, { detail: 'Documentul a fost modificat între timp.' });
    });
    press(t('inv.doc.cancel'));
    await waitFor(() => expect(received()).toHaveValue('6'));
    await settled();
    refused = false;
    press(t('inv.doc.cancel'));
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { rowVersion: 'B' }]));
    await wasNotified(t('inv.receipts.cancelled'));
  });

  it('fără răspuns de la server, eroarea se arată imediat, fără să aștepte recitirea', async () => {
    const { gate, open: answerReads } = held();
    await openDraft(() => {
      changeReads({ [`${INV}/transit-shipments`]: () => gate.then(() => [shipment(1)]), [detail]: () => gate.then(() => receipt(31)) });
      throw new ApiError(503, { detail: 'Serverul nu răspunde.' });
    });
    press(t('inv.doc.cancel'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Serverul nu răspunde.', 'error'));
    await settled();
    await answerReads();
    await screen.findByRole('button', { name: t('inv.receipts.receive') });
  });

  it('validarea rămasă fără răspuns: cantitatea scrisă după eroare nu se pierde la recitirea sosită târziu', async () => {
    const { gate, open: answerReads } = held();
    const saved = () => receipt(21, { rowVersion: 'B', lines: [{ ...receipt(21).lines[0], receivedQtyBase: '8', differenceResolution: 1 }] });
    await open({
      [`${detail}/receipt`]: { id: 21, rowVersion: 'B' },
      [`${detail}/validate`]: () => {
        changeReads({ [detail]: () => gate.then(saved) });
        throw new ApiError(503, { detail: 'Serverul nu răspunde.' });
      },
    });
    type(t('inv.receipts.received'), '8');
    type(t('inv.receipts.resolution'), '1');
    press(t('inv.doc.validate'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Serverul nu răspunde.', 'error'));
    await settled();
    await expectClean();
    type(t('inv.receipts.received'), '7');
    await answerReads();
    await settled();
    expect(received()).toHaveValue('7');
    await expectDirty();
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `PUT ${detail}/receipt`, body: { rowVersion: 'B', lines: [{ receivedQtyBase: '7' }] } }));
  });

  it('cantitatea salvată de un coleg pe aceeași linie nu se suprascrie: ce s-a scris aici rămâne, iar salvarea pleacă cu versiunea veche', async () => {
    const byColleague = (id: number) => receipt(id, { rowVersion: 'B', lines: [{ ...receipt(id).lines[0], receivedQtyBase: '6' }] });
    const { client } = showScreen(<ReceiptsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/transit-shipments`]: [{ ...shipment(1), draftReceiptId: 31 }], [detail]: receipt(31) },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R31 / });
    type(t('inv.receipts.received'), '8');
    changeReads({ [detail]: byColleague(31) });
    await rereadAll(client);
    expect(received()).toHaveValue('8');
    failWrites(true);
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'A' }));
    await settled();
    expect(received()).toHaveValue('8');
    failWrites(false);
    type(t('inv.receipts.received'), '6');
    await expectClean();
  });

  it('cantitatea și rezolvarea se încheie numai cu salvarea reușită; după ea și cu recitirea picată, ce se scrie e din nou păzit', async () => {
    const stored = () => {
      changeReads({ [detail]: broken });
      return { id: 21, rowVersion: 'B' };
    };
    await open({ [`${detail}/receipt`]: stored });
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    type(t('inv.receipts.received'), '10');
    await expectClean();
    type(t('inv.receipts.received'), '8');
    type(t('inv.receipts.resolution'), '1');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)).toMatchObject({
      call: `PUT ${detail}/receipt`,
      body: { lines: [{ lineId: 5, receivedQtyBase: '8', resolution: 1 }], rowVersion: 'A' },
    });
    await wasNotified(t('common.saved'));
    type(t('inv.receipts.received'), '7');
    await expectDirty();
  });

  it('validarea salvează cantitățile fără întrebare; refuzată, ele rămân salvate, iar a doua încercare pleacă de la versiunea lor', async () => {
    let refused = true;
    const validated = () => {
      if (refused) {
        changeReads({
          [detail]: receipt(21, { rowVersion: 'B', lines: [{ ...receipt(21).lines[0], receivedQtyBase: '8' }] }),
        });
        throw new ApiError(400, { detail: 'Date greșite.', errors: { Lines: ['Alegeți rezolvarea diferenței.'] } });
      }
      changeReads({ [detail]: receipt(21, { status: 2, rowVersion: 'C' }) });
      return { id: 21, rowVersion: 'C' };
    };
    await open({ [`${detail}/receipt`]: { id: 21, rowVersion: 'B' }, [`${detail}/validate`]: validated });
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    press(t('inv.doc.validate'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Alegeți rezolvarea diferenței.', 'error'));
    await settled();
    noQuestion();
    expect(received()).toHaveValue('8');
    await expectClean();
    expect(writes.at(-1)).toMatchObject({ call: `POST ${detail}/validate`, body: { rowVersion: 'B' } });
    refused = false;
    press(t('inv.doc.validate'));
    await waitFor(() => expect(writes.at(-2)).toMatchObject({ call: `PUT ${detail}/receipt`, body: { rowVersion: 'B' } }));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('inv.doc.validate') })).toBeNull());
    await expectClean();
    type(t('inv.receipts.received'), '7');
    await settled();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('validarea reușită încheie modificările și cu recitirea picată', async () => {
    const validated = () => {
      changeReads({ [detail]: broken });
      return { id: 21, rowVersion: 'C' };
    };
    await open({ [`${detail}/receipt`]: { id: 21, rowVersion: 'B' }, [`${detail}/validate`]: validated });
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    press(t('inv.doc.validate'));
    await wasNotified(t('common.saved'));
    await expectClean();
  });

  it('altă expediție întreabă; „Rămân” nu creează nota, iar refuzul serverului lasă cantitățile pe ecran, păzite', async () => {
    await open();
    writes.length = 0;
    type(t('inv.receipts.received'), '8');
    await expectDirty();
    receive(1);
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(received()).toHaveValue('8');
    failWrites(true);
    receive(1);
    await answerLeave(true);
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Refuzat de server.', 'error'));
    expect(received()).toHaveValue('8');
    await expectDirty();
    failWrites(false);
    await settled();
    receive(1);
    await answerLeave(true);
    await screen.findByRole('heading', { level: 2, name: /^NR R22 / });
    await expectClean();
    expect(received()).toHaveValue('10');
  });
});

describe('scrierile fără formular', () => {
  it('retragerea pornită din trasabilitate se creează o singură dată și se deschide', async () => {
    const { gate, open } = held();
    const { router } = showScreen(<LotTracePage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/lots/{id}/trace`]: { lotId: 1, ckuCode: 'CKU-L1', forward: [], back: [], stockNow: [] } },
      at: '/?lot=1',
      writes: { [`${INV}/recalls`]: () => gate },
    });
    const start = await screen.findByRole('button', { name: t('inv.trace.startRecall') });
    fireEvent.click(start);
    fireEvent.click(start);
    await expectLockedUntil(open);
    await waitFor(() => expect(router.state.location).toMatchObject({ pathname: '/stocuri/retrageri', search: '?id=900' }));
    expect(writes).toMatchObject([{ call: `POST ${INV}/recalls`, body: { id: null, lotIds: [1], sourceKind: 2 } }]);
    await wasNotified(t('common.saved'));
  });

  it('retragerea refuzată rămâne pe ecran și spune de ce', async () => {
    const { router } = showScreen(<LotTracePage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/lots/{id}/trace`]: { lotId: 1, ckuCode: 'CKU-L1', forward: [], back: [], stockNow: [] } },
      at: '/?lot=1',
    });
    failWrites(true);
    fireEvent.click(await screen.findByRole('button', { name: t('inv.trace.startRecall') }));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Refuzat de server.', 'error'));
    expect(router.state.location.pathname).toBe('/');
  });

  it('recalcularea costului ține ecranul blocat până la recitire și spune câte mișcări s-au schimbat', async () => {
    const { gate, open } = held();
    const queue = [
      {
        warehouseId: 1,
        warehouseCode: 'MAG',
        depotId: null,
        itemVariantId: 50,
        variantCode: 'V50',
        lotId: null,
        fromDate: '2026-12-01',
        enqueuedAt: '2026-12-01T10:00:00',
      },
    ];
    showScreen(<CostRecalcPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/cost-recalc-queue`]: queue },
      writes: { [`${INV}/cost-recalc`]: () => gate.then(() => 3) },
    });
    const run = await screen.findByRole('button', { name: t('inv.recalc.run') });
    changeReads({ [`${INV}/cost-recalc-queue`]: [] });
    fireEvent.click(run);
    fireEvent.click(run);
    await expectLockedUntil(open);
    expect(calls()).toEqual([`POST ${INV}/cost-recalc`]);
    await wasNotified(t('inv.recalc.done', { count: 3 }));
    expect(await screen.findByText(t('inv.recalc.empty'))).toBeInTheDocument();
  });

  const discharge = { id: 1, number: '1', periodStart: '2026-01-01', k: '0.1', markup: '1.00', salesVat: '1.00' };
  const store = { id: 1, code: 'MAG', name: 'Magazin', isActive: true, kind: 1, valuationBasis: 2 };
  const reads = { [`${INV}/warehouses`]: { warehouses: [store] }, [`${INV}/retail-discharges/simulate`]: discharge };

  it('descărcarea la preț cu amănuntul se validează o singură dată', async () => {
    const { gate, open } = held();
    showScreen(<RetailDischargePage />, { permissions: stockPermissions, reads, writes: { [`${INV}/retail-discharges`]: () => gate } });
    const validate = await screen.findByRole('button', { name: t('inv.doc.validate') });
    changeReads({ [`${INV}/retail-discharges`]: [{ ...discharge, periodStart: `${screen.getByLabelText<HTMLInputElement>(t('inv.da.month')).value}-01` }] });
    fireEvent.click(validate);
    fireEvent.click(validate);
    await expectLockedUntil(open);
    expect(calls()).toEqual([`POST ${INV}/retail-discharges`]);
    await wasNotified(t('common.saved'));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('inv.doc.validate') })).toBeNull());
  });

  it.each(['warehouses', 'retail-discharges'])('descărcarea: eroarea citirii „%s” se vede', async (path) => {
    showScreen(<RetailDischargePage />, { permissions: stockPermissions, reads: { ...reads, [`${INV}/${path}`]: broken } });
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
    expect(screen.queryByText(t('inv.da.noStores'))).toBeNull();
  });
});

describe('drepturile pe loturi și expediții', () => {
  const openLot = (patch: object) => async () => {
    showScreen(<LotsPage />, {
      permissions: stockPermissions,
      reads: { [`${INV}/lots`]: [item(1)], [card]: { ...lot, ...patch }, [`${INV}/warehouses`]: { warehouses: [] } },
    });
    fireEvent.click(await screen.findByText(/V50 · G1 .*/, { selector: 'tr:first-child *' }));
    await screen.findByRole('heading', { level: 2, name: /^L1 / });
  };

  // Ca pe server: din carantină orice schimbare cere dreptul de eliberare, din celelalte stări pe cel de blocare.
  it.each([
    ['în carantină', 2, { 'inv.lot.block': 'Lot.Release', 'inv.lot.release': 'Lot.Release' }],
    ['disponibil', 1, { 'inv.lot.block': 'Lot.Block' }],
    ['blocat', 3, { 'inv.lot.unblock': 'Lot.Block' }],
  ] as const)('lotul %s: atributele și starea au drepturi diferite', async (_name, value, actions) => {
    await expectStockGates(openLot({ status: value }), {
      [t('inv.lot.supplierLot')]: 'Lot.Edit',
      ...Object.fromEntries(Object.entries(actions).map(([label, right]) => [t(label as keyof typeof actions), right])),
    });
  });

  const sent = { npDocumentId: 1, fromWarehouseCode: 'A', toWarehouseCode: 'B', shippedDate: '2026-12-01', status: 1, ageDays: 2, canReceive: true };
  const shipments = [
    { ...sent, id: 1, npNumber: 'NP1', draftReceiptId: 21 },
    { ...sent, id: 2, npNumber: 'NP2', draftReceiptId: null },
  ];
  const note = {
    id: 21,
    number: 'R21',
    status: 1,
    lines: [{ id: 5, variantCode: 'V50', itemName: 'Ciment', qtyBase: '10', receivedQtyBase: '10', differenceResolution: null }],
    rowVersion: 'A',
  };
  const openNote = async (permissions: readonly string[] = stockPermissions) => {
    showScreen(<ReceiptsPage />, {
      permissions,
      reads: { [`${INV}/transit-shipments`]: shipments, [`${INV}/documents/{id}`]: note },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('inv.receipts.continue') }));
    await screen.findByRole('heading', { level: 2, name: /^NR R21 / });
  };

  it('nota de primire: editarea și validarea apar fiecare cu dreptul ei', async () => {
    await expectStockGates(openNote, {
      [t('inv.receipts.received')]: 'Transfer.Edit',
      [t('common.save')]: 'Transfer.Edit',
      [t('inv.doc.cancel')]: 'Transfer.Edit',
      [t('inv.doc.validate')]: 'Transfer.Validate',
    });
  });

  it('fără dreptul de editare, nota se validează așa cum e salvată', async () => {
    await openNote(['Inv.Transfer.Validate']);
    press(t('inv.doc.validate'));
    await waitFor(() => expect(writes).toMatchObject([{ call: `POST ${INV}/documents/{id}/validate`, body: { rowVersion: 'A' } }]));
  });

  it('retragerea din trasabilitate, recalcularea și descărcarea au fiecare dreptul lor', async () => {
    const trace = { lotId: 1, ckuCode: 'CKU-L1', forward: [], back: [], stockNow: [] };
    await expectStockGates(
      async () => {
        showScreen(<LotTracePage />, { permissions: stockPermissions, reads: { [`${INV}/lots/{id}/trace`]: trace }, at: '/?lot=1' });
        await screen.findByText('CKU-L1', { exact: false });
      },
      { [t('inv.trace.startRecall')]: 'Recall.Edit' },
    );
    const queued = { warehouseId: 1, warehouseCode: 'MAG', itemVariantId: 50, variantCode: 'V50', fromDate: '2026-12-01', enqueuedAt: '2026-12-01T10:00:00' };
    await expectStockGates(
      async () => {
        showScreen(<CostRecalcPage />, { permissions: stockPermissions, reads: { [`${INV}/cost-recalc-queue`]: [queued] } });
        await screen.findByText('V50');
      },
      { [t('inv.recalc.run')]: 'Cost.Recalculate' },
    );
    const store = { id: 1, code: 'MAG', name: 'Magazin', isActive: true, kind: 1, valuationBasis: 2 };
    await expectStockGates(
      async () => {
        const discharge = { id: 1, number: '1', periodStart: '2026-01-01', k: '0.1', markup: '1.00', salesVat: '1.00' };
        const { client } = showScreen(<RetailDischargePage />, {
          permissions: stockPermissions,
          reads: { [`${INV}/warehouses`]: { warehouses: [store] }, [`${INV}/retail-discharges/simulate`]: discharge },
        });
        await screen.findByRole('option', { name: /Magazin/ });
        await waitFor(() => expect(client.isFetching()).toBe(0));
      },
      { [t('inv.doc.validate')]: 'RetailDischarge.Validate' },
    );
  });
});
