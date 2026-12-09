import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › rapoartele partii M2 (02.15 M2 10, pasul M2.7f): fisele fara PIF, garantiile care expira si intrarile in perioada. Sumele vin ca text
// invariant de pe server; exportul (Excel, CSV, PDF) il face motorul comun prin GET /api/fixed-assets/reports/{code}/export.

export type AssetWithoutCommissioning = components['schemas']['AssetWithoutCommissioningDto'];
export type ExpiringWarranty = components['schemas']['ExpiringWarrantyDto'];
export type AssetIntakeSummary = components['schemas']['AssetIntakeSummaryDto'];

export type FaReport = 'without-commissioning' | 'warranty-expiring' | 'intakes';

export const FA_REPORTS: readonly { readonly code: FaReport; readonly label: 'fa.report.withoutCommissioning' | 'fa.report.warrantyExpiring' | 'fa.report.intakes'; readonly values: boolean }[] = [
  { code: 'without-commissioning', label: 'fa.report.withoutCommissioning', values: false },
  { code: 'warranty-expiring', label: 'fa.report.warrantyExpiring', values: false },
  { code: 'intakes', label: 'fa.report.intakes', values: true },
];

/** Rapoartele vizibile: intrarile in perioada cer dreptul de valori. */
export function visibleReports(canViewValues: boolean) {
  return FA_REPORTS.filter((r) => !r.values || canViewValues);
}

/** Raportul din ?raport=, sau primul vizibil. */
export function reportFrom(param: string | null, canViewValues: boolean): FaReport {
  const visible = visibleReports(canViewValues);
  return visible.find((r) => r.code === param)?.code ?? visible[0]?.code ?? 'without-commissioning';
}

/** Vechimea peste care o fisa fara PIF cere atentie (M2 2 regula 4). */
export const STALE_DAYS = 30;

/** Parametrii exportului, fara cei goi. */
export function exportQuery(code: FaReport, filters: { readonly minAgeDays: number; readonly days: number; readonly from: string; readonly to: string },
  format: string): Record<string, string | number> {
  if (code === 'without-commissioning') {
    return { minAgeDays: filters.minAgeDays, format };
  }
  if (code === 'warranty-expiring') {
    return { days: filters.days, format };
  }
  return { from: filters.from, to: filters.to, format };
}

export const faReportKeys = {
  all: ['fixed-assets', 'reports'] as const,
  withoutCommissioning: (minAgeDays: number) => ['fixed-assets', 'reports', 'without-commissioning', minAgeDays] as const,
  warranties: (days: number) => ['fixed-assets', 'reports', 'warranty-expiring', days] as const,
  intakes: (from: string, to: string) => ['fixed-assets', 'reports', 'intakes', from, to] as const,
};

export function useAssetsWithoutCommissioning(minAgeDays: number, enabled: boolean) {
  return useQuery({
    queryKey: faReportKeys.withoutCommissioning(minAgeDays),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/without-commissioning', { params: { query: { minAgeDays } }, signal })),
  });
}

export function useExpiringWarranties(days: number, enabled: boolean) {
  return useQuery({
    queryKey: faReportKeys.warranties(days),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/warranty-expiring', { params: { query: { days } }, signal })),
  });
}

export function useAssetIntakeSummary(from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: faReportKeys.intakes(from, to),
    enabled: enabled && from !== '' && to !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/intakes', { params: { query: { from, to } }, signal })),
  });
}
