import { act, fireEvent, screen, waitFor } from '@testing-library/react';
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
import { OrderConfirmationPage } from './OrderConfirmationPage';
import { EditOrderPage, NewOrderPage } from './OrderEditPage';
import { OrderPage } from './OrderPage';
import { OrderRevisionsPage } from './OrderRevisionsPage';
import { OrderSendPage } from './OrderSendPage';

// Comanda la furnizor și ecranele ei nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-6).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('./UomSelect', () => ({ UomSelect: () => null, UomReadError: () => null }));
vi.mock('../inventory/LotPickers', () => ({
  VariantPicker: () => null,
  PartnerPicker: ({ value, onChange }: { readonly value: { id: number } | undefined; readonly onChange: (v: { id: number; name: string }) => void }) => (
    <input aria-label="partener" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), name: e.target.value })} />
  ),
}));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const buttons = (key: TextKey) => screen.getAllByRole('button', { name: t(key) });
/** Butonul cu acest text; `last` = cel din formularul deschis, când și acțiunea fișei se numește la fel. */
const press = (key: TextKey, which: 'first' | 'last' = 'first') => {
  const found = buttons(key);
  fireEvent.click((which === 'first' ? found[0] : found.at(-1)) as HTMLElement);
};
const field = (key: TextKey) => screen.getByLabelText<HTMLInputElement>(t(key));
const calls = () => writes.map((w) => w.call);
const saves = () => writes.filter((w) => !/preview|proposals/.test(w.call));
const notified = (key: TextKey) => waitFor(() => expect(notify).toHaveBeenCalledWith(t(key)));

const schedule = (id: number, seq: number, patch: object = {}) => ({
  id,
  seq,
  requestedDate: '2027-01-10',
  qty: '10',
  confirmedDate: null,
  confirmedQty: null,
  expectedDate: '2027-01-10',
  isOpen: true,
  receivedQty: '0',
  ...patch,
});
const line = (lineNumber: number, patch: object = {}) => ({
  id: 10 + lineNumber,
  lineNumber,
  itemVariantId: 200 + lineNumber,
  variantCode: `ART${String(lineNumber)}`,
  variantName: 'Articol',
  uomId: 1,
  uomCode: 'BUC',
  qty: '10',
  qtyBase: '10',
  unitPrice: '5',
  discountPct: '0',
  priceSource: 1,
  priceListLineId: null,
  proposedUnitPrice: null,
  priceReason: null,
  vatRateId: 1,
  vatPercent: '21',
  netAmount: '50',
  supplierItemCode: null,
  costCenterId: null,
  projectId: null,
  confirmedUnitPrice: null,
  confirmationState: 0,
  isClosed: false,
  receivedQty: '0',
  invoicedQty: '0',
  closedQty: '0',
  schedules: [schedule(100 + lineNumber, 1)],
  ...patch,
});
const header = (patch: object = {}) => ({
  id: 5,
  number: 'CF 5',
  docDate: '2026-12-20',
  transactionTypeId: 1,
  transactionCode: 'CF-MAN',
  partnerId: 3,
  partnerName: 'Furnizor',
  buyerUserId: 1,
  buyerName: 'Ion',
  currencyCode: 'RON',
  paymentTermDays: 30,
  advancePct: '0',
  incoterm: null,
  deliveryWarehouseId: null,
  requestedDate: '2027-01-10',
  deliveryDate: '2027-01-10',
  supplierEmail: 'f@exemplu.ro',
  language: 'ro',
  noteToSupplier: null,
  internalNote: null,
  status: 6,
  revision: 0,
  confirmationRequired: false,
  supplierConfirmationRef: null,
  netAmount: '100',
  vatAmount: '21',
  totalAmount: '121',
  netAmountRon: '100',
  approvedNetAmountRon: null,
  requiredLevel: 1,
  currentLevel: 1,
  sentAt: null,
  cancelReason: null,
  rowVersion: 'V5',
  ...patch,
});
const order = (patch: object = {}, lines: readonly object[] = [line(1), line(2)]) => ({ header: header(patch), lines, approvals: [] });
const ORDER = '/api/purchasing/orders/{id}';
const orderDown = {
  [ORDER]: () => {
    throw new Error('Fără rețea');
  },
};
const base = {
  '/api/core/me': {
    companyId: 1,
    userId: 1,
    modules: ['Purchasing'],
    permissions: ['Purch.Order.Manage', 'Purch.Order.Cancel', 'Purch.Order.Send'],
  },
  '/api/core/partners/{id}': { id: 3, address: 'Str. 1', city: 'Cluj', countyCode: 'CJ', countryCode: 'RO' },
  '/api/purchasing/orders/{id}/approval-plan': { steps: [] },
  '/api/core/document-links/trail': { links: [] },
  '/api/purchasing/supplier-terms/{partnerId}': { currencyCode: 'RON', paymentTermDays: 30, leadTimeDays: 5, orderEmail: 'f@exemplu.ro', partnerEmail: null },
  '/api/purchasing/approvals/pending': [{ documentType: 'PurchaseOrder', documentId: 5 }],
};
const show = (element: ReactElement, suffix: string, data: unknown, answers: Readonly<Record<string, unknown>> = {}) =>
  showScreen(element, { reads: { ...base, [ORDER]: data }, writes: answers, path: `/achizitii/comenzi/:id${suffix}`, at: `/achizitii/comenzi/5${suffix}` });

