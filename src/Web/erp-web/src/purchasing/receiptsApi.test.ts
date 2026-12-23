import { describe, expect, it } from 'vitest';
import type { OrderRow } from './ordersApi';
import { printTotals } from './ReceiptPrintPage';
import {
  NoteStatus,
  ReceiptStatus,
  acceptedOf,
  amountLine,
  qtyPatch,
  canPrint,
  hasDifference,
  isCounting,
  isEditable,
  todayRows,
  validatedTotals,
  workingOverflow,
  type DeliveryNoteRow,
  type ReceiptRow,
} from './receiptsApi';

const order = (over: Partial<OrderRow>): OrderRow =>
  ({
    id: 1,
    number: 'CF 1',
    docDate: '2026-11-01',
    partnerId: 1,
    partnerName: 'Furnizor',
    buyerUserId: 1,
    currencyCode: 'RON',
    status: 6,
    revision: 0,
    confirmationRequired: false,
    netAmount: 10,
    netAmountRon: 10,
    totalAmount: 12,
    sentAt: null,
    requiredLevel: 0,
    currentLevel: 0,
    nextExpectedDate: '2026-11-27',
    receivedPct: 0,
    invoicedPct: 0,
    isOverdue: false,
    rowVersion: 'AA==',
    ...over,
  }) as OrderRow;

const note = (over: Partial<DeliveryNoteRow>): DeliveryNoteRow =>
  ({
    id: 5,
    number: 'AV 5',
    partnerId: 1,
    partnerName: 'Furnizor',
    warehouseId: 2,
    supplierDocNo: 'IC 5530',
    supplierDocDate: '2026-11-26',
    arrivedAt: '2026-11-26T18:40:00',
    status: NoteStatus.arrived,
    transportUit: null,
    qtyBase: 10,
    receivedBase: 0,
    rowVersion: 'AA==',
    ...over,
  }) as DeliveryNoteRow;

const receipt = (over: Partial<ReceiptRow>): ReceiptRow =>
  ({
    id: 9,
    number: null,
    partnerId: 1,
    partnerName: 'Furnizor',
    warehouseId: 2,
    receiptDate: '2026-11-27',
    status: ReceiptStatus.draft,
    currencyCode: 'RON',
    netAmount: 100,
    netAmountRon: 100,
    vatAmountRon: 19,
    supplierDocNo: 'IC 5530',
    invoicedPct: 0,
    rowVersion: 'AA==',
    ...over,
  }) as ReceiptRow;

describe('todayRows (a4-01)', () => {
  const today = '2026-11-27';

  it('arata comenzile asteptate azi sau intarziate si ascunde pe cele viitoare, inchise sau in ciorna', () => {
    const rows = todayRows(
      [
        order({ id: 1, nextExpectedDate: '2026-11-27' }),
        order({ id: 2, nextExpectedDate: '2026-11-23' }),
        order({ id: 3, nextExpectedDate: '2026-11-28' }),
        order({ id: 4, status: 4 }),
        order({ id: 5, status: 1 }),
        order({ id: 6, nextExpectedDate: null }),
      ],
      [],
      [],
      today,
    );
    expect(rows.map((r) => [r.id, r.state])).toEqual([
      [2, 'overdue'],
      [1, 'expected'],
    ]);
    expect(rows[0]?.daysLate).toBe(4);
  });

  it('un aviz care are deja NIR in lucru apare o singura data, prin NIR', () => {
    const rows = todayRows([], [note({ id: 5, status: NoteStatus.inReceipt })], [receipt({ id: 9, supplierDocNo: 'IC 5530' })], today);
    expect(rows.map((r) => r.kind)).toEqual(['receipt']);
  });

  it('avizul sosit, fara NIR, ramane; avizele recepționate sau anulate dispar; NIR-ul validat nu e „in lucru”', () => {
    const rows = todayRows(
      [],
      [note({ id: 1 }), note({ id: 2, status: NoteStatus.received }), note({ id: 3, status: NoteStatus.cancelled })],
      [receipt({ id: 9, status: ReceiptStatus.validated, number: 'NIR 4492' })],
      today,
    );
    expect(rows.map((r) => r.key)).toEqual(['n1']);
  });

  it('ordoneaza: intarziate, NIR in numarare, ciorne, avize, asteptate', () => {
    const rows = todayRows(
      [order({ id: 1 }), order({ id: 2, nextExpectedDate: '2026-11-20' })],
      [note({ id: 3 })],
      [receipt({ id: 4, status: ReceiptStatus.counting, supplierDocNo: 'X' }), receipt({ id: 5, supplierDocNo: 'Y' })],
      today,
    );
    expect(rows.map((r) => r.state)).toEqual(['overdue', 'counting', 'draft', 'noteArrived', 'expected']);
  });
});

