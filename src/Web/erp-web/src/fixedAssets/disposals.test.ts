import { describe, expect, it } from 'vitest';
import { bookOf, disposalErrors, investmentAccountValid, isManualKind, needsApproval, type DisposalDraft } from './disposalsApi';

// Ieșirile (02.15 M5.1, M5.2, M5.5): erorile de formă ale ciornei casării (cu materialele recuperate), ale donației și aportului, valorile pe regim
// și aprobarea cerută.

const draft = (patch: Partial<DisposalDraft> = {}): DisposalDraft => ({
  kind: 'SCRAP', transactionTypeId: 1, date: '2026-12-15', reasonId: null, notes: '', partner: null, contractRef: '', isSponsorship: false,
  investmentAccountCode: '', assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Stivuitor Balkancar', incomeAmount: '' }],
  members: [{ employeeId: 7, isChairman: true, role: 'Președinte' }], warehouseId: null, recoveries: [], ...patch,
});

describe('ciorna ieșirii', () => {
  it('cere data, cel puțin o fișă și o comisie fără repetări, cu un singur președinte', () => {
    expect(disposalErrors(draft())).toEqual([]);
    expect(disposalErrors(draft({ date: '', assets: [] }))).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
    expect(disposalErrors(draft({ members: [{ employeeId: null, isChairman: false, role: '' }] }))).toEqual(['fa.pif.memberRequired']);
    expect(disposalErrors(draft({ members: [{ employeeId: 7, isChairman: true, role: '' }, { employeeId: 7, isChairman: true, role: '' }] })))
      .toEqual(['fa.pif.oneChairman', 'fa.pif.duplicateMember']);
  });

  it('cere gestiunea, cantitatea pozitivă și prețul cel puțin zero pentru materialele recuperate', () => {
    const metal = { itemVariantId: 5, label: 'FIER-VECHI · Fier vechi', uomCode: 'kg', qty: '1700', unitPrice: '0,50' };
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [metal] }))).toEqual([]);
    expect(disposalErrors(draft({ recoveries: [metal] }))).toEqual(['fa.imf.recoveryWarehouseRequired']);
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [{ ...metal, qty: '0', unitPrice: '-1' }] })))
      .toEqual(['fa.imf.recoveryQtyInvalid', 'fa.imf.recoveryPriceInvalid']);
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [{ ...metal, unitPrice: '0' }] }))).toEqual([]);
  });

  it('cere beneficiarul și contractul la donație, iar la aport și contul titlurilor și valoarea de aport', () => {
    const partner = { id: 9, name: 'Asociația Exemplu' };
    expect(disposalErrors(draft({ kind: 'DONATION', members: [] }))).toEqual(['fa.imf.partnerRequired', 'fa.imf.contractRequired']);
    expect(disposalErrors(draft({ kind: 'DONATION', members: [], partner, contractRef: 'C-14', isSponsorship: true }))).toEqual([]);
    expect(disposalErrors(draft({ kind: 'CONTRIBUTION', members: [], partner, contractRef: 'AGA 3', investmentAccountCode: '267' })))
      .toEqual(['fa.imf.investmentAccountInvalid', 'fa.imf.contributionValueInvalid']);
    const contribution = draft({ kind: 'CONTRIBUTION', members: [], partner, contractRef: 'AGA 3', investmentAccountCode: '263.1',
      assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Presă', incomeAmount: '16.000,00' }] });
    expect(disposalErrors(contribution)).toEqual([]);
    expect([investmentAccountValid('265'), investmentAccountValid('261.01'), investmentAccountValid('2651'), investmentAccountValid('264')])
      .toEqual([true, true, false, false]);
    expect([isManualKind('DONATION'), isManualKind('CONTRIBUTION'), isManualKind('SALE')]).toEqual([true, true, false]);
  });

  it('găsește valorile liniei pe regim și cere aprobarea numai la casare și trecerea în OB', () => {
    const books = [{ lineId: 1, bookCode: 'BOOK', grossValue: 64300, accumulatedDepreciation: 64300, exitDepreciation: 0, exitMonths: 0, impairment: 0,
      revaluationReserve: 0, netValue: 0 }];
    expect(bookOf(books, 1, 'BOOK')?.grossValue).toBe(64300);
    expect(bookOf(books, 1, 'TAX')).toBeUndefined();
    expect([needsApproval('SCRAP'), needsApproval('TO_OB'), needsApproval('SALE')]).toEqual([true, true, false]);
  });
});
