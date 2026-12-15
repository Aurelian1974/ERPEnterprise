import { describe, expect, it } from 'vitest';
import { emptySubsidy, subsidyBody, subsidyErrors } from './SubsidiesTab';

// Subvențiile pe fișă (02.15 M7, răspunsul 14 al contabilului): erorile de formă și corpul trimis serverului.

describe('subvențiile pentru investiții', () => {
  it('cere valoare pozitivă, data acordării și documentul', () => {
    expect(subsidyErrors(emptySubsidy)).toEqual(['fa.subsidy.amountInvalid', 'fa.subsidy.dateRequired', 'fa.subsidy.documentRequired']);
    expect(subsidyErrors({ ...emptySubsidy, amount: '0', grantDate: '2026-12-01', documentRef: 'C-1' })).toEqual(['fa.subsidy.amountInvalid']);
    expect(subsidyErrors({ ...emptySubsidy, amount: '6.000,50', grantDate: '2026-12-01', documentRef: 'C-1' })).toEqual([]);
  });

  it('trimite contul, valoarea și observațiile goale ca null', () => {
    expect(subsidyBody(7, { subsidyAccount: '4752', amount: '6.000,50', grantDate: '2026-12-01', documentRef: ' C-1 ', notes: ' ' })).toEqual({
      assetId: 7,
      subsidyAccount: '4752',
      amount: '6000.5',
      grantDate: '2026-12-01',
      documentRef: 'C-1',
      notes: null,
    });
  });
});
