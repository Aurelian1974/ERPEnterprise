import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › rapoartele părții M5 (02.15 M5 10, macheta m5-05; pasul M5.7): registrul ieșirilor, rezultatul din cedări, imputările și
// materialele recuperate. Toate cer dreptul de valori; sumele vin ca text invariant, exportul trece prin GET /api/fixed-assets/reports/{code}/export.

export type DisposalRegister = components['schemas']['DisposalRegisterDto'];
export type DisposalResult = components['schemas']['DisposalResultDto'];
export type DisposalChargeReport = components['schemas']['DisposalChargeReportDto'];
export type RecoveredMaterialReport = components['schemas']['RecoveredMaterialReportDto'];

export const disposalReportKeys = {
  register: (from: string, to: string, groupId: number | null, transactionTypeId: number | null) =>
    ['fixed-assets', 'reports', 'disposals', from, to, groupId ?? 0, transactionTypeId ?? 0] as const,
  results: (year: number) => ['fixed-assets', 'reports', 'disposal-results', year] as const,
  charges: (from: string, to: string, employeeId: number | null) => ['fixed-assets', 'reports', 'charges', from, to, employeeId ?? 0] as const,
  recoveries: (from: string, to: string) => ['fixed-assets', 'reports', 'recovered-materials', from, to] as const,
};

export function useDisposalRegister(from: string, to: string, assetGroupId: number | null, transactionTypeId: number | null = null) {
  return useQuery({
    queryKey: disposalReportKeys.register(from, to, assetGroupId, transactionTypeId),
    enabled: from !== '' && to !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/disposals', {
          params: {
            query: {
              from,
              to,
              ...(assetGroupId == null ? {} : { assetGroupId }),
              ...(transactionTypeId == null ? {} : { transactionTypeId }),
            },
          },
          signal,
        }),
      ),
  });
}

export function useDisposalResults(year: number) {
  return useQuery({
    queryKey: disposalReportKeys.results(year),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/disposal-results', { params: { query: { year } }, signal })),
  });
}

export function useDisposalCharges(from: string, to: string, employeeId: number | null) {
  return useQuery({
    queryKey: disposalReportKeys.charges(from, to, employeeId),
    enabled: from !== '' && to !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/reports/charges', {
          params: { query: employeeId == null ? { from, to } : { from, to, employeeId } },
          signal,
        }),
      ),
  });
}

export function useRecoveredMaterials(from: string, to: string) {
  return useQuery({
    queryKey: disposalReportKeys.recoveries(from, to),
    enabled: from !== '' && to !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/reports/recovered-materials', { params: { query: { from, to } }, signal })),
  });
}
