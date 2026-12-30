import { describe, expect, it } from 'vitest';
import { entryPath, sourceDocumentPath } from './sourceDocument';

describe('sourceDocumentPath', () => {
  it('opens the screen of a posted source document', () => {
    expect(sourceDocumentPath('Sales.Invoice', 12)).toBe('/vanzari/facturi/12');
    expect(sourceDocumentPath('Purchasing.GoodsReceipt', 5)).toBe('/achizitii/receptii/5');
    // Nota TVA-ului pus pe NIR la stornarea facturii sosite înaintea mărfii poartă Id-ul NIR-ului (R218).
    expect(sourceDocumentPath('Purchasing.ReceiptVat', 5)).toBe('/achizitii/receptii/5');
  });

  it('has no link for documents without a screen or without an id', () => {
    expect(sourceDocumentPath('Finance.FxDifference', 3)).toBeUndefined();
    expect(sourceDocumentPath('Sales.Invoice', null)).toBeUndefined();
    expect(sourceDocumentPath('toString', 1)).toBeUndefined();
  });

  it('opens the entry in its month', () => {
    expect(entryPath(81, '2026-10-12')).toBe('/finante/contabilitate/note?nota=81&luna=2026-10');
  });
});
