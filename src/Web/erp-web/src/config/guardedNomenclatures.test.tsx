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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AttributeDefinitionsTab } from './AttributeDefinitionsTab';
import { NomenclaturesTab } from './NomenclaturesTab';
import { ValueListsTab } from './ValueListsTab';

// Nomenclatoarele care rămân pe ecran după salvare: tabelele editate pe loc, atributele, listele de valori și paleta (UI-18, R236-7).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Field', async (original) => {
  const { fieldMock } = await import('../testing/formHarness');
  const { SelectField } = fieldMock;
  const NumberField = (props: Parameters<typeof SelectField>[0]) => <SelectField {...props} numeric />;
  return { ...(await original<object>()), ...fieldMock, NumberField, SwitchField: () => null };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string, index = 0) => {
  const target = screen.getAllByRole('button', { name })[index];
  if (target === undefined) throw new Error(name);
  fireEvent.click(target);
};
const save = (index = 0) => press(t('common.save'), index);
const shown = (value: string) => screen.queryAllByDisplayValue(value).length > 0;
const calls = () => writes.map((w) => w.call);
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const lastRows = () => lastBody().rows as Record<string, unknown>[];
const fails = () => {
  throw new Error('Serverul nu răspunde.');
};
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
/** Răspunsul unei scrieri vine după ce ecranul a primit datele citite înaintea ei, ca prin rețea. */
const later = (answer: unknown) => () => new Promise((resolve) => setTimeout(() => resolve(answer), 5));

/** Un formular început: „Rămân” păstrează ce s-a scris, „Renunț” deschide ce s-a cerut. */
const expectAsks = async (go: () => void, written: string, opened: () => boolean) => {
  await expectDirty();
  go();
  await answerLeave(false);
  expect(shown(written)).toBe(true);
  go();
  await answerLeave(true);
  await waitFor(() => expect(opened()).toBe(true));
  expect(shown(written)).toBe(false);
};

const vat = (id: number, code: string, patch: object = {}) => ({
  id,
  code,
  name: `Cota ${code}`,
  percent: '21.00',
  category: 'S',
  validFrom: '2026-01-01',
  validTo: null,
  usageCount: 0,
  rowVersion: 'V1',
  ...patch,
});
const unit = (id: number, code: string, patch: object = {}) => ({
  id,
  code,
  name: `Unitate ${code}`,
  uneceCode: code,
  isActive: true,
  usageCount: 0,
  rowVersion: 'V1',
  ...patch,
});
const set = (id: number, code: string) => ({
  id,
  code,
  name: `Set ${code}`,
  isActive: true,
  usageCount: 0,
  rowVersion: 'V1',
  lines: [{ uomId: 1, factorToBase: '1', isBase: true, isDefaultSales: true, isDefaultPurchase: true, isDefaultPos: true }],
});
const group = (id: number, code: string) => ({
  id,
  code,
  name: `Grupa ${code}`,
  parentId: null,
  sortOrder: 10,
  isActive: true,
  usageCount: 0,
  rowVersion: 'V1',
});
const lookupsPath = '/api/core/items/lookups';
const lookups = (patch: object = {}) => ({
  vatRates: [vat(1, 'A'), vat(2, 'B')],
  units: [unit(1, 'H87'), unit(2, 'KGM')],
  uomSets: [set(1, 'S1'), set(2, 'S2')],
  groups: [group(1, 'G1'), group(2, 'G2')],
  ...patch,
});
const reads = { [lookupsPath]: lookups(), '/api/core/partners/lookups': { groups: [] } };
const vatName = (code: string) => screen.getByLabelText(`${t('nom.vat.name')} ${code}`);
const saveRows = (count: number) => press(t('nom.saveChanges', { count }));

