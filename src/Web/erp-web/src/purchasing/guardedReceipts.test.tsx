import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { Control } from 'react-hook-form';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  held,
  noQuestion,
  notifierMock,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { DeliveryNotePage } from './DeliveryNotePage';
import { NewManualNotePage, NewManualReceiptPage } from './ManualDocPages';
import { ReceiptPage } from './ReceiptPage';
import { PurchaseReceiptsPage } from './ReceiptsPage';
import { ReturnPage, ReturnsPage } from './ReturnPage';

// Recepțiile: avizul nou, fișa NIR-ului, returul, avizul și documentele manuale nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
// Căutarea partenerului și a articolului (Syncfusion) nu se poate completa în jsdom: id-ul se scrie direct.
vi.mock('../inventory/LotPickers', async (original) => ({
  ...(await original<object>()),
  PartnerPicker: ({ value, onChange }: { value: { id: number } | undefined; onChange: (p: { id: number; name: string }) => void }) => (
    <input aria-label="partener" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), name: 'Furnizor' })} />
  ),
  VariantPicker: ({ value, onChange }: { value: { id: number } | undefined; onChange: (p: { id: number; label: string }) => void }) => (
    <input aria-label="articol" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), label: 'Produs' })} />
  ),
}));
// Alegerea DVI-ului (listă Syncfusion): id-ul scris direct.
vi.mock('./CostPickers', async (original) => {
  const { SearchSelectField } = (await import('../testing/formHarness')).searchSelectMock;
  return {
    ...(await original<object>()),
    DeclarationField: (props: { control: Control<{ declarationId: number | null }>; name: 'declarationId' }) => <SearchSelectField label="dvi" {...props} />,
    CostInvoiceField: () => null,
  };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const source = { sourceDocumentType: 'Purchasing.PurchaseOrder', isPrimary: true, isRequired: true, measure: 1 };
const qty = { total: '10.000000', consumed: '0.000000', inDraft: '0.000000', available: '10.000000', maxTakeable: '10.000000', overTolerancePct: '0.00' };

const open = async () => {
  const permissions = ['Purch.DeliveryNote.Manage', 'Purch.Receipt.Edit'];
  const view = showScreen(<PurchaseReceiptsPage />, {
    permissions,
    reads: {
      '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] },
      '/api/purchasing/orders': { total: 0, rows: [] },
      '/api/purchasing/receipts/today': { working: [], workingTotal: 0, countingTotal: 0, validatedCount: 0, validatedTotals: [], recent: [] },
      '/api/inventory/warehouses': { warehouses: [{ id: 3, code: 'DEP', name: 'Depozit', isActive: true }] },
      '/api/core/document-generation/transactions': [{ id: 4, code: 'AVF', name: 'Aviz din comandă', isDefault: true, mode: 2 }],
      '/api/core/document-generation/transactions/{id}': { id: 4, code: 'AVF', sources: [source] },
      '/api/core/document-generation/sources': [{ documentId: 7, number: 'CMD-7', documentDate: '2026-12-01', status: 3, partnerId: null }],
    },
    writes: { '/api/core/document-generation/lines': [{ documentId: 7, lineId: 70, label: 'Produs', unit: 'BUC', ...qty }] },
  });
  fireEvent.click((await screen.findAllByRole('button', { name: t('purch.receipt.today.newNote') }))[0] as HTMLElement);
  await screen.findByRole('radio');
  await expectClean();
  return view;
};
const docNo = () => screen.getByLabelText(t('purch.receipt.wizard.docNo'));

describe('avizul nou', () => {
  it('numărul scris întreabă la plecare; „Închide” nu întreabă', async () => {
    const { router } = await open();
    type(docNo(), 'AV-1');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(docNo()).toHaveValue('AV-1');
    press(t('wizard.close'));
    await expectClean();
    noQuestion();
  });

  it('„NIR nou” peste avizul început întreabă și pornește de la capăt', async () => {
    await open();
    expect(docNo()).toHaveAttribute('maxlength', '40');
    press(t('wizard.next'));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'CMD-7' }));
    const newReceipt = () => fireEvent.click(screen.getAllByRole('button', { name: t('purch.receipt.today.newReceipt') })[0] as HTMLElement);
    newReceipt();
    await answerLeave(false);
    expect(screen.getByRole('checkbox', { name: 'CMD-7' })).toBeChecked();
    newReceipt();
    await answerLeave(true);
    // Asistentul de NIR e la primul pas, fără documentele avizului.
    expect(await screen.findByRole('radio')).toBeInTheDocument();
    expect(screen.queryByLabelText(t('purch.receipt.wizard.docNo'))).toBeNull();
    await expectClean();
  });

  it('generarea eșuată păstrează ce s-a scris, cea reușită deschide avizul fără întrebare', async () => {
    const { router } = await open();
    press(t('wizard.next'));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'CMD-7' }));
    press(t('wizard.next'));
    await screen.findByRole('checkbox', { name: 'Produs' });
    const read = writes.length;
    press(t('wizard.generate'));
    expect(await screen.findByText(t('purch.receipt.wizard.docRequired'))).toBeInTheDocument();
    expect(writes).toHaveLength(read);
    type(docNo(), 'AV-1');
    type(screen.getByRole('combobox', { name: t('purch.receipt.wizard.warehouse') }), '3');
    await expectSaveCycle(() => press(t('wizard.generate')));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii/avize/900'));
    noQuestion();
    expect(writes.at(-1)?.body).toMatchObject({ supplierDocNo: 'AV-1', warehouseId: 3 });
  });
});

