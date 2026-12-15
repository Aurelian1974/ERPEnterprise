import { describe, expect, it } from 'vitest';
import { amountSign, decimalOf, decimalOrNull, minAmount, negateAmount, quantityText, sumAmounts } from './money';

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

describe('sumele și numerele trimise ca text (NET-25)', () => {
  it('schimbă semnul, compară și alege minimul exact', () => {
    expect(negateAmount('-12.50')).toBe('12.50');
    expect(negateAmount('0.00')).toBe('0.00');
    expect([amountSign('0.01'), amountSign('0.00'), amountSign('-3')]).toEqual([1, 0, -1]);
    expect(minAmount('100.10', '100.09')).toBe('100.09');
    expect(sumAmounts(['12.5000', '0.250000'])).toBe('12.75');
    expect(() => sumAmounts(['12.505'])).toThrow();
  });

  it('scrie numărul din interfață ca text zecimal, fără notație științifică', () => {
    expect(decimalOf(12)).toBe('12');
    expect(decimalOf(2.5)).toBe('2.5');
    expect(decimalOf(0.1 + 0.2)).toBe('0.3');
    expect(decimalOf(0.0000001)).toBe('0');
    expect(decimalOf(100)).toBe('100');
    expect(decimalOrNull(null)).toBeNull();
  });
});
