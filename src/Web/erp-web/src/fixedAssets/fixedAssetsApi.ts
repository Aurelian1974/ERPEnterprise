import { decimalOf } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › configurarea (02.15 M1 3.4–3.11; machetele m1-02…m1-06).

export type FixedAssetSettings = components['schemas']['FixedAssetSettingsDto'];
export type AssetThreshold = components['schemas']['AssetThresholdDto'];
export type DepreciationProfile = components['schemas']['DepreciationProfileDto'];
export type DepreciationPreview = components['schemas']['DepreciationPreviewDto'];
export type AssetGroupListItem = components['schemas']['AssetGroupListItemDto'];
export type AssetGroupEdit = components['schemas']['AssetGroupEditDto'];
export type AssetGroupBook = components['schemas']['AssetGroupBookDto'];
export type ClassificationNode = components['schemas']['ClassificationNodeDto'];
export type FixedAssetNomenclatures = components['schemas']['FixedAssetNomenclaturesDto'];
export type NomenclatureItem = components['schemas']['NomenclatureItemDto'];

export const fixedAssetKeys = {
  settings: ['fixed-assets', 'settings'] as const,
  thresholds: ['fixed-assets', 'thresholds'] as const,
  profiles: ['fixed-assets', 'profiles'] as const,
  preview: (id: number, value: string, months: number) => ['fixed-assets', 'preview', id, value, months] as const,
  groups: ['fixed-assets', 'groups'] as const,
  group: (id: number) => ['fixed-assets', 'group', id] as const,
  classifications: ['fixed-assets', 'classifications'] as const,
  nomenclatures: ['fixed-assets', 'nomenclatures'] as const,
};

export function useFixedAssetSettings() {
  return useQuery({ queryKey: fixedAssetKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/settings', { signal })) });
}

export function useAssetThresholds() {
  return useQuery({ queryKey: fixedAssetKeys.thresholds, queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/thresholds', { signal })) });
}

export function useDepreciationProfiles() {
  return useQuery({
    queryKey: fixedAssetKeys.profiles,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/depreciation-profiles', { signal })),
  });
}

/** Previzualizarea planului (m1-04): calculata pe server, cu rotunjirea firmei (P7); valoarea ramane text pana la trimitere. */
export function useDepreciationPreview(id: number | undefined, value: string, lifeMonths: number) {
  const amount = parseAmount(value);
  return useQuery({
    queryKey: fixedAssetKeys.preview(id ?? 0, value, lifeMonths),
    enabled: id !== undefined && amount !== undefined && amount > 0 && lifeMonths > 0,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/depreciation-profiles/{id}/preview', {
          params: { path: { id: id ?? 0 }, query: { value: amount ?? 0, lifeMonths } },
          signal,
        }),
      ),
  });
}

export function useAssetGroups() {
  return useQuery({ queryKey: fixedAssetKeys.groups, queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/groups', { signal })) });
}

export function useAssetGroup(id: number | undefined) {
  return useQuery({
    queryKey: fixedAssetKeys.group(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/groups/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useClassifications() {
  return useQuery({
    queryKey: fixedAssetKeys.classifications,
    staleTime: Infinity,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/classifications', { signal })),
  });
}

export function useFixedAssetNomenclatures() {
  return useQuery({
    queryKey: fixedAssetKeys.nomenclatures,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/nomenclatures', { signal })),
  });
}

export const fixedAssetApi = {
  async saveSettings(body: FixedAssetSettings) {
    return unwrap(await api.PUT('/api/fixed-assets/settings', { body }));
  },
  async addThreshold(body: { validFrom: string; amount: number; legalReference: string }) {
    return unwrap(await api.POST('/api/fixed-assets/thresholds', { body: { ...body, amount: decimalOf(body.amount) } }));
  },
  async saveProfile(body: DepreciationProfile) {
    return body.id == null
      ? unwrap(await api.POST('/api/fixed-assets/depreciation-profiles', { body }))
      : unwrap(await api.PUT('/api/fixed-assets/depreciation-profiles/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveGroup(body: AssetGroupEdit) {
    return body.id == null
      ? unwrap(await api.POST('/api/fixed-assets/groups', { body }))
      : unwrap(await api.PUT('/api/fixed-assets/groups/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveNomenclature(body: NomenclatureItem) {
    return body.id == null
      ? unwrap(await api.POST('/api/fixed-assets/nomenclatures', { body }))
      : unwrap(await api.PUT('/api/fixed-assets/nomenclatures/{id}', { params: { path: { id: body.id } }, body }));
  },
};

/** Suma scrisa in format romanesc („98.400,00” sau „98400”) ca numar pentru server; undefined daca nu e numar. */
export function parseAmount(text: string): number | undefined {
  const clean = text.trim().replace(/\s/g, '');
  if (clean === '') {
    return undefined;
  }
  const normalized = clean.includes(',') ? clean.replace(/\./g, '').replace(',', '.') : clean;
  return /^-?\d+(\.\d+)?$/.test(normalized) ? Number(normalized) : undefined;
}

const amountFormat = new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Suma calculata de server, afisata in format romanesc (fara calcule pe client). */
export const amountText = (value: number | string | null | undefined) => (value == null ? '—' : amountFormat.format(Number(value)));

/** Durata clasei in ani („2–4 ani”), din intervalul catalogului. */
export function lifeRange(minYears: number | string | null | undefined, maxYears: number | string | null | undefined): string | undefined {
  if (minYears == null || maxYears == null) {
    return undefined;
  }
  const years = (y: number | string) => Number(y).toLocaleString('ro-RO', { maximumFractionDigits: 2 });
  return Number(minYears) === Number(maxYears) ? `${years(minYears)} ani` : `${years(minYears)}–${years(maxYears)} ani`;
}

/** Metodele permise pe regimul fiscal dupa categoria clasei (M1 3.6), pentru afisare. */
export function allowedTaxMethods(category: number): readonly number[] {
  switch (category) {
    case 1:
      return [1];
    case 2:
      return [1, 2, 3];
    case 3:
      return [1, 2];
    default:
      return [5];
  }
}

/** Nodurile catalogului care se potrivesc cautarii (cod sau denumire, fara diacritice), cu toti parintii lor, ca arborele sa ramana legat. */
export function filterCatalog(nodes: readonly ClassificationNode[], search: string): readonly ClassificationNode[] {
  const term = fold(search.trim());
  if (term === '') {
    return nodes;
  }
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const keep = new Set<number>();
  for (const node of nodes) {
    if (node.code.startsWith(term) || fold(node.name).includes(term)) {
      for (
        let current: ClassificationNode | undefined = node;
        current !== undefined && !keep.has(current.id);
        current = current.parentId == null ? undefined : byId.get(current.parentId)
      ) {
        keep.add(current.id);
      }
    }
  }
  return nodes.filter((n) => keep.has(n.id));
}

export const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
