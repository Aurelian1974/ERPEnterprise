import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  failWrites,
  noQuestion,
  refusedRow,
  showScreen,
  writes,
} from '../testing/formHarness';
import { expectStockGates, stockPermissions } from '../testing/stockRights';
import { DepotsPage } from './DepotsPage';
import { ItemStockTab } from './ItemStockTab';
import { StockCountTab, StockCustomersTab, StockGeneralTab, StockLotsTab, StockReportsTab } from './StockConfigTabs';
import { WarehousesPage } from './WarehousesPage';

// Gestiunile, depozitele, tabul Stoc al articolului și configurarea stocurilor nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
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
const press = (name: string, area: Pick<typeof screen, 'getByRole'> = screen) => {
  fireEvent.click(area.getByRole('button', { name }));
};
const field = (label: TextKey) => screen.getByLabelText(t(label));
const card = (title: TextKey) => within(screen.getByRole('heading', { name: t(title) }).closest('section') as HTMLElement);
const lastWrite = () => writes.at(-1);
const down = () => {
  throw new Error('Fără rețea');
};

const warehouseItem = (id: number, patch: object = {}) => ({
  id,
  code: `G${String(id)}`,
  name: `Gestiunea ${String(id)}`,
  kind: 1,
  valuationBasis: 1,
  locationId: null,
  locationName: null,
  thirdPartyId: null,
  thirdPartyName: null,
  negativeStockPolicy: 1,
  purpose: 1,
  dimensionValueId: 1,
  isBlocked: false,
  isActive: true,
  ...patch,
});
const warehousePage = (...items: readonly object[]) => ({ warehouses: items, lookups: { locations: [], costCenters: [], returnWarehouses: [] } });

describe('depozitele', () => {
  const location = (id: number, level: number) => ({ id, code: `L${String(id)}`, name: `Locația ${String(id)}`, branchId: null, level, source: 3 });
  const depot = (id: number, ...inside: readonly object[]) => ({
    id,
    code: `D${String(id)}`,
    name: `Depozitul ${String(id)}`,
    locationId: 1,
    locationName: 'Locația 1',
    defaultWarehouseId: 10,
    dimensionValueId: 1,
    isBlocked: false,
    blockReason: null,
    isActive: true,
    warehouses: inside,
    rowVersion: 'A',
  });
  const own = [
    { id: 10, code: 'G10', name: 'Zece' },
    { id: 11, code: 'G11', name: 'Unsprezece' },
  ];
  const page = (level = 2, depots: readonly object[] = [depot(1, ...own), depot(2)]) => ({
    companyLevel: 1,
    overrides: [],
    locations: [location(1, level)],
    depots,
    rules: [],
  });
  const WAREHOUSES = '/api/inventory/warehouses';
  const open = async (warehouses: unknown = warehousePage(warehouseItem(20), warehouseItem(21))) => {
    const view = showScreen(<DepotsPage />, {
      permissions: ['Inv.Warehouse.Manage', 'Inv.Settings.Manage'],
      reads: { '/api/inventory/depots': page(), [WAREHOUSES]: warehouses },
    });
    await screen.findByText('D1 · Depozitul 1');
    await expectClean();
    return view;
  };
  const choice = (index: number) => screen.getAllByLabelText(t('inv.depots.addWarehouse'))[index] as HTMLElement;
  const add = (index: number) => fireEvent.click(screen.getAllByRole('button', { name: t('inv.depots.add') })[index] as HTMLElement);
  const fill = () => {
    type(field('inv.field.code'), 'nou');
    type(field('inv.field.name'), 'Depozit nou');
    type(field('inv.field.location'), '1');
  };

  it('depozitul nou rămâne nesalvat până la salvarea reușită, care golește codul și denumirea', async () => {
    await open();
    fill();
    await expectSaveCycle(() => press(t('inv.depots.new')));
    expect(lastWrite()?.body).toMatchObject({ code: 'NOU', name: 'Depozit nou', locationId: 1 });
    await waitFor(() => expect(field('inv.field.code')).toHaveValue(''));
    expect(field('inv.field.name')).toHaveValue('');
    expect(notify).toHaveBeenCalledWith('Refuzat de server.', 'error');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('common.saved')));
    type(field('inv.field.code'), 'alt');
    await expectDirty();
  });

  it('gestiunea aleasă rămâne la refuz și la „Fă implicită” ori „Scoate”', async () => {
    await open();
    await screen.findAllByRole('option', { name: 'G20 · Gestiunea 20' });
    type(choice(0), '20');
    await expectDirty();
    failWrites(true);
    add(0);
    await waitFor(() => expect(notify).toHaveBeenCalledWith('Refuzat de server.', 'error'));
    expect(choice(0)).toHaveValue('20');
    failWrites(false);
    for (const action of ['inv.depots.makeDefault', 'inv.depots.remove'] as const) {
      const sent = writes.length;
      press(t(action));
      await waitFor(() => expect(writes).toHaveLength(sent + 1));
      await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('common.saved')));
      notify.mockClear();
      expect(choice(0)).toHaveValue('20');
      expect(unsavedChanges.any()).toBe(true);
    }
    add(0);
    await expectClean();
    expect(lastWrite()?.body).toEqual({ depotId: 1, warehouseId: 20, isActive: true });
    await waitFor(() => expect(choice(0)).toHaveValue(''));
  });

  it('gestiunea pusă între timp în alt depozit nu mai e aleasă', async () => {
    const { client } = await open();
    await screen.findAllByRole('option', { name: 'G20 · Gestiunea 20' });
    type(choice(1), '20');
    await expectDirty();
    changeReads({ [WAREHOUSES]: warehousePage(warehouseItem(20, { locationId: 1 }), warehouseItem(21)) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(choice(1)).toHaveValue(''));
    await expectClean();
    expect(screen.getAllByRole('button', { name: t('inv.depots.add') })[1]).toBeDisabled();
  });

  it('trecerea ultimei locații pe gestiune nu ia depozitul început', async () => {
    await open();
    fill();
    changeReads({ '/api/inventory/depots': page(1) });
    press(t('inv.level.toWarehouse'));
    await screen.findByRole('button', { name: t('inv.level.toDepot') });
    expect(field('inv.field.code')).toHaveValue('NOU');
    expect(field('inv.field.location')).toHaveValue('');
    expect(screen.getByRole('button', { name: t('inv.depots.new') })).toBeDisabled();
    expect(unsavedChanges.any()).toBe(true);
  });

  it('gestiunile de ales care nu s-au putut citi se văd ca eroare', async () => {
    await open(down);
    expect(await screen.findByText('Fără rețea', { exact: false })).toBeInTheDocument();
  });
});

