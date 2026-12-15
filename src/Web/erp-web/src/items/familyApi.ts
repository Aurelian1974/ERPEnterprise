import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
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

export function useFamilyActions(itemId?: number) {
  const queryClient = useQueryClient();
  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: familyKeys.all });
    await queryClient.invalidateQueries({ queryKey: ['core', 'items'] });
    if (itemId !== undefined) {
      await queryClient.invalidateQueries({ queryKey: itemKeys.detail(itemId) });
    }
  };
  const save = useMutation({
    mutationFn: async (body: SaveFamily) => unwrap(await api.PUT('/api/core/item-families', { body })),
    onSuccess: refresh,
  });
  const setFamily = useMutation({
    mutationFn: async (v: { readonly itemId: number; readonly familyId: number | null; readonly resetCnCode: boolean }) =>
      unwrap(
        await api.PUT('/api/core/items/{id}/family', {
          params: { path: { id: v.itemId } },
          body: { itemId: v.itemId, familyId: v.familyId, resetCnCode: v.resetCnCode },
        }),
      ),
    onSuccess: refresh,
  });
  const saveTradeInfo = useMutation({
    mutationFn: async (v: { readonly itemId: number; readonly country: string | null; readonly rowVersion: string | null }) =>
      unwrap(
        await api.PUT('/api/core/items/{id}/trade-info', {
          params: { path: { id: v.itemId } },
          body: { itemId: v.itemId, countryOfOriginCode: v.country, rowVersion: v.rowVersion },
        }),
      ),
    onSuccess: refresh,
  });
  return { save, setFamily, saveTradeInfo };
}
