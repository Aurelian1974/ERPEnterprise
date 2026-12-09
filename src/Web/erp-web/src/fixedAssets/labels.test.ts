import { describe, expect, it } from 'vitest';
import { canLabel, copiesOf, labelFileName } from './labelsApi';

describe('Mijloace fixe › etichetele (M2.7g)', () => {
  it('se tipăresc doar pentru fișele active', () => {
    expect([0, 1, 2, 3, 4, 7, 8, 9].filter(canLabel)).toEqual([1, 2, 3, 4]);
  });

  it('exemplarele sunt între 1 și 100', () => {
    expect(copiesOf(' 3 ')).toBe(3);
    expect(copiesOf('0')).toBeUndefined();
    expect(copiesOf('101')).toBeUndefined();
    expect(copiesOf('1.5')).toBeUndefined();
    expect(copiesOf('')).toBeUndefined();
  });

  it('numele fișierului spune fișa sau numărul etichetelor', () => {
    expect(labelFileName(['MF 000433'], 1)).toBe('eticheta-MF-000433.pdf');
    expect(labelFileName(['MF 1', 'MF 2'], 2)).toBe('etichete-2.zpl');
  });
});
