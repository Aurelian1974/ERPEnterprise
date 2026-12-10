import { describe, expect, it } from 'vitest';
import { bookOrder, monthLabel, operatingYear, phaseKey, planMonths, sourceKey, type DepreciationScheduleRow } from './depreciationApi';

const row = (bookCode: string, periodMonth: string, monthNo = 1): DepreciationScheduleRow => ({
  bookCode, periodMonth, monthNo, planVersion: 1, openingNet: '100.00', amount: '10.00', closingNet: '90.00', methodPhase: 1, isSuspended: false,
  units: null, realized: null,
});

describe('Mijloace fixe › planul de amortizare (M3.2)', () => {
  it('regimurile apar în ordinea contabil, fiscal, IFRS', () => {
    expect(bookOrder(['TAX', 'IFRS', 'BOOK', 'TAX'])).toEqual(['BOOK', 'TAX', 'IFRS']);
  });

  it('lunile se grupează pe regimuri, în ordine', () => {
    const months = planMonths([row('TAX', '2027-01-01', 2), row('BOOK', '2026-12-01'), row('TAX', '2026-12-01'), row('BOOK', '2027-01-01', 2)]);
    expect(months.map((m) => m.periodMonth)).toEqual(['2026-12-01', '2027-01-01']);
    expect([...(months[0]?.books.keys() ?? [])].sort()).toEqual(['BOOK', 'TAX']);
  });

  it('anul de funcționare are 12 luni de la începutul amortizării', () => {
    expect([1, 12, 13, 24, 25].map(operatingYear)).toEqual([1, 1, 2, 2, 3]);
  });

  it('luna se scrie scurt, în română', () => {
    expect(monthLabel('2026-12-01')).toBe('dec 2026');
    expect(monthLabel('2027-01-01')).toBe('ian 2027');
  });

  it('faza și documentul sursă au texte', () => {
    expect(phaseKey(2)).toBe('fa.plan.phase.degressive');
    expect(phaseKey(1)).toBe('fa.plan.phase.linear');
    expect(sourceKey('FixedAssets.AssetCommissioning')).toBe('fa.plan.source.commissioning');
    expect(sourceKey(null)).toBe('fa.plan.source.completed');
    expect(sourceKey('FixedAssets.Altceva')).toBe('fa.plan.source.other');
  });
});
