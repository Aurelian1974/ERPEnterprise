import { describe, expect, it } from 'vitest';
import { documentSettingsErrors, draftOfDocumentSettings } from './DocumentSettingsTab';
import {
  LineKind,
  OrderStatus,
  ProformaKind,
  diffSnapshots,
  emptyLine,
  newDraft,
  orderSigns,
  orderViewFilter,
  toSaveOrder,
  toggleAccept,
  validateDraft,
  withSplit,
  type DocumentSettings,
  type SalesOrderDetail,
} from './documentsApi';
import { confirmationChecks } from './OrdersPages';
import { proformaErrors, type Draft } from './ProformasPages';

describe('diffSnapshots (v3-09)', () => {
  it('arata campurile schimbate din antet si liniile adaugate, eliminate sau modificate', () => {
    const before = {
      DocDate: '2026-12-01',
      PaymentTermDays: 30,
      NetAmount: 100,
      Lines: [
        { LineNo: 1, Qty: 2, UnitPrice: 50, Schedules: [{ Id: 7, RequestedDate: '2026-12-10', Qty: 2 }] },
        { LineNo: 2, Qty: 1, UnitPrice: 10 },
      ],
    };
    const after = {
      DocDate: '2026-12-01',
      PaymentTermDays: 45,
      NetAmount: 160,
      Lines: [
        { LineNo: 1, Qty: 3, UnitPrice: 50, Schedules: [{ Id: 9, RequestedDate: '2026-12-10', Qty: 3 }] },
        { LineNo: 3, Qty: 1, UnitPrice: 10 },
      ],
    };
    const diff = diffSnapshots(before, after);
    expect(diff.header.map((c) => c.field)).toEqual(['PaymentTermDays', 'NetAmount']);
    expect(diff.lines.map((l) => [l.lineNo, l.kind])).toEqual([
      [1, 'changed'],
      [2, 'removed'],
      [3, 'added'],
    ]);
    expect(diff.lines[0]?.fields.map((f) => f.field)).toEqual(['Qty', 'Schedules']);
    expect(diff.lines[0]?.fields[1]?.after).toBe('2026-12-10 × 3');
  });

  it('nu raporteaza nimic intre versiuni identice (Id-urile livrarilor nu conteaza)', () => {
    const a = { NetAmount: 5, Lines: [{ LineNo: 1, Qty: 1, Schedules: [{ Id: 1, RequestedDate: '2026-12-10', Qty: 1 }] }] };
    const b = { NetAmount: 5, Lines: [{ LineNo: 1, Qty: 1, Schedules: [{ Id: 2, RequestedDate: '2026-12-10', Qty: 1 }] }] };
    expect(diffSnapshots(a, b)).toEqual({ header: [], lines: [] });
  });
});

describe('toggleAccept (v3-03)', () => {
  it('bifarea unei alternative scoate celelalte linii ale grupului, nu si optionalele', () => {
    const rows = [
      { lineId: 1, group: 'A', accepted: true, qty: '1' },
      { lineId: 2, group: 'A', accepted: false, qty: '1' },
      { lineId: 3, group: null, accepted: true, qty: '1' },
    ];
    const next = toggleAccept(rows, 2, true);
    expect(next.map((r) => r.accepted)).toEqual([false, true, true]);
    expect(toggleAccept(next, 3, false).map((r) => r.accepted)).toEqual([false, true, false]);
  });
});

