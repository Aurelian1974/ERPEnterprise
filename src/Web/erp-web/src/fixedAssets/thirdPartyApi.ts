import { decimalOf, sumAmounts } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Bunurile terților (02.15 M6 3.6; pasul M6.7; ecranul m6-05): lista și raportul expirărilor, înregistrarea, restituirea sau anularea.

export type ThirdPartyAsset = components['schemas']['ThirdPartyAssetDto'];

export interface ThirdPartyFilter {
  readonly status: number | undefined;
  readonly ownerPartnerId: number | undefined;
  readonly expiringDays: number | undefined;
}

export interface ThirdPartyDraft {
  readonly id: number | null;
  readonly kind: number;
  readonly inventoryNumber: string;
  /** Fără număr scris: următorul număr din seria obiectelor de inventar. */
  readonly allocateNumber: boolean;
  readonly name: string;
  readonly owner: { id: number; name: string } | undefined;
  readonly contractNumber: string;
  readonly contractStart: string;
  readonly contractEnd: string;
  readonly declaredValue: number;
  readonly locationId: number;
  readonly employeeId: number;
  readonly receivedOn: string;
  readonly notes: string;
  readonly rowVersion: string | null;
}

/** Totalurile pe cont în afara bilanțului (8031, 8033) pentru bunurile încă în evidență. */
export function totalsByAccount(rows: readonly ThirdPartyAsset[]): { readonly account: string; readonly total: string }[] {
  // Sumele vin ca text de pe server; adunate exact, fara number (UI-05; plan 5.1, E19c).
  const values = new Map<string, string[]>();
  for (const r of rows.filter((x) => x.status === 1)) {
    values.set(r.offBalanceAccountCode, [...(values.get(r.offBalanceAccountCode) ?? []), r.declaredValue]);
  }
  return [...values.entries()].sort(([a], [b]) => a.localeCompare(b)).map(([account, list]) => ({ account, total: sumAmounts(list) }));
}

/** Contractul expiră în fereastra dată (numai bunurile în evidență cu sfârșit de contract). */
export function expiresWithin(row: ThirdPartyAsset, today: string, days: number): boolean {
  if (row.status !== 1 || row.contractEnd === null) return false;
  const limit = new Date(`${today}T00:00:00Z`);
  limit.setUTCDate(limit.getUTCDate() + days);
  return row.contractEnd <= limit.toISOString().slice(0, 10);
}

const nullable = (text: string) => (text.trim() === '' ? null : text.trim());

export function saveBody(d: ThirdPartyDraft) {
  return {
    id: d.id,
    kind: d.kind,
    inventoryNumber: nullable(d.inventoryNumber),
    name: d.name.trim(),
    ownerPartnerId: d.owner?.id ?? 0,
    contractNumber: nullable(d.contractNumber),
    contractStart: nullable(d.contractStart),
    contractEnd: nullable(d.contractEnd),
    declaredValue: decimalOf(d.declaredValue),
    locationId: d.locationId,
    employeeId: d.employeeId === 0 ? null : d.employeeId,
    receivedOn: d.receivedOn,
    notes: nullable(d.notes),
    rowVersion: d.rowVersion,
    allocateNumber: d.allocateNumber && d.inventoryNumber.trim() === '',
  };
}

export const thirdPartyKeys = {
  all: ['fixed-assets', 'third-party'] as const,
  list: (f: ThirdPartyFilter) => ['fixed-assets', 'third-party', f.status ?? 0, f.ownerPartnerId ?? 0, f.expiringDays ?? -1] as const,
};

export function useThirdPartyAssets(filter: ThirdPartyFilter) {
  return useQuery({
    queryKey: thirdPartyKeys.list(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/third-party-assets', {
          params: {
            query: {
              ...(filter.status === undefined ? {} : { status: filter.status }),
              ...(filter.ownerPartnerId === undefined ? {} : { ownerPartnerId: filter.ownerPartnerId }),
              ...(filter.expiringDays === undefined ? {} : { expiringDays: filter.expiringDays }),
            },
          },
          signal,
        }),
      ),
  });
}

export const thirdPartyApi = {
  save: async (d: ThirdPartyDraft) => unwrap(await api.POST('/api/fixed-assets/third-party-assets', { body: saveBody(d) })),
  close: async (id: number, cancel: boolean, returnedOn: string | null, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/third-party-assets/{id}/close', {
        params: { path: { id } },
        body: { id, cancel, returnedOn, rowVersion },
      }),
    ),
};
