import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { screenLock } from '../components/screenLock';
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
import { CountListPage } from './CountListPage';
import { CountNormsPage } from './CountNormsPage';
import { InventoryCountsPage } from './InventoryCountsPage';

// Inventarele, listele de numărare și normele nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-4).

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
// Lista Syncfusion nu se poate folosi în jsdom: câte un buton pentru fiecare variantă.
vi.mock('./LotPickers', async (original) => ({
  ...(await original<object>()),
  VariantPicker: ({ value, onChange }: { value?: { label: string }; onChange: (v: { id: number; label: string; itemId: number }) => void }) => (
    <>
      <span>{value === undefined ? 'fără articol' : `articol ales ${value.label}`}</span>
      {[70, 71].map((id) => (
        <button key={id} type="button" onClick={() => onChange({ id, label: `V${String(id)}`, itemId: id - 10 })}>
          {`articolul ${String(id)}`}
        </button>
      ))}
    </>
  ),
}));

beforeEach(() => notify.mockReset());
afterEach(() => unsavedChanges.clear());

const INV = '/api/inventory';
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const field = (name: string) => screen.getByLabelText(name);
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const calls = () => writes.map((w) => w.call);
/** O acțiune la care s-a răspuns „Rămân” s-a încheiat: abia acum lipsa scrierilor dovedește ceva. */
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const wait = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const refuse = () => {
  throw new ApiError(400, { detail: 'Cererea nu e validă.', errors: { Qty: ['Cantitatea e pozitivă.'] } });
};
const broken = () => {
  throw new ApiError(500, { detail: 'Citirea a eșuat.' });
};

const list = (listNo: number, status: number) => ({
  id: listNo,
  listNo,
  name: `Raft ${String(listNo)}`,
  team: null,
  status,
  bookKeys: 5,
  countedKeys: 1,
  scans: 1,
});
const member = (employeeId: number, name: string, role: number) => ({ employeeId, name, role });
const count = (id: number, status: number, patch: object = {}) => ({
  id,
  uid: `uid-${String(id)}`,
  number: `INV-${String(id)}`,
  warehouseId: 1,
  warehouseCode: 'MAG',
  warehouseName: 'Magazin',
  countType: 2,
  freezeMode: 1,
  isBlind: true,
  decisionNo: null,
  decisionDate: null,
  referenceAt: null,
  status,
  notes: null,
  rowVersion: `v${String(id)}`,
  bookKeys: 5,
  countedKeys: 1,
  commission: [member(1, 'Ana Pop', 1), member(2, 'Ion Rus', 2)],
  scope: [],
  lists: [],
  ...patch,
});
type Init = { params: { path: { id: number } } };

