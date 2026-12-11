import { describe, expect, it } from 'vitest';
import { bookOf, disposalErrors, needsApproval, type DisposalDraft } from './disposalsApi';

// Ieșirile (02.15 M5.1): erorile de formă ale ciornei casării, valorile pe regim și aprobarea cerută.

const draft = (patch: Partial<DisposalDraft> = {}): DisposalDraft => ({
  transactionTypeId: 1, date: '2026-12-15', reasonId: null, notes: '',
  assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Stivuitor Balkancar' }],
  members: [{ employeeId: 7, isChairman: true, role: 'Președinte' }], ...patch,
});

describe('ciorna ieșirii', () => {
  it('cere data, cel puțin o fișă și o comisie fără repetări, cu un singur președinte', () => {
    expect(disposalErrors(draft())).toEqual([]);
    expect(disposalErrors(draft({ date: '', assets: [] }))).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
    expect(disposalErrors(draft({ members: [{ employeeId: null, isChairman: false, role: '' }] }))).toEqual(['fa.pif.memberRequired']);
    expect(disposalErrors(draft({ members: [{ employeeId: 7, isChairman: true, role: '' }, { employeeId: 7, isChairman: true, role: '' }] })))
      .toEqual(['fa.pif.oneChairman', 'fa.pif.duplicateMember']);
  });

  it('găsește valorile liniei pe regim și cere aprobarea numai la casare și trecerea în OB', () => {
    const books = [{ lineId: 1, bookCode: 'BOOK', grossValue: 64300, accumulatedDepreciation: 64300, exitDepreciation: 0, exitMonths: 0, impairment: 0,
      revaluationReserve: 0, netValue: 0 }];
    expect(bookOf(books, 1, 'BOOK')?.grossValue).toBe(64300);
    expect(bookOf(books, 1, 'TAX')).toBeUndefined();
    expect([needsApproval('SCRAP'), needsApproval('TO_OB'), needsApproval('SALE')]).toEqual([true, true, false]);
  });
});
