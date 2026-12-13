import { describe, expect, it } from 'vitest';
import { quantityText, sumAmounts } from './money';

// Sumele ca text de pe server (UI-05; plan 5.1, E19b): adunate exact, fara erorile lui number.

describe('sumele ca text', () => {
  it('adună exact, cu două zecimale, sărind valorile lipsă', () => {
    expect(sumAmounts(['0.10', '0.20'])).toBe('0.30');
    expect(sumAmounts(['1200.00', null, '35.5', undefined, '-0.05'])).toBe('1235.45');
    expect(sumAmounts([])).toBe('0.00');
    expect(sumAmounts(['-10.00', '2.50'])).toBe('-7.50');
  });

  it('refuză un text care nu e sumă', () => {
    expect(() => sumAmounts(['1,5'])).toThrow();
  });

  it('afișează cantitatea cu virgulă', () => {
    expect(quantityText('2.5')).toBe('2,5');
    expect(quantityText(null)).toBe('—');
  });
});
