import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  failWrites,
  held,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { InboxPage, InvoicePage } from './InvoicePages';

// Factura furnizorului și inbox-ul e-Factura: acțiunile documentului salvat nu pierd fără întrebare ce s-a scris în fișă (UI-18, R236-6).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
/** Panoul de comerț exterior are testele lui; aici contează numai că are un formular păzit. */
function TradePanel({ invoiceId }: { readonly invoiceId: number }) {
  const [text, setText] = useState('');
  useDraftGuard([text], 'card:trade');
  return <input aria-label="comerț exterior" data-invoice={invoiceId} value={text} onChange={(e) => setText(e.target.value)} />;
}
/** Alegerea articolului: lista Syncfusion are testele ei; aici se aleg pe loc două articole. */
vi.mock('../inventory/LotPickers', () => ({
  VariantPicker: ({ value, onChange }: { readonly value?: { id: number }; readonly onChange: (v?: { id: number; label: string; itemId: number }) => void }) => (
    <select
      aria-label="varianta"
      value={value?.id ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? undefined : { id: Number(e.target.value), label: 'X', itemId: Number(e.target.value) * 10 })}
    >
      <option value="" />
      <option value="5">SRV</option>
      <option value="6">ALT</option>
    </select>
  ),
  WarehouseSelect: ({ value, onChange, label }: { readonly value?: number; readonly onChange: (id?: number) => void; readonly label?: string }) => (
    <select aria-label={label} value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}>
      <option value="" />
      <option value="4">MAG</option>
    </select>
  ),
}));
vi.mock('./ImportPages', () => ({ InvoiceTradePanel: (props: { readonly invoiceId: number }) => <TradePanel {...props} /> }));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const button = (key: TextKey) => screen.getByRole('button', { name: t(key) });
const press = (key: TextKey) => {
  fireEvent.click(button(key));
};
const trade = () => screen.getByLabelText('comerț exterior');
const reason = () => screen.getByLabelText(t('purch.invoice.reason'));
const calls = () => writes.map((w) => w.call);
const notified = (key: TextKey) => waitFor(() => expect(notify).toHaveBeenCalledWith(t(key)));
const ready = (key: TextKey) => waitFor(() => expect(button(key)).toBeEnabled());
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));

const INVOICE = '/api/purchasing/invoices/{id}';
const permissions = [
  'Purch.Invoice.Validate',
  'Purch.Invoice.Edit',
  'Purch.Invoice.DecideDifferences',
  'Purch.Invoice.Reverse',
  'Purch.Inbox.Process',
  'Purch.Receipt.Validate',
  'Purch.Receipt.View',
  'Inv.Warehouse.View',
];
const me = { companyId: 1, userId: 1, modules: ['Purchasing'], permissions };
/** Utilizatorul fără dreptul dat. */
const without = (right: string) => ({ '/api/core/me': { ...me, permissions: permissions.filter((p) => p !== right) } });
const line = (patch: object = {}) => ({
  id: 11,
  lineNumber: 1,
  lineKind: 2,
  variantCode: 'ART',
  variantName: 'Articol',
  uomCode: 'BUC',
  qty: '1',
  unitPrice: '5',
  netAmount: '5',
  vatOperationType: 'A-INT',
  sourceNumber: null,
  ...patch,
});
const match = { id: 21, lineId: 11, qtyDiff: '1', priceDiffAmountRon: '0', result: 3, decision: null };
const invoice = (patch: object = {}, matches: readonly object[] = []) => ({
  header: {
    id: 7,
    docKind: 1,
    number: 'FF 7',
    supplierDocNo: 'F-7',
    transactionCode: 'FF-MAN',
    behavior: 'SupplierInvoice.Manual',
    warehouseId: null,
    receiptId: null,
    partnerName: 'Furnizor',
    documentDate: '2026-12-20',
    accountingDate: '2026-12-20',
    currencyCode: 'RON',
    netAmount: '5',
    vatAmount: '1',
    totalAmount: '6',
    status: 1,
    approvalStatus: 0,
    paymentBlockReason: null,
    eInvoiceStatus: 0,
    isInternalReversal: false,
    rowVersion: 'V7',
    ...patch,
  },
  lines: [line()],
  vat: [],
  schedule: [],
  matches,
});
const invoiceDown = {
  [INVOICE]: () => {
    throw new Error('Fără rețea');
  },
};
const show = (data: unknown, answers: Readonly<Record<string, unknown>> = {}, reads: object = {}) =>
  showScreen(<InvoicePage />, {
    reads: { '/api/core/me': me, '/api/core/document-links/trail': { links: [] }, [INVOICE]: data, ...reads },
    writes: answers,
    path: '/achizitii/facturi/:id',
    at: '/achizitii/facturi/7',
  });

