import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { fileToBase64 } from '../api/download';
import type { components } from '../api/schema';

// Inventarierea (02.15 M7 3.1, 3.4; pasul M7.1; ecranul m7-01): lista, documentul, liniile, ciorna cu perimetrul și comisiile, pornirea cu
// instantaneul, reîmprospătarea liniilor nescanate, anularea și inventarele în desfășurare pe locații (avertismentul mișcărilor).

type S = components['schemas'];
export type AssetCount = S['AssetCountDto'];
export type AssetCountListItem = S['AssetCountListItemDto'];
export type AssetCountLine = S['AssetCountLineDto'];
export type RunningAssetCount = S['RunningAssetCountDto'];

export interface CommitteeDraft {
  readonly committeeNo: number;
  readonly name: string;
  readonly isCentral: boolean;
  readonly members: readonly { readonly employeeId: number; readonly isChair: boolean }[];
  readonly locationIds: readonly number[];
}

export interface CountDraft {
  readonly id: number | null;
  readonly transactionTypeId: number;
  readonly countDate: string;
  readonly dueDate: string;
  readonly includeAssets: boolean;
  readonly includeInUse: boolean;
  readonly includeThirdParty: boolean;
  readonly decisionReference: string;
  readonly notes: string;
  readonly locationIds: readonly number[];
  /** Grupele perimetrului (numai mijloacele fixe); goala = toate. */
  readonly groupIds: readonly number[];
  readonly committees: readonly CommitteeDraft[];
  readonly rowVersion: string | null;
}

/** Problemele comisiilor, verificate înainte de trimitere (serverul le verifică din nou, 65854). */
export function committeeProblems(committees: readonly CommitteeDraft[], perimeter: readonly number[]): string[] {
  const problems: string[] = [];
  if (committees.filter((c) => c.isCentral).length > 1) problems.push('central');
  for (const c of committees) {
    if (c.name.trim() === '') problems.push(`name:${String(c.committeeNo)}`);
    if (c.members.length === 0 || c.members.filter((m) => m.isChair).length !== 1) problems.push(`chair:${String(c.committeeNo)}`);
    if (perimeter.length > 0 && c.locationIds.some((l) => !perimeter.includes(l))) problems.push(`location:${String(c.committeeNo)}`);
  }
  return problems;
}

export function draftFromCount(c: AssetCount): CountDraft {
  return {
    id: c.id,
    transactionTypeId: c.transactionTypeId,
    countDate: c.countDate,
    dueDate: c.dueDate ?? '',
    includeAssets: c.includeAssets,
    includeInUse: c.includeInUse,
    includeThirdParty: c.includeThirdParty,
    decisionReference: c.decisionReference ?? '',
    notes: c.notes ?? '',
    locationIds: c.locations.map((l) => l.id),
    groupIds: c.groups.map((g) => g.id),
    committees: c.committees.map((m) => ({
      committeeNo: m.committeeNo,
      name: m.name,
      isCentral: m.isCentral,
      members: m.members.map((x) => ({ employeeId: x.employeeId, isChair: x.isChair })),
      locationIds: m.locations.map((l) => l.id),
    })),
    rowVersion: c.rowVersion,
  };
}

export function saveBody(d: CountDraft) {
  const trim = (text: string) => (text.trim() === '' ? null : text.trim());
  return {
    id: d.id,
    transactionTypeId: d.transactionTypeId,
    countDate: d.countDate,
    dueDate: trim(d.dueDate),
    includeAssets: d.includeAssets,
    includeInUse: d.includeInUse,
    includeThirdParty: d.includeThirdParty,
    decisionReference: trim(d.decisionReference),
    notes: trim(d.notes),
    locationIds: [...d.locationIds],
    groupIds: d.includeAssets ? [...d.groupIds] : [],
    committees: d.committees.map((c) => ({
      committeeNo: c.committeeNo,
      name: c.name.trim(),
      isCentral: c.isCentral,
      members: c.members.map((m) => ({ ...m })),
      locationIds: [...c.locationIds],
    })),
    rowVersion: d.rowVersion,
  };
}

/** Procentul liniilor verificate, rotunjit în jos (100 numai când toate sunt verificate). */
export function progressPercent(checked: number, lines: number): number {
  return lines === 0 ? 0 : Math.floor((checked * 100) / lines);
}

export const countKeys = {
  all: ['fixed-assets', 'asset-counts'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'asset-counts', 'list', status ?? 0] as const,
  one: (id: number) => ['fixed-assets', 'asset-counts', 'one', id] as const,
  lines: (id: number, locationId: number | undefined) => ['fixed-assets', 'asset-counts', 'lines', id, locationId ?? 0] as const,
  running: (locationIds: readonly number[]) => ['fixed-assets', 'asset-counts', 'running', ...locationIds] as const,
};

export function useAssetCounts(status: number | undefined) {
  return useQuery({
    queryKey: countKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/asset-counts', {
          params: { query: status === undefined ? {} : { status } },
          signal,
        }),
      ),
  });
}

export function useAssetCount(id: number | undefined) {
  return useQuery({
    queryKey: countKeys.one(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/asset-counts/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useAssetCountLines(id: number, locationId: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: countKeys.lines(id, locationId),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/asset-counts/{id}/lines', {
          params: { path: { id }, query: locationId === undefined ? {} : { locationId } },
          signal,
        }),
      ),
  });
}

/** Inventarele în desfășurare care cuprind locațiile date: avertismentul pe bonul de mișcare și pe transferul de obiecte de inventar. */
export function useRunningCounts(locationIds: readonly number[]) {
  const ids = [...new Set(locationIds.filter((l) => l > 0))].sort((a, b) => a - b);
  return useQuery({
    queryKey: countKeys.running(ids),
    enabled: ids.length > 0,
    staleTime: 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/asset-counts/running', { params: { query: { locationIds: ids } }, signal })),
  });
}

export const countApi = {
  save: async (d: CountDraft) => unwrap(await api.POST('/api/fixed-assets/asset-counts', { body: saveBody(d) })),
  start: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/start', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  refresh: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/refresh', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  /** Decizia de inventariere semnata (pasul 5.1): o decizie noua o inlocuieste pe cea veche; refuzata la inventarul inchis sau anulat (65405). */
  attachDecision: async (id: number, file: File) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/decision', {
        params: { path: { id } },
        body: { id, fileName: file.name, content: await fileToBase64(file) },
      }),
    ),
};
