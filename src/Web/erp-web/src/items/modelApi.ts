import { keepPreviousData, useQuery } from '@tanstack/react-query';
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

/** Ce se reciteste dupa salvarea unei liste de valori, a unei grupe, a unei valori sau a unui atribut. */
export const valueListKeys = [modelKeys.lists, modelKeys.attributes, familyKeys.all] as const;

/** Scrierile listelor de valori, grupelor, valorilor, atributelor si ale paletei unei grupe de articole; recitirea o face ecranul (`useServerAction`). */
export const valueListApi = {
  async saveList(body: Schemas['SaveValueList']) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/core/value-lists', { body })
        : await api.PUT('/api/core/value-lists/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  async saveGroup(body: Schemas['SaveValueListGroup']) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/core/value-lists/{id}/groups', { params: { path: { id: body.valueListId } }, body })
        : await api.PUT('/api/core/value-lists/{id}/groups/{groupId}', { params: { path: { id: body.valueListId, groupId: body.id } }, body }),
    );
  },
  async saveValue(body: Schemas['SaveValueListValue']) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/core/value-lists/{id}/values', { params: { path: { id: body.valueListId } }, body })
        : await api.PUT('/api/core/value-lists/{id}/values/{valueId}', { params: { path: { id: body.valueListId, valueId: body.id } }, body }),
    );
  },
  async saveAttribute(body: Schemas['SaveItemAttributeDefinition']) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/core/item-attributes', { body })
        : await api.PUT('/api/core/item-attributes/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  async savePalette(groupId: number, valueIds: readonly number[]) {
    return unwrap(
      await api.PUT('/api/core/item-groups/{id}/palette', { params: { path: { id: groupId } }, body: { itemGroupId: groupId, valueIds: [...valueIds] } }),
    );
  },
};

/** Raza garzii pentru modelul articolului: schimbarea familiei intreaba numai de el. */
export const MODEL_FORM = 'card:model';

/** Ce se reciteste dupa o scriere a modelului sau a variantelor: modelul, variantele si fisa articolului. */
export const itemModelKeys = (itemId: number) => [modelKeys.model(itemId), modelKeys.variants(itemId), itemKeys.detail(itemId)] as const;

/** Modelul articolului si variantele lui. Serverul nu primeste o versiune pentru model; varianta are versiunea ei. */
export const itemModelApi = {
  async saveModel(body: Schemas['SaveItemModel']) {
    return unwrap(await api.PUT('/api/core/items/{id}/model', { params: { path: { id: body.itemId } }, body }));
  },
  async generate(itemId: number) {
    return unwrap(await api.POST('/api/core/items/{id}/variants/generate', { params: { path: { id: itemId } } }));
  },
  async saveVariant(body: Schemas['SaveItemVariant']) {
    return unwrap(await api.PUT('/api/core/items/{id}/variants/{variantId}', { params: { path: { id: body.itemId, variantId: body.id } }, body }));
  },
};

/** Numarul combinatiilor pe care le-ar crea valorile permise (produsul numarului de valori pe slot) fara cele existente. */
export function combinationCount(slots: readonly { readonly slot: number }[], allowed: readonly SlotValue[], existing: number): number {
  const perSlot = slots.map((s) => allowed.filter((a) => a.slot === s.slot).length);
  const total = perSlot.length === 0 || perSlot.some((n) => n === 0) ? 0 : perSlot.reduce((a, b) => a * b, 1);
  return Math.max(0, total - existing);
}
