import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › Conservare (02.15 M4 3.3; macheta m4-06; pasul M4.7): punerea în conservare (CNS-PUN) și repunerea în funcțiune (CNS-REP).

type S = components['schemas'];
export type ConservationListItem = S['AssetConservationListItemDto'];
export type Conservation = S['AssetConservationDto'];
export type ConservationLine = S['AssetConservationLineDto'];

export const CONSERVATION_DOCUMENT_TYPE = 'FixedAssets.AssetConservation';
export const CONSERVATION_START = 'START';
export const CONSERVATION_END = 'END';
export const CONSERVATION_START_BEHAVIOR = 'Conservation.Start';

/** Regimurile din masca liniei (1 BOOK, 2 TAX, 4 IFRS), în ordinea afișării. */
export function suspendedBooks(mask: number | null | undefined): string[] {
  const value = mask ?? 0;
  return [
    ['BOOK', 1],
    ['TAX', 2],
    ['IFRS', 4],
  ]
    .filter(([, bit]) => (value & Number(bit)) !== 0)
    .map(([code]) => String(code));
}

/** Masca regimurilor suspendate după setările firmei (ciorna): BOOK și IFRS după setarea contabilă, TAX după cea fiscală. */
export const settingsMask = (book: boolean, tax: boolean) => (book ? 1 + 4 : 0) + (tax ? 2 : 0);

/** Lunile scurse de la suspendare până la luna dată (aaaa-ll-01), cel puțin 0: lunile suspendate ale unei puneri încă deschise. */
export function monthsSince(from: string | null | undefined, month: string): number {
  if (from == null || from.length < 7 || month.length < 7) {
    return 0;
  }
  const months = (Number(month.slice(0, 4)) - Number(from.slice(0, 4))) * 12 + Number(month.slice(5, 7)) - Number(from.slice(5, 7));
  return Math.max(0, months);
}

export interface ConservationDraft {
  readonly transactionTypeId: number | null;
  readonly date: string;
  readonly effectiveMonth: string;
  readonly reasonId: number | null;
  readonly expectedEnd: string;
  readonly notes: string;
  readonly assets: readonly { readonly id: number; readonly inventoryNumber: string; readonly name: string }[];
}

export type ConservationErrorKey = 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.cns.expectedInvalid';

export function conservationErrors(draft: ConservationDraft): ConservationErrorKey[] {
  const errors: ConservationErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.assets.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.expectedEnd !== '' && draft.date !== '' && draft.expectedEnd <= draft.date) errors.push('fa.cns.expectedInvalid');
  return errors;
}

export const conservationKeys = {
  all: ['fixed-assets', 'conservations'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'conservations', 'list', status ?? 0] as const,
  detail: (id: number) => ['fixed-assets', 'conservations', 'detail', id] as const,
};

export function useConservations(status: number | undefined) {
  return useQuery({
    queryKey: conservationKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/conservations', {
          params: { query: status === undefined ? {} : { status } },
          signal,
        }),
      ),
  });
}

export function useConservation(id: number | undefined) {
  return useQuery({
    queryKey: conservationKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/conservations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

const header = (d: ConservationDraft) => ({
  documentDate: d.date,
  effectiveMonth: d.effectiveMonth === '' ? null : d.effectiveMonth,
  reasonId: d.reasonId,
  expectedEndDate: d.expectedEnd === '' ? null : d.expectedEnd,
  notes: text(d.notes),
  assetIds: d.assets.map((a) => a.id),
});

export const conservationApi = {
  create: async (d: ConservationDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/conservations', {
        body: { transactionTypeId: d.transactionTypeId ?? 0, ...header(d) },
      }),
    ),
  save: async (id: number, d: ConservationDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/conservations/{id}', {
        params: { path: { id } },
        body: { id, ...header(d), rowVersion },
      }),
    ),
  end: async (id: number, date: string, effectiveMonth: string | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/conservations/{id}/end', {
        params: { path: { id } },
        body: { sourceConservationId: id, documentDate: date, effectiveMonth },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/conservations/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) =>
    unwrap(await api.POST('/api/fixed-assets/conservations/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } })),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/conservations/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};