type Values = Readonly<Record<string, unknown>>;
/** Scrierile trimise, fără previzualizarea valorilor. */
const sent = () => writes.filter((w) => !w.call.endsWith('-preview'));
const calls = () => sent().map((w) => w.call);
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const refuse = () => {
  throw new ApiError(409, { detail: 'Refuzat.' });
};
/** Citirea care nu mai răspunde după salvare: ecranul rămâne pe datele vechi, cu versiunea întoarsă de salvare. */
const failReads = (...paths: readonly string[]) => changeReads(Object.fromEntries(paths.map((path) => [path, refuse])));
const tab = (name: RegExp) => fireEvent.click(screen.getByRole('tab', { name }));

const RECEIPT = '/api/purchasing/receipts/{id}';
const REPORT = '/api/purchasing/receipts/{id}/report';
const receiptPermissions = ['Purch.Receipt.Edit', 'Purch.Receipt.EditPrice', 'Purch.Receipt.Validate', 'Purch.Receipt.Reverse', 'Purch.Return.Edit'];
const receiptLine = (id: number, values: Values = {}) => ({
  id,
  lineNumber: id - 9,
  itemVariantId: id,
  variantCode: `ART-${id}`,
  variantName: 'Produs',
  uomId: 1,
  uomCode: 'BUC',
  docQty: '10.000000',
  expectedQty: '10.000000',
  countedQty: '8.000000',
  acceptedQty: '8.000000',
  refusedQty: '0.000000',
  unitPrice: '5.000000',
  discountPct: '0.00',
  netAmount: '40.00',
  closeSourceRemainder: false,
  overToleranceReason: null,
  isReversed: false,
  isStockable: true,
  ...values,
});
const difference = (values: Values = {}) => ({
  id: 1,
  lineId: 10,
  kind: 1,
  qty: '2.000000',
  decision: 1,
  reasonId: null,
  notes: null,
  isAuto: true,
  ...values,
});
const receiptOf = (header: Values = {}, rest: Values = {}) => ({
  header: {
    id: 7,
    number: null,
    transactionTypeId: 4,
    transactionCode: 'NIR',
    partnerId: 5,
    partnerName: 'Furnizor',
    depotId: null,
    warehouseId: 3,
    receiptDate: '2026-12-20',
    currencyCode: 'RON',
    supplierDocKind: 1,
    supplierDocNo: 'AV-1',
    supplierDocDate: '2026-12-20',
    status: 1,
    isReversal: false,
    netAmount: '80.00',
    netAmountRon: '80.00',
    vatAmountRon: '16.80',
    validatedAt: null,
    notes: null,
    rowVersion: 'V1',
    isBlind: true,
    recountUsed: false,
    ...header,
  },
  lines: [receiptLine(10), receiptLine(11)],
  tracking: [],
  sources: [],
  discrepancies: [difference(), difference({ id: 2, lineId: 11 })],
  ...rest,
});
const report = (values: Values = {}) => ({
  id: 1,
  receiptId: 7,
  number: null,
  reportDate: '2026-12-20',
  conclusion: 'Lipsă',
  sentToSupplierAt: null,
  members: [{ userId: 21, externalName: null, externalDocument: null, externalCapacity: null, role: 1, signed: false }],
  rowVersion: 'P1',
  ...values,
});
const openReceipt = async (data: unknown = receiptOf(), rest: { readonly reads?: Values; readonly writes?: Values } = {}) => {
  const view = showScreen(<ReceiptPage />, {
    permissions: receiptPermissions,
    path: '/achizitii/receptii/:id',
    at: '/achizitii/receptii/7',
    reads: {
      '/api/core/me': { companyId: 1, permissions: receiptPermissions, modules: [], companies: [] },
      '/api/inventory/warehouses': { warehouses: [{ id: 3, code: 'DEP', name: 'Depozit', isActive: true }] },
      [RECEIPT]: data,
      [REPORT]: report(),
      ...rest.reads,
    },
    writes: { [REPORT]: 'P2', ...rest.writes },
  });
  await screen.findByRole('heading', { level: 1 });
  await expectClean();
  return view;
};
const counted = (i = 0) => screen.getAllByLabelText(t('purch.receipt.col.counted'))[i] as HTMLElement;
const decision = (i = 0) => screen.getAllByLabelText(t('purch.receipt.diff.decision'))[i] as HTMLElement;
const conclusion = () => screen.getByLabelText(t('purch.receipt.report.conclusion'));
const linesTab = /^Linii/;
const discrepanciesTab = new RegExp(`^${t('purch.receipt.tab.discrepancies')}`);
const reportTab = new RegExp(`^${t('purch.receipt.tab.report')}`);
const save = () => press(t('purch.receipt.act.save'));
const validate = () => press(t('purch.receipt.act.validate'));