describe('cotele TVA, editate în tabel', () => {
  const open = async () => {
    const view = showScreen(<NomenclaturesTab />, { reads, writes: { '/api/core/vat-rates': later(1) } });
    await screen.findByDisplayValue('Cota A');
    await expectClean();
    return view;
  };

  it('altă listă întreabă, cea deschisă nu; „Renunță” revine la datele citite', async () => {
    await open();
    type(vatName('A'), 'Scris');
    await expectDirty();
    press(`${t('nom.vatRates')}2`);
    noQuestion();
    press(t('nom.discard'));
    await expectClean();
    expect(shown('Cota A')).toBe(true);
    type(vatName('A'), 'Scris');
    await expectAsks(
      () => press(`${t('nom.units')}2`),
      'Scris',
      () => shown('Unitate H87'),
    );
  });

  it('salvarea trimite numai rândurile schimbate, iar recitirea nu golește filtrul', async () => {
    await open();
    type(screen.getByRole('searchbox'), 'cota a');
    type(vatName('A'), 'Prima');
    changeReads({ [lookupsPath]: lookups({ vatRates: [vat(1, 'A', { name: 'Prima', rowVersion: 'V2' }), vat(2, 'B')] }) });
    await expectSaveCycle(() => saveRows(1));
    expect(lastRows()).toEqual([
      { id: 1, code: 'A', name: 'Prima', percent: '21.00', category: 'S', validFrom: '2026-01-01', validTo: null, rowVersion: 'V1' },
    ]);
    await settle();
    expect(screen.getByRole('searchbox')).toHaveValue('cota a');
    type(screen.getByRole('searchbox'), '');
    type(vatName('A'), 'A doua');
    saveRows(1);
    await waitFor(() => expect(lastRows()).toMatchObject([{ name: 'A doua', rowVersion: 'V2' }]));
  });

  it('salvare reușită cu recitirea eșuată: textul scris după ea rămâne și pleacă apoi cu versiunea nouă', async () => {
    const { client } = await open();
    type(vatName('A'), ' Prima ');
    type(screen.getByLabelText(`${t('nom.vat.percent')} A`), '9');
    changeReads({ [lookupsPath]: fails });
    await expectSaveCycle(() => saveRows(1));
    await settle();
    expect(shown('Prima')).toBe(true);
    expect(screen.getByRole('button', { name: t('nom.saveChanges', { count: 0 }) })).toBeDisabled();
    type(vatName('A'), 'A doua');
    await expectDirty();
    changeReads({ [lookupsPath]: lookups({ vatRates: [vat(1, 'A', { name: 'Prima', percent: '9.00', rowVersion: 'V2' }), vat(2, 'B')] }) });
    await rereadAll(client);
    expect(shown('A doua')).toBe(true);
    await expectSaveCycle(() => saveRows(1));
    expect(lastRows()).toMatchObject([{ id: 1, name: 'A doua', rowVersion: 'V2' }]);
  });

  it('un coleg schimbă cotele: rândul neatins ia datele lui, cel început pleacă cu versiunea veche', async () => {
    const { client } = await open();
    type(vatName('A'), 'Scris');
    changeReads({
      [lookupsPath]: lookups({ vatRates: [vat(1, 'A', { name: 'Coleg A', rowVersion: 'V9' }), vat(2, 'B', { name: 'Coleg B', rowVersion: 'V9' })] }),
    });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    expect(shown('Coleg B')).toBe(true);
    failWrites(true);
    saveRows(1);
    await waitFor(() => expect(lastRows()).toMatchObject([{ id: 1, name: 'Scris', rowVersion: 'V1' }]));
    await settle();
    press(t('nom.discard'));
    await waitFor(() => expect(shown('Coleg A')).toBe(true));
  });

  it('rândul nou salvat, nerecitit încă, nu se poate schimba și nu pleacă a doua oară', async () => {
    const { client } = await open();
    press(t('nom.addRow'));
    type(screen.getAllByLabelText(t('nom.vat.name'), { exact: false }).at(-1) as HTMLElement, 'Nouă');
    type(screen.getAllByLabelText(t('nom.vat.percent'), { exact: false }).at(-1) as HTMLElement, '9');
    changeReads({ [lookupsPath]: fails });
    await expectSaveCycle(() => saveRows(1));
    expect(lastRows()).toMatchObject([{ id: null, name: 'Nouă' }]);
    await settle();
    expect(screen.getByDisplayValue('Nouă')).toBeDisabled();
    type(vatName('A'), 'Scris');
    const sentBefore = calls().length;
    saveRows(1);
    await screen.findByText(t('app.reloadError'), { selector: '.banner *, .banner' });
    expect(calls()).toHaveLength(sentBefore);
    await expectDirty();
    // Salvarea citește întâi rândul nou, apoi trimite; recitirea de după ea eșuează iar.
    let answers = 0;
    changeReads({
      [lookupsPath]: () => (answers++ === 0 ? lookups({ vatRates: [vat(1, 'A'), vat(3, 'N', { name: 'Nouă' }), vat(2, 'B')] }) : fails()),
    });
    saveRows(1);
    await waitFor(() => expect(lastRows()).toMatchObject([{ id: 1, name: 'Scris', rowVersion: 'V1' }]));
    await settle();
    await expectClean();
    type(vatName('B'), 'Altul');
    press(t('nom.discard'));
    await expectClean();
    expect(screen.getByDisplayValue('Nouă')).toBeEnabled();
    expect(shown('Scris')).toBe(true);
    changeReads({ [lookupsPath]: lookups({ vatRates: [vat(1, 'A', { name: 'Scris', rowVersion: 'V2' }), vat(3, 'N', { name: 'Nouă' }), vat(2, 'B')] }) });
    await rereadAll(client);
    expect(screen.getByDisplayValue('Nouă')).toBeEnabled();
    expect(screen.getAllByDisplayValue(/^(Scris|Nouă|Cota B)$/).map((x) => (x as HTMLInputElement).value)).toEqual(['Scris', 'Nouă', 'Cota B']);
  });

  it('data greșită se oprește în ecran, cu numărul rândului', async () => {
    await open();
    type(screen.getByLabelText(`${t('nom.vat.validTo')} B`), 'x');
    await expectDirty();
    saveRows(1);
    await screen.findByText(t('nom.invalidRow', { row: 2, message: t('validation.date') }));
    expect(calls()).toEqual([]);
    await expectDirty();
  });

  it('refuzul serverului spune o singură dată rândul, cu numărul din tabel, nu din cererea cu rândurile modificate (R260)', async () => {
    showScreen(<NomenclaturesTab />, {
      reads,
      writes: {
        '/api/core/vat-rates': refusedRow({ 'rows[0].name': 'Rândul 1: Denumirea este obligatorie.' }),
      },
    });
    type(await screen.findByLabelText(`${t('nom.vat.name')} B`), ' ');
    await expectDirty();
    saveRows(1);
    await screen.findByText('Rândul 2: Denumirea este obligatorie.');
    expect(lastRows()).toHaveLength(1);
    await expectDirty();
  });

  it('cu filtru, numărul e cel din tabelul de pe ecran; rândul ascuns de filtru e numit după cod (R260)', async () => {
    await open();
    type(screen.getByLabelText(`${t('nom.vat.validTo')} B`), 'x');
    type(screen.getByRole('searchbox'), 'cota b');
    saveRows(1);
    await screen.findByText(t('nom.invalidRow', { row: 1, message: t('validation.date') }));
    type(screen.getByRole('searchbox'), 'cota a');
    saveRows(1);
    await screen.findByText(`B: ${t('validation.date')}`);
    expect(calls()).toEqual([]);
  });
});