describe('tabul Stoc al articolului', () => {
  const STOCK = '/api/inventory/items/{itemId}/stock-settings';
  const company = { id: 1, defaultWarehouseId: null, valuationMethod: 2, trackingMode: 0, minQty: '5', maxQty: null, replenishmentMethod: 0 };
  const stock = (patch: object = {}) => ({
    company: { ...company, isBlockedForIssue: false, rowVersion: 'A', ...patch },
    warehouses: [
      { id: 70, warehouseId: 1, warehouseCode: 'G1', warehouseName: 'Unu', itemVariantId: null, variantCode: null, minQty: '1', maxQty: '2', rowVersion: 'P' },
    ],
    variants: [],
    defaultWarehouses: [{ id: 1, code: 'G1', name: 'Unu' }],
  });
  const tab = (itemId: number) => <ItemStockTab itemId={itemId} active canManage />;
  const open = async (first: object = {}) => {
    let current = stock(first);
    const view = showScreen(tab(1), {
      permissions: stockPermissions,
      reads: { [STOCK]: () => current },
      writes: {
        [STOCK]: () => {
          current = stock({ minQty: '8', rowVersion: 'B' });
          return { id: 1, rowVersion: 'B' };
        },
      },
    });
    await screen.findByRole('button', { name: t('inv.item.addThreshold') });
    await expectClean();
    return view;
  };
  /** Primul câmp e al firmei, al doilea al pragului nou. */
  const min = (index: number) => screen.getAllByLabelText(t('inv.item.min'))[index] as HTMLElement;
  const threshold = () => {
    type(field('inv.col.warehouse'), '1');
    type(min(1), '3');
  };
  const addThreshold = () => press(t('inv.item.addThreshold'));
  const save = () => press(t('common.save'));

  it('datele firmei rămân nesalvate până la salvarea reușită, fără să piardă pragul început', async () => {
    await open();
    threshold();
    type(min(0), '8');
    await expectDirty();
    save();
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('common.saved')));
    expect(lastWrite()?.body).toMatchObject({ minQty: '8', rowVersion: 'A' });
    expect(min(1)).toHaveValue('3');
    expect(field('inv.col.warehouse')).toHaveValue('1');
    expect(unsavedChanges.any()).toBe(true);
    await expectSaveCycle(addThreshold);
    expect(lastWrite()?.body).toMatchObject({ warehouseId: 1, minQty: '3' });
    await waitFor(() => expect(min(1)).toHaveValue(''));
  });

  it('ciclul salvării firmei', async () => {
    await open();
    type(min(0), '8');
    await expectSaveCycle(save);
  });

  it('adăugarea și ștergerea unui prag nu pierd datele firmei', async () => {
    await open();
    type(min(0), '8');
    threshold();
    addThreshold();
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('common.saved')));
    notify.mockClear();
    press(t('inv.depots.remove'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('common.saved')));
    expect(lastWrite()?.body).toEqual({ rowVersion: 'P' });
    expect(min(0)).toHaveValue('8');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('a doua salvare, după o recitire eșuată, pleacă cu versiunea primită', async () => {
    await open();
    type(min(0), '8');
    changeReads({ [STOCK]: down });
    save();
    await expectClean();
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
    type(min(0), '9');
    await expectDirty();
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(lastWrite()?.body).toMatchObject({ minQty: '9', rowVersion: 'B' });
  });

  it('o recitire păstrează ce s-a scris și aduce restul', async () => {
    const { client } = await open();
    type(min(0), '8');
    changeReads({ [STOCK]: stock({ maxQty: '50', rowVersion: 'C' }) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getAllByLabelText(t('inv.item.max'))[0]).toHaveValue('50'));
    expect(min(0)).toHaveValue('8');
    save();
    await waitFor(() => expect(lastWrite()?.body).toMatchObject({ minQty: '8', maxQty: '50', rowVersion: 'C' }));
  });

  it('alt articol pornește de la datele lui', async () => {
    function Switch() {
      const [id, setId] = useState(1);
      return (
        <>
          <button type="button" onClick={() => setId(id === 1 ? 2 : 1)}>
            alt articol
          </button>
          {tab(id)}
        </>
      );
    }
    showScreen(<Switch />, { permissions: stockPermissions, reads: { [STOCK]: stock() } });
    await screen.findByRole('button', { name: t('inv.item.addThreshold') });
    // Al doilea articol e deja citit: formularul nu trece prin „Se încarcă…”.
    press('alt articol');
    await screen.findByRole('button', { name: t('inv.item.addThreshold') });
    press('alt articol');
    await screen.findByRole('button', { name: t('inv.item.addThreshold') });
    type(min(0), '8');
    threshold();
    await expectDirty();
    press('alt articol');
    await waitFor(() => expect(min(0)).toHaveValue('5'));
    expect(min(1)).toHaveValue('');
    await expectClean();
  });
});

