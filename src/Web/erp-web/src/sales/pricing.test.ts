import { describe, expect, it } from 'vitest';
import { Direction, inEffect, roundingText, shownVariation, targetText } from './pricingApi';

describe('pricing helpers (V2.1)', () => {
  it('a line is in effect between its dates, open-ended when it has no end', () => {
    expect(inEffect({ validFrom: '2026-12-01', validTo: null }, '2026-12-04')).toBe(true);
    expect(inEffect({ validFrom: '2026-12-05', validTo: null }, '2026-12-04')).toBe(false);
    expect(inEffect({ validFrom: '2026-11-01', validTo: '2026-12-03' }, '2026-12-04')).toBe(false);
    expect(inEffect({ validFrom: '2026-11-01', validTo: '2026-12-04' }, '2026-12-04')).toBe(true);
  });

  it('the target is the variant, or the model when the line has no variant', () => {
    expect(targetText({ itemVariantId: 5, variantCode: 'V1', variantName: 'Apă 0,5', itemCode: 'A', itemName: 'Apă' })).toBe('V1 · Apă 0,5');
    expect(targetText({ itemVariantId: null, variantCode: null, variantName: null, itemCode: 'A', itemName: 'Apă' })).toBe('A · Apă');
  });

  it('a corrected price keeps the last variation of its row until the server answers for the new one (UI-12)', () => {
    const row = { key: 'a', oldPrice: '1.8', newPrice: '1,9', served: { newPrice: '1,8', changePct: '0' } };
    expect(shownVariation(row, undefined)).toBe('0');
    expect(shownVariation(row, { a: '2.8' })).toBe('2.8');
    expect(shownVariation({ ...row, newPrice: '1,8' }, { a: '2.8' })).toBe('0');
    expect(shownVariation(row, null)).toBeNull();
    expect(shownVariation({ ...row, newPrice: 'x' }, { a: '2.8' })).toBeNull();
    expect(shownVariation({ ...row, oldPrice: null }, { a: '2.8' })).toBeNull();
  });

  it('the rounding text shows the step, the ending and the direction', () => {
    expect(roundingText({ roundingStep: '0.05', roundingEnding: null, roundingDirection: Direction.nearest })).toBe('0,05 ≈');
    expect(roundingText({ roundingStep: '1', roundingEnding: '0.99', roundingDirection: Direction.up })).toBe('1 / ,99 ↑');
    expect(roundingText({ roundingStep: null, roundingEnding: null, roundingDirection: null })).toBeNull();
  });
});
