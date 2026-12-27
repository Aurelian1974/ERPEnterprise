import { decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { typedDecimal } from '../format/typedNumber';

// Diferențele inventarului (02.15 M7 3.3; pasul M7.3; ecranul m7-03): rezolvările permise pe felul diferenței și al bunului (aceeași matrice ca
// serverul, fa.usp_AssetCount_Resolve), verificarea formularului, salvarea, validarea cu ciornele generate, închiderea și procesul-verbal.

type S = components['schemas'];
export type Difference = S['AssetCountDifferenceDto'];

export const DIFF = { MISSING: 1, SURPLUS: 2, OTHER: 3, CONDITION: 4, EXTRA: 5, DOCUMENTARY: 6 } as const;
export const RES = {
  CHARGED: 1,
  NON_IMPUTABLE: 2,
  SURPLUS: 3,
  MOVE: 4,
  IMPAIRMENT: 5,
  SCRAP: 6,
  CONSERVATION: 7,
  NO_ACTION: 8,
  SCAN_ERROR: 9,
  DISPOSED_LATER: 10,
  CONFIRMED: 11,
} as const;

/** Rezolvările permise: lipsa (MF, OB, terți), plusul, alt loc, starea, extra și verificarea documentară. */
export function allowedResolutions(d: Pick<Difference, 'differenceKind' | 'lineKind'>): readonly number[] {
  const k = d.lineKind;
  switch (d.differenceKind) {
    case DIFF.MISSING:
      return k === 1 ? [1, 2, 9, 10] : k === 2 ? [1, 2, 9] : [8, 9];
    case DIFF.SURPLUS:
      return [3, 9];
    case DIFF.OTHER:
      return k === 3 ? [8] : [4, 8];
    case DIFF.CONDITION:
      return k === 1 ? [5, 6, 7, 8] : k === 2 ? [6, 8] : [8];
    case DIFF.EXTRA:
      return [3, 8, 9];
    case DIFF.DOCUMENTARY:
      return [11, 1, 2, 10];
    default:
      return [];
  }
}

export interface ResolutionDraft {
  readonly resolutionKind: number | null;
  readonly chargeEmployeeId: number | null;
  readonly chargeAmount: string;
  readonly fairValue: string;
  readonly assetGroupId: number | null;
  readonly reason: string;
}

export const draftOf = (d: Difference): ResolutionDraft => ({
  resolutionKind: d.resolutionKind,
  chargeEmployeeId: d.chargeEmployeeId,
  chargeAmount: d.chargeAmount ?? '',
  fairValue: d.fairValue ?? '',
  assetGroupId: d.assetGroupId,
  reason: d.reason ?? '',
});

export const differenceKey = (d: Pick<Difference, 'assetCountLineId' | 'assetCountScanId' | 'differenceKind'>) =>
  d.assetCountLineId !== null ? `L${String(d.assetCountLineId)}-${String(d.differenceKind)}` : `S${String(d.assetCountScanId)}`;

const amount = (v: string): number | null => {
  const value = typedDecimal(v);
  return value !== undefined && /^\d+(\.\d{1,2})?$/.test(value) ? Number(value) : null;
};

/** Cheia textului de eroare al rezolvării incomplete, sau undefined. */
export function resolutionProblem(d: Difference, r: ResolutionDraft): string | undefined {
  // Serverul nu sterge o rezolvare salvata: randul golit opreste salvarea, altfel vechea rezolvare ar reaparea fara niciun mesaj.
  if (r.resolutionKind === null) return d.resolutionKind === null ? undefined : 'fa.diff.problem.cleared';
  if (!allowedResolutions(d).includes(r.resolutionKind)) return 'fa.diff.problem.kind';
  if (r.resolutionKind === RES.CHARGED && (r.chargeEmployeeId === null || (amount(r.chargeAmount) ?? 0) <= 0)) return 'fa.diff.problem.charge';
  if ((r.resolutionKind === RES.NO_ACTION || r.resolutionKind === RES.SCAN_ERROR) && r.reason.trim() === '') return 'fa.diff.problem.reason';
  if (d.differenceKind === DIFF.EXTRA && r.resolutionKind === RES.SURPLUS && (r.assetGroupId === null || (amount(r.fairValue) ?? 0) <= 0)) {
    return 'fa.diff.problem.surplus';
  }
  if (r.resolutionKind === RES.IMPAIRMENT && amount(r.fairValue) === null) return 'fa.diff.problem.recoverable';
  return undefined;
}

export const resolutionBody = (d: Difference, r: ResolutionDraft) => ({
  assetCountLineId: d.assetCountLineId,
  assetCountScanId: d.assetCountScanId,
  differenceKind: d.differenceKind,
  resolutionKind: r.resolutionKind ?? 0,
  chargeEmployeeId: r.resolutionKind === RES.CHARGED ? r.chargeEmployeeId : null,
  chargeAmount: r.resolutionKind === RES.CHARGED ? decimalOrNull(amount(r.chargeAmount)) : null,
  fairValue: r.resolutionKind === RES.SURPLUS || r.resolutionKind === RES.IMPAIRMENT ? decimalOrNull(amount(r.fairValue)) : null,
  assetGroupId: r.resolutionKind === RES.SURPLUS ? r.assetGroupId : null,
  reason: r.reason.trim() === '' ? null : r.reason.trim(),
});

export const differenceKeys = { list: (id: number) => ['fixed-assets', 'asset-counts', 'differences', id] as const };

export function useDifferences(id: number, enabled: boolean) {
  return useQuery({
    queryKey: differenceKeys.list(id),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/asset-counts/{id}/differences', { params: { path: { id } }, signal })),
  });
}

export const differencesApi = {
  resolve: async (id: number, rows: readonly ReturnType<typeof resolutionBody>[]) =>
    unwrap(await api.POST('/api/fixed-assets/asset-counts/{id}/resolutions', { params: { path: { id } }, body: { id, resolutions: [...rows] } })),
  validate: async (id: number, rowVersion: string, unfinishedReason?: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion, unfinishedReason: unfinishedReason ?? null },
      }),
    ),
  close: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/asset-counts/{id}/close', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};
