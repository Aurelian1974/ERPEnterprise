import { describe, expect, it } from 'vitest';
import { splitPlan } from './accountSplit';

describe('splitPlan', () => {
  it('reads the same percents for the total and for the request', () => {
    expect(splitPlan([1, 2, 3], { 1: '33.3', 2: ' 66.7 ' })).toEqual({
      total: '100',
      complete: true,
      invalid: [],
      targets: [
        { accountId: 1, percent: '33.3' },
        { accountId: 2, percent: '66.7' },
      ],
    });
    expect(splitPlan([1, 2], { 1: '50.', 2: '50' })).toMatchObject({ total: '100', complete: true, targets: [{ percent: '50' }, { percent: '50' }] });
    expect(splitPlan([1, 2], { 1: '100', 2: '50.' })).toMatchObject({ total: '150', complete: false });
  });

  it('a wrong text blocks the split, an empty or zero one is skipped', () => {
    for (const wrong of ['1e1', '1,5', '-5', 'x'])
      expect(splitPlan([1, 2], { 1: '100', 2: wrong })).toMatchObject({ total: '100', complete: false, invalid: [2] });
    expect(splitPlan([1, 2, 3], { 1: '100', 2: '', 3: '0' })).toEqual({
      total: '100',
      complete: true,
      invalid: [],
      targets: [{ accountId: 1, percent: '100' }],
    });
  });
});