describe('liniile NIR-ului', () => {
  it('cantitatea scrisă rămâne la schimbarea tabului, întreabă la plecare și se salvează', async () => {
    const { router } = await openReceipt();
    type(counted(), '9');
    await expectDirty();
    tab(discrepanciesTab);
    tab(linesTab);
    expect(counted()).toHaveValue('9');
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(counted()).toHaveValue('9');
    await expectSaveCycle(save);
    expect(sent().at(-1)).toMatchObject({ call: `PUT ${RECEIPT}`, body: { rowVersion: 'V1', lines: [{ id: 10, countedQty: '9' }, { id: 11 }] } });
  });

  it.each(['1.500', 'abc'])('cantitatea „%s” nu pleacă drept zero: nici salvarea, nici validarea nu pornesc', async (text) => {
    const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
    await openReceipt();
    type(counted(), text);
    for (const start of [save, validate]) {
      start();
      await settle();
      if (text === 'abc') expect(screen.getByText(/^Linia \d+: Introduceți un număr/)).toBeInTheDocument();
      else expect(notify).toHaveBeenLastCalledWith('„1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.', 'error');
    }
    expect(sent()).toEqual([]);
    expect(counted()).toHaveValue(text);
    notify.mockRestore();
  });

  it('refuzul unei linii are numărul ei din NIR (R260)', async () => {
    await openReceipt(receiptOf({}, { lines: [receiptLine(10, { lineNumber: 4 }), receiptLine(11, { lineNumber: 7 })] }), {
      writes: { [RECEIPT]: refusedRow({ 'lines[1].countedQty': 'Linia 2: Cantitatea numărată: de completat.' }) },
    });
    type(counted(1), '9');
    save();
    expect(await screen.findByText(/Linia 7: Cantitatea numărată: de completat\./)).toBeInTheDocument();
  });

  it('din alt tab, cantitatea ambiguă oprește salvarea cu linia ei și deschide „Linii”', async () => {
    await openReceipt();
    type(counted(1), '1.500');
    tab(discrepanciesTab);
    expect(screen.queryByLabelText(t('purch.receipt.col.counted'))).toBeNull();
    save();
    expect(await screen.findByText(/^Linia \d+: „1\.500” se poate citi în două feluri\. Scrieți 1500 sau 1,5\.$/)).toBeInTheDocument();
    expect(counted(1)).toHaveValue('1.500');
    expect(sent()).toEqual([]);
  });

  it('salvare reușită cu recitirea eșuată: formularul e curat, iar a doua salvare pleacă cu versiunea nouă', async () => {
    await openReceipt();
    type(counted(), '9');
    failReads(RECEIPT);
    save();
    await expectClean();
    await settle();
    expect(counted()).toHaveValue('9');
    type(counted(), '7');
    save();
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(sent()[1]?.body).toMatchObject({ rowVersion: 'NOU', lines: [{ countedQty: '7' }, {}] });
    await expectClean();
  });

  it('lotul adăugat după ștergerea altuia primește un număr nefolosit', async () => {
    const lot = (seq: number) => ({
      id: seq,
      lineId: 10,
      seq,
      qty: '4.000000',
      lotCode: `L${seq}`,
      productionDate: null,
      expiryDate: null,
      serialNo: null,
      gs1Raw: null,
    });
    await openReceipt(receiptOf({}, { tracking: [lot(1), lot(2)] }));
    fireEvent.click(screen.getAllByRole('button', { name: t('purch.receipt.tr.remove') })[0] as HTMLElement);
    fireEvent.click(screen.getAllByRole('button', { name: t('purch.receipt.tr.add') })[0] as HTMLElement);
    await expectSaveCycle(save);
    const { lines } = sent().at(-1)?.body as { lines: readonly { tracking: readonly { seq: number }[] }[] };
    expect(lines[0]?.tracking.map((x) => x.seq)).toEqual([2, 3]);
  });

  it('altă linie schimbată de un coleg se preia; aceeași linie lasă salvarea pe versiunea dinaintea ei', async () => {
    const { client } = await openReceipt();
    type(counted(), '9');
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }, { lines: [receiptLine(10), receiptLine(11, { countedQty: '6.000000' })] }) });
    await rereadAll(client);
    expect(counted()).toHaveValue('9');
    expect(counted(1)).toHaveValue('6,000000');
    save();
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]?.body).toMatchObject({ rowVersion: 'V2', lines: [{ countedQty: '9' }, { countedQty: '6' }] });
    await settle();
    type(counted(), '4');
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V3' }, { lines: [receiptLine(10, { countedQty: '3.000000' }), receiptLine(11)] }) });
    await rereadAll(client);
    expect(counted()).toHaveValue('4');
    save();
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(sent()[1]?.body).not.toMatchObject({ rowVersion: 'V3' });
  });

  it('NIR-ul validat de un coleg nu mai păzește nimic și închide câmpurile', async () => {
    const { client } = await openReceipt();
    type(counted(), '9');
    fireEvent.click(screen.getAllByLabelText(t('purch.receipt.recountLine'))[0] as HTMLElement);
    tab(discrepanciesTab);
    type(decision(), '2');
    tab(reportTab);
    type(await screen.findByLabelText(t('purch.receipt.report.extName')), 'Delegat');
    await expectDirty();
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2', status: 3, number: 'NIR-1' }) });
    await rereadAll(client);
    await expectClean();
    tab(linesTab);
    expect(screen.queryByLabelText(t('purch.receipt.col.counted'))).toBeNull();
  });

  it('validarea salvează liniile în aceeași scriere blocată; refuzată, liniile rămân salvate și pleacă numai ea a doua oară', async () => {
    const { gate, open: openGate } = held();
    let answers = 0;
    const validated = () => {
      answers += 1;
      if (answers === 1) return gate.then(refuse);
      return { id: 7, rowVersion: 'V4', warnings: [] };
    };
    await openReceipt(receiptOf(), { writes: { '/api/purchasing/receipts/{id}/validate': validated } });
    type(counted(), '9');
    await expectDirty();
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }, { lines: [receiptLine(10, { countedQty: '9.000000' }), receiptLine(11)] }) });
    validate();
    noQuestion();
    await expectLockedUntil(openGate);
    expect(calls()).toEqual([`PUT ${RECEIPT}`, 'POST /api/purchasing/receipts/{id}/validate']);
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
    await expectClean();
    // NIR-ul recitit după refuz: valorile și versiunea sunt cele de după salvarea liniilor.
    expect(counted()).toHaveValue('9,000000');
    validate();
    await waitFor(() => expect(calls().slice(2)).toEqual(['POST /api/purchasing/receipts/{id}/validate']));
    await waitFor(() => expect(screen.queryByText('Refuzat.')).toBeNull());
  });

  it('numărarea se închide cu liniile scrise, într-o singură scriere', async () => {
    await openReceipt(receiptOf({ status: 2 }));
    type(counted(), '9');
    press(t('purch.receipt.act.finishCount'));
    await waitFor(() => expect(calls()).toEqual([`PUT ${RECEIPT}`, 'POST /api/purchasing/receipts/{id}/finish-count']));
    noQuestion();
    await expectClean();
  });

  it('renumărarea: bifele întreabă la plecare și se golesc după cerere, chiar dacă recitirea eșuează', async () => {
    const { router } = await openReceipt();
    const tick = () => screen.getAllByLabelText(t('purch.receipt.recountLine'))[0] as HTMLInputElement;
    fireEvent.click(tick());
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(tick()).toBeChecked();
    failReads(RECEIPT);
    press(t('purch.receipt.act.recount', { count: 1 }));
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]?.body).toEqual({ lineIds: [10] });
    await expectClean();
    expect(tick()).not.toBeChecked();
  });

  it('anularea întreabă de tot ce e scris; după acord pleacă din fișă fără altă întrebare', async () => {
    const { router } = await openReceipt();
    type(counted(), '9');
    await expectDirty();
    press(t('purch.receipt.act.cancel'));
    await answerLeave(false);
    expect(sent()).toHaveLength(0);
    expect(counted()).toHaveValue('9');
    press(t('purch.receipt.act.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii'));
    noQuestion();
  });

  it('validarea refuzată golește bifele de renumărare la care s-a renunțat; eroarea ține de NIR-ul văzut', async () => {
    const { client } = await openReceipt(receiptOf(), { writes: { '/api/purchasing/receipts/{id}/validate': refuse } });
    const tick = () => screen.getAllByLabelText(t('purch.receipt.recountLine'))[0] as HTMLElement;
    fireEvent.click(tick());
    await expectDirty();
    validate();
    await answerLeave(true);
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
    expect(tick()).not.toBeChecked();
    await expectClean();
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(screen.queryByText('Refuzat.')).toBeNull();
  });

  it('costurile de import începute: renumărarea întreabă de ele, iar aplicarea lor recitește NIR-ul, cu liniile scrise păstrate', async () => {
    await openReceipt();
    type(counted(), '9');
    type(screen.getByLabelText('dvi'), '3');
    fireEvent.click(screen.getAllByLabelText(t('purch.receipt.recountLine'))[0] as HTMLElement);
    press(t('purch.receipt.act.recount', { count: 1 }));
    await answerLeave(false);
    expect(screen.getByLabelText('dvi')).toHaveValue('3');
    // Costurile schimbă versiunea NIR-ului pe server: salvarea liniilor pleacă de la cea nouă.
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }) });
    press(t('purch.cost.apply'));
    await waitFor(() => expect(calls()).toEqual(['POST /api/purchasing/receipts/{id}/import-costs']));
    await settle();
    expect(counted()).toHaveValue('9');
    save();
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(sent()[1]?.body).toMatchObject({ rowVersion: 'V2', lines: [{ countedQty: '9' }, {}] });
  });

  it('confirmarea adaosului negativ ține de NIR-ul văzut: altă versiune o cere din nou', async () => {
    const retail = {
      isRetail: true,
      retailAmount: '30.00',
      retailVatAmount: '5.00',
      markup: '-10.00',
      markupPct: null,
      lines: [{ lineId: 10, retailPrice: '3.00', retailAmount: '30.00', retailVatAmount: '5.00', markup: '-10.00', markupPct: null, missingPrice: false }],
    };
    const { client } = await openReceipt(receiptOf(), { reads: { '/api/purchasing/receipts/{id}/retail': retail } });
    const confirm = await screen.findByRole('checkbox', { name: t('purch.receipt.retail.confirm') });
    fireEvent.click(confirm);
    expect(confirm).toBeChecked();
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(screen.getByRole('checkbox', { name: t('purch.receipt.retail.confirm') })).not.toBeChecked();
  });
});

