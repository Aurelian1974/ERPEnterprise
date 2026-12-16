import { addDecimals, compareDecimals, decimalOf, decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseAmount } from './fixedAssetsApi';

// Mijloace fixe › Compunere și descompunere (02.15 M4 3.4; machetele m4-07, m4-08; pasul M4.8). Sumele mutate le calculează serverul la validare.

type S = components['schemas'];
export type RestructureListItem = S['AssetRestructureListItemDto'];
export type Restructure = S['AssetRestructureDto'];

export const RESTRUCTURE_DOCUMENT_TYPE = 'FixedAssets.AssetRestructure';
export const MERGE = 'MERGE';
export const SPLIT = 'SPLIT';
export type RestructureKind = typeof MERGE | typeof SPLIT;
export const restructureBehavior = (kind: RestructureKind) => (kind === MERGE ? 'Restructure.Merge' : 'Restructure.Split');

export interface RestructureSourceDraft {
  readonly id: number;
  readonly inventoryNumber: string;
  readonly name: string;
}

export interface RestructureTargetDraft {
  readonly keepsSource: boolean;
  readonly name: string;
  /** Procentul sau valoarea brută, după modul repartizării (text introdus de utilizator). */
  readonly share: string;
  readonly locationId: number | null;
  readonly costCenterId: number | null;
  readonly life: string;
}

export interface RestructureDraft {
  readonly kind: RestructureKind;
  readonly transactionTypeId: number | null;
  readonly date: string;
  readonly effectiveMonth: string;
  readonly notes: string;
  /** Repartizarea descompunerii: procente sau valori brute. */
  readonly mode: 'percent' | 'gross';
  readonly sources: readonly RestructureSourceDraft[];
  readonly targets: readonly RestructureTargetDraft[];
  /** La compunere, fișa existentă care primește sursele (răspunsul 10); durata țintei = durata prelungită, gol = durata ei rămasă. */
  readonly existing: RestructureSourceDraft | null;
}

export type RestructureErrorKey =
  | 'fa.mvm.dateRequired'
  | 'fa.cdm.minSources'
  | 'fa.cdm.oneSource'
  | 'fa.cdm.minTargets'
  | 'fa.cdm.nameRequired'
  | 'fa.cdm.shareInvalid'
  | 'fa.cdm.percentTotal'
  | 'fa.cdm.lifeInvalid';

/** Procentele fac 100 (comparat la a șasea zecimală, precizia coloanei). */
const hundred = (values: readonly number[]) => compareDecimals(addDecimals(...values.map(decimalOf)), '100') === 0;

export function restructureErrors(draft: RestructureDraft): RestructureErrorKey[] {
  const errors: RestructureErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.kind === MERGE && draft.sources.length < 2) errors.push('fa.cdm.minSources');
  if (draft.kind === SPLIT && draft.sources.length !== 1) errors.push('fa.cdm.oneSource');
  if (draft.kind === SPLIT && draft.targets.length < 2) errors.push('fa.cdm.minTargets');
  if (draft.existing === null && draft.targets.some((x) => !x.keepsSource && x.name.trim() === '')) errors.push('fa.cdm.nameRequired');
  if (draft.targets.some((x) => x.life.trim() !== '' && !/^\d{1,4}$/.test(x.life.trim()))) errors.push('fa.cdm.lifeInvalid');
  if (draft.kind === SPLIT) {
    const shares = draft.targets.map((x) => parseAmount(x.share));
    if (shares.some((v) => v === undefined || v <= 0 || (draft.mode === 'percent' && v >= 100))) {
      errors.push('fa.cdm.shareInvalid');
    } else if (draft.mode === 'percent' && draft.targets.length > 0 && !hundred(shares.map((v) => v ?? 0))) {
      errors.push('fa.cdm.percentTotal');
    }
  }
  return errors;
}

/** Ținta nouă goală; la descompunere prima țintă e chiar sursa (rămâne cu o parte). */
export const emptyTarget = (keepsSource = false): RestructureTargetDraft => ({
  keepsSource,
  name: '',
  share: '',
  locationId: null,
  costCenterId: null,
  life: '',
});

export function newRestructureDraft(kind: RestructureKind, date: string): RestructureDraft {
  return {
    kind,
    transactionTypeId: null,
    date,
    effectiveMonth: '',
    notes: '',
    mode: 'percent',
    sources: [],
    existing: null,
    targets: kind === MERGE ? [emptyTarget()] : [emptyTarget(true), emptyTarget()],
  };
}

export const restructureKeys = {
  all: ['fixed-assets', 'restructures'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'restructures', 'list', status ?? 0] as const,
  detail: (id: number) => ['fixed-assets', 'restructures', 'detail', id] as const,
};

export function useRestructures(status: number | undefined) {
  return useQuery({
    queryKey: restructureKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/restructures', {
          params: { query: status === undefined ? {} : { status } },
          signal,
        }),
      ),
  });
}

export function useRestructure(id: number | undefined) {
  return useQuery({
    queryKey: restructureKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/restructures/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

/** Corpul țintelor: procentul sau valoarea brută numai la descompunere (serverul calculează sumele mutate). */
export function restructureTargetsBody(d: RestructureDraft) {
  return d.targets.map((x) => {
    const share = d.kind === SPLIT ? decimalOrNull(parseAmount(x.share)) : null;
    return {
      keepsSource: x.keepsSource,
      name: x.keepsSource || d.existing !== null ? null : text(x.name),
      sharePercent: d.mode === 'percent' ? share : null,
      grossAmount: d.mode === 'gross' ? share : null,
      locationId: x.locationId,
      responsibleEmployeeId: null,
      costCenterId: x.costCenterId,
      remainingLifeMonths: x.life.trim() === '' ? null : Number(x.life.trim()),
    };
  });
}

const header = (d: RestructureDraft) => ({
  documentDate: d.date,
  effectiveMonth: d.effectiveMonth === '' ? null : d.effectiveMonth,
  notes: text(d.notes),
  sourceAssetIds: d.sources.map((s) => s.id),
  targets: restructureTargetsBody(d),
  targetAssetId: d.kind === MERGE ? (d.existing?.id ?? null) : null,
});

export const restructureApi = {
  create: async (d: RestructureDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/restructures', {
        body: { transactionTypeId: d.transactionTypeId ?? 0, ...header(d) },
      }),
    ),
  save: async (id: number, d: RestructureDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/restructures/{id}', {
        params: { path: { id } },
        body: { id, ...header(d), rowVersion },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/restructures/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) =>
    unwrap(await api.POST('/api/fixed-assets/restructures/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } })),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/restructures/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};
