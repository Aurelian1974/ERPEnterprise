import { describe, expect, it } from 'vitest';
import { fractionText, isBalanced, recurringLines, type RecurringRow } from './recurringModel';

const ids: Record<string, number> = { '628': 1, '471': 2, '462': 3 };
const find = (code: string) => ids[code];
const row = (change: Partial<RecurringRow>): RecurringRow => ({
  key: 1,
  accountCode: '628',
  side: 1,
  kind: 'fixed',
  amountRon: '100',
  balanceAccountCode: '',
  numerator: '',
  denominator: '',
  costCenterId: undefined,
  description: '',
  ...change,
});

describe('recurringLines', () => {
  it('trimite suma fixă fără câmpurile din sold', () => {
    const { lines, problems } = recurringLines([row({ amountRon: '1000,5' })], find);
    expect(problems).toEqual([]);
    expect(lines).toEqual([
      { accountId: 1, side: 1, amountRon: '1000.50', balanceAccountId: null, numerator: null, denominator: null, costCenterId: null, description: null },
    ]);
  });

  it('trimite fracția din soldul contului fără sumă fixă', () => {
    const { lines, problems } = recurringLines(
      [row({ kind: 'balance', amountRon: '999', balanceAccountCode: '471', numerator: '1', denominator: '12' })],
      find,
    );
    expect(problems).toEqual([]);
    expect(lines).toEqual([
      { accountId: 1, side: 1, amountRon: null, balanceAccountId: 2, numerator: 1, denominator: 12, costCenterId: null, description: null },
    ]);
  });

  it('semnalează contul necunoscut, suma lipsă, contul din sold necunoscut și fracția peste 1', () => {
    const { lines, problems } = recurringLines(
      [
        row({ key: 1, accountCode: '999' }),
        row({ key: 2, amountRon: '' }),
        row({ key: 3, kind: 'balance', balanceAccountCode: '000', numerator: '1', denominator: '12' }),
        row({ key: 4, kind: 'balance', balanceAccountCode: '471', numerator: '13', denominator: '12' }),
        row({ key: 5, kind: 'balance', balanceAccountCode: '471', numerator: '0', denominator: '12' }),
      ],
      find,
    );
    expect(lines).toEqual([]);
    expect(problems).toEqual([
      { key: 1, problem: 'account' },
      { key: 2, problem: 'amount' },
      { key: 3, problem: 'balanceAccount' },
      { key: 4, problem: 'fraction' },
      { key: 5, problem: 'fraction' },
    ]);
  });
});

describe('isBalanced', () => {
  it('cere echilibrul doar fără linii din sold', () => {
    expect(isBalanced([row({ amountRon: '100' }), row({ key: 2, accountCode: '462', side: 2, amountRon: '100' })])).toBe(true);
    expect(isBalanced([row({ amountRon: '100' }), row({ key: 2, accountCode: '462', side: 2, amountRon: '90' })])).toBe(false);
    expect(isBalanced([row({ kind: 'balance' }), row({ key: 2, accountCode: '462', side: 2, amountRon: '90' })])).toBe(true);
  });
});

describe('fractionText', () => {
  it('scrie fracția sau nimic', () => {
    expect(fractionText(1, 12)).toBe('1/12');
    expect(fractionText(null, null)).toBe('');
  });
});
