import { describe, expect, it } from 'vitest';
import { allowedResolutions, DIFF, differenceKey, draftOf, RES, resolutionBody, resolutionProblem, type Difference } from './differencesApi';

// Diferențele inventarului (02.15 M7 3.3; pasul M7.3; M7-A3): matricea rezolvărilor ca pe server, verificarea formularului și corpul trimis.

const diff = (over: Partial<Difference>): Difference =>
  ({
    assetCountLineId: 5,
    assetCountScanId: null,
    differenceKind: DIFF.MISSING,
    lineKind: 1,
    assetId: 9,
    inUseRecordId: null,
    thirdPartyAssetId: null,
    labelCode: 'MF 000402',
    name: 'Videoproiector',
    expectedLocationId: 10,
    expectedLocationName: 'Sala',
    foundLocationId: null,
    foundLocationName: null,
    expectedEmployeeId: null,
    expectedEmployeeName: null,
    expectedQuantity: '1',
    foundQuantity: null,
    quantity: '1',
    bookValue: '1200.00',
    condition: null,
    resolutionKind: null,
    chargeEmployeeId: null,
    chargeEmployeeName: null,
    chargeAmount: null,
    fairValue: null,
    assetGroupId: null,
    reason: null,
    documentType: null,
    documentId: null,
    documentNumber: null,
    documentValidated: null,
    ...over,
  }) as Difference;

describe('rezolvările diferențelor', () => {
  it('permite numai rezolvările potrivite felului diferenței și al bunului', () => {
    expect(allowedResolutions({ differenceKind: DIFF.MISSING, lineKind: 1 })).toEqual([1, 2, 9, 10]);
    expect(allowedResolutions({ differenceKind: DIFF.MISSING, lineKind: 3 })).toEqual([8, 9]);
    expect(allowedResolutions({ differenceKind: DIFF.OTHER, lineKind: 2 })).toContain(RES.MOVE);
    expect(allowedResolutions({ differenceKind: DIFF.CONDITION, lineKind: 2 })).not.toContain(RES.IMPAIRMENT);
    expect(allowedResolutions({ differenceKind: DIFF.EXTRA, lineKind: null })).toEqual([3, 8, 9]);
  });

  it('cere persoana și suma la imputare, motivul la fără acțiune și grupa cu valoarea justă la plusul extra', () => {
    const missing = diff({});
    expect(resolutionProblem(missing, { ...draftOf(missing), resolutionKind: RES.MOVE })).toBe('fa.diff.problem.kind');
    expect(resolutionProblem(missing, { ...draftOf(missing), resolutionKind: RES.CHARGED, chargeEmployeeId: 3 })).toBe('fa.diff.problem.charge');
    expect(resolutionProblem(missing, { ...draftOf(missing), resolutionKind: RES.CHARGED, chargeEmployeeId: 3, chargeAmount: '1.200,50' })).toBeUndefined();
    expect(resolutionProblem(missing, { ...draftOf(missing), resolutionKind: RES.SCAN_ERROR })).toBe('fa.diff.problem.reason');
    const resolved = diff({ resolutionKind: RES.SCAN_ERROR, reason: 'x' });
    expect(resolutionProblem(missing, { ...draftOf(missing), resolutionKind: null })).toBeUndefined();
    expect(resolutionProblem(resolved, { ...draftOf(resolved), resolutionKind: null })).toBe('fa.diff.problem.cleared');
    const extra = diff({ assetCountLineId: null, assetCountScanId: 44, differenceKind: DIFF.EXTRA, lineKind: null });
    expect(resolutionProblem(extra, { ...draftOf(extra), resolutionKind: RES.SURPLUS, fairValue: '600' })).toBe('fa.diff.problem.surplus');
    expect(resolutionProblem(extra, { ...draftOf(extra), resolutionKind: RES.SURPLUS, fairValue: '600', assetGroupId: 2 })).toBeUndefined();
    const worn = diff({ differenceKind: DIFF.CONDITION, condition: 3 });
    expect(resolutionProblem(worn, { ...draftOf(worn), resolutionKind: RES.IMPAIRMENT })).toBe('fa.diff.problem.recoverable');
    expect(resolutionBody(worn, { ...draftOf(worn), resolutionKind: RES.IMPAIRMENT, fairValue: '400' }).fairValue).toBe('400');
  });

  it('trimite numai câmpurile rezolvării alese, cu suma în format românesc convertită', () => {
    const missing = diff({});
    const body = resolutionBody(missing, { ...draftOf(missing), resolutionKind: RES.CHARGED, chargeEmployeeId: 3, chargeAmount: '1.200,50', fairValue: '9' });
    expect(body).toMatchObject({ assetCountLineId: 5, differenceKind: 1, resolutionKind: 1, chargeEmployeeId: 3, chargeAmount: '1200.5', fairValue: null });
    expect(differenceKey(missing)).toBe('L5-1');
    expect(differenceKey(diff({ assetCountLineId: null, assetCountScanId: 44, differenceKind: DIFF.EXTRA }))).toBe('S44');
  });
});
