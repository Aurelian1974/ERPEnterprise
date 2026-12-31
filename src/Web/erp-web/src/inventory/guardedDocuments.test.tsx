import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, held, noQuestion, showScreen, writes } from '../testing/formHarness';
import { expectStockGates, stockPermissions } from '../testing/stockRights';
import { LandedCostsPage } from './LandedCostsPage';
import { LotChangesPage } from './LotChangesPage';
import { RecallsPage } from './RecallsPage';
import { RetailPriceChangesPage } from './RetailPriceChangesPage';
import { StockDocumentsPage } from './StockDocumentsPage';
import { documentTypes } from './documentsApi';
import type { StockRight } from './stockRights';
import { ValuationChangePage } from './ValuationChangePage';

// Documentele din Stocuri nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-4).

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
// Lista Syncfusion nu se poate folosi în jsdom: un buton adaugă varianta.
vi.mock('./LotPickers', async (original) => ({
  ...(await original<object>()),
  VariantPicker: ({ onChange }: { onChange: (v: { id: number; label: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 70, label: 'V70 · Var' })}>
      adaugă varianta
    </button>
  ),
}));

beforeEach(() => notify.mockReset());
afterEach(() => unsavedChanges.clear());

const INV = '/api/inventory';
const type = (element: HTMLElement, value: string) => {
  fireEvent.change(element, { target: { value } });
};
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
/** Un câmp al fișei (lista are și ea filtre cu aceleași nume). */
const write = (label: string, value: string) => type(within(document.querySelector<HTMLElement>('.node-form') as HTMLElement).getByLabelText(label), value);
/** O acțiune la care s-a răspuns „Rămân” s-a încheiat: abia acum lipsa scrierilor dovedește ceva. */
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const calls = () => writes.map((w) => w.call);
const refuse = (problem: object) => () => {
  throw new ApiError(400, problem);
};
const broken = refuse({ detail: 'Citirea a eșuat.' });

const variant = { id: 71, itemId: 61, code: 'V71', name: 'Nisip' };
const lot = (id: number, code: string) => ({
  lotId: id,
  itemVariantId: 50,
  lotCode: code,
  ckuCode: `CKU-${code}`,
  variantCode: 'V50',
  warehouseId: 1,
  warehouseCode: 'MAG',
  qtyOnHand: '5.000000',
  status: 1,
  isTechnical: false,
});
const warehouse = (id: number, code: string) => ({ id, code, name: `Gestiunea ${code}`, isActive: true, kind: 1, valuationBasis: 2 });
const common = {
  [`${INV}/warehouses`]: { warehouses: [warehouse(1, 'MAG'), warehouse(2, 'DEP')] },
  [`${INV}/variants`]: [variant],
  [`${INV}/lots`]: [lot(11, 'L11'), lot(12, 'L12'), lot(13, 'L13')],
  [`${INV}/movement-reasons`]: [{ id: 5, name: 'Plus', direction: 1, isActive: true }],
  [`${INV}/receivers`]: { locations: [], employees: [] },
  [`${INV}/movements`]: [
    {
      id: 88,
      qtyBase: '3.000000',
      reversalOfId: null,
      movementDate: '2026-12-01',
      sourceDocumentType: 'NIR',
      sourceDocumentNumber: '7',
      variantCode: 'V71',
      warehouseCode: 'MAG',
      costAmount: '30.00',
    },
  ],
};

interface Case {
  readonly name: string;
  readonly page: ReactElement;
  /** Titlul listei și prefixul documentului în ea. */
  readonly list: string;
  readonly prefix: string;
  readonly path: string;
  readonly document: object;
  readonly newButton: string;
  /** O modificare care trece și de `disabled`-ul butoanelor, cu câmpul în care rămâne. */
  readonly text: string;
  /** Fiecare câmp din gardă, modificat singur. */
  readonly edits: Readonly<Record<string, () => Promise<void> | void>>;
  /** Completează un document nou cât să se poată salva. */
  readonly fill: () => Promise<void> | void;
  readonly validate?: string;
  readonly cancels?: boolean;
  readonly byAddress?: boolean;
}

const addVariant = async (label: RegExp) => {
  write(t('inv.doc.searchVariant'), 'nis');
  press(t('inv.doc.find'));
  fireEvent.click(await screen.findByRole('button', { name: label }));
};
const removeLast = (row: string) => {
  const buttons = within(screen.getByText(row).closest('tr') as HTMLElement).getAllByRole('button');
  fireEvent.click(buttons.at(-1) as HTMLElement);
};