describe('diferențele NIR-ului', () => {
  const saveDecisions = () => press(t('purch.receipt.diff.save'));
  const open = async (data: unknown = receiptOf(), rest: Parameters<typeof openReceipt>[1] = {}) => {
    const view = await openReceipt(data, rest);
    tab(discrepanciesTab);
    return view;
  };

  it('decizia aleasă rămâne la schimbarea tabului și se salvează; după recitirea eșuată se poate salva din nou', async () => {
    await open();
    type(decision(), '2');
    tab(linesTab);
    tab(discrepanciesTab);
    expect(decision()).toHaveValue('2');
    await expectSaveCycle(saveDecisions);
    expect(sent().at(-1)?.body).toMatchObject({
      items: [
        { lineId: 10, decision: 2 },
        { lineId: 11, decision: 1 },
      ],
    });
    await settle();
    failReads(RECEIPT);
    type(screen.getAllByLabelText(t('purch.receipt.diff.notes'))[1] as HTMLElement, 'Transport');
    saveDecisions();
    await expectClean();
    await settle();
    const before = sent().length;
    type(decision(1), '3');
    saveDecisions();
    await waitFor(() => expect(sent()).toHaveLength(before + 1));
    expect(sent().at(-1)?.body).toMatchObject({ items: [{ decision: 2 }, { decision: 3, notes: 'Transport' }] });
  });

  it('cu linii scrise întreabă: „Rămân” nu trimite nimic, „Renunț” pornește de la liniile salvate', async () => {
    await open();
    type(decision(), '2');
    tab(linesTab);
    type(counted(), '9');
    tab(discrepanciesTab);
    saveDecisions();
    await answerLeave(false);
    expect(sent()).toHaveLength(0);
    saveDecisions();
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['PUT /api/purchasing/receipts/{id}/discrepancies']));
    expect(sent()[0]?.body).toMatchObject({ items: [{ decision: 2 }, {}] });
    tab(linesTab);
    expect(counted()).toHaveValue('8,000000');
  });

  it('aceeași decizie schimbată de un coleg oprește salvarea; diferența dispărută nu mai păzește nimic', async () => {
    const { client } = await open();
    type(decision(), '2');
    // Serverul rescrie diferențele la salvarea liniilor: alte id-uri, aceeași linie.
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V2' }, { discrepancies: [difference({ id: 31, decision: 3 }), difference({ id: 32, lineId: 11 })] }) });
    await rereadAll(client);
    expect(decision()).toHaveValue('2');
    saveDecisions();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toHaveLength(0);
    changeReads({ [RECEIPT]: receiptOf({ rowVersion: 'V3' }, { discrepancies: [difference({ id: 42, lineId: 11 })] }) });
    await rereadAll(client);
    await expectClean();
  });

  it('validarea întreabă de decizia nesalvată și o golește cu acordul utilizatorului', async () => {
    await open();
    type(decision(), '2');
    await expectDirty();
    validate();
    await answerLeave(false);
    expect(sent()).toHaveLength(0);
    expect(decision()).toHaveValue('2');
    validate();
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/purchasing/receipts/{id}/validate']));
    await expectClean();
    expect(decision()).toHaveValue('1');
  });
});

