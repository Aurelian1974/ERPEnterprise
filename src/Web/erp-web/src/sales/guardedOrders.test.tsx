import { fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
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
import { DraftPriceApproval } from './OrderPricingPanel';
import { NewSalesOrderPage, ReviseSalesOrderPage, SalesOrderPage } from './OrdersPages';
import { QuotePage, ReviseQuotePage } from './QuotesPages';

// Oferta și comanda nu pierd fără întrebare ce s-a scris în formularele lor (UI-18, R236-5).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../purchasing/UomSelect', () => ({ UomSelect: () => null, UomReadError: () => null }));
vi.mock('../inventory/LotPickers', async (original) => ({
  ...(await original<object>()),
  VariantPicker: () => null,
  WarehouseSelect: () => null,
  PartnerPicker: ({
    value,
    onChange,
  }: {
    readonly value: { id: number } | undefined;
    readonly onChange: (v: { id: number; name: string } | undefined) => void;
  }) => <input aria-label="partener" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), name: e.target.value })} />,
}));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const buttons = (name: string) => screen.getAllByRole('button', { name });
/** Butonul cu acest text; `last` = cel din formularul deschis, când și acțiunea fișei se numește la fel. */
const press = (key: TextKey, which: 'first' | 'last' = 'first') => {
  const found = buttons(t(key));
  const target = which === 'first' ? found[0] : found.at(-1);
  if (target === undefined) throw new Error(t(key));
  fireEvent.click(target);
};
const field = (label: TextKey) => screen.getByLabelText<HTMLInputElement>(t(label));
const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: new RegExp(`^${t(key)}`) }));
const calls = () => writes.map((w) => w.call);

const me = {
  companyId: 1,
  userId: 1,
  modules: ['Sales'],
  permissions: [
    'Sales.Quote.Edit',
    'Sales.Order.Edit',
    'Sales.Order.Confirm',
    'Sales.Order.CloseLine',
    'Sales.Order.Cancel',
    'Sales.DeliveryNote.Generate',
    'Sales.DeliveryOrder.Generate',
    'Sales.Proforma.View',
    'Sales.Approval.Value',
  ],
};
const reason = (id: number, reasonKind: number) => ({ id, code: `M${String(id)}`, name: `Motiv ${String(id)}`, isActive: true, reasonKind });
const reasons = [reason(1, 1), reason(2, 2), reason(7, 7), reason(6, 6)];
const pricing = {
  exceptions: [{ lineNo: 1, kind: 1, value: '12', limit: '10', requiredLevel: 1 }],
  discounts: [],
  lines: [],
  canViewCost: false,
  state: { priceApprovalLevel: 1, rowVersion: 'P1' },
};
const schedule = { id: 51, scheduleNo: 1, requestedDate: '2026-12-30', qty: '10', promisedDate: null, isPromiseManual: false, isInReservationHorizon: true };
const line = (id: number, patch: object = {}) => ({
  id,
  lineNo: id,
  kind: 1,
  itemId: 100 + id,
  itemVariantId: 200 + id,
  variantCode: `ART${String(id)}`,
  variantName: 'Articol',
  isStockable: true,
  description: null,
  uomId: 1,
  uomCode: 'BUC',
  qty: '10',
  qtyBase: '10',
  closedQtyBase: '0',
  openQtyBase: '10',
  draftDeliveryQtyBase: '0',
  preparingQtyBase: '0',
  unitPrice: '5',
  listPrice: '5',
  manualDiscountPct: null,
  netAmount: '50',
  alternativeGroup: null,
  isPrincipal: true,
  isOptional: false,
  isAccepted: null,
  acceptedQty: null,
  warehouseId: null,
  schedules: [schedule],
  ...patch,
});
const header = (id: number, patch: object = {}) => ({
  id,
  number: id,
  docDate: '2026-12-20',
  status: 1,
  kind: 1,
  revision: 0,
  partnerId: 3,
  partnerName: 'Client',
  currencyCode: 'RON',
  netAmount: '100',
  vatAmount: '21',
  totalAmount: '121',
  totalAmountRon: '121',
  maxNetAmount: '100',
  advancePct: '0',
  advanceAmount: '0',
  paymentTermDays: 30,
  reservationPriority: 5,
  transactionCode: 'CV',
  tentativeReserve: false,
  rowVersion: `V${String(id)}`,
  ...patch,
});
const byId =
  (build: (id: number) => unknown) =>
  ({ params }: { params: { path: { id: number } } }) =>
    build(params.path.id);