describe('lista de numărare', () => {
  const RECORD = `POST ${INV}/counts/{id}/lines`;
  const SCAN = `POST ${INV}/terminal/counts/{uid}/lists/{listNo}/lines`;
  const CLOSE = `POST ${INV}/counts/{id}/lists/{listNo}/close`;
  const lists = [list(1, 1), list(2, 1), list(3, 2)];
  const line = { itemVariantId: 5, variantCode: 'V5', variantName: 'Ciment', baseUomCode: 'kg', inSnapshot: true, isCounted: true, round1: '3.000000' };
  const open = async (at = '/?count=1&list=1', answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<CountListPage />, {
      permissions: stockPermissions,
      reads: {
        [`${INV}/counts`]: [count(1, 2), count(2, 2)],
        [`${INV}/counts/{id}`]: (init: Init) => count(init.params.path.id, 2, { lists }),
        [`${INV}/counts/{id}/lists/{listNo}/lines`]: [line],
      },
      writes: { [`${INV}/terminal/counts/{uid}/lists/{listNo}/lines`]: { lines: [{ qtyBase: '4.000000' }] }, ...answers },
      at,
    });
    await waitFor(() => expect(view.client.isFetching()).toBe(0));
    return view;
  };
  const code = () => field(t('inv.list.code'));
  const scanQty = () => field(t('inv.list.qtyOptional'));
  const lot = () => field(t('inv.list.lotCode'));
  const qty = () => field(t('inv.prop.qty'));
  const listSelect = () => field(t('inv.count.list'));

  it('codul scanat nu întreabă, cantitatea scrisă de mână da; după scanare câmpurile se golesc și focusul rămâne pe cod', async () => {
    await open();
    const input = code();
    expect(input).toHaveFocus();
    type(input, '594001');
    await wait();
    await expectClean();
    type(scanQty(), '4');
    await expectSaveCycle(() => {
      fireEvent.keyDown(code(), { key: 'Enter' });
    });
    expect(calls()).toEqual([SCAN, SCAN]);
    expect(scanQty()).toHaveValue('');
    expect(code()).toBe(input);
    expect(code()).toHaveValue('');
    expect(code()).toHaveFocus();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.list.scanned', { qty: '4' })));
  });

  it('scanarea încheie numai cantitatea ei: linia manuală începută rămâne păzită', async () => {
    await open();
    type(lot(), 'L-9');
    type(code(), '594001');
    type(scanQty(), '4');
    press(t('inv.list.scan'));
    await waitFor(() => expect(code()).toHaveValue(''));
    await settled();
    expect(lot()).toHaveValue('L-9');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('scanarea trimite o singură linie, pe care ecranul nu o numără: refuzul nu are poziție (R260)', async () => {
    await open('/?count=1&list=1', {
      [`${INV}/terminal/counts/{uid}/lists/{listNo}/lines`]: refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea: valoarea trebuie să fie cel puțin 0.' }),
    });
    type(code(), '594001');
    press(t('inv.list.scan'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Cantitatea: valoarea trebuie să fie cel puțin 0.', 'error'));
  });

  it('un al doilea clic cât se înregistrează scanarea nu trimite nimic', async () => {
    const { gate, open: release } = held();
    await open('/?count=1&list=1', { [`${INV}/terminal/counts/{uid}/lists/{listNo}/lines`]: () => gate.then(() => ({ lines: [] })) });
    type(code(), '594001');
    press(t('inv.list.scan'));
    press(t('inv.list.scan'));
    await expectLockedUntil(release);
    expect(calls()).toEqual([SCAN]);
  });

  it('linia manuală: articolul, lotul și runda rămân după înregistrare și nu mai întreabă', async () => {
    await open();
    type(field(t('inv.list.round')), '2');
    press('articolul 70');
    type(lot(), 'L-9');
    type(field('data'), '2027-01-31');
    fireEvent.click(field(t('inv.list.confirmExpiry')));
    type(qty(), '3');
    await expectSaveCycle(() => press(t('inv.list.record')));
    expect(calls()).toEqual([RECORD, RECORD]);
    expect(writes[1]?.body).toMatchObject({ round: 2, itemVariantId: 70, lotCode: 'L-9', expiryDate: '2027-01-31', confirmNewExpiry: true, qty: '3' });
    expect(qty()).toHaveValue('');
    expect(field(t('inv.list.confirmExpiry'))).not.toBeChecked();
    expect(lot()).toHaveValue('L-9');
    expect(screen.getByText('articol ales V70')).toBeInTheDocument();
    await settled();
    type(listSelect(), '2');
    noQuestion();
    await waitFor(() => expect(lot()).toHaveValue(''));
    expect(field(t('inv.list.round'))).toHaveValue('2');
  });

  it.each([
    [t('inv.list.serial'), 'S-1'],
    [t('inv.prop.qty'), '3'],
  ])('%s scris de mână e o modificare', async (name, value) => {
    await open();
    await expectClean();
    type(field(name), value);
    await expectDirty();
  });

  it('zero confirmat e o modificare, iar refuzul arată eroarea pe câmp', async () => {
    await open('/?count=1&list=1', { [`${INV}/counts/{id}/lines`]: refuse });
    press('articolul 70');
    fireEvent.click(field(t('inv.list.zeroConfirmed')));
    press(t('inv.list.record'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith('Cantitatea e pozitivă.', 'error'));
    expect(field(t('inv.list.zeroConfirmed'))).toBeChecked();
    expect(unsavedChanges.any()).toBe(true);
  });

  it('altă listă sau alt inventar întreabă; „Renunț” deschide formularul gol, cu focusul rămas în selector', async () => {
    const { router } = await open();
    type(lot(), 'L-9');
    await expectDirty();
    type(listSelect(), '2');
    await answerLeave(false);
    expect(listSelect()).toHaveValue('1');
    expect(lot()).toHaveValue('L-9');
    type(field(t('inv.count.choose')), '2');
    await answerLeave(false);
    expect(lot()).toHaveValue('L-9');
    listSelect().focus();
    type(listSelect(), '2');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.search).toBe('?count=1&list=2'));
    expect(lot()).toHaveValue('');
    expect(code()).not.toHaveFocus();
    await wait();
    await expectClean();
  });

  it('cât se citește alt inventar, formularul celui vechi nu mai e pe ecran', async () => {
    const { gate, open: release } = held();
    await open();
    type(lot(), 'L-9');
    await expectDirty();
    changeReads({ [`${INV}/counts/{id}`]: () => gate.then(() => count(2, 2, { lists })) });
    type(field(t('inv.count.choose')), '2');
    await answerLeave(true);
    await wait();
    expect(screen.queryByLabelText(t('inv.list.lotCode'))).toBeNull();
    expect(screen.queryByRole('button', { name: t('inv.list.close') })).toBeNull();
    await expectClean();
    await release();
    expect(lot()).toHaveValue('');
    press('articolul 70');
    type(qty(), '1');
    press(t('inv.list.record'));
    await waitFor(() => expect(writes[0]?.body).toMatchObject({ inventoryCountId: 2, listNo: 1 }));
  });

  it('cât se citesc liniile altui inventar, cele vechi nu se pot trimite la renumărat', async () => {
    const { gate, open: release } = held();
    await open();
    changeReads({ [`${INV}/counts/{id}/lists/{listNo}/lines`]: () => gate.then(() => [line]) });
    type(field(t('inv.count.choose')), '2');
    await wait();
    const recount = () => screen.getByRole('button', { name: t('inv.list.requestRecount') });
    expect(recount()).toBeDisabled();
    await release();
    expect(recount()).toBeEnabled();
    press(t('inv.list.requestRecount'));
    await waitFor(() => expect(writes[0]?.body).toMatchObject({ inventoryCountId: 2 }));
  });

  it('închiderea listei întreabă de linia începută; redeschiderea nu', async () => {
    await open();
    type(lot(), 'L-9');
    await expectDirty();
    press(t('inv.list.close'));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(lot()).toHaveValue('L-9');
    press(t('inv.list.close'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([CLOSE]));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.list.closed')));
  });

  it('redeschiderea unei liste închise pleacă direct', async () => {
    await open('/?count=1&list=3');
    press(t('inv.list.reopen'));
    noQuestion();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.list.reopened')));
    expect(calls()).toEqual([CLOSE]);
  });

  it('renumărarea cerută din rând păstrează linia începută', async () => {
    await open();
    type(lot(), 'L-9');
    press(t('inv.list.requestRecount'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.list.recountRequested')));
    noQuestion();
    expect(calls()).toEqual([`POST ${INV}/counts/{id}/recount`]);
    expect(lot()).toHaveValue('L-9');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('inventarele sau inventarul ales, necitite, se văd, cu reîncercare', async () => {
    const { client } = await open();
    changeReads({ [`${INV}/counts`]: broken });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'counts', 'list'] }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
    changeReads({ [`${INV}/counts`]: [count(1, 2), count(2, 2)] });
    press(t('app.retry'));
    await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
    changeReads({ [`${INV}/counts/{id}`]: broken });
    type(field(t('inv.count.choose')), '2');
    expect(await screen.findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
  });
});

describe('normele și grupele de confuzie', () => {
  const lookups = { groups: [{ id: 9, name: 'Lactate' }] };
  const open = async () => {
    const view = showScreen(<CountNormsPage />, { permissions: stockPermissions, reads: { '/api/core/items/lookups': lookups } });
    await waitFor(() => expect(view.client.isFetching()).toBe(0));
    return view;
  };
  const card = (title: string) => within(screen.getByRole('heading', { name: title }).closest('section') as HTMLElement);
  const norms = () => card(t('inv.norms.title'));
  const groups = () => card(t('inv.groups.title'));

  it('norma nouă rămâne păzită până la salvarea reușită; grupa ei rămâne aleasă și nu mai întreabă', async () => {
    await open();
    await expectClean();
    type(field(t('inv.norms.group')), '9');
    type(field(t('inv.norms.percent')), '0,5');
    type(field(t('inv.norms.legal')), 'HG 831');
    await expectSaveCycle(() => {
      fireEvent.click(norms().getByRole('button', { name: t('common.save') }));
    });
    expect(calls()).toEqual([`POST ${INV}/shrinkage-norms`, `POST ${INV}/shrinkage-norms`]);
    expect(writes[1]?.body).toMatchObject({ itemGroupId: 9, percent: '0.5', legalReference: 'HG 831' });
    expect(field(t('inv.norms.group'))).toHaveValue('9');
    expect(field(t('inv.norms.percent'))).toHaveValue('');
    expect(field(t('inv.norms.legal'))).toHaveValue('');
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.norms.saved')));
    await wait();
    await expectClean();
  });

  it('grupa nouă are garda ei: salvarea normei nu o încheie și nu o golește', async () => {
    await open();
    type(field(t('inv.groups.code')), 'FAINA');
    type(field(t('inv.norms.group')), '9');
    type(field(t('inv.norms.percent')), '0,5');
    fireEvent.click(norms().getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.norms.saved')));
    await settled();
    expect(field(t('inv.groups.code'))).toHaveValue('FAINA');
    expect(unsavedChanges.any()).toBe(true);
    type(field(t('inv.groups.name')), 'Făinuri');
    fireEvent.click(groups().getByRole('button', { name: 'articolul 70' }));
    fireEvent.click(groups().getByRole('button', { name: 'articolul 71' }));
    writes.length = 0;
    await expectSaveCycle(() => {
      fireEvent.click(groups().getByRole('button', { name: t('common.save') }));
    });
    expect(writes[1]?.body).toMatchObject({ code: 'FAINA', itemVariantIds: [70, 71] });
    expect(field(t('inv.groups.code'))).toHaveValue('');
    expect(groups().queryByRole('button', { name: 'V70 ✕' })).toBeNull();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.groups.saved')));
  });

  it('un articol ales pentru grupă e o modificare și plecarea de pe ecran întreabă', async () => {
    const { router } = await open();
    fireEvent.click(groups().getByRole('button', { name: 'articolul 70' }));
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(groups().getByRole('button', { name: 'V70 ✕' })).toBeInTheDocument();
  });

  it('grupele de articole necitite se văd, cu reîncercare', async () => {
    const { client } = await open();
    changeReads({ '/api/core/items/lookups': broken });
    await act(() => client.resetQueries({ queryKey: ['core', 'items', 'lookups'] }));
    expect(await norms().findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
    changeReads({ '/api/core/items/lookups': lookups });
    press(t('app.retry'));
    expect(await screen.findByRole('option', { name: 'Lactate' })).toBeInTheDocument();
  });
});

describe('inventarele', () => {
  const CANCEL = `POST ${INV}/counts/{id}/cancel`;
  const START = `POST ${INV}/counts/{id}/start`;
  const COMMISSION = `PUT ${INV}/counts/{id}/commission`;
  const warehouses = { warehouses: [{ id: 1, code: 'MAG', name: 'Magazin', isActive: true }] };
  const open = async (at = '/', answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<InventoryCountsPage />, {
      permissions: stockPermissions,
      reads: {
        [`${INV}/warehouses`]: warehouses,
        [`${INV}/counts`]: [count(1, 1), count(2, 1)],
        [`${INV}/counts/{id}`]: (init: Init) => count(init.params.path.id, 1),
        '/api/core/employees': { items: [{ id: 3, firstName: 'Dan', lastName: 'Albu' }] },
      },
      writes: answers,
      at,
    });
    await screen.findByText('INV-1', { selector: 'strong' });
    await waitFor(() => expect(view.client.isFetching()).toBe(0));
    return view;
  };
  const row = (number: string) => screen.getByText(number, { selector: 'strong' });
  const card = (number: string) => screen.findByRole('heading', { name: new RegExp(`^${number}`) });
  const notes = () => field(t('inv.count.notes'));
  const declaration = () => field(t('inv.count.declaration'));
  const removeIon = () => press(`Ion Rus · ${t('inv.count.role.member')} ✕`);
  const hasIon = () => screen.queryByRole('button', { name: `Ion Rus · ${t('inv.count.role.member')} ✕` }) !== null;
  const pickDan = async () => {
    fireEvent.click(screen.getByRole('button', { name: t('inv.doc.find') }));
    fireEvent.click(await screen.findByRole('button', { name: 'Dan Albu' }));
  };

  it('inventarul nou: alegerile întreabă, iar crearea deschide fișa fără întrebare', async () => {
    const { router } = await open();
    press(t('inv.count.new'));
    await expectClean();
    type(within(screen.getByText(t('inv.count.newHint')).parentElement as HTMLElement).getByLabelText(t('inv.col.warehouse')), '1');
    press('articolul 70');
    await expectSaveCycle(() => press(t('inv.count.create')));
    expect(writes[1]?.body).toMatchObject({ warehouseId: 1, scopeKind: 2, scope: [{ itemVariantId: 70 }] });
    await waitFor(() => expect(router.state.location.search).toBe('?id=900'));
    expect(await card('INV-900')).toBeInTheDocument();
    noQuestion();
  });

  it('notificarea creării spune numărul inventarului', async () => {
    await open('/', { [`${INV}/counts`]: { id: 2, number: 'INV-2', rowVersion: 'x' } });
    press(t('inv.count.new'));
    type(within(screen.getByText(t('inv.count.newHint')).parentElement as HTMLElement).getByLabelText(t('inv.col.warehouse')), '1');
    press(t('inv.count.create'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.created', { number: 'INV-2' })));
  });

  it('alt inventar și „Inventar nou” peste ceva început întreabă; „Renunț” le deschide', async () => {
    await open();
    press(t('inv.count.new'));
    type(notes(), 'Raft 4');
    await expectDirty();
    press(t('inv.count.new'));
    await answerLeave(false);
    expect(notes()).toHaveValue('Raft 4');
    fireEvent.click(row('INV-2'));
    await answerLeave(false);
    expect(notes()).toHaveValue('Raft 4');
    press(t('inv.count.new'));
    await answerLeave(true);
    await waitFor(() => expect(notes()).toHaveValue(''));
    await wait();
    await expectClean();
    type(notes(), 'Raft 5');
    await expectDirty();
    fireEvent.click(row('INV-2'));
    await answerLeave(true);
    expect(await card('INV-2')).toBeInTheDocument();
    await wait();
    await expectClean();
  });

  it('comisia schimbată se salvează singură; rolul ales rămâne și nu mai întreabă', async () => {
    await open('/?id=1');
    await expectClean();
    type(field(t('inv.count.role')), '3');
    await wait();
    await expectClean();
    await pickDan();
    await expectDirty();
    press(t('inv.count.add'));
    await expectSaveCycle(() => press(t('inv.count.saveCommission')));
    expect(calls()).toEqual([COMMISSION, COMMISSION]);
    expect(writes[1]?.body).toMatchObject({ members: [{ employeeId: 1 }, { employeeId: 2 }, { employeeId: 3, role: 3 }] });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.commissionSaved')));
  });

  it('căutarea eșuată a unui angajat se anunță', async () => {
    await open('/?id=1');
    changeReads({ '/api/core/employees': broken });
    press(t('inv.doc.find'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Citirea a eșuat.', 'error'));
  });

  it('o recitire aduce comisia altcuiva numai peste cea neatinsă', async () => {
    const { client } = await open('/?id=1');
    changeReads({ [`${INV}/counts/{id}`]: count(1, 1, { commission: [member(1, 'Ana Pop', 1), member(2, 'Ion Rus', 2), member(4, 'Eva Dinu', 2)] }) });
    await act(() => client.invalidateQueries());
    await wait();
    expect(screen.getByRole('button', { name: `Eva Dinu · ${t('inv.count.role.member')} ✕` })).toBeInTheDocument();
    await expectClean();
    removeIon();
    changeReads({ [`${INV}/counts/{id}`]: count(1, 1) });
    await act(() => client.invalidateQueries());
    await wait();
    expect(hasIon()).toBe(false);
    expect(unsavedChanges.any()).toBe(true);
  });

  it('comisia schimbată și de un coleg oprește salvarea; după o recitire eșuată se vede cea de pe server', async () => {
    const { client } = await open('/?id=1');
    const path = `${INV}/counts/{id}`;
    const withEva = count(1, 1, { commission: [member(1, 'Ana Pop', 1), member(2, 'Ion Rus', 2), member(4, 'Eva Dinu', 2)] });
    removeIon();
    changeReads({ [path]: withEva });
    await act(() => client.invalidateQueries());
    await wait();
    press(t('inv.count.saveCommission'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('app.changedByOther'), 'error'));
    expect(writes).toHaveLength(0);
    expect(hasIon()).toBe(false);
  });

  it('comisia pusă la loc de un coleg după o recitire eșuată se vede', async () => {
    const { client } = await open('/?id=1');
    const path = `${INV}/counts/{id}`;
    removeIon();
    changeReads({ [path]: broken });
    press(t('inv.count.saveCommission'));
    await expectClean();
    changeReads({ [path]: count(1, 1) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(hasIon()).toBe(true));
  });

  it('alt inventar întreabă de comisia începută; clicul pe cel deschis nu face nimic', async () => {
    await open('/?id=1');
    removeIon();
    await expectDirty();
    fireEvent.click(row('INV-1'));
    noQuestion();
    fireEvent.click(row('INV-2'));
    await answerLeave(false);
    expect(hasIon()).toBe(false);
    press(t('inv.count.new'));
    await answerLeave(false);
    expect(hasIon()).toBe(false);
    fireEvent.click(row('INV-2'));
    await answerLeave(true);
    expect(await card('INV-2')).toBeInTheDocument();
    expect(hasIon()).toBe(true);
    await wait();
    await expectClean();
  });

  it('pornirea întreabă de comisia nesalvată și trimite declarația scrisă', async () => {
    await open('/?id=1');
    type(declaration(), 'Fără bunuri terțe');
    removeIon();
    await expectDirty();
    press(t('inv.count.start'));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(hasIon()).toBe(false);
    changeReads({ [`${INV}/counts/{id}`]: count(1, 2) });
    press(t('inv.count.start'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([START]));
    expect(writes[0]?.body).toMatchObject({ startDeclaration: 'Fără bunuri terțe', rowVersion: 'v1' });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.started')));
    await wait();
    await expectClean();
  });

  it('declarația singură nu întreabă la pornire, dar rămâne păzită la refuz și la alt inventar', async () => {
    await open('/?id=1');
    await expectClean();
    type(declaration(), 'Fără bunuri terțe');
    await expectDirty();
    failWrites(true);
    press(t('inv.count.start'));
    noQuestion();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Refuzat de server.', 'error'));
    expect(unsavedChanges.any()).toBe(true);
    failWrites(false);
    fireEvent.click(row('INV-2'));
    await answerLeave(false);
    expect(declaration()).toHaveValue('Fără bunuri terțe');
    press(t('inv.count.start'));
    await expectClean();
    expect(calls()).toEqual([START, START]);
  });

  it('motivul anulării nu întreabă, iar anularea întreabă de comisie și de declarație', async () => {
    await open('/?id=1');
    type(field(t('inv.count.cancelReason')), 'Greșit');
    await wait();
    await expectClean();
    type(declaration(), 'Fără bunuri terțe');
    await expectDirty();
    press(t('inv.count.cancel'));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    changeReads({ [`${INV}/counts/{id}`]: count(1, 6) });
    press(t('inv.count.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.cancelled')));
    expect(calls()).toEqual([CANCEL]);
    await wait();
    await expectClean();
  });

  it('decizia atașată nu atinge comisia începută', async () => {
    await open('/?id=1');
    removeIon();
    const file = new File(['x'], 'decizie.pdf', { type: 'application/pdf' });
    fireEvent.change(field(t('inv.count.decisionFile')), { target: { files: [file] } });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.attached')));
    expect(calls()).toEqual([`POST ${INV}/counts/{id}/documents`]);
    expect(hasIon()).toBe(false);
    expect(unsavedChanges.any()).toBe(true);
  });

  it('gestiunile necitite se văd, cu reîncercare', async () => {
    const { client } = await open();
    changeReads({ [`${INV}/warehouses`]: broken });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'warehouses'] }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
    changeReads({ [`${INV}/warehouses`]: warehouses });
    press(t('app.retry'));
    expect(await screen.findByRole('option', { name: 'MAG · Magazin' })).toBeInTheDocument();
  });
});

describe('drepturile inventarului', () => {
  const open = async (element: ReactElement, reads: Readonly<Record<string, unknown>>, at = '/') => {
    const { client } = showScreen(element, { permissions: stockPermissions, reads, at });
    await waitFor(() => expect(client.isFetching()).toBe(0));
  };

  it('lista de numărare: numărarea și renumărarea au drepturi diferite', async () => {
    const line = { itemVariantId: 5, variantCode: 'V5', variantName: 'Ciment', baseUomCode: 'kg', inSnapshot: true, isCounted: true, round1: '3.000000' };
    const reads = {
      [`${INV}/counts`]: [count(1, 2)],
      [`${INV}/counts/{id}`]: count(1, 2, { lists: [list(1, 1)] }),
      [`${INV}/counts/{id}/lists/{listNo}/lines`]: [line],
    };
    await expectStockGates(() => open(<CountListPage />, reads, '/?count=1&list=1'), {
      [t('inv.list.code')]: 'Count.Enter',
      [t('inv.list.close')]: 'Count.Enter',
      [t('inv.list.requestRecount')]: 'Count.Manage',
    });
  });

  it('normele și grupele de confuzie se scriu cu un singur drept', async () => {
    await expectStockGates(() => open(<CountNormsPage />, { '/api/core/items/lookups': { groups: [{ id: 9, name: 'Lactate' }] } }), {
      [t('inv.norms.percent')]: 'Count.Norms',
      [t('inv.groups.code')]: 'Count.Norms',
      [t('common.save')]: 'Count.Norms',
    });
  });

  it.each([
    ['în ciornă', 1, ['inv.count.start', 'inv.count.saveCommission', 'inv.count.decisionFile']],
    ['în numărare', 2, ['inv.count.closeCounting']],
  ] as const)('inventarul %s se conduce cu dreptul lui', async (_name, status, actions) => {
    const reads = {
      [`${INV}/warehouses`]: { warehouses: [] },
      [`${INV}/counts`]: [count(1, status)],
      [`${INV}/counts/{id}`]: count(1, status),
      '/api/core/employees': { items: [] },
    };
    await expectStockGates(
      () => open(<InventoryCountsPage />, reads, '/?id=1'),
      Object.fromEntries(['inv.count.new', 'inv.count.cancelReason', ...actions].map((label) => [t(label as TextKey), 'Count.Manage' as const])),
    );
  });
});
