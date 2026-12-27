import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { decimalText } from '../format/money';
import { decimalForApi, optionalDecimalForApi, typedNumber } from '../format/typedNumber';

type Schemas = components['schemas'];
export type StockSettings = Schemas['StockSettingsDto'];
export type StockSettingsExtras = Schemas['StockSettingsExtras'];
export type SaveStockSettings = Schemas['SaveStockSettings'];
export type StockConfiguration = Schemas['StockConfigurationDto'];
export type MovementReason = Schemas['MovementReasonDto'];
export type AgingBucket = Schemas['AgingBucketDto'];
export type AgingBucketInput = Schemas['AgingBucketInput'];

export const stockConfigKeys = {
  settings: ['inventory', 'settings'] as const,
  configuration: ['inventory', 'configuration'] as const,
  reasons: ['inventory', 'movement-reasons'] as const,
  buckets: ['inventory', 'aging-buckets'] as const,
};

export const useStockSettings = () => useQuery({ queryKey: stockConfigKeys.settings, queryFn: async () => unwrap(await api.GET('/api/inventory/settings')) });

export const useStockConfiguration = () =>
  useQuery({ queryKey: stockConfigKeys.configuration, queryFn: async () => unwrap(await api.GET('/api/inventory/configuration')) });

export const useMovementReasons = () =>
  useQuery({ queryKey: stockConfigKeys.reasons, queryFn: async () => unwrap(await api.GET('/api/inventory/movement-reasons')) });

export const useAgingBuckets = () =>
  useQuery({ queryKey: stockConfigKeys.buckets, queryFn: async () => unwrap(await api.GET('/api/inventory/aging-buckets')) });

/** Zecimalele setarilor, asa cum se scriu in campuri. */
export const extrasForEdit = (x: StockSettingsExtras): StockSettingsExtras => ({
  ...x,
  countRecountPct: decimalText(x.countRecountPct),
  countRecountValue: decimalText(x.countRecountValue),
  countApprovalThreshold: x.countApprovalThreshold == null ? null : decimalText(x.countApprovalThreshold),
});

const extrasForApi = (x: StockSettingsExtras): StockSettingsExtras => ({
  ...x,
  countRecountPct: decimalForApi(x.countRecountPct),
  countRecountValue: decimalForApi(x.countRecountValue),
  countApprovalThreshold: optionalDecimalForApi(x.countApprovalThreshold ?? ''),
});

/** Comanda de salvare din setarile formularului: toate campurile, cu setarile S4/S6/S7 (Extras) incluse. */
export function toSaveCommand(s: StockSettings): SaveStockSettings {
  return {
    defaultValuationMethod: s.defaultValuationMethod,
    defaultNegativeStockPolicy: s.defaultNegativeStockPolicy,
    requireCountOnHandover: s.requireCountOnHandover,
    backdatingDays: s.backdatingDays,
    backdatingWithRight: s.backdatingWithRight,
    transferMode: s.transferMode,
    costRecalcScope: s.costRecalcScope,
    landedCostAllocation: s.landedCostAllocation,
    expiryPickRule: s.expiryPickRule,
    expiryWarningDays: s.expiryWarningDays,
    reservationExpiryDays: s.reservationExpiryDays,
    countFreezeMode: s.countFreezeMode,
    rowVersion: s.rowVersion,
    autoAllocateWaiting: s.autoAllocateWaiting,
    reservationWarnDays: s.reservationWarnDays,
    extras: s.extras == null ? null : extrasForApi(s.extras),
  };
}

/** Verificarea intervalelor de vechime inainte de trimitere (S7 3.4, 54809): primul de la 0, fara repetari, cel mult 10, procente 0–100. */
export function bucketsError(buckets: readonly AgingBucketInput[]): 'first' | 'duplicate' | 'count' | 'pct' | undefined {
  if (buckets.length === 0 || buckets.length > 10) return 'count';
  if (!buckets.some((b) => b.fromDays === 0)) return 'first';
  if (new Set(buckets.map((b) => b.fromDays)).size !== buckets.length) return 'duplicate';
  if (buckets.some((b) => !(typedNumber(b.depreciationPct) >= 0 && typedNumber(b.depreciationPct) <= 100))) return 'pct';
  return undefined;
}