const cases: readonly Case[] = [
  {
    name: 'costurile adăugate',
    page: <LandedCostsPage />,
    list: t('menu.landedCosts'),
    prefix: 'CA',
    path: 'landed-costs',
    document: {
      sourceKind: 1,
      allocationBasis: 5,
      accountingDate: '2026-12-10',
      amount: '100.00',
      notes: null,
      lines: [
        {
          movementId: 80,
          sourceDocumentType: 'NIR',
          sourceDocumentNumber: '1',
          variantCode: 'V50',
          warehouseCode: 'MAG',
          manualAmount: '100.00',
          allocatedAmount: '100.00',
        },
      ],
    },
    newButton: t('inv.landed.new'),
    text: t('inv.handover.notes'),
    edits: {
      tipul: () => write(t('inv.landed.kind'), '2'),
      repartizarea: () => write(t('inv.landed.basis'), '2'),
      data: () => write(t('inv.landed.accountingDate'), '2026-12-11'),
      suma: () => write(t('inv.landed.amount'), '120'),
      'suma manuală a unei recepții': () => write(t('inv.landed.manual'), '90'),
      'recepția scoasă': () => removeLast('NIR 1 · V50 · MAG'),
      'recepția adăugată': async () => {
        await addVariant(/^V71/);
        noQuestion();
        expect(unsavedChanges.any()).toBe(false);
        const receipt = await screen.findByRole('button', { name: /NIR 7/ });
        await waitFor(() => expect(receipt).toBeEnabled());
        fireEvent.click(receipt);
      },
    },
    fill: () => write(t('inv.landed.amount'), '50'),
    cancels: true,
  },
  {
    name: 'schimbările de lot',
    page: <LotChangesPage />,
    list: t('menu.lotChanges'),
    prefix: 'SL',
    path: 'lot-changes',
    document: {
      warehouseId: 1,
      warehouseCode: 'MAG',
      depotId: null,
      notes: null,
      lines: [{ lineId: 1, itemVariantId: 50, variantCode: 'V50', fromLotId: 11, toLotId: null, newLotCode: 'NOU', newExpiryDate: null, qtyBase: '2.000000' }],
    },
    newButton: t('inv.sl.new'),
    text: t('inv.sl.notes'),
    edits: {
      gestiunea: () => write(t('inv.col.warehouse'), '2'),
      data: () => write(t('inv.doc.date'), '2026-12-11'),
      'lotul sursă': async () => {
        await screen.findAllByText(/L12/);
        write(`V50 · ${t('inv.sl.from')}`, '12');
      },
      'lotul destinație': async () => {
        await screen.findAllByText(/L12/);
        write(t('inv.sl.to'), '12');
      },
      'codul lotului nou': () => write(t('inv.sl.newLotCode'), 'ALT'),
      'termenul lotului nou': () => write(t('inv.lot.expiry'), '2027-01-01'),
      cantitatea: () => write(t('inv.serial.pieces'), '3'),
      'linia scoasă': () => press(t('inv.sl.removeLine')),
      'linia adăugată': () => press('adaugă varianta'),
    },
    fill: async () => {
      write(t('inv.col.warehouse'), '1');
      press('adaugă varianta');
      await screen.findAllByRole('option', { name: /^L11/ });
      write(`V70 · Var · ${t('inv.sl.from')}`, '11');
      write(t('inv.sl.newLotCode'), 'NOU');
      write(t('inv.serial.pieces'), '1');
    },
    cancels: true,
  },
  {
    name: 'retragerile',
    page: <RecallsPage />,
    list: t('menu.recalls'),
    prefix: 'RL',
    path: 'recalls',
    document: {
      reason: 'Defect',
      sourceKind: 1,
      supplierPartnerId: null,
      supplierLotCode: null,
      lots: [{ lotId: 11, ckuCode: 'CKU-L11', status: 1, qtyOnHand: '5' }],
      customers: [],
    },
    newButton: t('inv.recall.new'),
    text: t('inv.lot.reason'),
    edits: {
      data: () => write(t('inv.doc.date'), '2026-12-11'),
      sursa: () => write(t('inv.recall.source'), '2'),
      'lotul furnizorului': () => write(t('inv.lot.supplierLot'), 'F-1'),
      'lotul scos': () => press('CKU-L11'),
      'lotul adăugat': async () => {
        write(t('inv.lot.search'), 'L1');
        const found = await screen.findByRole('button', { name: '+ CKU-L12' });
        expect(unsavedChanges.any()).toBe(false);
        fireEvent.click(found);
      },
    },
    fill: () => write(t('inv.lot.reason'), 'Nou'),
    validate: t('inv.recall.validate'),
    byAddress: true,
  },
  {
    name: 'modificările de preț',
    page: <RetailPriceChangesPage />,
    list: t('menu.retailPriceChanges'),
    prefix: 'MP',
    path: 'retail-price-changes',
    document: {
      warehouseId: 1,
      warehouseCode: 'MAG',
      lines: [{ itemVariantId: 50, variantCode: 'V50', variantName: 'Ciment', newPrice: '10.00', oldPrice: '9.00', qty: '1' }],
    },
    newButton: t('inv.mp.new'),
    text: t('inv.mp.newPrice'),
    edits: {
      gestiunea: () => write(t('inv.col.warehouse'), '2'),
      data: () => write(t('inv.doc.date'), '2026-12-11'),
      'varianta adăugată': () => addVariant(/^\+ V71/),
    },
    fill: () => write(t('inv.doc.date'), '2026-12-11'),
    cancels: true,
  },
  {
    name: 'schimbările de metodă',
    page: <ValuationChangePage />,
    list: t('menu.valuationChange'),
    prefix: 'SM',
    path: 'valuation-changes',
    document: {
      newMethod: 2,
      effectiveDate: '2027-01-01',
      reason: 'Politica',
      createdAt: '2026-12-10T08:00:00',
      items: [{ itemId: 60, itemCode: 'M60', itemName: 'Ciment', oldMethod: 1 }],
      preview: [],
    },
    newButton: t('inv.sm.new'),
    text: t('inv.sm.reason'),
    edits: {
      metoda: () => write(t('inv.sm.newMethod'), '1'),
      luna: () => write(t('inv.sm.from'), '2027-02'),
      'articolul scos': () => removeLast('M60 · Ciment'),
      'articolul adăugat': () => addVariant(/^\+ Nisip/),
    },
    fill: () => write(t('inv.sm.reason'), 'Motiv nou'),
    cancels: true,
  },
  {
    name: 'documentele de stoc',
    page: <StockDocumentsPage types={['NI']} title="menu.loadUnload" />,
    list: t('menu.loadUnload'),
    prefix: 'NI',
    path: 'documents',
    document: {
      documentType: 'NI',
      fromWarehouseId: null,
      toWarehouseId: 1,
      reasonId: null,
      approvalStatus: 1,
      isReversal: false,
      notes: null,
      totalCost: null,
      lines: [
        { id: 1, itemVariantId: 50, variantCode: 'V50', itemName: 'Ciment', qty: '1', unitCost: '5', lotCode: 'A', expiryDate: null, confirmNewExpiry: false },
      ],
    },
    newButton: t('inv.doc.new', { type: t('inv.doc.NI') }),
    text: t('inv.handover.notes'),
    edits: {
      data: () => write(t('inv.doc.date'), '11.12.2026'),
      gestiunea: async () => {
        await screen.findByRole('option', { name: /DEP/ });
        write(t('inv.col.warehouse'), '2');
      },
      motivul: async () => {
        await screen.findByRole('option', { name: 'Plus' });
        write(t('inv.doc.reason'), '5');
      },
      cantitatea: () => write(t('inv.doc.qty'), '2'),
      'linia scoasă': () => press(t('inv.depots.remove')),
      'linia adăugată': () => press('adaugă varianta'),
    },
    fill: () => write(t('inv.handover.notes'), 'Ceva'),
    cancels: true,
    byAddress: true,
  },
];

