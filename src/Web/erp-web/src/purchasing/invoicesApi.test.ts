import { describe, expect, it } from 'vitest';
import { fileToBase64, invoiceLabel, needsDecision, type InvoiceMatch } from './invoicesApi';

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

  it('trimite fișierul încărcat în base64', async () => {
    expect(await fileToBase64(new Blob(['<Invoice/>']))).toBe(btoa('<Invoice/>'));
  });
});
