import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { fromCents, toCents } from './paymentProposalApi';

export type CashFlowForecast = components['schemas']['CashFlowForecastDto'];
export type CashFlowScenario = components['schemas']['CashFlowScenarioDto'];
export type CashFlowPeriod = components['schemas']['CashFlowPeriodDto'];
export type CashFlowPlanItem = components['schemas']['CashFlowPlanItemDto'];
export type CashFlowCategory = components['schemas']['CashFlowCategoryDto'];
export type SaveCashFlowPlanItem = components['schemas']['SaveCashFlowPlanItem'];

/** Granularitatea prognozei (F5 4.4): 1 zi, 2 saptamana, 3 luna. */
export const GranularityValue = { day: 1, week: 2, month: 3 } as const;

/** Recurenta sumei planificate (F5 3.5): 0 o data, 1 lunar in ziua X, 2 saptamanal, 3 trimestrial, 4 anual. */
export const RecurrenceValue = { once: 0, monthly: 1, weekly: 2, quarterly: 3, yearly: 4 } as const;

/** Sensul categoriei de cash-flow: 1 incasare, 2 plata. */
export const FlowDirection = { in: 1, out: 2 } as const;

export const recurrenceLabels: Readonly<Record<number, TextKey>> = {
  0: 'cf.rec.once',
  1: 'cf.rec.monthly',
  2: 'cf.rec.weekly',
  3: 'cf.rec.quarterly',
  4: 'cf.rec.yearly',
};

export const cashFlowKeys = { all: ['finance', 'cash-flow'] as const };

/** Prognoza are nevoie de ziua din luna numai la recurenta lunara, trimestriala si anuala; saptamanal foloseste ziua saptamanii din data de inceput. */
export function needsRecurrenceDay(recurrence: number): boolean {
  return recurrence === RecurrenceValue.monthly || recurrence === RecurrenceValue.quarterly || recurrence === RecurrenceValue.yearly;
}

/** Eticheta unei perioade: „16–22.11” in aceeasi luna, „28.12–03.01” peste luna, „16.11” pentru o zi. */
export function periodLabel(start: string, end: string): string {
  const [, sm = '', sd = ''] = start.split('-');
  const [, em = '', ed = ''] = end.split('-');
  if (start === end) return `${sd}.${sm}`;
  return sm === em ? `${sd}–${ed}.${em}` : `${sd}.${sm}–${ed}.${em}`;
}

export interface ChartPoint {
  readonly x: number;
  readonly y: number;
}

export interface ChartModel {
  readonly base: readonly ChartPoint[];
  readonly prudent: readonly ChartPoint[];
  readonly thresholdY: number | undefined;
  readonly ticks: readonly { readonly y: number; readonly value: bigint }[];
}

export const chartBox = { left: 60, right: 1060, top: 16, bottom: 230 } as const;

/**
 * Pozitiile punctelor din grafic pentru soldul final al fiecarei perioade (in lei intregi, fara `number` pe sume:
 * doar pozitia pe ecran este numerica). Axa include 0 si pragul de alerta.
 */
export function buildChart(base: readonly CashFlowPeriod[], prudent: readonly CashFlowPeriod[] | undefined, threshold: string | undefined): ChartModel {
  const series = [base, prudent ?? []].map((periods) => periods.map((p) => toCents(p.closingRon) / 100n));
  const thresholdValue = threshold === undefined ? undefined : toCents(threshold) / 100n;
  const all = [0n, ...series.flat(), ...(thresholdValue === undefined ? [] : [thresholdValue])];
  const max = all.reduce((a, b) => (b > a ? b : a));
  const min = all.reduce((a, b) => (b < a ? b : a));
  const span = max === min ? 1n : max - min;
  const { left, right, top, bottom } = chartBox;
  const yOf = (value: bigint) => bottom - (Number(((value - min) * 1000n) / span) * (bottom - top)) / 1000;
  const xOf = (index: number, count: number) => (count <= 1 ? left : left + ((right - left) * index) / (count - 1));
  const toPoints = (values: readonly bigint[]) => values.map((value, index) => ({ x: xOf(index, values.length), y: yOf(value) }));
  const ticks = [0, 1, 2, 3, 4].map((i) => {
    const value = min + (span * BigInt(i)) / 4n;
    return { y: yOf(value), value };
  });

  return {
    base: toPoints(series[0] ?? []),
    prudent: toPoints(series[1] ?? []),
    thresholdY: thresholdValue === undefined ? undefined : yOf(thresholdValue),
    ticks,
  };
}

export const pointsAttribute = (points: readonly ChartPoint[]) => points.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' ');

/** Prima perioada in care soldul final coboara sub prag (pentru nota de alerta), sau undefined. */
export function firstBreach(periods: readonly CashFlowPeriod[], threshold: string): CashFlowPeriod | undefined {
  const limit = toCents(threshold);
  return periods.find((p) => toCents(p.closingRon) < limit);
}

/** Suma cu semn dupa sensul categoriei: platile apar negativ in lista sumelor planificate. */
export function signedAmount(amount: string, direction: number): string {
  const cents = toCents(amount);
  return fromCents(direction === FlowDirection.out ? -(cents < 0n ? -cents : cents) : cents < 0n ? -cents : cents);
}

/** Ziua din luna sau data de inceput: valoarea implicita a zilei de recurenta cand utilizatorul n-a ales alta. */
export function defaultRecurrenceDay(firstDate: string): number {
  const day = Number(firstDate.slice(8, 10));
  return Number.isFinite(day) && day >= 1 && day <= 31 ? day : 1;
}
