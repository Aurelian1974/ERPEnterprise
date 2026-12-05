import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

type S = components['schemas'];
export type PublicHoliday = S['PublicHolidayDto'];
export type CpvCode = S['CpvCodeDto'];
export type UneceUnit = S['UneceUnitDto'];

/** Nomenclatoarele e-Factura ale Nucleului (V5.5): sarbatorile legale, codurile CPV, unitatile UN/ECE. */
export const nomenclatureKeys = {
  holidays: (year: number) => ['core', 'public-holidays', year] as const,
  cpv: (query: string) => ['core', 'cpv-codes', query] as const,
  unece: (query: string) => ['core', 'unece-units', query] as const,
};

export function usePublicHolidays(year: number) {
  return useQuery({
    queryKey: nomenclatureKeys.holidays(year),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/public-holidays', { params: { query: { Year: year } }, signal })),
  });
}

export function useCpvSearch(query: string) {
  return useQuery({
    queryKey: nomenclatureKeys.cpv(query),
    enabled: query.trim().length >= 2,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/cpv-codes', { params: { query: { Query: query.trim(), Top: 30 } }, signal })),
  });
}

export const nomenclatureApi = {
  async saveHoliday(holidayDate: string, name: string) {
    return unwrap(await api.PUT('/api/core/public-holidays', { body: { holidayDate, name } }));
  },
  async deleteHoliday(date: string) {
    return unwrap(await api.DELETE('/api/core/public-holidays/{date}', { params: { path: { date } } }));
  },
  async setItemCpv(itemId: number, cpvCode: string | null) {
    return unwrap(await api.PUT('/api/core/items/{id}/cpv-code', { params: { path: { id: itemId } }, body: { itemId, cpvCode } }));
  },
};

/** Codul CPV: 8 cifre, cratima, cifra de control (Regulamentul (CE) 213/2008). */
export const validCpvCode = (code: string) => /^\d{8}-\d$/.test(code);
