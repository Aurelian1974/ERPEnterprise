import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseDecimal } from './purchasingApi';

export type SupplierTerms = components['schemas']['SupplierTermsDetail'];
export type SupplierItem = components['schemas']['SupplierItemRow'];
export type SaveSupplierItem = components['schemas']['SaveSupplierItem'];
export type MatchRule = components['schemas']['MatchRuleDto'];
export type SaveMatchRule = components['schemas']['SaveMatchRule'];
export type UomMap = components['schemas']['UomMapDto'];
export type SaveUomMap = components['schemas']['SaveUomMap'];

/** Sursa unui rand de catalog (A1 3.5): 1 manual · 2 import Excel · 3 invatat la potrivire. */
export const ItemSource = { manual: 1, import: 2, learned: 3 } as const;

export const catalogKeys = {
  suppliers: ['purchasing', 'supplier-terms'] as const,
  items: (partnerId: number) => ['purchasing', 'supplier-items', partnerId] as const,
  rules: (partnerId: number) => ['purchasing', 'supplier-match-rules', partnerId] as const,
  uoms: (partnerId: number) => ['purchasing', 'supplier-uom-maps', partnerId] as const,
};

export function useSupplierTermsList() {
  return useQuery({
    queryKey: catalogKeys.suppliers,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/supplier-terms', { signal })),
  });
}

export function useSupplierItems(partnerId: number | undefined, includeInactive: boolean) {
  return useQuery({
    queryKey: [...catalogKeys.items(partnerId ?? 0), includeInactive] as const,
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/supplier-items', {
      params: { query: { PartnerId: partnerId ?? 0, IncludeInactive: includeInactive } }, signal,
    })),
  });
}

