import { describe, expect, it } from 'vitest';
import { docTypeShort, documentRoute, manualScore, priceHistorySeries, type PricePoint } from './reportsApi';

describe('rapoarte și trasabilitate (A7)', () => {
  it('istoricul prețurilor: o serie de preț facturat pe furnizor și una punctată de cost complet din recepții, în ordinea datelor', () => {
    const point = (date: string, factType: number, partnerId: number, unitPriceRon: number, unitCostRon: number | null): PricePoint => ({
      date,
      factType,
      partnerId,
      partnerName: partnerId === 1 ? 'Ambalaje Vest' : 'Shenzhen Pack',
      docType: 'Purchasing.SupplierInvoice',
      docId: 1,
      qtyBase: '10',
      unitPriceRon: String(unitPriceRon),
      unitCostRon: unitCostRon === null ? null : String(unitCostRon),
    });
    const series = priceHistorySeries([
      point('2026-11-03', 3, 1, 3.6, null),
      point('2026-06-10', 3, 1, 3.4, null),
      point('2026-08-01', 2, 2, 2.1, 2.9),
      point('2026-08-01', 2, 1, 3.4, null),
    ]);
    expect(series.map((s) => [s.key, s.dashed])).toEqual([
      ['p-1', false],
      ['c-2', true],
    ]);
    expect(series[0]?.points.map((p) => [p.x.getMonth(), p.y])).toEqual([
      [5, 3.4],
      [10, 3.6],
    ]);
    expect(series[1]?.name).toContain('Shenzhen Pack');
    expect(series[1]?.points[0]?.y).toBe(2.9);
  });

  it('media criteriilor 3,8 din 5 dă 70,0 din 100, ca în EVF 0012', () => {
    expect(manualScore([5, 4, 4, 3, 3])).toBe(70);
    expect(manualScore([null, undefined])).toBeNull();
    expect(manualScore([1, 5])).toBe(50);
  });

  it('nodurile drumului deschid fișa documentului, cele fără fișă rămân text', () => {
    expect(documentRoute('Purchasing.GoodsReceipt', 7)).toBe('/achizitii/receptii/7');
    expect(documentRoute('Purchasing.SupplierCreditNote', 9)).toBe('/achizitii/facturi/9');
    expect(documentRoute('Inventory.LandedCost', 3)).toBeNull();
    expect(docTypeShort('Purchasing.ReceiptReport')).toBe('ReceiptReport');
  });
});
