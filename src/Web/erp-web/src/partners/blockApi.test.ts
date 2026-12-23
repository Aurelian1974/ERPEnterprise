import { describe, expect, it } from 'vitest';
import { blockedText, maskOf, partnerBlockedTitle } from './blockApi';

describe('blocarea', () => {
  it('masca vine din bife, iar „tot” se scrie ca atare', () => {
    expect(maskOf([1, 4])).toBe(5);
    const label = (f: number) => ({ 1: 'vânzare', 2: 'achiziție', 4: 'plăți' })[f] ?? '';
    expect(blockedText(5, 7, label, 'tot')).toBe('vânzare, plăți');
    expect(blockedText(7, 7, label, 'tot')).toBe('tot');
    expect(blockedText(0, 7, label, 'tot')).toBe('');
  });

  it('lista partenerilor arată scopurile scurte, fără explicațiile din fișă', () => {
    expect(partnerBlockedTitle(5)).toBe('vânzare, plăți');
    expect(partnerBlockedTitle(6)).toBe('achiziție, plăți');
    expect(partnerBlockedTitle(7)).toBe('tot');
    expect(partnerBlockedTitle(0)).toBe('');
  });
});
