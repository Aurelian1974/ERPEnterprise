import { describe, expect, it } from 'vitest';
import { bestSelection, pick, savedSelection, valueLines, type Comparison, type RequestLine } from './needsApi';

const line = (id: number, qty: number, price: number, approvedQty: number | null = null, lineStatus = 1) =>
  ({
    id,
    qty: String(qty),
    estimatedUnitPrice: String(price),
    approvedQty: approvedQty === null ? null : String(approvedQty),
    lineStatus,
  }) as unknown as RequestLine;

const comparison = {
  rfqId: 1,
  number: 'CO 0056',
  basis: 1,
  awardedValueRon: '0',
  incumbentValueRon: null,
  suppliers: [],
  lines: [
    {
      rfqLineId: 10,
      lineNumber: 1,
      label: 'FOLIE23',
      qty: '480',
      quotesReceived: 3,
      bestQuotationLineId: 201,
      bestComparablePriceRon: '37.21',
      candidates: [
        { quotationLineId: 101, awardedQty: '0' },
        { quotationLineId: 201, awardedQty: '0' },
      ],
    },
    {
      rfqLineId: 20,
      lineNumber: 2,
      label: 'BANDA48',
      qty: '960',
      quotesReceived: 3,
      bestQuotationLineId: 303,
      bestComparablePriceRon: '4.02',
      candidates: [
        { quotationLineId: 103, awardedQty: '0' },
        { quotationLineId: 303, awardedQty: '0' },
      ],
    },
  ],
} as unknown as Comparison;

describe('necesar și oferte (A2)', () => {
  it('valoarea referatului folosește cantitatea aprobată și ignoră liniile respinse', () => {
    expect(valueLines([line(1, 40, 25, 30), line(2, 10, 100), line(3, 5, 50, null, 2)])).toEqual([
      { qty: '30', estimatedUnitPrice: '25' },
      { qty: '10', estimatedUnitPrice: '100' },
    ]);
  });

  it('pornește de la cea mai bună ofertă pe fiecare linie, pentru toată cantitatea', () => {
    expect(bestSelection(comparison)).toEqual([
      { rfqLineId: 10, quotationLineId: 201, qty: '480', reason: null },
      { rfqLineId: 20, quotationLineId: 303, qty: '960', reason: null },
    ]);
    expect(savedSelection(comparison)).toEqual([]);
  });

  it('alegerea altei oferte pe o linie păstrează motivul scris și celelalte linii', () => {
    const selection = [
      { rfqLineId: 10, quotationLineId: 201, qty: '480', reason: null },
      { rfqLineId: 20, quotationLineId: 303, qty: '960', reason: 'minim de comandă' },
    ];
    const line2 = comparison.lines[1];
    if (line2 === undefined) throw new Error('lipsește linia');
    expect(pick(selection, line2, 103)).toEqual([selection[0], { rfqLineId: 20, quotationLineId: 103, qty: '960', reason: 'minim de comandă' }]);
  });

  it('atribuirea salvată vine cu cantitatea și motivul ei', () => {
    const saved = {
      ...comparison,
      lines: comparison.lines.map((l) => ({
        ...l,
        candidates: l.candidates.map((c) => (c.quotationLineId === 103 ? { ...c, awardedQty: '960', awardReason: 'minim de comandă' } : c)),
      })),
    };
    expect(savedSelection(saved)).toEqual([{ rfqLineId: 20, quotationLineId: 103, qty: '960', reason: 'minim de comandă' }]);
  });
});