describe('procesul-verbal', () => {
  const extName = () => screen.getByLabelText(t('purch.receipt.report.extName'));
  const saveReport = () => press(t('purch.receipt.report.save'));
  const open = async (data: unknown = receiptOf(), rest: Parameters<typeof openReceipt>[1] = {}) => {
    const view = await openReceipt(data, rest);
    tab(reportTab);
    await screen.findByLabelText(t('purch.receipt.report.conclusion'));
    return view;
  };

  it('concluzia rămâne la schimbarea tabului, se salvează, iar trimiterea așteaptă salvarea', async () => {
    await open();
    type(conclusion(), 'Lipsă 2 buc');
    tab(linesTab);
    tab(reportTab);
    expect(conclusion()).toHaveValue('Lipsă 2 buc');
    expect(screen.getByRole('button', { name: t('purch.receipt.report.send') })).toBeDisabled();
    failReads(REPORT);
    await expectSaveCycle(saveReport);
    expect(sent().at(-1)?.body).toMatchObject({ conclusion: 'Lipsă 2 buc', members: [{ userId: 21 }] });
    await settle();
    // Recitirea a eșuat: a doua salvare nu ia propria versiune drept modificarea altcuiva.
    const before = sent().length;
    type(conclusion(), 'Lipsă 3 buc');
    saveReport();
    await waitFor(() => expect(sent()).toHaveLength(before + 1));
  });

  it('delegatul extern scris întreabă la plecare și rămâne scris după salvarea procesului-verbal, până e adăugat', async () => {
    const { router } = await open();
    type(extName(), 'Pop Ion');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    type(conclusion(), 'Altă concluzie');
    saveReport();
    await waitFor(() => expect(sent()).toHaveLength(1));
    await settle();
    expect(extName()).toHaveValue('Pop Ion');
    await expectDirty();
    press(t('purch.receipt.report.addExternal'));
    expect(extName()).toHaveValue('');
    expect(screen.getByText('Pop Ion')).toBeInTheDocument();
    saveReport();
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(sent()[1]?.body).toMatchObject({ members: [{ userId: 21 }, { externalName: 'Pop Ion', role: 3 }] });
    await expectClean();
  });

  it('concluzia schimbată de un coleg oprește salvarea', async () => {
    const { client } = await open();
    type(conclusion(), 'A mea');
    changeReads({ [REPORT]: report({ conclusion: 'A colegului', rowVersion: 'P9' }) });
    await rereadAll(client);
    expect(conclusion()).toHaveValue('A mea');
    saveReport();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toHaveLength(0);
  });

  it('după validare se trimite, dar nu se mai modifică; prima citire eșuată se vede', async () => {
    const view = await open(receiptOf({ status: 3, number: 'NIR-1' }));
    expect(conclusion()).toBeDisabled();
    expect(screen.queryByRole('button', { name: t('purch.receipt.report.save') })).toBeNull();
    press(t('purch.receipt.report.send'));
    await waitFor(() => expect(calls()).toEqual(['POST /api/purchasing/receipts/{id}/report/send']));
    view.unmount();
    await openReceipt(receiptOf(), { reads: { [REPORT]: refuse } });
    tab(reportTab);
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
    expect(screen.queryByLabelText(t('purch.receipt.report.conclusion'))).toBeNull();
  });
});