describe('validateDraft si toSaveOrder', () => {
  it('cere clientul, articolul si cantitatea; livrarile trebuie sa insumeze cantitatea', () => {
    const d = newDraft('2026-12-04');
    const line = { ...emptyLine(), itemVariantId: 5, qty: '3', schedules: [{ requestedDate: '2026-12-10', qty: '1', promisedDate: null }] };
    const e = validateDraft({ ...d, lines: [line] });
    expect(e.partner).toBe(true);
    expect(e.byLine.get(line.key)).toEqual({ schedules: true });
    const ok = validateDraft({
      ...d,
      partnerId: 1,
      lines: [
        {
          ...line,
          schedules: [
            { requestedDate: '2026-12-10', qty: '1', promisedDate: null },
            { requestedDate: '2026-12-20', qty: '2', promisedDate: null },
          ],
        },
      ],
    });
    expect(ok.byLine.size).toBe(0);
    expect(validateDraft({ ...d, partnerId: 1, advancePct: '120', lines: [{ ...emptyLine(LineKind.text), description: '' }] })).toMatchObject({
      advancePct: true,
    });
  });

  it('trimite numerele in format romanesc ca numere si campurile goale ca null', () => {
    const d = {
      ...newDraft('2026-12-04'),
      partnerId: 1,
      paymentTermDays: '',
      advancePct: '10,5',
      reference: ' PO-7 ',
      lines: [{ ...emptyLine(), itemVariantId: 5, qty: '1.250,5', unitPrice: '' }],
    };
    const body = toSaveOrder(d);
    expect(body.advancePct).toBe('10.5');
    expect(body.paymentTermDays).toBeNull();
    expect(body.customerOrderRef).toBe('PO-7');
    expect(body.lines[0]).toMatchObject({ qty: '1250.5', unitPrice: null, manualDiscountPct: '0' });
  });
});

describe('orderSigns (v3-04)', () => {
  const row = { status: OrderStatus.confirmed, creditHold: false, advanceHold: false, approvalHold: false, isFullyReserved: true };
  it('arata creditul, avansul, aprobarea si acoperirea', () => {
    expect(orderSigns(row)).toEqual(['reserved']);
    expect(orderSigns({ ...row, creditHold: true, advanceHold: true, isFullyReserved: false })).toEqual(['credit', 'advance', 'pending']);
    expect(orderSigns({ ...row, status: OrderStatus.pending })).toEqual(['approval']);
    expect(orderSigns({ ...row, approvalHold: true })).toEqual(['approval', 'reserved']);
  });

  it('intarzierea are prioritate fata de risc; vederile cer serverului comenzile confirmate in risc sau intarziate (V3.5)', () => {
    expect(orderSigns({ ...row, atRisk: true })).toEqual(['risk', 'reserved']);
    expect(orderSigns({ ...row, atRisk: true, isLate: true })).toEqual(['late', 'reserved']);
    expect(orderViewFilter('atRisk')).toEqual({ status: OrderStatus.confirmed, attention: 1 });
    expect(orderViewFilter('late')).toEqual({ status: OrderStatus.confirmed, attention: 2 });
  });
});

describe('withSplit (v3-06)', () => {
  it('inlocuieste doar livrarea aleasa cu partile propuse de server, fara data promisa manuala', () => {
    const d = {
      ...newDraft('2026-12-04'),
      partnerId: 1,
      lines: [
        { ...emptyLine(), lineNo: 1, itemVariantId: 5, qty: '3200', schedules: [{ requestedDate: '2026-12-10', qty: '3200', promisedDate: null }] },
        { ...emptyLine(), lineNo: 2, itemVariantId: 6, qty: '1', schedules: [] },
      ],
    };
    const next = withSplit(d, 1, 0, [
      { date: '2026-12-10', qty: 1150 },
      { date: '2026-12-17', qty: 2050.5 },
    ]);
    expect(next.lines[0]?.schedules).toEqual([
      { requestedDate: '2026-12-10', qty: '1150', promisedDate: null },
      { requestedDate: '2026-12-17', qty: '2050,5', promisedDate: null },
    ]);
    expect(next.lines[1]).toBe(d.lines[1]);
    expect(toSaveOrder(next).lines[0]?.schedules?.map((s) => s.qty)).toEqual(['1150', '2050.5']);
  });
});

