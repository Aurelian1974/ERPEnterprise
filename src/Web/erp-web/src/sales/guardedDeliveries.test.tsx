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
  failWrites,
  held,
  itemReads,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { ConsignmentPage, ConsignmentReportPage } from './ConsignmentPage';
import { DeliveryNotePage, NewDeliveryNotePage } from './DeliveryNotesPages';
import { DeliveryOrderPage } from './DeliveryOrdersPages';
import { DeliveryPlanPage, EditDeliveryPlanPage, NewDeliveryPlanPage } from './DeliveryPlansPages';
import { DeliverySettingsTab } from './DeliverySettingsTab';

// Avizele, dispozițiile, planurile, consignația și setările livrării nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../purchasing/DocumentTrailPanel', () => ({ DocumentTrailPanel: () => null }));
vi.mock('../inventory/LotPickers', () => ({
  PartnerPicker: ({ onChange }: { onChange: (p: { id: number; name: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 7, name: 'Client 7' })}>
      alege clientul
    </button>
  ),
  VariantPicker: ({ onChange }: { onChange: (v: { id: number; label: string; itemId: number }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 3, label: 'Articol 3', itemId: 30 })}>
      alege articolul
    </button>
  ),
  WarehouseSelect: () => null,
}));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const label = (name: string | RegExp) => screen.getByLabelText(name);
const calls = () => writes.map((w) => w.call);
/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};
const me = (...permissions: string[]) => ({ '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] } });
const warehouses = {
  '/api/inventory/warehouses': {
    warehouses: [
      { id: 2, code: 'DEP', name: 'Depozit', kind: 1, isActive: true, isBlocked: false, thirdPartyId: null },
      { id: 5, code: 'CSG1', name: 'La client 1', kind: 5, isActive: true, isBlocked: false, thirdPartyId: 7, thirdPartyName: 'Client 7' },
      { id: 6, code: 'CSG2', name: 'La client 2', kind: 5, isActive: true, isBlocked: false, thirdPartyId: 8, thirdPartyName: 'Client 8' },
    ],
  },
};
const reasons = {
  '/api/sales/nomenclatures/{kind}': [
    { id: 71, code: 'ST', name: 'Greșit', isActive: true, reasonKind: 7 },
    { id: 81, code: 'LIP', name: 'Lipsă', isActive: true, reasonKind: 8 },
  ],
};

describe('avizul nou', () => {
  const save = '/api/sales/delivery-notes';
  const open = () =>
    showScreen(<NewDeliveryNotePage />, {
      reads: { ...warehouses, ...itemReads },
      path: '/vanzari/avize/nou',
      at: '/vanzari/avize/nou?tx=4',
      writes: { [save]: { id: 900 } },
    });

  it('nu are modificări cât nu s-a scris nimic, oricâte redesenări ar fi', async () => {
    const { client, router } = open();
    await screen.findByRole('option', { name: /DEP/ });
    await act(() => client.invalidateQueries());
    press(t('common.save'));
    expect(await screen.findByText(t('sales.dn.err.lines'))).toBeInTheDocument();
    expect(unsavedChanges.any()).toBe(false);
    await act(() => router.navigate('/alt-ecran'));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('ține minte ce s-a scris până la salvarea reușită', async () => {
    const { router } = open();
    await screen.findByRole('option', { name: /DEP/ });
    type(label(t('sales.dn.vehicleNo')), 'B 01 ABC');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(label(t('sales.dn.vehicleNo'))).toHaveValue('B 01 ABC');
    fireEvent.click(screen.getByText('alege clientul'));
    press('alege articolul');
    type(label(new RegExp(t('sales.doc.warehouse'))), '2');
    type(label(t('sales.doc.col.qty')), '4');
    await waitFor(() => expect(label('UM')).toHaveValue('1'));
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('gestiunile necitite se văd ca eroare', async () => {
    showScreen(<NewDeliveryNotePage />, { reads: { ...itemReads, '/api/inventory/warehouses': unreachable }, path: '/', at: '/?tx=4' });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });
});

describe('fișa avizului', () => {
  const header = (patch: object = {}) => ({
    id: 12,
    number: 'AV-12',
    docDate: '2026-12-20',
    partnerName: 'Client 7',
    transactionCode: 'AV',
    status: 3,
    eTransportStatus: 1,
    isConsignment: false,
    isReversal: false,
    currencyCode: 'RON',
    vehicleNo: 'B 01 ABC',
    deliveryOrderId: null,
    rowVersion: 'A',
    ...patch,
  });
  const line = {
    id: 31,
    lineNo: 1,
    variantCode: 'ART',
    variantName: 'Articol',
    uomCode: 'BUC',
    qty: '5',
    qtyBase: '5',
    reversedQtyBase: '0',
    reversibleQtyBase: '5',
    invoicedQtyBase: '0',
    receivedQtyBase: null,
    discountPct: '0',
  };
  const rights = ['Edit', 'Validate', 'Confirm', 'Reverse'].map((x) => `Sales.DeliveryNote.${x}`);
  const open = async (patch: object = {}, answers: Record<string, unknown> = {}) => {
    const view = showScreen(<DeliveryNotePage />, {
      reads: {
        '/api/sales/delivery-notes/{id}': { header: header(patch), lines: [line], lots: [] },
        '/api/core/document-generation/transactions': [{ id: 4, code: 'AV-STO', isDefault: true }],
        ...reasons,
        ...me(...rights, 'Sales.ETransport.Manage'),
      },
      path: '/vanzari/avize/:id',
      at: '/vanzari/avize/12',
      writes: answers,
    });
    await screen.findByRole('button', { name: t('sales.dn.transport') });
    return view;
  };
  const vehicle = () => label(t('sales.dn.vehicleNo'));
  const typeVehicle = async () => {
    press(t('sales.dn.transport'));
    await expectClean();
    type(vehicle(), 'B 99 XYZ');
    await expectDirty();
  };

  it('transportul rămâne nesalvat până la răspunsul reușit; „Anulează” nu întreabă', async () => {
    await open();
    await typeVehicle();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
    await typeVehicle();
    await expectSaveCycle(() => press(t('common.save')));
    expect(screen.queryByLabelText(t('sales.dn.vehicleNo'))).toBeNull();
  });

  const NOTE = '/api/sales/delivery-notes/{id}';
  const noteRead = (patch: object) => ({ [NOTE]: { header: header(patch), lines: [line], lots: [] } });
  /** Transportul salvat, cu recitirea avizului eșuată: pe ecran rămâne avizul dinainte. */
  const saveUnread = async () => {
    const view = await open();
    await typeVehicle();
    changeReads({ [NOTE]: unreachable });
    press(t('common.save'));
    await waitFor(() => expect(screen.queryByLabelText(t('sales.dn.vehicleNo'))).toBeNull());
    await expectClean();
    return view;
  };
  const submitConfirm = () => {
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.dn.confirm') })[1] as HTMLElement);
  };

  it('după o salvare cu recitirea eșuată, confirmarea începută rămâne la recitirea reușită', async () => {
    const { client } = await saveUnread();
    press(t('sales.dn.confirm'));
    type(label(t('sales.dn.receivedBy')), 'Ion');
    changeReads(noteRead({ vehicleNo: 'B 99 XYZ', rowVersion: 'B' }));
    await rereadAll(client);
    expect(screen.getByText('B 99 XYZ')).toBeInTheDocument();
    expect(label(t('sales.dn.receivedBy'))).toHaveValue('Ion');
    await expectDirty();
    submitConfirm();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ receivedByName: 'Ion', rowVersion: 'B' }));
  });

  it('confirmarea trimisă înaintea recitirii pleacă cu versiunea întoarsă de salvare', async () => {
    await saveUnread();
    press(t('sales.dn.confirm'));
    submitConfirm();
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${NOTE}/confirm`, body: { rowVersion: 'NOU' } }));
  });

  it('transportul redeschis pe date vechi pleacă cu versiunea lor, ca să nu suprascrie propria salvare', async () => {
    const { client } = await saveUnread();
    press(t('sales.dn.transport'));
    expect(vehicle()).toHaveValue('B 01 ABC');
    type(label(t('sales.dn.driverName')), 'Vasile');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ vehicleNo: 'B 01 ABC', driverName: 'Vasile', rowVersion: 'A' });
    press(t('sales.dn.transport'));
    type(label(t('sales.dn.driverName')), 'Vasile');
    changeReads(noteRead({ vehicleNo: 'B 99 XYZ', rowVersion: 'B' }));
    await rereadAll(client);
    expect(vehicle()).toHaveValue('B 99 XYZ');
    expect(label(t('sales.dn.driverName'))).toHaveValue('Vasile');
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ vehicleNo: 'B 99 XYZ', driverName: 'Vasile', rowVersion: 'B' }));
  });

  it('eroarea unui card dispare când o acțiune din alt card schimbă avizul', async () => {
    await open();
    failWrites(true);
    press(t('sales.et.request'));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    failWrites(false);
    changeReads(noteRead({ status: 5, rowVersion: 'B' }));
    press(t('sales.dn.dispatch'));
    await waitFor(() => expect(screen.queryByText('Refuzat de server.')).toBeNull());
  });

  it('confirmarea: cine a primit și cantitățile', async () => {
    await open();
    press(t('sales.dn.confirm'));
    await expectClean();
    type(label(t('sales.dn.receivedBy')), 'Ion');
    await expectDirty();
    type(label(t('sales.dn.receivedBy')), '');
    await expectClean();
    type(label(t('sales.dn.col.received')), '4');
    type(label(t('sales.dn.col.reason')), '81');
    const [, submit] = screen.getAllByRole('button', { name: t('sales.dn.confirm') });
    await expectSaveCycle(() => {
      fireEvent.click(submit as HTMLElement);
    });
    expect(screen.queryByLabelText(t('sales.dn.receivedBy'))).toBeNull();
  });

  it('confirmarea refuzată numește articolul: formularul nu arată numere de linie (R260)', async () => {
    await open({}, { '/api/sales/delivery-notes/{id}/confirm': refusedRow({ 'lines[0].receivedQtyBase': 'Linia 1: Cantitatea: cel puțin 0.' }) });
    press(t('sales.dn.confirm'));
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.dn.confirm') })[1] as HTMLElement);
    expect(await screen.findByText('ART: Cantitatea: cel puțin 0.')).toBeInTheDocument();
  });

  it('stornarea: cantitatea rămâne la refuz, iar după reușită deschide avizul de stornare fără întrebare', async () => {
    const { router } = await open();
    press(t('sales.dn.reverse'));
    await expectClean();
    type(label(t('sales.dn.col.toReverse')), '3');
    await expectDirty();
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: '71' } });
    const [, submit] = screen.getAllByRole('button', { name: t('sales.dn.reverse') });
    await expectSaveCycle(() => {
      fireEvent.click(submit as HTMLElement);
    });
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/avize/900'));
    noQuestion();
  });

  it('UIT-ul introdus manual', async () => {
    await open();
    press(t('sales.et.manual'));
    await expectClean();
    type(label(new RegExp(`^${t('sales.et.uit')}`)), '4e123');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toMatchObject({ uit: '4E123' });
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });

  it('alt formular al fișei întreabă; același buton nu face nimic', async () => {
    await open();
    await typeVehicle();
    press(t('sales.dn.transport'));
    noQuestion();
    for (const other of [t('sales.dn.confirm'), t('sales.dn.reverse'), t('sales.et.manual')]) {
      press(other);
      await answerLeave(false);
      expect(vehicle()).toHaveValue('B 99 XYZ');
    }
    press(t('sales.et.manual'));
    await answerLeave(true);
    expect(await screen.findByRole('button', { name: t('common.save') })).toBeDisabled();
    expect(screen.queryByLabelText(t('sales.dn.vehicleNo'))).toBeNull();
    await expectClean();
  });

  it.each([
    { action: 'sales.dn.confirm', field: 'sales.dn.receivedBy', value: 'Ion' },
    { action: 'sales.dn.reverse', field: 'sales.dn.col.toReverse', value: '3' },
  ] as const)('$action început: alt formular întreabă de ce s-a scris', async ({ action, field, value }) => {
    await open();
    press(t(action));
    type(label(t(field)), value);
    await expectDirty();
    press(t('sales.dn.transport'));
    await answerLeave(false);
    expect(label(t(field))).toHaveValue(value);
    press(t('sales.dn.transport'));
    await answerLeave(true);
    await waitFor(() => expect(vehicle()).toBeInTheDocument());
    expect(screen.queryByLabelText(t(field))).toBeNull();
    await expectClean();
  });

  it.each([
    [t('sales.dn.dispatch'), 'dispatch', {}],
    [t('sales.et.request'), 'etransport/request', {}],
    [t('sales.dn.validate'), 'validate', { status: 1 }],
  ])('„%s” trimite avizul salvat, deci întreabă întâi', async (button, path, patch) => {
    await open(patch, { [`/api/sales/delivery-notes/{id}/${path}`]: { id: 12, warnings: [] } });
    if (path === 'etransport/request') expect(screen.getByRole('button', { name: button })).toBeInTheDocument();
    await typeVehicle();
    press(button);
    await answerLeave(false);
    expect(calls()).toEqual([]);
    expect(vehicle()).toHaveValue('B 99 XYZ');
    press(button);
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST /api/sales/delivery-notes/{id}/${path}`]));
    await expectClean();
  });

  it('ștergerea ciornei întreabă o singură dată și duce la listă', async () => {
    // Raspunsul vine dupa ce garda reanunta formularele ramase pe ecran, ca la un server adevarat.
    const { gate, open: release } = held();
    await open({ status: 1 }, { '/api/sales/delivery-notes/{id}/delete': () => gate });
    await typeVehicle();
    press(t('sales.doc.delete'));
    await answerLeave(false);
    expect(calls()).toEqual([]);
    press(t('sales.doc.delete'));
    await answerLeave(true);
    await expectLockedUntil(release);
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('o recitire eșuată nu ia formularul început', async () => {
    const { client } = await open();
    await typeVehicle();
    changeReads({ '/api/sales/delivery-notes/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(vehicle()).toHaveValue('B 99 XYZ');
    expect(await screen.findByText(t('app.reloadError'))).toBeInTheDocument();
  });
});

describe('dispoziția de livrare', () => {
  const PICK = '/api/sales/delivery-orders/{id}/pick';
  const pick = { id: 11, lineId: 1, lotId: 9, serialId: null, lotCode: 'L9', expiryDate: null, qtyProposed: '5', qtyPicked: null };
  const orderLine = {
    id: 1,
    lineNo: 1,
    partnerId: 7,
    partnerName: 'Client 7',
    variantCode: 'ART',
    variantName: 'Articol',
    qtyRequested: '5',
    qtyPicked: '0',
    salesOrderId: 3,
  };
  const order = (status: number, header: object = {}, pickPatch: object = {}, linePatch: object = {}) => ({
    header: { id: 40, number: 'DL-40', status, plannedDate: '2026-12-28', warehouseId: 2, transactionCode: 'DL', rowVersion: 'A', ...header },
    lines: [{ ...orderLine, ...linePatch }],
    picks: [{ ...pick, ...pickPatch }],
  });
  const open = async (status: number, answers: Record<string, unknown> = {}) => {
    const view = showScreen(<DeliveryOrderPage />, {
      reads: {
        '/api/sales/delivery-orders/{id}': order(status),
        ...warehouses,
        ...reasons,
        ...me('Sales.DeliveryOrder.Edit', 'Sales.DeliveryOrder.Pick', 'Sales.DeliveryOrder.Release'),
      },
      path: '/vanzari/dispozitii/:id',
      at: '/vanzari/dispozitii/40',
      writes: answers,
    });
    await screen.findByRole('button', { name: t(status === 1 ? 'sales.do.release' : 'sales.do.withdraw') });
    await expectClean();
    return view;
  };
  const picked = () => label(t('sales.do.col.picked'));

  it('cantitățile culese rămân nesalvate până la răspunsul reușit', async () => {
    await open(3);
    type(picked(), '4');
    await expectSaveCycle(() => press(t('sales.do.savePicks')));
    expect(calls()).toEqual([`POST ${PICK}`, `POST ${PICK}`]);
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'A' });
  });

  it('pregătirea refuzată spune numărul liniei din coloana „#” (R260)', async () => {
    const { client } = await open(3, { [PICK]: refusedRow({ 'lines[0].qtyPicked': 'Linia 1: Cantitatea: cel puțin 0.' }) });
    changeReads({ '/api/sales/delivery-orders/{id}': order(3, {}, {}, { lineNo: 4 }) });
    await rereadAll(client);
    type(picked(), '4');
    press(t('sales.do.savePicks'));
    expect(await screen.findByText('Linia 4: Cantitatea: cel puțin 0.')).toBeInTheDocument();
  });

  it('încheierea trimite cantitățile scrise, fără întrebare', async () => {
    await open(3);
    type(picked(), '4');
    type(label(t('sales.dn.col.reason')), '81');
    await expectSaveCycle(() => press(t('sales.do.complete')));
    expect(writes.at(-2)?.body).toMatchObject({ lines: [{ differenceReasonId: 81, picks: [{ qtyPicked: '4' }] }] });
    expect(calls().at(-1)).toBe('POST /api/sales/delivery-orders/{id}/complete');
    noQuestion();
  });

  const ORDER = '/api/sales/delivery-orders/{id}';

  it('după o salvare cu recitirea eșuată, cantitatea scrisă rămâne la recitirea reușită și se salvează', async () => {
    const { client } = await open(3);
    type(picked(), '4');
    changeReads({ [ORDER]: unreachable });
    press(t('sales.do.savePicks'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    expect(picked()).toHaveValue('4');
    type(picked(), '3');
    type(label(t('sales.dn.col.reason')), '81');
    await expectDirty();
    // Serverul rescrie alegerile la fiecare salvare: același lot, alt id.
    changeReads({ [ORDER]: order(3, { rowVersion: 'B' }, { id: 12, qtyPicked: '4' }) });
    await rereadAll(client);
    expect(screen.queryByText(t('app.reloadError'))).toBeNull();
    expect(picked()).toHaveValue('3');
    expect(label(t('sales.dn.col.reason'))).toHaveValue('81');
    await expectDirty();
    press(t('sales.do.savePicks'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ differenceReasonId: 81, picks: [{ lotId: 9, qtyPicked: '3' }] }], rowVersion: 'B' });
  });

  it('a doua salvare, cu recitirea încă eșuată, pleacă cu versiunea întoarsă de prima', async () => {
    await open(3);
    type(picked(), '4');
    changeReads({ [ORDER]: unreachable });
    press(t('sales.do.savePicks'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    type(picked(), '3');
    press(t('sales.do.savePicks'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { rowVersion: 'NOU', lines: [{ picks: [{ qtyPicked: '3' }] }] }]);
  });

  it.each([t('sales.do.savePicks'), t('sales.do.complete')])(
    'cantitatea salvată între timp de un coleg pe aceeași alegere nu se suprascrie: „%s” pleacă cu versiunea de dinainte, pe care serverul o refuză',
    async (action) => {
      const { client } = await open(3);
      type(picked(), '4');
      changeReads({ [ORDER]: unreachable });
      press(t('sales.do.savePicks'));
      await waitFor(() => expect(writes).toHaveLength(1));
      await expectClean();
      type(picked(), '3');
      type(label(t('sales.dn.col.reason')), '81');
      changeReads({ [ORDER]: order(3, { rowVersion: 'COLEG' }, { id: 12, qtyPicked: '2' }) });
      await rereadAll(client);
      expect(picked()).toHaveValue('3');
      failWrites(true);
      press(action);
      await waitFor(() => expect(writes).toHaveLength(2));
      expect(writes.at(-1)).toMatchObject({ call: `POST ${PICK}`, body: { rowVersion: 'NOU' } });
      expect((await screen.findAllByText('Refuzat de server.')).length).toBeGreaterThan(0);
      expect(picked()).toHaveValue('3');
      await expectDirty();
    },
  );

  it('cantitatea neatinsă ia valoarea recitită; două alegeri din același lot rămân separate', async () => {
    const { client } = await open(3);
    const twice = (first: string, ids: readonly number[]) => ({
      ...order(3, { rowVersion: `B${first}` }),
      picks: ids.map((id, i) => ({ ...pick, id, qtyProposed: '2', qtyPicked: i === 0 ? first : '1' })),
    });
    changeReads({ [ORDER]: twice('2', [21, 22]) });
    await rereadAll(client);
    const boxes = () => screen.getAllByLabelText(t('sales.do.col.picked'));
    type(boxes()[1] as HTMLElement, '0');
    changeReads({ [ORDER]: twice('1', [31, 32]) });
    await rereadAll(client);
    expect(boxes()[0]).toHaveValue('1');
    expect(boxes()[1]).toHaveValue('0');
    await expectDirty();
  });

  it('motivul șters nu se mai trimite: diferența îl cere din nou', async () => {
    const { client } = await open(3);
    changeReads({ [ORDER]: order(3, { rowVersion: 'B' }, { qtyPicked: '4' }, { differenceReasonId: 81 }) });
    await rereadAll(client);
    expect(label(t('sales.dn.col.reason'))).toHaveValue('81');
    type(label(t('sales.dn.col.reason')), '');
    expect(label(t('sales.dn.col.reason'))).toHaveValue('');
    press(t('sales.do.complete'));
    expect(await screen.findByText(t('sales.do.err.reason'))).toBeInTheDocument();
    expect(calls()).toEqual([]);
  });

  it('data planificată: a doua salvare pleacă cu versiunea întoarsă de prima, iar data scrisă rămâne la recitire', async () => {
    const { client } = await open(1);
    const planned = () => label(t('sales.do.plannedDate'));
    type(planned(), '2026-12-29');
    changeReads({ [ORDER]: unreachable });
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    expect(planned()).toHaveValue('2026-12-29');
    type(planned(), '2026-12-30');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => w.body)).toMatchObject([
      { plannedDate: '2026-12-29', rowVersion: 'A' },
      { plannedDate: '2026-12-30', rowVersion: 'NOU' },
    ]);
    type(planned(), '2026-12-31');
    changeReads({ [ORDER]: order(1, { plannedDate: '2026-12-30', rowVersion: 'B' }) });
    await rereadAll(client);
    expect(planned()).toHaveValue('2026-12-31');
    await expectDirty();
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ plannedDate: '2026-12-31', rowVersion: 'B' }));
  });

  it('data adusă înapoi la cea de dinaintea salvării nerecitite se poate salva', async () => {
    await open(1);
    type(label(t('sales.do.plannedDate')), '2026-12-30');
    changeReads({ [ORDER]: unreachable });
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
    type(label(t('sales.do.plannedDate')), '2026-12-28');
    await expectDirty();
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ plannedDate: '2026-12-28', rowVersion: 'NOU' }));
  });

  it('data schimbată între timp și de altcineva nu se suprascrie: pleacă versiunea de dinainte', async () => {
    const { client } = await open(1);
    type(label(t('sales.do.plannedDate')), '2026-12-30');
    changeReads({ [ORDER]: order(1, { plannedDate: '2027-01-05', rowVersion: 'B' }) });
    await rereadAll(client);
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ plannedDate: '2026-12-30', rowVersion: 'A' }));
  });

  it('dispoziția retrasă de altcineva: cantitatea scrisă nu mai e pe ecran, deci nu se mai întreabă de ea și nu revine la o nouă lansare', async () => {
    const { client } = await open(3);
    type(picked(), '4');
    await expectDirty();
    changeReads({ [ORDER]: { ...order(1, { rowVersion: 'B' }), picks: [] } });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('sales.do.col.picked'))).toBeNull();
    await expectClean();
    changeReads({ [ORDER]: order(3, { rowVersion: 'C' }, { id: 12 }) });
    await rereadAll(client);
    expect(picked()).toHaveValue('5');
    await expectClean();
  });

  it('dispoziția lansată de altcineva: data scrisă nu mai e pe ecran, deci nu se mai întreabă de ea', async () => {
    const { client } = await open(1);
    type(label(t('sales.do.plannedDate')), '2026-12-30');
    await expectDirty();
    changeReads({ [ORDER]: order(3, { rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('sales.do.plannedDate'))).toBeNull();
    await expectClean();
  });

  it('retragerea după o pregătire salvată, cu recitirea eșuată, pleacă cu versiunea nouă', async () => {
    await open(3);
    type(picked(), '4');
    changeReads({ [ORDER]: unreachable });
    press(t('sales.do.savePicks'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    press(t('sales.do.withdraw'));
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${ORDER}/withdraw`, body: { rowVersion: 'NOU' } }));
  });

  it.each([
    [t('sales.do.withdraw'), 'withdraw'],
    [t('sales.doc.cancel'), 'cancel'],
  ])('„%s” cu cantități nesalvate întreabă întâi', async (button, path) => {
    await open(3);
    type(picked(), '4');
    await expectDirty();
    press(button);
    await answerLeave(false);
    expect(calls()).toEqual([]);
    expect(picked()).toHaveValue('4');
    press(button);
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST /api/sales/delivery-orders/{id}/${path}`]));
    expect(picked()).toHaveValue('5');
    await expectClean();
  });

  it('data planificată: salvarea, lansarea și ștergerea ciornei', async () => {
    const { gate, open: release } = held();
    await open(1, { '/api/sales/delivery-orders/{id}/delete': () => gate });
    type(label(t('sales.do.plannedDate')), '2026-12-29');
    await expectSaveCycle(() => press(t('common.save')));
    type(label(t('sales.do.plannedDate')), '2026-12-30');
    await expectDirty();
    writes.length = 0;
    press(t('sales.do.release'));
    await answerLeave(false);
    expect(calls()).toEqual([]);
    expect(label(t('sales.do.plannedDate'))).toHaveValue('2026-12-30');
    press(t('sales.do.release'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/delivery-orders/{id}/release']));
    expect(label(t('sales.do.plannedDate'))).toHaveValue('2026-12-29');
    await expectClean();
    type(label(t('sales.do.plannedDate')), '2026-12-30');
    await expectDirty();
    press(t('sales.doc.delete'));
    await answerLeave(true);
    await expectLockedUntil(release);
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('avizele dispoziției, necitite, se văd ca eroare', async () => {
    await open(3);
    noQuestion();
    showScreen(<DeliveryOrderPage />, {
      reads: {
        '/api/sales/delivery-orders/{id}': { header: { id: 40, number: 'DL-40', status: 4, plannedDate: '2026-12-28', rowVersion: 'A' }, lines: [], picks: [] },
        '/api/sales/delivery-notes': unreachable,
      },
      path: '/:id',
      at: '/40',
    });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });
});

describe('planul de livrare', () => {
  const answers = { '/api/sales/delivery-plans': { id: 900, warnings: [] }, '/api/sales/delivery-plans/{id}': { id: 900, warnings: [] } };
  const note = { id: 21, number: 'AV-21', warehouseId: 2, partnerName: 'Client 7', isReversal: false, deliveryPlanId: null };

  it('planul nou ține minte bifele până la salvarea reușită', async () => {
    const { router } = showScreen(<NewDeliveryPlanPage />, { reads: { ...warehouses, '/api/sales/delivery-notes': [note] }, path: '/nou', writes: answers });
    await screen.findByRole('option', { name: /DEP/ });
    await expectClean();
    type(label(new RegExp(t('sales.doc.warehouse'))), '2');
    const box = await screen.findByRole('checkbox', { name: 'AV-21' });
    fireEvent.click(box);
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(box).toBeChecked();
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('listele necitite se văd ca eroare, iar formularul rămâne', async () => {
    showScreen(<NewDeliveryPlanPage />, {
      reads: { ...warehouses, '/api/sales/vehicles': unreachable, '/api/sales/delivery-notes': unreachable, '/api/sales/delivery-orders': unreachable },
      path: '/nou',
    });
    await screen.findByRole('option', { name: /DEP/ });
    expect(await screen.findAllByText(/Fără rețea/)).toHaveLength(1);
    type(label(new RegExp(t('sales.doc.warehouse'))), '2');
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(3));
    expect(label(new RegExp(t('sales.doc.warehouse')))).toHaveValue('2');
  });

  it('gestiunile necitite se văd ca eroare', async () => {
    showScreen(<NewDeliveryPlanPage />, { reads: { '/api/inventory/warehouses': unreachable }, path: '/nou' });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });

  it('planul editat: o recitire eșuată nu ia ce s-a scris', async () => {
    const { client } = showScreen(<EditDeliveryPlanPage />, {
      reads: {
        ...warehouses,
        '/api/sales/delivery-plans/{id}': {
          header: { id: 50, number: 'PL-50', planDate: '2026-12-28', warehouseId: 2, status: 1, driverName: 'Ion', rowVersion: 'A' },
          notes: [],
          deliveryOrders: [],
          stops: [],
        },
      },
      path: '/vanzari/livrari/:id/editeaza',
      at: '/vanzari/livrari/50/editeaza',
      writes: answers,
    });
    const driver = await screen.findByLabelText(t('sales.dn.driverName'));
    await expectClean();
    type(driver, 'Vasile');
    await expectDirty();
    changeReads({ '/api/sales/delivery-plans/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(label(t('sales.dn.driverName'))).toHaveValue('Vasile');
    await expectSaveCycle(() => press(t('common.save')));
  });
});

describe('fișele fără formular', () => {
  it('planul de livrare: plecarea după încărcarea nerecitită trimite versiunea întoarsă de ea', async () => {
    const PLAN = '/api/sales/delivery-plans/{id}';
    showScreen(<DeliveryPlanPage />, {
      reads: {
        [PLAN]: { header: { id: 50, number: 'PL-50', planDate: '2026-12-28', status: 1, rowVersion: 'A' }, notes: [], deliveryOrders: [], stops: [] },
        ...me('Sales.DeliveryPlan.Manage'),
      },
      path: '/:id',
      at: '/50',
      writes: { [`${PLAN}/load`]: { id: 50, rowVersion: 'NOU', warnings: [] }, [`${PLAN}/dispatch`]: { id: 50, rowVersion: 'NOU2', warnings: [] } },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.plan.load') }));
    changeReads({ [PLAN]: unreachable });
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    press(t('sales.plan.dispatch'));
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${PLAN}/dispatch`, body: { rowVersion: 'NOU' } }));
  });

  it('raportul de consum: după validarea nerecitită, acțiunea următoare pleacă cu versiunea nouă', async () => {
    const REPORT = '/api/sales/consignment/reports/{id}';
    showScreen(<ConsignmentReportPage />, {
      reads: { [REPORT]: { header: { id: 70, number: null, status: 1, source: 1, rowVersion: 'A' }, lines: [] }, ...me('Sales.Consignment.Manage') },
      path: '/:id',
      at: '/70',
    });
    await screen.findByRole('button', { name: t('sales.dn.validate') });
    changeReads({ [REPORT]: unreachable });
    press(t('sales.dn.validate'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(screen.getByRole('button', { name: t('sales.doc.delete') })).toBeEnabled());
    press(t('sales.doc.delete'));
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { rowVersion: 'NOU' }]));
  });
});

describe('consignația', () => {
  const REPORTS = '/api/sales/consignment/reports';
  const reads = {
    ...warehouses,
    '/api/sales/consignment/stock/{warehouseId}': [
      { itemVariantId: 3, variantCode: 'ART', variantName: 'Articol', uomCode: 'BUC', onHandQtyBase: '9', reportedQtyBase: '0', availableQtyBase: '9' },
    ],
    ...me('Sales.Consignment.Manage'),
  };
  const open = async () => {
    const view = showScreen(<ConsignmentPage />, { reads });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.csg.newReport') }));
    await expectClean();
    return view;
  };
  const consumed = () => label(t('sales.csg.consumed'));
  const site = () => label(t('sales.dn.consignmentWarehouse'));

  it('raportul de consum: salvarea', async () => {
    await open();
    type(consumed(), '2');
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('raportul refuzat numește articolul: pleacă numai cele consumate, iar tabelul nu are numere (R260)', async () => {
    showScreen(<ConsignmentPage />, { reads, writes: { [REPORTS]: refusedRow({ 'lines[0].qtyBase': 'Linia 1: Cantitatea: mai mare decât 0.' }) } });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.csg.newReport') }));
    type(consumed(), '2');
    press(t('common.save'));
    expect(await screen.findByText('ART: Cantitatea: mai mare decât 0.')).toBeInTheDocument();
  });

  it('altă gestiune întreabă; „Renunț” golește raportul, ca să nu treacă pe alt client', async () => {
    await open();
    type(consumed(), '2');
    await expectDirty();
    type(site(), '6');
    await answerLeave(false);
    expect(site()).toHaveValue('5');
    expect(consumed()).toHaveValue('2');
    type(site(), '6');
    await answerLeave(true);
    await waitFor(() => expect(site()).toHaveValue('6'));
    expect(await screen.findByLabelText(t('sales.csg.consumed'))).toHaveValue('');
    await expectClean();
  });

  it('„Anulează” golește raportul fără întrebare', async () => {
    await open();
    type(consumed(), '2');
    type(label(t('sales.csg.periodTo')), '2026-12-15');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
    press(t('sales.csg.newReport'));
    expect(consumed()).toHaveValue('');
    expect(label(t('sales.csg.periodTo'))).not.toHaveValue('2026-12-15');
  });

  it('o gestiune nouă, prima în listă, nu mută raportul început', async () => {
    const { client } = await open();
    type(consumed(), '2');
    const first = { ...warehouses['/api/inventory/warehouses'].warehouses[1], id: 1, code: 'CSG0' };
    changeReads({ '/api/inventory/warehouses': { warehouses: [first, ...warehouses['/api/inventory/warehouses'].warehouses] } });
    await act(() => client.invalidateQueries());
    await screen.findByRole('option', { name: /CSG0/ });
    expect(site()).toHaveValue('5');
    expect(consumed()).toHaveValue('2');
  });

  it('citirile eșuate se văd', async () => {
    const view = showScreen(<ConsignmentPage />, { reads: { ...reads, [REPORTS]: unreachable, '/api/sales/delivery-notes': unreachable } });
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
    view.unmount();
    showScreen(<ConsignmentPage />, { reads: { ...reads, '/api/inventory/warehouses': unreachable } });
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });
});

describe('setările livrării', () => {
  const SETTINGS = '/api/sales/delivery-settings';
  const settings = {
    pickingDocument: 1,
    shortPickAction: 1,
    trackDispatchAndPod: false,
    podRequiredForInvoice: false,
    eTransportCheck: 1,
    eTransportRequestAt: 1,
    underDeliveryAutoClosePct: '2',
    uninvoicedDeliveryAlertDays: 5,
    rowVersion: 'A',
  };
  const rule = (id: number) => ({
    id,
    code: `R${String(id)}`,
    name: `Regula ${String(id)}`,
    scope: 1,
    cnCodePrefixes: null,
    minGrossWeightKg: '500',
    minValueRon: '10000',
    thresholdBasis: 1,
    validFrom: '2026-01-01',
    validTo: null,
    isActive: true,
    isSystem: false,
    rowVersion: 'A',
  });
  const vehicle = (id: number) => ({
    id,
    plateNo: `B ${String(id)}`,
    name: null,
    capacityKg: '1000',
    capacityM3: null,
    defaultTrailerNo: null,
    strictCapacity: false,
    isActive: true,
    rowVersion: 'A',
  });
  const user = { permissions: ['Sales.Settings.Manage'] } as unknown as CurrentUser;
  const reads = { [SETTINGS]: settings, '/api/sales/etransport/rules': [rule(1), rule(2)], '/api/sales/vehicles': [vehicle(1), vehicle(2)] };
  const card = (title: string) => within(screen.getByRole('heading', { name: title }).closest('section') as HTMLElement);
  const row = (text: string) =>
    within(screen.getByRole('cell', { name: text }).closest('tr') as HTMLElement).getByRole('button', { name: t('sales.doc.edit') });
  const open = async (answers: Record<string, unknown> = {}) => {
    const view = showScreen(<DeliverySettingsTab user={user} />, { reads, writes: answers });
    await screen.findByRole('cell', { name: 'R1' });
    await screen.findByRole('cell', { name: 'B 1' });
    return view;
  };
  const picking = () => card(t('sales.lcfg.title')).getByRole('combobox', { name: new RegExp(t('sales.lcfg.pickingDocument')) });
  const saveSettings = () => {
    fireEvent.click(card(t('sales.lcfg.title')).getByRole('button', { name: t('common.save') }));
  };

  it('cardul setărilor: salvarea, „Anulează” și versiunea salvării următoare când recitirea eșuează', async () => {
    await open();
    type(picking(), '2');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    expect(picking()).toHaveValue('1');
    type(picking(), '2');
    changeReads({ [SETTINGS]: unreachable });
    await expectSaveCycle(saveSettings);
    expect(writes.at(-1)?.body).toMatchObject({ pickingDocument: 2, rowVersion: 'A' });
    type(picking(), '1');
    await expectDirty();
    fireEvent.click(card(t('sales.lcfg.title')).getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    expect(picking()).toHaveValue('2');
    type(picking(), '1');
    await expectDirty();
    saveSettings();
    await expectClean();
    expect(writes.at(-1)?.body).toEqual({
      pickingDocument: 1,
      shortPickAction: 1,
      trackDispatchAndPod: false,
      podRequiredForInvoice: false,
      eTransportCheck: 1,
      eTransportRequestAt: 1,
      rowVersion: 'NOU',
    });
  });

  it('ecranul e blocat până la recitirea setărilor', async () => {
    const { gate, open: release } = held();
    await open({ [SETTINGS]: () => gate });
    type(picking(), '2');
    saveSettings();
    await expectLockedUntil(release);
  });

  it('salvarea unui vehicul recitește setările schimbate de altcineva fără să ia ce s-a scris în ele', async () => {
    await open();
    type(picking(), '2');
    await expectDirty();
    fireEvent.click(row('B 1'));
    noQuestion();
    type(label(new RegExp(t('sales.lcfg.plate'))), 'b 77');
    changeReads({ [SETTINGS]: { ...settings, shortPickAction: 2, rowVersion: 'B' } });
    fireEvent.click(card(t('sales.lcfg.vehicles')).getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(screen.queryByLabelText(new RegExp(t('sales.lcfg.plate')))).toBeNull());
    expect(picking()).toHaveValue('2');
    expect(unsavedChanges.any()).toBe(true);
    saveSettings();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ pickingDocument: 2, shortPickAction: 2, rowVersion: 'B' }));
  });

  it('regula și vehiculul stau deschise deodată: fiecare card întreabă numai de formularul lui', async () => {
    await open();
    const name = (title: 'sales.lcfg.rules' | 'sales.lcfg.vehicles') => card(t(title)).getByLabelText(new RegExp(t('sales.lcfg.name')));
    const plate = () => label(new RegExp(t('sales.lcfg.plate')));
    fireEvent.click(row('R1'));
    fireEvent.click(row('B 1'));
    type(name('sales.lcfg.rules'), 'Regula mea');
    await expectDirty();
    fireEvent.click(row('B 2'));
    noQuestion();
    expect(plate()).toHaveValue('B 2');
    type(name('sales.lcfg.vehicles'), 'Al meu');
    fireEvent.click(row('R2'));
    await answerLeave(true);
    await waitFor(() => expect(name('sales.lcfg.rules')).toHaveValue('Regula 2'));
    expect(name('sales.lcfg.vehicles')).toHaveValue('Al meu');
    await expectDirty();
  });

  it.each([
    ['regula', 'sales.lcfg.rules', 'sales.lcfg.name', 'R1', 'R2', 'Regula 2'],
    ['vehiculul', 'sales.lcfg.vehicles', 'sales.lcfg.name', 'B 1', 'B 2', ''],
  ] as const)('%s deschis(ă): salvarea, alt rând și „Anulează”', async (_name, title, field, first, second, nextValue) => {
    await open();
    const name = () => card(t(title)).getByLabelText(new RegExp(t(field)));
    fireEvent.click(row(first));
    await expectClean();
    type(name(), 'Alt nume');
    await expectDirty();
    // Același rând, încă o dată: nu se reface.
    fireEvent.click(row(first));
    noQuestion();
    fireEvent.click(row(second));
    await answerLeave(false);
    expect(name()).toHaveValue('Alt nume');
    fireEvent.click(row(second));
    await answerLeave(true);
    await waitFor(() => expect(name()).toHaveValue(nextValue));
    await expectClean();
    type(name(), 'Nou');
    await expectSaveCycle(() => {
      fireEvent.click(card(t(title)).getByRole('button', { name: t('common.save') }));
    });
    expect(card(t(title)).queryByRole('button', { name: t('common.save') })).toBeNull();
    fireEvent.click(row(first));
    type(name(), 'Alt nume');
    await expectDirty();
    fireEvent.click(card(t(title)).getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    noQuestion();
  });
});
