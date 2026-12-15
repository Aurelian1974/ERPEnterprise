import { describe, expect, it } from 'vitest';
import { Direction, changePct, inEffect, marginPct, roundingText, targetText } from './pricingApi';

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

  it('change and margin percentages have one decimal and need a base', () => {
    expect(changePct(1.8, 1.85)).toBe(2.8);
    expect(changePct(null, 2)).toBeNull();
    expect(changePct(0, 2)).toBeNull();
    expect(marginPct(2, 1.5)).toBe(25);
    expect(marginPct(2, null)).toBeNull();
  });

  it('the rounding text shows the step, the ending and the direction', () => {
    expect(roundingText({ roundingStep: '0.05', roundingEnding: null, roundingDirection: Direction.nearest })).toBe('0,05 ≈');
    expect(roundingText({ roundingStep: '1', roundingEnding: '0.99', roundingDirection: Direction.up })).toBe('1 / ,99 ↑');
    expect(roundingText({ roundingStep: null, roundingEnding: null, roundingDirection: null })).toBeNull();
  });
});
