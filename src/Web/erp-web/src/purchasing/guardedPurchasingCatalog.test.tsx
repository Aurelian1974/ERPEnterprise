import { fireEvent, screen, waitFor, within } from '@testing-library/react';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { CatalogPage } from './CatalogPage';
import { PricesPage } from './PricesPage';

// Catalogul furnizorilor și listele lor de prețuri: alt rând, alt furnizor, altă filă, ștergerea și recitirea nu pierd fără întrebare ce
// s-a scris (UI-18, R236-6).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../format/date', async (original) => ({ ...(await original<object>()), todayIso: () => '2026-12-26' }));
// UM-ul se propune numai pentru un articol cunoscut: articolul primit se vede în câmp.
vi.mock('./UomSelect', () => ({
  UomSelect: ({ itemId, value, onChange }: { itemId: number | null; value: number | null; onChange: (id: number) => void }) => (
    <input aria-label="um" data-item={itemId ?? ''} value={value ?? ''} onChange={(e) => onChange(Number(e.target.value))} />
  ),
}));
vi.mock('./ImportPanel', () => ({
  ImportRunner: () => null,
  ImportPanel: ({ header, onDone }: { header: { code: string }; onDone: (id: number | null) => void }) => (
    <button type="button" onClick={() => onDone(77)}>
      import {header.code}
    </button>
  ),
}));
vi.mock('../inventory/LotPickers', async (original) => {
  type Pick = { readonly id: number; readonly label: string; readonly name: string; readonly itemId: number };
  type Props = { readonly value: Pick | undefined; readonly onChange: (v: Pick | undefined) => void; readonly kind?: string };
  const picker = (label: string) =>
    function Picker({ value, onChange, kind }: Props) {
      return (
        <input
          aria-label={label}
          data-kind={kind}
          value={value?.id ?? ''}
          onChange={(e) => {
            const next = e.target.value;
            onChange(next === '' ? undefined : { id: Number(next), label: `Varianta ${next}`, name: `Furnizor ${next}`, itemId: Number(next) * 10 });
          }}
        />
      );
    };
  return { ...(await original<object>()), VariantPicker: picker('varianta'), PartnerPicker: picker('partener') };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const buttons = (key: TextKey) => screen.getAllByRole('button', { name: t(key) });
const press = (key: TextKey, index = 0) => {
  fireEvent.click(buttons(key)[index] as HTMLElement);
};
/** Catalogul leagă și serviciile, și marfa: lista de articole nu se oprește la cele cu stoc. */
const expectAllItems = () => expect(screen.getByLabelText('varianta')).toHaveAttribute('data-kind', 'all');
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const down = () => {
  throw new Error('Fără rețea');
};
const calls = () => writes.map((w) => w.call);
/** Un formular început: `go` cere altceva; „Rămân” păstrează ce s-a scris, „Renunț” deschide ce s-a cerut. */
const expectAsks = async (go: () => void, written: string, opened: () => boolean) => {
  await expectDirty();
  go();
  await answerLeave(false);
  expect(shown(written)).toBe(true);
  go();
  await answerLeave(true);
  await waitFor(() => expect(opened()).toBe(true));
  expect(shown(written)).toBe(false);
  await expectClean();
};

describe('catalogul furnizorilor', () => {
  const itemsPath = '/api/purchasing/supplier-items';
  const rulesPath = '/api/purchasing/supplier-match-rules';
  const uomsPath = '/api/purchasing/supplier-uom-maps';
  const item = (id: number, partnerId: number, name: string, patch: object = {}) => ({
    id,
    partnerId,
    partnerName: partnerId === 1 ? 'Alfa' : 'Beta',
    companyId: 1,
    itemVariantId: id * 10,
    variantCode: `V${String(id)}`,
    variantName: 'Produs',
    supplierCode: `COD${String(id)}`,
    supplierName: name,
    gtin: null,
    purchaseUomId: 1,
    purchaseUomCode: 'BUC',
    minOrderQty: null,
    orderMultiple: null,
    leadTimeDays: null,
    isPreferred: false,
    countryOfOriginCode: null,
    lastPrice: null,
    lastPriceCurrency: null,
    lastPurchaseDate: null,
    source: 1,
    isActive: true,
    variantIsActive: true,
    rowVersion: 'V1',
    ...patch,
  });
  const items = [item(1, 1, 'Nume unu'), item(2, 1, 'Nume doi'), item(3, 2, 'Nume beta')];
  const rule = (id: number, pattern: string) => ({
    id,
    partnerId: 1,
    pattern,
    itemVariantId: 10,
    variantCode: 'V1',
    variantName: 'Produs',
    priority: 100,
    costCenterId: 4,
    costCenterCode: 'ADM',
    projectId: null,
    projectCode: null,
    isActive: true,
    rowVersion: 'V1',
  });
  const uom = (id: number, code: string) => ({
    id,
    partnerId: 1,
    supplierUomCode: code,
    itemVariantId: null,
    variantCode: null,
    uomId: 1,
    uomCode: 'BUC',
    rowVersion: 'V1',
  });
  const ofPartner = (rows: readonly { partnerId: number }[]) => (init: unknown) => {
    const partnerId = (init as { params?: { query?: { PartnerId?: number } } }).params?.query?.PartnerId;
    return partnerId === undefined ? rows : rows.filter((r) => r.partnerId === partnerId);
  };
  const show = async (reads: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<CatalogPage />, {
      reads: {
        '/api/core/me': { companyId: 1, permissions: ['Purch.SupplierItem.Manage'], modules: ['Purchasing'], companies: [] },
        '/api/core/items/lookups': { units: [{ id: 1, code: 'BUC', isActive: true }], uomSets: [] },
        [itemsPath]: ofPartner(items),
        [rulesPath]: ofPartner([rule(5, 'surub*'), rule(6, 'piulita*')]),
        [uomsPath]: ofPartner([uom(7, 'PCS'), uom(8, 'BOX')]),
        '/api/purchasing/cost-targets': [{ id: 9, dimensionType: 'PROJECT', code: 'P1', name: 'Proiect unu' }],
        ...reads,
      },
    });
    await screen.findByText('Nume unu');
    await screen.findAllByRole('button', { name: t('common.edit') });
    await expectClean();
    return view;
  };
  const supplier = () => screen.getAllByRole('heading', { level: 2 })[0]?.textContent;
  const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(key) }));
  const name = () => screen.getByLabelText<HTMLInputElement>(t('purch.cat.f.name'));
  const inRow = (text: string, key: TextKey) =>
    fireEvent.click(within(screen.getByText(text).closest('tr') as HTMLElement).getByRole('button', { name: t(key) }));

  it('rândul de catalog: salvarea, același rând și alt rând', async () => {
    await show();
    inRow('Nume unu', 'common.edit');
    await expectClean();
    type(name(), 'Scris');
    inRow('Nume unu', 'common.edit');
    noQuestion();
    expect(shown('Scris')).toBe(true);
    await expectAsks(
      () => inRow('Nume doi', 'common.edit'),
      'Scris',
      () => shown('Nume doi'),
    );
    type(name(), 'Scris');
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)).toMatchObject({ call: 'PUT /api/purchasing/supplier-items/{id}', body: { id: 2, supplierName: 'Scris', rowVersion: 'V1' } });
    expect(screen.queryByLabelText(t('purch.cat.f.name'))).toBeNull();
  });

  it('două rânduri cu același cod: lista spune care e al tuturor firmelor și care numai al firmei curente', async () => {
    const learned = { supplierCode: 'AB-1', source: 3 };
    await show({ [itemsPath]: ofPartner([item(1, 1, 'Nume unu', { ...learned, companyId: null }), item(2, 1, 'Nume doi', learned)]) });
    const row = (text: string) => within(screen.getByText(text).closest('tr') as HTMLElement);
    expect(row('Nume unu').getByText(t('purch.cat.scope.all'))).toBeTruthy();
    expect(row('Nume doi').getByText(t('purch.cat.scope.company'))).toBeTruthy();
    expect(row('Nume doi').queryByText(t('purch.cat.scope.all'))).toBeNull();
  });

  it('rândul nou: valorile propuse nu sunt modificări, „Anulează” nu întreabă, iar eroarea se vede', async () => {
    await show();
    press('purch.cat.addRow');
    await expectClean();
    expectAllItems();
    type(screen.getByLabelText('varianta'), '4');
    type(screen.getByLabelText('um'), '1');
    type(name(), 'Scris');
    await expectDirty();
    failWrites(true);
    press('common.save');
    expect(await screen.findByText('Refuzat de server.')).toBeTruthy();
    press('common.cancel');
    noQuestion();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    await expectClean();
  });

  it('dezactivarea altui rând nu atinge formularul; a celui deschis întreabă și îl închide', async () => {
    await show();
    inRow('Nume unu', 'common.edit');
    type(name(), 'Scris');
    await expectDirty();
    inRow('Nume doi', 'purch.cat.deactivate');
    await waitFor(() => expect(writes).toHaveLength(1));
    noQuestion();
    expect(shown('Scris')).toBe(true);
    await waitFor(() => expect(buttons('purch.cat.deactivate')[0]).toBeEnabled());
    inRow('Nume unu', 'purch.cat.deactivate');
    await answerLeave(false);
    expect(writes).toHaveLength(1);
    expect(shown('Scris')).toBe(true);
    failWrites(true);
    inRow('Nume unu', 'purch.cat.deactivate');
    await answerLeave(true);
    await screen.findByText('Refuzat de server.');
    expect(writes).toHaveLength(2);
    expect(shown('Scris')).toBe(false);
    await expectClean();
  });

  it('alt furnizor întreabă, din listă, din căutare și la golirea ei; cel deschis, nu', async () => {
    await show();
    const start = () => {
      inRow('Nume unu', 'common.edit');
      type(name(), 'Scris');
    };
    start();
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'Alfa' }));
    noQuestion();
    expect(shown('Scris')).toBe(true);
    await expectAsks(
      () => fireEvent.click(screen.getByRole('button', { name: 'Beta' })),
      'Scris',
      () => supplier() === 'Beta',
    );
    // Căutarea golită aduce primul furnizor din listă.
    await screen.findByText('Nume beta', { selector: '.muted' });
    inRow('Nume beta', 'common.edit');
    type(name(), 'Scris');
    await expectAsks(
      () => type(screen.getByLabelText('partener'), ''),
      'Scris',
      () => supplier() === 'Alfa',
    );
    await screen.findByText('Nume unu');
    start();
    await expectAsks(
      () => type(screen.getByLabelText('partener'), '9'),
      'Scris',
      () => supplier() === 'Furnizor 9',
    );
    expect(screen.getByLabelText('partener')).toHaveValue('9');
  });

  it('golirea căutării cu primul furnizor deschis lasă formularul cum e', async () => {
    await show();
    fireEvent.click(screen.getByRole('button', { name: 'Alfa' }));
    await waitFor(() => expect(screen.getByLabelText('partener')).toHaveValue('1'));
    inRow('Nume unu', 'common.edit');
    type(name(), 'Scris');
    await expectDirty();
    type(screen.getByLabelText('partener'), '');
    noQuestion();
    expect(screen.getByLabelText('partener')).toHaveValue('');
    expect([supplier(), shown('Scris')]).toEqual(['Alfa', true]);
    await expectDirty();
  });

  it('furnizorul ieșit din listă la recitire rămâne deschis, cu numele lui, cât are modificări', async () => {
    const { client } = await show();
    inRow('Nume unu', 'common.edit');
    type(name(), 'Scris');
    await expectDirty();
    changeReads({ [itemsPath]: ofPartner([items[2] as (typeof items)[number]]) });
    await rereadAll(client);
    expect(screen.queryByRole('button', { name: 'Alfa' })).toBeNull();
    expect([supplier(), shown('Scris')]).toEqual(['Alfa', true]);
  });

  it('filele: formularul rămâne cât se citesc celelalte, iar fiecare filă întreabă numai de al ei', async () => {
    await show();
    inRow('Nume unu', 'common.edit');
    type(name(), 'Scris');
    openTab('purch.cat.tab.rules');
    noQuestion();
    await screen.findByText('surub*');
    inRow('surub*', 'common.edit');
    type(screen.getByLabelText(t('purch.cat.rule.pattern')), 'Regula mea');
    inRow('piulita*', 'common.edit');
    await answerLeave(false);
    expect(shown('Regula mea')).toBe(true);
    inRow('piulita*', 'common.edit');
    await answerLeave(true);
    await waitFor(() => expect(shown('piulita*')).toBe(true));
    expect(shown('Scris')).toBe(true);
    openTab('purch.cat.tab.uoms');
    await screen.findByText('PCS');
    inRow('PCS', 'common.edit');
    type(screen.getByLabelText(t('purch.cat.uom.supplierCode')), 'UM MEA');
    inRow('BOX', 'common.edit');
    await answerLeave(true);
    await waitFor(() => expect(shown('BOX')).toBe(true));
    openTab('purch.cat.tab.items');
    expect(name()).toBeVisible();
    expect(name().value).toBe('Scris');
    await expectDirty();
  });

  it('regula de potrivire: salvarea păstrează centrul de cost; ștergerea celei deschise întreabă, a alteia nu', async () => {
    await show();
    openTab('purch.cat.tab.rules');
    await screen.findByText('surub*');
    const pattern = () => screen.getByLabelText(t('purch.cat.rule.pattern'));
    press('purch.cat.rule.add');
    await expectClean();
    expectAllItems();
    type(pattern(), 'Scris');
    await expectDirty();
    inRow('piulita*', 'common.delete');
    await waitFor(() => expect(writes).toHaveLength(1));
    noQuestion();
    expect(shown('Scris')).toBe(true);
    await waitFor(() => expect(buttons('common.delete')[0]).toBeEnabled());
    await expectAsks(
      () => inRow('surub*', 'common.edit'),
      'Scris',
      () => shown('surub*'),
    );
    type(pattern(), 'Scris');
    await expectDirty();
    // Centrul de cost ieșit din listă rămâne pe regulă, cu codul lui; proiectul se poate alege.
    expect(screen.getByLabelText(t('purch.cat.rule.costCenter'))).toHaveDisplayValue('ADM');
    await screen.findByRole('option', { name: 'P1 · Proiect unu' });
    type(screen.getByLabelText(t('purch.cat.rule.project')), '9');
    inRow('surub*', 'common.delete');
    await answerLeave(false);
    expect(writes).toHaveLength(1);
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${rulesPath}/{id}`, body: { id: 5, pattern: 'Scris', costCenterId: 4, projectId: 9, rowVersion: 'V1' } });
    await waitFor(() => expect(buttons('common.delete')[0]).toBeEnabled());
    inRow('surub*', 'common.edit');
    inRow('surub*', 'common.delete');
    await waitFor(() => expect(calls().at(-1)).toBe(`DELETE ${rulesPath}/{id}`));
    expect(screen.queryByLabelText(t('purch.cat.rule.pattern'))).toBeNull();
  });

  it('maparea UM: salvarea, același rând, ștergerea celui deschis; lista de unități necitită se vede', async () => {
    await show({ '/api/core/items/lookups': down });
    openTab('purch.cat.tab.uoms');
    await screen.findByText('PCS');
    const code = () => screen.getByLabelText(t('purch.cat.uom.supplierCode'));
    inRow('PCS', 'common.edit');
    expect(await screen.findByText('Fără rețea')).toBeTruthy();
    type(code(), 'SCRIS');
    inRow('PCS', 'common.edit');
    noQuestion();
    expect(shown('SCRIS')).toBe(true);
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${uomsPath}/{id}`, body: { id: 7, supplierUomCode: 'SCRIS', rowVersion: 'V1' } });
    press('purch.cat.uom.add');
    await expectClean();
    expectAllItems();
    type(code(), 'SCRIS');
    await expectDirty();
    press('common.cancel');
    await expectClean();
    inRow('BOX', 'common.edit');
    type(code(), 'SCRIS');
    await expectDirty();
    inRow('BOX', 'common.delete');
    await answerLeave(true);
    await waitFor(() => expect(calls().at(-1)).toBe(`DELETE ${uomsPath}/{id}`));
    expect(shown('SCRIS')).toBe(false);
  });

  it('recitirea eșuată nu ia de pe ecran formularul început în nicio filă', async () => {
    const { client } = await show();
    openTab('purch.cat.tab.rules');
    await screen.findByText('surub*');
    inRow('surub*', 'common.edit');
    type(screen.getByLabelText(t('purch.cat.rule.pattern')), 'Scris');
    changeReads({ [itemsPath]: down, [rulesPath]: down, [uomsPath]: down });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    expect(screen.getByText('surub*')).toBeTruthy();
    expect(await screen.findByText(t('app.reloadError'))).toBeTruthy();
    await expectDirty();
  });
});

