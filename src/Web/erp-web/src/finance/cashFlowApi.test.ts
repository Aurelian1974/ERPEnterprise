import { describe, expect, it } from 'vitest';
import { buildChart, defaultRecurrenceDay, firstBreach, needsRecurrenceDay, periodLabel, signedAmount, type CashFlowPeriod } from './cashFlowApi';

const period = (start: string, end: string, closingRon: string): CashFlowPeriod => ({
  start,
  end,
  openingRon: '0.00',
  inflowsRon: '0.00',
  outflowsRon: '0.00',
  closingRon,
});

describe('cashFlowApi', () => {
  it('eticheteaza perioadele', () => {
    expect(periodLabel('2026-11-16', '2026-11-22')).toBe('16–22.11');
    expect(periodLabel('2026-12-28', '2027-01-03')).toBe('28.12–03.01');
    expect(periodLabel('2026-11-16', '2026-11-16')).toBe('16.11');
  });

  it('gaseste prima perioada sub prag', () => {
    const periods = [
      period('2026-11-16', '2026-11-22', '500000.00'),
      period('2026-11-23', '2026-11-29', '399999.99'),
      period('2026-11-30', '2026-12-06', '100.00'),
    ];
    expect(firstBreach(periods, '400000.00')?.start).toBe('2026-11-23');
    expect(firstBreach(periods, '50.00')).toBeUndefined();
  });

  it('pozitioneaza graficul: sold mai mare = mai sus, pragul intre 0 si maxim', () => {
    const chart = buildChart([period('a', 'b', '100.00'), period('c', 'd', '300.00')], undefined, '200.00');
    expect(chart.base).toHaveLength(2);
    expect(chart.base[1]?.y).toBeLessThan(chart.base[0]?.y ?? 0);
    expect(chart.thresholdY).toBeLessThan(chart.base[0]?.y ?? 0);
    expect(chart.thresholdY).toBeGreaterThan(chart.base[1]?.y ?? 0);
    expect(chart.prudent).toHaveLength(0);
  });

  it('semneaza sumele dupa sens', () => {
    expect(signedAmount('412000.00', 2)).toBe('-412000.00');
    expect(signedAmount('100.00', 1)).toBe('100.00');
  });

  it('cere ziua doar la recurentele pe luna', () => {
    expect(needsRecurrenceDay(1)).toBe(true);
    expect(needsRecurrenceDay(0)).toBe(false);
    expect(needsRecurrenceDay(2)).toBe(false);
    expect(defaultRecurrenceDay('2026-01-10')).toBe(10);
  });
});