describe('rândul fără cod ascuns de căutare', () => {
  it.each([
    ['oprit în ecran', 'x', t('validation.date')],
    ['refuzat de server', '01.01.2027', 'Codul: de completat.'],
  ] as const)('%s, e numit așa în mesaj, nu cu un loc gol (R260)', async (_name, validFrom, message) => {
    showScreen(<NomenclaturesTab />, { reads, writes: { '/api/core/vat-rates': refusedRow({ 'rows[0].code': 'Rândul 1: Codul: de completat.' }) } });
    await screen.findByLabelText(`${t('nom.vat.name')} B`);
    press(t('nom.addRow'));
    const last = (label: string) => screen.getAllByLabelText(new RegExp(`^${label}`)).at(-1) as HTMLElement;
    type(last(t('nom.vat.name')), 'Fără cod');
    type(last(t('nom.vat.percent')), '5');
    type(last(t('nom.vat.validFrom')), validFrom);
    type(screen.getByRole('searchbox'), 'cota a');
    expect(screen.queryByDisplayValue('Fără cod')).toBeNull();
    saveRows(1);
    await screen.findByText(`${t('nom.hiddenRow')}: ${message}`);
  });
});

describe('unitățile, seturile de UM și grupele', () => {
  it('unitățile, cu filtru: refuzul are numărul de pe ecran, iar pentru rândul ascuns codul lui (R260)', async () => {
    showScreen(<NomenclaturesTab />, {
      at: '/?lista=units',
      reads,
      writes: {
        '/api/core/units-of-measure': refusedRow({
          'rows[0].name': 'Rândul 1: Denumirea: de completat.',
          'rows[1].name': 'Rândul 2: Denumirea: de completat.',
        }),
      },
    });
    type(await screen.findByDisplayValue('Unitate H87'), 'Bucată');
    type(screen.getByDisplayValue('Unitate KGM'), 'Kilogram');
    type(screen.getByRole('searchbox'), 'KGM');
    saveRows(2);
    await screen.findByText('H87: Denumirea: de completat. · Rândul 1: Denumirea: de completat.');
  });

  it('unitățile: a doua salvare după o recitire eșuată, cu ecranul blocat până la recitire', async () => {
    const answer = held();
    showScreen(<NomenclaturesTab />, { at: '/?lista=units', reads, writes: { '/api/core/units-of-measure': 1 } });
    const name = () => screen.getByLabelText(`${t('nom.unit.name')} H87`);
    type(await screen.findByDisplayValue('Unitate H87'), 'Prima');
    changeReads({ [lookupsPath]: () => answer.gate.then(fails) });
    await expectDirty();
    saveRows(1);
    await expectLockedUntil(answer.open);
    await expectClean();
    type(name(), 'A doua');
    // Fără recitire între ele: a doua salvare o face singură și pleacă cu versiunea celei dintâi.
    changeReads({ [lookupsPath]: lookups({ units: [unit(1, 'H87', { name: 'Prima', rowVersion: 'V2' }), unit(2, 'KGM')] }) });
    saveRows(1);
    await waitFor(() => expect(lastRows()).toEqual([{ id: 1, code: 'H87', name: 'A doua', uneceCode: 'H87', isActive: true, rowVersion: 'V2' }]));
    await expectClean();
    press(t('nom.addRow'));
    await expectDirty();
    press(t('nom.discard'));
    await expectClean();
  });

  it.each([
    ['seturile de UM', 'sets', 'S1', 'S2', 'Set S1', 'Set S2', 'nom.set.new', 'uomSets', 'PUT /api/core/uom-sets/{id}'],
    ['grupele', 'groups', 'Grupa G1', 'Grupa G2', 'Grupa G1', 'Grupa G2', 'nom.group.new', 'groups', 'PUT /api/core/item-groups/{id}'],
  ] as const)('%s: alt rând și „nou” întreabă, iar recitirea nu ia ce s-a scris', async (_, list, first, second, firstName, secondName, add, part, call) => {
    const { client } = showScreen(<NomenclaturesTab />, { at: `/?lista=${list}`, reads });
    const input = () => screen.getByLabelText(t('field.name'));
    fireEvent.click(await screen.findByRole('button', { name: first }));
    await expectClean();
    type(input(), 'Scris');
    await expectAsks(
      () => press(second),
      'Scris',
      () => shown(secondName),
    );
    if (list === 'sets') {
      // Clicul pe rând, în afara codului, întreabă la fel.
      type(input(), 'Scris');
      await expectAsks(
        () => fireEvent.click(screen.getByRole('cell', { name: firstName })),
        'Scris',
        () => shown(firstName),
      );
      press(second);
      await screen.findByDisplayValue(secondName);
    }
    type(input(), 'Scris');
    await expectAsks(
      () => press(t(add)),
      'Scris',
      () => !shown(secondName),
    );
    press(first);
    await screen.findByDisplayValue(firstName);
    type(input(), 'Scris');
    // Un coleg schimbă între timp înregistrarea: formularul rămâne, cu versiunea de la deschidere.
    const rows = lookups()[part] as readonly object[];
    changeReads({ [lookupsPath]: lookups({ [part]: rows.map((r) => ({ ...r, rowVersion: 'V9' })) }) });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe(call);
    expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V1' });
    await waitFor(() => expect(shown('Scris')).toBe(false));
  });
});