const document = (patch: object = {}) => byId((id) => ({ header: header(id, patch), lines: [line(1), line(2)], sends: [] }));
const base = {
  '/api/core/me': me,
  '/api/core/document-generation/transactions': [{ id: 11, code: 'AV-CV', isDefault: true }],
  '/api/sales/nomenclatures/{kind}': reasons,
  '/api/sales/quotes/{id}/pricing': pricing,
  '/api/sales/orders/{id}/pricing': pricing,
};
const show = (element: ReactElement, path: string, at: string, reads: object, answers: object = {}) =>
  showScreen(element, { reads: { ...base, ...reads }, writes: answers as Readonly<Record<string, unknown>>, path, at });

/** Împărțirea propusă a livrării 51, pe care `splitPromise` o dă oricărei linii. */
const splitPromise = {
  hasStockData: true,
  promiseHorizonDays: 60,
  pickLeadDays: 1,
  schedules: [
    {
      scheduleId: 51,
      requestedDate: '2026-12-30',
      qty: '10',
      availableQty: '4',
      shortQty: '6',
      coveredOn: '2027-01-05',
      promisedDate: null,
      promiseRiskDate: null,
      split: [
        { date: '2026-12-30', qty: '4' },
        { date: '2027-01-05', qty: '6' },
      ],
    },
  ],
};
const showQuote = (patch: object, answers?: object) =>
  show(<QuotePage />, '/vanzari/oferte/:id', '/vanzari/oferte/5', { '/api/sales/quotes/{id}': document(patch) }, answers);
const showOrder = (patch: object, reads: object = {}, answers?: object) =>
  show(<SalesOrderPage />, '/vanzari/comenzi/:id', '/vanzari/comenzi/8', { '/api/sales/orders/{id}': document(patch), ...reads }, answers);

describe('formularul ofertei și al comenzii', () => {
  it('documentul nou: clientul ales e o modificare; „Anulează” nu întreabă', async () => {
    const { router } = show(<NewSalesOrderPage />, '/vanzari/comenzi/nou', '/vanzari/comenzi/nou', {});
    await screen.findByLabelText('partener');
    await expectClean();
    type(screen.getByLabelText('partener'), '3');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: t('common.cancel') }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/comenzi'));
    noQuestion();
  });

  it('revizia: motivul și „recalculează” sunt păzite, iar salvarea duce la fișă fără întrebare', async () => {
    const { router } = show(<ReviseQuotePage />, '/vanzari/oferte/:id/revizie', '/vanzari/oferte/5/revizie', {
      '/api/sales/quotes/{id}': document({ status: 6 }),
    });
    const recalculate = await screen.findByLabelText(new RegExp(t('sales.quote.recalculate')));
    await expectClean();
    fireEvent.click(recalculate);
    await expectDirty();
    fireEvent.click(recalculate);
    await expectClean();
    type(screen.getByLabelText(new RegExp(t('sales.doc.reviseReason'))), 'Preț nou');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getByRole('button', { name: t('sales.doc.saveRevision') }));
    });
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/oferte/5'));
    noQuestion();
  });
});

