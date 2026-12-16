import { describe, expect, it } from 'vitest';
import {
  barWidth,
  maxDecimal,
  isDecimalText,
  absDecimal,
  addDecimals,
  amountSign,
  compareDecimals,
  decimalOf,
  decimalOrNull,
  minAmount,
  negateAmount,
  negateDecimal,
  positiveDecimal,
  quantityText,
  subtractDecimals,
  sumAmounts,
} from './money';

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

describe('adunări și scăderi exacte cu oricâte zecimale (R10)', () => {
  it('adună și scade fără erorile numerelor binare', () => {
    expect(addDecimals('0.1', '0.2', null, undefined, '')).toBe('0.3');
    expect(addDecimals('9007199254740993.01', '0.000001')).toBe('9007199254740993.010001');
    expect(subtractDecimals('1.50', '0.10', '0.4')).toBe('1');
    expect(subtractDecimals('2', '3.25')).toBe('-1.25');
    expect(subtractDecimals(null, '0.5')).toBe('-0.5');
  });

  it('compară, schimbă semnul și oprește restul la zero', () => {
    expect([compareDecimals('9', '10'), compareDecimals('2.50', '2.5'), compareDecimals('0.01'), compareDecimals('-3')]).toEqual([-1, 0, 1, -1]);
    expect([negateDecimal('12.50'), negateDecimal('0'), absDecimal('-0.075')]).toEqual(['-12.5', '0', '0.075']);
    expect([positiveDecimal('-2'), positiveDecimal('2.5')]).toEqual(['0', '2.5']);
  });

  it('refuză un text care nu e număr', () => {
    expect(() => addDecimals('1,5')).toThrow();
    expect(() => compareDecimals('1e3')).toThrow();
  });
});

describe('textul tastat (R10)', () => {
  it('recunoaște numai un număr zecimal complet, cu care adunările nu aruncă', () => {
    expect(['2.5', ' 12 ', '-3', '0.10000000000000', '.5'].map(isDecimalText)).toEqual([true, true, true, true, true]);
    expect(addDecimals('.5', '-.25')).toBe('0.25');
    expect(['', '.', '2.', '2a', '1,5', '0.12345678901', null, undefined].map(isDecimalText)).toEqual([false, false, false, false, false, false, false, false]);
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

  it('compară și adună orice zecimală a serverului, până la 28 de cifre după virgulă', () => {
    expect(compareDecimals('0.340416', '0.34041632625')).toBe(-1);
    expect(subtractDecimals('1', '0.0000000000000000000000000001')).toBe('0.9999999999999999999999999999');
  });

  it('lățimea barei e o parte din maxim, între 0 și 100', () => {
    const max = maxDecimal(['9.50', '10', '-3', null]);
    expect(max).toBe('10');
    expect(maxDecimal([])).toBe('0');
    expect(['5', '-3', '10', '0'].map((v) => barWidth(v, max))).toEqual([50, 0, 100, 0]);
    expect(barWidth('5', '0')).toBe(0);
  });
});