const attribute = (id: number, name: string, patch: object = {}) => ({
  id,
  code: `A${String(id)}`,
  name,
  dataType: 2,
  valueListId: null,
  measureSystemListId: null,
  uomId: null,
  sortOrder: 10,
  isActive: true,
  rowVersion: 'V1',
  axisFamilies: 0,
  ...patch,
});
const attributesPath = '/api/core/item-attributes';
const itemOf = (name: string) => screen.getByRole('button', { name: new RegExp(`^${name}`) });

describe('atributele', () => {
  const open = async () => {
    const view = showScreen(<AttributeDefinitionsTab />, {
      reads: { [attributesPath]: [attribute(1, 'Mărime'), attribute(2, 'Culoare')], [lookupsPath]: lookups() },
      writes: { [`${attributesPath}/{id}`]: { id: 1, rowVersion: 'V2' } },
    });
    fireEvent.click(await screen.findByRole('button', { name: /^Mărime/ }));
    await expectClean();
    return view;
  };
  const name = () => screen.getByLabelText(t('field.name'));

  it('alt atribut și „nou” întreabă; un clic pe cel deschis nu', async () => {
    await open();
    type(name(), 'Scris');
    await expectDirty();
    fireEvent.click(itemOf('Mărime'));
    noQuestion();
    await expectAsks(
      () => fireEvent.click(itemOf('Culoare')),
      'Scris',
      () => shown('Culoare'),
    );
    type(name(), 'Scris');
    await expectAsks(
      () => press(t('attr.add')),
      'Scris',
      () => !shown('Culoare'),
    );
  });

  it('recitirea eșuată după salvare: a doua salvare pleacă de la versiunea nouă; a colegului nu se suprascrie', async () => {
    const { client } = await open();
    type(name(), 'Prima');
    changeReads({ [attributesPath]: fails });
    await expectSaveCycle(() => save());
    expect(lastBody()).toMatchObject({ name: 'Prima', rowVersion: 'V1' });
    await settle();
    type(name(), 'A doua');
    await expectSaveCycle(() => save());
    expect(lastBody()).toMatchObject({ name: 'A doua', rowVersion: 'V2' });
    await settle();
    type(name(), 'A treia');
    changeReads({ [attributesPath]: [attribute(1, 'Coleg', { rowVersion: 'V9', sortOrder: 55 })] });
    await rereadAll(client);
    expect(shown('A treia')).toBe(true);
    expect(shown('55')).toBe(true);
    failWrites(true);
    save();
    await waitFor(() => expect(lastBody()).toMatchObject({ name: 'A treia', rowVersion: 'V2' }));
  });

  it('atributul nou se deschide după salvare; listele de alegere necitite se anunță', async () => {
    const { client } = await open();
    press(t('attr.add'));
    changeReads({ '/api/core/value-lists': fails });
    await settle();
    type(screen.getByLabelText(t('field.code')), 'NOU');
    type(name(), 'Nou');
    fireEvent.change(screen.getByLabelText(t('attr.dataType')), { target: { value: '2' } });
    changeReads({ [attributesPath]: [attribute(1, 'Mărime'), attribute(900, 'Nou')] });
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe(`POST ${attributesPath}`);
    await waitFor(() => expect(itemOf('Nou')).toHaveClass('current'));
    expect(shown('Nou')).toBe(true);
    client.removeQueries({ queryKey: ['core', 'value-lists'] });
    fireEvent.click(itemOf('Mărime'));
    await screen.findByText('Serverul nu răspunde.');
  });
});

