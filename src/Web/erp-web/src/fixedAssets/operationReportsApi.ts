import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';

// Mijloace fixe › rapoartele părții M4 (02.15 M4 10; pasul M4.9): bunuri pe responsabil, mișcări în perioadă, modernizări și reevaluări, deprecieri
// active, bunuri în conservare. Sumele vin ca text invariant; exportul trece prin același GET /api/fixed-assets/reports/{code}/export.

export const operationReportKeys = {
  byResponsible: (employeeId: number, atDate: string) => ['fixed-assets', 'reports', 'by-responsible', employeeId, atDate] as const,
  movements: (from: string, to: string) => ['fixed-assets', 'reports', 'movements', from, to] as const,
  valueChanges: (year: number, groupId: number | null) => ['fixed-assets', 'reports', 'value-changes', year, groupId ?? 0] as const,
  impairments: ['fixed-assets', 'reports', 'impairments'] as const,
  conservations: ['fixed-assets', 'reports', 'conservations'] as const,
};

export function useAssetsByResponsible(employeeId: number | null, atDate: string) {
  return useQuery({
    queryKey: operationReportKeys.byResponsible(employeeId ?? 0, atDate),
    enabled: employeeId !== null && atDate !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/by-responsible', {
          params: { query: { employeeId: employeeId ?? 0, atDate } },
          signal,
        }),
      ),
  });
}

export function useAssetMovements(from: string, to: string) {
  return useQuery({
    queryKey: operationReportKeys.movements(from, to),
    enabled: from !== '' && to !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/movements', { params: { query: { from, to } }, signal })),
  });
}

export function useValueChangeReport(year: number, assetGroupId: number | null) {
  return useQuery({
    queryKey: operationReportKeys.valueChanges(year, assetGroupId),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/value-changes', {
          params: { query: assetGroupId === null ? { year } : { year, assetGroupId } },
          signal,
        }),
      ),
  });
}

export function useActiveImpairments() {
  return useQuery({
    queryKey: operationReportKeys.impairments,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/impairments', { signal })),
  });
}

export function useConservedAssets() {
  return useQuery({
    queryKey: operationReportKeys.conservations,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/conservations', { signal })),
  });
}

/** Felul documentului din raportul modernizărilor și reevaluărilor. */
export const valueChangeKindKey = (kind: string) =>
  (kind === 'REVALUATION' ? 'fa.report.kind.revaluation' : 'fa.report.kind.improvement') as 'fa.report.kind.revaluation' | 'fa.report.kind.improvement';
