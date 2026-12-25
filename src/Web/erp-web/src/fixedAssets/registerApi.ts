import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components, operations } from '../api/schema';
import { pagedQuery } from '../components/useListPage';

// Mijloace fixe › registrul (02.15 M2 3.1, 11; machetele m2-01 lista fiselor si m2-02 fisa, pasul M2.7a). Sumele vin ca text invariant de pe server
// si lipsesc (null) fara dreptul FixedAssets.Asset.ViewValues.

export type AssetPage = components['schemas']['AssetPageDto'];
export type AssetListItem = components['schemas']['AssetListItemDto'];
export type AssetDetail = components['schemas']['AssetDetailDto'];
export type AssetBookDetail = components['schemas']['AssetBookDetailDto'];
export type AssetPlacement = components['schemas']['AssetPlacementDto'];
type AssetQuery = NonNullable<operations['GetAssets']['parameters']['query']>;

export const ASSET_PAGE_SIZE = 50;

/** Starile fisei (fa.Asset.Status); 0 ciorna nu apare in registru. */
export const ASSET_STATUSES = [1, 2, 3, 4, 7, 8, 9] as const;

/** Domeniul listei: 1 active (1–4), 2 inchise (7–9), 0 toate. */
export type AssetScope = 0 | 1 | 2;
export type AssetQuick = 'none' | 'withoutCommissioning' | 'belowThreshold' | 'warrantyExpiring';

export interface AssetCriteria {
  readonly search: string;
  readonly scope: AssetScope;
  readonly assetGroupId: number | undefined;
  readonly locationId?: number | undefined;
  readonly responsibleEmployeeId?: number | undefined;
  readonly quick: AssetQuick;
  readonly page: number;
}

/** Parametrii GET /assets, fara cei goi (cheia cache-ului ramane stabila). */
export function assetQuery(criteria: AssetCriteria): AssetQuery {
  const search = criteria.search.trim();
  const query: AssetQuery = { Scope: criteria.scope, Page: criteria.page, PageSize: ASSET_PAGE_SIZE };
  if (search !== '') {
    query.Search = search;
  }
  if (criteria.assetGroupId !== undefined) {
    query.AssetGroupId = criteria.assetGroupId;
  }
  if (criteria.locationId !== undefined) {
    query.LocationId = criteria.locationId;
  }
  if (criteria.responsibleEmployeeId !== undefined) {
    query.ResponsibleEmployeeId = criteria.responsibleEmployeeId;
  }
  if (criteria.quick === 'withoutCommissioning') {
    query.WithoutCommissioning = true;
  } else if (criteria.quick === 'belowThreshold') {
    query.BelowThreshold = true;
  } else if (criteria.quick === 'warrantyExpiring') {
    query.WarrantyExpiring = true;
  }
  return query;
}

export const assetKeys = {
  all: ['fixed-assets', 'assets'] as const,
  list: (criteria: AssetCriteria) => ['fixed-assets', 'assets', 'list', assetQuery(criteria)] as const,
  detail: (id: number) => ['fixed-assets', 'assets', 'detail', id] as const,
};

export function useAssets(criteria: AssetCriteria) {
  return useQuery({
    queryKey: assetKeys.list(criteria),
    ...pagedQuery(criteria.page),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/assets', { params: { query: assetQuery(criteria) }, signal })),
  });
}

export function useAsset(id: number | undefined) {
  return useQuery({
    queryKey: assetKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/assets/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export interface DescriptiveDraft {
  readonly name: string;
  readonly serialNumber: string;
  readonly manufactureYear: string;
  readonly warrantyUntil: string;
  readonly notes: string;
}

export const descriptiveOf = (asset: AssetDetail): DescriptiveDraft => ({
  name: asset.name,
  serialNumber: asset.serialNumber ?? '',
  manufactureYear: asset.manufactureYear == null ? '' : String(asset.manufactureYear),
  warrantyUntil: asset.warrantyUntil ?? '',
  notes: asset.notes ?? '',
});

/** Erorile de forma ale campurilor descriptive (aceleasi reguli ca validatorul de pe server). */
export function descriptiveErrors(
  draft: DescriptiveDraft,
  serialRequired: boolean,
): Partial<Record<keyof DescriptiveDraft, 'fa.asset.nameRequired' | 'fa.asset.serialRequired' | 'fa.asset.yearInvalid'>> {
  const errors: Partial<Record<keyof DescriptiveDraft, 'fa.asset.nameRequired' | 'fa.asset.serialRequired' | 'fa.asset.yearInvalid'>> = {};
  if (draft.name.trim() === '') {
    errors.name = 'fa.asset.nameRequired';
  }
  if (serialRequired && draft.serialNumber.trim() === '') {
    errors.serialNumber = 'fa.asset.serialRequired';
  }
  const year = draft.manufactureYear.trim();
  if (year !== '' && (!/^\d{4}$/.test(year) || Number(year) < 1900 || Number(year) > 2100)) {
    errors.manufactureYear = 'fa.asset.yearInvalid';
  }
  return errors;
}

const blank = (text: string) => (text.trim() === '' ? null : text.trim());

export const registerApi = {
  async saveDescriptive(asset: AssetDetail, draft: DescriptiveDraft) {
    return unwrap(
      await api.PUT('/api/fixed-assets/assets/{id}/descriptive', {
        params: { path: { id: asset.id } },
        body: {
          id: asset.id,
          name: draft.name.trim(),
          serialNumber: blank(draft.serialNumber),
          manufactureYear: blank(draft.manufactureYear) === null ? null : Number(draft.manufactureYear.trim()),
          warrantyUntil: blank(draft.warrantyUntil),
          notes: blank(draft.notes),
          rowVersion: asset.rowVersion,
        },
      }),
    );
  },
};
