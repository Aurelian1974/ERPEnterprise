import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › rapoartele partilor M2 (02.15 M2 10, pasul M2.7f: fisele fara PIF, garantiile care expira, intrarile in perioada) si M3 (pasul M3.9:
// amortizarea lunii fata de luna anterioara, fisele amortizate complet inca in folosinta). Sumele vin ca text
// invariant de pe server; exportul (Excel, CSV, PDF) il face motorul comun prin GET /api/fixed-assets/reports/{code}/export.

export type AssetWithoutCommissioning = components['schemas']['AssetWithoutCommissioningDto'];
export type ExpiringWarranty = components['schemas']['ExpiringWarrantyDto'];
export type AssetIntakeSummary = components['schemas']['AssetIntakeSummaryDto'];
export type DepreciationMonthReport = components['schemas']['DepreciationMonthReportDto'];
export type FullyDepreciatedAsset = components['schemas']['FullyDepreciatedAssetDto'];

export type FaReport =
  | 'without-commissioning'
  | 'warranty-expiring'
  | 'intakes'
  | 'depreciation-month'
  | 'fully-depreciated'
  | 'by-responsible'
  | 'movements'
  | 'value-changes'
  | 'impairments'
  | 'conservations'
  | 'disposals'
  | 'disposal-results'
  | 'charges'
  | 'recovered-materials'
  | 'group-balance'
  | 'depreciation-statement'
  | 'number-register'
  | 'in-use-grouped';

type FaReportLabel =
  | 'fa.report.withoutCommissioning'
  | 'fa.report.warrantyExpiring'
  | 'fa.report.intakes'
  | 'fa.report.depreciationMonth'
  | 'fa.report.fullyDepreciated'
  | 'fa.report.byResponsible'
  | 'fa.report.movements'
  | 'fa.report.valueChanges'
  | 'fa.report.impairments'
  | 'fa.report.conservations'
  | 'fa.report.disposals'
  | 'fa.report.disposalResults'
  | 'fa.report.charges'
  | 'fa.report.recoveredMaterials'
  | 'fa.report.groupBalance'
  | 'fa.report.depreciationStatement'
  | 'fa.report.numberRegister'
  | 'fa.report.inUseGrouped';

/** Sectiunile benzii de rapoarte (pasul 5.1, ca in m7-05): rapoartele stau grupate dupa partea modulului. */
export type FaReportSection = 'register' | 'depreciation' | 'operations' | 'disposals' | 'inUse';

export const FA_REPORT_SECTIONS: readonly { readonly code: FaReportSection; readonly label: `fa.report.section.${FaReportSection}` }[] = [
  { code: 'register', label: 'fa.report.section.register' },
  { code: 'depreciation', label: 'fa.report.section.depreciation' },
  { code: 'operations', label: 'fa.report.section.operations' },
  { code: 'disposals', label: 'fa.report.section.disposals' },
  { code: 'inUse', label: 'fa.report.section.inUse' },
];

// Ordinea listei urmeaza sectiunile: navigarea cu sagetile trece de la o sectiune la urmatoarea.
export const FA_REPORTS: readonly {
  readonly code: FaReport;
  readonly label: FaReportLabel;
  readonly section: FaReportSection;
  readonly values: boolean;
  readonly depreciation?: boolean;
  readonly inUse?: boolean;
}[] = [
  { code: 'without-commissioning', label: 'fa.report.withoutCommissioning', section: 'register', values: false },
  { code: 'warranty-expiring', label: 'fa.report.warrantyExpiring', section: 'register', values: false },
  { code: 'intakes', label: 'fa.report.intakes', section: 'register', values: true },
  { code: 'number-register', label: 'fa.report.numberRegister', section: 'register', values: false },
  { code: 'group-balance', label: 'fa.report.groupBalance', section: 'register', values: true },
  { code: 'depreciation-month', label: 'fa.report.depreciationMonth', section: 'depreciation', values: false, depreciation: true },
  { code: 'depreciation-statement', label: 'fa.report.depreciationStatement', section: 'depreciation', values: false, depreciation: true },
  { code: 'fully-depreciated', label: 'fa.report.fullyDepreciated', section: 'depreciation', values: false },
  { code: 'by-responsible', label: 'fa.report.byResponsible', section: 'operations', values: false },
  { code: 'movements', label: 'fa.report.movements', section: 'operations', values: false },
  { code: 'value-changes', label: 'fa.report.valueChanges', section: 'operations', values: true },
  { code: 'impairments', label: 'fa.report.impairments', section: 'operations', values: true },
  { code: 'conservations', label: 'fa.report.conservations', section: 'operations', values: false },
  { code: 'disposals', label: 'fa.report.disposals', section: 'disposals', values: true },
  { code: 'disposal-results', label: 'fa.report.disposalResults', section: 'disposals', values: true },
  { code: 'charges', label: 'fa.report.charges', section: 'disposals', values: true },
  { code: 'recovered-materials', label: 'fa.report.recoveredMaterials', section: 'disposals', values: true },
  { code: 'in-use-grouped', label: 'fa.report.inUseGrouped', section: 'inUse', values: false, inUse: true },
];

/** Rapoartele vizibile grupate pe sectiuni, fara sectiunile goale. */
export function reportSections(reports: readonly (typeof FA_REPORTS)[number][]) {
  return FA_REPORT_SECTIONS.map((s) => ({ ...s, reports: reports.filter((r) => r.section === s.code) })).filter((s) => s.reports.length > 0);
}

/** Rapoartele vizibile: rapoartele de valori cer dreptul de valori, cele de amortizare dreptul de amortizare, obiectele în folosință dreptul lor. */
export function visibleReports(canViewValues: boolean, canViewDepreciation = false, canViewInUse = false) {
  return FA_REPORTS.filter((r) => (!r.values || canViewValues) && (r.depreciation !== true || canViewDepreciation) && (r.inUse !== true || canViewInUse));
}

/** Raportul din ?raport=, sau primul vizibil. */
export function reportFrom(param: string | null, canViewValues: boolean, canViewDepreciation = false, canViewInUse = false): FaReport {
  const visible = visibleReports(canViewValues, canViewDepreciation, canViewInUse);
  return visible.find((r) => r.code === param)?.code ?? visible[0]?.code ?? 'without-commissioning';
}

/** Vechimea peste care o fisa fara PIF cere atentie (M2 2 regula 4). */
export const STALE_DAYS = 30;

/** Parametrii exportului, fara cei goi. */
export function exportQuery(
  code: FaReport,
  filters: {
    readonly minAgeDays: number;
    readonly days: number;
    readonly from: string;
    readonly to: string;
    readonly month?: string;
    readonly employeeId?: number | null;
    readonly atDate?: string;
    readonly year?: number;
    readonly assetGroupId?: number | null;
    readonly groupBy?: number;
    readonly transactionTypeId?: number | null;
    readonly bookCode?: string;
  },
  format: string,
): Record<string, string | number> {
  if (code === 'group-balance') {
    return { from: `${String(filters.year ?? 0)}-01-01`, to: filters.month ?? '', format };
  }
  if (code === 'depreciation-statement') {
    // Regimul (plan 5.1, E7) trece in export numai cand nu e cel contabil, implicit pe server.
    const book = filters.bookCode !== undefined && filters.bookCode !== 'BOOK' ? { bookCode: filters.bookCode } : {};
    return filters.assetGroupId == null
      ? { periodMonth: filters.month ?? '', ...book, format }
      : { periodMonth: filters.month ?? '', assetGroupId: filters.assetGroupId, ...book, format };
  }
  if (code === 'number-register') {
    return { format };
  }
  if (code === 'in-use-grouped') {
    // Exportul primeste gruparea in parametrul days (ExportFixedAssetReport, RegisterReportTables).
    return { to: filters.atDate ?? filters.to, days: filters.groupBy ?? 1, format };
  }
  if (code === 'depreciation-month') {
    return { periodMonth: filters.month ?? '', format };
  }
  if (code === 'by-responsible') {
    return { employeeId: filters.employeeId ?? 0, to: filters.atDate ?? filters.to, format };
  }
  if (code === 'value-changes') {
    return filters.assetGroupId == null ? { year: filters.year ?? 0, format } : { year: filters.year ?? 0, assetGroupId: filters.assetGroupId, format };
  }
  if (code === 'disposals') {
    return {
      from: filters.from,
      to: filters.to,
      format,
      ...(filters.assetGroupId == null ? {} : { assetGroupId: filters.assetGroupId }),
      ...(filters.transactionTypeId == null ? {} : { transactionTypeId: filters.transactionTypeId }),
    };
  }
  if (code === 'disposal-results') {
    return { year: filters.year ?? 0, format };
  }
  if (code === 'charges' && filters.employeeId != null) {
    return { from: filters.from, to: filters.to, employeeId: filters.employeeId, format };
  }
  if (code === 'fully-depreciated' || code === 'impairments' || code === 'conservations') {
    return { format };
  }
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
  depreciationMonth: (month: string) => ['fixed-assets', 'reports', 'depreciation-month', month] as const,
  fullyDepreciated: ['fixed-assets', 'reports', 'fully-depreciated'] as const,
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

export function useDepreciationMonthReport(periodMonth: string, enabled: boolean) {
  return useQuery({
    queryKey: faReportKeys.depreciationMonth(periodMonth),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/depreciation-month', { params: { query: { periodMonth } }, signal })),
  });
}

export function useFullyDepreciatedAssets(enabled: boolean) {
  return useQuery({
    queryKey: faReportKeys.fullyDepreciated,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/fully-depreciated', { signal })),
  });
}