describe('reguli ale NIR-ului', () => {
  it('se modifica numai in ciorna sau in numarare, si nu o stornare', () => {
    expect(isEditable({ status: ReceiptStatus.draft, isReversal: false })).toBe(true);
    expect(isEditable({ status: ReceiptStatus.counting, isReversal: false })).toBe(true);
    expect(isEditable({ status: ReceiptStatus.validated, isReversal: false })).toBe(false);
    expect(isEditable({ status: ReceiptStatus.draft, isReversal: true })).toBe(false);
    expect(isCounting({ status: ReceiptStatus.counting })).toBe(true);
  });

  it('formularul se tipareste doar dupa validare, cu numar', () => {
    expect(canPrint({ status: ReceiptStatus.validated, number: 'NIR 1' })).toBe(true);
    expect(canPrint({ status: ReceiptStatus.reversed, number: 'NIR 1' })).toBe(true);
    expect(canPrint({ status: ReceiptStatus.draft, number: null })).toBe(false);
    expect(canPrint({ status: ReceiptStatus.validated, number: null })).toBe(false);
  });

  it('diferenta apare doar cand cantitatea de pe document e cunoscuta si difera de numarata', () => {
    expect(hasDifference({ docQty: '10', countedQty: '10' })).toBe(false);
    expect(hasDifference({ docQty: '10', countedQty: '8' })).toBe(true);
    expect(hasDifference({ docQty: null, countedQty: '8' })).toBe(false);
  });

  it('totalurile tiparite iau doar liniile cu marfa acceptata', () => {
    const totals = printTotals({
      lines: [
        { acceptedQty: '196', netAmountRon: '7546.00', vatAmountRon: '1433.74' },
        { acceptedQty: '0', netAmountRon: '154.00', vatAmountRon: '29.26' },
        { acceptedQty: '948', netAmountRon: '3886.80', vatAmountRon: '738.49' },
      ] as never,
    });
    expect(totals.net).toBe('11432.80');
    expect(totals.vat).toBe('2172.23');
    expect(totals.gross).toBe('13605.03');
  });

  it('valorile validate azi raman pe monede, asa cum le-a adunat serverul', () => {
    expect(
      validatedTotals({
        validatedTotals: [
          { currencyCode: 'EUR', receiptCount: 1, netAmount: '5.00' },
          { currencyCode: 'RON', receiptCount: 2, netAmount: '12.50' },
        ],
      }),
    ).toEqual([
      { currency: 'EUR', amount: '5.00' },
      { currency: 'RON', amount: '12.50' },
    ]);
    expect(validatedTotals({ validatedTotals: [] })).toEqual([]);
  });

  it('spune cate NIR-uri in lucru sunt numai cand serverul a adus mai putine decat exista', () => {
    const working = [receipt({ id: 1 }), receipt({ id: 2 })];
    expect(workingOverflow({ working, workingTotal: 2 })).toBeNull();
    expect(workingOverflow({ working, workingTotal: 640 })).toEqual({ shown: 2, total: 640 });
    expect(workingOverflow({ working: [], workingTotal: 0 })).toBeNull();
  });
});

describe('acceptat = numarat − refuzat', () => {
  it('se recalculeaza din numarat si refuzat, fara sa scada sub zero', () => {
    expect(acceptedOf('5', '1')).toBe('4');
    expect(acceptedOf('2,5', '0,5')).toBe('2');
    expect(acceptedOf('3', '')).toBe('3');
    expect(acceptedOf('3', '8')).toBe('0');
    expect(acceptedOf('', '1')).toBeNull();
  });

  it('cere estimarea doar pentru liniile corectate, cu pretul scris numai cand se poate modifica', () => {
    const line = { countedQty: '5', refusedQty: '0', unitPrice: '25.5', discountPct: '10' };
    expect(amountLine(line, { counted: '5,0', refused: '', price: '25,50' }, true)).toBeNull();
    expect(amountLine(line, { counted: '', refused: '1', price: '25,5' }, true)).toBeNull();
    expect(amountLine(line, { counted: '5', refused: '1', price: '30' }, false)).toEqual({
      countedQty: '5',
      refusedQty: '1',
      unitPrice: '25.5',
      discountPct: '10',
    });
    expect(amountLine(line, { counted: '5', refused: '0', price: '30' }, true)).toEqual({
      countedQty: '5',
      refusedQty: '0',
      unitPrice: '30',
      discountPct: '10',
    });
  });

  it('randul unic de urmarire urmeaza cantitatea acceptata; altfel ramane neschimbat', () => {
    const one = { counted: '5', refused: '0', tracking: [{ qty: '5' }] };
    expect(qtyPatch(one, { refused: '2' })).toEqual({ refused: '2', tracking: [{ qty: '3' }] });
    expect(qtyPatch({ ...one, tracking: [{ qty: '4' }] }, { refused: '2' })).toEqual({ refused: '2' });
    expect(qtyPatch({ ...one, tracking: [{ qty: '3' }, { qty: '2' }] }, { refused: '2' })).toEqual({ refused: '2' });
  });
});
