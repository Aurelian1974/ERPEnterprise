import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { NewManualNotePage, NewManualReceiptPage } from '../purchasing/ManualDocPages';
import { NewOrderPage } from '../purchasing/OrderEditPage';
import { NewDeliveryNotePage } from '../sales/DeliveryNotesPages';
import { NewInvoicePage } from '../sales/InvoicesPages';
import { NewSalesOrderPage } from '../sales/OrdersPages';
import { NewProformaPage } from '../sales/ProformasPages';
import { NewQuotePage } from '../sales/QuotesPages';
import { answerLeave, changeReads, expectClean, expectDirty, failWrites, itemReads, noQuestion, showScreen, writes } from '../testing/formHarness';

// Introducerea pe grilă (Nucleu 3.3.1, regula 15; R246): modelul ales, cantitățile pe celule, o linie pentru fiecare celulă, în toate documentele.

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../inventory/LotPickers', () => ({
  VariantPicker: ({ value, onChange }: { readonly value: { label: string } | undefined; readonly onChange: (v: object) => void }) => (
    <>
      <output aria-label="varianta liniei">{value?.label ?? '(goală)'}</output>
      <button type="button" onClick={() => onChange({ id: 99, itemId: 9, label: 'Altă variantă' })}>
        schimbă varianta
      </button>
    </>
  ),
  PartnerPicker: ({ onChange }: { readonly onChange: (v: { id: number; name: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 3, name: 'Partener 3' })}>
      alege partenerul
    </button>
  ),
  WarehouseSelect: ({ onChange }: { readonly onChange: (id: number) => void }) => (
    <button type="button" onClick={() => onChange(2)}>
      alege gestiunea
    </button>
  ),
  SearchPicker: (props: {
    readonly selected: { id: number } | undefined;
    readonly find: (text: string) => Promise<{ value: string }[]>;
    readonly placeholder: string;
    readonly onPick: (item: { value: string } | undefined) => void;
  }) => (
    <input
      aria-label={props.placeholder}
      value={props.selected?.id ?? ''}
      onChange={(e) => {
        const wanted = e.target.value;
        void props.find('').then((rows) => props.onPick(rows.find((r) => r.value === wanted)));
      }}
    />
  ),
}));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const variant = (id: number, size: number, color: number, patch: object = {}) => ({
  id,
  itemId: 7,
  uid: 'u',
  code: `TR-${String(id)}`,
  name: `Tricou ${String(id)}`,
  isActive: true,
  axis1ValueId: size,
  axis2ValueId: color,
  axis3ValueId: null,
  axisText: null,
  firstUsedAt: null,
  barcodeCount: 0,
  rowVersion: `V${String(id)}`,
  ...patch,
});
const value = (slot: number, valueId: number, name: string) => ({ slot, valueId, code: name, name, colorHex: null, groupId: null, sortOrder: valueId });
const slot = (n: number, attributeName: string) => ({ slot: n, attributeId: 70 + n, attributeName, valueListId: n, variantCreationMode: 1 });
/** Mărimile S și M pe rânduri, culorile Alb și Roșu pe coloane. */
const page = (...variants: readonly object[]) => ({
  variants,
  slots: [slot(1, 'Mărime'), slot(2, 'Culoare')],
  allowed: [value(1, 11, 'S'), value(1, 12, 'M'), value(2, 21, 'Alb'), value(2, 22, 'Roșu')],
});
const all = [variant(31, 11, 21), variant(32, 11, 22), variant(33, 12, 21), variant(34, 12, 22)];
const VARIANTS = '/api/core/items/{id}/variants';
const ENSURE = '/api/core/items/{id}/variants/ensure';
const REACTIVATE = '/api/core/items/{id}/variants/{variantId}';
const searches: unknown[] = [];
const reads = (variants: unknown = page(...all)) => ({
  '/api/core/me': { companyId: 1, permissions: [], modules: [], companies: [] },
  '/api/core/items': (init: { params: { query: unknown } }) => {
    searches.push(init.params.query);
    return { items: [7, 8].map((id) => ({ id, code: `TR${String(id)}`, name: `Tricou ${String(id)}` })), total: 2, activeCount: 2 };
  },
  ...itemReads,
  '/api/inventory/warehouses': { warehouses: [{ id: 2, code: 'DEP', name: 'Depozit', kind: 1, isActive: true, isBlocked: false, thirdPartyId: null }] },
  '/api/core/partners/{id}': { id: 3, address: 'Str. 1', city: 'Cluj', countyCode: 'CJ', countryCode: 'RO' },
  '/api/purchasing/supplier-terms/{partnerId}': { currencyCode: 'RON', paymentTermDays: 30, leadTimeDays: 5 },
  [VARIANTS]: variants,
});
const VIEW = ['Core.Item.View'];
const show = (element: ReactElement, options: Partial<Parameters<typeof showScreen>[1]> = {}) =>
  showScreen(element, { reads: reads(), permissions: VIEW, ...options });

