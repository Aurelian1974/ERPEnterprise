import { describe, expect, it } from 'vitest';
import {
  CreditReason,
  creditNeedsReason,
  creditPicks,
  creditQtyOf,
  creditQuantitiesOnReason,
  creditTransactionOf,
  fileToBase64,
  invoiceLabel,
  isRebatable,
  needsDecision,
  rebatePicks,
  type InvoiceLine,
  type InvoiceMatch,
} from './invoicesApi';

const invoiceLine = (id: number, qtyBase: string, fromReceipt: boolean) =>
  ({ id, qtyBase, sourceDocumentType: fromReceipt ? 'Purchasing.GoodsReceipt' : null }) as unknown as InvoiceLine;

/** Linia facturii sosite înaintea mărfii, din care s-a făcut un NIR (R218). */
const receivedAfter = (id: number, qtyBase: string) =>
  ({ id, qtyBase, sourceDocumentType: 'Purchasing.PurchaseOrder', isReceivedAfter: true }) as unknown as InvoiceLine;

const match = (result: number, decision: number | null): InvoiceMatch => ({
  id: 1,
  lineId: 1,
  orderLineId: null,
  receiptLineId: 2,
  matchedQty: '196',
  orderPrice: null,
  receiptPrice: '38.5',
  invoicePrice: '38.5',
  qtyDiff: '4',
  priceDiffAmountRon: '0',
  result,
  decision,
  reason: null,
  decidedBy: null,
  decidedAt: null,
  landedCostId: null,
});