describe('fișa facturii', () => {
  const states: readonly (readonly [TextKey, object, string, TextKey])[] = [
    ['purch.invoice.act.validate', { status: 1 }, 'validate', 'purch.invoice.validated'],
    ['purch.invoice.act.submit', { status: 1 }, 'submit', 'purch.invoice.submitted'],
    ['purch.invoice.act.approve', { status: 2, approvalStatus: 1 }, 'approval', 'purch.invoice.approvedDone'],
  ];
  it.each(states)('%s: „Rămân” nu trimite nimic, „Renunț” golește panoul început și continuă', async (action, patch, path, done) => {
    show(invoice(patch));
    await screen.findByRole('button', { name: t(action) });
    type(trade(), 'EXW');
    await expectDirty();
    press(action);
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(trade()).toHaveValue('EXW');
    press(action);
    await answerLeave(true);
    await notified(done);
    expect(calls()).toEqual([`POST /api/purchasing/invoices/{id}/${path}`]);
    expect(trade()).toHaveValue('');
    await expectClean();
  });

  it('respingerea: întreabă de panoul început, eșecul păstrează motivul, reușita îl golește, chiar nerecitită', async () => {
    show(invoice({ status: 2, approvalStatus: 1 }));
    await screen.findByRole('button', { name: t('purch.invoice.act.reject') });
    type(reason(), 'Greșită');
    await expectClean();
    type(trade(), 'EXW');
    press('purch.invoice.act.reject');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    failWrites(true);
    press('purch.invoice.act.reject');
    await answerLeave(true);
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(reason()).toHaveValue('Greșită');
    failWrites(false);
    changeReads(invoiceDown);
    await ready('purch.invoice.act.reject');
    press('purch.invoice.act.reject');
    await notified('purch.invoice.rejectedDone');
    expect(writes.at(-1)?.body).toMatchObject({ decision: 3, comment: 'Greșită' });
    expect(reason()).toHaveValue('');
  });

  it('stornarea întreabă, apoi duce la storno fără motivul vechi', async () => {
    const byId = ({ params }: { params: { path: { id: number } } }) => invoice({ id: params.path.id, status: 3 });
    const { router, client } = show(byId, { '/api/purchasing/invoices/{id}/reverse': { id: 8, number: 'FF 8', rowVersion: 'S', warnings: [] } });
    await screen.findByRole('button', { name: t('purch.invoice.act.reverse') });
    client.setQueryData(['purchasing', 'invoices', 'detail', 8], invoice({ id: 8, number: 'FF 8', status: 3 }));
    type(reason(), 'Dublură');
    type(trade(), 'MRN');
    press('purch.invoice.act.reverse');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    press('purch.invoice.act.reverse');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/8'));
    noQuestion();
    expect(writes[0]?.body).toMatchObject({ id: 7, reason: 'Dublură' });
    expect(reason()).toHaveValue('');
    expect(trade()).toHaveAttribute('data-invoice', '8');
  });

  it('anularea ciornei întreabă, apoi duce la registru', async () => {
    const { router } = show(invoice(), { '/api/purchasing/invoices/{id}/cancel': true });
    await screen.findByRole('button', { name: t('purch.invoice.act.cancel') });
    type(trade(), 'EXW');
    press('purch.invoice.act.cancel');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    press('purch.invoice.act.cancel');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi'));
    noQuestion();
  });

  it('felul liniei se salvează pe loc și păstrează panoul început', async () => {
    show(invoice());
    const kind = await screen.findByLabelText(t('purch.invoice.col.kindOf', { n: '1' }));
    type(trade(), 'EXW');
    type(kind, '3');
    await notified('purch.invoice.kindSaved');
    noQuestion();
    expect(writes[0]?.body).toMatchObject({ lineId: 11, lineKind: 3 });
    expect(trade()).toHaveValue('EXW');
    await expectDirty();
  });

  it('blocarea la plată și decizia pe diferență nu ating panoul început; motivul rămâne pentru linia următoare', async () => {
    show(invoice({ status: 3 }, [match]));
    await screen.findByRole('button', { name: t('purch.invoice.act.block') });
    type(trade(), 'MRN');
    type(reason(), 'Agreat');
    press('purch.invoice.act.block');
    await notified('purch.invoice.blockedDone');
    await ready('purch.invoice.decision.1');
    press('purch.invoice.decision.1');
    await notified('purch.invoice.decided');
    noQuestion();
    expect(writes.map((w) => w.body)).toMatchObject([{ blocked: true }, { matchId: 21, decision: 1, reason: 'Agreat' }]);
    expect(trade()).toHaveValue('MRN');
    expect(reason()).toHaveValue('Agreat');
  });

  it('motivul scris pentru respingere nu trece la stornare când un coleg validează factura', async () => {
    const { client } = show(invoice({ status: 2, approvalStatus: 1 }));
    await screen.findByRole('button', { name: t('purch.invoice.act.reject') });
    type(reason(), 'Greșită');
    changeReads({ [INVOICE]: invoice({ status: 2, approvalStatus: 1, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(reason()).toHaveValue('Greșită');
    changeReads({ [INVOICE]: invoice({ status: 3, approvalStatus: 2, rowVersion: 'C' }) });
    await rereadAll(client);
    expect(reason()).toHaveValue('');
    expect(button('purch.invoice.act.reverse')).toBeDisabled();
  });

  it('cât durează acțiunea ecranul e blocat, iar drumul documentului se recitește', async () => {
    const { gate, open } = held();
    let trails = 0;
    show(
      invoice({ status: 3 }),
      { '/api/purchasing/invoices/{id}/payment-block': () => gate },
      {
        '/api/core/document-links/trail': () => {
          trails += 1;
          return { links: [] };
        },
      },
    );
    await screen.findByRole('button', { name: t('purch.invoice.act.block') });
    await waitFor(() => expect(trails).toBe(1));
    press('purch.invoice.act.block');
    await expectLockedUntil(open);
    expect(trails).toBe(2);
  });
});

describe('factura cu recepție (R313)', () => {
  const VALIDATE = '/api/purchasing/invoices/{id}/validate';
  const goods = { lineKind: 1, isStockable: true, nonStockAssetKind: 0, qty: '10.000000', qtyBase: '10' };
  const lines = [
    line({ id: 12, lineNumber: 1, variantCode: 'SRV', isStockable: false, nonStockAssetKind: 0, qtyBase: '1' }),
    line({ ...goods, lineNumber: 2 }),
    line({ ...goods, id: 13, lineNumber: 3, variantCode: 'RED', qty: '-1', qtyBase: '-1' }),
    line({ ...goods, id: 14, lineNumber: 4, variantCode: 'PIX' }),
  ];
  const withReceipt = (patch: object = {}) => ({ ...invoice({ behavior: 'SupplierInvoice.WithReceipt', warehouseId: 4, ...patch }), lines });
  const warehouses = { '/api/inventory/warehouses': { warehouses: [{ id: 4, code: 'MAG', name: 'Magazin' }] } };
  const showReceipt = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const shown = show(withReceipt(), answers, warehouses);
    const region = within(await screen.findByRole('region', { name: t('purch.invoice.receipt.title') }));
    return { ...shown, region };
  };
  const received = { id: 7, number: 'FF 7', receiptId: 70, receiptNumber: 'NIR 70', warnings: [] };
  const lots = (key: TextKey) => screen.getAllByLabelText(t(key));
  const addLot = (index: number) => fireEvent.click(screen.getAllByRole('button', { name: t('purch.receipt.tr.add') })[index] as HTMLElement);

  it('data și loturile mărfii pleacă la validare fără întrebare, rămân la eșec și se golesc la reușită', async () => {
    const { region } = await showReceipt({ [VALIDATE]: received });
    expect(await region.findByText(/MAG · Magazin/)).toBeInTheDocument();
    // Numai marfa cu cantitate pozitivă intră în stoc: serviciul și linia cu minus nu au ce recepționa.
    expect(region.getAllByRole('row').map((r) => r.textContent)).toEqual(
      expect.arrayContaining([expect.stringContaining('ART'), expect.stringContaining('PIX')]) as string[],
    );
    expect(region.queryByText('SRV')).toBeNull();
    expect(region.queryByText('RED')).toBeNull();
    expect(region.queryByRole('checkbox')).toBeNull();
    await expectClean();
    type(region.getByLabelText(t('purch.invoice.receipt.date')), '2026-12-30');
    addLot(1);
    expect(lots('purch.receipt.tr.qty')[0]).toHaveValue('10');
    type(lots('purch.receipt.tr.lot')[0] as HTMLElement, ' L1 ');
    type(lots('purch.receipt.tr.qty')[0] as HTMLElement, '6,5');
    await expectDirty();
    failWrites(true);
    press('purch.invoice.act.validate');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(lots('purch.receipt.tr.lot')[0]).toHaveValue(' L1 ');
    failWrites(false);
    changeReads({ [INVOICE]: withReceipt({ status: 3, receiptId: 70 }) });
    await ready('purch.invoice.act.validate');
    press('purch.invoice.act.validate');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('purch.invoice.receipt.done', { number: 'NIR 70' })));
    noQuestion();
    expect(writes.at(-1)).toMatchObject({
      call: `POST ${VALIDATE}`,
      body: {
        receiptDate: '2026-12-30',
        confirmNegativeMarkup: false,
        lines: [{ lineId: 14, tracking: [{ seq: 1, qty: '6.5', lotCode: 'L1', serialNo: null }] }],
      },
    });
    expect(await screen.findByRole('link', { name: t('purch.invoice.receipt.open') })).toHaveAttribute('href', '/achizitii/receptii/70');
    expect(screen.queryByRole('region', { name: t('purch.invoice.receipt.title') })).toBeNull();
    await expectClean();
  });

  it('o cantitate care nu se poate citi oprește validarea; refuzul serverului numește linia de pe factură', async () => {
    await showReceipt({
      [VALIDATE]: refusedRow({ 'receipt.lines[0].tracking[0].qty': 'Linia 1, rândul 1: Cantitatea unui lot sau a unei serii trebuie să fie pozitivă.' }),
    });
    addLot(1);
    type(lots('purch.receipt.tr.qty')[0] as HTMLElement, '6x');
    press('purch.invoice.act.validate');
    expect(await screen.findByText(t('purch.receipt.unreadable', { line: 4, problem: t('validation.number') }))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(lots('purch.receipt.tr.qty')[0] as HTMLElement, '6');
    press('purch.invoice.act.validate');
    expect(await screen.findByText(/^Linia 4, rândul 1: /)).toBeInTheDocument();
  });

  it('comerțul exterior început întreabă, iar loturile scrise nu se pierd odată cu el', async () => {
    await showReceipt({ [VALIDATE]: received });
    addLot(0);
    type(lots('purch.receipt.tr.lot')[0] as HTMLElement, 'L9');
    type(trade(), 'EXW');
    press('purch.invoice.act.validate');
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ receiptDate: null, lines: [{ lineId: 11, tracking: [{ lotCode: 'L9' }] }] });
  });

  it('anularea ciornei întreabă și de loturile scrise, pe care nu le mai trimite nimeni', async () => {
    const { router } = await showReceipt({ '/api/purchasing/invoices/{id}/cancel': true });
    addLot(0);
    type(lots('purch.receipt.tr.lot')[0] as HTMLElement, 'L9');
    await expectDirty();
    press('purch.invoice.act.cancel');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(lots('purch.receipt.tr.lot')[0]).toHaveValue('L9');
    press('purch.invoice.act.cancel');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi'));
    noQuestion();
    expect(writes.map((w) => w.call)).toEqual(['POST /api/purchasing/invoices/{id}/cancel']);
  });

  it('confirmarea adaosului negativ se cere numai după ce serverul l-a găsit', async () => {
    const confirm = () => screen.queryByRole('checkbox', { name: t('purch.receipt.retail.confirm') });
    let code = 'PURCH_RECEIPT_DISCREPANCY_UNDECIDED';
    await showReceipt({
      [VALIDATE]: ({ body }: { readonly body: { readonly confirmNegativeMarkup: boolean } }) => {
        if (!body.confirmNegativeMarkup) throw new ApiError(409, { code, detail: `Refuz ${code}` });
        return received;
      },
    });
    press('purch.invoice.act.validate');
    expect(await screen.findByText(`Refuz ${code}`)).toBeInTheDocument();
    expect(confirm()).toBeNull();

    code = 'PURCH_RECEIPT_NEGATIVE_MARKUP';
    press('purch.invoice.act.validate');
    expect(await screen.findByText(`Refuz ${code}`)).toBeInTheDocument();
    fireEvent.click(await screen.findByRole('checkbox', { name: t('purch.receipt.retail.confirm') }));
    press('purch.invoice.act.validate');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ confirmNegativeMarkup: true, lines: [] }));
  });

  it('validarea și recepția cer și dreptul de validare a NIR-ului; altfel scrie de ce lipsesc', async () => {
    const offered = () => [
      screen.queryByRole('button', { name: t('purch.invoice.act.validate') }) !== null,
      screen.queryByRole('region', { name: t('purch.invoice.receipt.title') }) !== null,
      screen.queryByText(t('purch.invoice.receipt.needsRight')) !== null,
    ];
    const open = async (right: string, shown: unknown = withReceipt()) => {
      const { unmount } = show(shown, {}, { ...warehouses, ...without(right) });
      await screen.findByRole('button', { name: t('purch.invoice.act.submit') });
      const seen = offered();
      unmount();
      return seen;
    };
    expect(await open('')).toEqual([true, true, false]);
    expect(await open('Purch.Receipt.Validate')).toEqual([false, false, true]);
    expect(await open('Purch.Invoice.Validate')).toEqual([false, false, false]);
    // Factura fără recepție nu cere dreptul pe NIR.
    expect(await open('Purch.Receipt.Validate', invoice())).toEqual([true, false, false]);
  });

  it('linkul spre NIR cere dreptul de a vedea NIR-uri', async () => {
    show(withReceipt({ status: 3, receiptId: 70 }), {}, without('Purch.Receipt.View'));
    await screen.findByRole('button', { name: t('purch.invoice.act.reverse') });
    expect(screen.queryByRole('link', { name: t('purch.invoice.receipt.open') })).toBeNull();
  });

  it('celelalte facturi nu au secțiunea și se validează fără recepție', async () => {
    show(invoice());
    await screen.findByRole('button', { name: t('purch.invoice.act.validate') });
    expect(screen.queryByRole('region', { name: t('purch.invoice.receipt.title') })).toBeNull();
    press('purch.invoice.act.validate');
    await notified('purch.invoice.validated');
    expect(writes[0]?.body).toBeNull();
  });
});