const type = (element: HTMLElement, text: string) => fireEvent.change(element, { target: { value: text } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const cell = (name: string) => screen.getByLabelText<HTMLInputElement>(name);
const openGrid = async (model = '7') => {
  fireEvent.click(await screen.findByRole('button', { name: t('variant.addByGrid') }));
  type(screen.getByLabelText(t('variant.chooseModel')), model);
  return screen.findByRole('group', { name: t('variant.grid') });
};
const applyLines = async (count: number) => {
  press(t('variant.apply', { count }));
  await waitFor(() => expect(notify).toHaveBeenCalledWith(t('variant.added', { count })));
};
const labels = () => screen.getAllByLabelText('varianta liniei').map((o) => o.textContent);
/** Citirea care pică, pentru `reads`. */
const down = () => {
  throw new Error('Fără rețea');
};
const posted = (path: string) => writes.filter((w) => w.call === `POST ${path}`).map((w) => w.body);

interface Doc {
  readonly name: string;
  readonly element: ReactElement;
  readonly at?: string;
  readonly fill: () => void;
  readonly save: string;
  /** Cum pleacă o linie: varianta, cantitatea și UM-ul de bază, scris: fără el, vânzările ar lua UM-ul de comandă din catalogul clientului. */
  readonly line: (variantId: number, qty: string) => object;
}
// Selectorul stă într-o etichetă, deci butonul lui are numele câmpului: se apasă după text.
const pick = (text: string) => fireEvent.click(screen.getByText(text));
const partner = () => pick('alege partenerul');
const warehouse = () => pick('alege gestiunea');
const chooseWarehouse = () => {
  const list = screen.getAllByRole('combobox').find((c) => within(c).queryByRole('option', { name: /DEP/ }) !== null);
  type(list as HTMLElement, '2');
};
const docs: readonly Doc[] = [
  {
    name: 'comanda la furnizor',
    element: <NewOrderPage />,
    fill: partner,
    save: '/api/purchasing/orders',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'NIR-ul manual',
    element: <NewManualReceiptPage />,
    at: '/?tx=4',
    fill: () => {
      partner();
      warehouse();
      type(screen.getByLabelText(t('purch.receipt.wizard.docNo'), { exact: false }), 'AV 1');
    },
    save: '/api/purchasing/receipts',
    line: (itemVariantId, countedQty) => ({ itemVariantId, countedQty, uomId: 1 }),
  },
  {
    name: 'avizul furnizorului',
    element: <NewManualNotePage />,
    at: '/?tx=4',
    fill: () => {
      partner();
      warehouse();
      type(screen.getByLabelText(t('purch.receipt.wizard.docNo'), { exact: false }), 'AV 1');
    },
    save: '/api/purchasing/delivery-notes',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'oferta',
    element: <NewQuotePage />,
    fill: partner,
    save: '/api/sales/quotes',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'comanda clientului',
    element: <NewSalesOrderPage />,
    fill: partner,
    save: '/api/sales/orders',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'proforma',
    element: <NewProformaPage />,
    fill: () => {
      partner();
      for (const price of screen.getAllByLabelText(t('sales.doc.col.price'))) {
        type(price, '9');
      }
    },
    save: '/api/sales/proformas',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'factura cu livrare',
    element: <NewInvoicePage />,
    at: '/?tx=5&livrare=1',
    fill: () => {
      partner();
      chooseWarehouse();
    },
    save: '/api/sales/invoices',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
  {
    name: 'avizul de vânzare',
    element: <NewDeliveryNotePage />,
    at: '/?tx=4',
    fill: () => {
      partner();
      chooseWarehouse();
    },
    save: '/api/sales/delivery-notes',
    line: (itemVariantId, qty) => ({ itemVariantId, qty, uomId: 1 }),
  },
];

describe('liniile din grilă ajung în document', () => {
  it.each(docs)('$name: fiecare celulă cu cantitate e o linie, în ordinea grilei, iar rândul gol de pornire dispare', async (doc) => {
    show(doc.element, doc.at === undefined ? {} : { at: doc.at });
    await openGrid();
    type(cell('M / Roșu'), '3');
    type(cell('S / Alb'), '2,5');
    type(cell('M / Alb'), '0');
    await applyLines(2);
    expect(labels()).toEqual(['TR-31 · Tricou 31', 'TR-34 · Tricou 34']);
    expect(posted(ENSURE)).toEqual([]);
    doc.fill();
    press(t('common.save'));
    await waitFor(() => expect(posted(doc.save)).toHaveLength(1));
    const [body] = posted(doc.save) as [{ lines: object[] }];
    expect(body.lines).toHaveLength(2);
    expect(body.lines).toMatchObject([doc.line(31, '2.5'), doc.line(34, '3')]);
    await expectClean();
    noQuestion();
  });

  it.each(docs)('$name: UM-ul liniei e la vedere: pleacă cel ales, iar la altă variantă revine cel de bază', async (doc) => {
    show(doc.element, doc.at === undefined ? {} : { at: doc.at });
    await openGrid();
    type(cell('S / Alb'), '2');
    type(cell('M / Alb'), '3');
    await applyLines(2);
    const uoms = () => screen.getAllByRole<HTMLSelectElement>('combobox', { name: 'UM' });
    const chosen = () => uoms().map((u) => u.value);
    expect(chosen()).toEqual(['1', '1']);
    // Numai unitățile din setul articolului.
    await waitFor(() =>
      expect(
        within(uoms()[0] as HTMLElement)
          .getAllByRole('option')
          .map((o) => o.textContent),
      ).toEqual(['BUC', 'CUT']),
    );
    type(uoms()[0] as HTMLElement, '2');
    type(uoms()[1] as HTMLElement, '2');
    expect(chosen()).toEqual(['2', '2']);
    fireEvent.click(screen.getAllByText('schimbă varianta')[0] as HTMLElement);
    await waitFor(() => expect(chosen()).toEqual(['1', '2']));
    doc.fill();
    press(t('common.save'));
    await waitFor(() => expect(posted(doc.save)).toHaveLength(1));
    expect(posted(doc.save)).toMatchObject([
      {
        lines: [
          { itemVariantId: 99, uomId: 1 },
          { itemVariantId: 33, uomId: 2 },
        ],
      },
    ]);
  });

  it.each(docs.filter((doc) => ['proforma', 'factura cu livrare', 'avizul de vânzare'].includes(doc.name)))(
    '$name: linia scrisă de mână propune UM de bază; fără UM nu pleacă, altfel serverul ar lua UM-ul de comandă al clientului',
    async (doc) => {
      show(doc.element, { ...(doc.at === undefined ? {} : { at: doc.at }), reads: { ...reads(), '/api/core/items/{id}': down } });
      fireEvent.click(await screen.findByText('schimbă varianta'));
      type(screen.getByLabelText(t('sales.doc.col.qty')), '2');
      doc.fill();
      const uom = () => screen.getByRole('combobox', { name: 'UM' });
      expect(uom()).toBeValid();
      press(t('common.save'));
      expect(await screen.findByText(/UM, cantitate pozitivă|UM și cantitate pozitivă/)).toBeInTheDocument();
      expect(uom()).toBeInvalid();
      expect(posted(doc.save)).toEqual([]);
      changeReads(reads());
      press(t('app.retry'));
      await waitFor(() => expect(uom()).toHaveValue('1'));
      expect(uom()).toBeValid();
      press(t('common.save'));
      await waitFor(() => expect(posted(doc.save)).toHaveLength(1));
      expect(posted(doc.save)).toMatchObject([{ lines: [{ itemVariantId: 99, uomId: 1, qty: '2' }] }]);
    },
  );

  it.each(docs)('$name: articolul care nu s-a putut citi e spus o singură dată, cu cauza; reîncercarea propune UM-ul pe toate liniile', async (doc) => {
    show(doc.element, { ...(doc.at === undefined ? {} : { at: doc.at }), reads: { ...reads(), '/api/core/items/{id}': down } });
    fireEvent.click(await screen.findByText('schimbă varianta'));
    press(doc.save.includes('purchasing') ? t('purch.price.addLine') : t('sales.doc.addLine'));
    fireEvent.click(screen.getAllByText('schimbă varianta')[1] as HTMLElement);
    const cause = t('uom.readError', { cause: 'Fără rețea' });
    expect(await screen.findByText(cause)).toBeInTheDocument();
    expect(screen.getAllByRole('alert')).toHaveLength(1);
    const chosen = () => screen.getAllByRole<HTMLSelectElement>('combobox', { name: 'UM' }).map((u) => u.value);
    expect(chosen()).toEqual(['', '']);
    changeReads(reads());
    press(t('app.retry'));
    await waitFor(() => expect(chosen()).toEqual(['1', '1']));
    expect(screen.queryByText(cause)).toBeNull();
  });

  it('unitățile de măsură care nu s-au putut citi sunt spuse de cadru (R241), apoi, de la prima linie cu articol, de document, cu reîncercare', async () => {
    show(<NewProformaPage />, { reads: { ...reads(), '/api/core/items/lookups': down } });
    const line = await screen.findByText('schimbă varianta');
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(screen.queryByRole('alert')).toBeNull();
    expect(await screen.findByText(t('app.loadPartError'))).toBeInTheDocument();
    fireEvent.click(line);
    expect(await screen.findByText(t('uom.readError', { cause: 'Fără rețea' }))).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByText(t('app.loadPartError'))).toBeNull());
    changeReads(reads());
    press(t('app.retry'));
    await waitFor(() => expect(screen.getByRole('combobox', { name: 'UM' })).toHaveValue('1'));
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it.each(docs)('$name: salvarea se oprește cât în grilă sunt cantități neadăugate', async (doc) => {
    show(doc.element, doc.at === undefined ? {} : { at: doc.at });
    await openGrid();
    type(cell('S / Alb'), '2');
    await applyLines(1);
    doc.fill();
    type(screen.getByLabelText(t('variant.chooseModel')), '7');
    type(await screen.findByLabelText('S / Roșu'), '4');
    notify.mockClear();
    press(t('common.save'));
    expect(notify).toHaveBeenCalledWith(t('unsaved.pendingEntry'), 'error');
    expect(posted(doc.save)).toEqual([]);
    press(t('common.close'));
    press(t('common.save'));
    await waitFor(() => expect(posted(doc.save)).toHaveLength(1));
  });
});

describe('grila documentelor', () => {
  const open = (options: Partial<Parameters<typeof showScreen>[1]> = {}) => {
    searches.length = 0;
    show(<NewQuotePage />, options);
    return openGrid();
  };

  it('caută numai modelele cu variante, active și stocabile, și spune UM-ul de bază în care se scrie', async () => {
    await open();
    expect(searches).toEqual([{ IsStockable: true, IsActive: true, HasAxes: true, PageSize: 30 }]);
    expect(screen.getByText(t('variant.inBaseUom', { uom: 'BUC' }))).toBeInTheDocument();
  });

  it.each<[string, ReactElement, string, string[]]>([
    ['fără dreptul de a vedea articolele', <NewQuotePage />, '/', []],
    ['la factura mijloacelor fixe', <NewInvoicePage />, '/?tx=5&mf=1', VIEW],
    ['la factura fără aviz, care nu primește articole stocabile', <NewInvoicePage />, '/?tx=5', VIEW],
  ])('butonul lipsește %s', async (_, element, at, permissions) => {
    show(element, { at, permissions });
    expect(await screen.findByRole('button', { name: t('sales.doc.addLine') })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('variant.addByGrid') })).toBeNull();
  });

  it('varianta care lipsește se creează la adăugare, iar eticheta ei vine din recitire; liniile scrise rămân', async () => {
    let variants = page(all[0] as object);
    await open({
      reads: { ...reads(), [VARIANTS]: () => variants },
      writes: {
        [ENSURE]: () => {
          variants = page(all[0] as object, variant(40, 12, 22));
          return { variantId: 40, isActive: true, created: true };
        },
      },
    });
    // Celula fără variantă e marcată; cea care o are deja, nu.
    expect(cell('M / Roșu')).toHaveAttribute('placeholder', t('variant.new'));
    expect(cell('S / Alb')).not.toHaveAttribute('placeholder');
    type(screen.getByLabelText(t('sales.doc.col.discount')), '5');
    type(cell('S / Alb'), '1');
    type(cell('M / Roșu'), '2');
    await applyLines(2);
    expect(posted(ENSURE)).toEqual([{ itemId: 7, value1: 12, value2: 22, value3: null }]);
    expect(labels()).toEqual(['(goală)', 'TR-31 · Tricou 31', 'TR-40 · Tricou 40']);
    // Panoul rămâne deschis, gol, pentru modelul următor.
    expect(screen.getByLabelText(t('variant.chooseModel'))).toHaveValue('');
    expect(screen.queryByRole('group', { name: t('variant.grid') })).toBeNull();
  });

  it('refuzul serverului numește celula și nu adaugă nicio linie', async () => {
    await open({ reads: reads(page()) });
    type(cell('S / Alb'), '1');
    failWrites(true);
    press(t('variant.apply', { count: 1 }));
    expect(await screen.findByRole('alert')).toHaveTextContent('S / Alb: Refuzat de server.');
    expect(labels()).toEqual(['(goală)']);
    expect(cell('S / Alb')).toHaveValue('1');
  });

  it('variantele inactive sunt ascunse, iar cine nu administrează articolele nu le poate arăta', async () => {
    // Mărimea S e inactivă pe toate culorile: rândul ei dispare. Din M lipsește numai Alb.
    await open({ reads: reads(page(...all.map((v) => ({ ...v, isActive: v.id === 34 })))) });
    expect(screen.queryByRole('rowheader', { name: 'S' })).toBeNull();
    expect(screen.queryByRole('columnheader', { name: 'Alb' })).toBeNull();
    expect(cell('M / Roșu')).toBeInTheDocument();
    expect(screen.queryByLabelText(t('variant.showInactive'))).toBeNull();
  });

  it('într-un rând cu alte variante, celula inactivă nu primește cantitate; toate inactive: se spune', async () => {
    await open({ reads: reads(page({ ...(all[0] as object), isActive: false }, ...all.slice(1))) });
    expect(screen.queryByLabelText('S / Alb')).toBeNull();
    expect(screen.getByTitle(t('variant.inactive'))).toBeInTheDocument();
    changeReads({ [VARIANTS]: page(...all.map((v) => ({ ...v, isActive: false }))) });
    type(screen.getByLabelText(t('variant.chooseModel')), '8');
    expect(await screen.findByText(t('variant.allInactive'))).toBeInTheDocument();
  });

  it('bifa inactivelor apare numai când grila are ce arăta: varianta inactivă a unei valori scoase din model nu e în ea', async () => {
    await open({ permissions: [...VIEW, 'Core.Item.Manage'], reads: reads(page(...all, variant(39, 13, 21, { isActive: false }))) });
    expect(screen.queryByLabelText(t('variant.showInactive'))).toBeNull();
  });

  it('cine administrează articolele arată și reactivează o variantă, fără să piardă cantitățile scrise', async () => {
    let first: object = { ...(all[0] as object), isActive: false };
    await open({
      permissions: [...VIEW, 'Core.Item.Manage'],
      reads: { ...reads(), [VARIANTS]: () => page(first, ...all.slice(1)) },
      writes: {
        [REACTIVATE]: () => {
          first = all[0] as object;
          return { id: 31, rowVersion: 'V31b' };
        },
      },
    });
    type(cell('M / Roșu'), '2');
    fireEvent.click(screen.getByLabelText(t('variant.showInactive')));
    press(t('variant.reactivateNamed', { name: 'S / Alb' }));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('variant.reactivated')));
    expect(writes).toEqual([
      {
        call: `PUT ${REACTIVATE}`,
        body: { id: 31, itemId: 7, code: 'TR-31', name: 'Tricou 31', isActive: true, rowVersion: 'V31' },
      },
    ]);
    type(await screen.findByLabelText('S / Alb'), '1');
    expect(cell('M / Roșu')).toHaveValue('2');
    await applyLines(2);
    expect(labels()).toEqual(['TR-31 · Tricou 31', 'TR-34 · Tricou 34']);
  });

  it('o variantă dezactivată cât s-a scris cantitatea nu ajunge pe document: se spune care, iar cantitatea rămâne', async () => {
    await open();
    type(cell('S / Alb'), '1');
    type(cell('M / Roșu'), '2');
    changeReads({ [VARIANTS]: page({ ...(all[0] as object), isActive: false }, ...all.slice(1)) });
    press(t('variant.apply', { count: 2 }));
    expect((await screen.findByRole('alert')).textContent).toBe(t('variant.inactiveTyped', { names: 'S / Alb' }));
    expect(screen.queryByRole('button', { name: t('variant.reactivateNamed', { name: 'S / Alb' }) })).toBeNull();
    expect(labels()).toEqual(['(goală)']);
    type(cell('S / Alb'), '');
    expect(screen.queryByRole('alert')).toBeNull();
    await applyLines(1);
    expect(labels()).toEqual(['TR-34 · Tricou 34']);
  });

  it('cine administrează articolele o reactivează pe loc, cu cantitatea scrisă; refuzul pentru versiunea veche recitește varianta', async () => {
    let first = { ...(all[0] as { rowVersion: string }), isActive: false, rowVersion: 'V2' };
    let refuses = true;
    await open({
      permissions: [...VIEW, 'Core.Item.Manage'],
      writes: {
        [REACTIVATE]: () => {
          if (refuses) {
            refuses = false;
            first = { ...first, rowVersion: 'V3' };
            throw new ApiError(409, { detail: 'Varianta a fost modificată de alt utilizator.' });
          }
          first = { ...first, isActive: true };
          return { id: 31, rowVersion: 'V4' };
        },
      },
    });
    type(cell('S / Alb'), '1');
    changeReads({ [VARIANTS]: () => page(first, ...all.slice(1)) });
    press(t('variant.apply', { count: 1 }));
    expect((await screen.findByRole('alert')).textContent).toBe(t('variant.inactiveTyped.manager', { names: 'S / Alb' }));
    const reactivate = t('variant.reactivateNamed', { name: 'S / Alb' });
    press(reactivate);
    expect(await screen.findByText(/modificată de alt utilizator/)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: reactivate })).toBeEnabled());
    press(reactivate);
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('variant.reactivated')));
    expect(writes.map((w) => (w.body as { rowVersion: string }).rowVersion)).toEqual(['V2', 'V3']);
    expect(cell('S / Alb')).toHaveValue('1');
    await applyLines(1);
    expect(labels()).toEqual(['TR-31 · Tricou 31']);
  });

  it('alt model întreabă de cantitățile neadăugate; „Închide” nu întreabă și întoarce focusul la buton', async () => {
    await open();
    type(cell('S / Alb'), '1');
    await expectDirty();
    type(screen.getByLabelText(t('variant.chooseModel')), '8');
    await answerLeave(false);
    expect(cell('S / Alb')).toHaveValue('1');
    expect(screen.getByLabelText(t('variant.chooseModel'))).toHaveValue('7');
    type(screen.getByLabelText(t('variant.chooseModel')), '8');
    await answerLeave(true);
    await waitFor(() => expect(screen.getByLabelText(t('variant.chooseModel'))).toHaveValue('8'));
    expect(await screen.findByLabelText('S / Alb')).toHaveValue('');
    type(cell('S / Alb'), '3');
    press(t('common.close'));
    noQuestion();
    await expectClean();
    expect(screen.queryByRole('region', { name: t('variant.gridEntry') })).toBeNull();
    expect(screen.getByRole('button', { name: t('variant.addByGrid') })).toHaveFocus();
  });

  it('cantitatea negativă sau cu prea multe zecimale oprește adăugarea și se spune care e; zero nu e nimic de adăugat', async () => {
    await open();
    type(cell('S / Alb'), '0');
    await expectClean();
    type(cell('S / Alb'), '1');
    await expectDirty();
    for (const wrong of ['-2', '1,1234567', '1.500']) {
      type(cell('M / Alb'), wrong);
      expect(cell('M / Alb')).toBeInvalid();
      expect(screen.getByRole('button', { name: /Adaugă liniile/ })).toBeDisabled();
      expect(screen.getByText(t('variant.unreadable', { names: 'M / Alb' }))).toBeInTheDocument();
    }
    type(cell('M / Alb'), '');
    expect(screen.getByRole('button', { name: t('variant.apply', { count: 1 }) })).toBeEnabled();
  });

  it('cantitatea a cărei valoare a fost scoasă din model oprește adăugarea și e numită, până se renunță la ea', async () => {
    const { client } = show(<NewQuotePage />);
    await openGrid();
    type(cell('S / Alb'), ' 1 ');
    type(cell('S / Roșu'), '0');
    type(cell('M / Roșu'), '2');
    const now = page(...all.slice(2));
    changeReads({ [VARIANTS]: { ...now, allowed: now.allowed.filter((v) => v.name !== 'S') } });
    await act(() => client.invalidateQueries());
    const gone = t('variant.gone', { names: 'S / Alb (1)' });
    expect(await screen.findByText(gone)).toHaveAttribute('role', 'alert');
    expect(screen.queryByLabelText('S / Alb')).toBeNull();
    expect(screen.getByRole('button', { name: t('variant.apply', { count: 1 }) })).toBeDisabled();
    await expectDirty();
    press(t('variant.dropGone'));
    expect(screen.queryByText(gone)).toBeNull();
    expect(screen.getByRole('group', { name: t('variant.grid') })).toHaveFocus();
    expect(cell('M / Roșu')).toHaveValue('2');
    await applyLines(1);
    expect(labels()).toEqual(['TR-34 · Tricou 34']);
  });

  it('a treia axă se alege deasupra: cantitățile celorlalte valori rămân, iar una greșită e numită', async () => {
    const three = {
      ...page(...[51, 52].flatMap((third, i) => all.map((v) => ({ ...v, id: v.id + 100 * (i + 1), axis3ValueId: third })))),
      slots: [slot(1, 'Mărime'), slot(2, 'Culoare'), slot(3, 'Croi')],
    };
    three.allowed.push(value(3, 51, 'Larg'), value(3, 52, 'Slim'));
    await open({ reads: reads(three) });
    type(cell('S / Alb / Larg'), '-1');
    type(screen.getByLabelText('Croi'), '52');
    type(cell('M / Roșu / Slim'), '2');
    expect(screen.getByText(t('variant.unreadable', { names: 'S / Alb / Larg' }))).toBeInTheDocument();
    type(screen.getByLabelText('Croi'), '51');
    type(cell('S / Alb / Larg'), '1');
    await applyLines(2);
    expect(labels()).toEqual(['TR-31 · Tricou 31', 'TR-34 · Tricou 34']);
  });

  it('modelul fără axe sau fără valori permise spune ce lipsește', async () => {
    show(<NewQuotePage />, { reads: reads({ ...page(), allowed: [value(1, 11, 'S')] }) });
    fireEvent.click(await screen.findByRole('button', { name: t('variant.addByGrid') }));
    type(screen.getByLabelText(t('variant.chooseModel')), '7');
    expect(await screen.findByText(t('variant.noValues', { axes: 'Culoare' }))).toBeInTheDocument();
    changeReads({ [VARIANTS]: { variants: [], slots: [], allowed: [] } });
    type(screen.getByLabelText(t('variant.chooseModel')), '8');
    expect(await screen.findByText(t('variant.noAxes'))).toBeInTheDocument();
  });

  it('fără unitățile de măsură grila nu primește cantități: se vede încărcarea, apoi eroarea cu reîncercare', async () => {
    let answer: () => void = () => undefined;
    const lookups = () =>
      new Promise((_, reject) => {
        answer = () => reject(new Error('Fără rețea'));
      });
    show(<NewDeliveryNotePage />, { at: '/?tx=4', reads: { ...reads(), '/api/core/items/lookups': lookups } });
    fireEvent.click(await screen.findByRole('button', { name: t('variant.addByGrid') }));
    expect(screen.queryByText(t('app.loading'))).toBeNull();
    type(screen.getByLabelText(t('variant.chooseModel')), '7');
    expect(await screen.findByText(t('app.loading'))).toBeInTheDocument();
    // Destul cât s-ar fi citit variantele, dacă grila nu ar aștepta unitățile.
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)));
    expect(screen.queryByRole('group', { name: t('variant.grid') })).toBeNull();
    act(answer);
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.queryByRole('group', { name: t('variant.grid') })).toBeNull();
    changeReads(reads());
    press(t('app.retry'));
    expect(await screen.findByLabelText('S / Alb')).toBeInTheDocument();
    expect(screen.getByText(t('variant.inBaseUom', { uom: 'BUC' }))).toBeInTheDocument();
  });

  it('articolul sau variantele necitite se văd ca eroare, cu reîncercare', async () => {
    const down = () => {
      throw new Error('Fără rețea');
    };
    show(<NewQuotePage />, { reads: { ...reads(), '/api/core/items/{id}': down } });
    fireEvent.click(await screen.findByRole('button', { name: t('variant.addByGrid') }));
    type(screen.getByLabelText(t('variant.chooseModel')), '7');
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    changeReads({ ...reads(), [VARIANTS]: down });
    press(t('app.retry'));
    await waitFor(() => expect(screen.getByText(t('variant.inBaseUom', { uom: 'BUC' }))).toBeInTheDocument());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    changeReads(reads());
    await act(async () => {
      press(t('app.retry'));
      await Promise.resolve();
    });
    expect(await screen.findByLabelText('S / Alb')).toBeInTheDocument();
  });
});