describe('fișa comenzii', () => {
  const showOrder = (data: unknown = order(), answers?: Readonly<Record<string, unknown>>) => show(<OrderPage />, '', data, answers);
  // „Închide restul” se numește și butonul fișei, și cel al fiecărei linii, și cel care trimite formularul.
  const closeRest = (where: string) => [...document.querySelectorAll<HTMLElement>(where)].filter((b) => b.textContent === t('purch.order.act.closeRest'));
  const openRest = () => fireEvent.click(closeRest('.order-head > .actions button')[0] as HTMLElement);
  const openLine = (index: number) => fireEvent.click(closeRest('tbody .link-button')[index] as HTMLElement);
  const sendForm = () => {
    fireEvent.click(closeRest('.reason-form button')[0] as HTMLElement);
  };
  const closeAll = async () => {
    await waitFor(() => expect(closeRest('.order-head > .actions button')).toHaveLength(1));
    openRest();
    return field('purch.order.reason.closeAll');
  };
  const fault = () => screen.getByRole('checkbox', { name: t('purch.order.closeFault') });

  it('închiderea restului: motivul și vina furnizorului sunt păzite până la salvare', async () => {
    showOrder();
    await closeAll();
    await expectClean();
    fireEvent.click(fault());
    await expectDirty();
    fireEvent.click(fault());
    await expectClean();
    type(field('purch.order.reason.closeAll'), 'Nu mai livrează');
    await expectSaveCycle(() => sendForm());
    expect(screen.queryByLabelText(t('purch.order.reason.closeAll'))).toBeNull();
    expect(writes.at(-1)).toMatchObject({
      call: 'POST /api/purchasing/orders/{id}/close',
      body: { lineId: null, reason: 'Nu mai livrează', supplierFault: true },
    });
  });

  it('altă linie sau altă acțiune peste închiderea începută întreabă; aceeași acțiune nu face nimic', async () => {
    showOrder();
    type(await closeAll(), 'Rest');
    await expectDirty();
    openRest();
    noQuestion();
    expect(field('purch.order.reason.closeAll')).toHaveValue('Rest');
    openLine(1);
    await answerLeave(false);
    expect(field('purch.order.reason.closeAll')).toHaveValue('Rest');
    openLine(1);
    await answerLeave(true);
    expect(await screen.findByLabelText(t('purch.order.reason.closeLine'))).toHaveValue('');
    await expectClean();
    type(field('purch.order.reason.closeLine'), 'Linia 2');
    openLine(0);
    await answerLeave(true);
    expect(field('purch.order.reason.closeLine')).toHaveValue('');
    type(field('purch.order.reason.closeLine'), 'Linia 1');
    sendForm();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ lineId: 11, reason: 'Linia 1' }));
  });

  it('schimbarea filei nu întreabă și nu pierde închiderea începută, nici după o recitire', async () => {
    const { client } = showOrder();
    type(await closeAll(), 'Rest');
    for (const tab of ['deliveries', 'trail', 'lines'] as const) {
      const button = screen.getByRole('tab', { name: new RegExp(`^${t(`purch.order.tab.${tab}`)}`) });
      fireEvent.click(button);
      expect(button).toHaveAttribute('aria-selected', 'true');
      noQuestion();
      await rereadAll(client);
      expect(button).toHaveAttribute('aria-selected', 'true');
      expect(field('purch.order.reason.closeAll')).toHaveValue('Rest');
    }
    await expectDirty();
  });

  it('„Anulează” al formularului nu întreabă', async () => {
    showOrder();
    type(await closeAll(), 'Rest');
    await expectDirty();
    press('common.cancel');
    await expectClean();
    noQuestion();
  });

  it('redeschiderea unei linii peste închiderea începută întreabă: „Rămân” nu trimite nimic, „Renunț” golește și continuă', async () => {
    showOrder(order({}, [line(1), line(2, { isClosed: true })]));
    type(await closeAll(), 'Rest');
    press('purch.order.act.reopen');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(field('purch.order.reason.closeAll')).toHaveValue('Rest');
    failWrites(true);
    press('purch.order.act.reopen');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/purchasing/orders/{id}/lines/{lineId}/reopen']));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(screen.queryByLabelText(t('purch.order.reason.closeAll'))).toBeNull();
    await expectClean();
  });

  it('trimiterea la aprobare și ștergerea unei ciorne fără număr; ștergerea duce la listă', async () => {
    const { router } = showOrder(order({ status: 1, number: null }));
    fireEvent.click(await screen.findByRole('button', { name: t('purch.order.act.submit') }));
    await notified('purch.order.submitted');
    await waitFor(() => expect(buttons('purch.order.act.delete')[0]).toBeEnabled());
    press('purch.order.act.delete');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi'));
    expect(calls()).toEqual(['POST /api/purchasing/orders/{id}/submit', 'DELETE /api/purchasing/orders/{id}']);
    noQuestion();
  });

  it('retragerea și anularea au un singur câmp, deci nu întreabă; eșecul îl păstrează, reușita închide formularul', async () => {
    showOrder(order({ status: 2 }));
    fireEvent.click(await screen.findByRole('button', { name: t('purch.order.act.withdraw') }));
    type(field('purch.order.reason.optional'), 'Greșit');
    await expectClean();
    press('purch.order.act.cancel');
    noQuestion();
    type(field('purch.order.reason.cancel'), 'Dublură');
    failWrites(true);
    press('purch.order.act.cancel', 'last');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(field('purch.order.reason.cancel')).toHaveValue('Dublură');
    failWrites(false);
    press('purch.order.act.cancel', 'last');
    await notified('purch.order.cancelled');
    expect(screen.queryByLabelText(t('purch.order.reason.cancel'))).toBeNull();
  });

  it('comentariul aprobării rămâne la decizia eșuată și la altă acțiune; decizia reușită îl golește, chiar nerecitită', async () => {
    showOrder(order({ status: 2 }));
    type(await screen.findByLabelText(t('purch.order.comment')), 'Preț prea mare');
    await expectClean();
    failWrites(true);
    press('purch.order.act.reject');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(field('purch.order.comment')).toHaveValue('Preț prea mare');
    failWrites(false);
    press('purch.order.act.withdraw');
    press('purch.order.act.withdraw', 'last');
    await notified('purch.order.withdrawn');
    expect(field('purch.order.comment')).toHaveValue('Preț prea mare');
    changeReads(orderDown);
    await waitFor(() => expect(buttons('purch.order.act.reject')[0]).toBeEnabled());
    press('purch.order.act.reject');
    await notified('purch.order.decided.3');
    expect(writes.at(-1)?.body).toMatchObject({ decision: 3, comment: 'Preț prea mare' });
    expect(field('purch.order.comment')).toHaveValue('');
  });

  it('când un coleg schimbă starea, formularul acțiunii care nu se mai poate face dispare, cu tot cu modificări', async () => {
    const { client } = showOrder();
    type(await closeAll(), 'Rest');
    await expectDirty();
    changeReads({ [ORDER]: order({ status: 9, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('purch.order.reason.closeAll'))).toBeNull();
    await expectClean();
    changeReads({ [ORDER]: order({ rowVersion: 'C' }) });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('purch.order.reason.closeAll'))).toBeNull();
  });

  it('linia recepționată între timp își închide formularul, iar recitirea fără schimbări păstrează ce s-a scris', async () => {
    const { client } = showOrder();
    await waitFor(() => expect(closeRest('tbody .link-button')).toHaveLength(2));
    openLine(0);
    type(field('purch.order.reason.closeLine'), 'Rest');
    changeReads({ [ORDER]: order({ rowVersion: 'B' }) });
    await rereadAll(client);
    expect(field('purch.order.reason.closeLine')).toHaveValue('Rest');
    changeReads({ [ORDER]: order({ rowVersion: 'C' }, [line(1, { receivedQty: '10' }), line(2)]) });
    await rereadAll(client);
    expect(screen.queryByLabelText(t('purch.order.reason.closeLine'))).toBeNull();
    await expectClean();
  });

  it('comentariul scris pentru aprobare nu reapare după ce comanda a trecut prin altă stare', async () => {
    const { client } = showOrder(order({ status: 2 }));
    type(await screen.findByLabelText(t('purch.order.comment')), 'Vechi');
    changeReads({ [ORDER]: order({ status: 1, rowVersion: 'B' }) });
    await rereadAll(client);
    changeReads({ [ORDER]: order({ status: 2, rowVersion: 'C' }) });
    await rereadAll(client);
    expect(field('purch.order.comment')).toHaveValue('');
  });

  it('drumul documentului se recitește după o acțiune, iar ecranul e blocat cât durează', async () => {
    const { gate, open } = held();
    let trails = 0;
    showScreen(<OrderPage />, {
      reads: {
        ...base,
        [ORDER]: order({ status: 2 }),
        '/api/core/document-links/trail': () => {
          trails += 1;
          return { links: [] };
        },
      },
      writes: { '/api/purchasing/approvals/decide': () => gate },
      path: '/achizitii/comenzi/:id',
      at: '/achizitii/comenzi/5',
    });
    fireEvent.click(await screen.findByRole('tab', { name: t('purch.order.tab.trail') }));
    await waitFor(() => expect(trails).toBe(1));
    fireEvent.click(await screen.findByRole('button', { name: t('purch.order.act.approve') }));
    await expectLockedUntil(open);
    expect(trails).toBe(2);
  });

  it('altă comandă deschisă din adresă începe fără formularul celei dinainte', async () => {
    const byId = ({ params }: { params: { path: { id: number } } }) => ({ ...order({ id: params.path.id, status: 2 }) });
    const { router, client } = showOrder(byId);
    fireEvent.click(await screen.findByRole('button', { name: t('purch.order.act.cancel') }));
    client.setQueryData(['purchasing', 'orders', 'detail', 6], order({ id: 6, status: 2 }));
    await act(() => router.navigate('/achizitii/comenzi/6'));
    expect(screen.queryByLabelText(t('purch.order.reason.cancel'))).toBeNull();
  });
});

