import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseAmount } from './fixedAssetsApi';

// Mijloace fixe › Ieșiri (02.15 M5; macheta m5-03; pașii M5.1, M5.2): casarea IMF-CAS cu comisia, aprobarea și materialele recuperate (intrarea NIR-REC în
// Stocuri la validare); celelalte ieșiri vin cu pașii lor.

type S = components['schemas'];
export type DisposalListItem = S['AssetDisposalListItemDto'];
export type Disposal = S['AssetDisposalDto'];
export type DisposalLine = S['AssetDisposalLineDto'];
export type DisposalBook = S['AssetDisposalBookDto'];
export type RecoveryVariant = S['RecoveryVariantDto'];

export const DISPOSAL_DOCUMENT_TYPE = 'FixedAssets.AssetDisposal';
export const SCRAP_BEHAVIOR = 'Disposal.Scrap';
export const DISPOSAL_KINDS = ['SALE', 'SCRAP', 'SHORTAGE', 'DONATION', 'CONTRIBUTION', 'GROUP', 'TO_OB'] as const;

export interface DisposalMemberDraft {
  readonly employeeId: number | null;
  readonly isChairman: boolean;
  readonly role: string;
}

/** Un material recuperat din ciornă: cantitatea și prețul ca text românesc; valoarea o calculează serverul la salvare. */
export interface RecoveryDraft {
  readonly itemVariantId: number;
  readonly label: string;
  readonly uomCode: string;
  readonly qty: string;
  readonly unitPrice: string;
}

export interface DisposalDraft {
  readonly transactionTypeId: number | null;
  readonly date: string;
  readonly reasonId: number | null;
  readonly notes: string;
  readonly assets: readonly { readonly id: number; readonly inventoryNumber: string; readonly name: string }[];
  readonly members: readonly DisposalMemberDraft[];
  readonly warehouseId: number | null;
  readonly recoveries: readonly RecoveryDraft[];
}

export type DisposalErrorKey = 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.pif.memberRequired' | 'fa.pif.oneChairman' | 'fa.pif.duplicateMember'
  | 'fa.imf.recoveryWarehouseRequired' | 'fa.imf.recoveryQtyInvalid' | 'fa.imf.recoveryPriceInvalid';

/** Erorile de formă ale ciornei: data, fișele, comisia (membrii aleși, un singur președinte, fără repetări). Președintele și aprobarea se cer la validare. */
export function disposalErrors(draft: DisposalDraft): DisposalErrorKey[] {
  const errors: DisposalErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.assets.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.members.some((m) => m.employeeId === null)) errors.push('fa.pif.memberRequired');
  if (draft.members.filter((m) => m.isChairman).length > 1) errors.push('fa.pif.oneChairman');
  const ids = draft.members.map((m) => m.employeeId).filter((id) => id !== null);
  if (new Set(ids).size !== ids.length) errors.push('fa.pif.duplicateMember');
  if (draft.recoveries.length > 0 && draft.warehouseId === null) errors.push('fa.imf.recoveryWarehouseRequired');
  if (draft.recoveries.some((r) => !((parseAmount(r.qty) ?? 0) > 0))) errors.push('fa.imf.recoveryQtyInvalid');
  if (draft.recoveries.some((r) => !((parseAmount(r.unitPrice) ?? -1) >= 0))) errors.push('fa.imf.recoveryPriceInvalid');
  return errors;
}

/** Valoarea unui regim al liniei (null dacă linia nu are regimul sau valorile nu sunt vizibile). */
export const bookOf = (books: readonly DisposalBook[], lineId: number, book: string) => books.find((b) => b.lineId === lineId && b.bookCode === book);

/** Casarea și trecerea în OB se validează cu comisia (președinte) și aprobarea șefului administrativ (65620). */
export const needsApproval = (kind: string) => kind === 'SCRAP' || kind === 'TO_OB';

export const disposalKeys = {
  all: ['fixed-assets', 'disposals'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'disposals', 'list', status ?? 0] as const,
  detail: (id: number) => ['fixed-assets', 'disposals', 'detail', id] as const,
};

export function useDisposals(status: number | undefined) {
  return useQuery({
    queryKey: disposalKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/disposals', {
      params: { query: status === undefined ? {} : { status } }, signal,
    })),
  });
}

export function useDisposal(id: number | undefined) {
  return useQuery({
    queryKey: disposalKeys.detail(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/disposals/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

const body = (d: DisposalDraft) => ({
  documentDate: d.date, reasonId: d.reasonId, partnerId: null, notes: text(d.notes),
  lines: d.assets.map((a) => ({ assetId: a.id, incomeAmount: null, sourceLineId: null })),
  members: d.members.map((m) => ({ employeeId: m.employeeId ?? 0, isChairman: m.isChairman, role: text(m.role) })),
  recoveryWarehouseId: d.recoveries.length === 0 ? null : d.warehouseId,
  recoveries: d.recoveries.map((r) => ({ itemVariantId: r.itemVariantId, qty: parseAmount(r.qty) ?? 0, unitPrice: parseAmount(r.unitPrice) ?? 0 })),
});

export function useRecoveryWarehouses(enabled: boolean) {
  return useQuery({
    queryKey: ['fixed-assets', 'disposals', 'recovery-warehouses'] as const,
    enabled,
    staleTime: 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/disposals/recovery-warehouses', { signal })),
  });
}

export async function searchRecoveryVariants(search: string): Promise<RecoveryVariant[]> {
  return unwrap(await api.GET('/api/fixed-assets/disposals/recovery-variants', { params: { query: { search } } }));
}

export const disposalApi = {
  create: async (d: DisposalDraft) => unwrap(await api.POST('/api/fixed-assets/disposals', {
    body: { transactionTypeId: d.transactionTypeId ?? 0, ...body(d) },
  })),
  save: async (id: number, d: DisposalDraft, rowVersion: string) => unwrap(await api.PUT('/api/fixed-assets/disposals/{id}', {
    params: { path: { id } }, body: { id, ...body(d), rowVersion },
  })),
  approve: async (id: number, approve: boolean, rowVersion: string) => unwrap(await api.POST('/api/fixed-assets/disposals/{id}/approve', {
    params: { path: { id } }, body: { id, approve, rowVersion },
  })),
  validate: async (id: number, rowVersion: string) => unwrap(await api.POST('/api/fixed-assets/disposals/{id}/validate', {
    params: { path: { id } }, body: { id, rowVersion },
  })),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) => unwrap(await api.POST(
    '/api/fixed-assets/disposals/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } },
  )),
  cancel: async (id: number, rowVersion: string) => unwrap(await api.POST('/api/fixed-assets/disposals/{id}/cancel', {
    params: { path: { id } }, body: { id, rowVersion },
  })),
};
