import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { itemKeys } from './itemApi';
import { familyKeys } from './familyApi';

type Schemas = components['schemas'];
export type ValueList = Schemas['ValueListDto'];
export type ValueListDetail = Schemas['ValueListDetailDto'];
export type ValueListGroup = Schemas['ValueListGroupDto'];
export type ValueListValue = Schemas['ValueListValueDto'];
export type AttributeDefinition = Schemas['ItemAttributeDefinitionDto'];
export type FamilyDetail = Schemas['ItemFamilyDetailDto'];
export type ItemModel = Schemas['ItemModelDto'];
export type ModelAttribute = Schemas['ItemModelAttributeDto'];
export type VariantPage = Schemas['ItemVariantPageDto'];
export type Variant = Schemas['ItemVariantItemDto'];
export type PaletteValue = Schemas['ItemGroupPaletteValueDto'];
export type SlotValue = Schemas['SlotValueInput'];

export const modelKeys = {
  lists: ['core', 'value-lists'] as const,
  list: (id: number) => ['core', 'value-lists', id] as const,
  attributes: ['core', 'item-attributes'] as const,
  family: (id: number) => ['core', 'item-families', id] as const,
  model: (itemId: number) => ['core', 'items', itemId, 'model'] as const,
  variants: (itemId: number) => ['core', 'items', itemId, 'variants'] as const,
  palette: (groupId: number) => ['core', 'item-groups', groupId, 'palette'] as const,
};

export function useValueLists(enabled = true) {
  return useQuery({
    queryKey: modelKeys.lists,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/value-lists', { signal })),
  });
}

export function useValueList(id: number | undefined) {
  return useQuery({
    queryKey: modelKeys.list(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/value-lists/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useAttributeDefinitions(enabled = true) {
  return useQuery({
    queryKey: modelKeys.attributes,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/item-attributes', { signal })),
  });
}

export function useFamilyDetail(id: number | undefined) {
  return useQuery({
    queryKey: modelKeys.family(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/item-families/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useItemModel(itemId: number, enabled = true) {
  return useQuery({
    queryKey: modelKeys.model(itemId),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/items/{id}/model', { params: { path: { id: itemId } }, signal })),
  });
}

export function useItemVariants(itemId: number, enabled = true) {
  return useQuery({
    queryKey: modelKeys.variants(itemId),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/items/{id}/variants', { params: { path: { id: itemId } }, signal })),
  });
}

export function useGroupPalette(groupId: number | undefined) {
  return useQuery({
    queryKey: modelKeys.palette(groupId ?? 0),
    enabled: groupId !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/item-groups/{id}/palette', { params: { path: { id: groupId ?? 0 } }, signal })),
  });
}

/** Salvarile listelor de valori, grupelor, valorilor si atributelor; dupa fiecare se reincarca listele afectate (fara golirea ecranului). */
export function useModelActions() {
  const queryClient = useQueryClient();
  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: ['core', 'value-lists'] });
    await queryClient.invalidateQueries({ queryKey: modelKeys.attributes });
    await queryClient.invalidateQueries({ queryKey: familyKeys.all });
  };
  const saveList = useMutation({
    mutationFn: async (body: Schemas['SaveValueList']) =>
      unwrap(
        body.id === null || body.id === undefined
          ? await api.POST('/api/core/value-lists', { body })
          : await api.PUT('/api/core/value-lists/{id}', { params: { path: { id: body.id } }, body }),
      ),
    onSuccess: refresh,
  });
  const saveGroup = useMutation({
    mutationFn: async (body: Schemas['SaveValueListGroup']) =>
      unwrap(
        body.id === null || body.id === undefined
          ? await api.POST('/api/core/value-lists/{id}/groups', { params: { path: { id: body.valueListId } }, body })
          : await api.PUT('/api/core/value-lists/{id}/groups/{groupId}', { params: { path: { id: body.valueListId, groupId: body.id } }, body }),
      ),
    onSuccess: refresh,
  });
  const saveValue = useMutation({
    mutationFn: async (body: Schemas['SaveValueListValue']) =>
      unwrap(
        body.id === null || body.id === undefined
          ? await api.POST('/api/core/value-lists/{id}/values', { params: { path: { id: body.valueListId } }, body })
          : await api.PUT('/api/core/value-lists/{id}/values/{valueId}', { params: { path: { id: body.valueListId, valueId: body.id } }, body }),
      ),
    onSuccess: refresh,
  });
  const saveAttribute = useMutation({
    mutationFn: async (body: Schemas['SaveItemAttributeDefinition']) =>
      unwrap(
        body.id === null || body.id === undefined
          ? await api.POST('/api/core/item-attributes', { body })
          : await api.PUT('/api/core/item-attributes/{id}', { params: { path: { id: body.id } }, body }),
      ),
    onSuccess: refresh,
  });
  const savePalette = useMutation({
    mutationFn: async (v: { readonly groupId: number; readonly valueIds: readonly number[] }) =>
      unwrap(
        await api.PUT('/api/core/item-groups/{id}/palette', {
          params: { path: { id: v.groupId } },
          body: { itemGroupId: v.groupId, valueIds: [...v.valueIds] },
        }),
      ),
    onSuccess: async (_, v) => {
      await queryClient.invalidateQueries({ queryKey: modelKeys.palette(v.groupId) });
    },
  });
  return { saveList, saveGroup, saveValue, saveAttribute, savePalette };
}

/** Modelul articolului si variantele lui: dupa o salvare se reincarca fisa, modelul si variantele. */
export function useItemModelActions(itemId: number) {
  const queryClient = useQueryClient();
  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: modelKeys.model(itemId) });
    await queryClient.invalidateQueries({ queryKey: modelKeys.variants(itemId) });
    await queryClient.invalidateQueries({ queryKey: itemKeys.detail(itemId) });
  };
  const saveModel = useMutation({
    mutationFn: async (body: Schemas['SaveItemModel']) => unwrap(await api.PUT('/api/core/items/{id}/model', { params: { path: { id: itemId } }, body })),
    onSuccess: refresh,
  });
  const generate = useMutation({
    mutationFn: async () => unwrap(await api.POST('/api/core/items/{id}/variants/generate', { params: { path: { id: itemId } } })),
    onSuccess: refresh,
  });
  const saveVariant = useMutation({
    mutationFn: async (body: Schemas['SaveItemVariant']) =>
      unwrap(await api.PUT('/api/core/items/{id}/variants/{variantId}', { params: { path: { id: itemId, variantId: body.id } }, body })),
    onSuccess: refresh,
  });
  return { saveModel, generate, saveVariant };
}

/** Numarul combinatiilor pe care le-ar crea valorile permise (produsul numarului de valori pe slot) fara cele existente. */
export function combinationCount(slots: readonly { readonly slot: number }[], allowed: readonly SlotValue[], existing: number): number {
  const perSlot = slots.map((s) => allowed.filter((a) => a.slot === s.slot).length);
  const total = perSlot.length === 0 || perSlot.some((n) => n === 0) ? 0 : perSlot.reduce((a, b) => a * b, 1);
  return Math.max(0, total - existing);
}