describe('nota de credit din factură', () => {
  const GENERATE = '/api/purchasing/invoices/credit-notes/generate';
  const TRANSACTIONS = '/api/core/document-generation/transactions';
  const transactions = [
    { id: 31, code: 'FS-RT', behavior: 'CreditNote.FromReturn', isDefault: true },
    { id: 32, code: 'FS-FF', behavior: 'CreditNote.FromInvoice', isDefault: false },
  ];
  const fromReceipt = line({ qtyBase: '10', sourceDocumentType: 'Purchasing.GoodsReceipt', sourceNumber: 'NIR 1' });
  const service = line({ id: 12, lineNumber: 2, variantCode: 'SRV', variantName: 'Transport', qtyBase: '3', sourceDocumentType: null });
  const advance = line({ id: 13, lineNumber: 3, variantCode: 'AVANS', variantName: 'Avans regularizat', qtyBase: '-1', sourceDocumentType: null });
  const byId = ({ params }: { params: { path: { id: number } } }) => ({
    ...invoice({ id: params.path.id, status: 3, ...(params.path.id === 7 ? {} : { docKind: 3, status: 1 }) }),
    lines: [fromReceipt, service, advance],
  });
  const docNo = () => screen.getByLabelText(t('purch.invoice.credit.docNo'));
  const motive = () => screen.getByLabelText(t('purch.invoice.credit.reason'));
  const qtyOf = (item: string) => screen.getByLabelText(t('purch.invoice.credit.qtyOf', { item }));
  const closed = () => waitFor(() => expect(screen.queryByLabelText(t('purch.invoice.credit.docNo'))).toBeNull());
  const showNote = (answers: Readonly<Record<string, unknown>> = {}) =>
    show(byId, { [GENERATE]: { id: 8, rowVersion: 'N' }, ...answers }, { [TRANSACTIONS]: transactions });
  const openNote = async () => {
    fireEvent.click(await screen.findByRole('button', { name: t('purch.invoice.credit.act.open') }));
    // Butonul dispare la deschidere: focusul trece pe primul câmp al formularului.
    expect(await screen.findByLabelText(t('purch.invoice.credit.docNo'))).toHaveFocus();
  };

  it('deschisă fără nimic scris nu e modificată; motivul se cere numai pe linia din NIR; „Anulează” închide fără întrebare', async () => {
    showNote();
    await openNote();
    await expectClean();
    type(docNo(), 'NC 1');
    await expectDirty();
    type(qtyOf('SRV'), '1');
    expect(button('purch.invoice.credit.act.create')).toBeEnabled();
    type(qtyOf('ART'), '4');
    expect(button('purch.invoice.credit.act.create')).toBeDisabled();
    type(motive(), '1');
    expect(button('purch.invoice.credit.act.create')).toBeEnabled();
    press('common.cancel');
    await closed();
    noQuestion();
    await expectClean();
    expect(writes).toHaveLength(0);
    await openNote();
    expect(docNo()).toHaveValue('');
  });

  it('linia cu minus (avansul regularizat) se arată cu semnul ei și nu are ce credita', async () => {
    showNote();
    await openNote();
    expect(screen.queryByLabelText(t('purch.invoice.credit.qtyOf', { item: 'AVANS' }))).toBeNull();
    const row = screen.getByText(t('purch.invoice.credit.notCreditable')).closest('tr');
    expect(row).toHaveTextContent('AVANS');
    expect(row).toHaveTextContent('-1');
  });

  it('eșecul păstrează ce s-a scris; reușita deschide nota nouă, fără întrebare și fără panoul rămas', async () => {
    const { router } = showNote();
    await openNote();
    type(docNo(), ' NC 1 ');
    type(motive(), '2');
    expect(screen.queryByLabelText(t('purch.invoice.credit.qtyOf', { item: 'ART' }))).toBeNull();
    fireEvent.click(screen.getByRole('checkbox', { name: t('purch.invoice.credit.wholeOf', { item: 'ART' }) }));
    failWrites(true);
    press('purch.invoice.credit.act.create');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(docNo()).toHaveValue(' NC 1 ');
    await expectDirty();
    failWrites(false);
    await ready('purch.invoice.credit.act.create');
    press('purch.invoice.credit.act.create');
    await notified('purch.invoice.credit.created');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/8'));
    noQuestion();
    await expectClean();
    expect(writes.at(-1)).toMatchObject({
      call: `POST ${GENERATE}`,
      body: {
        transactionTypeId: 32,
        picks: [{ sourceDocumentId: 7, sourceLineId: 11, qty: '10' }],
        header: { supplierDocNo: 'NC 1', creditReason: 2 },
      },
    });
    await screen.findByRole('button', { name: t('purch.invoice.act.validate') });
    expect(screen.queryByLabelText(t('purch.invoice.credit.docNo'))).toBeNull();
    expect(screen.queryByRole('button', { name: t('purch.invoice.credit.act.open') })).toBeNull();
  });

  it('linia din care s-a făcut NIR-ul se creditează fără motiv sau, la „se refacturează”, întreagă și cu motivul pe notă (R218)', async () => {
    const before = line({ qtyBase: '10', sourceDocumentType: 'Purchasing.PurchaseOrder', sourceNumber: 'CF 1', isReceivedAfter: true });
    show({ ...invoice({ status: 3 }), lines: [before] }, { [GENERATE]: { id: 8, rowVersion: 'N' } }, { [TRANSACTIONS]: transactions });
    await openNote();
    type(docNo(), 'NC 1');
    type(qtyOf('ART'), '4');
    expect(button('purch.invoice.credit.act.create')).toBeEnabled();
    type(motive(), '2');
    expect(screen.getByRole('checkbox', { name: t('purch.invoice.credit.wholeOf', { item: 'ART' }) })).toBeChecked();
    press('purch.invoice.credit.act.create');
    await notified('purch.invoice.credit.created');
    expect(writes.at(-1)).toMatchObject({ body: { picks: [{ sourceLineId: 11, qty: '10' }], header: { creditReason: 2 } } });
  });

  it('motivul ales pleacă și de pe fișa care nu știe încă de NIR: refuzul îl dă serverul (R218)', async () => {
    const before = line({ qtyBase: '10', sourceDocumentType: 'Purchasing.PurchaseOrder', sourceNumber: 'CF 1', isReceivedAfter: false });
    show({ ...invoice({ status: 3 }), lines: [before] }, { [GENERATE]: { id: 8, rowVersion: 'N' } }, { [TRANSACTIONS]: transactions });
    await openNote();
    type(docNo(), 'NC 1');
    type(motive(), '2');
    type(qtyOf('ART'), '10');
    press('purch.invoice.credit.act.create');
    await notified('purch.invoice.credit.created');
    expect(writes.at(-1)).toMatchObject({ body: { picks: [{ sourceLineId: 11, qty: '10' }], header: { creditReason: 2 } } });
  });

  it('fără tranzacția notei din factură nu se trimite nimic, iar ce s-a scris rămâne', async () => {
    show(byId, {}, { [TRANSACTIONS]: transactions.slice(0, 1) });
    await openNote();
    type(docNo(), 'NC 1');
    type(qtyOf('SRV'), '1');
    press('purch.invoice.credit.act.create');
    expect(await screen.findByText(t('purch.invoice.credit.noTransaction'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    expect(docNo()).toHaveValue('NC 1');
  });

  it('stornarea facturii întreabă de nota începută; blocarea la plată n-o atinge', async () => {
    showNote({ '/api/purchasing/invoices/{id}/reverse': { id: 9, number: 'FF 9', rowVersion: 'S', warnings: [] } });
    await openNote();
    type(docNo(), 'NC 1');
    type(reason(), 'Dublură');
    press('purch.invoice.act.block');
    await notified('purch.invoice.blockedDone');
    noQuestion();
    expect(docNo()).toHaveValue('NC 1');
    await ready('purch.invoice.act.reverse');
    press('purch.invoice.act.reverse');
    await answerLeave(false);
    expect(writes).toHaveLength(1);
    expect(docNo()).toHaveValue('NC 1');
    press('purch.invoice.act.reverse');
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(2));
    await closed();
  });

  it('cât se creează nota ecranul e blocat', async () => {
    const { gate, open } = held();
    showNote({ [GENERATE]: () => gate });
    await openNote();
    type(docNo(), 'NC 1');
    type(qtyOf('SRV'), '1');
    press('purch.invoice.credit.act.create');
    await expectLockedUntil(open);
  });

  it.each(['2,', '4x', '-1'])('cantitatea „%s” oprește crearea și rămâne în câmp, chiar dacă altă linie e bună', async (text) => {
    showNote();
    await openNote();
    type(docNo(), 'NC 1');
    type(motive(), '1');
    type(qtyOf('ART'), text);
    // Singura cantitate scrisă e greșită: butonul rămâne activ, ca apăsarea lui să spună ce nu e bine.
    press('purch.invoice.credit.act.create');
    expect(await screen.findByText(t('purch.invoice.credit.qtyInvalid'))).toBeInTheDocument();
    type(qtyOf('SRV'), '1');
    press('purch.invoice.credit.act.create');
    await settle();
    expect(writes).toHaveLength(0);
    expect(qtyOf('ART')).toHaveValue(text);
    expect(qtyOf('ART')).toHaveAttribute('aria-invalid', 'true');
    expect(qtyOf('SRV')).toHaveAttribute('aria-invalid', 'false');
    type(qtyOf('ART'), '');
    press('purch.invoice.credit.act.create');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ picks: [{ sourceLineId: 12, qty: '1' }] }));
  });

  describe('reducerea de preț', () => {
    const REBATE = '/api/purchasing/invoices/credit-notes/rebate';
    const goods = line({ lineKind: 1, qtyBase: '10', netAmount: '1000', sourceDocumentType: 'Purchasing.GoodsReceipt', sourceNumber: 'NIR 1' });
    const rebateOf = (item: string) => screen.getByLabelText(t('purch.invoice.credit.rebateOf', { item }));
    const showRebate = (answers: Readonly<Record<string, unknown>> = {}) =>
      show(
        ({ params }: { params: { path: { id: number } } }) => ({ ...byId({ params }), lines: [goods, service, advance] }),
        { [REBATE]: { id: 8, rowVersion: 'N' }, ...answers },
        // Tranzacția o alege serverul: nota manuală nu are nevoie de tranzacția notei din factură.
        { [TRANSACTIONS]: [] },
      );

    it('se scrie ca valoare fără TVA pe liniile de marfă, iar nota se deschide fără întrebare', async () => {
      const { router } = showRebate();
      await openNote();
      type(docNo(), ' RP 1 ');
      type(qtyOf('ART'), '4');
      type(motive(), '3');
      // Cantitatea scrisă la alt motiv nu devine valoare.
      expect(rebateOf('ART')).toHaveValue('');
      expect(rebateOf('ART').closest('tr')).toHaveTextContent('1.000,00');
      // Serviciul și avansul regularizat nu au cost de marfă de corectat.
      expect(screen.getAllByText(t('purch.invoice.credit.notRebatable')).map((cell) => cell.closest('tr')?.textContent)).toEqual([
        expect.stringContaining('SRV'),
        expect.stringContaining('AVANS'),
      ]);
      expect(button('purch.invoice.credit.act.create')).toBeDisabled();
      type(rebateOf('ART'), '40,50');
      press('purch.invoice.credit.act.create');
      await notified('purch.invoice.credit.created');
      await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/8'));
      noQuestion();
      expect(writes).toHaveLength(1);
      expect(writes[0]).toMatchObject({
        call: `POST ${REBATE}`,
        body: {
          transactionTypeId: null,
          picks: [{ invoiceId: 7, invoiceLineId: 11, netAmount: '40.50' }],
          header: { supplierDocNo: 'RP 1', creditReason: null },
        },
      });
    });

    // Suma are cel mult două zecimale: serverul nu o rotunjește tăcut. Un cod de bare scanat în câmp (14 cifre) nu scoate linia de pe notă.
    it.each(['-5', '40,555', '1.500', '12345678901234'])(
      'valoarea scrisă greșit (%s) oprește crearea; refuzul serverului păstrează ce s-a scris',
      async (wrong) => {
        showRebate();
        await openNote();
        // Până la alegerea motivului, indicația spune când se cere.
        expect(screen.getByText(t('purch.invoice.credit.hint.none'))).toBeInTheDocument();
        type(docNo(), 'RP 1');
        type(motive(), '3');
        type(rebateOf('ART'), wrong);
        press('purch.invoice.credit.act.create');
        expect(await screen.findByText(t('purch.invoice.credit.rebateInvalid'))).toBeInTheDocument();
        expect(rebateOf('ART')).toHaveAttribute('aria-invalid', 'true');
        expect(writes).toHaveLength(0);
        type(rebateOf('ART'), '40');
        failWrites(true);
        press('purch.invoice.credit.act.create');
        expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
        expect(rebateOf('ART')).toHaveValue('40');
        expect(motive()).toHaveValue('3');
        await expectDirty();
      },
    );

    const other = { invoiceId: 7, docKind: 1, number: 'FF 7', supplierDocNo: 'F-7', documentDate: '2026-12-20', status: 3, netAmount: '-40' };

    it('pe nota validată se văd corecția costului mărfii și factura redusă, în locul drumului fără legături', async () => {
      show({
        ...invoice({ id: 8, status: 3, docKind: 3, creditReason: 3 }),
        lines: [line({ lineKind: 1, costAdjustmentRon: '-40' }), line({ id: 12, lineNumber: 2 })],
        rebateDocuments: [other],
      });
      expect(await screen.findByText(t('purch.invoice.credit.costAdjustment', { amount: '-40,00' }))).toBeInTheDocument();
      expect(screen.getByText(new RegExp(`· motiv: ${t('purch.invoice.credit.reason.3')}`))).toBeInTheDocument();
      const invoices = within(screen.getByRole('region', { name: t('purch.invoice.rebate.invoices') }));
      expect(invoices.getByRole('link')).toHaveAttribute('href', '/achizitii/facturi/7');
      expect(invoices.getByRole('row', { name: /FF 7/ })).toHaveTextContent('20.12.2026-40,00');
      expect(screen.queryByRole('heading', { name: t('purch.trail.title') })).not.toBeInTheDocument();
    });

    it.each(['-0.01', '0.01'])('pe linia de imobilizare corecția de %s lei e a imobilizărilor de preluat, nu a costului mărfii', async (rest) => {
      show({
        ...invoice({ id: 8, status: 3, docKind: 3 }),
        lines: [line({ nonStockAssetKind: 1, costAdjustmentRon: rest })],
      });
      const amount = rest.replace('.', ',');
      expect(await screen.findByText(t('purch.invoice.credit.assetRest', { amount }))).toBeInTheDocument();
      expect(screen.queryByText(t('purch.invoice.credit.costAdjustment', { amount }))).not.toBeInTheDocument();
    });

    it('factura arată notele care o reduc, cu starea lor; fără ele, tabelul lipsește', async () => {
      const { client } = show({
        ...invoice({ status: 3 }),
        rebateDocuments: [{ ...other, invoiceId: 8, docKind: 3, number: null, supplierDocNo: 'RP 1', status: 1 }],
      });
      const notes = within(await screen.findByRole('region', { name: t('purch.invoice.rebate.notes') }));
      expect(notes.getByRole('link', { name: /RP 1/ })).toHaveAttribute('href', '/achizitii/facturi/8');
      expect(notes.getByText(t('purch.invoice.status.1'))).toBeInTheDocument();
      expect(screen.getByRole('heading', { name: t('purch.trail.title') })).toBeInTheDocument();
      changeReads({ [INVOICE]: { ...invoice({ status: 3 }), rebateDocuments: [] } });
      await rereadAll(client);
      await waitFor(() => expect(screen.queryByRole('region', { name: t('purch.invoice.rebate.notes') })).not.toBeInTheDocument());
    });
  });

  it('nota se cere numai din factura validată', async () => {
    show(invoice({ status: 1 }));
    await screen.findByRole('button', { name: t('purch.invoice.act.validate') });
    expect(screen.queryByRole('button', { name: t('purch.invoice.credit.act.open') })).toBeNull();
  });

  it('fără dreptul de editare, factura validată nu oferă nota de credit', async () => {
    show(byId, {}, { '/api/core/me': { ...me, permissions: permissions.filter((p) => p !== 'Purch.Invoice.Edit') } });
    await screen.findByRole('button', { name: t('purch.invoice.act.reverse') });
    expect(screen.queryByRole('button', { name: t('purch.invoice.credit.act.open') })).toBeNull();
  });
});

