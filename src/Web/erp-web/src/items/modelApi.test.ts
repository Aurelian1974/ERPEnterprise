import { describe, expect, it } from 'vitest';
import { combinationCount } from './modelApi';

describe('combinațiile variantelor', () => {
  const slots = [{ slot: 1 }, { slot: 2 }];

  it('înmulțește valorile permise pe slot și scade variantele existente', () => {
    const allowed = [
      { slot: 1, valueId: 1 },
      { slot: 1, valueId: 2 },
      { slot: 1, valueId: 3 },
      { slot: 2, valueId: 10 },
      { slot: 2, valueId: 11 },
    ];
    expect(combinationCount(slots, allowed, 0)).toBe(6);
    expect(combinationCount(slots, allowed, 2)).toBe(4);
    expect(combinationCount(slots, allowed, 9)).toBe(0);
  });

  it('un slot fără valori permise nu creează nimic; fără axe nu există combinații', () => {
    expect(combinationCount(slots, [{ slot: 1, valueId: 1 }], 0)).toBe(0);
    expect(combinationCount([], [], 0)).toBe(0);
  });
});