describe('stornarea și returul din NIR', () => {
  const validated = () => receiptOf({ status: 3, number: 'NIR-1' });
  const qty = () => screen.getByLabelText(t('purch.return.qtyOf', { item: 'ART-10' }));
  const transactions = { '/api/core/document-generation/transactions': [{ id: 6, code: 'RT', name: 'Retur', isDefault: true, mode: 2 }] };

  it('returul început întreabă la „Stornează”; „Anulează” nu întreabă', async () => {
    await openReceipt(validated());
    press(t('purch.receipt.act.return'));
    type(qty(), '2');
    await expectDirty();
    press(t('purch.reverse.act'));
    await answerLeave(false);
    expect(qty()).toHaveValue('2');
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
    expect(screen.queryByLabelText(t('purch.return.qtyOf', { item: 'ART-10' }))).toBeNull();
  });

  it('returul creat deschide fișa lui fără întrebare; fără tranzacție rămâne scris', async () => {
    const { router } = await openReceipt(validated());
    press(t('purch.receipt.act.return'));
    type(qty(), '2');
    type(screen.getByLabelText(t('purch.return.reasonLabel')), 'Defect');
    press(t('purch.return.act.create'));
    expect(await screen.findByText(t('purch.return.noTransaction'))).toBeInTheDocument();
    expect(sent()).toHaveLength(0);
    changeReads(transactions);
    await expectSaveCycle(() => press(t('purch.return.act.create')));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/retururi/900'));
    noQuestion();
    expect(sent().at(-1)?.body).toMatchObject({ transactionTypeId: 6, reason: 'Defect', picks: [{ sourceLineId: 10, qty: '2' }] });
  });

  it.each(['2,', '4x', '-1'])('cantitatea de returnat „%s” oprește crearea și rămâne în câmp', async (text) => {
    await openReceipt(validated(), { reads: transactions });
    press(t('purch.receipt.act.return'));
    type(qty(), text);
    type(screen.getByLabelText(t('purch.return.reasonLabel')), 'Defect');
    press(t('purch.return.act.create'));
    expect(await screen.findByText(t('purch.return.qtyInvalid'))).toBeInTheDocument();
    expect(qty()).toHaveValue(text);
    expect(qty()).toHaveAttribute('aria-invalid', 'true');
    expect(sent()).toHaveLength(0);
  });

  it('stornarea reușită închide formularul și când recitirea eșuează', async () => {
    await openReceipt(validated());
    press(t('purch.reverse.act'));
    type(screen.getByLabelText(t('purch.reverse.reason')), 'Greșit');
    failReads(RECEIPT);
    fireEvent.click(screen.getAllByRole('button', { name: t('purch.reverse.act') }).at(-1) as HTMLElement);
    await waitFor(() => expect(calls()).toEqual(['POST /api/purchasing/receipts/{id}/reverse']));
    await waitFor(() => expect(screen.queryByLabelText(t('purch.reverse.reason'))).toBeNull());
  });

  it('NIR-ul stornat de un coleg închide returul început', async () => {
    const { client } = await openReceipt(validated());
    press(t('purch.receipt.act.return'));
    type(qty(), '2');
    await expectDirty();
    changeReads({ [RECEIPT]: receiptOf({ status: 4, number: 'NIR-1', rowVersion: 'V2' }) });
    await rereadAll(client);
    await expectClean();
    expect(screen.queryByLabelText(t('purch.return.qtyOf', { item: 'ART-10' }))).toBeNull();
  });
});

