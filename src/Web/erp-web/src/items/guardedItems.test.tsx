import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { ItemFamiliesPage } from './ItemFamiliesPage';
import { ItemsPage } from './ItemsPage';
import { VariantGrid, type VariantGridLine } from './VariantGrid';

// Fișa articolului cu taburile ei, familiile de articole și grila de variante (UI-18, R236-7).

const download = vi.hoisted(() => vi.fn());

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', () => ({ downloadFile: download }));
// Utilizatorul din harness nu are noduri și module: aici vede toată firma, cu Stocuri și Achiziții licențiate.
vi.mock('react-router', async (original) => {
  const router = await original<typeof import('react-router')>();
  return { ...router, useOutletContext: () => ({ ...router.useOutletContext<object>(), companies: [], nodes: [], modules: ['Inventory', 'Purchasing'] }) };
});
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('./CnCodePicker', () => ({
  CnCodePicker: ({ value, onChange }: { value: string | null; onChange: (code: string | null) => void }) => (
    <input aria-label="cod NC8" value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? null : e.target.value)} />
  ),
}));
// Lista Syncfusion nu se desenează în jsdom: fiecare rând e un buton care îl alege.
vi.mock('@syncfusion/ej2-react-grids', async (original) => ({
  ...(await original<object>()),
  GridComponent: ({ dataSource, rowSelected }: { dataSource: readonly { id: number }[]; rowSelected: (args: { data: unknown }) => void }) => (
    <ul>
      {dataSource.map((row) => (
        <li key={row.id}>
          <button type="button" onClick={() => rowSelected({ data: row })}>{`rândul ${String(row.id)}`}</button>
        </li>
      ))}
    </ul>
  ),
}));
// Taburile altor module: aici contează numai că fișa le ține montate.
const foreignTab = vi.hoisted(() => (label: string) => {
  const Tab = () => <input aria-label={label} defaultValue="" />;
  return Tab;
});
vi.mock('../inventory/ItemStockTab', () => ({ ItemStockTab: foreignTab('stoc') }));
vi.mock('../purchasing/ItemPurchaseTab', () => ({ ItemPurchaseTab: foreignTab('achiziții') }));
vi.mock('../dimensions/DefaultDimensions', () => ({ DefaultDimensionsTab: foreignTab('dimensiuni') }));

beforeEach(() => download.mockReset());
afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(key) }));
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const calls = () => writes.map((w) => w.call);
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const broken = () => {
  throw new Error('citire eșuată');
};
const pressIn = (scope: HTMLElement, key: TextKey) => {
  fireEvent.click(within(scope).getByRole('button', { name: t(key) }));
};
/** Salvarea reușește, iar recitirea pică: ce urmează pornește de la ce s-a salvat, nu de la ce era pe ecran la deschidere. */
const settled = async (count: number) => {
  await waitFor(() => expect(writes).toHaveLength(count));
  await waitFor(() => expect(screenLock.isLocked()).toBe(false));
};

const lookups = {
  vatRates: [{ id: 1, code: 'S21', name: 'Standard', percent: '21', category: 'S', validFrom: '2025-08-01', validTo: null }],
  units: [
    { id: 1, code: 'BUC', name: 'bucată', uneceCode: 'H87', isActive: true },
    { id: 2, code: 'BAX', name: 'bax', uneceCode: 'XBX', isActive: true },
    { id: 3, code: 'PAL', name: 'palet', uneceCode: 'XPX', isActive: true },
  ],
  uomSets: [
    {
      id: 1,
      code: 'BUC',
      name: 'Bucăți',
      isActive: true,
      lines: [{ uomId: 1, factorToBase: '1', isBase: true, isDefaultSales: true, isDefaultPurchase: true, isDefaultPos: true }],
    },
  ],
  groups: [],
  properties: [
    { id: 10, code: 'GUST', name: 'Gust', dataType: 1, appliesTo: 3, section: 'Comercial', sortOrder: 10, isRequired: false, isFilterable: false },
    { id: 11, code: 'RAFT', name: 'Raft', dataType: 1, appliesTo: 3, section: 'Comercial', sortOrder: 20, isRequired: false, isFilterable: false },
  ],
  options: [],
  users: [],
};
const barcodes = [
  { id: 21, itemId: 7, barcode: '111', barcodeType: 4, uomId: null, variantId: null, isActive: true, rowVersion: 'B1' },
  { id: 22, itemId: 7, barcode: '222', barcodeType: 4, uomId: null, variantId: null, isActive: true, rowVersion: 'B1' },
];
const item = (patch: object = {}) => ({
  id: 7,
  code: 'APA05',
  name: 'Apă 0,5',
  itemType: 1,
  uomSetId: 1,
  baseUomId: 1,
  defaultVatRateId: 1,
  itemGroupId: null,
  pricePrecision: null,
  quantityPrecision: null,
  isStockable: true,
  cnCode: null,
  depositItemId: null,
  netWeightKg: '0.5',
  grossWeightKg: null,
  volumeM3: null,
  isActive: true,
  createdAt: '2026-01-01T08:00:00Z',
  modifiedByName: 'Ana',
  lastChangedAt: '2026-12-01T08:00:00Z',
  rowVersion: 'V1',
  uoms: [],
  barcodes,
  properties: [],
  ownerLevel: 0,
  ownerNodeId: null,
  ownerName: null,
  itemFamilyId: 3,
  itemFamilyName: 'Apă',
  cnCodeOverridden: false,
  countryOfOriginCode: 'RO',
  tradeInfoRowVersion: 'T1',
  ...patch,
});
const model = (patch: { readonly header?: object; readonly allowed?: readonly object[]; readonly volume?: string | null } = {}) => ({
  header: { itemId: 7, itemFamilyId: 3, firstUsedAt: null, variantCreationMode: 1, collapseSingleGroup: false, lockedAt: null, ...patch.header },
  slots: [{ slot: 1, attributeId: 70, attributeName: 'Mărime', valueListId: 2 }],
  attributes: [
    {
      attributeId: 71,
      code: 'VOLUM',
      name: 'Volum',
      dataType: 1,
      valueListId: null,
      isRequired: false,
      templateCode: 'V',
      sortOrder: 10,
      numberValue: patch.volume === undefined ? '2.500000' : patch.volume,
      textValue: null,
      valueId: null,
    },
    {
      attributeId: 72,
      code: 'GAMA',
      name: 'Gama',
      dataType: 2,
      valueListId: null,
      isRequired: false,
      templateCode: 'G',
      sortOrder: 20,
      numberValue: null,
      textValue: 'Plată',
      valueId: null,
    },
  ],
  allowed: patch.allowed ?? [{ slot: 1, valueId: 91 }],
  palette: [],
});
const variant = (id: number, code: string, patch: object = {}) => ({
  id,
  itemId: 7,
  uid: `u${String(id)}`,
  code,
  name: `Varianta ${code}`,
  isActive: true,
  axis1ValueId: 91,
  axis2ValueId: null,
  axis3ValueId: null,
  axisText: 'S',
  firstUsedAt: null,
  barcodeCount: 0,
  rowVersion: 'R1',
  ...patch,
});
const variants = (...rows: readonly object[]) => ({
  variants: rows,
  slots: [{ slot: 1, attributeId: 70, attributeName: 'Mărime', valueListId: 2, variantCreationMode: 1 }],
  allowed: [
    { slot: 1, valueId: 91, code: 'S', name: 'Mic', colorHex: null, groupId: null, sortOrder: 1 },
    { slot: 1, valueId: 92, code: 'M', name: 'Mediu', colorHex: null, groupId: null, sortOrder: 2 },
  ],
});
const sizes = {
  list: { id: 2, code: 'MARIMI', name: 'Mărimi', isActive: true, groups: 0, vals: 3, rowVersion: 'L1' },
  groups: [],
  values: ['Mic', 'Mediu', 'Mare'].map((name, i) => ({
    id: 91 + i,
    valueListId: 2,
    code: name.slice(0, 2),
    name,
    isActive: true,
    sortOrder: i,
    rowVersion: 'L1',
  })),
};
const families = [
  { id: 3, code: 'APA', name: 'Apă', cnCode: '22011011', isActive: true, activeItems: 5, followingItems: 4, rowVersion: 'F1', axes: 'Mărime' },
  { id: 4, code: 'SUC', name: 'Suc', cnCode: null, isActive: true, activeItems: 1, followingItems: 0, rowVersion: 'F1', axes: null },
];