describe('numărul liniei în refuz (R260)', () => {
  /** După ștergerea primei linii, cea rămasă își păstrează numărul 2, iar cea nouă e a doua în tabel. */
  const lines = [line(2), line(3, { lineNo: null })];
  const refused = refusedRow({
    'order.lines[0].qty': 'Linia 1: Cantitatea: mai mare decât 0.',
    'order.lines[1].qty': 'Linia 2: Cantitatea: de completat.',
  });

  it('la revizie, linia salvată are numărul ei din coloana „#”, iar cea nouă poziția din tabel', async () => {
    show(
      <ReviseSalesOrderPage />,
      '/vanzari/comenzi/:id/revizie',
      '/vanzari/comenzi/8/revizie',
      { '/api/sales/orders/{id}': byId((id) => ({ header: header(id, { status: 3 }), lines, sends: [] })) },
      { '/api/sales/orders/{id}/revise': refused },
    );
    type(await screen.findByLabelText(new RegExp(t('sales.doc.reviseReason'))), 'Cantități noi');
    fireEvent.click(screen.getByRole('button', { name: t('sales.doc.saveRevision') }));
    expect(await screen.findByText('Linia 2: Cantitatea: mai mare decât 0. · Linia 2: Cantitatea: de completat.')).toBeInTheDocument();
  });

  it('la împărțirea livrării, numărul liniei din comandă', async () => {
    show(
      <SalesOrderPage />,
      '/vanzari/comenzi/:id',
      '/vanzari/comenzi/8',
      {
        '/api/sales/orders/{id}': byId((id) => ({ header: header(id, { status: 3 }), lines: [line(4)], sends: [] })),
        '/api/sales/orders/{id}/lines/{lineId}/promise': splitPromise,
      },
      { '/api/sales/orders/{id}/revise': refusedRow({ 'order.lines[0].schedules[1].qty': 'Linia 1, rândul 2: Cantitatea: mai mare decât 0.' }) },
    );
    await screen.findByRole('tab', { name: new RegExp(`^${t('sales.doc.tab.promise')}`) });
    openTab('sales.doc.tab.promise');
    fireEvent.click(await screen.findByRole('button', { name: t('sales.order.promise.applySplit') }));
    expect(await screen.findByText('Linia 4, rândul 2: Cantitatea: mai mare decât 0.')).toBeInTheDocument();
  });

  it('la acceptarea ofertei, articolul: formularul nu arată numere de linie', async () => {
    showQuote({ status: 6 }, { '/api/sales/quotes/{id}/accept': refusedRow({ 'lines[1].acceptedQty': 'Linia 2: Cantitatea: mai mare decât 0.' }) });
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    press('sales.quote.accept');
    await screen.findByLabelText(t('sales.quote.acceptedBy'));
    press('sales.quote.acceptOnly');
    expect(await screen.findByText('ART2: Cantitatea: mai mare decât 0.')).toBeInTheDocument();
  });
});

