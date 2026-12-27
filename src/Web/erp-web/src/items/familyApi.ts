import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { itemKeys } from './itemApi';

export type ItemFamily = components['schemas']['ItemFamilyDto'];
export type SaveFamily = components['schemas']['SaveItemFamily'];
export type FamilyCnPreview = components['schemas']['ItemFamilyCnPreviewDto'];

export const familyKeys = { all: ['core', 'item-families'] as const };

/** Familiile de articole; lista veche ramane pe ecran cat se reincarca (UI-12). */
export function useItemFamilies(enabled = true) {
  return useQuery({
    queryKey: familyKeys.all,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/item-families', { signal })),
  });
}

/** Cate articole preiau si cate pastreaza codul propriu daca familia primeste codul NC8 dat. */
export async function previewFamilyCn(id: number, cnCode: string | null): Promise<FamilyCnPreview> {
  return unwrap(await api.GET('/api/core/item-families/{id}/cn-preview', { params: { path: { id }, query: cnCode === null ? {} : { cnCode } } }));
}

/** Ce se reciteste dupa o scriere a familiilor: familiile si articolele, care mostenesc codul NC8. */
export const familyWriteKeys = [familyKeys.all, itemKeys.all] as const;

/** Scrierile familiilor de articole; recitirea o face ecranul (`useServerAction`). */
export const familyApi = {
  async save(body: SaveFamily) {
    return unwrap(await api.PUT('/api/core/item-families', { body }));
  },
  async setFamily(itemId: number, familyId: number | null, resetCnCode: boolean, rowVersion: string) {
    return unwrap(await api.PUT('/api/core/items/{id}/family', { params: { path: { id: itemId } }, body: { itemId, familyId, rowVersion, resetCnCode } }));
  },
  async saveTradeInfo(itemId: number, countryOfOriginCode: string | null, rowVersion: string | null) {
    return unwrap(await api.PUT('/api/core/items/{id}/trade-info', { params: { path: { id: itemId } }, body: { itemId, countryOfOriginCode, rowVersion } }));
  },
};
