import { describe, expect, it } from 'vitest';
import { isoToRo } from '../partners/partnerModel';
import { OrderStatus, estimateOrder, lineEstimate, sendRoute, canWithdraw, emptyOrderLine, newOrderDraft, orderHasErrors, toSaveOrder, validateOrder, compareVersions, lineRestQty, orderAlert, parseSnapshot, priceNeedsDecision, scheduleDiff, versionOfSnapshot } from './ordersApi';
import { totalsByCurrency } from './OrdersPage';
import { priceText, qtyText } from './pricesApi';
import { draftOfSettings, settingsErrors, type PurchaseSettings } from './purchasingApi';

const FORMAT = { qty: qtyText, price: priceText, money: (n: number) => n.toFixed(2), date: isoToRo };

describe('confirmarea furnizorului (a3-04)', () => {
  it('măsoară diferența de cantitate și de zile pe livrare', () => {
    const asked = { qty: 9852, requestedDate: '2026-11-29' };
    expect(scheduleDiff(asked, { qty: 9600, date: '2026-12-01' })).toEqual({ qtyDelta: -252, daysDelta: 2 });
    expect(scheduleDiff(asked, { qty: 9852, date: '2026-11-29' })).toEqual({ qtyDelta: null, daysDelta: null });
    expect(scheduleDiff(asked, { qty: null, date: null })).toEqual({ qtyDelta: null, daysDelta: null });
    expect(scheduleDiff(asked, { qty: 9852, date: '2026-11-27' }).daysDelta).toBe(-2);
  });

  it('prețul cere decizie numai peste ambele toleranțe (procent și valoare pe linie)', () => {
    // 1,16 → 1,20 pe 1.000 buc: +3,4% și +40 lei.
    expect(priceNeedsDecision(1.16, 1.2, 1000, 0.5, 10)).toBe(true);
    expect(priceNeedsDecision(1.16, 1.16, 1000, 0.5, 10)).toBe(false);
    // peste procent, sub valoarea acceptată pe linie
    expect(priceNeedsDecision(1.16, 1.2, 100, 0.5, 10)).toBe(false);
    // sub procent
    expect(priceNeedsDecision(100, 100.2, 1000, 0.5, 10)).toBe(false);
  });
});

describe('lista de comenzi (a3-01)', () => {
  const base = { status: OrderStatus.sent, isOverdue: false, confirmationRequired: false, currentLevel: 0, requiredLevel: 0, receivedPct: 0, invoicedPct: 0 };

  it('alerta: întârzierea primează, apoi nivelul de aprobare, trimiterea și confirmarea', () => {
    expect(orderAlert({ ...base, isOverdue: true, status: OrderStatus.confirmed })?.key).toBe('purch.order.alert.overdue');
    expect(orderAlert({ ...base, status: OrderStatus.pendingApproval, currentLevel: 1, requiredLevel: 2 })).toEqual({
      key: 'purch.order.alert.level', params: { level: 1, required: 2 }, tone: 'warn',
    });
    expect(orderAlert({ ...base, status: OrderStatus.approved })?.key).toBe('purch.order.alert.toSend');
    expect(orderAlert({ ...base, confirmationRequired: true })?.key).toBe('purch.order.alert.unconfirmed');
    expect(orderAlert(base)).toBeUndefined();
  });

  it('totalurile nu amestecă monedele', () => {
    const row = (currencyCode: string, netAmount: number) => ({ currencyCode, netAmount }) as Parameters<typeof totalsByCurrency>[0][number];
    expect(totalsByCurrency([row('RON', 100), row('EUR', 20), row('RON', 50.5)])).toEqual([{ currency: 'EUR', amount: 20 }, { currency: 'RON', amount: 150.5 }]);
  });

  it('retragerea e posibilă numai din „De aprobat” și „Aprobată”', () => {
    expect([1, 2, 3, 4, 5, 6, 9].filter(canWithdraw)).toEqual([OrderStatus.pendingApproval, OrderStatus.approved]);
  });

  it('restul liniei scade primitul și închisul, în UM a liniei', () => {
    expect(lineRestQty({ qty: 100, qtyBase: 1200, receivedQty: 0, closedQty: 0 })).toBe(100);
    expect(lineRestQty({ qty: 100, qtyBase: 1200, receivedQty: 600, closedQty: 300 })).toBe(25);
    expect(lineRestQty({ qty: 10, qtyBase: 10, receivedQty: 12, closedQty: 0 })).toBe(0);
  });
});