describe('fișa ofertei', () => {
  const quoteDown = {
    '/api/sales/quotes/{id}': () => {
      throw new Error('Fără rețea');
    },
  };

  it('după trimiterea la aprobare nerecitită, justificarea scrisă rămâne la recitirea reușită; ștergerea pleacă cu versiunea nouă', async () => {
    const { client } = showQuote({ status: 1, number: null });
    await screen.findByRole('button', { name: t('sales.quote.submit') });
    openTab('sales.doc.tab.pricing');
    await screen.findByLabelText(t('field.notes'));
    changeReads(quoteDown);
    press('sales.quote.submit');
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    type(field('field.notes'), 'Client vechi');
    changeReads({ '/api/sales/quotes/{id}': document({ status: 1, number: null, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(field('field.notes').value).toBe('Client vechi');
    await expectDirty();
    press('sales.px.saveJustify');
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'V5' }, { note: 'Client vechi', rowVersion: 'B' }]));
  });

  it('ștergerea după trimiterea la aprobare nerecitită pleacă cu versiunea întoarsă de ea', async () => {
    showQuote({ status: 1, number: null });
    await screen.findByRole('button', { name: t('sales.quote.submit') });
    changeReads(quoteDown);
    press('sales.quote.submit');
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    press('sales.doc.delete');
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/quotes/{id}/delete', body: { rowVersion: 'NOU' } }));
  });

  it('acceptarea nerecitită: pierderea ofertei pleacă cu versiunea întoarsă de ea', async () => {
    showQuote({ status: 6 });
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    changeReads(quoteDown);
    press('sales.quote.acceptOnly');
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(screen.queryByRole('heading', { name: t('sales.quote.acceptTitle') })).toBeNull());
    press('sales.quote.lost');
    await screen.findByRole('option', { name: /Motiv 1/ });
    type(screen.getByLabelText(new RegExp(t('sales.quote.lostReason'))), '1');
    press('sales.quote.lost', 'last');
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'V5' }, { rowVersion: 'NOU' }]));
  });

  const accept = async () => {
    press('sales.quote.accept');
    await screen.findByRole('heading', { name: t('sales.quote.acceptTitle') });
  };

  it('acceptarea: cantitatea, bifa și persoana sunt păzite până la salvare', async () => {
    showQuote({ status: 6 });
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    await expectClean();
    const [tick] = screen.getAllByLabelText(t('sales.quote.acceptCol'));
    if (tick === undefined) throw new Error('bifa');
    fireEvent.click(tick);
    await expectDirty();
    fireEvent.click(tick);
    await expectClean();
    type(field('sales.quote.acceptedBy'), 'Ion');
    await expectSaveCycle(() => press('sales.quote.acceptOnly'));
    expect(screen.queryByRole('heading', { name: t('sales.quote.acceptTitle') })).toBeNull();
  });

  it('acceptarea cu comandă duce la comandă fără întrebare', async () => {
    const { router } = showQuote({ status: 6 });
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    type(field('sales.order.customerRef'), 'REF-1');
    await expectSaveCycle(() => press('sales.quote.acceptAndOrder'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/comenzi/900'));
    noQuestion();
  });

  it('oferta acceptată, dar comanda nu: se reia numai comanda, cu aceeași referință', async () => {
    showQuote(
      { status: 6 },
      {
        '/api/sales/orders/from-quote': () => {
          throw new Error('Comanda nu s-a creat.');
        },
      },
    );
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    type(field('sales.order.customerRef'), 'REF-1');
    changeReads({ '/api/sales/quotes/{id}': document({ status: 7, rowVersion: 'V7' }) });
    press('sales.quote.acceptAndOrder');
    await waitFor(() => expect(screen.queryByRole('heading', { name: t('sales.quote.acceptTitle') })).toBeNull());
    expect(field('sales.order.customerRef').value).toBe('REF-1');
    await waitFor(() => expect(notify).toHaveBeenCalledWith('Comanda nu s-a creat.', 'error'));
    await expectClean();
    press('sales.quote.toOrder', 'last');
    await waitFor(() => expect(calls().filter((c) => c === 'POST /api/sales/orders/from-quote')).toHaveLength(2));
    expect(calls().filter((c) => c === 'POST /api/sales/quotes/{id}/accept')).toHaveLength(1);
  });

  it('oferta acceptată, comanda necreată și recitirea eșuată: pierderea ofertei pleacă cu versiunea întoarsă de acceptare', async () => {
    showQuote(
      { status: 6 },
      {
        '/api/sales/orders/from-quote': () => {
          throw new Error('Comanda nu s-a creat.');
        },
      },
    );
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    changeReads(quoteDown);
    press('sales.quote.acceptAndOrder');
    await waitFor(() => expect(notify).toHaveBeenCalledWith('Comanda nu s-a creat.', 'error'));
    await waitFor(() => expect(buttons(t('sales.quote.lost'))[0]).toBeEnabled());
    press('sales.quote.lost');
    await screen.findByRole('option', { name: /Motiv 1/ });
    type(screen.getByLabelText(new RegExp(t('sales.quote.lostReason'))), '1');
    press('sales.quote.lost', 'last');
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/quotes/{id}/lost', body: { rowVersion: 'NOU' } }));
  });

  it('comanda din oferta acceptată: referința e păzită, iar salvarea duce la comandă', async () => {
    const { router } = showQuote({ status: 7 });
    await screen.findByRole('button', { name: t('sales.quote.toOrder') });
    press('sales.quote.toOrder');
    await expectClean();
    type(field('sales.order.customerRef'), 'REF-2');
    await expectSaveCycle(() => press('sales.quote.toOrder', 'last'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/comenzi/900'));
    noQuestion();
  });

  it('altă acțiune întreabă cât un formular e început; aceeași acțiune nu face nimic', async () => {
    showQuote({ status: 6 });
    await screen.findByRole('button', { name: t('sales.quote.accept') });
    await accept();
    type(field('sales.quote.acceptedBy'), 'Ion');
    press('sales.quote.accept');
    noQuestion();
    press('sales.quote.lost');
    await answerLeave(false);
    expect(field('sales.quote.acceptedBy').value).toBe('Ion');
    press('sales.quote.lost');
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByLabelText(t('sales.quote.acceptedBy'))).toBeNull());
    expect(screen.getByLabelText(new RegExp(t('sales.quote.lostReason')))).toBeTruthy();
    await expectClean();
  });

  it('trimiterea la aprobare și ștergerea întreabă cât justificarea prețului e începută', async () => {
    showQuote({ status: 1, number: null });
    await screen.findByRole('button', { name: t('sales.quote.submit') });
    openTab('sales.doc.tab.pricing');
    type(await screen.findByLabelText(t('field.notes')), 'Client vechi');
    await expectDirty();
    press('sales.quote.submit');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(field('field.notes').value).toBe('Client vechi');
    press('sales.quote.submit');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/quotes/{id}/submit']));
    await waitFor(() => expect(field('field.notes').value).toBe(''));
    await expectClean();
    type(field('field.notes'), 'Client vechi');
    press('sales.doc.delete');
    await answerLeave(false);
    expect(calls()).toHaveLength(1);
    press('sales.doc.delete');
    await answerLeave(true);
    await waitFor(() => expect(calls().at(-1)).toBe('POST /api/sales/quotes/{id}/delete'));
  });

  it('oferta din altă adresă nu preia formularul celei dinainte', async () => {
    const { router } = showQuote({ status: 6 });
    const heading = (id: number) => screen.findByRole('heading', { name: t('sales.quote.heading', { number: `OV ${String(id)}` }) });
    await heading(5);
    // Ambele oferte sunt deja citite: fișa se schimbă fără ecranul de încărcare dintre ele.
    await router.navigate('/vanzari/oferte/6');
    await heading(6);
    await router.navigate('/vanzari/oferte/5');
    await heading(5);
    await accept();
    type(field('sales.quote.acceptedBy'), 'Ion');
    await expectDirty();
    void router.navigate('/vanzari/oferte/6');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/oferte/6'));
    await waitFor(() => expect(screen.queryByLabelText(t('sales.quote.acceptedBy'))).toBeNull());
    await expectClean();
  });
});