describe('listele de prețuri ale furnizorilor', () => {
  const listsPath = '/api/purchasing/price-lists';
  const listPath = '/api/purchasing/price-lists/{id}';
  const row = (id: number, patch: object = {}) => ({
    id,
    partnerId: 1,
    partnerName: 'Alfa',
    code: `L${String(id)}`,
    name: `Lista ${String(id)}`,
    currencyCode: 'RON',
    pricesIncludeVat: false,
    validFrom: '2026-01-01',
    validTo: null,
    sourceQuotationId: null,
    status: 1,
    notes: null,
    lineCount: 1,
    rowVersion: 'V1',
    ...patch,
  });
  const line = (id: number, unitPrice: string) => ({
    id,
    itemVariantId: id,
    variantCode: `V${String(id)}`,
    variantName: 'Produs',
    uomId: 1,
    uomCode: 'BUC',
    minQty: '0',
    unitPrice,
    discountPct: '0',
    validFrom: null,
    validTo: null,
  });
  const lines = [line(4, '37'), line(5, '50')];
  const lists = (...rows: ReturnType<typeof row>[]) => ({
    [listsPath]: rows,
    [listPath]: (init: unknown) => {
      const { id } = (init as { params: { path: { id: number } } }).params.path;
      return { header: rows.find((r) => r.id === id) ?? row(id), lines };
    },
  });
  const show = async (...rows: ReturnType<typeof row>[]) => {
    const view = showScreen(<PricesPage />, {
      reads: { '/api/core/currencies': [{ code: 'RON', name: 'Leu', isActive: true }], ...lists(...rows) },
      writes: {
        [listPath]: { id: 1, rowVersion: 'V2' },
        [listsPath]: { id: 3, rowVersion: 'V1' },
        [`${listPath}/activate`]: { replacedLists: 0, rowVersion: 'V2' },
      },
    });
    await screen.findByDisplayValue('37');
    await expectClean();
    return view;
  };
  const price = (from: string, to: string) => type(screen.getByDisplayValue(from), to);
  const openTab = (id: 'lines' | 'header') => fireEvent.click(screen.getAllByRole('tab')[id === 'lines' ? 0 : 1] as HTMLElement);
  const field = (key: TextKey) => screen.getByLabelText(t(key));
  const sentPrices = () => (writes.at(-1)?.body as { lines: { unitPrice: string }[] }).lines.map((l) => Number(l.unitPrice));
  const title = () => screen.getByRole('heading', { level: 2 }).textContent;

  it('salvarea păstrează fila; după o recitire eșuată, a doua pleacă de la versiunea primită', async () => {
    const { client } = await show(row(1), row(2));
    openTab('header');
    type(field('purch.price.name'), 'Scris');
    changeReads({ [listsPath]: down, [listPath]: down });
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${listPath}`, body: { id: 1, name: 'Scris', rowVersion: 'V1' } });
    type(field('purch.price.name'), 'Scris iar');
    await expectDirty();
    await rereadAll(client);
    expect(shown('Scris iar')).toBe(true);
    press('common.save');
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ name: 'Scris iar', rowVersion: 'V2' });
  });

  it('prețul ambiguu oprește salvarea și din „Antet”: tabul lui se deschide, cu cele două scrieri', async () => {
    await show(row(1));
    price('37', '1.500');
    openTab('header');
    expect(shown('1.500')).toBe(false);
    press('common.save');
    expect(await screen.findByText(/Scrieți 1500 sau 1,5\.$/)).toHaveTextContent(t('purch.price.err.fix'));
    expect(shown('1.500')).toBe(true);
    expect(writes).toEqual([]);
  });

  it('prețul scris după salvare rămâne când sosește recitirea ei', async () => {
    const { client } = await show(row(1));
    price('37', '38');
    changeReads({ [listPath]: down });
    await expectSaveCycle(() => press('common.save'));
    price('38', '39');
    changeReads({ [listPath]: { header: row(1, { rowVersion: 'V2' }), lines: [line(4, '38.000000'), line(5, '50.000000')] } });
    await rereadAll(client);
    expect(shown('39')).toBe(true);
    press('common.save');
    await expectClean();
    expect(sentPrices()).toEqual([39, 50]);
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V2' });
  });

  it('recitirea fără schimbări nu e o modificare; ce schimbă un coleg în antet se adaugă la prețul scris', async () => {
    const { client } = await show(row(1));
    price('37', '38');
    changeReads({ [listPath]: { header: row(1, { name: 'Al colegului', rowVersion: 'V7' }), lines } });
    await rereadAll(client);
    expect(shown('38')).toBe(true);
    press('common.save');
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ name: 'Al colegului', rowVersion: 'V7' });
    expect(sentPrices()).toEqual([38, 50]);
  });

  it('prețurile schimbate și de un coleg pleacă cu versiunea veche; „Anulează” le aduce pe ale lui', async () => {
    const { client } = await show(row(1));
    price('37', '38');
    changeReads({ [listPath]: { header: row(1, { rowVersion: 'V7' }), lines: [line(4, '36'), line(5, '50')] } });
    await rereadAll(client);
    failWrites(true);
    press('common.save');
    await screen.findByText('Refuzat de server.');
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V1' });
    press('common.cancel');
    expect(shown('36')).toBe(true);
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    await expectClean();
  });

  it('lista activată de un coleg nu se mai poate salva: ce s-a scris nu se mai vede și nu se mai întreabă de el', async () => {
    const { client } = await show(row(1));
    price('37', '38');
    await expectDirty();
    changeReads({ [listPath]: { header: row(1, { status: 2, rowVersion: 'V7' }), lines } });
    await rereadAll(client);
    expect(screen.getByDisplayValue('37')).toBeDisabled();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
    await expectClean();
  });

  it('închiderea începută dispare când lista e închisă de un coleg; cea reușită se încheie', async () => {
    const { client } = await show(row(1, { status: 2 }));
    press('purch.price.close');
    type(field('purch.price.closeOn'), '2026-12-31');
    await expectClean();
    failWrites(true);
    press('purch.price.close');
    await screen.findByText('Refuzat de server.');
    expect(field('purch.price.closeOn')).toHaveValue('2026-12-31');
    failWrites(false);
    changeReads({ [listPath]: down });
    press('purch.price.close');
    await waitFor(() => expect(screen.queryByLabelText(t('purch.price.closeOn'))).toBeNull());
    expect(writes.at(-1)).toMatchObject({ call: `POST ${listPath}/close`, body: { closedOn: '2026-12-31' } });
    await waitFor(() => expect(buttons('purch.price.close')[0]).toBeEnabled());
    press('purch.price.close');
    changeReads({ [listPath]: { header: row(1, { status: 3, rowVersion: 'V7' }), lines } });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('purch.price.closeOn'))).toBeNull();
  });

  it('ștergerea întreabă: „Rămân” nu trimite nimic, iar după „Renunț” textul nu revine nici dacă serverul refuză', async () => {
    await show(row(1), row(2));
    fireEvent.click(screen.getByRole('button', { name: 'L1' }));
    price('37', '38');
    await expectDirty();
    press('common.delete');
    await answerLeave(false);
    expect(writes).toEqual([]);
    expect(shown('38')).toBe(true);
    failWrites(true);
    press('common.delete');
    await answerLeave(true);
    await screen.findByText('Refuzat de server.');
    expect(shown('38')).toBe(false);
    await expectClean();
    failWrites(false);
    changeReads({ [listsPath]: [row(2)] });
    press('common.delete');
    await waitFor(() => expect(title()).toContain('L2'));
    expect(calls()).toEqual([`DELETE ${listPath}`, `DELETE ${listPath}`]);
  });

  it('activarea așteaptă salvarea, apoi trimite lista salvată', async () => {
    await show(row(1));
    price('37', '38');
    expect(buttons('purch.price.activate')[0]).toBeDisabled();
    press('common.save');
    await waitFor(() => expect(buttons('purch.price.activate')[0]).toBeEnabled());
    press('purch.price.activate');
    await waitFor(() => expect(calls().at(-1)).toBe(`POST ${listPath}/activate`));
  });

  it('altă listă, lista nouă și copia întreabă; copia pornește de la lista salvată', async () => {
    await show(row(1), row(2));
    price('37', '38');
    await expectAsks(
      () => fireEvent.click(screen.getByRole('button', { name: 'L2' })),
      '38',
      () => title()?.includes('L2') && shown('37'),
    );
    price('37', '38');
    await expectAsks(
      () => press('purch.price.copy'),
      '38',
      () => title()?.includes(t('purch.price.new')),
    );
    expect(shown('37')).toBe(true);
    price('37', '38');
    await expectAsks(
      () => fireEvent.click(screen.getByRole('button', { name: 'L1' })),
      '38',
      () => title()?.includes('L1') && shown('37'),
    );
  });

  it('după o salvare necitită înapoi, copia pornește de la prețul salvat, nu de la cel citit înainte', async () => {
    await show(row(1));
    price('37', '38');
    changeReads({ [listPath]: down });
    press('common.save');
    await expectClean();
    price('38', '39');
    await expectDirty();
    press('purch.price.copy');
    await answerLeave(true);
    await waitFor(() => expect(title()).toContain(t('purch.price.new')));
    expect(shown('38')).toBe(true);
  });

  it('copia păstrează articolul ales pentru UM, iar aceeași variantă aleasă din nou nu e o modificare', async () => {
    await show(row(1));
    type(screen.getAllByLabelText('varianta')[0] as HTMLElement, '6');
    expect(screen.getAllByLabelText('um')[0]).toHaveAttribute('data-item', '60');
    type(screen.getAllByLabelText('um')[0] as HTMLElement, '1');
    press('common.save');
    await expectClean();
    changeReads({ [listPath]: { header: row(1, { rowVersion: 'V2' }), lines: [line(6, '37'), line(5, '50')] } });
    await waitFor(() => expect(buttons('purch.price.copy')[0]).toBeEnabled());
    press('purch.price.copy');
    await waitFor(() => expect(title()).toContain(t('purch.price.new')));
    expect(screen.getAllByLabelText('um')[0]).toHaveAttribute('data-item', '60');
    await expectClean();
  });

  it('lista nouă: salvarea o deschide pe cea salvată, iar „Anulează” nu întreabă', async () => {
    await show(row(1));
    press('purch.price.new');
    await waitFor(() => expect(title()).toContain(t('purch.price.new')));
    await expectClean();
    openTab('header');
    type(field('purch.price.code'), 'Scris');
    await expectDirty();
    press('common.cancel');
    noQuestion();
    await waitFor(() => expect(title()).toContain('L1'));
    press('purch.price.copy');
    await waitFor(() => expect(title()).toContain(t('purch.price.new')));
    openTab('header');
    type(field('purch.price.code'), 'L3');
    changeReads(lists(row(1), row(3)));
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)).toMatchObject({ call: `POST ${listsPath}`, body: { id: null, code: 'L3', rowVersion: null } });
    await waitFor(() => expect(title()).toContain('L3'));
  });

  it('importul scrie antetul, nu și liniile sau notele: cât ele sunt nesalvate, nu se oferă', async () => {
    await show(row(1));
    const offered = () => screen.getByText(/^import/).closest('[hidden]') === null;
    openTab('header');
    type(field('purch.price.name'), 'Scris');
    expect(offered()).toBe(true);
    type(field('purch.price.notes'), 'Notă');
    expect(offered()).toBe(false);
    expect(screen.getByText(t('purch.price.saveFirst'))).toBeTruthy();
    type(field('purch.price.notes'), '');
    openTab('lines');
    price('37', '38');
    expect(offered()).toBe(false);
    price('38', '37');
    expect(offered()).toBe(true);
    press('purch.price.new');
    await answerLeave(true);
    await waitFor(() => expect(title()).toContain(t('purch.price.new')));
    fireEvent.click(screen.getByText(/^import/));
    await waitFor(() => expect(title()).toContain('L77'));
  });
});
