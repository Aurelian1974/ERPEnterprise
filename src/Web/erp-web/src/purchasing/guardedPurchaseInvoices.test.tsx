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
  const item = ({ params }: { params: { path: { id: number } } }) => ({
    header: row(params.path.id),
    orderReference: null,
    despatchReference: null,
    statusReason: null,
    lines: [],
  });
  const showInbox = (answers: Readonly<Record<string, unknown>> = {}, at = '/achizitii/facturi/inbox?element=1') =>
    showScreen(<InboxPage />, {
      reads: { '/api/core/me': me, '/api/purchasing/inbox': [row(1), row(2)], '/api/purchasing/inbox/{id}': item },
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