const documentOf = (c: Case, more: object = {}) => ({
  id: 1,
  number: null,
  status: 1,
  documentDate: '2026-12-10',
  itemCount: 1,
  lineCount: 1,
  lotCount: 1,
  customerCount: 0,
  effectiveDate: '2027-01-01',
  newMethod: 2,
  diffAmount: null,
  ...c.document,
  rowVersion: 'A',
  ...more,
});
const permissions = [...stockPermissions, 'Inv.LoadUnload.Approve', 'Inv.Document.Reverse'];
const show = (c: Case, reads: object = {}, answers: Readonly<Record<string, unknown>> = {}, rights: readonly string[] = permissions) => {
  const list = `${INV}/${c.path}`;
  const byId = (init: { params: { path: { id: number } } }) => documentOf(c, { id: init.params.path.id, number: `D${init.params.path.id}` });
  return showScreen(c.page, {
    reads: { ...common, [list]: [documentOf(c, { number: 'D1' }), documentOf(c, { id: 2, number: 'D2' })], [`${list}/{id}`]: byId, ...reads },
    permissions: rights,
    writes: answers,
  });
};
const detailOf = (c: Case) => `${INV}/${c.path}/{id}`;
const row = async (c: Case, number: string) => within(await screen.findByRole('region', { name: c.list })).findByText(`${c.prefix} ${number}`);
const opened = (c: Case, number: string) => screen.findByRole('heading', { level: 2, name: new RegExp(`^${c.prefix} ${number} `) });
const open = async (c: Case, reads: object = {}, answers: Readonly<Record<string, unknown>> = {}, rights: readonly string[] = permissions) => {
  const view = show(c, reads, answers, rights);
  fireEvent.click(await row(c, 'D1'));
  await opened(c, 'D1');
  await expectClean();
  return view;
};
/** Răspunsul unei scrieri pe documentul 1, urmat de versiunea B la recitire. */
const saves =
  (c: Case, more: object = {}) =>
  () => {
    changeReads({ [detailOf(c)]: documentOf(c, { number: 'D1', rowVersion: 'B', ...more }) });
    return { id: 1, rowVersion: 'B' };
  };