describe('fila Prețuri', () => {
  it('motivul și nota rămân la schimbarea filelor și sunt păzite până la salvare', async () => {
    showQuote({ status: 1 });
    await screen.findByRole('button', { name: t('sales.quote.submit') });
    openTab('sales.doc.tab.pricing');
    const note = await screen.findByLabelText(t('field.notes'));
    await expectClean();
    type(note, 'Client vechi');
    openTab('sales.doc.tab.lines');
    noQuestion();
    openTab('sales.doc.tab.pricing');
    expect(field('field.notes').value).toBe('Client vechi');
    await expectSaveCycle(() => press('sales.px.saveJustify'));
    expect(field('field.notes').value).toBe('');
  });

  it('recitirea eșuată păstrează justificarea începută, iar ce se scrie după salvare e tot păzit', async () => {
    const { client } = showOrder({ status: 1 });
    await screen.findByRole('tab', { name: t('sales.doc.tab.pricing') });
    openTab('sales.doc.tab.pricing');
    type(await screen.findByLabelText(t('field.notes')), 'Client vechi');
    changeReads({
      '/api/sales/orders/{id}/pricing': () => {
        throw new Error('Fără rețea');
      },
    });
    await client.invalidateQueries();
    expect(field('field.notes').value).toBe('Client vechi');
    await expectSaveCycle(() => press('sales.px.saveJustify'));
    type(field('field.notes'), 'Altă notă');
    await expectDirty();
  });

  it('cererea de aprobare a proformei întreabă cât justificarea e începută', async () => {
    showScreen(<DraftPriceApproval kind="proforma" id={4} partnerId={7} isDraft canEdit sheetRound={0} version="A" tracked={(work) => work} />, {
      reads: { ...base, '/api/sales/proformas/{id}/pricing': pricing },
    });
    type(await screen.findByLabelText(t('field.notes')), 'Client vechi');
    press('sales.px.request');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(field('field.notes').value).toBe('Client vechi');
    press('sales.px.request');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/proformas/{id}/price-approval']));
    expect(field('field.notes').value).toBe('');
    await expectClean();
  });
});

