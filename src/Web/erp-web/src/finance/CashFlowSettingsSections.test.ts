import { describe, expect, it } from 'vitest';
import { parseDays } from './CashFlowSettingsSections';

describe('parseDays', () => {
  it('goleste limita pentru un camp gol sau invalid', () => {
    expect(parseDays('')).toBeNull();
    expect(parseDays('  ')).toBeNull();
    expect(parseDays('abc')).toBeNull();
    expect(parseDays('1.5')).toBeNull();
  });

  it('citeste intregii, inclusiv negativi (interval cu incasare in avans)', () => {
    expect(parseDays('30')).toBe(30);
    expect(parseDays(' -5 ')).toBe(-5);
  });
});