describe('inbox-ul e-Factura', () => {
  const row = (id: number) => ({
    id,
    spvIndexNo: `S${String(id)}`,
    invoiceNo: `F-${String(id)}`,
    issueDate: '2026-12-20',
    supplierFiscalCode: 'RO1',
    supplierName: 'Furnizor',
    partnerId: 3,
    partnerName: 'Furnizor',
    currencyCode: 'RON',
    totalAmount: '6',
    status: 1,
    invoiceId: null,
    invoiceNumber: null,
  });
  type InboxRequest = { readonly params: { readonly path: { readonly id: number } } };
  const item = ({ params }: InboxRequest) => ({
    header: row(params.path.id),
    orderReference: null,
    despatchReference: null,
    statusReason: null,
    rememberMatches: true,
    canReceive: false,
    lines: [] as readonly object[],
  });
  const showInbox = (
    answers: Readonly<Record<string, unknown>> = {},
    at = '/achizitii/facturi/inbox?element=1',
    detail: (request: InboxRequest) => object = item,
  ) =>
    showScreen(<InboxPage />, {
      reads: { '/api/core/me': me, '/api/purchasing/inbox': [row(1), row(2)], '/api/purchasing/inbox/{id}': detail },
      writes: answers,
      path: '/achizitii/facturi/inbox',
      at,
    });
  const ignoreReason = () => screen.getByLabelText(t('purch.inbox.ignoreReason'));
  const chooseFile = (file: File) => fireEvent.change(screen.getByLabelText(t('purch.inbox.upload')), { target: { files: [file] } });

  it('motivul ignorării rămâne la eșec, se golește la reușită și nu trece la alt element', async () => {
    const { client } = showInbox({ '/api/purchasing/inbox/{id}/ignore': true });
    await screen.findByRole('button', { name: t('purch.inbox.act.ignore') });
    type(ignoreReason(), 'Dublură');
    await expectClean();
    failWrites(true);
    press('purch.inbox.act.ignore');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(ignoreReason()).toHaveValue('Dublură');
    client.setQueryData(['purchasing', 'invoices', 'inbox-item', 2], item({ params: { path: { id: 2 } } }));
    openRow('F-2');
    await screen.findByRole('region', { name: t('purch.inbox.detail', { number: 'F-2' }) });
    expect(ignoreReason()).toHaveValue('');
    failWrites(false);
    type(ignoreReason(), 'Test');
    press('purch.inbox.act.ignore');
    await notified('purch.inbox.ignored');
    expect(writes.at(-1)?.body).toMatchObject({ id: 2, reason: 'Test', reject: false });
    expect(ignoreReason()).toHaveValue('');
  });

  const inboxLine = (id: number, name: string, patch: object = {}) => ({
    id,
    lineNo: id,
    name,
    sellerItemCode: null,
    gtin: null,
    uneceCode: 'H87',
    qty: '1',
    unitPrice: '10',
    vatCategory: 'S',
    vatRatePct: '21',
    vatExemptionReasonCode: null,
    vatExemptionReason: null,
    vatRateKnown: true,
    itemVatRatePct: null,
    itemVariantId: null,
    itemId: null,
    variantCode: null,
    variantName: null,
    uomId: null,
    uomCode: null,
    matchStep: null,
    confidence: 0,
    sourceNumber: null,
    costCenterId: null,
    costCenterCode: null,
    projectId: null,
    projectCode: null,
    ...patch,
  });

  it('linia arată TVA-ul din e-Factura, motivul scutirii și avertizările cotei', async () => {
    const lines = [
      inboxLine(1, 'Energie', {}),
      inboxLine(2, 'Chirie', { vatCategory: 'E', vatRatePct: '0', vatExemptionReasonCode: 'VATEX-EU-135', vatExemptionReason: 'Art. 292' }),
      inboxLine(3, 'Apă', { vatRatePct: '11', itemVatRatePct: '21' }),
      inboxLine(4, 'Cărți', { vatRatePct: '7.5', vatRateKnown: false }),
    ];
    showInbox({}, undefined, (request) => ({ ...item(request), lines }));
    const cells = async (name: string) => (await screen.findByRole('row', { name: new RegExp(name) })).textContent;
    expect(await cells('Energie')).toContain('21%');
    expect(await cells('Chirie')).toContain(`${t('purch.inbox.vat.E')}VATEX-EU-135 · Art. 292`);
    expect(await cells('Apă')).toContain(`11%${t('purch.inbox.vat.itemRate', { pct: '21' })}`);
    expect(await cells('Cărți')).toContain(`7,5%${t('purch.inbox.vat.unknown')}`);
    expect(screen.getAllByText(t('purch.inbox.vat.unknown'))).toHaveLength(1);
  });

  const MATCH = '/api/purchasing/inbox/{id}/lines/match';
  const proposed = { itemVariantId: 5, itemId: 50, variantCode: 'SRV', variantName: 'Servicii', uomId: 1, uomCode: 'BUC', confidence: 1, matchStep: 9 };
  const adm = { costCenterId: 4, costCenterCode: 'ADM' };
  const onRule = { ...proposed, confidence: 2, matchStep: 5, ...adm, projectId: 8, projectCode: 'P1' };
  const lines = [inboxLine(1, 'Energie electrică 11/2026', proposed), inboxLine(2, 'Energie electrică 12/2026', onRule), inboxLine(3, 'Chirie')];
  /** Articolele 5 și 6 (codurile SRV și ALT din selector), fiecare cu bucata ca UM de bază și cu baxul în set. */
  const itemDetail = (id: number, patch: object = {}) => ({ id, isStockable: true, baseUomId: 1, uomSetId: 7, uoms: [], ...patch });
  const showLines = (manages = true, detail: object = {}, answers: Readonly<Record<string, unknown>> = {}, stockable = true) =>
    showScreen(<InboxPage />, {
      reads: {
        '/api/core/me': { ...me, permissions: manages ? [...permissions, 'Purch.SupplierItem.Manage'] : permissions },
        '/api/purchasing/inbox': [row(1)],
        '/api/purchasing/inbox/{id}': (request: InboxRequest) => ({ ...item(request), lines, ...detail }),
        '/api/purchasing/cost-targets': [
          { id: 4, dimensionType: 'COST_CENTER', code: 'ADM', name: 'Administrativ' },
          { id: 8, dimensionType: 'PROJECT', code: 'P1', name: 'Proiect unu' },
        ],
        '/api/core/items/{id}': ({ params }: InboxRequest) => itemDetail(params.path.id, { isStockable: stockable }),
        '/api/core/items/lookups': {
          units: [
            { id: 1, code: 'BUC', isActive: true },
            { id: 3, code: 'BAX', isActive: true },
          ],
          uomSets: [{ id: 7, lines: [{ uomId: 1 }, { uomId: 3 }] }],
        },
      },
      writes: { [MATCH]: {}, ...answers },
      path: '/achizitii/facturi/inbox',
      at: '/achizitii/facturi/inbox?element=1',
    });
  const pick = async (...names: readonly string[]) => {
    for (const name of names) fireEvent.click(await screen.findByRole('checkbox', { name: new RegExp(name) }));
  };
  const field = (key: TextKey) => screen.getByLabelText(t(key));

  it('linia arată pasul care a găsit articolul și centrul de cost al regulii', async () => {
    showLines();
    const cell = async (name: string) => (await screen.findByRole('row', { name: new RegExp(name) })).textContent;
    expect(await cell('11/2026')).toContain(`SRV Servicii · BUC ${t('purch.inbox.probable')}${t('purch.inbox.step.9')}`);
    expect(await cell('12/2026')).toContain(
      `${t('purch.inbox.certain')}${t('purch.inbox.step.5')} · ${t('purch.inbox.costCenter', { code: 'ADM' })} · ${t('purch.inbox.project', { code: 'P1' })}`,
    );
    expect(await cell('Chirie')).toContain(t('purch.inbox.unmatched'));
  });

  it('liniile bifate se potrivesc împreună: propunerea comună se confirmă fără altă alegere, iar bifa rămâne la eșec', async () => {
    showLines(false);
    await pick('11/2026', '12/2026');
    await expectClean();
    expect(screen.getByLabelText('varianta')).toHaveValue('5');
    // Regula pe denumire e numai pentru cine scrie catalogul furnizorului.
    expect(screen.queryByLabelText(t('purch.inbox.match.how'))).toBeNull();
    failWrites(true);
    press('purch.inbox.match.act');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    failWrites(false);
    await ready('purch.inbox.match.act');
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)).toEqual({
      call: `POST ${MATCH}`,
      body: { itemId: 1, lineIds: [1, 2], itemVariantId: 5, uomId: 1, remember: true, pattern: null, costCenterId: null, projectId: null },
    });
    await waitFor(() => expect(screen.queryByLabelText('varianta')).toBeNull());
    await expectClean();
  });

  it('UM-ul ales ține de articolul lui; cel de bază, pus de listă, nu e o modificare', async () => {
    showLines(true, {
      lines: [
        inboxLine(1, 'Zahăr', proposed),
        inboxLine(2, 'Făină', { ...proposed, itemVariantId: 6, itemId: 60, variantCode: 'ALT' }),
        inboxLine(3, 'Chirie'),
      ],
    });
    const uom = () => field('purch.cat.col.uom');
    await pick('Zahăr');
    await screen.findByRole('option', { name: 'BAX' });
    type(uom(), '3');
    await expectDirty();
    // Alt articol propus: baxul ales pentru primul nu trece la el.
    await pick('Făină', 'Zahăr');
    expect(screen.getByLabelText('varianta')).toHaveValue('6');
    await waitFor(() => expect(uom()).toHaveValue('1'));
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)?.body).toMatchObject({ lineIds: [2], itemVariantId: 6, uomId: 1 });

    // Pe articolul ales de om se preia UM-ul de bază; renunțarea la articol și bifa pusă la loc lasă formularul curat.
    await pick('Chirie');
    type(screen.getByLabelText('varianta'), '5');
    await waitFor(() => expect(uom()).toHaveValue('1'));
    await expectDirty();
    type(screen.getByLabelText('varianta'), '');
    await expectClean();
    fireEvent.click(field('purch.inbox.match.remember'));
    await expectDirty();
    fireEvent.click(field('purch.inbox.match.remember'));
    await expectClean();
  });

  it('liniile în unități diferite cer UM-ul la marfă, iar la articolul care nu ține stoc nu', async () => {
    const mixed = { lines: [inboxLine(1, 'Apă la bax', { ...proposed, uomId: 3, uneceCode: 'XBX' }), inboxLine(2, 'Apă la bucată', proposed)] };
    const { unmount } = showLines(true, mixed);
    await pick('la bax', 'la bucată');
    await screen.findByRole('option', { name: 'BAX' });
    expect(field('purch.cat.col.uom')).toHaveValue('');
    await expectClean();
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.mixedUom'))).toBeInTheDocument();
    expect(field('purch.cat.col.uom')).toBeInvalid();
    expect(writes).toHaveLength(0);
    type(field('purch.cat.col.uom'), '3');
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)?.body).toMatchObject({ uomId: 3 });
    unmount();

    showLines(true, mixed, {}, false);
    await pick('la bax', 'la bucată');
    await waitFor(() => expect(field('purch.cat.col.uom')).toHaveValue('1'));
    await expectClean();
  });

  it('UM-ul ales pentru o linie nu trece la linia bifată apoi în altă unitate; la aceeași unitate rămâne', async () => {
    showLines(true, {
      lines: [
        inboxLine(1, 'Apă plată', { uneceCode: 'H87' }),
        inboxLine(2, 'Apă minerală', { uneceCode: 'H87' }),
        inboxLine(3, 'Apă la bax', { uneceCode: 'XBX' }),
      ],
    });
    const uom = () => field('purch.cat.col.uom');
    await pick('plată');
    type(screen.getByLabelText('varianta'), '5');
    await waitFor(() => expect(uom()).toHaveValue('1'));
    type(uom(), '3');
    await pick('minerală');
    expect(uom()).toHaveValue('3');
    await pick('la bax');
    expect(uom()).toHaveValue('');
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.mixedUom'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    // Rămasă singură, linia la bax nu ia nici ea alegerea făcută pentru celelalte.
    await pick('plată', 'minerală');
    expect(uom()).toHaveValue('1');
  });

  it('UM-ul ales se cere din nou, nu trece pe tăcute la propunere, când se bifează o linie în altă unitate, deja potrivită cu articolul în același UM', async () => {
    const matched = { itemVariantId: 5, itemId: 5, uomId: 1, matchStep: 2, confidence: 100 };
    showLines(true, { lines: [inboxLine(1, 'Apă plată', matched), inboxLine(2, 'Apă la bidon', { ...matched, uneceCode: 'C62' })] });
    const uom = () => field('purch.cat.col.uom');
    await pick('plată');
    await waitFor(() => expect(uom()).toHaveValue('1'));
    type(uom(), '3');
    await pick('bidon');
    expect(uom()).toHaveValue('');
    await expectDirty();
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.mixedUom'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(uom(), '3');
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)?.body).toMatchObject({ uomId: 3 });
  });

  it('UM-ul ales rămâne și când se bifează o linie în aceeași unitate, deja potrivită cu articolul', async () => {
    showLines(true, {
      lines: [inboxLine(1, 'Apă plată', { itemVariantId: 5, itemId: 5, uomId: 1, matchStep: 2, confidence: 100 }), inboxLine(2, 'Apă minerală')],
    });
    const uom = () => field('purch.cat.col.uom');
    await pick('minerală');
    type(screen.getByLabelText('varianta'), '5');
    await waitFor(() => expect(uom()).toHaveValue('1'));
    type(uom(), '3');
    await pick('plată');
    expect(uom()).toHaveValue('3');
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)?.body).toMatchObject({ uomId: 3 });
  });

  it('fără unitățile articolului citite nu pleacă nimic, iar cauza se arată', async () => {
    showLines();
    changeReads({
      '/api/core/items/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    await pick('Chirie');
    type(screen.getByLabelText('varianta'), '6');
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.uom'))).toBeInTheDocument();
    expect(await screen.findByText(t('uom.readError', { cause: 'Fără rețea' }))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('debifarea ultimei linii întreabă de potrivirea începută, iar bifele rămân după o acțiune a elementului', async () => {
    const { router } = showLines(
      true,
      {},
      { '/api/purchasing/inbox/{id}/refresh': {}, '/api/purchasing/inbox/{id}/register': refusedRow({ lines: 'Linia 1 nu e potrivită.' }) },
    );
    const box = (name: string) => screen.getByRole('checkbox', { name: new RegExp(name) });
    await pick('Chirie');
    type(screen.getByLabelText('varianta'), '6');
    await pick('Chirie');
    await answerLeave(false);
    expect(box('Chirie')).toBeChecked();
    expect(screen.getByLabelText('varianta')).toHaveValue('6');
    fireEvent.click(screen.getByLabelText(t('purch.inbox.match.all')));
    fireEvent.click(screen.getByLabelText(t('purch.inbox.match.all')));
    await answerLeave(true);
    await waitFor(() => expect(box('Chirie')).not.toBeChecked());
    await expectClean();

    await pick('11/2026', 'Chirie');
    press('purch.inbox.act.refresh');
    await notified('purch.inbox.refreshed');
    noQuestion();
    expect(box('11/2026')).toBeChecked();
    expect(box('Chirie')).toBeChecked();
    // Refuzul înregistrării lasă bifele, iar potrivirea reușită șterge mesajul lui.
    press('purch.inbox.act.register');
    expect(await screen.findByText('Linia 1 nu e potrivită.')).toBeInTheDocument();
    expect(box('Chirie')).toBeChecked();
    type(screen.getByLabelText('varianta'), '6');
    await waitFor(() => expect(field('purch.cat.col.uom')).toHaveValue('1'));
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    await waitFor(() => expect(screen.queryByText('Linia 1 nu e potrivită.')).toBeNull());
    expect(router.state.location.pathname).toBe('/achizitii/facturi/inbox');
  });

  it('refuzul tiparului se arată la câmpul lui, iar centrul de cost comun liniilor e propus în regulă', async () => {
    const message = 'Tiparul nu prinde denumirea de pe linia 2.';
    showLines(
      true,
      { lines: [inboxLine(1, 'Chirie ianuarie', onRule), inboxLine(2, 'Chirie parcare', { ...proposed, ...adm })] },
      { [MATCH]: refusedRow({ pattern: message }) },
    );
    await pick('ianuarie', 'parcare');
    type(field('purch.inbox.match.how'), 'pattern');
    await screen.findByRole('option', { name: 'ADM · Administrativ' });
    expect(field('purch.cat.rule.costCenter')).toHaveValue('4');
    expect(field('purch.cat.rule.project')).toHaveValue('');
    type(field('purch.cat.rule.pattern'), 'Chirie ian*');
    press('purch.inbox.match.act');
    await waitFor(() => expect(field('purch.cat.rule.pattern')).toHaveAccessibleDescription(message));
    expect(field('purch.cat.rule.pattern')).toBeInvalid();
    expect(screen.getAllByText(message)).toHaveLength(1);
    expect(writes.at(-1)?.body).toMatchObject({ pattern: 'Chirie ian*', costCenterId: 4, projectId: null });
    // Mesajul ține de tiparul și de liniile refuzate: dispare de tot și la debifarea liniei neprinse, și la corectarea tiparului.
    await pick('parcare');
    expect(field('purch.cat.rule.pattern')).toBeValid();
    expect(screen.queryByText(message)).toBeNull();
    await pick('parcare');
    expect(field('purch.cat.rule.pattern')).toBeInvalid();
    type(field('purch.cat.rule.pattern'), 'Chirie*');
    expect(field('purch.cat.rule.pattern')).toBeValid();
    expect(screen.queryByText(message)).toBeNull();
    type(field('purch.cat.rule.costCenter'), '');
    await ready('purch.inbox.match.act');
    press('purch.inbox.match.act');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ pattern: 'Chirie*', costCenterId: null }));
  });

  it('tiparul pornește din denumirile alese și pleacă cu centrul de cost și proiectul', async () => {
    showLines();
    await pick('11/2026', '12/2026');
    type(field('purch.inbox.match.how'), 'pattern');
    await screen.findByRole('option', { name: 'ADM · Administrativ' });
    expect(field('purch.cat.rule.pattern')).toHaveValue('Energie electrică*');
    type(field('purch.cat.rule.pattern'), ' * ');
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.pattern'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(field('purch.cat.rule.pattern'), 'Energie*');
    type(field('purch.cat.rule.costCenter'), '4');
    type(field('purch.cat.rule.project'), '8');
    type(screen.getByLabelText('varianta'), '6');
    type(field('purch.cat.col.uom'), '3');
    press('purch.inbox.match.act');
    await notified('purch.inbox.match.done');
    expect(writes.at(-1)?.body).toEqual({
      itemId: 1,
      lineIds: [1, 2],
      itemVariantId: 6,
      uomId: 3,
      remember: true,
      pattern: 'Energie*',
      costCenterId: 4,
      projectId: 8,
    });
  });

  it('fără articol nu se trimite nimic; potrivirea începută întreabă înaintea acțiunilor elementului', async () => {
    showLines(true, { rememberMatches: false });
    await pick('Chirie');
    press('purch.inbox.match.act');
    expect(await screen.findByText(t('purch.inbox.match.err.item'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    expect(field('purch.inbox.match.remember')).not.toBeChecked();
    type(screen.getByLabelText('varianta'), '6');
    await expectDirty();
    press('purch.inbox.act.refresh');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(screen.getByLabelText('varianta')).toHaveValue('6');
    press('purch.inbox.act.refresh');
    await answerLeave(true);
    await notified('purch.inbox.refreshed');
    expect(calls()).toEqual(['POST /api/purchasing/inbox/{id}/refresh']);
    expect(screen.getByLabelText('varianta')).toHaveValue('');
  });

  it('fără furnizor cunoscut sau după înregistrare liniile nu se potrivesc', async () => {
    const { unmount } = showLines(true, { header: { ...row(1), partnerId: null, partnerName: null } });
    expect(await screen.findByText(t('purch.inbox.match.noPartner'))).toBeInTheDocument();
    expect(screen.queryByRole('checkbox')).toBeNull();
    unmount();

    showLines(true, { header: { ...row(1), status: 4, invoiceId: 900, invoiceNumber: 'FF 900' } });
    expect(await screen.findByRole('link', { name: t('purch.inbox.openInvoice', { number: 'FF 900' }) })).toBeInTheDocument();
    expect(screen.queryByRole('checkbox')).toBeNull();
  });

  it('înregistrarea duce la factură după recitire', async () => {
    const { router } = showInbox();
    await screen.findByRole('button', { name: t('purch.inbox.act.register') });
    press('purch.inbox.act.register');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/900'));
    await notified('purch.inbox.registered');
  });

  it('gestiunea aleasă pleacă la înregistrare numai când marfa se poate recepționa din factură; alt element începe fără ea (R313)', async () => {
    const queries: unknown[] = [];
    const register = (init: { readonly params: { readonly query: unknown } }) => {
      queries.push(init.params.query);
      return { id: 900, rowVersion: 'N' };
    };
    const { client, router } = showInbox({ '/api/purchasing/inbox/{id}/register': register }, undefined, (request) => ({ ...item(request), canReceive: true }));
    const warehouse = () => screen.getByRole('combobox', { name: t('purch.inbox.receive') });
    type(await screen.findByRole('combobox', { name: t('purch.inbox.receive') }), '4');
    client.setQueryData(['purchasing', 'invoices', 'inbox-item', 2], { ...item({ params: { path: { id: 2 } } }), canReceive: true });
    openRow('F-2');
    await screen.findByRole('region', { name: t('purch.inbox.detail', { number: 'F-2' }) });
    expect(warehouse()).toHaveValue('');
    type(warehouse(), '4');
    // Linia a primit între timp recepția sau comanda ei: gestiunea aleasă nu mai pleacă.
    changeReads({ '/api/purchasing/inbox/{id}': item });
    await rereadAll(client);
    expect(screen.queryByRole('combobox', { name: t('purch.inbox.receive') })).toBeNull();
    failWrites(true);
    press('purch.inbox.act.register');
    await screen.findByText('Refuzat de server.');
    failWrites(false);
    press('purch.inbox.act.register');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/900'));
    expect(queries).toEqual([{}]);
  });

  it('gestiunea se alege numai cu dreptul de a vedea gestiunile (R313)', async () => {
    showScreen(<InboxPage />, {
      reads: {
        ...without('Inv.Warehouse.View'),
        '/api/purchasing/inbox': [row(1)],
        '/api/purchasing/inbox/{id}': (r: InboxRequest) => ({ ...item(r), canReceive: true }),
      },
      path: '/achizitii/facturi/inbox',
      at: '/achizitii/facturi/inbox?element=1',
    });
    await screen.findByRole('button', { name: t('purch.inbox.act.register') });
    expect(screen.queryByRole('combobox', { name: t('purch.inbox.receive') })).toBeNull();
  });

  it('cu gestiune, factura se înregistrează cu recepție (R313)', async () => {
    const queries: unknown[] = [];
    const register = (init: { readonly params: { readonly query: unknown } }) => {
      queries.push(init.params.query);
      return { id: 900, rowVersion: 'N' };
    };
    showInbox({ '/api/purchasing/inbox/{id}/register': register }, undefined, (request) => ({ ...item(request), canReceive: true }));
    type(await screen.findByRole('combobox', { name: t('purch.inbox.receive') }), '4');
    press('purch.inbox.act.register');
    await notified('purch.inbox.registered');
    expect(queries).toEqual([{ warehouseId: 4 }]);
  });

  it('fișierul încărcat deschide primul element creat; cel care nu se poate citi se spune, fără cerere', async () => {
    const { router } = showInbox({ '/api/purchasing/inbox/import': { created: [2], duplicates: 0 } }, '/achizitii/facturi/inbox');
    await screen.findByLabelText(t('purch.inbox.upload'));
    const broken = new File(['x'], 'f.xml');
    Object.defineProperty(broken, 'arrayBuffer', { value: () => Promise.reject(new Error('NotReadableError')) });
    chooseFile(broken);
    expect(await screen.findByText(t('purch.import.unreadable'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    const good = new File(['<x/>'], 'f.xml');
    Object.defineProperty(good, 'arrayBuffer', { value: () => Promise.resolve(new TextEncoder().encode('<x/>').buffer) });
    await act(async () => {
      await Promise.resolve();
    });
    chooseFile(good);
    await waitFor(() => expect(router.state.location.search).toBe('?element=2'));
    expect(writes[0]?.body).toMatchObject({ fileName: 'f.xml', contentBase64: 'PHgvPg==' });
  });

  const openRow = (invoiceNo: string) => {
    fireEvent.click(within(screen.getAllByRole('table')[0] as HTMLElement).getByRole('button', { name: invoiceNo }));
  };
});
