import { describe, expect, it } from 'vitest';
import type { ReceiptLine } from './receiptsApi';
import { returnPicks, toSaveReturn, type ReturnDetail } from './returnsApi';

const line = (id: number, uomFactor: number) => ({ id, uomFactor }) as unknown as ReceiptLine;

describe('returul la furnizor (A4 4.11)', () => {
  it('trimite doar liniile cu cantitate pozitivă, în UM-ul liniei', () => {
    const picks = returnPicks(7, [line(1, 1), line(2, 12), line(3, 1)], { 1: '2,5', 2: '1', 3: '0' });
    expect(picks).toEqual([
      { sourceDocumentType: 'Purchasing.GoodsReceipt', sourceDocumentId: 7, sourceLineId: 1, qty: '2.5', amount: null, amountRon: null },
      { sourceDocumentType: 'Purchasing.GoodsReceipt', sourceDocumentId: 7, sourceLineId: 2, qty: '1', amount: null, amountRon: null },
    ]);
    expect(returnPicks(7, [line(1, 1)], { 1: 'abc' })).toEqual([]);
  });

  it('păstrează rândul de urmărire al liniilor din NIR și prețul doar pe cele manuale', () => {
    const detail = {
      header: {
        id: 5,
        partnerId: 1,
        warehouseId: 2,
        returnDate: '2026-12-02',
        currencyCode: 'RON',
        reasonId: null,
        reason: 'Defect',
        expectCreditNote: true,
        transportUit: null,
        vehicleNo: null,
        driverName: null,
        notes: null,
        rowVersion: 'AAA=',
      },
      lines: [
        { id: 10, sourceTrackingId: 99, itemVariantId: 3, uomId: 4, qty: '5', lotId: 8, serialId: null, unitPrice: '2', vatRateId: 1 },
        { id: 11, sourceTrackingId: null, itemVariantId: 6, uomId: 4, qty: '1', lotId: null, serialId: null, unitPrice: '9', vatRateId: 2 },
      ],
    } as unknown as ReturnDetail;
    const save = toSaveReturn(detail, { 10: '3' });
    expect(save.lines).toEqual([
      { sourceTrackingId: 99, itemVariantId: 3, uomId: 4, qty: '3', lotId: 8, serialId: null, unitPrice: null, vatRateId: null },
      { sourceTrackingId: null, itemVariantId: 6, uomId: 4, qty: '1', lotId: null, serialId: null, unitPrice: '9', vatRateId: 2 },
    ]);
    expect(save.rowVersion).toBe('AAA=');
  });
});
