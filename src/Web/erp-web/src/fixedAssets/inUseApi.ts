import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › Obiecte de inventar (02.15 M6; machetele m6-01, m6-02; pasul M6.1): pozițiile în folosință și darea în folosință (OBF).

type S = components['schemas'];
export type InUseRecordRow = S['InUseRecordRow'];
export type InUseRecordPage = S['InUseRecordPage'];
export type InUseIssue = S['InUseIssueDto'];
export type InUseIssueLine = S['InUseIssueLineDto'];
export type InUseIssueListItem = S['InUseIssueListItemDto'];
export type InUseItemOption = S['InUseItemOption'];

export const IN_USE_DOCUMENT_TYPE = 'FixedAssets.InUseIssue';
export const IN_USE_OPENING_BEHAVIOR = 'InUse.OpeningBalance';
export const IN_USE_PAGE_SIZE = 100;

export interface InUseFilters {
  readonly atDate: string;
  readonly employeeId: number | null;
  readonly locationId: number | null;
  readonly search: string;
  readonly skip: number;
}

export interface InUseLineDraft {
  readonly lineNumber: number;
  readonly sourceLineId: number | null;
  readonly itemId: number | null;
  readonly itemLabel: string;
  readonly quantity: string;
  readonly unitValue: string;
  readonly employeeId: number | null;
  readonly locationId: number | null;
  readonly costCenterId: number | null;
}

export interface InUseDraft {
  readonly date: string;
  readonly notes: string;
  readonly lines: readonly InUseLineDraft[];
}

export type InUseErrorKey = 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.inuse.itemRequired' | 'fa.inuse.quantityInvalid' | 'fa.inuse.valueInvalid';

const decimalPattern = /^\d+([.,]\d{1,6})?$/;
const positive = (value: string) => decimalPattern.test(value.trim()) && Number(value.trim().replace(',', '.')) > 0;
const nonNegative = (value: string) => decimalPattern.test(value.trim());

/** Erorile ciornei înainte de salvare; liniile fără primitor sunt permise în ciornă (lista „De dat în folosință”), validarea le refuză. */
export function inUseErrors(draft: InUseDraft): InUseErrorKey[] {
  const errors: InUseErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.lines.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.lines.some((l) => l.itemId === null)) errors.push('fa.inuse.itemRequired');
  if (draft.lines.some((l) => !positive(l.quantity))) errors.push('fa.inuse.quantityInvalid');
  if (draft.lines.some((l) => !nonNegative(l.unitValue))) errors.push('fa.inuse.valueInvalid');
  return errors;
}

/** Liniile fără persoană și fără locație: validarea documentului le refuză (65751). */
export const pendingLines = (lines: readonly { readonly employeeId: number | null; readonly locationId: number | null }[]) =>
  lines.filter((l) => l.employeeId === null && l.locationId === null).length;

/** Împarte o linie a bonului în două: prima păstrează o bucată, a doua restul (numai cantități întregi mai mari decât 1). */
export function splitLine(lines: readonly InUseLineDraft[], lineNumber: number): InUseLineDraft[] {
  const index = lines.findIndex((l) => l.lineNumber === lineNumber);
  const line = lines[index];
  const quantity = Number(line?.quantity.replace(',', '.'));
  if (line === undefined || !Number.isInteger(quantity) || quantity < 2) {
    return [...lines];
  }
  const next = Math.max(...lines.map((l) => l.lineNumber)) + 1;
  const copy = [...lines];
  copy.splice(index, 1, { ...line, quantity: '1' }, { ...line, lineNumber: next, quantity: String(quantity - 1), employeeId: null, locationId: null });
  return copy;
}

const decimal = (value: string) => Number(value.trim().replace(',', '.'));

export const inUseKeys = {
  all: ['fixed-assets', 'in-use'] as const,
  records: (f: InUseFilters) => ['fixed-assets', 'in-use', 'records', f] as const,
  issues: (status: number | undefined, pending: boolean) => ['fixed-assets', 'in-use', 'issues', status ?? 0, pending] as const,
  issue: (id: number) => ['fixed-assets', 'in-use', 'issue', id] as const,
  items: (search: string) => ['fixed-assets', 'in-use', 'items', search] as const,
};

export function useInUseRecords(filters: InUseFilters) {
  return useQuery({
    queryKey: inUseKeys.records(filters),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/records', {
      params: {
        query: {
          ...(filters.atDate === '' ? {} : { atDate: filters.atDate }), ...(filters.employeeId === null ? {} : { employeeId: filters.employeeId }),
          ...(filters.locationId === null ? {} : { locationId: filters.locationId }),
          ...(filters.search.trim() === '' ? {} : { search: filters.search.trim() }), skip: filters.skip, take: IN_USE_PAGE_SIZE,
        },
      },
      signal,
    })),
  });
}

export function useInUseIssues(status: number | undefined, pending: boolean) {
  return useQuery({
    queryKey: inUseKeys.issues(status, pending),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/issues', {
      params: { query: { ...(status === undefined ? {} : { status }), ...(pending ? { pending: true } : {}) } }, signal,
    })),
  });
}

export function useInUseIssue(id: number | undefined) {
  return useQuery({
    queryKey: inUseKeys.issue(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/issues/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useInUseItems(search: string) {
  return useQuery({
    queryKey: inUseKeys.items(search),
    placeholderData: keepPreviousData,
    staleTime: 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/items', {
      params: { query: search.trim() === '' ? {} : { search: search.trim() } }, signal,
    })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

const lines = (d: InUseDraft) => d.lines.map((l) => ({
  lineNumber: l.lineNumber, sourceLineId: l.sourceLineId, itemId: l.itemId ?? 0, itemVariantId: null, quantity: decimal(l.quantity),
  unitValue: decimal(l.unitValue), employeeId: l.employeeId, locationId: l.locationId, costCenterId: l.costCenterId, notes: null,
}));

export const inUseApi = {
  create: async (transactionTypeId: number, d: InUseDraft) => unwrap(await api.POST('/api/fixed-assets/in-use/issues', {
    body: { transactionTypeId, documentDate: d.date, notes: text(d.notes), lines: lines(d) },
  })),
  save: async (id: number, d: InUseDraft, rowVersion: string) => unwrap(await api.PUT('/api/fixed-assets/in-use/issues/{id}', {
    params: { path: { id } }, body: { id, documentDate: d.date, notes: text(d.notes), lines: lines(d), rowVersion },
  })),
  validate: async (id: number, rowVersion: string) => unwrap(await api.POST('/api/fixed-assets/in-use/issues/{id}/validate', {
    params: { path: { id } }, body: { id, rowVersion },
  })),
  cancel: async (id: number, rowVersion: string) => unwrap(await api.POST('/api/fixed-assets/in-use/issues/{id}/cancel', {
    params: { path: { id } }, body: { id, rowVersion },
  })),
};
