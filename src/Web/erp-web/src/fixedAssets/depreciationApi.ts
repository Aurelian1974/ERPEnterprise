import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

// Mijloace fixe › amortizarea (02.15 M3): planul fisei pe regimuri (m3-02). Sumele vin ca text de pe server; interfata nu calculeaza sume (UI-05).

export type AssetDepreciationPlan = components['schemas']['AssetDepreciationPlanDto'];
export type DepreciationScheduleRow = components['schemas']['DepreciationScheduleRowDto'];

export const depreciationKeys = {
  plan: (assetId: number) => ['fixed-assets', 'assets', 'depreciation-plan', assetId] as const,
};

export function useDepreciationPlan(assetId: number) {
  return useQuery({
    queryKey: depreciationKeys.plan(assetId),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/fixed-assets/assets/{id}/depreciation-plan', { params: { path: { id: assetId } }, signal })),
  });
}

/** O luna a planului cu randurile regimurilor (BOOK, TAX, IFRS) pe coloane. */
export interface PlanMonth {
  readonly periodMonth: string;
  readonly books: ReadonlyMap<string, DepreciationScheduleRow>;
}

/** Ordinea regimurilor pe coloane: contabil, fiscal, IFRS, apoi altele. */
export function bookOrder(codes: Iterable<string>): string[] {
  const rank = (code: string) => ['BOOK', 'TAX', 'IFRS'].indexOf(code) + 1 || 9;
  return [...new Set(codes)].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b));
}

/** Lunile planului in ordine, cu regimurile fiecarei luni. */
export function planMonths(rows: readonly DepreciationScheduleRow[]): PlanMonth[] {
  const months = new Map<string, Map<string, DepreciationScheduleRow>>();
  for (const row of rows) {
    const books = months.get(row.periodMonth) ?? new Map<string, DepreciationScheduleRow>();
    books.set(row.bookCode, row);
    months.set(row.periodMonth, books);
  }
  return [...months.entries()].sort(([a], [b]) => a.localeCompare(b)).map(([periodMonth, books]) => ({ periodMonth, books }));
}

/** Anul de functionare al unei luni a planului (12 luni de la inceputul amortizarii, M1 3.6). */
export const operatingYear = (monthNo: number) => Math.floor((monthNo - 1) / 12) + 1;

const MONTHS = ['ian', 'feb', 'mar', 'apr', 'mai', 'iun', 'iul', 'aug', 'sep', 'oct', 'nov', 'dec'];

/** Luna planului ca „dec 2026” (din „2026-12-01”). */
export function monthLabel(periodMonth: string): string {
  const [year, month] = periodMonth.split('-');
  return `${MONTHS[Number(month) - 1] ?? month ?? ''} ${year ?? ''}`.trim();
}

/** Documentul care a produs versiunea planului; null = completarea planurilor lipsa. */
export function sourceKey(documentType: string | null | undefined): TextKey {
  switch (documentType) {
    case 'FixedAssets.AssetCommissioning': return 'fa.plan.source.commissioning';
    case 'FixedAssets.AssetIntake': return 'fa.plan.source.intake';
    case 'FixedAssets.AssetValueChange': return 'fa.plan.source.valueChange';
    case 'FixedAssets.AssetConservation': return 'fa.plan.source.conservation';
    case null:
    case undefined: return 'fa.plan.source.completed';
    default: return 'fa.plan.source.other';
  }
}

/** Textul fazei metodei (DepreciationPhase pe server): 1 liniar, 2 degresiv, 3 primul an (accelerat), 4 fara faza. */
export function phaseKey(phase: number): TextKey {
  return phase === 2 ? 'fa.plan.phase.degressive' : phase === 3 ? 'fa.plan.phase.firstYear' : phase === 4 ? 'fa.plan.phase.none' : 'fa.plan.phase.linear';
}
