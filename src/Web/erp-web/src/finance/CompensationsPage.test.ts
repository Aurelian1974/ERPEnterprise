import { describe, expect, it } from 'vitest';
import { balanceOf, draftInputs, parseLineAmount } from './CompensationsPage';

describe('balanceOf', () => {
  it('sums the lines exactly; a balanced PV gives zero', () => {
    expect(balanceOf([{ amount: '1530.00' }, { amount: '11370.00' }, { amount: '-8400.00' }, { amount: '-4500.00' }])).toBe('0.00');
    expect(balanceOf([{ amount: '300.10' }, { amount: '-250.05' }])).toBe('50.05');
  });
});

const receivable = { lineNumber: 1, openItemId: 10, amount: '1530.00', openAmount: '1530.00' };
const payable = { lineNumber: 2, openItemId: 20, amount: '-1530.00', openAmount: '-4500.00' };

describe('parseLineAmount', () => {
  it('keeps the sign of the line and refuses zero, more than the open rest and malformed text', () => {
    expect(parseLineAmount('1000,5', receivable)).toBe('1000.50');
    expect(parseLineAmount('1000', payable)).toBe('-1000.00');
    expect(parseLineAmount('0', receivable)).toBeUndefined();
    expect(parseLineAmount('1530.01', receivable)).toBeUndefined();
    expect(parseLineAmount('4500', payable)).toBe('-4500.00');
    expect(parseLineAmount('abc', receivable)).toBeUndefined();
    expect(parseLineAmount('-5', receivable)).toBeUndefined();
  });
});

describe('draftInputs', () => {
  const lines = [receivable, payable] as never;
  it('sends the kept lines with the edited amounts', () => {
    expect(draftInputs(lines, { 2: '1200' }, new Set())).toEqual([
      { openItemId: 10, amount: '1530.00' },
      { openItemId: 20, amount: '-1200.00' },
    ]);
    expect(draftInputs(lines, {}, new Set([2]))).toEqual([{ openItemId: 10, amount: '1530.00' }]);
  });
  it('gives nothing when an edited amount is invalid or no line remains', () => {
    expect(draftInputs(lines, { 1: '99999' }, new Set())).toBeUndefined();
    expect(draftInputs(lines, {}, new Set([1, 2]))).toBeUndefined();
  });
});
