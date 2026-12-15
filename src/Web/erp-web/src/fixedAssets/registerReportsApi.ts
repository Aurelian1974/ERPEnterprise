import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Registrele (02.15 M7 3.5, M6 10; pasul M7.4): balanța pe grupe cu concordanța (m7-05), situația amortizării, registrul numerelor de inventar
// paginat pe server (m7-06) și obiectele în folosință grupate. Sumele vin ca text invariant.

type S = components['schemas'];
export type AssetGroupBalance = S['AssetGroupBalanceDto'];
export type DepreciationStatement = S['DepreciationStatementDto'];
export type NumberRegister = S['NumberRegisterDto'];
export type InUseGrouped = S['InUseGroupedDto'];

export const REGISTER_PAGE_SIZE = 100;
export const IN_USE_GROUPINGS = [1, 2, 3, 4, 5] as const;

export const registerReportKeys = {
  groupBalance: (from: string, to: string, book: string, estimate: boolean) => ['fixed-assets', 'reports', 'group-balance', from, to, book, estimate] as const,
  statement: (month: string, groupId: number | null, book: string) => ['fixed-assets', 'reports', 'depreciation-statement', month, groupId, book] as const,
  numbers: (search: string, flags: string, offset: number) => ['fixed-assets', 'reports', 'number-register', search, flags, offset] as const,
  inUse: (asOf: string, groupBy: number) => ['fixed-assets', 'reports', 'in-use-grouped', asOf, groupBy] as const,
};

/** Luna (prima zi) din data ISO. */
export const monthStart = (iso: string) => `${iso.slice(0, 7)}-01`;

export function useAssetGroupBalance(year: number, toMonth: string, bookCode: string, estimateFromPlan = false) {
  const fromMonth = `${String(year)}-01-01`;
  return useQuery({
    queryKey: registerReportKeys.groupBalance(fromMonth, toMonth, bookCode, estimateFromPlan),
    enabled: toMonth.startsWith(String(year)),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/group-balance', {
          params: { query: { fromMonth, toMonth, bookCode, estimateFromPlan } },
          signal,
        }),
      ),
  });
}

export function useDepreciationStatement(periodMonth: string, assetGroupId: number | null, bookCode = 'BOOK') {
  return useQuery({
    queryKey: registerReportKeys.statement(periodMonth, assetGroupId, bookCode),
    enabled: periodMonth !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/depreciation-statement', {
          params: { query: assetGroupId === null ? { periodMonth, bookCode } : { periodMonth, bookCode, assetGroupId } },
          signal,
        }),
      ),
  });
}

/** Regimurile situatiei amortizarii (plan 5.1, E7): contabil, fiscal, IFRS. */
export const STATEMENT_BOOKS = ['BOOK', 'TAX', 'IFRS'] as const;

/** Calea formularului 14-2-1 cu filtrele registrului. */
export function numberRegisterPrintPath(f: NumberFilters): string {
  const query = new URLSearchParams({
    includeDisposed: String(f.includeDisposed),
    includeCancelled: String(f.includeCancelled),
    includeComponents: String(f.includeComponents),
  });
  if (f.search.trim() !== '') {
    query.set('search', f.search.trim());
  }
  return `/api/fixed-assets/reports/number-register/print?${query.toString()}`;
}

export interface NumberFilters {
  readonly search: string;
  readonly includeDisposed: boolean;
  readonly includeCancelled: boolean;
  readonly includeComponents: boolean;
}

export function useNumberRegister(filters: NumberFilters, offset: number) {
  const flags = [filters.includeDisposed, filters.includeCancelled, filters.includeComponents].map((f) => (f ? '1' : '0')).join('');
  const search = filters.search.trim();
  return useQuery({
    queryKey: registerReportKeys.numbers(search, flags, offset),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/number-register', {
          params: {
            query: {
              ...(search === '' ? {} : { search }),
              includeDisposed: filters.includeDisposed,
              includeCancelled: filters.includeCancelled,
              includeComponents: filters.includeComponents,
              offset,
              take: REGISTER_PAGE_SIZE,
            },
          },
          signal,
        }),
      ),
  });
}

export function useInUseGrouped(asOf: string, groupBy: number) {
  return useQuery({
    queryKey: registerReportKeys.inUse(asOf, groupBy),
    enabled: asOf !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/in-use-grouped', { params: { query: { asOf, groupBy } }, signal })),
  });
}

/** Situația numărului în registru (starea fișei). */
export function numberStatusKey(status: number) {
  return status === 7 || status === 8
    ? ('fa.reg.status.disposed' as const)
    : status === 9
      ? ('fa.reg.status.cancelled' as const)
      : status === 0
        ? ('fa.reg.status.draft' as const)
        : ('fa.reg.status.active' as const);
}
