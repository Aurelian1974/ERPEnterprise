import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { InboxPage, InvoicePage } from './InvoicePages';

// Factura furnizorului și inbox-ul e-Factura: acțiunile documentului salvat nu pierd fără întrebare ce s-a scris în fișă (UI-18, R236-6).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
/** Panoul de comerț exterior are testele lui; aici contează numai că are un formular păzit. */
function TradePanel({ invoiceId }: { readonly invoiceId: number }) {
  const [text, setText] = useState('');
  useDraftGuard([text], 'card:trade');
  return <input aria-label="comerț exterior" data-invoice={invoiceId} value={text} onChange={(e) => setText(e.target.value)} />;
}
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
const permissions = ['Purch.Invoice.Validate', 'Purch.Invoice.Edit', 'Purch.Invoice.DecideDifferences', 'Purch.Invoice.Reverse', 'Purch.Inbox.Process'];
const me = { companyId: 1, userId: 1, modules: ['Purchasing'], permissions };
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
    lines: [],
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

  it('linia arată TVA-ul din e-Factura, motivul scutirii și avertizările cotei', async () => {
    const inboxLine = (id: number, name: string, patch: object) => ({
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
      sourceNumber: null,
      ...patch,
    });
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

  it('înregistrarea duce la factură după recitire', async () => {
    const { router } = showInbox();
    await screen.findByRole('button', { name: t('purch.inbox.act.register') });
    press('purch.inbox.act.register');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/900'));
    await notified('purch.inbox.registered');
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