describe('facturile de furnizor (a5-02, a5-06)', () => {
  it('cer decizie doar diferențele de cantitate și preț nedecise', () => {
    expect(needsDecision(match(3, null))).toBe(true);
    expect(needsDecision(match(4, null))).toBe(true);
    expect(needsDecision(match(4, 1))).toBe(false);
    expect(needsDecision(match(2, null))).toBe(false);
    expect(needsDecision(match(5, null))).toBe(false);
  });

  it('arată numărul nostru, iar în ciornă numărul furnizorului', () => {
    expect(invoiceLabel('FF000012', 'FA 9921')).toBe('FF000012');
    expect(invoiceLabel(null, 'FA 9921')).toBe('FA 9921');
  });

  it('nota de credit trimite liniile alese în UM de bază și cere motivul numai pentru liniile din NIR (A5 4.11)', () => {
    const lines = [invoiceLine(1, '10', true), invoiceLine(2, '3', false), invoiceLine(3, '5', true)];
    const pick = (sourceLineId: number, qty: string) => ({
      sourceDocumentType: 'Purchasing.SupplierInvoice',
      sourceDocumentId: 9,
      sourceLineId,
      qty,
      amount: null,
      amountRon: null,
    });

    const services = creditPicks(9, lines, null, { 2: '1,5', 3: '0', 1: 'abc' });
    expect(services).toEqual([pick(2, '1.5')]);
    expect(creditNeedsReason(lines, services)).toBe(false);

    const over = creditPicks(9, lines, CreditReason.overInvoiced, { 1: '4', 2: '1' });
    expect(over).toEqual([pick(1, '4'), pick(2, '1')]);
    expect(creditNeedsReason(lines, over)).toBe(true);
  });

  it('la „se refacturează” linia din NIR intră numai întreagă, orice s-ar fi introdus', () => {
    const fromReceipt = invoiceLine(1, '10', true);
    const service = invoiceLine(2, '3', false);
    const lines = [fromReceipt, service, invoiceLine(3, '5.5', true)];
    const typed = { 1: '4', 2: '1', 3: '' };
    expect(creditQtyOf(fromReceipt, CreditReason.toBeReinvoiced, typed)).toBe('10');
    expect(creditQtyOf(fromReceipt, CreditReason.overInvoiced, typed)).toBe('4');
    expect(creditQtyOf(service, CreditReason.toBeReinvoiced, typed)).toBe('1');
    // Zero sau un text nevalid, tastate la alt motiv, nu aleg linia întreagă.
    expect(creditPicks(9, lines, CreditReason.toBeReinvoiced, { 1: '0', 3: 'abc' })).toEqual([]);
    expect(creditQtyOf(fromReceipt, CreditReason.toBeReinvoiced, { 1: '0' })).toBe('0');
    expect(creditPicks(9, lines, CreditReason.toBeReinvoiced, typed).map((p) => [p.sourceLineId, p.qty])).toEqual([
      [1, '10'],
      [2, '1'],
    ]);
  });

  it('cantitatea pleacă exact cum e scrisă, nu trecută prin număr', () => {
    expect(creditPicks(9, [invoiceLine(1, '9000000000.05', false)], CreditReason.overInvoiced, { 1: '9.000.000.000,05' })[0]?.qty).toBe('9000000000.05');
    expect(creditPicks(9, [invoiceLine(1, '1.125', true)], CreditReason.toBeReinvoiced, { 1: '1' })[0]?.qty).toBe('1.125');
    // Un cod de bare rămas în câmp de la alt motiv: linia întreagă apare nebifată, deci nu pleacă.
    expect(creditPicks(9, [invoiceLine(1, '10', true)], CreditReason.toBeReinvoiced, { 1: '12345678901234' })).toEqual([]);
  });

  it('linia din care s-a făcut NIR-ul: „se refacturează” o ia întreagă, dar motivul nu e cerut (R218)', () => {
    const lines = [receivedAfter(1, '10'), invoiceLine(2, '3', false)];
    const without = creditPicks(9, lines, null, { 1: '4' });
    expect(without.map((p) => p.qty)).toEqual(['4']);
    expect(creditNeedsReason(lines, without)).toBe(false);

    const whole = creditPicks(9, lines, CreditReason.toBeReinvoiced, { 1: '4' });
    expect(whole.map((p) => p.qty)).toEqual(['10']);
    expect(creditNeedsReason(lines, whole)).toBe(false);
    expect(creditQuantitiesOnReason(lines, { 1: '1', 2: '2' }, CreditReason.toBeReinvoiced, null)).toEqual({ 2: '2' });
  });

  it('la ieșirea din „se refacturează” liniile din NIR se golesc, deci bifa de la „se refacturează” nu ajunge cantitate la „facturat în plus”', () => {
    const lines = [invoiceLine(1, '10', true), invoiceLine(2, '3', false)];
    const typed = { 1: '1', 2: '2' };
    expect(creditQuantitiesOnReason(lines, typed, CreditReason.overInvoiced, CreditReason.toBeReinvoiced)).toEqual(typed);
    const kept = creditQuantitiesOnReason(lines, typed, CreditReason.toBeReinvoiced, CreditReason.overInvoiced);
    expect(kept).toEqual({ 2: '2' });
    expect(creditPicks(9, lines, CreditReason.overInvoiced, kept).map((p) => [p.sourceLineId, p.qty])).toEqual([[2, '2']]);
  });

  it('reducerea de preț se scrie și pe linia de imobilizare, dar nu pe cea luată din NIR', () => {
    const asset = (nonStockAssetKind: number, sourceDocumentType: string | null, netAmount = '100') =>
      ({ id: 1, lineKind: 2, netAmount, nonStockAssetKind, sourceDocumentType }) as unknown as InvoiceLine;
    expect(isRebatable(asset(1, null))).toBe(true);
    expect(isRebatable(asset(2, null))).toBe(true);
    expect(isRebatable(asset(1, 'Purchasing.GoodsReceipt'))).toBe(false);
    expect(isRebatable(asset(1, null, '-100'))).toBe(false);
  });

  it('reducerea de preț trimite valoarea fără TVA, numai pe liniile de marfă cu plus', () => {
    const goods = (id: number, lineKind: number, netAmount: string) => ({ id, lineKind, netAmount, nonStockAssetKind: 0 }) as unknown as InvoiceLine;
    const lines = [goods(1, 1, '100'), goods(2, 2, '30'), goods(3, 1, '-10'), goods(4, 1, '50'), goods(5, 1, '50')];
    expect(lines.map(isRebatable)).toEqual([true, false, false, true, true]);
    expect(rebatePicks(9, lines, { 1: '40,5', 2: '5', 3: '1', 4: '0', 5: 'abc' })).toEqual([{ invoiceId: 9, invoiceLineId: 1, netAmount: '40.5' }]);
    // Suma pleacă așa cum e scrisă: trecută prin număr, ar fi 9000000000.049999, iar serverul refuză a treia zecimală.
    expect(rebatePicks(9, lines, { 1: '9.000.000.000,05' })[0]?.netAmount).toBe('9000000000.05');
  });

  it('la intrarea și la ieșirea din „reducere de preț” se golește tot: cantitățile nu devin valori, nici invers', () => {
    const lines = [invoiceLine(1, '10', true), invoiceLine(2, '3', false)];
    const typed = { 1: '4', 2: '2' };
    expect(creditQuantitiesOnReason(lines, typed, CreditReason.overInvoiced, CreditReason.priceRebate)).toEqual({});
    expect(creditQuantitiesOnReason(lines, typed, null, CreditReason.priceRebate)).toEqual({});
    expect(creditQuantitiesOnReason(lines, typed, CreditReason.priceRebate, null)).toEqual({});
    expect(creditQuantitiesOnReason(lines, typed, CreditReason.priceRebate, CreditReason.priceRebate)).toEqual(typed);
  });

  it('alege tranzacția notei din factură: cea implicită, altfel prima; nu pe cea din retur sau manuală', () => {
    const tx = (id: number, behavior: string, isDefault: boolean) => ({ id, behavior, isDefault });
    const list = [tx(1, 'CreditNote.FromReturn', true), tx(2, 'CreditNote.FromInvoice', false), tx(3, 'CreditNote.FromInvoice', true)];
    expect(creditTransactionOf(list)?.id).toBe(3);
    expect(creditTransactionOf(list.slice(0, 2))?.id).toBe(2);
    expect(creditTransactionOf([tx(1, 'CreditNote.Discount', true)])).toBeUndefined();
  });

  it('trimite fișierul încărcat în base64', async () => {
    expect(await fileToBase64(new Blob(['<Invoice/>']))).toBe(btoa('<Invoice/>'));
  });
});