export function useMatchRules(partnerId: number | undefined) {
  return useQuery({
    queryKey: catalogKeys.rules(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/supplier-match-rules', { params: { query: { PartnerId: partnerId ?? 0 } }, signal })),
  });
}

export function useUomMaps(partnerId: number | undefined) {
  return useQuery({
    queryKey: catalogKeys.uoms(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/supplier-uom-maps', { params: { query: { PartnerId: partnerId ?? 0 } }, signal })),
  });
}

export const catalogApi = {
  async saveItem(body: SaveSupplierItem) {
    return body.id === null
      ? unwrap(await api.POST('/api/purchasing/supplier-items', { body }))
      : unwrap(await api.PUT('/api/purchasing/supplier-items/{id}', { params: { path: { id: body.id } }, body }));
  },
  async setItemActive(id: number, isActive: boolean) {
    return unwrap(await api.POST('/api/purchasing/supplier-items/{id}/active', { params: { path: { id } }, body: { isActive } }));
  },
  async saveRule(body: SaveMatchRule) {
    return body.id === null
      ? unwrap(await api.POST('/api/purchasing/supplier-match-rules', { body }))
      : unwrap(await api.PUT('/api/purchasing/supplier-match-rules/{id}', { params: { path: { id: body.id } }, body }));
  },
  async deleteRule(id: number) {
    return unwrap(await api.DELETE('/api/purchasing/supplier-match-rules/{id}', { params: { path: { id } } }));
  },
  async saveUom(body: SaveUomMap) {
    return body.id === null
      ? unwrap(await api.POST('/api/purchasing/supplier-uom-maps', { body }))
      : unwrap(await api.PUT('/api/purchasing/supplier-uom-maps/{id}', { params: { path: { id: body.id } }, body }));
  },
  async deleteUom(id: number) {
    return unwrap(await api.DELETE('/api/purchasing/supplier-uom-maps/{id}', { params: { path: { id } } }));
  },
  async template() {
    return unwrap(await api.GET('/api/purchasing/supplier-items/import-template'));
  },
  async importFile(body: components['schemas']['ImportSupplierCatalog']) {
    return unwrap(await api.POST('/api/purchasing/supplier-items/import', { body }));
  },
};

/** Formularul unui rand de catalog; numerele ca text pana la trimitere. */
export interface ItemDraft {
  readonly id: number | null;
  readonly itemVariantId: number | null;
  /** Articolul variantei alese; din el vine setul de UM permis (53005). Gol la modificare: atunci se propun toate unitatile. */
  readonly itemId: number | null;
  readonly variantLabel: string;
  readonly supplierCode: string;
  readonly supplierName: string;
  readonly gtin: string;
  readonly purchaseUomId: number | null;
  readonly minOrderQty: string;
  readonly orderMultiple: string;
  readonly leadTimeDays: string;
  readonly isPreferred: boolean;
  readonly allCompanies: boolean;
  readonly countryOfOriginCode: string;
  readonly source: number;
  readonly isActive: boolean;
  readonly rowVersion: string | null;
}

export const emptyItem = (): ItemDraft => ({
  id: null, itemVariantId: null, itemId: null, variantLabel: '', supplierCode: '', supplierName: '', gtin: '', purchaseUomId: null, minOrderQty: '', orderMultiple: '',
  leadTimeDays: '', isPreferred: false, allCompanies: false, countryOfOriginCode: '', source: ItemSource.manual, isActive: true, rowVersion: null,
});

const text = (value: number | null) => (value === null ? '' : String(value).replace('.', ','));

export function draftOfItem(i: SupplierItem): ItemDraft {
  return {
    id: i.id, itemVariantId: i.itemVariantId, itemId: null, variantLabel: `${i.variantCode} · ${i.variantName}`, supplierCode: i.supplierCode ?? '', supplierName: i.supplierName ?? '',
    gtin: i.gtin ?? '', purchaseUomId: i.purchaseUomId, minOrderQty: text(i.minOrderQty), orderMultiple: text(i.orderMultiple), leadTimeDays: i.leadTimeDays === null ? '' : String(i.leadTimeDays),
    isPreferred: i.isPreferred, allCompanies: i.companyId === null, countryOfOriginCode: i.countryOfOriginCode ?? '', source: i.source, isActive: i.isActive, rowVersion: i.rowVersion,
  };
}

export type ItemErrors = Partial<Record<'variant' | 'uom' | 'identity' | 'minOrderQty' | 'orderMultiple' | 'leadTimeDays' | 'country' | 'gtin', true>>;

/** Validarea de pe client: varianta si UM obligatorii, cel putin un cod sau o denumire la furnizor, numerele corecte (serverul mai verifica 53001 etc.). */
export function validateItem(d: ItemDraft): ItemErrors {
  const e: ItemErrors = {};
  if (d.itemVariantId === null) e.variant = true;
  if (d.purchaseUomId === null) e.uom = true;
  if (d.supplierCode.trim() === '' && d.supplierName.trim() === '' && d.gtin.trim() === '') e.identity = true;
  if (d.minOrderQty.trim() !== '' && !(parseDecimal(d.minOrderQty) > 0)) e.minOrderQty = true;
  if (d.orderMultiple.trim() !== '' && !(parseDecimal(d.orderMultiple) > 0)) e.orderMultiple = true;
  if (d.leadTimeDays.trim() !== '' && !/^\d{1,4}$/.test(d.leadTimeDays.trim())) e.leadTimeDays = true;
  if (d.countryOfOriginCode.trim() !== '' && !/^[A-Za-z]{2}$/.test(d.countryOfOriginCode.trim())) e.country = true;
  if (d.gtin.trim() !== '' && !/^\d{8,14}$/.test(d.gtin.trim())) e.gtin = true;
  return e;
}

export function toSaveItem(d: ItemDraft, partnerId: number): SaveSupplierItem {
  const opt = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    id: d.id, partnerId, itemVariantId: d.itemVariantId ?? 0, allCompanies: d.allCompanies, supplierCode: opt(d.supplierCode), supplierName: opt(d.supplierName), gtin: opt(d.gtin),
    purchaseUomId: d.purchaseUomId ?? 0, minOrderQty: d.minOrderQty.trim() === '' ? null : parseDecimal(d.minOrderQty),
    orderMultiple: d.orderMultiple.trim() === '' ? null : parseDecimal(d.orderMultiple), leadTimeDays: d.leadTimeDays.trim() === '' ? null : Number(d.leadTimeDays),
    isPreferred: d.isPreferred, countryOfOriginCode: d.countryOfOriginCode.trim() === '' ? null : d.countryOfOriginCode.trim().toUpperCase(), source: d.source, isActive: d.isActive,
    rowVersion: d.rowVersion,
  };
}

/** Rezumatul catalogului unui furnizor, pentru cardul din fisa lui: randuri active, invatate, variante preferate. */
export function catalogStats(items: readonly SupplierItem[]) {
  const active = items.filter((i) => i.isActive);
  return {
    active: active.length,
    learned: active.filter((i) => i.source === ItemSource.learned).length,
    preferred: active.filter((i) => i.isPreferred).length,
  };
}

/** UM-urile de ales pentru un rand: cele din setul articolului (cu cea implicita de achizitie prima), altfel toate cele active. */
export function allowedUnits<T extends { id: number }>(units: readonly T[], setUomIds: readonly number[] | undefined, keep: number | null): T[] {
  if (setUomIds === undefined) return [...units];
  return units.filter((u) => setUomIds.includes(u.id) || u.id === keep);
}