const listsPath = '/api/core/value-lists';
const list = (id: number, name: string) => ({
  id,
  code: `L${String(id)}`,
  name,
  producerPartnerId: null,
  isActive: true,
  rowVersion: 'V1',
  groups: 1,
  vals: 1,
});
const detailOf = (id: number, patch: object = {}) => ({
  list: list(id, `Lista ${String(id)}`),
  groups: [
    { id: id * 10, valueListId: id, parentId: null, code: 'GR', name: `Grupa ${String(id)}`, depth: 1, sortOrder: 100, isActive: true, rowVersion: 'V1' },
  ],
  values: [
    {
      id: id * 100,
      valueListId: id,
      groupId: null,
      code: 'VA',
      name: `Valoarea ${String(id)}`,
      colorHex: null,
      sortOrder: 100,
      isActive: true,
      rowVersion: 'V1',
    },
  ],
  ...patch,
});
const byId = (answer: (id: number) => unknown) => (init: unknown) => answer((init as { params: { path: { id: number } } }).params.path.id);
const saved = (id: number) => ({ id, rowVersion: 'V2' });
const palettePath = '/api/core/item-groups/{id}/palette';

describe('listele de valori', () => {
  const open = async () => {
    const view = showScreen(<ValueListsTab />, {
      reads: {
        [listsPath]: [list(1, 'Lista 1'), list(2, 'Lista 2')],
        [`${listsPath}/{id}`]: byId((id) => detailOf(id)),
        [lookupsPath]: lookups(),
        [palettePath]: byId((id) => (id === 1 ? [{ valueId: 100 }] : [])),
      },
      writes: {
        [`${listsPath}/{id}`]: saved(1),
        [`${listsPath}/{id}/groups/{groupId}`]: saved(10),
        [`${listsPath}/{id}/values/{valueId}`]: saved(100),
        [palettePath]: 2,
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: /^Lista 1/ }));
    await screen.findByDisplayValue('Valoarea 1');
    await expectClean();
    return view;
  };
  const rowOf = (value: string) => within(screen.getByDisplayValue(value).closest('tr') as HTMLElement);

  it.each([
    ['lista', 'Lista 1', 'PUT /api/core/value-lists/{id}'],
    ['grupa', 'Grupa 1', 'PUT /api/core/value-lists/{id}/groups/{groupId}'],
    ['valoarea', 'Valoarea 1', 'PUT /api/core/value-lists/{id}/values/{valueId}'],
  ] as const)('%s: altă listă întreabă; a doua salvare după recitirea eșuată pleacă de la versiunea nouă', async (kind, original, call) => {
    const { client } = await open();
    const press1 = (value: string) => {
      const place = kind === 'lista' ? within(screen.getByRole('form', { name: t('vl.edit') })) : rowOf(value);
      fireEvent.click(place.getByRole('button', { name: t('common.save') }));
    };
    type(screen.getByDisplayValue(original), 'Scris');
    await expectAsks(
      () => fireEvent.click(itemOf('Lista 2')),
      'Scris',
      () => shown('Valoarea 2'),
    );
    fireEvent.click(itemOf('Lista 1'));
    await screen.findByDisplayValue('Valoarea 1');
    type(screen.getByDisplayValue(original), 'Prima');
    changeReads({ [`${listsPath}/{id}`]: fails });
    await expectSaveCycle(() => press1('Prima'));
    expect(calls().at(-1)).toBe(call);
    expect(lastBody()).toMatchObject({ name: 'Prima', rowVersion: 'V1' });
    await settle();
    type(screen.getByDisplayValue('Prima'), 'A doua');
    await expectDirty();
    changeReads({
      [`${listsPath}/{id}`]: byId((id) => {
        const now = detailOf(id);
        const patch = { name: 'Prima', rowVersion: 'V2' };
        return kind === 'lista'
          ? { ...now, list: { ...now.list, ...patch } }
          : kind === 'grupa'
            ? { ...now, groups: now.groups.map((g) => ({ ...g, ...patch })) }
            : { ...now, values: now.values.map((v) => ({ ...v, ...patch })) };
      }),
    });
    await rereadAll(client);
    await expectSaveCycle(() => press1('A doua'));
    expect(lastBody()).toMatchObject({ name: 'A doua', rowVersion: 'V2' });
  });

  it('modificarea unui coleg pe datele listei nu se suprascrie', async () => {
    const { client } = await open();
    type(screen.getByDisplayValue('Lista 1'), 'Scris');
    changeReads({ [`${listsPath}/{id}`]: byId((id) => ({ ...detailOf(id), list: { ...detailOf(id).list, name: 'Coleg', rowVersion: 'V9' } })) });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    failWrites(true);
    fireEvent.click(within(screen.getByRole('form', { name: t('vl.edit') })).getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V1' }));
  });

  it('modificarea unui coleg pe același rând nu se suprascrie', async () => {
    const { client } = await open();
    type(screen.getByDisplayValue('Valoarea 1'), 'Scris');
    changeReads({
      [`${listsPath}/{id}`]: byId((id) =>
        detailOf(id, { values: [{ ...detailOf(id).values[0], name: 'Coleg', sortOrder: 55, rowVersion: 'V9' }], groups: detailOf(id).groups }),
      ),
    });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    expect(shown('55')).toBe(true);
    failWrites(true);
    fireEvent.click(rowOf('Scris').getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V1' }));
  });

  it.each([
    ['grupa nouă', 'vl.addGroup', 0],
    ['valoarea nouă', 'attr.addValue', 1],
  ] as const satisfies readonly (readonly [string, TextKey, number])[])(
    '%s: rândul gol nu e o modificare, cel scris da; se închide după salvare',
    async (_, add, table) => {
      await open();
      press(t(add));
      await expectClean();
      const last = within(
        within(screen.getAllByRole('table')[table] as HTMLElement)
          .getAllByRole('row')
          .at(-1) as HTMLElement,
      );
      type(last.getByLabelText(t('field.code')), 'NOU');
      type(last.getByLabelText(t('field.name')), 'Scris');
      await expectSaveCycle(() => void fireEvent.click(last.getByRole('button', { name: t('common.save') })));
      expect(lastBody()).toMatchObject({ id: null, code: 'NOU', name: 'Scris', rowVersion: null });
      await waitFor(() => expect(shown('Scris')).toBe(false));
    },
  );

  it('lista nouă se deschide după salvare', async () => {
    await open();
    press(t('vl.add'));
    const form = within(await screen.findByRole('form', { name: t('vl.edit') }));
    type(form.getByLabelText(t('field.code')), 'NOU');
    type(form.getByLabelText(t('field.name')), 'Scris');
    await expectSaveCycle(() => void fireEvent.click(form.getByRole('button', { name: t('common.save') })));
    await screen.findByDisplayValue('Lista 900');
  });

  it('paleta adusă de un coleg la cea dinaintea propriei salvări, după o recitire eșuată, se vede', async () => {
    const { client } = await open();
    const box = (value: string) => screen.getByRole('checkbox', { name: new RegExp(`^${value}`) });
    fireEvent.change(screen.getByRole('combobox', { name: t('vl.paletteGroup') }), { target: { value: '1' } });
    await waitFor(() => expect(box('Valoarea 1')).toBeChecked());
    await screen.findByRole('checkbox', { name: /^Valoarea 2/ });
    const before: unknown = [{ valueId: 100 }];
    changeReads({ [palettePath]: before });
    await rereadAll(client);
    fireEvent.click(box('Valoarea 2'));
    changeReads({ [palettePath]: fails });
    await expectSaveCycle(() => save(screen.getAllByRole('button', { name: t('common.save') }).length - 1));
    expect(box('Valoarea 2')).toBeChecked();
    changeReads({ [palettePath]: before });
    await rereadAll(client);
    expect(box('Valoarea 2')).not.toBeChecked();
    await expectClean();
  });

  it('paleta: altă listă nu întreabă de ea, altă grupă da; bifele colegului rămân lângă cele de aici', async () => {
    const { client } = await open();
    const palette = () => screen.getByRole('combobox', { name: t('vl.paletteGroup') });
    const box = (value: string) => screen.getByRole('checkbox', { name: new RegExp(`^${value}`) });
    fireEvent.change(palette(), { target: { value: '1' } });
    await waitFor(() => expect(box('Valoarea 1')).toBeChecked());
    await screen.findByRole('checkbox', { name: /^Valoarea 2/ });
    await expectClean();
    fireEvent.click(box('Valoarea 2'));
    await expectDirty();
    fireEvent.click(itemOf('Lista 2'));
    noQuestion();
    await screen.findByDisplayValue('Valoarea 2');
    expect(box('Valoarea 2')).toBeChecked();
    fireEvent.change(palette(), { target: { value: '2' } });
    await answerLeave(false);
    expect(palette()).toHaveValue('1');
    expect(box('Valoarea 2')).toBeChecked();

    changeReads({ [palettePath]: [{ valueId: 100 }, { valueId: 300 }] });
    await rereadAll(client);
    const saveButton = () => screen.getAllByRole('button', { name: t('common.save') }).length - 1;
    changeReads({ [palettePath]: fails });
    await expectSaveCycle(() => save(saveButton()));
    expect(writes.at(-1)).toEqual({ call: `PUT ${palettePath}`, body: { itemGroupId: 1, valueIds: [100, 200, 300] } });
    await settle();
    // Recitirea a eșuat: bifele salvate rămân și nu mai sunt modificări.
    expect(box('Valoarea 2')).toBeChecked();
    fireEvent.click(box('Valoarea 2'));
    await expectDirty();
    fireEvent.change(palette(), { target: { value: '2' } });
    await answerLeave(true);
    // Paleta grupei 2 nu s-a putut citi: nu se bifează nimic peste ea.
    await screen.findByText('Serverul nu răspunde.');
    expect(screen.queryByRole('checkbox', { name: /^Valoarea 2/ })).toBeNull();
  });
});
