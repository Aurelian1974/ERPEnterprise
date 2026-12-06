import { describe, expect, it } from 'vitest';
import { deviationClass, documentLink } from './CashFlowVsActual';

describe('CashFlowVsActual', () => {
  it('trimite documentul de casa la documentul lui si linia de extras la contul bancar', () => {
    expect(documentLink({ source: 1, documentId: 42, accountId: 7 })).toBe('/finante/trezorerie/casa/document?id=42');
    expect(documentLink({ source: 2, documentId: 900, accountId: 7 })).toBe('/finante/banca/extras-de-cont?cont=7');
  });

  it('coloreaza numai abaterile negative si lasa perioadele viitoare estompate', () => {
    expect(deviationClass('-10.00')).toBe('num neg');
    expect(deviationClass('0.00')).toBe('num');
    expect(deviationClass('25.50')).toBe('num');
    expect(deviationClass(null)).toBe('num muted');
  });
});
