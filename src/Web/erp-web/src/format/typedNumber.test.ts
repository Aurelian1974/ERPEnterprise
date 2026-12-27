import { describe, expect, it } from 'vitest';
import { ambiguousNumberMessage, decimalForApi, isMoney, isQuantity, optionalDecimalForApi, typedDecimal, typedNumber, typedNumberError } from './typedNumber';

describe('numerele scrise de utilizator', () => {
  it.each([
    ['1500', '1500'],
    ['1 500', '1500'],
    ['1500,25', '1500.25'],
    ['1.500,25', '1500.25'],
    ['1.234.567,5', '1234567.5'],
    ['1500.25', '1500.25'],
    ['1.5', '1.5'],
    ['1.5000', '1.5000'],
    ['0.125', '0.125'],
    ['0,125', '0.125'],
    ['1,500', '1.500'],
    ['-1.500,5', '-1500.5'],
    ['-3', '-3'],
  ])('„%s” se citește %s', (text, expected) => {
    expect(typedDecimal(text)).toBe(expected);
    expect(ambiguousNumberMessage(text)).toBeUndefined();
  });

  it.each(['', ' ', 'abc', '1,2,3', '1.50,25', '12.34.567', ',5', '5,', '5.', '1e3', '+5'])('„%s” nu se poate citi', (text) => {
    expect(typedDecimal(text)).toBeUndefined();
    expect(typedNumber(text)).toBeNaN();
    expect(decimalForApi(text)).toBe(text.trim() === '' ? '' : `„${text}”`);
    expect(ambiguousNumberMessage(text)).toBeUndefined();
  });

  it.each([
    ['1.500', '„1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.'],
    ['12.345', '„12.345” se poate citi în două feluri. Scrieți 12345 sau 12,345.'],
    ['-2.000', '„-2.000” se poate citi în două feluri. Scrieți -2000 sau -2.'],
    ['12.345.678', '„12.345.678” are puncte la mii, fără zecimale. Scrieți 12345678.'],
  ])('„%s” se refuză, cu scrierile clare', (text, message) => {
    expect(typedDecimal(text)).toBeUndefined();
    expect(decimalForApi(text)).toBe(`„${text}”`);
    expect(ambiguousNumberMessage(text)).toBe(message);
    expect(typedNumberError('alt text')({ input: text })).toBe(message);
  });

  it('câmpul opțional gol pleacă fără valoare; cel necitibil nu, ca serverul să îl refuze', () => {
    expect([optionalDecimalForApi(' '), optionalDecimalForApi('abc'), optionalDecimalForApi('2,5')]).toEqual([null, '„abc”', '2.5']);
    expect(typedNumberError('alt text')({ input: 'abc' })).toBe('alt text');
  });

  it('cantitatea și suma au limitele coloanelor', () => {
    expect(['1.500,123456', '0', '1234567890123'].every(isQuantity)).toBe(true);
    expect(['1,1234567', '-1', '12345678901234', '1.500'].some(isQuantity)).toBe(false);
    expect(['1.500,25', '10'].every((text) => isMoney(text))).toBe(true);
    expect(['1,234', '-1', '1.500'].some((text) => isMoney(text))).toBe(false);
  });
});
