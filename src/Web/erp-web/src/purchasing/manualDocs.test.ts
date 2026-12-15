import { describe, expect, it } from 'vitest';
import {
  DocKind,
  emptyManualLine,
  manualHasErrors,
  newManualHeader,
  toSaveManualNote,
  toSaveManualReceipt,
  validateManual,
  type ManualLine,
} from './manualDocs';

const filled = (over: Partial<ManualLine> = {}): ManualLine => ({ ...emptyManualLine(), itemVariantId: 7, uomId: 2, qty: '12,5', ...over });
const header = (over = {}) => ({ ...newManualHeader('2026-11-27', 4), partnerId: 3, partnerName: 'F', warehouseId: 9, docNo: 'IC 5530', ...over });

describe('NIR manual (NIR-MAN)', () => {
  it('cere furnizor, gestiune, document al furnizorului si cel putin o linie completa', () => {
    const e = validateManual(newManualHeader('2026-11-27', null), [emptyManualLine()], 'receipt');
    expect(Object.keys(e.header).sort()).toEqual(['docNo', 'partnerId', 'transaction', 'warehouseId']);
    expect([...e.lines.values()][0]).toEqual({ variant: true, qty: true });
    expect(validateManual(header(), [filled()], 'receipt')).toMatchObject({ header: {} });
    expect(manualHasErrors(validateManual(header(), [filled()], 'receipt'))).toBe(false);
    expect(validateManual(header(), [], 'receipt').header.lines).toBe('required');
  });

  it('fara document al furnizorului nu cere numarul si nu-l trimite', () => {
    const h = header({ docKind: DocKind.none, docNo: '' });
    expect(manualHasErrors(validateManual(h, [filled()], 'receipt'))).toBe(false);
    const body = toSaveManualReceipt(h, [filled()]);
    expect(body.docKind).toBe(3);
    expect(body.supplierDocNo).toBeNull();
    expect(body.supplierDocDate).toBeNull();
  });

  it('trimite cantitatea numerica, pretul gol ca „din lista furnizorului” si NIR nou', () => {
    const body = toSaveManualReceipt(header(), [filled({ unitPrice: '' }), filled({ unitPrice: '1,2100' })]);
    expect(body.id).toBeNull();
    expect(body.transactionTypeId).toBe(4);
    expect(body.lines[0]).toMatchObject({ id: null, countedQty: '12.5', unitPrice: null, itemVariantId: 7 });
    expect(body.lines[1]?.unitPrice).toBe('1.21');
  });

  it('refuza cantitatea zero sau pretul invalid', () => {
    const l = filled({ qty: '0', unitPrice: 'abc' });
    expect(validateManual(header(), [l], 'receipt').lines.get(l.key)).toEqual({ qty: true, price: true });
  });
});

describe('aviz manual (AV-MAN)', () => {
  it('cere intotdeauna numarul si data avizului', () => {
    const e = validateManual(header({ docNo: '', docDate: '', docKind: DocKind.none }), [filled()], 'note');
    expect(Object.keys(e.header).sort()).toEqual(['docDate', 'docNo']);
  });

  it('trimite documentul, transportul si lotul declarat', () => {
    const body = toSaveManualNote(header({ vehicleNo: 'CJ12ABC', driverName: ' ', transportUit: '' }), [filled({ lot: 'L2611-26', expiry: '2027-11-24' })]);
    expect(body).toMatchObject({ id: null, supplierDocNo: 'IC 5530', vehicleNo: 'CJ12ABC', driverName: null, transportUit: null });
    expect(body.lines?.[0]).toMatchObject({ qty: '12.5', declaredLotCode: 'L2611-26', declaredExpiryDate: '2027-11-24' });
  });
});