describe('returul la furnizor', () => {
  const RETURN = '/api/purchasing/returns/{id}';
  const returnLine = (id: number, values: Values = {}) => ({
    id,
    lineNumber: id,
    itemVariantId: 10,
    variantCode: 'ART',
    variantName: 'Produs',
    uomId: 1,
    uomCode: 'BUC',
    qty: '5.000000',
    lotId: id % 10,
    lotCode: `L${id % 10}`,
    serialId: null,
    serialNo: null,
    sourceTrackingId: id % 10,
    sourceReceiptId: null,
    unitPrice: '5.000000',
    vatRateId: 1,
    netAmountRon: '25.00',
    costAmountRon: null,
    ...values,
  });
  const returnOf = (header: Values = {}, lines = [returnLine(1), returnLine(2)]) => ({
    header: {
      id: 9,
      number: null,
      transactionCode: 'RT',
      partnerId: 5,
      partnerName: 'Furnizor',
      warehouseId: 3,
      returnDate: '2026-12-20',
      currencyCode: 'RON',
      reasonId: null,
      reason: 'Defect',
      expectCreditNote: true,
      status: 1,
      netAmount: '50.00',
      vatAmountRon: '10.50',
      costAmountRon: '0.00',
      notes: null,
      rowVersion: 'V1',
      ...header,
    },
    lines,
  });
  const open = async (writeAnswers: Values = {}, data: unknown = returnOf(), permissions = ['Purch.Return.Edit', 'Purch.Return.Validate']) => {
    const view = showScreen(<ReturnPage />, {
      permissions,
      path: '/achizitii/retururi/:id',
      at: '/achizitii/retururi/9',
      reads: {
        '/api/core/me': { companyId: 1, permissions, modules: [], companies: [] },
        '/api/inventory/warehouses': { warehouses: [] },
        [RETURN]: data,
        '/api/core/document-links/trail': { links: [], numbers: [] },
      },
      writes: writeAnswers,
    });
    await screen.findAllByText('ART');
    await expectClean();
    return view;
  };
  const qty = (i = 0) => screen.getAllByLabelText(t('purch.return.qtyOf', { item: 'ART' }))[i] as HTMLElement;
  const saveReturn = () => press(t('purch.return.act.save'));

  it('o cantitate de peste o mie, neatinsă, nu oprește salvarea celeilalte', async () => {
    await open({}, returnOf({}, [returnLine(1, { qty: '1500' }), returnLine(2)]));
    expect(qty()).toHaveValue('1500');
    type(qty(1), '4');
    saveReturn();
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]?.body).toMatchObject({ lines: [{ qty: '1500' }, { qty: '4' }] });
  });

  it('refuzul unei linii are numărul ei din retur (R260)', async () => {
    await open(
      { [RETURN]: refusedRow({ 'lines[1].qty': 'Linia 2: Cantitatea: valoarea trebuie să fie mai mare decât 0.' }) },
      returnOf({}, [returnLine(1), returnLine(2, { lineNumber: 5 })]),
    );
    type(qty(1), '3');
    saveReturn();
    expect(await screen.findByText(/Linia 5: Cantitatea: valoarea trebuie să fie mai mare decât 0\./)).toBeInTheDocument();
  });

  it('cantitatea scrisă întreabă la plecare; pleacă numai ce s-a schimbat, iar a doua salvare are versiunea nouă', async () => {
    const { router } = await open();
    type(qty(), '3');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    failReads(RETURN);
    await expectSaveCycle(saveReturn);
    expect(sent().at(-1)?.body).toMatchObject({ rowVersion: 'V1', lines: [{ qty: '3' }, { qty: '5.000000' }] });
    await settle();
    const before = sent().length;
    type(qty(1), '4');
    saveReturn();
    await waitFor(() => expect(sent()).toHaveLength(before + 1));
    expect(sent().at(-1)?.body).toMatchObject({ rowVersion: 'NOU', lines: [{ qty: '3' }, { qty: '4' }] });
  });

  it('liniile rescrise de server (alte id-uri) păstrează cantitatea scrisă; validat de un coleg, nu mai păzește nimic', async () => {
    const { client } = await open();
    type(qty(), '3');
    changeReads({ [RETURN]: returnOf({ rowVersion: 'V2' }, [returnLine(11), returnLine(12, { qty: '1.000000' })]) });
    await rereadAll(client);
    expect(qty()).toHaveValue('3');
    expect(qty(1)).toHaveValue('1');
    saveReturn();
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]?.body).toMatchObject({ rowVersion: 'V2', lines: [{ qty: '3' }, { qty: '1.000000' }] });
    await settle();
    type(qty(), '2');
    await expectDirty();
    changeReads({ [RETURN]: returnOf({ rowVersion: 'V3', status: 3, number: 'RT-1' }) });
    await rereadAll(client);
    await expectClean();
    expect(screen.getByRole('heading', { level: 1, name: /RT-1/ })).toBeInTheDocument();
    expect(screen.queryByLabelText(t('purch.return.qtyOf', { item: 'ART' }))).toBeNull();
  });

  it('validarea salvează cantitățile în aceeași scriere; refuzată, retururile se recitesc și pleacă numai ea a doua oară', async () => {
    const { gate, open: openGate } = held();
    await open({ '/api/purchasing/returns/{id}/validate': () => gate.then(refuse) });
    type(qty(), '3');
    changeReads({ [RETURN]: returnOf({ rowVersion: 'V2' }, [returnLine(11, { qty: '3.000000' }), returnLine(12, { qty: '1.000000' })]) });
    const validateReturn = () => press(t('purch.return.act.validate'));
    validateReturn();
    noQuestion();
    await expectLockedUntil(openGate);
    expect(calls()).toEqual([`PUT ${RETURN}`, 'POST /api/purchasing/returns/{id}/validate']);
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
    await expectClean();
    // Returul recitit după refuz arată ce e acum pe server.
    expect(qty(1)).toHaveValue('1');
    validateReturn();
    await waitFor(() => expect(calls().slice(2)).toEqual(['POST /api/purchasing/returns/{id}/validate']));
  });

  describe('stornarea', () => {
    const REVERSE = '/api/purchasing/returns/{id}/reverse';
    const validated = (header: Values = {}) => returnOf({ status: 3, number: 'RT-1', ...header });
    const reverse = () => fireEvent.click(screen.getAllByRole('button', { name: t('purch.reverse.act') }).at(-1) as HTMLElement);

    it('returul validat se stornează cu motiv; refuzul rămâne la vedere cu motivul scris, reușita închide formularul și arată stornarea', async () => {
      let refused = true;
      await open({ [REVERSE]: () => (refused ? refuse() : { reversalId: 10, number: 'RT-2', stockMovementIds: [], rowVersion: 'S' }) }, validated());
      press(t('purch.reverse.act'));
      expect(screen.getAllByRole('button', { name: t('purch.reverse.act') }).at(-1)).toBeDisabled();
      type(screen.getByLabelText(t('purch.reverse.reason')), 'Marfă găsită bună');
      reverse();
      expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
      expect(screen.getByLabelText(t('purch.reverse.reason'))).toHaveValue('Marfă găsită bună');

      refused = false;
      changeReads({ [RETURN]: validated({ status: 4, reversedById: 10, reversedByNumber: 'RT-2' }) });
      reverse();
      expect(await screen.findByRole('link', { name: 'RT-2' })).toHaveAttribute('href', '/achizitii/retururi/10');
      expect(screen.queryByLabelText(t('purch.reverse.reason'))).toBeNull();
      expect(screen.queryByRole('button', { name: t('purch.reverse.act') })).toBeNull();
      expect(sent().map((s) => s.body)).toEqual(Array(2).fill({ reversalDate: null, reason: 'Marfă găsită bună' }));
      noQuestion();
    });

    it.each([
      ['ciorna', returnOf()],
      ['stornarea', validated({ reversalOfId: 8, reversalOfNumber: 'RT-0' })],
      ['returul stornat', validated({ status: 4, reversedById: 10, reversedByNumber: 'RT-2' })],
      ['fără dreptul de validare, returul validat', validated(), ['Purch.Return.Edit']],
    ])('%s nu are butonul de stornare', async (_, data, permissions?) => {
      await open({}, data, permissions);
      expect(screen.queryByRole('button', { name: t('purch.reverse.act') })).toBeNull();
    });

    it.each([
      ['ciorna', returnOf(), true],
      ['returul validat', validated(), true],
      ['returul validat, fără notă cerută', validated({ expectCreditNote: false }), false],
      ['returul stornat', validated({ status: 4, reversedById: 10, reversedByNumber: 'RT-2' }), false],
      ['returul anulat', returnOf({ status: 9 }), false],
    ])('%s: „se așteaptă factura de stornare” apare numai cât nota mai poate veni', async (_, data, expected) => {
      await open({}, data);
      expect(screen.queryAllByText(t('purch.return.expectCreditNote'), { exact: false })).toHaveLength(expected ? 1 : 0);
    });

    it('stornarea arată returul pe care îl stornează', async () => {
      await open({}, validated({ reversalOfId: 8, reversalOfNumber: 'RT-0' }));
      expect(screen.getByRole('link', { name: 'RT-0' })).toHaveAttribute('href', '/achizitii/retururi/8');
    });

    it('în listă, numai rândul stornării are marcajul „stornare”', async () => {
      const row = (id: number, values: Values = {}) => ({ ...returnOf({ id, number: `RT-${id}`, status: 3, netAmountRon: '50.00', ...values }).header });
      showScreen(<ReturnsPage />, {
        permissions: ['Purch.Return.View'],
        path: '/achizitii/retururi',
        at: '/achizitii/retururi',
        reads: { '/api/purchasing/returns': [row(12), row(11, { reversalOfId: 10 }), row(10, { status: 4, reversalOfId: null })] },
      });
      await screen.findByRole('link', { name: 'RT-12' });
      const marked = screen.getAllByRole('row').filter((r) => within(r).queryByText(t('purch.return.reversal')) !== null);
      expect(marked.map((r) => within(r).getByRole('link').textContent)).toEqual(['RT-11']);
    });
  });

  it('anularea întreabă de cantitatea scrisă și pleacă fără altă întrebare', async () => {
    const { router } = await open();
    type(qty(), '3');
    await expectDirty();
    press(t('purch.return.act.cancel'));
    await answerLeave(false);
    expect(sent()).toHaveLength(0);
    press(t('purch.return.act.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/retururi'));
    expect(calls()).toEqual(['POST /api/purchasing/returns/{id}/cancel']);
    noQuestion();
  });

  it('scrierea ambiguă la care se renunță nu oprește anularea confirmată', async () => {
    const { router } = await open();
    type(qty(), '1.500');
    press(t('purch.return.act.cancel'));
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/retururi'));
    expect(calls()).toEqual(['POST /api/purchasing/returns/{id}/cancel']);
  });

  it.each(['', 'abc', '0'])('cantitatea „%s” nu se salvează și nu se validează: eroarea spune ce se cere', async (text) => {
    await open();
    type(qty(), text);
    saveReturn();
    expect(await screen.findByText(t('purch.return.qtyInvalid'))).toBeInTheDocument();
    press(t('purch.return.act.validate'));
    await settle();
    expect(qty()).toHaveAttribute('aria-invalid', 'true');
    expect(qty(1)).toHaveAttribute('aria-invalid', 'false');
    expect(sent()).toHaveLength(0);
  });
});

