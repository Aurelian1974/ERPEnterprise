import { describe, expect, it } from 'vitest';
import {
  agingShares,
  balanceParams,
  overdueDays,
  pairAllocations,
  proposeCombinations,
  proposeFifo,
  Role,
  smallRemainders,
  type OpenItem,
} from './settlementApi';

describe('balanceParams', () => {
  it('maps the screen filter to the API query', () => {
    expect(balanceParams({ asOf: '2026-11-13', filter: 'customers', search: '' })).toEqual({ asOf: '2026-11-13', role: Role.Customer });
    expect(balanceParams({ asOf: '2026-11-13', filter: 'overdue', search: ' mega ' })).toEqual({
      asOf: '2026-11-13',
      search: 'mega',
      role: Role.Customer,
      onlyOverdue: true,
    });
    expect(balanceParams({ asOf: '2026-11-13', filter: 'suppliers', search: '' })).toEqual({ asOf: '2026-11-13', role: Role.Supplier });
    expect(balanceParams({ asOf: '2026-11-13', filter: 'both', search: '' })).toEqual({ asOf: '2026-11-13', bothRoles: true });
    expect(balanceParams({ asOf: '2026-11-13', filter: 'unallocated', search: '' })).toEqual({ asOf: '2026-11-13', onlyUnallocated: true });
  });
});

describe('agingShares', () => {
  it('splits the balance on aging buckets, supplier balances included', () => {
    expect(agingShares({ currentRon: '400.00', days30Ron: '0.00', days60Ron: '600.00', over60Ron: '0.00' })).toEqual([40, 0, 60, 0]);
    expect(agingShares({ currentRon: '-300.00', days30Ron: '0.00', days60Ron: '0.00', over60Ron: '0.00' })).toEqual([100, 0, 0, 0]);
    expect(agingShares({ currentRon: '0.00', days30Ron: '0.00', days60Ron: '0.00', over60Ron: '0.00' })).toEqual([0, 0, 0, 0]);
  });
});

describe('overdueDays', () => {
  it('counts the days after the due date only', () => {
    expect(overdueDays('2026-10-29', '2026-11-13')).toBe(15);
    expect(overdueDays('2026-11-13', '2026-11-13')).toBe(0);
    expect(overdueDays('2026-11-20', '2026-11-13')).toBe(0);
  });
});

describe('pairAllocations', () => {
  it('pairs debits and credits in order, cent-exact, leaving the surplus', () => {
    expect(
      pairAllocations(
        [
          { id: 1, amount: '2300.00' },
          { id: 2, amount: '8000.00' },
        ],
        [
          { id: 10, amount: '2296.50' },
          { id: 11, amount: '8000.00' },
        ],
      ),
    ).toEqual([
      { debitId: 1, creditId: 10, amount: '2296.50' },
      { debitId: 1, creditId: 11, amount: '3.50' },
      { debitId: 2, creditId: 11, amount: '7996.50' },
    ]);
    expect(
      pairAllocations(
        [{ id: 1, amount: '100.00' }],
        [
          { id: 10, amount: '0.10' },
          { id: 11, amount: '0.20' },
        ],
      ),
    ).toEqual([
      { debitId: 1, creditId: 10, amount: '0.10' },
      { debitId: 1, creditId: 11, amount: '0.20' },
    ]);
  });
});

describe('proposeFifo', () => {
  it('accumulates per open item, credits as positive amounts', () => {
    const item = (openItemId: number, openAmount: string, dueDate: string) =>
      ({ openItemId, openAmount, dueDate, documentDate: dueDate, documentNo: 'D', currencyCode: 'RON', isDisputed: false }) as OpenItem;
    const result = proposeFifo([
      item(1, '100.10', '2026-10-01'),
      item(2, '50.00', '2026-10-02'),
      item(10, '-60.05', '2026-10-01'),
      item(11, '-70.05', '2026-10-03'),
    ]);
    expect([...result.debits]).toEqual([
      [1, '100.10'],
      [2, '30.00'],
    ]);
    expect([...result.credits]).toEqual([
      [10, '60.05'],
      [11, '70.05'],
    ]);
  });
});

describe('smallRemainders', () => {
  it('finds the small rest left on a picked item after the pairs', () => {
    const item = (id: number, open: string) => ({ openItemId: id, documentNo: `D-${id}`, openAmount: open }) as never;
    const items = [item(1, '2300.00'), item(2, '-2296.50'), item(3, '900.00')];
    const pairs = [{ debitId: 1, creditId: 2, amount: '2296.50' }];
    expect(smallRemainders(items, [1, 2, 3], pairs, '5.00')).toEqual([{ id: 1, documentNo: 'D-1', amount: '3.50' }]);
    expect(smallRemainders(items, [1, 2], pairs, '3')).toEqual([]);
  });
});

describe('proposeCombinations', () => {
  const item = (id: number, open: string, due = '2026-01-01', extra: object = {}) =>
    ({ openItemId: id, documentNo: `D-${String(id)}`, openAmount: open, dueDate: due, currencyCode: 'RON', isDisputed: false, ...extra }) as never;

  it('alege cea mai scurta combinatie care da exact suma platii', () => {
    const items = [item(1, '100.00'), item(2, '250.50'), item(3, '149.50'), item(4, '400.00'), item(9, '-400.00')];
    expect(proposeCombinations(items)).toEqual([{ creditId: 9, debitIds: [4] }]);
  });

  it('gaseste o combinatie de mai multe facturi si nu foloseste aceeasi factura de doua ori', () => {
    const items = [item(1, '100.00'), item(2, '250.50'), item(3, '149.50'), item(8, '-500.00'), item(9, '-100.00')];
    expect(proposeCombinations(items)).toEqual([{ creditId: 8, debitIds: [1, 2, 3] }]);
  });

  it('ignora litigiile si monedele diferite si nu depaseste 5 facturi', () => {
    const six = [1, 2, 3, 4, 5, 6].map((id) => item(id, '10.00'));
    expect(proposeCombinations([...six, item(9, '-60.00')])).toEqual([]);
    expect(proposeCombinations([...six.slice(0, 5), item(9, '-50.00')])).toEqual([{ creditId: 9, debitIds: [1, 2, 3, 4, 5] }]);
    expect(proposeCombinations([item(1, '50.00', '2026-01-01', { isDisputed: true }), item(9, '-50.00')])).toEqual([]);
    expect(proposeCombinations([item(1, '50.00', '2026-01-01', { currencyCode: 'EUR' }), item(9, '-50.00')])).toEqual([]);
  });
});
