import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

type Schemas = components['schemas'];
export type StockAtDateRow = Schemas['StockAtDateRowDto'];
export type StockIntervalRow = Schemas['StockIntervalRowDto'];
export type StockCard = Schemas['StockCardDto'];
export type StockReconciliation = Schemas['StockReconciliationDto'];
export type StockReconciliationLine = Schemas['StockReconciliationLineDto'];
export type StockAging = Schemas['StockAgingDto'];
export type StockAgingRow = Schemas['StockAgingRowDto'];
export type DepreciationProposal = Schemas['DepreciationProposalDto'];
export type StockBelowMinRow = Schemas['StockBelowMinRowDto'];
export type StockRotationRow = Schemas['StockRotationRowDto'];

/** Parametrul optional al interogarii: lipseste cand nu are valoare (exactOptionalPropertyTypes). */
const opt = <K extends string, V>(key: K, value: V | undefined): Partial<Record<K, V>> =>
  (value === undefined ? {} : { [key]: value }) as Partial<Record<K, V>>;

export const reportKeys = {
  all: ['inventory', 'reports'] as const,
  reconciliation: (atDate: string | undefined) => ['inventory', 'reports', 'reconciliation', atDate ?? ''] as const,
  proposals: ['inventory', 'reports', 'depreciation-proposals'] as const,
};

export const useStockAtDate = (atDate: string, warehouseId: number | undefined, itemVariantId: number | undefined, byLot: boolean, includeCustody: boolean) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'at-date', atDate, warehouseId, itemVariantId, byLot, includeCustody],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-at-date', {
          params: {
            query: { AtDate: atDate, ...opt('WarehouseId', warehouseId), ...opt('ItemVariantId', itemVariantId), ByLot: byLot, IncludeCustody: includeCustody },
          },
        }),
      ),
    enabled: atDate !== '',
    placeholderData: keepPreviousData,
  });

export const useStockInterval = (
  from: string,
  to: string,
  warehouseId: number | undefined,
  itemVariantId: number | undefined,
  level: number,
  includeCustody: boolean,
) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'interval', from, to, warehouseId, itemVariantId, level, includeCustody],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-interval', {
          params: {
            query: {
              From: from,
              To: to,
              ...opt('WarehouseId', warehouseId),
              ...opt('ItemVariantId', itemVariantId),
              Level: level,
              IncludeCustody: includeCustody,
            },
          },
        }),
      ),
    enabled: from !== '' && to !== '' && from <= to,
    placeholderData: keepPreviousData,
  });

export const useStockCard = (warehouseId: number | undefined, itemVariantId: number | undefined, from: string, to: string) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'card', warehouseId, itemVariantId, from, to],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-card', {
          params: { query: { WarehouseId: warehouseId ?? 0, ItemVariantId: itemVariantId ?? 0, From: from, To: to } },
        }),
      ),
    enabled: warehouseId !== undefined && itemVariantId !== undefined && from !== '' && to !== '' && from <= to,
    placeholderData: keepPreviousData,
  });

export const useReconciliation = (atDate: string | undefined) =>
  useQuery({
    queryKey: reportKeys.reconciliation(atDate),
    queryFn: async () => unwrap(await api.GET('/api/inventory/reconciliation', { params: { query: { ...opt('AtDate', atDate) } } })) ?? null,
    placeholderData: keepPreviousData,
  });

export const useStockAging = (warehouseId: number | undefined, noMovementOnly: boolean) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'aging', warehouseId, noMovementOnly],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-aging', { params: { query: { ...opt('WarehouseId', warehouseId), NoMovementOnly: noMovementOnly } } }),
      ),
    placeholderData: keepPreviousData,
  });

export const useDepreciationProposals = (enabled: boolean) =>
  useQuery({
    queryKey: reportKeys.proposals,
    queryFn: async () => unwrap(await api.GET('/api/inventory/depreciation-proposals', { params: { query: {} } })),
    enabled,
  });

export const useBelowMin = (warehouseId: number | undefined, days: number) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'below-min', warehouseId, days],
    queryFn: async () =>
      unwrap(await api.GET('/api/inventory/reports/stock-below-min', { params: { query: { ...opt('WarehouseId', warehouseId), Days: days } } })),
    enabled: days >= 1 && days <= 366,
    placeholderData: keepPreviousData,
  });

export const useRotation = (from: string, to: string, groupBy: number, warehouseId: number | undefined) =>
  useQuery({
    queryKey: ['inventory', 'reports', 'rotation', from, to, groupBy, warehouseId],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-rotation', {
          params: { query: { From: from, To: to, GroupBy: groupBy, ...opt('WarehouseId', warehouseId) } },
        }),
      ),
    enabled: from !== '' && to !== '' && from <= to,
    placeholderData: keepPreviousData,
  });

/** Suma sau cantitatea in formatul romanesc (separatorul de mii „.”, zecimalele „,”); lipsa valorii (fara drept) ca „—”. */
export function num(value: string | number | null | undefined, decimals?: number): string {
  if (value === null || value === undefined || value === '') return '—';
  const n = Number(value);
  if (Number.isNaN(n)) return String(value);
  return n.toLocaleString(
    'ro-RO',
    decimals === undefined ? { maximumFractionDigits: 6 } : { minimumFractionDigits: decimals, maximumFractionDigits: decimals },
  );
}

/** Textul CSV al unui raport (separator „;”, ghilimele dublate), cu BOM ca Excel sa recunoasca UTF-8 si diacriticele. */
export function toCsv(headers: readonly string[], rows: readonly (readonly (string | number | null | undefined)[])[]): string {
  const cell = (v: string | number | null | undefined) => {
    const text = v === null || v === undefined ? '' : String(v);
    return /[";\n\r]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
  };
  return `\uFEFF${[headers, ...rows].map((r) => r.map(cell).join(';')).join('\r\n')}`;
}

export function downloadCsv(fileName: string, csv: string): void {
  const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}