describe('formularul comenzii', () => {
  const NOTE: TextKey = 'purch.order.edit.internalNote';
  const showEdit = (data: unknown = order({ status: 1 }), warnings: readonly string[] = []) =>
    show(<EditOrderPage />, '/editeaza', data, { [ORDER]: { id: 5, rowVersion: 'NOU', warnings } });

  it('comanda nouă: furnizorul ales e o modificare; „Anulează” duce la listă fără întrebare', async () => {
    const { router } = showScreen(<NewOrderPage />, { reads: base, path: '/achizitii/comenzi/nou' });
    await screen.findByLabelText('partener');
    await expectClean();
    type(screen.getByLabelText('partener'), '3');
    await expectDirty();
    press('common.cancel');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi'));
    noQuestion();
  });

  it('salvarea eșuată păstrează ce s-a scris; cea reușită duce la fișă fără întrebare, și când recitirea eșuează', async () => {
    const { router } = showEdit();
    type(await screen.findByLabelText(t(NOTE)), 'Notă');
    changeReads(orderDown);
    await expectSaveCycle(() => press('common.save'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    noQuestion();
    expect(saves().at(-1)?.body).toMatchObject({ id: 5, internalNote: 'Notă', rowVersion: 'V5' });
  });

  it('prețul ambiguu, părăsit cu tastatura, e arătat din nou la salvare, cu focusul întors în câmp', async () => {
    showEdit();
    const price = (await screen.findAllByLabelText(t('purch.order.edit.unitPrice')))[0] as HTMLElement;
    type(price, '1.500');
    press('common.save');
    await waitFor(() => expect(price).toHaveFocus());
    expect(notify).toHaveBeenCalledExactlyOnceWith('„1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.', 'error');
    expect(saves()).toEqual([]);
  });

  it('avertismentele serverului ajung în notificare', async () => {
    showEdit(undefined, ['Preț vechi']);
    type(await screen.findByLabelText(t(NOTE)), 'Notă');
    press('common.save');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(`${t('purch.order.edit.saved')} Preț vechi`));
  });

  it('plecarea cu modificări întreabă; „Anulează” nu', async () => {
    const { router } = showEdit();
    type(await screen.findByLabelText(t(NOTE)), 'Notă');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(field(NOTE)).toHaveValue('Notă');
    press('common.cancel');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    noQuestion();
  });

  it('un coleg schimbă comanda: ce s-a scris rămâne și pleacă cu versiunea de la deschidere, ca serverul să refuze', async () => {
    const { client } = showEdit();
    type(await screen.findByLabelText(t(NOTE)), 'A mea');
    changeReads({ [ORDER]: order({ status: 1, noteToSupplier: 'A colegului', rowVersion: 'B' }) });
    await rereadAll(client);
    expect(field(NOTE)).toHaveValue('A mea');
    await expectDirty();
    press('common.save');
    await waitFor(() => expect(saves().at(-1)?.body).toMatchObject({ internalNote: 'A mea', noteToSupplier: null, rowVersion: 'V5' }));
  });

  it('un coleg schimbă comanda sub formularul neatins: el ia valorile și versiunea nouă', async () => {
    const { client } = showEdit();
    await screen.findByLabelText(t(NOTE));
    changeReads({ [ORDER]: order({ status: 1, noteToSupplier: 'A colegului', rowVersion: 'B' }) });
    await rereadAll(client);
    expect(field('purch.order.noteToSupplier')).toHaveValue('A colegului');
    await expectClean();
    type(field(NOTE), 'A mea');
    await expectDirty();
    press('common.save');
    await waitFor(() => expect(saves().at(-1)?.body).toMatchObject({ internalNote: 'A mea', noteToSupplier: 'A colegului', rowVersion: 'B' }));
  });
});

describe('trimiterea comenzii', () => {
  it('eșecul se vede în pagină, reușita duce la fișă; „Anulează” nu întreabă', async () => {
    const { router } = show(<OrderSendPage />, '/trimite', order({ status: 5 }));
    await screen.findByRole('link', { name: t('common.cancel') });
    failWrites(true);
    press('purch.order.act.send');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/achizitii/comenzi/5/trimite');
    failWrites(false);
    press('purch.order.act.send');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    expect(notify).toHaveBeenCalledWith(t('purch.order.send.done', { number: 'CF 5' }));
    noQuestion();
  });
});

describe('confirmarea furnizorului', () => {
  const REF: TextKey = 'purch.order.confirm.supplierRef';
  const QTY: TextKey = 'purch.order.confirm.confirmedQty';
  const showConfirm = (data: unknown = order(), answers?: Readonly<Record<string, unknown>>) => show(<OrderConfirmationPage />, '/confirmare', data, answers);
  const qty = (index: number) => screen.getAllByLabelText<HTMLInputElement>(t(QTY))[index] as HTMLInputElement;
  const decision = () => field('purch.order.confirm.qtyDecision');
  const saveButton = () => buttons('purch.order.confirm.save')[0];

  it('valorile și decizia sunt păzite până la salvare, care duce la fișă fără întrebare', async () => {
    const { router } = showConfirm();
    await screen.findByLabelText(t(REF));
    await expectClean();
    type(qty(0), '8');
    await expectDirty();
    expect(saveButton()).toBeDisabled();
    type(decision(), '2');
    type(field('purch.order.confirm.backlogDate'), '2027-02-01');
    type(field(REF), 'OC-7');
    await expectSaveCycle(() => press('purch.order.confirm.save'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    noQuestion();
    expect(saves().at(-1)?.body).toMatchObject({
      supplierRef: 'OC-7',
      lines: [
        { lineId: 11, schedules: [{ scheduleId: 101, confirmedQty: '8', qtyDecision: 2, backlogDate: '2027-02-01', dateDecision: null }] },
        { lineId: 12, schedules: [{ scheduleId: 102, confirmedQty: '10', qtyDecision: null }] },
      ],
    });
  });

  it('ecranul n-are numere de linie: refuzul numește articolul, cu poziția livrării lui (R260)', async () => {
    showConfirm(order(), {
      '/api/purchasing/orders/{id}/confirmation': refusedRow({
        'lines[1].schedules[0].confirmedQty': 'Linia 2, rândul 1: Cantitatea confirmată: de completat.',
      }),
    });
    await screen.findByLabelText(t(REF));
    type(field(REF), 'OC-7');
    press('purch.order.confirm.save');
    expect(await screen.findByText(/ART2, rândul 1: Cantitatea confirmată: de completat\./)).toBeInTheDocument();
  });

  it('data mai târzie și prețul peste toleranță cer fiecare decizia lor', async () => {
    showConfirm(order(), {
      '/api/purchasing/orders/{id}/confirmation/preview': [{ lineId: 11, confirmedUnitPrice: '9', needsDecision: true }],
    });
    await screen.findByLabelText(t(REF));
    type(screen.getAllByLabelText(t('purch.order.confirm.confirmedDate'))[0] as HTMLElement, '2027-01-20');
    type(field('purch.order.confirm.dateDecision'), '1');
    type(screen.getAllByLabelText(t('purch.order.confirm.confirmedPrice'))[0] as HTMLElement, '9');
    type(await screen.findByLabelText(t('purch.order.confirm.priceDecision')), '2');
    await waitFor(() => expect(saveButton()).toBeEnabled());
    press('purch.order.confirm.save');
    await waitFor(() =>
      expect(saves().at(-1)?.body).toMatchObject({
        lines: [{ confirmedUnitPrice: '9', priceDecision: 2, schedules: [{ confirmedDate: '2027-01-20', dateDecision: 1 }] }, { priceDecision: null }],
      }),
    );
  });

  it('„Renunță” nu întreabă, plecarea da', async () => {
    const { router } = showConfirm();
    type(await screen.findByLabelText(t(REF)), 'OC-7');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(field(REF)).toHaveValue('OC-7');
    press('purch.order.confirm.cancel');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    noQuestion();
  });

  it('după revizia unui coleg (livrări rescrise) ce s-a scris rămâne, dar decizia se cere din nou față de noua cantitate', async () => {
    const { client } = showConfirm();
    await screen.findByLabelText(t(REF));
    type(qty(0), '8');
    type(decision(), '1');
    await waitFor(() => expect(saveButton()).toBeEnabled());
    changeReads({
      [ORDER]: order({ rowVersion: 'B' }, [
        line(1, { qty: '12', qtyBase: '12', schedules: [schedule(901, 1, { qty: '12', confirmedQty: '10' })] }),
        line(2, { qty: '20', qtyBase: '20', schedules: [schedule(902, 1, { qty: '20' })] }),
      ]),
    });
    await rereadAll(client);
    expect(qty(0)).toHaveValue('8');
    expect(qty(1)).toHaveValue('20');
    expect(decision()).toHaveValue('');
    expect(saveButton()).toBeDisabled();
    type(decision(), '1');
    press('purch.order.confirm.save');
    await waitFor(() =>
      expect(saves().at(-1)?.body).toMatchObject({
        lines: [{ schedules: [{ scheduleId: 901, confirmedQty: '8', qtyDecision: 1 }] }, { schedules: [{ scheduleId: 902 }] }],
      }),
    );
  });

  it('o valoare scrisă aici și confirmată altfel de un coleg oprește salvarea până se renunță la ea', async () => {
    const { client } = showConfirm();
    type(await screen.findByLabelText(t(REF)), 'OC-7');
    changeReads({ [ORDER]: order({ status: 3, supplierConfirmationRef: 'OC-9', rowVersion: 'B' }) });
    await rereadAll(client);
    expect(field(REF)).toHaveValue('OC-7');
    expect(saveButton()).toBeDisabled();
    expect(screen.getByText(t('purch.order.confirm.changed'))).toBeInTheDocument();
    type(field(REF), 'OC-9');
    await expectClean();
    expect(saveButton()).toBeEnabled();
  });

  it('livrarea nouă apărută la recitirea de după salvare nu strică ecranul', async () => {
    const { router } = showConfirm();
    await screen.findByLabelText(t(REF));
    type(qty(0), '8');
    type(decision(), '2');
    changeReads({
      [ORDER]: order({ status: 3, rowVersion: 'B' }, [line(1, { schedules: [schedule(101, 1, { qty: '8' }), schedule(300, 2, { qty: '2' })] }), line(2)]),
    });
    press('purch.order.confirm.save');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
    noQuestion();
    await notified('purch.order.confirm.saved');
  });
});

describe('reviziile comenzii', () => {
  const showRevisions = (data: unknown = order(), answers?: Readonly<Record<string, unknown>>) => show(<OrderRevisionsPage />, '/revizii', data, answers);
  const REASON: TextKey = 'purch.order.rev.reason';
  const open = async () => {
    fireEvent.click(await screen.findByRole('button', { name: t('purch.order.rev.new') }));
    return field(REASON);
  };
  const qty = (index: number) => screen.getAllByLabelText<HTMLInputElement>(t('purch.order.col.qty'))[index] as HTMLInputElement;
  const price = (index: number) => screen.getAllByLabelText<HTMLInputElement>(t('purch.order.col.price'))[index] as HTMLInputElement;

  it('motivul, cantitatea și prețul sunt păzite până la salvare; „Anulează” nu întreabă', async () => {
    showRevisions();
    await open();
    await expectClean();
    type(qty(0), '12');
    await expectDirty();
    press('common.cancel');
    await expectClean();
    noQuestion();
    await open();
    expect(qty(0)).toHaveValue('10');
    type(price(1), '6,5');
    type(field(REASON), 'Preț nou');
    await expectSaveCycle(() => press('purch.order.rev.save'));
    await waitFor(() => expect(screen.queryByLabelText(t(REASON))).toBeNull());
    expect(writes.at(-1)?.body).toMatchObject({
      reason: 'Preț nou',
      requestedDate: null,
      rowVersion: 'V5',
      lines: [
        { lineNumber: 1, qty: '10', unitPrice: '5' },
        { lineNumber: 2, qty: '10', unitPrice: '6.5' },
      ],
    });
    await notified('purch.order.rev.saved');
  });

  it('linia închisă pleacă și ea, dar nu se vede în formular: refuzul numește articolul (R260)', async () => {
    showRevisions(order({}, [line(1, { isClosed: true }), line(2)]), {
      '/api/purchasing/orders/{id}/revise': refusedRow({ 'lines[1].unitPrice': 'Linia 2: Prețul unitar: valoarea trebuie să fie cel puțin 0.' }),
    });
    await open();
    type(price(0), '6');
    type(field(REASON), 'Preț nou');
    press('purch.order.rev.save');
    expect(await screen.findByText(/ART2: Prețul unitar: valoarea trebuie să fie cel puțin 0\./)).toBeInTheDocument();
  });

  it('plecarea cu revizia începută întreabă', async () => {
    const { router } = showRevisions();
    type(await open(), 'Motiv');
    fireEvent.click(screen.getByRole('link', { name: t('purch.order.rev.back') }));
    await answerLeave(false);
    expect(field(REASON)).toHaveValue('Motiv');
    fireEvent.click(screen.getByRole('link', { name: t('purch.order.rev.back') }));
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/comenzi/5'));
  });

  it('un coleg revizuiește altă linie: valorile lui rămân, iar salvarea pleacă cu versiunea nouă', async () => {
    const { client } = showRevisions();
    type(await open(), 'Motiv');
    type(qty(0), '12');
    changeReads({ [ORDER]: order({ revision: 1, rowVersion: 'B' }, [line(1), line(2, { unitPrice: '7' })]) });
    await rereadAll(client);
    expect(qty(0)).toHaveValue('12');
    expect(price(1)).toHaveValue('7');
    press('purch.order.rev.save');
    await waitFor(() =>
      expect(writes.at(-1)?.body).toMatchObject({
        rowVersion: 'B',
        lines: [
          { qty: '12', unitPrice: '5' },
          { qty: '10', unitPrice: '7' },
        ],
      }),
    );
  });

  it('un coleg schimbă aceeași cantitate: salvarea pleacă cu versiunea veche, deci serverul o refuză', async () => {
    const { client } = showRevisions();
    type(await open(), 'Motiv');
    type(qty(0), '12');
    changeReads({ [ORDER]: order({ revision: 1, rowVersion: 'B' }, [line(1, { qty: '15' }), line(2)]) });
    await rereadAll(client);
    expect(qty(0)).toHaveValue('12');
    press('purch.order.rev.save');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V5' }));
  });

  it('revizia salvată și nerecitită: următoarea păstrează ce s-a scris și pleacă cu versiunea nouă după recitire', async () => {
    const { client } = showRevisions();
    type(await open(), 'Prima');
    type(qty(0), '12');
    changeReads(orderDown);
    press('purch.order.rev.save');
    await notified('purch.order.rev.saved');
    type(await open(), 'A doua');
    type(price(1), '6');
    await expectDirty();
    changeReads({ [ORDER]: order({ revision: 1, rowVersion: 'NOU' }, [line(1, { qty: '12' }), line(2)]) });
    await rereadAll(client);
    expect(field(REASON)).toHaveValue('A doua');
    expect(qty(0)).toHaveValue('12');
    press('purch.order.rev.save');
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.at(-1)?.body).toMatchObject({ reason: 'A doua', rowVersion: 'NOU', lines: [{ qty: '12' }, { unitPrice: '6' }] });
  });

  it('comanda anulată de un coleg închide revizia începută', async () => {
    const { client } = showRevisions();
    type(await open(), 'Motiv');
    await expectDirty();
    changeReads({ [ORDER]: order({ status: 9, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.queryByLabelText(t(REASON))).toBeNull();
    await expectClean();
  });

  it('retragerea reviziei în reaprobare arată eșecul și se poate relua', async () => {
    const waiting = {
      revision: 0,
      requiredReapproval: true,
      sentAt: null,
      changedAt: '2026-12-20T10:00:00Z',
      reason: 'X',
      netAmountRonBefore: '1',
      netAmountRonAfter: '2',
    };
    showScreen(<OrderRevisionsPage />, {
      reads: {
        ...base,
        [ORDER]: order({ status: 2, revision: 1 }),
        '/api/purchasing/orders/{id}/revisions': [waiting],
        '/api/purchasing/orders/{id}/revisions/{revision}': { Header: null, Lines: [] },
      },
      path: '/achizitii/comenzi/:id/revizii',
      at: '/achizitii/comenzi/5/revizii',
    });
    await screen.findByRole('button', { name: t('purch.order.rev.withdraw') });
    failWrites(true);
    press('purch.order.rev.withdraw');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    failWrites(false);
    press('purch.order.rev.withdraw');
    await notified('purch.order.rev.withdrawn');
    expect(writes).toHaveLength(2);
  });
});