const showItem = (reads: Readonly<Record<string, unknown>> = {}, at = '/?id=7', writeAnswers: Readonly<Record<string, unknown>> = {}) => {
  const view = showScreen(<ItemsPage />, {
    reads: {
      '/api/core/owner-options/{entity}': { companyName: 'Demo', nodes: [] },
      '/api/core/items/lookups': lookups,
      '/api/core/items': {
        items: [7, 8].map((id) => ({
          id,
          code: `C${String(id)}`,
          name: `Articolul ${String(id)}`,
          itemType: 1,
          isStockable: true,
          vatPercent: '21',
          isActive: true,
          ownerLevel: 0,
          ownerName: null,
        })),
        total: 2,
        activeCount: 2,
      },
      '/api/core/items/{id}': (init: { params: { path: { id: number } } }) => item({ id: init.params.path.id }),
      '/api/core/items/{id}/model': model(),
      '/api/core/items/{id}/variants': variants(variant(31, 'SKU1'), variant(32, 'SKU2')),
      '/api/core/value-lists/{id}': sizes,
      '/api/core/item-families': families,
      '/api/core/items/{id}/block': { blockedFor: 0, reason: null, blockedAt: null, blockedByName: null, rowVersion: null },
      ...reads,
    },
    permissions: ['Core.Item.Manage', 'Core.Dimension.Manage', 'Inv.Warehouse.View'],
    path: '/',
    at,
    writes: writeAnswers,
  });
  return view;
};
const openItem = async (...args: Parameters<typeof showItem>) => {
  const view = showItem(...args);
  await screen.findByRole('form', { name: 'Apă 0,5' });
  return view;
};
const itemForm = () => document.querySelector<HTMLElement>('#item-form form') as HTMLElement;
const nameField = () => within(itemForm()).getByLabelText(t('item.field.name'));
const weight = () => within(itemForm()).getByLabelText(t('item.field.netWeight', { uom: 'BUC' }));