describe('reviziile (a3-05)', () => {
  const snapshot = JSON.stringify({
    Header: [{ RequestedDate: '2026-11-30', PaymentTermDays: 30, NetAmountRon: 5664 }],
    Lines: [{ LineNumber: 1, Qty: 4800, UnitPrice: 1.18, DiscountPct: 0, NetAmount: 5664, Schedules: [{ Seq: 1, RequestedDate: '2026-11-30', Qty: 4800 }] }],
  });

  it('citește instantaneul chiar dublu codificat', () => {
    const once = parseSnapshot(snapshot);
    expect(once.Lines).toHaveLength(1);
    expect(once.Header?.NetAmountRon).toBe(5664);
    expect(parseSnapshot(JSON.stringify(snapshot)).Lines[0]?.Qty).toBe(4800);
  });

  it('compară versiunile câmp cu câmp, numai ce s-a schimbat', () => {
    const before = versionOfSnapshot(parseSnapshot(snapshot));
    const after = {
      requestedDate: '2026-12-02', netAmountRon: 6796.8,
      lines: new Map([[1, { qty: 5760, unitPrice: 1.18, firstDate: '2026-12-02', net: 6796.8 }], [2, { qty: 10, unitPrice: 2, firstDate: null, net: 20 }]]),
    };
    const rows = compareVersions(before, after, FORMAT);
    expect(rows.map((r) => [r.field, r.lineNumber])).toEqual([['requestedDate', null], ['quantity', 1], ['delivery', 1], ['lineAdded', 2], ['netAmountRon', null]]);
    expect(rows[0]).toMatchObject({ before: '30.11.2026', after: '02.12.2026' });
    expect(compareVersions(before, before, FORMAT)).toEqual([]);
  });
});

describe('setările A3 ale firmei', () => {
  const settings: PurchaseSettings = {
    allowInvoiceWithReceipt: true, receiptTolerancePct: 2, underDeliveryAutoClosePct: 0, requiresOrder: 1, requiresOrderAboveAmount: null, blindReceipt: false,
    receiptDateRule: 1, priceVarianceTolerancePct: 0.5, priceVarianceToleranceAmount: 10, qtyVarianceTolerancePct: 0, eInvoiceAutoMatch: true, eInvoiceAutoLearn: true,
    eInvoiceAutoDraft: false, defaultReceiptWarehouseId: null, orderPdfTemplateId: null, rowVersion: 'AAA=', orderConfirmationRequired: false,
    orderConfirmationReminderDays: 2, overdueReminderDays: 1, orderReapprovalTolerancePct: 0, orderSendMode: 1, receiveServicesOnReceipt: false,
    invoiceApprovalWithoutOrderAboveRon: 5000, paymentBlockOnDifferences: true, domesticEInvoiceRequired: 1, vatRoundingToleranceRon: 1, goodsInTransitReclass: true, inboxAssignment: 1, registrationDeadlineDays: 5,
  importCostRate: 1, intraEuCostRate: 1, waitForCostsOnImportReceipt: false, viesCheckOnInvoice: true, defaultCustomsBrokerId: null, landedCostAutoValidateBelowRon: 500,
  needReviewDays: 7, rfqRequiredAboveRon: 20000, minQuotesAboveRon: 20000, minQuotesCount: 3, rfqResponseDays: 5, quoteComparisonBasis: 1, quoteWeightPrice: 70, quoteWeightLeadTime: 15, quoteWeightPaymentTerm: 10, quoteWeightRating: 5, approvalReminderHours: 24,
  };

  it('toleranța de reaprobare e între 0 și 100, iar zilele sunt numere întregi', () => {
    const draft = draftOfSettings(settings);
    expect(settingsErrors(draft)).toEqual({});
    expect(settingsErrors({ ...draft, orderReapprovalTolerancePct: '101', orderConfirmationReminderDays: '1,5', overdueReminderDays: '' })).toEqual({
      orderReapprovalTolerancePct: 'range', orderConfirmationReminderDays: 'invalid', overdueReminderDays: 'invalid',
    });
  });
});