describe('gestiunile', () => {
  const DETAIL = '/api/inventory/warehouses/{id}';
  const KEEPERS = `${DETAIL}/keepers`;
  const detail = (id: number, patch: object = {}) => ({
    ...warehouseItem(id),
    companyId: 1,
    retailPriceListId: null,
    isOwnGoods: true,
    defaultCostCenterId: null,
    blockReason: null,
    blockedAt: null,
    deliveryOrderMode: 1,
    returnWarehouseId: null,
    hasMovements: false,
    createdAt: '2026-01-10T10:00:00Z',
    modifiedAt: null,
    modifiedByName: null,
    rowVersion: 'A',
    ...patch,
  });
  const keepers = { keepers: [], handovers: [], employees: [{ id: 5, name: 'Ion Pop', leaveDate: null }] };
  const handover = { id: 90, handoverDate: '2026-12-26', toEmployeeId: 5, toEmployeeName: 'Ion Pop', requiresCount: false, status: 1, rowVersion: 'H' };
  type ById = { readonly params: { readonly path: { readonly id: number } } };
  const open = async (at = '/?id=1') => {
    let first = detail(1);
    const change = (patch: object, version: string) => () => {
      first = { ...first, ...patch, rowVersion: version };
      return { id: 1, rowVersion: version };
    };
    const view = showScreen(<WarehousesPage />, {
      at,
      permissions: ['Inv.Warehouse.Manage', 'Inv.Warehouse.Block', 'Inv.Warehouse.Keeper'],
      reads: {
        '/api/inventory/warehouses': (init: { params?: { query?: { Search?: string } } }) =>
          init.params?.query?.Search === undefined ? warehousePage(warehouseItem(1), warehouseItem(2)) : down(),
        [DETAIL]: (init: ById) => (init.params.path.id === 1 ? first : detail(init.params.path.id)),
        [KEEPERS]: keepers,
      },
      writes: {
        [DETAIL]: change({ name: 'Magazia' }, 'B'),
        [`${DETAIL}/block`]: change({ isBlocked: true, blockReason: 'Inventar' }, 'C'),
        [`${DETAIL}/handovers`]: change({ isBlocked: true, blockReason: 'Predare gestiune' }, 'D'),
      },
    });
    await screen.findByRole('button', { name: 'G2' });
    if (at !== '/') {
      await screen.findByRole('form', { name: 'G1' });
    }
    await expectClean();
    return view;
  };
  const tab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(key) }));
  const save = () => press(t('common.save'));
  const area = (key: TextKey) => screen.getAllByLabelText(t(key))[0] as HTMLElement;
  const nameField = () => screen.getByLabelText(`${t('inv.field.name')} *`);

  it('datele gestiunii rămân nesalvate până la salvarea reușită', async () => {
    await open();
    type(nameField(), 'Magazia');
    await expectSaveCycle(save);
    expect(lastWrite()?.body).toMatchObject({ name: 'Magazia', rowVersion: 'A' });
    expect(notify).toHaveBeenCalledWith('Refuzat de server.', 'error');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('common.saved')));
  });

  it('a doua salvare, după o recitire eșuată, pleacă cu versiunea primită; „Anulează” revine la ce s-a salvat', async () => {
    await open();
    type(nameField(), 'Magazia');
    changeReads({ [DETAIL]: down });
    save();
    await expectClean();
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
    type(nameField(), 'Alta');
    await expectDirty();
    press(t('common.cancel'));
    expect(nameField()).toHaveValue('Magazia');
    await expectClean();
    type(nameField(), 'Alta');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(lastWrite()?.body).toMatchObject({ name: 'Alta', rowVersion: 'B' });
  });

  it('blocarea nu pierde ce s-a scris, iar salvarea pleacă apoi cu versiunea nouă', async () => {
    await open();
    type(nameField(), 'Magazia');
    press(t('inv.block'));
    type(field('inv.blockReason'), 'Inventar');
    press(t('inv.block'));
    await screen.findByRole('button', { name: t('inv.unblock') });
    expect(nameField()).toHaveValue('Magazia');
    expect(unsavedChanges.any()).toBe(true);
    save();
    await expectClean();
    expect(lastWrite()?.body).toMatchObject({ name: 'Magazia', rowVersion: 'C' });
  });

  it('câmpul schimbat și de altcineva nu se suprascrie: salvarea pleacă cu versiunea veche, „Anulează” aduce datele noi', async () => {
    const { client } = await open();
    type(nameField(), 'Magazia');
    await expectDirty();
    changeReads({ [DETAIL]: detail(1, { name: 'A colegului', rowVersion: 'X' }) });
    await act(() => client.invalidateQueries());
    await screen.findByRole('heading', { name: /A colegului/ });
    expect(nameField()).toHaveValue('Magazia');
    failWrites(true);
    save();
    await waitFor(() => expect(lastWrite()?.body).toMatchObject({ name: 'Magazia', rowVersion: 'A' }));
    press(t('common.cancel'));
    await waitFor(() => expect(nameField()).toHaveValue('A colegului'));
    await expectClean();
    type(nameField(), 'Magazia');
    save();
    await waitFor(() => expect(lastWrite()?.body).toMatchObject({ rowVersion: 'X' }));
  });

  it('schimbarea tabului nu pierde nici gestiunea, nici gestionarul, nici predarea începută', async () => {
    await open();
    type(nameField(), 'Magazia');
    tab('inv.tab.keepers');
    await screen.findByRole('button', { name: t('inv.keepers.add') });
    type(area('inv.keepers.employee'), '5');
    type(area('inv.handover.notes'), 'Lipsesc chei');
    tab('partner.tab.history');
    tab('inv.tab.general');
    noQuestion();
    expect(nameField()).toHaveValue('Magazia');
    tab('inv.tab.keepers');
    expect(area('inv.keepers.employee')).toHaveValue('5');
    expect(area('inv.handover.notes')).toHaveValue('Lipsesc chei');
  });

  it('gestionarul nou și predarea se salvează separat, fără să piardă restul fișei', async () => {
    await open();
    tab('inv.tab.keepers');
    await screen.findByRole('button', { name: t('inv.keepers.add') });
    await expectClean();
    type(area('inv.keepers.employee'), '5');
    type(field('inv.keepers.from'), '01.12.2026');
    await expectSaveCycle(() => press(t('inv.keepers.add')));
    expect(lastWrite()?.body).toMatchObject({ warehouseId: 1, employeeId: 5, role: 2, validFrom: '2026-12-01' });
    await waitFor(() => expect(area('inv.keepers.employee')).toHaveValue(''));

    tab('inv.tab.general');
    type(nameField(), 'Magazia');
    tab('inv.tab.keepers');
    type(area('inv.keepers.employee'), '5');
    type(field('inv.handover.to'), '5');
    type(field('inv.handover.date'), '26.12.2026');
    type(field('inv.handover.notes'), 'Lipsesc chei');
    const sent = writes.length;
    press(t('inv.handover.start'));
    await waitFor(() => expect(writes).toHaveLength(sent + 1));
    expect(lastWrite()?.body).toEqual({ warehouseId: 1, handoverDate: '2026-12-26', toEmployeeId: 5, notes: 'Lipsesc chei' });
    // Predarea blochează gestiunea, deci îi schimbă și versiunea.
    await screen.findByRole('button', { name: t('inv.unblock') });
    await waitFor(() => expect(field('inv.handover.notes')).toHaveValue(''));
    expect(area('inv.keepers.employee')).toHaveValue('5');
    expect(nameField()).toHaveValue('Magazia');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('predarea nouă: ciclul salvării și predarea pornită între timp de altcineva', async () => {
    const { client } = await open();
    tab('inv.tab.keepers');
    await screen.findByRole('button', { name: t('inv.keepers.add') });
    type(field('inv.handover.to'), '5');
    type(field('inv.handover.date'), '26.12.2026');
    await expectSaveCycle(() => press(t('inv.handover.start')));
    await waitFor(() => expect(field('inv.handover.date')).toHaveValue(''));
    type(field('inv.handover.notes'), 'Alta');
    await expectDirty();
    changeReads({ [KEEPERS]: { ...keepers, handovers: [handover] } });
    await act(() => client.invalidateQueries());
    await screen.findByRole('button', { name: t('inv.handover.complete') });
    // Formularul predării noi nu mai e pe ecran, deci nu mai ține garda.
    await expectClean();
    press(t('inv.handover.complete'));
    await waitFor(() => expect(lastWrite()).toMatchObject({ call: 'POST /api/inventory/handovers/{id}/complete', body: { rowVersion: 'H' } }));
  });

  it('altă gestiune și gestiunea nouă întreabă, cea deschisă nu', async () => {
    const { router } = await open();
    type(nameField(), 'Magazia');
    await expectDirty();
    press('G1');
    noQuestion();
    for (const other of ['G2', t('inv.warehouses.new')]) {
      press(other);
      await answerLeave(false);
      expect(nameField()).toHaveValue('Magazia');
    }
    press('G2');
    await answerLeave(true);
    expect(await screen.findByRole('form', { name: 'G2' })).toBeInTheDocument();
    expect(router.state.location.search).toBe('?id=2');
    await expectClean();
  });

  it('gestiunea nouă se deschide după salvarea reușită', async () => {
    const { router } = await open('/');
    press(t('inv.warehouses.new'));
    await screen.findByRole('form', { name: t('inv.warehouses.newTitle') });
    type(screen.getByLabelText(`${t('inv.field.code')} *`), 'NOUA');
    type(nameField(), 'Nouă');
    await expectSaveCycle(save);
    await waitFor(() => expect(router.state.location.search).toBe('?id=900'));
    noQuestion();
  });

  it('o căutare eșuată arată eroarea în listă, iar fișa începută rămâne', async () => {
    await open();
    type(nameField(), 'Magazia');
    await expectDirty();
    const search = field('inv.warehouses.search');
    fireEvent.input(search, { target: { value: 'dep' } });
    expect(await screen.findByText('Fără rețea', { exact: false }, { timeout: 3000 })).toBeInTheDocument();
    expect(nameField()).toHaveValue('Magazia');
    expect(screen.queryByText(t('inv.warehouses.empty'))).toBeNull();
  });
});