describe('avizul furnizorului', () => {
  it('anularea se trimite o dată, cu ecranul blocat, și deschide lista', async () => {
    const { gate, open: openGate } = held();
    const permissions = ['Purch.DeliveryNote.Manage'];
    const { router } = showScreen(<DeliveryNotePage />, {
      permissions,
      path: '/achizitii/receptii/avize/:id',
      at: '/achizitii/receptii/avize/6',
      reads: {
        '/api/core/me': { companyId: 1, permissions, modules: [], companies: [] },
        '/api/purchasing/delivery-notes/{id}': {
          header: {
            id: 6,
            number: 'AV-6',
            supplierDocNo: 'X1',
            supplierDocDate: '2026-12-20',
            arrivedAt: '2026-12-20T08:00:00Z',
            partnerName: 'Furnizor',
            status: 1,
            vehicleNo: null,
            driverName: null,
            transportUit: null,
            notes: null,
          },
          lines: [],
          orders: [],
          receipts: [],
        },
      },
      writes: { '/api/purchasing/delivery-notes/{id}/cancel': () => gate },
    });
    const button = await screen.findByRole('button', { name: t('purch.note.act.cancel') });
    fireEvent.click(button);
    fireEvent.click(button);
    await expectLockedUntil(openGate);
    expect(calls()).toEqual(['POST /api/purchasing/delivery-notes/{id}/cancel']);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii'));
  });
});

describe('documentele manuale', () => {
  const openManual = async (page: 'receipt' | 'note', answers: Values = {}) => {
    const view = showScreen(page === 'receipt' ? <NewManualReceiptPage /> : <NewManualNotePage />, {
      path: '/nou',
      at: '/nou?tx=4',
      reads: {
        '/api/inventory/warehouses': { warehouses: [{ id: 3, code: 'DEP', name: 'Depozit', isActive: true }] },
        '/api/core/items/lookups': { units: [], uomSets: [] },
      },
      writes: answers,
    });
    await screen.findByRole('option', { name: /DEP/ });
    await expectClean();
    return view;
  };
  const fill = () => {
    type(screen.getByLabelText('partener'), '5');
    type(screen.getByRole('combobox', { name: t('purch.order.edit.warehouse') }), '3');
    type(screen.getByLabelText(new RegExp(t('purch.receipt.wizard.docNo'))), 'AV-9');
    type(screen.getByLabelText('articol'), '10');
    type(screen.getByLabelText(t('purch.receipt.manual.qty')), '2');
  };

  it('NIR-ul manual: întreabă la plecare, iar salvarea spune avertismentele și deschide NIR-ul', async () => {
    const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
    const { router } = await openManual('receipt', { '/api/purchasing/receipts': { id: 41, rowVersion: 'A', warnings: ['Preț lipsă'] } });
    fill();
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(screen.getByLabelText('partener')).toHaveValue('5');
    await expectSaveCycle(() => press(t('common.save')));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii/41'));
    noQuestion();
    expect(notify).toHaveBeenCalledWith(`${t('purch.receipt.manual.receiptSaved')} Preț lipsă`);
    expect(sent().at(-1)?.body).toMatchObject({ transactionTypeId: 4, partnerId: 5, warehouseId: 3, lines: [{ itemVariantId: 10, countedQty: '2' }] });
  });

  it('avizul manual: salvarea deschide avizul, „Anulează” pleacă fără întrebare', async () => {
    const first = await openManual('note');
    fill();
    await expectSaveCycle(() => press(t('common.save')));
    await waitFor(() => expect(first.router.state.location.pathname).toBe('/achizitii/receptii/avize/900'));
    first.unmount();
    const { router } = await openManual('note');
    fill();
    await expectDirty();
    press(t('common.cancel'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/receptii'));
    noQuestion();
  });
});
