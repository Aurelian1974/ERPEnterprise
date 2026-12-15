import { describe, expect, it } from 'vitest';
import { inUseOperationErrors, operationLines, operationRecoveries, type InUseOperationDraft, type InUseOperationLineDraft } from './inUseApi';

// Mișcările în folosință (02.15 M6 3.2-3.4; pasul M6.3): regulile ciornei de transfer, restituire, casare și lipsă.

const line = (patch: Partial<InUseOperationLineDraft> = {}): InUseOperationLineDraft => ({
  lineNumber: 1,
  recordId: 10,
  label: 'MON · Monitor',
  available: '3',
  quantity: '2',
  toEmployeeId: null,
  toLocationId: null,
  toCostCenterId: null,
  condition: null,
  treatment: null,
  chargeEmployeeId: null,
  chargePartner: null,
  chargeAmount: '',
  dueDate: '',
  decisionRef: '',
  ...patch,
});
const draft = (kind: number, lines: InUseOperationLineDraft[], patch: Partial<InUseOperationDraft> = {}): InUseOperationDraft => ({
  transactionTypeId: 7,
  kind,
  date: '2026-12-11',
  reason: '',
  notes: '',
  lines,
  members: [],
  ...patch,
});

describe('mișcările în folosință (M6.3)', () => {
  it('centrul de cost al liniei pleacă la transfer și la lipsa imputată (venitul 7581), nu la celelalte tratamente', () => {
    const cc = (kind: number, treatment: number | null) => operationLines(draft(kind, [line({ toCostCenterId: 12, treatment })]))[0]?.toCostCenterId;
    expect(cc(1, null)).toBe(12);
    expect(cc(4, 1)).toBe(12);
    expect(cc(4, 2)).toBeNull();
    expect(cc(3, null)).toBeNull();
  });

  it('ciorna cere tranzacția, data, liniile și o cantitate pozitivă cel mult cât e în folosință', () => {
    expect(inUseOperationErrors(draft(1, [], { transactionTypeId: null, date: '' }))).toEqual([
      'fa.inuse.op.transactionRequired',
      'fa.mvm.dateRequired',
      'fa.mvm.linesRequired',
    ]);
    expect(inUseOperationErrors(draft(3, [line({ quantity: '0' })], { members: [{ employeeId: 1, isChairman: true }] }))).toEqual(['fa.inuse.quantityInvalid']);
    expect(inUseOperationErrors(draft(3, [line({ quantity: '3,5' })], { members: [{ employeeId: 1, isChairman: true }] }))).toEqual([
      'fa.inuse.op.quantityExceeds',
    ]);
  });

  it('transferul cere primitorul, restituirea magazia, casarea comisia', () => {
    expect(inUseOperationErrors(draft(1, [line()]))).toEqual(['fa.inuse.op.receiverRequired']);
    expect(inUseOperationErrors(draft(1, [line({ toLocationId: 4 })]))).toEqual([]);
    expect(inUseOperationErrors(draft(2, [line({ toEmployeeId: 5 })]))).toEqual(['fa.inuse.op.locationRequired']);
    expect(inUseOperationErrors(draft(3, [line()]))).toEqual(['fa.inuse.op.committeeRequired']);
  });

  it('lipsa cere tratamentul, iar cea imputată persoana și o valoare pozitivă', () => {
    expect(inUseOperationErrors(draft(4, [line()]))).toEqual(['fa.inuse.op.treatmentRequired']);
    expect(inUseOperationErrors(draft(4, [line({ treatment: 1, chargeAmount: '100' })]))).toEqual(['fa.inuse.op.chargeRequired']);
    expect(inUseOperationErrors(draft(4, [line({ treatment: 1, chargePartner: { id: 2, name: 'T' }, chargeAmount: '0' })]))).toEqual([
      'fa.inuse.op.chargeRequired',
    ]);
    expect(inUseOperationErrors(draft(4, [line({ treatment: 1, chargeEmployeeId: 9, chargeAmount: '1100' })]))).toEqual([]);
    expect(inUseOperationErrors(draft(4, [line({ treatment: 2 })]))).toEqual([]);
  });
  it('casarea trimite materialele recuperate cu gestiunea și le verifică (plan 5.1, E16)', () => {
    const base: InUseOperationDraft = {
      transactionTypeId: 5,
      kind: 3,
      date: '2026-12-13',
      reason: '',
      notes: '',
      lines: [],
      members: [{ employeeId: 1, isChairman: true }],
    };
    const material = { itemVariantId: 9, label: 'FIER · Fier vechi', uomCode: 'kg', qty: '12,5', unitPrice: '1,20' };
    expect(operationRecoveries({ ...base, warehouseId: 4, recoveries: [material] })).toEqual({
      recoveryWarehouseId: 4,
      recoveries: [{ itemVariantId: 9, qty: '12.5', unitPrice: '1.2' }],
    });
    expect(operationRecoveries({ ...base, kind: 2, warehouseId: 4, recoveries: [material] })).toEqual({ recoveryWarehouseId: null, recoveries: [] });
    expect(inUseOperationErrors({ ...base, recoveries: [material] })).toContain('fa.imf.recoveryWarehouseRequired');
    expect(inUseOperationErrors({ ...base, warehouseId: 4, recoveries: [{ ...material, qty: '0' }] })).toContain('fa.imf.recoveryQtyInvalid');
  });
});
