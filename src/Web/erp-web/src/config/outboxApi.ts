import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type OutboxSummary = components['schemas']['OutboxSummaryDto'];
export type OutboxPage = components['schemas']['OutboxPageDto'];
export type OutboxRow = components['schemas']['OutboxMessageRowDto'];
export type OutboxDetail = components['schemas']['OutboxMessageDetailDto'];

/** Starea mesajului (core.Outbox.Status): 0 in asteptare, 1 procesat, 2 esuat. */
export const OUTBOX_STATUS = { pending: 0, processed: 1, failed: 2 } as const;
export type OutboxStatus = (typeof OUTBOX_STATUS)[keyof typeof OUTBOX_STATUS];

export const OUTBOX_PAGE_SIZE = 50;

/** Macheta 07i: „Actualizat automat la 10 s”; contorul din meniu se reimprospateaza mai rar. */
export const OUTBOX_REFRESH_MS = 10_000;
export const OUTBOX_BADGE_REFRESH_MS = 60_000;

export interface OutboxFilter {
  readonly status?: OutboxStatus | undefined;
  readonly eventType?: string | undefined;
  readonly search: string;
  readonly page: number;
}

export const outboxKeys = {
  all: ['core', 'outbox'] as const,
  summary: ['core', 'outbox', 'summary'] as const,
  list: (filter: OutboxFilter) => ['core', 'outbox', 'list', filter] as const,
  message: (id: number) => ['core', 'outbox', 'message', id] as const,
};

export function useOutboxSummary(refetchInterval = OUTBOX_REFRESH_MS) {
  return useQuery({
    queryKey: outboxKeys.summary,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/outbox/summary', { signal })),
    refetchInterval,
  });
}

export function useOutboxPage(filter: OutboxFilter) {
  return useQuery({
    queryKey: outboxKeys.list(filter),
    queryFn: async ({ signal }) => {
      const search = filter.search.trim();
      return unwrap(
        await api.GET('/api/core/outbox', {
          params: {
            query: {
              ...(filter.status === undefined ? {} : { Status: filter.status }),
              ...(filter.eventType === undefined ? {} : { EventType: filter.eventType }),
              ...(search === '' ? {} : { Search: search }),
              Page: filter.page,
              PageSize: OUTBOX_PAGE_SIZE,
            },
          },
          signal,
        }),
      );
    },
    placeholderData: keepPreviousData,
    refetchInterval: OUTBOX_REFRESH_MS,
  });
}

export function useOutboxMessage(id: number | undefined) {
  return useQuery({
    queryKey: outboxKeys.message(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/outbox/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });
}

/** Reia mesajele esuate alese sau, fara lista, toate esuatele vizibile; intoarce cate au fost reluate. */
export async function retryOutbox(ids: readonly number[] | null): Promise<number> {
  return unwrap(await api.POST('/api/core/outbox/retry', { body: { ids: ids === null ? null : [...ids] } })).retried;
}

/** Durata in secunde, cu o zecimala („0,8 s”). */
export function durationText(ms: number | null | undefined): string {
  return ms == null ? '—' : `${(ms / 1000).toLocaleString('ro-RO', { maximumFractionDigits: 1 })} s`;
}

/** Continutul JSON, indentat; daca nu e JSON valid, textul ca atare. */
export function prettyPayload(payload: string): string {
  try {
    return JSON.stringify(JSON.parse(payload) as unknown, null, 2);
  } catch {
    return payload;
  }
}