describe('formularul comenzii manuale', () => {
  const filled = () => {
    const base = newOrderDraft('2026-12-02');
    const line = { ...(base.lines[0] ?? emptyOrderLine()), itemVariantId: 11, uomId: 2, qty: '480', unitPrice: '36,9', discountPct: '0' };
    return { ...base, partnerId: 7, partnerName: 'PackPro', deliveryWarehouseId: 3, requestedDate: '2026-12-10', lines: [line] };
  };

  it('o comandă goală are erori pe furnizor, gestiune și linie', () => {
    const errors = validateOrder(newOrderDraft('2026-12-02'));
    expect(errors.header).toMatchObject({ partnerId: 'required', deliveryWarehouseId: 'required' });
    expect(errors.lines.size).toBe(1);
    expect(orderHasErrors(errors)).toBe(true);
    expect(orderHasErrors(validateOrder(filled()))).toBe(false);
  });

  it('data cerută nu e înaintea comenzii; avansul e până la 100; fără linii e eroare', () => {
    const d = { ...filled(), requestedDate: '2026-12-01', advancePct: '101', paymentTermDays: '3x', lines: [] };
    expect(validateOrder(d).header).toMatchObject({ requestedDate: 'order', advancePct: 'range', paymentTermDays: 'invalid', lines: 'required' });
  });

  it('trimite numerele ca numere, prețul gol ca propus și fără livrări pentru o linie nouă', () => {
    const body = toSaveOrder(filled());
    expect(body).toMatchObject({ id: null, partnerId: 7, deliveryWarehouseId: 3, requestedDate: '2026-12-10', currencyCode: null, paymentTermDays: null, advancePct: null });
    expect(body.lines[0]).toMatchObject({ itemVariantId: 11, uomId: 2, qty: 480, unitPrice: 36.9, discountPct: 0, schedules: null, lineNumber: null });
    const blank = toSaveOrder({ ...filled(), lines: [{ ...filled().lines[0] as ReturnType<typeof emptyOrderLine>, unitPrice: '' }] });
    expect(blank.lines[0]?.unitPrice).toBeNull();
  });

  it('o linie existentă își mută cantitatea pe singura livrare, iar una cu mai multe le păstrează', () => {
    const one = { ...(filled().lines[0] as ReturnType<typeof emptyOrderLine>), qty: '500', lineNumber: 1, schedules: [{ seq: 1, requestedDate: '2026-12-05', qty: 480 }] };
    const two = { ...one, lineNumber: 2, qty: '480', schedules: [{ seq: 1, requestedDate: '2026-12-05', qty: 200 }, { seq: 2, requestedDate: '2026-12-09', qty: 280 }] };
    const body = toSaveOrder({ ...filled(), id: 9, rowVersion: 'AAA=', lines: [one, two] });
    expect(body.rowVersion).toBe('AAA=');
    expect(body.lines[0]?.schedules).toEqual([{ seq: 1, requestedDate: '2026-12-05', qty: 500 }]);
    expect(body.lines[1]?.schedules).toHaveLength(2);
  });
});

describe('trimiterea comenzii (a3-03)', () => {
  it('cu adresă (din comandă sau din condițiile furnizorului) pleacă email; fără adresă se marchează doar trimisă', () => {
    expect(sendRoute('a@b.ro', { orderEmail: null })).toEqual({ route: 'email', recipient: 'a@b.ro' });
    expect(sendRoute(null, { orderEmail: ' c@d.ro ' })).toEqual({ route: 'email', recipient: 'c@d.ro' });
    expect(sendRoute(null, { orderEmail: null, partnerEmail: 'p@x.ro' })).toEqual({ route: 'email', recipient: 'p@x.ro' });
    expect(sendRoute('  ', { orderEmail: null }).route).toBe('offline');
    expect(sendRoute(null, undefined).route).toBe('unknown');
    expect(sendRoute('a@b.ro', undefined).route).toBe('email');
  });
});

describe('valoarea estimata a liniilor comenzii', () => {
  it('calculeaza cantitate × pret × (1 − reducere), rotunjit la bani', () => {
    expect(lineEstimate({ qty: '3', unitPrice: '25', discountPct: '10' })).toBe(67.5);
    expect(lineEstimate({ qty: '1,5', unitPrice: '1,1', discountPct: '' })).toBe(1.65);
  });

  it('ramane goala cat pretul lipseste sau datele sunt invalide', () => {
    expect(lineEstimate({ qty: '3', unitPrice: '', discountPct: '0' })).toBeNull();
    expect(lineEstimate({ qty: '0', unitPrice: '5', discountPct: '0' })).toBeNull();
    expect(lineEstimate({ qty: '2', unitPrice: '5', discountPct: '120' })).toBeNull();
  });

  it('aduna doar liniile cu pret', () => {
    expect(estimateOrder([
      { qty: '2', unitPrice: '10', discountPct: '0' }, { qty: '5', unitPrice: '', discountPct: '0' }, { qty: '1', unitPrice: '0,5', discountPct: '0' },
    ])).toEqual({ total: 20.5, count: 2 });
  });
});