describe('configurarea', () => {
  const SETTINGS = '/api/inventory/settings';
  const CONFIG = '/api/inventory/configuration';
  const settings = (patch: object = {}) => ({
    defaultValuationMethod: 2,
    stockKeepingLevel: 1,
    defaultNegativeStockPolicy: 1,
    requireCountOnHandover: true,
    backdatingDays: 5,
    backdatingWithRight: false,
    transferMode: 1,
    costRecalcScope: 1,
    landedCostAllocation: 1,
    expiryPickRule: 1,
    expiryWarningDays: 30,
    reservationExpiryDays: 7,
    countFreezeMode: 1,
    rowVersion: 'A',
    autoAllocateWaiting: true,
    reservationWarnDays: 2,
    extras: null,
    retailDischargeMethod: 1,
    ...patch,
  });
  const configuration = {
    identifierTypes: [{ code: 'IMEI', name: 'IMEI', isActive: true }],
    serialRules: [{ id: 1, itemId: 9, itemName: 'Telefon', itemGroupId: null, itemGroupName: null, typeCode: 'IMEI', sortOrder: 1 }],
    shelfLifeRules: [
      { id: 2, partnerId: 3, partnerName: 'Clientul A', itemId: 9, itemName: 'Iaurt', itemGroupId: null, itemGroupName: null, minRemainingDays: 5 },
    ],
    reservationRules: [{ id: 4, partnerId: 6, partnerName: 'Clientul B', expiryDays: 3, priority: 1 }],
  };
  const days = () => screen.getByLabelText(t('inv.cfg.backdatingDays'));
  const general = async () => {
    let current = settings();
    const view = showScreen(<StockGeneralTab />, {
      permissions: stockPermissions,
      reads: { [SETTINGS]: () => current },
      writes: {
        [SETTINGS]: () => {
          current = settings({ backdatingDays: 12, rowVersion: 'B' });
          return { id: 1, rowVersion: 'B' };
        },
        '/api/inventory/retail-discharge-method': () => {
          current = settings({ retailDischargeMethod: 2, rowVersion: 'R' });
          return true;
        },
      },
    });
    await screen.findByRole('heading', { name: t('inv.cfg.general') });
    await expectClean();
    return view;
  };
  const save = () => press(t('common.save'));

  it('setările rămân nesalvate până la salvarea reușită', async () => {
    await general();
    type(days(), '12');
    await expectSaveCycle(save);
    expect(lastWrite()?.body).toMatchObject({ backdatingDays: 12, rowVersion: 'A', extras: { countBlind: true } });
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.cfg.saved')));
  });

  it('pragurile inventarului se arată cu virgulă și pleacă invariant', async () => {
    const extras = {
      countBlind: true,
      countRecountPct: '1.125',
      countRecountValue: '500',
      countApprovalThreshold: '5000.5',
      unidentifiedLotCloseCheck: 1,
      reconciliationTime: '02:00',
      noMovementDays: 180,
    };
    showScreen(<StockCountTab />, { permissions: stockPermissions, reads: { [SETTINGS]: settings({ extras }) } });
    await waitFor(() => expect(field('inv.cfg.recountPct')).toHaveValue('1,125'));
    type(field('inv.cfg.recountValue'), '1.500,5');
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(lastWrite()?.body).toMatchObject({ extras: { ...extras, countRecountValue: '1500.5' } });
  });

  it('metoda de descărcare, salvată separat, nu pierde setările scrise', async () => {
    await general();
    type(days(), '12');
    type(field('inv.cfg.retailDischargeMethod'), '2');
    await waitFor(() => expect(field('inv.cfg.retailDischargeMethod')).toHaveValue('2'));
    expect(lastWrite()?.body).toEqual({ warehouseId: null, method: 2 });
    expect(days()).toHaveValue('12');
    expect(unsavedChanges.any()).toBe(true);
    save();
    await expectClean();
    expect(lastWrite()?.body).toMatchObject({ backdatingDays: 12, rowVersion: 'R' });
  });

  it('a doua salvare, după o recitire eșuată, pleacă cu versiunea primită', async () => {
    await general();
    type(days(), '12');
    changeReads({ [SETTINGS]: down });
    save();
    await expectClean();
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
    type(days(), '20');
    await expectDirty();
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(lastWrite()?.body).toMatchObject({ backdatingDays: 20, rowVersion: 'B' });
  });

  it('refuzul metodei de descărcare se vede lângă ea', async () => {
    await general();
    failWrites(true);
    type(field('inv.cfg.retailDischargeMethod'), '2');
    expect(await card('inv.cfg.retailDischarge').findByText('Refuzat de server.')).toBeInTheDocument();
  });

  it('regula de identificatori nouă rămâne la refuz și la ștergerea alteia', async () => {
    showScreen(<StockLotsTab />, { permissions: stockPermissions, reads: { [SETTINGS]: settings(), [CONFIG]: configuration } });
    await screen.findByText('Telefon');
    await expectClean();
    type(screen.getByLabelText('varianta'), '7');
    type(field('inv.cfg.identifierType'), 'IMEI');
    fireEvent.click(field('inv.cfg.onDocuments'));
    await expectDirty();
    press(t('common.delete'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.cfg.deleted')));
    expect(lastWrite()?.body).toMatchObject({ itemId: 9, delete: true });
    expect(screen.getByLabelText('varianta')).toHaveValue('7');
    expect(unsavedChanges.any()).toBe(true);
    await expectSaveCycle(() => press(t('inv.cfg.addRule')));
    expect(lastWrite()?.body).toMatchObject({ itemId: 1007, typeCode: 'IMEI', sortOrder: 100, onDocuments: true, delete: false });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.cfg.saved')));
  });

  it('regulile clienților: fiecare formular are garda lui, iar ștergerea nu o atinge', async () => {
    showScreen(<StockCustomersTab />, { permissions: stockPermissions, reads: { [SETTINGS]: settings(), [CONFIG]: configuration } });
    await screen.findByText('Clientul A');
    await expectClean();
    const shelf = card('inv.cfg.shelfLife');
    const rules = card('inv.cfg.reservationRules');
    type(shelf.getByLabelText(t('inv.cfg.customer')), '3');
    type(shelf.getByLabelText('varianta'), '7');
    type(shelf.getByLabelText(t('inv.cfg.minDays')), '30');
    await expectDirty();
    for (const list of [shelf, rules]) {
      press(t('common.delete'), list);
      await waitFor(() => expect(notify).toHaveBeenCalledWith(t('inv.cfg.deleted')));
      notify.mockClear();
      expect(unsavedChanges.any()).toBe(true);
    }
    await expectSaveCycle(() => press(t('inv.cfg.addRule'), shelf));
    expect(lastWrite()?.body).toEqual({ partnerId: 3, itemId: 1007, itemGroupId: null, minRemainingDays: 30 });
    type(rules.getByLabelText(t('inv.cfg.customer')), '6');
    type(rules.getByLabelText(t('inv.cfg.priority')), '2');
    await expectSaveCycle(() => press(t('inv.cfg.addRule'), rules));
    expect(lastWrite()?.body).toEqual({ partnerId: 6, expiryDays: null, priority: 2 });
  });

  it('un număr nevalid nu se trimite: fără valoare, regula clientului s-ar șterge', async () => {
    showScreen(<StockCustomersTab />, { permissions: stockPermissions, reads: { [SETTINGS]: settings(), [CONFIG]: configuration } });
    await screen.findByText('Clientul A');
    const shelf = card('inv.cfg.shelfLife');
    const rules = card('inv.cfg.reservationRules');
    const add = (area: typeof shelf) => area.getByRole('button', { name: t('inv.cfg.addRule') });
    type(shelf.getByLabelText(t('inv.cfg.customer')), '3');
    type(shelf.getByLabelText('varianta'), '7');
    type(shelf.getByLabelText(t('inv.cfg.minDays')), 'zece');
    expect(add(shelf)).toBeDisabled();
    expect(shelf.getByLabelText(t('inv.cfg.minDays'))).toHaveAttribute('aria-invalid', 'true');
    type(rules.getByLabelText(t('inv.cfg.customer')), '6');
    for (const label of ['inv.cfg.reservationExpiry', 'inv.cfg.priority'] as const) {
      type(rules.getByLabelText(t(label)), '3 zile');
      expect(add(rules)).toBeDisabled();
      expect(rules.getByLabelText(t(label))).toHaveAttribute('aria-invalid', 'true');
      type(rules.getByLabelText(t(label)), '3');
      expect(add(rules)).toBeEnabled();
      expect(rules.getByLabelText(t(label))).toHaveAttribute('aria-invalid', 'false');
    }
  });

  const BUCKETS = '/api/inventory/aging-buckets';
  const buckets = [
    { fromDays: 0, depreciationPct: '0' },
    { fromDays: 90, depreciationPct: '10' },
  ];

  it('intervalele de vechime rămân nesalvate până la salvarea reușită', async () => {
    showScreen(<StockReportsTab />, {
      permissions: stockPermissions,
      reads: { [SETTINGS]: settings(), [BUCKETS]: buckets },
      writes: { [BUCKETS]: [buckets[0]] },
    });
    const area = () => card('inv.cfg.agingBuckets');
    await waitFor(() => expect(area().getAllByLabelText(t('inv.cfg.depreciationPct'))).toHaveLength(2));
    await expectClean();
    type(area().getAllByLabelText(t('inv.cfg.depreciationPct'))[1] as HTMLElement, '120');
    press(t('common.save'), area());
    expect(area().getByText(t('inv.cfg.buckets.pct'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(area().getAllByLabelText(t('inv.cfg.depreciationPct'))[1] as HTMLElement, '12,5');
    await expectSaveCycle(() => press(t('common.save'), area()));
    expect(lastWrite()?.body).toEqual({ buckets: [buckets[0], { fromDays: 90, depreciationPct: '12.5' }] });
    await waitFor(() => expect(area().getAllByLabelText(t('inv.cfg.depreciationPct'))).toHaveLength(1));
  });

  it('intervalele pleacă ordonate după zile, iar refuzul are poziția din tabel (R260)', async () => {
    showScreen(<StockReportsTab />, {
      permissions: stockPermissions,
      reads: { [SETTINGS]: settings(), [BUCKETS]: [buckets[0], { fromDays: 30, depreciationPct: '5' }, buckets[1]] },
      writes: { [BUCKETS]: refusedRow({ 'buckets[1].depreciationPct': 'Rândul 2: Procentul: cel mult 100.' }) },
    });
    const area = () => card('inv.cfg.agingBuckets');
    await waitFor(() => expect(area().getAllByLabelText(t('inv.cfg.fromDays'))).toHaveLength(3));
    type(area().getAllByLabelText(t('inv.cfg.fromDays'))[1] as HTMLElement, '120');
    press(t('common.save'), area());
    expect(await area().findByText(/Rândul 3: Procentul: cel mult 100\./)).toBeInTheDocument();
    expect(lastWrite()?.body).toMatchObject({ buckets: [{ fromDays: 0 }, { fromDays: 90 }, { fromDays: 120 }] });
  });

  it('fără intervalele citite nu se poate adăuga sau salva: lista trimisă ar șterge-o pe cea de pe server', async () => {
    showScreen(<StockReportsTab />, { permissions: stockPermissions, reads: { [SETTINGS]: settings(), [BUCKETS]: down } });
    const area = card('inv.cfg.agingBuckets');
    expect(await area.findByText('Fără rețea', { exact: false })).toBeInTheDocument();
    expect(area.getByRole('button', { name: t('inv.cfg.addBucket') })).toBeDisabled();
    expect(area.getByRole('button', { name: t('common.save') })).toBeDisabled();
  });
});

describe('drepturile configurării', () => {
  const reads = {
    '/api/inventory/settings': {},
    '/api/inventory/configuration': {
      identifierTypes: [],
      serialRules: [{ id: 1, itemId: 9, itemName: 'Telefon', typeCode: 'IMEI', sortOrder: 1 }],
      shelfLifeRules: [{ id: 2, partnerId: 3, partnerName: 'Clientul A', itemId: 9, itemName: 'Iaurt', minRemainingDays: 5 }],
      reservationRules: [],
    },
  };

  it('regulile de identificatori și valabilitatea pe client au fiecare dreptul lor', async () => {
    await expectStockGates(
      async () => {
        showScreen(<StockLotsTab />, { permissions: stockPermissions, reads });
        await screen.findByText('Telefon');
      },
      { [t('common.delete')]: 'Settings.SerialIdentifiers', [t('inv.cfg.addRule')]: 'Settings.SerialIdentifiers' },
    );
    await expectStockGates(
      async () => {
        showScreen(<StockCustomersTab />, { permissions: stockPermissions, reads });
        await screen.findByText('Clientul A');
      },
      { [t('common.delete')]: 'ItemSettings.Manage', [t('inv.cfg.minDays')]: 'ItemSettings.Manage' },
    );
  });
});