describe('fișa comenzii', () => {
  it('a doua închidere de rest, cu recitirea eșuată, pleacă cu versiunea întoarsă de prima; motivul rămâne la recitire', async () => {
    const { client } = showOrder({ status: 3 });
    await screen.findAllByRole('button', { name: t('sales.order.closeLine') });
    const [first, second] = buttons(t('sales.order.closeLine')).filter((x) => x.closest('table') !== null);
    changeReads({
      '/api/sales/orders/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    const close = async (line: HTMLElement | undefined) => {
      fireEvent.click(line as HTMLElement);
      await screen.findByRole('option', { name: /M2/ });
      type(screen.getByLabelText(new RegExp(t('sales.order.closeLineReason'))), '2');
    };
    // Al doilea buton cu acest text e al formularului, între cel al fișei și cele ale rândurilor.
    const send = () => fireEvent.click(buttons(t('sales.order.closeRest'))[1] as HTMLElement);
    await close(first);
    send();
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(screen.queryByLabelText(new RegExp(t('sales.order.closeLineReason')))).toBeNull());
    await close(second);
    send();
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'V8' }, { rowVersion: 'NOU' }]));
    await waitFor(() => expect(screen.queryByLabelText(new RegExp(t('sales.order.closeLineReason')))).toBeNull());
    await close(second);
    changeReads({ '/api/sales/orders/{id}': document({ status: 3, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.getByLabelText(new RegExp(t('sales.order.closeLineReason')))).toHaveValue('2');
    await expectDirty();
  });

  it('comanda din altă adresă nu preia formularul celei dinainte', async () => {
    const { router } = showOrder({ status: 3 });
    const heading = (id: number) => screen.findByRole('heading', { name: t('sales.order.heading', { number: `CV ${String(id)}` }) });
    await heading(8);
    await router.navigate('/vanzari/comenzi/9');
    await heading(9);
    await router.navigate('/vanzari/comenzi/8');
    await heading(8);
    await startCancel();
    void router.navigate('/vanzari/comenzi/9');
    await answerLeave(true);
    await heading(9);
    await waitFor(() => expect(screen.queryByLabelText(t('field.notes'))).toBeNull());
    await expectClean();
  });

  const startCancel = async () => {
    await screen.findByRole('button', { name: t('sales.doc.cancel') });
    press('sales.doc.cancel');
    type(screen.getByLabelText(t('field.notes')), 'Client falit');
    await expectDirty();
  };
  const kept = () => {
    expect(writes).toHaveLength(0);
    expect(field('field.notes').value).toBe('Client falit');
  };

  it('închiderea restului: alt rând întreabă, același rând nu face nimic; nu cere o notă care nu s-ar salva', async () => {
    showOrder({ status: 3 });
    await waitFor(() => expect(buttons(t('sales.order.closeLine'))).toHaveLength(3));
    // Primul buton cu acest text e al fișei (tot restul), următoarele sunt ale rândurilor.
    const [, first, second] = buttons(t('sales.order.closeLine'));
    if (first === undefined || second === undefined) throw new Error('rânduri');
    fireEvent.click(first);
    const select = () => screen.getByLabelText<HTMLSelectElement>(new RegExp(t('sales.order.closeLineReason')));
    expect(screen.queryByLabelText(t('field.notes'))).toBeNull();
    await screen.findByRole('option', { name: /Motiv 2/ });
    type(select(), '2');
    await expectDirty();
    fireEvent.click(first);
    noQuestion();
    fireEvent.click(second);
    await answerLeave(false);
    expect(select().value).toBe('2');
    fireEvent.click(second);
    await answerLeave(true);
    await waitFor(() => expect(select().value).toBe(''));
    await expectClean();
    type(select(), '2');
    // Al doilea buton cu acest text e al formularului, între cel al fișei și cele ale rândurilor.
    await expectSaveCycle(() => {
      fireEvent.click(buttons(t('sales.order.closeRest'))[1] ?? first);
    });
    expect(writes.at(-1)?.body).toMatchObject({ lineIds: [2], reasonId: 2 });
  });

  it('decizia aprobării întreabă cât anularea e începută', async () => {
    showOrder({ status: 2 }, { '/api/sales/approvals/context': { authorHasRule: false, extraDays: 0, approverRoles: [] } });
    await startCancel();
    type(screen.getByLabelText(t('sales.appr.comment')), 'Preț prea mic');
    for (const key of ['sales.appr.approve', 'sales.appr.reject'] as const) {
      press(key);
      await answerLeave(false);
      kept();
    }
    press('sales.appr.approve');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/approvals/decide']));
    expect(writes[0]?.body).toMatchObject({ approve: true, comment: 'Preț prea mic', rowVersion: 'V8' });
  });

  it('ștergerea ciornei, după „Renunț”, duce la listă fără a doua întrebare', async () => {
    const { gate, open } = held();
    const { router } = showOrder({ status: 1, number: null }, {}, { '/api/sales/orders/{id}/delete': () => gate });
    await screen.findByRole('button', { name: t('sales.doc.delete') });
    openTab('sales.doc.tab.pricing');
    type(await screen.findByLabelText(t('field.notes')), 'Client vechi');
    await expectDirty();
    press('sales.doc.delete');
    await answerLeave(true);
    await expectLockedUntil(open);
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/comenzi'));
    noQuestion();
  });

  it('redeschiderea unei linii întreabă cât anularea e începută', async () => {
    showOrder({ status: 3 }, { '/api/sales/orders/{id}': byId((id) => ({ header: header(id, { status: 3 }), lines: [line(1, { closedQtyBase: '4' })] })) });
    await startCancel();
    press('sales.order.reopenLine');
    await answerLeave(false);
    kept();
    press('sales.order.reopenLine');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/orders/{id}/reopen-line']));
    await expectClean();
  });

  it('avizul și dispoziția din comandă întreabă cât anularea e începută', async () => {
    showOrder({ status: 3 });
    await startCancel();
    for (const key of ['sales.order.newNote', 'sales.order.newDeliveryOrder'] as const) {
      press(key);
      await answerLeave(false);
      kept();
    }
    press('sales.order.newNote');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/delivery-notes/generate']));
  });

  it('împărțirea livrării întreabă cât anularea e începută', async () => {
    showOrder({ status: 3 }, { '/api/sales/orders/{id}/lines/{lineId}/promise': splitPromise });
    await startCancel();
    openTab('sales.doc.tab.promise');
    await screen.findByRole('button', { name: t('sales.order.promise.applySplit') });
    press('sales.order.promise.applySplit');
    await answerLeave(false);
    kept();
    press('sales.order.promise.applySplit');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/orders/{id}/revise']));
    await expectClean();
  });

  it.each([
    { status: 3, applied: 'POST /api/sales/orders/{id}/revise', next: 'sales.doc.cancel', call: 'POST /api/sales/orders/{id}/cancel' },
    { status: 1, applied: 'PUT /api/sales/orders/{id}', next: 'sales.doc.delete', call: 'POST /api/sales/orders/{id}/delete' },
  ] as const)('după împărțirea nerecitită (starea $status), acțiunea următoare pleacă cu versiunea întoarsă de ea', async ({ status, applied, next, call }) => {
    showOrder({ status, number: status === 1 ? null : 'CC-8' }, { '/api/sales/orders/{id}/lines/{lineId}/promise': splitPromise });
    await screen.findByRole('button', { name: t(next) });
    openTab('sales.doc.tab.promise');
    await screen.findByRole('button', { name: t('sales.order.promise.applySplit') });
    changeReads({
      '/api/sales/orders/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    press('sales.order.promise.applySplit');
    await waitFor(() => expect(calls()).toEqual([applied]));
    expect(writes[0]?.body).toMatchObject(status === 3 ? { order: { rowVersion: 'V8' } } : { rowVersion: 'V8' });
    await waitFor(() => expect(buttons(t(next))[0]).toBeEnabled());
    press(next);
    if (next === 'sales.doc.cancel') {
      await screen.findByRole('option', { name: /Motiv 7/ });
      type(screen.getByLabelText(new RegExp(t('sales.doc.cancelReason'))), '7');
      press(next, 'last');
    }
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call, body: { rowVersion: 'NOU' } }));
  });

  it('anularea eșuată păstrează ce s-a scris', async () => {
    showOrder({ status: 3 });
    await startCancel();
    await screen.findByRole('option', { name: /Motiv 7/ });
    type(screen.getByLabelText(new RegExp(t('sales.doc.cancelReason'))), '7');
    await expectSaveCycle(() => press('sales.doc.cancel', 'last'));
    failWrites(false);
  });
});
