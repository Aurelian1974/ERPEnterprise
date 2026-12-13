import { describe, expect, it } from 'vitest';
import { RESOLUTIONS, documentLink, documentPlan, isThirdParty, locationsFor, resolutionsFor } from './handoverApi';

describe('predarea la plecare (M6.6, m6-04)', () => {
  it('alege documentul după fel și rezolvare', () => {
    expect(documentPlan('MF', 1)).toMatchObject({ transactionCode: 'BMF-MAN', documentType: 'FixedAssets.AssetTransfer', needsLocation: false });
    expect(documentPlan('MF', 4).transactionCode).toBe('IMF-LIP');
    expect(documentPlan('MF', 5).transactionCode).toBe('IMF-CAS');
    expect(documentPlan('OB', 1)).toMatchObject({ transactionCode: 'OBT-MAN', needsLocation: false });
    expect(documentPlan('OB', 2)).toMatchObject({ transactionCode: 'OBR-MAN', documentType: 'FixedAssets.InUseReturn', needsLocation: true });
    expect(documentPlan('OB', 3)).toMatchObject({ transactionCode: 'OBT-MAN', needsLocation: true });
    expect(documentPlan('OB', 4).transactionCode).toBe('OBC-LIP');
    expect(documentPlan('OB', 5)).toMatchObject({ transactionCode: 'OBC-MAN', documentType: 'FixedAssets.InUseWriteOff' });
  });

  it('bunurile terților (BT, M7.7b) au doar predarea, restituirea și rămânerea pe locație', () => {
    expect(resolutionsFor('BT')).toEqual([1, 2, 3]);
    expect(resolutionsFor('MF')).toBe(RESOLUTIONS);
    expect(isThirdParty('BT')).toBe(true);
    expect(isThirdParty('OB')).toBe(false);
  });

  it('restituirea oferă numai locațiile de depozitare, la mijloace fixe și la obiecte de inventar', () => {
    const locations = [{ id: 1, isInUseStorage: true }, { id: 2, isInUseStorage: false }, { id: 3 }];
    expect(locationsFor(2, locations).map((l) => l.id)).toEqual([1]);
    expect(locationsFor(3, locations)).toBe(locations);
  });

  it('leagă documentul de ecranul lui', () => {
    expect(documentLink(null, null)).toBeUndefined();
    expect(documentLink('FixedAssets.AssetDisposal', 7)).toBe('/mijloace-fixe/iesiri?id=7');
    expect(documentLink('FixedAssets.InUseReturn', 3)).toBe('/mijloace-fixe/miscari-folosinta?id=3');
  });
});