describe('confirmationChecks (v3-07)', () => {
  const order = (over: Partial<SalesOrderDetail['header']>, prices: (string | null)[]) =>
    ({
      header: { importMessageId: null, customerOrderRef: 'PO-1', advancePct: '0', totalAmountRon: '1000', ...over },
      lines: prices.map((p, i) => ({ kind: LineKind.item, lineNo: i + 1, unitPrice: p, schedules: [{ requestedDate: '2026-12-10' }] })),
    }) as unknown as SalesOrderDetail;

  it('opreste confirmarea cand o linie n-are pret si avertizeaza peste limita de credit', () => {
    const checks = confirmationChecks(order({}, ['10', null]), '2026-12-04', {
      totalRon: '9500',
      creditLimitAmount: '10000',
      overdueRon: '0',
      maxOverdueDays: 0,
    });
    expect(checks.find((c) => c.key === 'prices')?.state).toBe('bad');
    expect(checks.find((c) => c.key === 'credit')?.state).toBe('warn');
  });

  it('totul in regula: referinta, date viitoare, preturi, credit sub limita, fara avans', () => {
    const checks = confirmationChecks(order({}, ['10']), '2026-12-04', { totalRon: '0', creditLimitAmount: '10000', overdueRon: '0', maxOverdueDays: 0 });
    expect(checks.every((c) => c.state === 'ok')).toBe(true);
    expect(
      confirmationChecks(order({ customerOrderRef: null, advancePct: '30' }, ['10']), '2026-12-20')
        .filter((c) => c.state === 'warn')
        .map((c) => c.key),
    ).toEqual(['reference', 'warehouse', 'advance']);
  });
});

describe('proformaErrors (v3-10)', () => {
  const base: Draft = {
    id: null,
    kind: ProformaKind.advance,
    docDate: '2026-12-04',
    dueDate: null,
    partner: { id: 1, name: 'Client' },
    salesOrderId: 7,
    salesQuoteId: null,
    sourceLabel: 'CV 1',
    basis: 'pct',
    advancePct: '30',
    advanceAmount: '',
    email: '',
    note: '',
    lines: [],
    rowVersion: null,
  };
  it('avansul ca procent in (0, 100] sau suma pozitiva; proforma fara sursa cere liniile', () => {
    expect(proformaErrors(base)).toEqual({ partner: false, advance: false, lines: false });
    expect(proformaErrors({ ...base, advancePct: '120' }).advance).toBe(true);
    expect(proformaErrors({ ...base, basis: 'amount', advanceAmount: '0' }).advance).toBe(true);
    expect(proformaErrors({ ...base, kind: ProformaKind.full, salesOrderId: null }).lines).toBe(true);
  });

  it.each([
    ['0', false],
    ['12,5', false],
    ['', true],
    ['-1', true],
    ['abc', true],
  ])('pretul liniei scrise e obligatoriu si se poate citi: „%s”', (price, wrong) => {
    const line = { key: 1, variant: { id: 3, label: 'A' }, uomId: 1, qty: '2', price, description: '' };
    expect(proformaErrors({ ...base, kind: ProformaKind.full, salesOrderId: null, lines: [line] }).lines).toBe(wrong);
  });
});

describe('documentSettingsErrors (v3-12)', () => {
  const settings: DocumentSettings = {
    quoteValidityDays: 30,
    quoteMaxValidityDays: 90,
    quoteSendOnApproval: false,
    quoteFollowUpDays: 7,
    quoteExpiryReminderDays: 3,
    reservationHorizonDays: 14,
    promiseHorizonDays: 60,
    pickLeadDays: 1,
    promiseMode: 1,
    duplicateCustomerRefAction: 2,
    orderValueApproval: true,
    reapprovalTolerancePct: '5',
    orderConfirmationSendMode: 1,
    autoProformaOnAdvance: true,
    newCustomerAdvancePct: '30',
    proformaDueDays: 5,
    importAutoConfirm: false,
    importPriceTolerancePct: '2',
    rowVersion: 'AA==',
  };
  it('zilele intregi (valabilitatea cel putin 1), procentele intre 0 si 100', () => {
    const d = draftOfDocumentSettings(settings);
    expect(documentSettingsErrors(d)).toEqual({});
    expect(documentSettingsErrors({ ...d, quoteMaxValidityDays: '0', reapprovalTolerancePct: '150', pickLeadDays: '1,5' })).toEqual({
      quoteMaxValidityDays: true,
      pickLeadDays: true,
      reapprovalTolerancePct: true,
    });
  });
});
