import { describe, expect, it } from 'vitest';
import { docTypeShort, documentRoute, manualScore } from './reportsApi';

describe('rapoarte și trasabilitate (A7)', () => {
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
