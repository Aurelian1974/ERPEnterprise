import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › repartizarea soldurilor pe analitice (02.15 M4 3.1; pasul M4.1c): la activarea analiticelor de loc si gestiune pe o firma cu solduri,
// soldurile de pe contul sintetic trec pe analiticul fiecarei fise, printr-o nota de reclasificare.

type S = components['schemas'];
export type AllocationPreviewLine = S['AnalyticAllocationPreviewLineDto'];
export type AnalyticAllocation = S['AnalyticAllocationDto'];

export const analyticAllocationKeys = {
  all: ['fa', 'analytic-allocations'] as const,
  list: ['fa', 'analytic-allocations', 'list'] as const,
  preview: (date: string) => ['fa', 'analytic-allocations', 'preview', date] as const,
};

/** Fisele previzualizarii: cele care intra in nota si cele fara analitic complet (raman pe contul sintetic). Totalurile in lei le da serverul in lista. */
export function previewCounts(lines: readonly AllocationPreviewLine[]) {
  const ready = lines.filter((l) => l.accountAnalytic != null).length;
  return { ready, missing: lines.length - ready };
}

export const analyticAllocationApi = {
  async preview(date: string) {
    return unwrap(await api.GET('/api/fixed-assets/analytic-allocations/preview', { params: { query: { date } } }));
  },
  async list(this: void) {
    return unwrap(await api.GET('/api/fixed-assets/analytic-allocations'));
  },
  async create(date: string, notes: string | null) {
    return unwrap(await api.POST('/api/fixed-assets/analytic-allocations', { body: { date, notes } }));
  },
  async reverse(id: number, rowVersion: string, reason: string, reversalDate: string | null) {
    return unwrap(
      await api.POST('/api/fixed-assets/analytic-allocations/{id}/reverse', {
        params: { path: { id } },
        body: { id, reason, reversalDate, rowVersion },
      }),
    );
  },
};

export function useAnalyticAllocations() {
  return useQuery({ queryKey: analyticAllocationKeys.list, queryFn: analyticAllocationApi.list });
}

export function useAllocationPreview(date: string) {
  return useQuery({
    queryKey: analyticAllocationKeys.preview(date),
    queryFn: () => analyticAllocationApi.preview(date),
    enabled: date !== '',
    placeholderData: keepPreviousData,
  });
}