describe('fișa articolului: datele generale, UM și proprietățile', () => {
  it('se păzește de la prima editare, iar salvarea eșuată păstrează ce s-a scris', async () => {
    await openItem();
    await expectClean();
    type(nameField(), 'Apă plată');
    await expectSaveCycle(() => pressIn(itemForm(), 'common.save'));
    expect(calls().at(-1)).toBe('PUT /api/core/items/{id}');
    expect(lastBody()).toMatchObject({ id: 7, name: 'Apă plată', rowVersion: 'V1' });
  });

  it('salvarea oprită de un câmp din alt tab deschide tab-ul lui (R232)', async () => {
    await openItem();
    type(weight(), 'abc');
    openTab('item.tab.properties');
    pressIn(itemForm(), 'common.save');
    await waitFor(() => expect(screen.getByRole('tab', { name: t('item.tab.uom') })).toHaveAttribute('aria-selected', 'true'));
    expect(weight()).toBeInvalid();
    expect(writes).toHaveLength(0);
  });

  it('conversia fără unitate aleasă, din alt tab, se vede la salvare: tab-ul ei, câmpul și motivul (R232)', async () => {
    await openItem();
    const inForm = () => within(itemForm());
    fireEvent.click(inForm().getByRole('button', { name: t('item.uom.addException'), hidden: true }));
    type(inForm().getByLabelText(`${t('item.uom.col.factor', { base: 'BUC' })} 1`), '6');
    openTab('item.tab.properties');
    pressIn(itemForm(), 'common.save');
    await waitFor(() => expect(screen.getByRole('tab', { name: t('item.tab.uom') })).toHaveAttribute('aria-selected', 'true'));
    const unit = inForm().getByLabelText(`${t('item.uom.col.uom')} 1`);
    expect(unit).toBeInvalid();
    expect(within(unit.closest('td') as HTMLElement).getByRole('alert')).toHaveTextContent(t('common.required'));
    expect(writes).toHaveLength(0);
  });

  it('salvare reușită cu recitirea eșuată: ce se scrie apoi rămâne și pleacă cu versiunea nouă', async () => {
    const { client } = await openItem();
    type(nameField(), 'Apă plată');
    changeReads({ '/api/core/items/{id}': broken });
    pressIn(itemForm(), 'common.save');
    await settled(1);
    await expectClean();
    type(weight(), '0,6');
    await expectDirty();
    // „Anulează” revine la ce s-a salvat, nu la ce era pe ecran înaintea salvării.
    pressIn(itemForm(), 'common.cancel');
    await expectClean();
    expect(shown('Apă plată')).toBe(true);
    type(weight(), '0,6');
    pressIn(itemForm(), 'common.save');
    await settled(2);
    expect(lastBody()).toMatchObject({ name: 'Apă plată', netWeightKg: '0.6', rowVersion: 'NOU' });
    type(weight(), '0,7');
    changeReads({ '/api/core/items/{id}': item({ name: 'Apă plată', netWeightKg: '0.6', rowVersion: 'NOU' }) });
    await rereadAll(client);
    expect(shown('0,7')).toBe(true);
    pressIn(itemForm(), 'common.save');
    await settled(3);
    expect(lastBody()).toMatchObject({ netWeightKg: '0.7', rowVersion: 'NOU' });
  });

  it('un coleg schimbă alt câmp: valoarea lui intră în formular, iar ce s-a scris aici rămâne', async () => {
    const { client } = await openItem();
    type(weight(), '0,6');
    fireEvent.click(within(itemForm()).getByRole('button', { name: t('item.uom.addException'), hidden: true }));
    type(within(itemForm()).getByLabelText(`${t('item.uom.col.factor', { base: 'BUC' })} 1`), '6');
    type(within(itemForm()).getByLabelText('Gust'), 'lămâie');
    changeReads({ '/api/core/items/{id}': item({ name: 'Al colegului', properties: [{ propertyDefinitionId: 11, valueText: 'A1' }], rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(shown('Al colegului')).toBe(true);
    expect(shown('A1')).toBe(true);
    expect(shown('0,6')).toBe(true);
    expect(shown('6')).toBe(true);
    expect(shown('lămâie')).toBe(true);
    await expectDirty();
    fireEvent.change(within(itemForm()).getByLabelText(`${t('item.uom.col.uom')} 1`), { target: { value: '2' } });
    pressIn(itemForm(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Al colegului', netWeightKg: '0.6', rowVersion: 'V2', uoms: [{ uomId: 2, factorToBase: '6' }] });
    expect(lastBody().properties).toMatchObject([
      { propertyDefinitionId: 10, valueText: 'lămâie' },
      { propertyDefinitionId: 11, valueText: 'A1' },
    ]);
  });

  it('un coleg schimbă același câmp: salvarea pleacă cu versiunea veche, deci serverul o refuză', async () => {
    const { client } = await openItem();
    type(nameField(), 'Al meu');
    changeReads({ '/api/core/items/{id}': item({ name: 'Al colegului', rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(shown('Al meu')).toBe(true);
    pressIn(itemForm(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Al meu', rowVersion: 'V1' });
  });

  it('„Anulează” după schimbarea colegului aduce datele lui, cu versiunea lor', async () => {
    const { client } = await openItem();
    type(nameField(), 'Al meu');
    changeReads({ '/api/core/items/{id}': item({ name: 'Al colegului', rowVersion: 'V2' }) });
    await rereadAll(client);
    pressIn(itemForm(), 'common.cancel');
    expect(shown('Al colegului')).toBe(true);
    await expectClean();
    type(weight(), '0,9');
    pressIn(itemForm(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Al colegului', rowVersion: 'V2' });
  });

  it('codul CPV se salvează pe loc, fără să ia ce e scris în fișă', async () => {
    const { gate, open } = held();
    await openItem({ '/api/core/cpv-codes': [{ code: '15981000-8', level: 1, nameRo: 'Apă minerală', nameEn: '' }] }, undefined, {
      '/api/core/items/{id}/cpv-code': () => gate,
    });
    type(nameField(), 'Scris');
    type(screen.getByLabelText(t('item.cpvSearch')), 'apa');
    fireEvent.click(await screen.findByRole('button', { name: /15981000-8/ }));
    changeReads({ '/api/core/items/{id}': item({ cpvCode: '15981000-8', cpvName: 'Apă minerală', rowVersion: 'V2' }) });
    await expectLockedUntil(open);
    expect(calls()).toEqual(['PUT /api/core/items/{id}/cpv-code']);
    expect(shown('Scris')).toBe(true);
    await expectDirty();
    pressIn(itemForm(), 'common.save');
    await settled(2);
    expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V2' });
  });

  it('căutarea CPV eșuată se vede', async () => {
    await openItem({ '/api/core/cpv-codes': broken });
    type(screen.getByLabelText(t('item.cpvSearch')), 'apa');
    expect(await within(itemForm()).findByRole('alert')).toBeInTheDocument();
  });

  it('alt articol și articolul nou întreabă', async () => {
    await openItem();
    type(nameField(), 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'Articolul 8' }));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: t('item.new') }));
    await answerLeave(true);
    expect(await screen.findByRole('form', { name: t('item.newTitle') })).toBeInTheDocument();
    expect(shown('Scris')).toBe(false);
  });

  it('articol nou: „Anulează” nu întreabă, iar salvarea deschide fișa lui', async () => {
    const { router } = showItem({}, '/?nou=1', { '/api/core/items': { id: 8, rowVersion: 'V1' } });
    await screen.findByRole('form', { name: t('item.newTitle') });
    type(nameField(), 'Nou');
    await expectDirty();
    pressIn(itemForm(), 'common.cancel');
    noQuestion();
    await waitFor(() => expect(router.state.location.search).toBe(''));
    fireEvent.click(screen.getByRole('button', { name: t('item.new') }));
    await screen.findByRole('form', { name: t('item.newTitle') });
    type(nameField(), 'Nou');
    await expectSaveCycle(() => pressIn(itemForm(), 'common.save'));
    await waitFor(() => expect(router.state.location.search).toBe('?id=8'));
  });

  it('articol nou: obiectul de inventar (tipul 9) se salvează, iar codul de bare greșit oprește salvarea pe câmpul lui', async () => {
    showItem({}, '/?nou=1', { '/api/core/items': { id: 8, rowVersion: 'V1' } });
    await screen.findByRole('form', { name: t('item.newTitle') });
    const barcode = () => within(itemForm()).getByLabelText(t('item.field.barcode'));
    type(nameField(), 'Scaun');
    type(within(itemForm()).getByLabelText(t('item.field.type')), '9');
    type(barcode(), '5941234500019');
    pressIn(itemForm(), 'common.save');
    await waitFor(() => expect(barcode()).toBeInvalid());
    expect(writes).toHaveLength(0);
    type(barcode(), '5941234500018');
    pressIn(itemForm(), 'common.save');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(lastBody()).toMatchObject({ itemType: 9, barcode: '5941234500018' });
  });

  it('trecerea prin toate taburile păstrează ce s-a scris, și în cele ale altor module', async () => {
    await openItem();
    type(nameField(), 'Scris');
    openTab('inv.item.tab');
    type(screen.getByLabelText('stoc'), '77');
    openTab('tab.dimensions');
    type(screen.getByLabelText('dimensiuni'), '55');
    openTab('item.tab.trade');
    type(await screen.findByLabelText(new RegExp(t('item.trade.origin').slice(0, 14))), 'DE');
    for (const key of [
      'item.tab.uom',
      'item.tab.properties',
      'item.tab.barcodes',
      'item.tab.variants',
      'item.tab.references',
      'item.tab.block',
      'item.tab.history',
    ] as const) {
      openTab(key);
    }
    noQuestion();
    expect(shown('Scris')).toBe(true);
    expect(shown('55')).toBe(true);
    expect(shown('77')).toBe(true);
    expect(shown('DE')).toBe(true);
  });

  it('articolul devenit nestocabil: tabul „Stoc” deschis rămâne, cu ce e scris în el', async () => {
    const { client } = await openItem();
    openTab('inv.item.tab');
    type(screen.getByLabelText('stoc'), '77');
    changeReads({ '/api/core/items/{id}': item({ name: 'Serviciu', isStockable: false }) });
    await rereadAll(client);
    await screen.findByRole('heading', { level: 2, name: /^Serviciu/ });
    expect(shown('77')).toBe(true);
    openTab('item.tab.general');
    openTab('inv.item.tab');
    expect(screen.getByLabelText('stoc')).toBeVisible();
  });

  it('exportul nu blochează ecranul', async () => {
    const { gate, open } = held();
    download.mockReturnValue(gate);
    await openItem();
    const button = screen.getByRole('button', { name: t('partner.export') });
    fireEvent.click(button);
    await waitFor(() => expect(button).toBeDisabled());
    expect(screenLock.isLocked()).toBe(false);
    expect(download).toHaveBeenCalledWith('/api/core/items/export', expect.objectContaining({ IsActive: true }), 'articole.xlsx');
    await open();
    expect(button).toBeEnabled();
  });
});

describe('codurile de bare', () => {
  const form = () => screen.getByRole('form', { name: t('item.barcode.edit') });
  const show = async () => {
    const view = await openItem();
    openTab('item.tab.barcodes');
    return view;
  };

  it('alt rând și „adaugă” întreabă numai de codul început, nu și de datele generale', async () => {
    await openItem();
    type(nameField(), 'Scris în fișă');
    openTab('item.tab.barcodes');
    fireEvent.click(screen.getByRole('button', { name: 'rândul 21' }));
    noQuestion();
    fireEvent.click(screen.getByRole('button', { name: 'rândul 22' }));
    noQuestion();
    type(within(form()).getByLabelText(t('item.barcode.code')), '999');
    fireEvent.click(screen.getByRole('button', { name: 'rândul 22' }));
    noQuestion();
    fireEvent.click(screen.getByRole('button', { name: 'rândul 21' }));
    await answerLeave(false);
    expect(shown('999')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'rândul 21' }));
    await answerLeave(true);
    await waitFor(() => expect(shown('111')).toBe(true));
    expect(shown('Scris în fișă')).toBe(true);
    type(within(form()).getByLabelText(t('item.barcode.code')), '999');
    fireEvent.click(screen.getByRole('button', { name: t('item.barcode.add') }));
    await answerLeave(true);
    await waitFor(() => expect(within(form()).getByLabelText(t('item.barcode.code'))).toHaveValue(''));
    await expectDirty();
  });

  it('salvarea: eșuată păstrează, reușită închide formularul și cu recitirea eșuată', async () => {
    await show();
    fireEvent.click(screen.getByRole('button', { name: 'rândul 21' }));
    type(within(form()).getByLabelText(t('item.barcode.code')), '999');
    changeReads({ '/api/core/items/{id}': broken });
    await expectSaveCycle(() => pressIn(form(), 'common.save'));
    expect(lastBody()).toMatchObject({ id: 21, barcode: '999', rowVersion: 'B1' });
    expect(screen.queryByRole('form', { name: t('item.barcode.edit') })).toBeNull();
  });

  it('„Anulează” nu întreabă', async () => {
    await show();
    fireEvent.click(screen.getByRole('button', { name: t('item.barcode.add') }));
    type(within(form()).getByLabelText(t('item.barcode.code')), '999');
    pressIn(form(), 'common.cancel');
    noQuestion();
    await expectClean();
  });
});

describe('codurile la parteneri', () => {
  const reference = (id: number, code: string) => ({
    id,
    itemId: 7,
    partnerId: 50,
    partnerCode: 'P50',
    partnerName: 'Furnizorul',
    referenceType: 2,
    code,
    description: null,
    uomId: null,
    isActive: true,
    rowVersion: 'K1',
  });
  const form = () => screen.getByRole('form', { name: t('itemRef.edit') });
  const show = async (reads: Readonly<Record<string, unknown>> = {}) => {
    await openItem({
      '/api/core/items/{id}/references': [reference(41, 'F-1'), reference(42, 'F-2')],
      '/api/core/partners': { items: [], total: 0 },
      ...reads,
    });
    openTab('item.tab.references');
    await screen.findByText('F-1');
  };

  it('fiecare câmp e păzit, iar alt rând întreabă', async () => {
    await show();
    fireEvent.click(screen.getByText('F-1'));
    type(within(form()).getByLabelText(t('itemRef.description')), 'Descriere');
    await expectDirty();
    fireEvent.click(screen.getByText('F-1'));
    noQuestion();
    fireEvent.click(screen.getByText('F-2'));
    await answerLeave(false);
    expect(shown('Descriere')).toBe(true);
    await expectSaveCycle(() => pressIn(form(), 'common.save'));
    expect(calls().at(-1)).toBe('PUT /api/core/items/{id}/references/{referenceId}');
    expect(lastBody()).toMatchObject({ id: 41, description: 'Descriere', rowVersion: 'K1' });
    expect(screen.queryByRole('form', { name: t('itemRef.edit') })).toBeNull();
  });

  it('codul nou: tipul ales se păzește, iar căutarea partenerului nu', async () => {
    await show();
    fireEvent.click(screen.getByRole('button', { name: t('itemRef.add') }));
    type(within(form()).getByLabelText(t('itemRef.findPartner')), 'Fur');
    await expectClean();
    fireEvent.change(within(form()).getByLabelText(t('itemRef.type')), { target: { value: '1' } });
    await expectDirty();
    fireEvent.click(screen.getByText('F-2'));
    await answerLeave(true);
    await waitFor(() => expect(within(form()).getByLabelText(/^Codul la partener/)).toHaveValue('F-2'));
    await expectClean();
  });

  it('partenerii necitiți se văd ca eroare', async () => {
    await show({ '/api/core/partners': broken });
    fireEvent.click(screen.getByRole('button', { name: t('itemRef.add') }));
    expect(await within(form()).findByRole('alert')).toBeInTheDocument();
  });
});

describe('traducerile', () => {
  const show = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const view = await openItem({ '/api/core/items/{id}/translations': [{ languageCode: 'en', name: 'Water' }] }, undefined, answers);
    openTab('item.tab.translations');
    await screen.findByDisplayValue('Water');
    return view;
  };
  const panel = () => document.querySelector<HTMLElement>('#panel-translations') as HTMLElement;
  const save = () => pressIn(panel(), 'common.save');
  const add = (language: string) => fireEvent.change(within(panel()).getByLabelText(t('itemTr.add')), { target: { value: language } });
  const sent = () => lastBody().translations;

  it('salvarea păzește, iar după recitirea eșuată a doua salvare le are pe toate', async () => {
    const { client } = await show();
    add('de');
    type(within(panel()).getAllByLabelText(t('itemTr.name'))[1] as HTMLElement, ' Wasser ');
    changeReads({ '/api/core/items/{id}/translations': broken });
    await expectSaveCycle(save);
    expect(sent()).toEqual([
      { languageCode: 'en', name: 'Water' },
      { languageCode: 'de', name: 'Wasser' },
    ]);
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    type(screen.getByDisplayValue('Water'), 'Still water');
    changeReads({
      '/api/core/items/{id}/translations': [
        { languageCode: 'de', name: 'Wasser' },
        { languageCode: 'en', name: 'Water' },
      ],
    });
    await rereadAll(client);
    expect(shown('Still water')).toBe(true);
    writes.length = 0;
    save();
    await settled(1);
    expect(sent()).toEqual(
      expect.arrayContaining([
        { languageCode: 'en', name: 'Still water' },
        { languageCode: 'de', name: 'Wasser' },
      ]),
    );
  });

  it('refuzul unei traduceri numește limba (R260)', async () => {
    await show({ '/api/core/items/{id}/translations': refusedRow({ 'translations[1].name': 'Rândul 2: Denumirea: cel mult 200 de caractere.' }) });
    add('de');
    type(within(panel()).getAllByLabelText(t('itemTr.name'))[1] as HTMLElement, 'Wasser');
    save();
    expect(await within(panel()).findByText(/Germană: Denumirea: cel mult 200 de caractere\./)).toBeInTheDocument();
  });

  it('limba adăugată de un coleg rămâne în lista salvată; aceeași traducere schimbată de amândoi se oprește', async () => {
    const { client } = await show();
    add('de');
    type(within(panel()).getAllByLabelText(t('itemTr.name'))[1] as HTMLElement, 'Wasser');
    changeReads({
      '/api/core/items/{id}/translations': [
        { languageCode: 'en', name: 'Water' },
        { languageCode: 'fr', name: 'Eau' },
      ],
    });
    await rereadAll(client);
    changeReads({
      '/api/core/items/{id}/translations': [
        { languageCode: 'en', name: 'Water' },
        { languageCode: 'fr', name: 'Eau' },
        { languageCode: 'de', name: 'Wasser' },
      ],
    });
    save();
    await settled(1);
    expect(sent()).toHaveLength(3);
    await expectClean();
    type(screen.getByDisplayValue('Water'), 'Al meu');
    changeReads({ '/api/core/items/{id}/translations': [{ languageCode: 'en', name: 'Al colegului' }] });
    await rereadAll(client);
    save();
    expect(await within(panel()).findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(1);
    expect(shown('Al meu')).toBe(true);
  });

  it('traducerea adusă de un coleg la cea dinaintea propriei salvări, după o recitire eșuată, nu se suprascrie', async () => {
    const { client } = await show();
    type(screen.getByDisplayValue('Water'), 'Prima');
    changeReads({ '/api/core/items/{id}/translations': broken });
    await expectSaveCycle(save);
    type(screen.getByDisplayValue('Prima'), 'A doua');
    changeReads({ '/api/core/items/{id}/translations': [{ languageCode: 'en', name: 'Water' }] });
    await rereadAll(client);
    writes.length = 0;
    save();
    expect(await within(panel()).findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('traducerea scoasă și rândul gol ies din formular după salvare', async () => {
    await show();
    fireEvent.click(within(panel()).getByRole('button', { name: t('itemTr.remove') }));
    add('de');
    await expectDirty();
    changeReads({ '/api/core/items/{id}/translations': [] });
    save();
    await settled(1);
    expect(sent()).toEqual([]);
    await expectClean();
    expect(within(panel()).queryAllByLabelText(t('itemTr.name'))).toHaveLength(0);
  });
});

describe('comerțul exterior', () => {
  const panel = () => document.querySelector<HTMLElement>('#panel-trade') as HTMLElement;
  const origin = () => within(panel()).getByLabelText(new RegExp(`^${t('item.trade.origin').slice(0, 14)}`));
  const family = () => within(panel()).getByLabelText(t('item.trade.family'));
  const familyCall = '/api/core/items/{id}/family';
  const show = async (reads: Readonly<Record<string, unknown>> = {}, answers: Readonly<Record<string, unknown>> = {}) => {
    const view = await openItem(reads, undefined, answers);
    openTab('item.tab.trade');
    return view;
  };

  it('țara de origine: ciclul de salvare și a doua salvare cu versiunea nouă', async () => {
    await show();
    type(origin(), 'de');
    changeReads({ '/api/core/items/{id}': broken });
    await expectSaveCycle(() => pressIn(panel(), 'common.save'));
    expect(lastBody()).toMatchObject({ countryOfOriginCode: 'DE', rowVersion: 'T1' });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    type(origin(), 'fr');
    await expectDirty();
    writes.length = 0;
    pressIn(panel(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ countryOfOriginCode: 'FR', rowVersion: 'NOU' });
  });

  it('un coleg schimbă țara: neatinsă se actualizează, scrisă pleacă cu versiunea veche', async () => {
    const { client } = await show();
    changeReads({ '/api/core/items/{id}': item({ countryOfOriginCode: 'IT', tradeInfoRowVersion: 'T2' }) });
    await rereadAll(client);
    expect(origin()).toHaveValue('IT');
    type(origin(), 'FR');
    changeReads({ '/api/core/items/{id}': item({ countryOfOriginCode: 'ES', tradeInfoRowVersion: 'T3' }) });
    await rereadAll(client);
    expect(origin()).toHaveValue('FR');
    pressIn(panel(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ countryOfOriginCode: 'FR', rowVersion: 'T2' });
  });

  it('altă familie întreabă de modelul început, nu și de datele generale, iar modelul se reface', async () => {
    await show();
    await screen.findByRole('option', { name: 'Suc' });
    type(nameField(), 'Scris în fișă');
    openTab('item.tab.variants');
    type(await screen.findByLabelText('Volum'), '3');
    openTab('item.tab.trade');
    fireEvent.change(family(), { target: { value: '4' } });
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(shown('3')).toBe(true);
    changeReads({
      '/api/core/items/{id}': item({ itemFamilyId: 4, itemFamilyName: 'Suc', rowVersion: 'V2' }),
      '/api/core/items/{id}/model': model({ header: { itemFamilyId: 4 } }),
    });
    fireEvent.change(family(), { target: { value: '4' } });
    await answerLeave(true);
    await settled(1);
    expect(lastBody()).toMatchObject({ familyId: 4, resetCnCode: false });
    openTab('item.tab.variants');
    await waitFor(() => expect(screen.getByLabelText('Volum')).toHaveValue('2,5'));
    expect(shown('Scris în fișă')).toBe(true);
  });

  it('cu modelul neatins familia se schimbă direct', async () => {
    await show();
    await screen.findByRole('option', { name: 'Suc' });
    type(nameField(), 'Scris în fișă');
    fireEvent.change(family(), { target: { value: '4' } });
    noQuestion();
    await settled(1);
    expect(shown('Scris în fișă')).toBe(true);
  });

  it('codul NC8 scris în fișă rămâne când familia aleasă aici aduce codul ei și pleacă cu versiunea nouă', async () => {
    await show({}, { [familyCall]: changedFamily({}) });
    await screen.findByRole('option', { name: 'Suc' });
    const cnCode = () => within(itemForm()).getByLabelText('cod NC8');
    type(cnCode(), '22021000');
    changeReads({ '/api/core/items/{id}': item({ itemFamilyId: 4, itemFamilyName: 'Suc', cnCode: '22029999', rowVersion: 'NOU' }) });
    fireEvent.change(family(), { target: { value: '4' } });
    await settled(1);
    expect(lastBody()).toMatchObject({ familyId: 4, rowVersion: 'V1' });
    expect(cnCode()).toHaveValue('22021000');
    openTab('item.tab.general');
    pressIn(itemForm(), 'common.save');
    await settled(2);
    expect(lastBody()).toMatchObject({ cnCode: '22021000', rowVersion: 'NOU' });
  });

  const changedFamily = (patch: object) => ({
    id: 7,
    rowVersion: 'NOU',
    itemFamilyId: 4,
    itemFamilyName: 'Suc',
    itemFamilyCnCode: '22029999',
    cnCode: '22029999',
    cnCodeOverridden: false,
    ...patch,
  });

  it.each([
    ['familia aleasă', { cnCode: null }, () => fireEvent.change(family(), { target: { value: '4' } })],
    ['„Revino la codul familiei”', { cnCode: '22021000', cnCodeOverridden: true }, () => pressIn(panel(), 'item.trade.resetCn')],
  ])('%s, cu recitirea eșuată: salvarea fișei pleacă cu codul NC8 de acum, nu cu cel vechi peste versiunea nouă', async (_, before, change) => {
    await show({ '/api/core/items/{id}': item(before) }, { [familyCall]: changedFamily({}) });
    await screen.findByRole('option', { name: 'Suc' });
    changeReads({ '/api/core/items/{id}': broken });
    change();
    await settled(1);
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(within(panel()).getByText('22029999')).toBeInTheDocument();
    openTab('item.tab.general');
    type(nameField(), 'Apă plată');
    pressIn(itemForm(), 'common.save');
    await settled(2);
    expect(lastBody()).toMatchObject({ name: 'Apă plată', cnCode: '22029999', rowVersion: 'NOU' });
  });

  it('familia refuzată, fiindcă versiunea citită a rămas în urmă: articolul se recitește, iar a doua încercare pleacă de la versiunea lui', async () => {
    let refused = true;
    await show(
      {},
      {
        [familyCall]: () => {
          if (!refused) return changedFamily({ rowVersion: 'V3' });
          changeReads({ '/api/core/items/{id}': item({ rowVersion: 'V2' }) });
          throw new ApiError(409, { detail: 'Articolul a fost modificat de alt utilizator; reîncărcați datele.' });
        },
      },
    );
    await screen.findByRole('option', { name: 'Suc' });
    type(nameField(), 'Scris în fișă');
    fireEvent.change(family(), { target: { value: '4' } });
    expect(await within(panel()).findByText(/modificat de alt utilizator/)).toBeInTheDocument();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(shown('Scris în fișă')).toBe(true);
    refused = false;
    fireEvent.change(family(), { target: { value: '4' } });
    await settled(2);
    expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'V1' }, { rowVersion: 'V2' }]);
  });

  it('a doua schimbare a familiei după o recitire eșuată pleacă de la versiunea întoarsă de prima', async () => {
    await show({}, { [familyCall]: changedFamily({}) });
    await screen.findByRole('option', { name: 'Suc' });
    changeReads({ '/api/core/items/{id}': broken });
    fireEvent.change(family(), { target: { value: '4' } });
    await settled(1);
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    fireEvent.change(family(), { target: { value: '' } });
    await settled(2);
    expect(lastBody()).toMatchObject({ familyId: null, rowVersion: 'NOU' });
  });

  it('familiile necitite se văd ca eroare', async () => {
    await show({ '/api/core/item-families': broken });
    expect(await within(panel()).findByRole('alert')).toBeInTheDocument();
  });
});

describe('modelul articolului și variantele', () => {
  const panel = () => document.querySelector<HTMLElement>('#panel-variants') as HTMLElement;
  const editor = () => within(panel()).getByRole('region', { name: t('model.title') });
  const save = () => pressIn(editor(), 'common.save');
  const bump = (name: string) => within(editor()).getByRole('checkbox', { name: new RegExp(`^${name}`) });
  const show = async (reads: Readonly<Record<string, unknown>> = {}, answers: Readonly<Record<string, unknown>> = {}) => {
    const view = await openItem(reads, undefined, answers);
    openTab('item.tab.variants');
    await within(await screen.findByRole('tabpanel', { name: t('item.tab.variants') })).findByLabelText('Volum');
    await within(panel()).findByRole('checkbox', { name: /^Mare/ });
    return view;
  };
  const row = (sku: string) => screen.getByDisplayValue(sku).closest('tr') as HTMLElement;

  it('ciclul de salvare; după recitirea eșuată, ce se scrie rămâne și peste recitirea următoare', async () => {
    const { client } = await show();
    type(within(editor()).getByLabelText('Volum'), '3,50');
    fireEvent.click(bump('Mediu'));
    changeReads({ '/api/core/items/{id}/model': broken });
    await expectSaveCycle(save);
    expect(lastBody()).toMatchObject({
      attributes: [
        { attributeId: 71, numberValue: '3.50' },
        { attributeId: 72, textValue: 'Plată' },
      ],
      allowed: [
        { slot: 1, valueId: 91 },
        { slot: 1, valueId: 92 },
      ],
    });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    type(within(editor()).getByLabelText('Volum'), '4');
    await expectDirty();
    changeReads({
      '/api/core/items/{id}/model': model({
        volume: '3.500000',
        allowed: [
          { slot: 1, valueId: 91 },
          { slot: 1, valueId: 92 },
          { slot: 1, valueId: 93 },
        ],
      }),
    });
    await rereadAll(client);
    expect(within(editor()).getByLabelText('Volum')).toHaveValue('4');
    expect(bump('Mare')).toBeChecked();
    writes.length = 0;
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ attributes: [{ numberValue: '4' }, { textValue: 'Plată' }], allowed: [{}, {}, {}] });
  });

  it('pleacă numai atributele completate, fără numere pe ecran: refuzul numește atributul (R260)', async () => {
    await show(
      {},
      {
        '/api/core/items/{id}/model': refusedRow({
          'attributes[0].numberValue': 'Rândul 1: Valoarea: cel mult 6 zecimale.',
          'allowed[0].valueId': 'Rândul 1: Valoarea permisă: de completat.',
        }),
      },
    );
    type(within(editor()).getByLabelText('Volum'), '3,50');
    save();
    expect(await screen.findByText(/^Volum: Valoarea: cel mult 6 zecimale\. · Valoarea permisă: de completat\.$/)).toBeInTheDocument();
  });

  it('același atribut schimbat de un coleg oprește salvarea și generarea', async () => {
    const { client } = await show();
    type(within(editor()).getByLabelText('Volum'), '4');
    changeReads({ '/api/core/items/{id}/model': model({ volume: '9' }) });
    await rereadAll(client);
    save();
    expect(await within(editor()).findByText(t('app.changedByOther'))).toBeInTheDocument();
    fireEvent.click(bump('Mediu'));
    fireEvent.click(bump('Mare'));
    fireEvent.click(within(editor()).getByRole('button', { name: t('variant.generateCount', { count: 1 }) }));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(writes).toHaveLength(0);
    expect(shown('4')).toBe(true);
  });

  it('modelul adus de un coleg la cel dinaintea propriei salvări, după o recitire eșuată, nu se suprascrie', async () => {
    const { client } = await show();
    const isChecked = (box: HTMLElement) => (box as HTMLInputElement).checked;
    const before = isChecked(bump('Mediu'));
    type(within(editor()).getByLabelText('Volum'), '4');
    fireEvent.click(bump('Mediu'));
    changeReads({ '/api/core/items/{id}/model': broken });
    await expectSaveCycle(save);
    type(within(editor()).getByLabelText('Volum'), '5');
    expect(isChecked(bump('Mediu'))).toBe(!before);
    changeReads({ '/api/core/items/{id}/model': model() });
    await rereadAll(client);
    // Bifa neatinsă după salvare o arată pe a colegului; atributul scris oprește salvarea.
    expect(isChecked(bump('Mediu'))).toBe(before);
    writes.length = 0;
    save();
    expect(await within(editor()).findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('articolul folosit între timp: atributul scris revine la cel citit, iar valorile permise rămân', async () => {
    const { client } = await show();
    type(within(editor()).getByLabelText('Volum'), '4');
    fireEvent.click(bump('Mediu'));
    changeReads({ '/api/core/items/{id}/model': model({ header: { firstUsedAt: '2026-12-20T08:00:00Z' } }) });
    await rereadAll(client);
    expect(within(editor()).getByLabelText('Volum')).toHaveValue('2,5');
    expect(bump('Mediu')).toBeChecked();
    await expectDirty();
  });

  it('generarea refuzată lasă modelul salvat și recitit', async () => {
    await show(
      {},
      {
        '/api/core/items/{id}/variants/generate': () => {
          throw new Error('refuzat');
        },
      },
    );
    fireEvent.click(bump('Mediu'));
    fireEvent.click(bump('Mare'));
    changeReads({ '/api/core/items/{id}': item({ rowVersion: 'V2' }) });
    fireEvent.click(within(editor()).getByRole('button', { name: t('variant.generateCount', { count: 1 }) }));
    await settled(2);
    expect(calls()).toEqual(['PUT /api/core/items/{id}/model', 'POST /api/core/items/{id}/variants/generate']);
    await expectClean();
    expect(await within(editor()).findByRole('alert')).toBeInTheDocument();
    type(nameField(), 'Scris');
    openTab('item.tab.general');
    pressIn(itemForm(), 'common.save');
    await settled(3);
    expect(lastBody()).toMatchObject({ rowVersion: 'V2' });
  });

  it('generarea întreabă de rândul variantei implicite, pe care îl înlocuiește, nu și de celelalte', async () => {
    await show({ '/api/core/items/{id}/variants': variants(variant(30, 'IMPLICIT', { axis1ValueId: null }), variant(31, 'SKU1')) });
    const generate = () => fireEvent.click(within(editor()).getByRole('button', { name: /^Generează \(/ }));
    fireEvent.click(bump('Mediu'));
    type(screen.getByDisplayValue('IMPLICIT'), 'SCRIS');
    generate();
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    changeReads({
      '/api/core/items/{id}/model': model({
        allowed: [
          { slot: 1, valueId: 91 },
          { slot: 1, valueId: 92 },
        ],
      }),
    });
    generate();
    await answerLeave(true);
    await settled(2);
    type(screen.getByDisplayValue('SKU1'), 'ALT');
    type(screen.getByDisplayValue('SCRIS'), 'IMPLICIT');
    generate();
    noQuestion();
    await settled(4);
    expect(shown('ALT')).toBe(true);
  });

  it('rândul variantei: ciclul de salvare, a doua salvare cu versiunea nouă, colegul, SKU-ul folosit', async () => {
    const { client } = await show();
    type(screen.getByDisplayValue('SKU1'), 'SKU9');
    changeReads({ '/api/core/items/{id}/variants': broken });
    await expectSaveCycle(() => pressIn(row('SKU9'), 'common.save'));
    expect(lastBody()).toMatchObject({ id: 31, code: 'SKU9', rowVersion: 'R1' });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    type(screen.getByDisplayValue('Varianta SKU1'), 'Nume');
    writes.length = 0;
    pressIn(row('SKU9'), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ code: 'SKU9', name: 'Nume', rowVersion: 'NOU' });
    type(screen.getByDisplayValue('SKU2'), 'SKU8');
    type(screen.getByDisplayValue('Varianta SKU2'), 'Al doilea');
    changeReads({
      '/api/core/items/{id}/variants': variants(
        variant(31, 'SKU9', { name: 'Nume', rowVersion: 'NOU' }),
        variant(32, 'SKU2', { firstUsedAt: '2026-12-20T08:00:00Z', rowVersion: 'R2' }),
      ),
    });
    await rereadAll(client);
    expect(shown('SKU2')).toBe(true);
    expect(shown('Al doilea')).toBe(true);
    pressIn(row('SKU2'), 'common.save');
    await settled(2);
    expect(lastBody()).toMatchObject({ id: 32, code: 'SKU2', name: 'Al doilea', rowVersion: 'R2' });
  });

  it('lista de valori necitită se vede ca eroare', async () => {
    await openItem({ '/api/core/value-lists/{id}': broken });
    openTab('item.tab.variants');
    expect(await screen.findByText('citire eșuată')).toBeInTheDocument();
  });
});

describe('blocarea articolului', () => {
  it('ciclul de salvare și a doua salvare cu versiunea nouă', async () => {
    await openItem();
    openTab('item.tab.block');
    const panel = await screen.findByRole('region', { name: t('block.title') });
    fireEvent.click(within(panel).getByRole('checkbox', { name: t('block.item.1') }));
    type(within(panel).getByLabelText(`${t('block.reason')} *`), 'Retras');
    changeReads({ '/api/core/items/{id}/block': broken });
    await expectSaveCycle(() => pressIn(panel, 'common.save'));
    expect(lastBody()).toEqual({ itemId: 7, blockedFor: 1, reason: 'Retras', rowVersion: null });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    type(within(panel).getByLabelText(`${t('block.reason')} *`), 'Alt motiv');
    await expectDirty();
    writes.length = 0;
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ reason: 'Alt motiv', rowVersion: 'NOU' });
  });
});

describe('familiile de articole', () => {
  const detail = (id: number, patch: object = {}) => ({
    id,
    code: id === 3 ? 'APA' : 'SUC',
    name: id === 3 ? 'Apă' : 'Suc',
    cnCode: id === 3 ? '22011011' : null,
    isActive: true,
    rowVersion: 'F1',
    axis1AttributeId: 7,
    axis2AttributeId: null,
    axis3AttributeId: null,
    variantCreationMode: 1,
    collapseSingleGroup: false,
    nameTemplate: null,
    skuTemplate: null,
    lockedAt: null,
    activeItems: 5,
    followingItems: 4,
    attributes: [],
    stockLevels: [],
    defaults: [],
    ...patch,
  });
  const attribute = {
    id: 7,
    code: 'MARIME',
    name: 'Mărime',
    dataType: 3,
    valueListId: 2,
    valueListName: 'Mărimi',
    isActive: true,
    sortOrder: 10,
    rowVersion: 'A1',
  };
  const form = () => screen.getByRole('form', { name: t('item.family.edit') });
  const field = (key: TextKey) => within(form()).getByLabelText(t(key));
  const edit = (index: number) => fireEvent.click(screen.getAllByRole('button', { name: t('common.edit') })[index] as HTMLElement);
  const show = async (reads: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<ItemFamiliesPage />, {
      reads: {
        '/api/core/item-families': families,
        '/api/core/item-families/{id}': (init: { params: { path: { id: number } } }) => detail(init.params.path.id),
        '/api/core/item-attributes': [attribute],
        '/api/core/value-lists/{id}': sizes,
        '/api/core/item-families/{id}/cn-preview': { willChange: 4, keepOwn: 1 },
        ...reads,
      },
      permissions: ['Core.ItemFamily.Manage'],
      writes: { '/api/core/item-families': { id: 3, rowVersion: 'NOU', updatedItems: 0 } },
    });
    await screen.findByText('Apă');
    return view;
  };

  it('altă familie întreabă; aceeași familie, nu', async () => {
    await show();
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    fireEvent.click(await within(form()).findByRole('checkbox', { name: 'Mic' }));
    await expectDirty();
    edit(0);
    noQuestion();
    edit(1);
    await answerLeave(false);
    expect(within(form()).getByRole('checkbox', { name: 'Mic' })).toBeChecked();
    edit(1);
    await answerLeave(true);
    await waitFor(() => expect(field('item.family.code')).toHaveValue('SUC'));
    await expectClean();
  });

  it('o valoare implicită scoasă și pusă la loc nu e o modificare', async () => {
    await show({
      '/api/core/item-families/{id}': detail(3, {
        defaults: [
          { slot: 1, valueId: 91 },
          { slot: 1, valueId: 92 },
        ],
      }),
    });
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    const small = await within(form()).findByRole('checkbox', { name: 'Mic' });
    fireEvent.click(small);
    await expectDirty();
    fireEvent.click(small);
    await expectClean();
  });

  it('familia nouă: ciclul de salvare închide formularul, iar „Anulează” nu întreabă', async () => {
    await show();
    fireEvent.click(screen.getByRole('button', { name: t('item.family.add') }));
    await screen.findByRole('form', { name: t('item.family.edit') });
    type(field('item.family.code'), 'NOUA');
    pressIn(form(), 'common.cancel');
    noQuestion();
    await expectClean();
    fireEvent.click(screen.getByRole('button', { name: t('item.family.add') }));
    await screen.findByRole('form', { name: t('item.family.edit') });
    type(field('item.family.code'), 'NOUA');
    type(field('item.family.name'), 'Nouă');
    await expectSaveCycle(() => pressIn(form(), 'common.save'));
    expect(lastBody()).toMatchObject({ id: null, code: 'NOUA', rowVersion: null });
    await waitFor(() => expect(screen.queryByRole('form', { name: t('item.family.edit') })).toBeNull());
  });

  it('un coleg schimbă familia deschisă: ce s-a scris rămâne, restul se actualizează; axele schimbate de amândoi pleacă cu versiunea veche', async () => {
    const { client } = await show();
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    type(field('item.family.name'), 'Scris');
    changeReads({ '/api/core/item-families/{id}': detail(3, { skuTemplate: '{ITEM}', rowVersion: 'F2' }) });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    expect(shown('{ITEM}')).toBe(true);
    fireEvent.click(await within(form()).findByRole('checkbox', { name: 'Mic' }));
    changeReads({ '/api/core/item-families/{id}': detail(3, { defaults: [{ slot: 1, valueId: 92 }], rowVersion: 'F3' }) });
    await rereadAll(client);
    pressIn(form(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Scris', defaults: [{ slot: 1, valueId: 91 }], rowVersion: 'F2' });
  });

  it('redeschiderea după salvare arată datele noi', async () => {
    await show();
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    type(field('item.family.name'), 'Ape');
    changeReads({ '/api/core/item-families/{id}': detail(3, { name: 'Ape', rowVersion: 'NOU' }) });
    pressIn(form(), 'common.save');
    await waitFor(() => expect(screen.queryByRole('form', { name: t('item.family.edit') })).toBeNull());
    changeReads({ '/api/core/item-families/{id}': () => new Promise(() => undefined) });
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    expect(field('item.family.name')).toHaveValue('Ape');
  });

  it('efectul codului NC8 se cere din nou la alt cod', async () => {
    await show();
    edit(0);
    await screen.findByRole('form', { name: t('item.family.edit') });
    type(within(form()).getByLabelText('cod NC8'), '22011019');
    pressIn(form(), 'common.save');
    await within(form()).findByRole('button', { name: t('item.family.confirm') });
    await expectDirty();
    type(within(form()).getByLabelText('cod NC8'), '22021000');
    expect(within(form()).queryByRole('button', { name: t('item.family.confirm') })).toBeNull();
    expect(writes).toHaveLength(0);
  });

  it('atributele sau valorile necitite se văd ca eroare', async () => {
    await show({ '/api/core/item-attributes': broken });
    edit(0);
    expect(await screen.findByText('citire eșuată')).toBeInTheDocument();
    changeReads({ '/api/core/item-attributes': [attribute], '/api/core/value-lists/{id}': broken });
    fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
    await screen.findByRole('form', { name: t('item.family.edit') });
    expect(await within(form()).findByRole('alert')).toBeInTheDocument();
  });
});

describe('grila de variante', () => {
  it('o cantitate care nu se poate citi oprește adăugarea: varianta ei nu lipsește pe tăcute', async () => {
    showScreen(<VariantGrid itemId={7} onApply={() => undefined} />, {
      reads: { '/api/core/items/{id}/variants': variants() },
    });
    type(await screen.findByLabelText('Mic'), '1.500');
    type(screen.getByLabelText('Mediu'), '2');
    expect(screen.getByLabelText('Mic')).toBeInvalid();
    expect(screen.getByRole('button', { name: t('variant.apply', { count: 1 }) })).toBeDisabled();
    type(screen.getByLabelText('Mic'), '1500');
    expect(screen.getByRole('button', { name: t('variant.apply', { count: 2 }) })).toBeEnabled();
  });

  it('cantitățile se păzesc, iar adăugarea liniilor blochează ecranul', async () => {
    const { gate, open } = held();
    const applied = vi.fn<(lines: readonly VariantGridLine[]) => void>();
    showScreen(<VariantGrid itemId={7} onApply={applied} />, {
      reads: { '/api/core/items/{id}/variants': variants() },
      writes: {
        '/api/core/items/{id}/variants/ensure': () =>
          gate.then(() => {
            changeReads({ '/api/core/items/{id}/variants': variants({ ...variant(31, 'SKU1'), axis1ValueId: 91 }) });
            return { variantId: 31 };
          }),
      },
    });
    type(await screen.findByLabelText('Mic'), '2,5');
    await expectDirty();
    failWrites(true);
    fireEvent.click(screen.getByRole('button', { name: t('variant.apply', { count: 1 }) }));
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    await expectDirty();
    failWrites(false);
    writes.length = 0;
    fireEvent.click(screen.getByRole('button', { name: t('variant.apply', { count: 1 }) }));
    await expectLockedUntil(open);
    expect(applied).toHaveBeenCalledWith([{ variantId: 31, label: 'SKU1 · Varianta SKU1', quantity: '2,5' }]);
    await expectClean();
  });

  it('variantele necitite se văd ca eroare', async () => {
    showScreen(<VariantGrid itemId={7} onApply={() => undefined} />, { reads: { '/api/core/items/{id}/variants': broken } });
    expect(await screen.findByRole('alert')).toBeInTheDocument();
  });
});