describe.each(cases)('$name', (c) => {
  const detail = detailOf(c);
  const text = () => screen.getByLabelText(c.text);

  it.each(Object.entries(c.edits))('%s intră în gardă', async (_field, edit) => {
    await open(c);
    await edit();
    await expectDirty();
  });

  it('se încheie numai cu salvarea reușită; după ea și cu recitirea picată, ce se scrie e din nou păzit', async () => {
    const stored = () => {
      changeReads({ [detail]: broken });
      return { id: 1, rowVersion: 'B' };
    };
    await open(c, {}, { [detail]: stored });
    type(text(), '77');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${detail}`, body: { rowVersion: 'A' } });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('common.saved')));
    noQuestion();
    expect(text()).toHaveValue('77');
    type(text(), '78');
    await expectDirty();
  });

  it('salvarea aduce versiunea nouă în fișă', async () => {
    await open(c, {}, { [detail]: saves(c) });
    type(text(), '77');
    press(t('common.save'));
    await expectClean();
    await waitFor(() => expect(text()).not.toHaveValue('77'));
    type(text(), '78');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'B' });
  });

  it('alt rând și documentul nou întreabă; al doilea clic pe rândul deschis nu face nimic', async () => {
    await open(c);
    type(text(), '77');
    await expectDirty();
    fireEvent.click(await row(c, 'D1'));
    noQuestion();
    fireEvent.click(await row(c, 'D2'));
    await answerLeave(false);
    expect(text()).toHaveValue('77');
    press(c.newButton);
    await answerLeave(false);
    expect(text()).toHaveValue('77');
    fireEvent.click(await row(c, 'D2'));
    await answerLeave(true);
    await opened(c, 'D2');
    await expectClean();
    expect(text()).not.toHaveValue('77');
  });

  it('documentul nou se deschide după salvare fără întrebare', async () => {
    show(c);
    await row(c, 'D1');
    await waitFor(() => expect(screen.getByRole('button', { name: c.newButton })).toBeEnabled());
    press(c.newButton);
    await screen.findByRole('button', { name: t('common.save') });
    await screen.findAllByRole('option');
    await expectClean();
    await c.fill();
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.call).toBe(`POST ${INV}/${c.path}`);
    await opened(c, 'D900');
    noQuestion();
  });

  it('un document validat nu are gardă', async () => {
    await open(c, { [detail]: documentOf(c, { number: 'D1', status: 2 }) });
    type(text(), '77');
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
  });

  it('prima citire eșuată a listei se vede', async () => {
    show(c, { [`${INV}/${c.path}`]: broken });
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
  });

  if (c.cancels === true) {
    it('anularea ciornei întreabă; „Rămân” nu trimite nimic, „Renunț” anulează', async () => {
      await open(c, {}, { [`${detail}/cancel`]: saves(c, { status: 4 }) });
      type(text(), '77');
      await expectDirty();
      press(t('inv.doc.cancel'));
      await answerLeave(false);
      await settled();
      expect(writes).toEqual([]);
      expect(text()).toHaveValue('77');
      press(t('inv.doc.cancel'));
      await answerLeave(true);
      await waitFor(() => expect(calls()).toEqual([`POST ${detail}/cancel`]));
      expect(writes[0]?.body).toMatchObject({ rowVersion: 'A' });
      await waitFor(() => expect(screen.queryByRole('button', { name: t('inv.doc.cancel') })).toBeNull());
      await expectClean();
      expect(notify).toHaveBeenLastCalledWith(t('common.saved'));
    });
  }

  if (c.prefix !== 'NI') {
    it('validarea salvează schița fără întrebare; refuzată, arată erorile pe câmp și schița rămâne nesalvată', async () => {
      let refused = true;
      const validated = () => (refused ? refuse({ detail: 'Date greșite.', errors: { Qty: ['Cantitatea e obligatorie.'] } })() : saves(c, { status: 2 })());
      await open(c, {}, { [detail]: { id: 1, rowVersion: 'A2' }, [`${detail}/validate`]: validated });
      type(text(), '77');
      await expectDirty();
      const validate = c.validate ?? t('inv.doc.validate');
      press(validate);
      await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Cantitatea e obligatorie.', 'error'));
      noQuestion();
      await settled();
      expect(calls()).toEqual([`PUT ${detail}`, `POST ${detail}/validate`]);
      expect(writes[1]?.body).toMatchObject({ rowVersion: 'A2' });
      expect(unsavedChanges.any()).toBe(true);
      expect(text()).toHaveValue('77');
      refused = false;
      press(validate);
      await expectClean();
      await waitFor(() => expect(screen.queryByRole('button', { name: validate })).toBeNull());
      expect(notify).toHaveBeenLastCalledWith(t('common.saved'));
    });
  }

  if (c.byAddress === true) {
    it('deschide documentul în adresă', async () => {
      const { router } = await open(c);
      expect(router.state.location.search).toBe('?id=1');
    });
  }
});

const caseOf = (prefix: string) => cases.find((c) => c.prefix === prefix) as Case;

describe('filtrul listei', () => {
  it.each([
    ['CA', () => press(t('inv.status.validated'))],
    ['NI', () => press(t('inv.status.validated'))],
    ['MP', () => type(within(screen.getByRole('region', { name: t('menu.retailPriceChanges') })).getByLabelText(t('inv.col.warehouse')), '2')],
  ] as const)('%s: nu închide fișa, deci nu întreabă, nici cu citirea picată', async (prefix, filter) => {
    const c = caseOf(prefix);
    await open(c);
    const field = screen.getByLabelText(c.text);
    type(field, '77');
    await expectDirty();
    changeReads({ [`${INV}/${c.path}`]: broken });
    filter();
    noQuestion();
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
    expect(field).toBeInTheDocument();
    expect(field).toHaveValue('77');
    expect(unsavedChanges.any()).toBe(true);
  });
});

describe('listele de alegere necitite', () => {
  it('modificarea de preț: fără gestiuni „nou” e dezactivat, iar eroarea se vede', async () => {
    show(caseOf('MP'), { [`${INV}/warehouses`]: broken });
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: t('inv.mp.new') })).toBeDisabled();
  });

  it.each([
    ['SL', 'warehouses'],
    ['SL', 'lots'],
    ['RL', 'lots'],
    ['NI', 'warehouses'],
    ['NI', 'movement-reasons'],
  ] as const)('%s: eroarea citirii „%s” se vede în ciornă', async (prefix, path) => {
    await open(caseOf(prefix), { [`${INV}/${path}`]: broken });
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
  });

  it('bonul de consum: eroarea primitorilor se vede; la o încărcare nu se citesc', async () => {
    showScreen(<StockDocumentsPage types={['BC']} title="menu.consumption" />, {
      permissions,
      reads: { ...common, [`${INV}/receivers`]: broken },
      at: '/?nou=BC',
    });
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
  });

  it('costul adăugat: eroarea citirii recepțiilor variantei se vede', async () => {
    const c = caseOf('CA');
    await open(c);
    changeReads({ [`${INV}/movements`]: broken });
    await addVariant(/^V71/);
    expect(await screen.findByText('Citirea a eșuat.')).toBeInTheDocument();
  });
});

it.each(['CA', 'MP', 'SM'])('%s: căutarea articolului eșuată se anunță cu textul serverului', async (prefix) => {
  await open(caseOf(prefix), { [`${INV}/variants`]: refuse({ detail: 'Date greșite.', errors: { Search: ['Căutarea e prea lungă.'] } }) });
  press(t('inv.doc.find'));
  await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Căutarea e prea lungă.', 'error'));
});

it('costul adăugat cu suma greșită nu pleacă și spune de ce', async () => {
  await open(caseOf('CA'));
  write(t('inv.landed.amount'), 'abc');
  press(t('common.save'));
  await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.landed.amountInvalid'), 'error'));
  expect(writes).toEqual([]);
  await expectDirty();
});

it('costul adăugat repartizat manual: suma necitibilă nu pleacă drept gol; câmpul golit pleacă', async () => {
  await open(caseOf('CA'));
  write(t('inv.landed.basis'), '5');
  const manual = screen.getByLabelText(t('inv.landed.manual'));
  write(t('inv.landed.manual'), 'abc');
  expect(manual).toHaveAttribute('aria-invalid', 'true');
  press(t('common.save'));
  await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.landed.manualInvalid'), 'error'));
  expect(writes).toEqual([]);
  write(t('inv.landed.manual'), '');
  expect(manual).toHaveAttribute('aria-invalid', 'false');
  press(t('common.save'));
  await waitFor(() => expect(writes).toHaveLength(1));
  expect(writes[0]?.body).toMatchObject({ allocationBasis: 5, lines: [{ manualAmount: null }] });
});

describe('alegerile care țin de altă înregistrare', () => {
  it('schimbarea de lot: altă gestiune golește loturile alese și oprește salvarea', async () => {
    const c = caseOf('SL');
    await open(c);
    await screen.findAllByRole('option', { name: /^L12/ });
    const from = () => screen.getByLabelText(`V50 · ${t('inv.sl.from')}`);
    expect(from()).toHaveValue('11');
    write(t('inv.col.warehouse'), '2');
    expect(from()).toHaveValue('');
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
    write(t('inv.col.warehouse'), '1');
    expect(from()).toHaveValue('');
  });

  it('costul adăugat: recepțiile variantei dinainte nu se pot adăuga cât se citesc ale celei alese', async () => {
    const c = caseOf('CA');
    const { gate, open: release } = held();
    await open(c);
    changeReads({ [`${INV}/movements`]: () => gate.then(() => common[`${INV}/movements`]) });
    await addVariant(/^V71/);
    const receipt = () => screen.getByRole('button', { name: /NIR 7/ });
    expect(receipt()).toBeDisabled();
    await release();
    expect(receipt()).toBeEnabled();
  });
});

describe('documentele de stoc', () => {
  const c = caseOf('NI');
  const detail = detailOf(c);

  it('validarea folosește documentul salvat: cu modificări e dezactivată', async () => {
    await open(c, {}, { [`${detail}/validate`]: saves(c, { status: 2 }) });
    const validate = screen.getByRole('button', { name: t('inv.doc.validate') });
    write(t('inv.handover.notes'), 'Ceva');
    expect(validate).toBeDisabled();
    write(t('inv.handover.notes'), '');
    expect(validate).toBeEnabled();
    fireEvent.click(validate);
    noQuestion();
    await waitFor(() => expect(calls()).toEqual([`POST ${detail}/validate`]));
    expect(await screen.findByRole('button', { name: t('inv.doc.reverse') })).toBeInTheDocument();
  });

  it.each([
    ['aprobarea', 'inv.doc.approve', { approve: true, note: null }],
    ['respingerea', 'inv.doc.reject', { approve: false, note: 'Nu' }],
  ] as const)('%s întreabă de modificările nesalvate', async (_name, button, body) => {
    await open(c, {}, { [`${detail}/approve`]: saves(c, { approvalStatus: 2 }) });
    write(t('inv.doc.rejectNote'), 'Nu');
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
    write(t('inv.handover.notes'), 'Ceva');
    await expectDirty();
    press(t(button));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    press(t(button));
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]).toMatchObject({ call: `POST ${detail}/approve`, body });
    await expectClean();
  });

  it('stornarea unui document validat nu întreabă', async () => {
    await open(c, { [detail]: documentOf(c, { number: 'D1', status: 2 }) }, { [`${detail}/reverse`]: saves(c, { status: 3 }) });
    press(t('inv.doc.reverse'));
    noQuestion();
    await waitFor(() => expect(calls()).toEqual([`POST ${detail}/reverse`]));
  });
});

describe('retragerea deschisă', () => {
  const c = caseOf('RL');
  const customer = {
    id: 31,
    partnerName: 'Client',
    sourceDocumentType: 'AV',
    sourceDocumentNumber: '3',
    movementDate: '2026-12-01',
    qtyBase: '1',
    outcome: null,
  };
  const reads = { [detailOf(c)]: documentOf(c, { number: 'D1', status: 2, customers: [customer] }) };

  it('rezultatul unui client se salvează pe loc, iar închiderea pleacă fără întrebare', async () => {
    await open(c, reads, { [`${INV}/recall-customers/{id}/outcome`]: {}, [`${detailOf(c)}/close`]: { id: 1, rowVersion: 'B' } });
    write(t('inv.recall.outcome'), '1');
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('common.saved')));
    await settled();
    press(t('inv.recall.close'));
    noQuestion();
    await waitFor(() => expect(calls()).toEqual([`PUT ${INV}/recall-customers/{id}/outcome`, `POST ${detailOf(c)}/close`]));
    await opened(c, 'D1');
  });
});

describe('drepturile pe documente', () => {
  const rights = {
    CA: ['LandedCost.Edit', 'LandedCost.Validate'],
    SL: ['LotChange.Edit', 'LotChange.Validate'],
    RL: ['Recall.Edit', 'Recall.Validate'],
    MP: ['RetailPrice.Edit', 'RetailPrice.Validate'],
    SM: ['ValuationMethod.Change', 'ValuationMethod.Change'],
    NI: ['LoadUnload.Edit', 'LoadUnload.Validate'],
  } as const satisfies Readonly<Record<string, readonly [StockRight, StockRight]>>;
  const pairs = Object.entries(rights);

  it.each(pairs)('%s: editarea și validarea apar fiecare cu dreptul ei', async (prefix, [edit, validate]) => {
    const c = caseOf(prefix);
    await expectStockGates(() => open(c), {
      [c.newButton]: edit,
      [c.text]: edit,
      [t('common.save')]: edit,
      ...(c.cancels === true && { [t('inv.doc.cancel')]: edit }),
      [c.validate ?? t('inv.doc.validate')]: validate,
    });
  });

  it.each(pairs.filter(([, [edit, validate]]) => edit !== validate))('%s: fără dreptul de editare se validează documentul salvat', async (prefix, [edit]) => {
    const c = caseOf(prefix);
    const detail = detailOf(c);
    await open(
      c,
      {},
      { [`${detail}/validate`]: saves(c, { status: 2 }) },
      permissions.filter((p) => p !== `Inv.${edit}`),
    );
    press(c.validate ?? t('inv.doc.validate'));
    noQuestion();
    await waitFor(() => expect(calls()).toEqual([`POST ${detail}/validate`]));
    expect(writes[0]?.body).toMatchObject({ rowVersion: 'A' });
  });

  it('aprobarea nu cere dreptul de editare: documentul e numai de citit, iar „Aprobă” pleacă pe versiunea salvată', async () => {
    const c = caseOf('NI');
    const detail = detailOf(c);
    await open(
      c,
      {},
      { [`${detail}/approve`]: saves(c, { approvalStatus: 2 }) },
      permissions.filter((p) => p !== 'Inv.LoadUnload.Edit'),
    );
    expect(screen.getByRole('button', { name: t('inv.doc.reject') })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
    press(t('inv.doc.approve'));
    noQuestion();
    await waitFor(() => expect(calls()).toEqual([`POST ${detail}/approve`]));
    expect(writes[0]?.body).toMatchObject({ approve: true, rowVersion: 'A' });
  });

  it('retragerea deschisă: rezultatul clienților și închiderea au drepturi diferite', async () => {
    const c = caseOf('RL');
    const customers = [{ id: 31, partnerName: 'Client', sourceDocumentType: 'AV', sourceDocumentNumber: '3', movementDate: '2026-12-01', qtyBase: '1' }];
    await expectStockGates(() => open(c, { [detailOf(c)]: documentOf(c, { number: 'D1', status: 2, customers }) }), {
      [t('inv.recall.outcome')]: 'Recall.Edit',
      [t('inv.recall.close')]: 'Recall.Close',
    });
  });

  it('documentul nou din Documente cere dreptul de editare al tipului lui', async () => {
    const types = { NP: 'Transfer', NI: 'LoadUnload', ND: 'LoadUnload', BC: 'Consumption', PF: 'ProductionNote', CI: 'Custody', CE: 'Custody' } as const;
    const label = (type: string) => t('inv.doc.new', { type: t(documentTypes[type]?.label ?? 'inv.doc.NI') });
    await expectStockGates(
      async () => {
        showScreen(<StockDocumentsPage types={[...Object.keys(types), 'RC']} title="menu.stockDocuments" />, {
          permissions,
          reads: { ...common, [`${INV}/documents`]: [] },
        });
        await screen.findByRole('region', { name: t('menu.stockDocuments') });
      },
      Object.fromEntries(Object.entries(types).map(([type, group]) => [label(type), `${group}.Edit` as const])),
    );
    expect(screen.queryByRole('button', { name: label('RC') })).toBeNull();
  });

  it('nota de predare: destinația se alege din toate gestiunile firmei, cea care predă numai din cele permise (R247)', async () => {
    const destinations = vi.fn(() => [
      { id: 1, code: 'MAG', name: 'Gestiunea MAG' },
      { id: 9, code: 'ALT', name: 'Gestiunea ALT' },
    ]);
    const saved = documentOf(caseOf('NI'), {
      documentType: 'NP',
      number: 'D1',
      fromWarehouseId: 1,
      fromWarehouseCode: 'MAG',
      toWarehouseId: 9,
      toWarehouseCode: 'ALT',
    });
    const show = (granted: readonly string[], at: string) =>
      showScreen(<StockDocumentsPage types={['NP']} title="menu.transferNotes" />, {
        permissions: granted,
        reads: {
          ...common,
          [`${INV}/documents`]: [saved],
          [`${INV}/documents/{id}`]: saved,
          [`${INV}/transfer-destinations`]: destinations,
        },
        writes: { [`${INV}/documents`]: { id: 1, rowVersion: 'B' } },
        at,
      });
    const options = (label: string) =>
      within(screen.getByLabelText(label))
        .getAllByRole('option')
        .map((o) => o.textContent);

    show(permissions, '/?nou=NP');
    await screen.findByRole('option', { name: 'ALT · Gestiunea ALT' });
    await screen.findByRole('option', { name: 'DEP · Gestiunea DEP' });
    expect(options(t('inv.doc.toWarehouse'))).toEqual([t('common.none'), 'MAG · Gestiunea MAG', 'ALT · Gestiunea ALT']);
    expect(options(t('inv.doc.fromWarehouse'))).toEqual([t('common.none'), 'MAG · Gestiunea MAG', 'DEP · Gestiunea DEP']);
    type(screen.getByLabelText(t('inv.doc.fromWarehouse')), '1');
    type(screen.getByLabelText(t('inv.doc.toWarehouse')), '9');
    press(t('common.save'));
    await waitFor(() => expect(writes).toMatchObject([{ call: `POST ${INV}/documents`, body: { documentType: 'NP', fromWarehouseId: 1, toWarehouseId: 9 } }]));
    await screen.findByRole('heading', { level: 2, name: /^NP D1 / });
    cleanup();

    // Fara dreptul de editare fisa e numai de citit: arata destinatia salvata, fara sa ceara lista (serverul ar refuza-o).
    destinations.mockClear();
    show(
      permissions.filter((p) => p !== 'Inv.Transfer.Edit'),
      '/?id=1',
    );
    expect(await screen.findByLabelText(t('inv.doc.toWarehouse'))).toHaveDisplayValue('ALT');
    expect(destinations).not.toHaveBeenCalled();
  });

  it('lista destinațiilor necitită se vede ca eroare, cu reîncercare (R247)', async () => {
    showScreen(<StockDocumentsPage types={['NP']} title="menu.transferNotes" />, {
      permissions,
      reads: {
        ...common,
        [`${INV}/documents`]: [],
        [`${INV}/transfer-destinations`]: () => {
          throw new Error('Destinațiile nu s-au citit.');
        },
      },
      at: '/?nou=NP',
    });
    expect(await screen.findByText(/Destinațiile nu s-au citit\./)).toBeInTheDocument();
    changeReads({ [`${INV}/transfer-destinations`]: [{ id: 9, code: 'ALT', name: 'Gestiunea ALT' }] });
    press(t('app.retry'));
    await screen.findByRole('option', { name: 'ALT · Gestiunea ALT' });
    expect(screen.queryByText(/Destinațiile nu s-au citit\./)).toBeNull();
  });

  it('documentul nou din adresă nu se deschide fără dreptul de editare', async () => {
    showScreen(<StockDocumentsPage types={['NI']} title="menu.loadUnload" />, { reads: { ...common, [`${INV}/documents`]: [] }, at: '/?nou=NI' });
    expect(await screen.findByText(t('inv.doc.select'))).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });
});

describe('alegerile salvate care nu mai sunt în listă', () => {
  const c = caseOf('NI');
  const chosen = {
    documentType: 'BC',
    fromWarehouseId: 7,
    fromWarehouseCode: 'VECHE',
    lines: [
      {
        id: 1,
        itemVariantId: 50,
        variantCode: 'V50',
        itemName: 'Scaun',
        qty: '1',
        unitCost: null,
        lotCode: null,
        expiryDate: null,
        confirmNewExpiry: false,
        isInventoryObject: true,
        locationId: 9,
        locationName: 'B9 · Birou desființat',
      },
    ],
  };
  const show = async (status: number, rights: readonly string[]) => {
    const document = documentOf(c, { ...chosen, number: 'D1', status });
    showScreen(<StockDocumentsPage types={['BC']} title="menu.consumption" />, {
      permissions: rights,
      reads: { ...common, [`${INV}/documents`]: [document], [`${INV}/documents/{id}`]: document, [`${INV}/receivers`]: readReceivers },
      writes: { [`${INV}/documents`]: { id: 1, rowVersion: 'B' } },
      at: '/?id=1',
    });
    await screen.findByRole('heading', { level: 2, name: /^BC D1 / });
  };
  const readReceivers = vi.fn(() => ({ locations: [{ id: 3, code: 'B3', name: 'Birou' }], employees: [] }));
  beforeEach(() => {
    readReceivers.mockClear();
  });

  it('ciorna le arată și le păstrează la salvare', async () => {
    await show(1, permissions);
    const place = await screen.findByLabelText(t('inv.doc.receiverLocation'));
    await within(place).findByRole('option', { name: 'B3 · Birou' });
    expect(place).toHaveDisplayValue('B9 · Birou desființat');
    expect(within(document.querySelector<HTMLElement>('.node-form') as HTMLElement).getByLabelText(t('inv.col.warehouse'))).toHaveDisplayValue('VECHE');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ fromWarehouseId: 7, lines: [{ locationId: 9 }] });
  });

  it.each([
    ['validat', 2, permissions],
    ['în ciornă, fără dreptul de editare', 1, permissions.filter((p) => p !== 'Inv.Consumption.Edit')],
  ] as const)('documentul %s arată locația ca text, fără să ceară lista', async (_name, status, rights) => {
    await show(status, rights);
    expect(screen.getByRole('cell', { name: 'B9 · Birou desființat' })).toBeInTheDocument();
    expect(screen.queryByLabelText(t('inv.doc.receiverLocation'))).toBeNull();
    expect(readReceivers).not.toHaveBeenCalled();
  });

  it.each(['SL', 'MP'])('%s: gestiunea dezactivată rămâne aleasă în ciornă și pe fișa numai de citit', async (prefix) => {
    const saved = caseOf(prefix);
    const right = prefix === 'SL' ? 'Inv.LotChange.Edit' : 'Inv.RetailPrice.Edit';
    for (const granted of [permissions, permissions.filter((p) => p !== right)]) {
      await open(saved, { [detailOf(saved)]: documentOf(saved, { number: 'D1', warehouseId: 7, warehouseCode: 'VECHE' }) }, {}, granted);
      const warehouse = within(document.querySelector<HTMLElement>('.node-form') as HTMLElement).getByLabelText(t('inv.col.warehouse'));
      await within(warehouse).findByRole('option', { name: /MAG/ });
      expect(warehouse).toHaveDisplayValue('VECHE');
      cleanup();
    }
  });

  it('motivul dezactivat se vede pe documentul validat', async () => {
    await open(c, { [detailOf(c)]: documentOf(c, { number: 'D1', status: 2, reasonId: 8, reasonName: 'Motiv vechi' }) });
    expect(within(document.querySelector<HTMLElement>('.node-form') as HTMLElement).getByLabelText(t('inv.doc.reason'))).toHaveDisplayValue('Motiv vechi');
  });
});
