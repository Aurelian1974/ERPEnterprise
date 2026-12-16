import { usePreview } from '../components/usePreview';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseNumber } from './salesApi';

// Vanzari V2.1 (02.03): listele de preturi, liniile cu istoric, modificarile de pret, regulile de rotunjire si pretul pas cu pas.

type S = components['schemas'];
export type PriceList = S['PriceListDto'];
export type SavePriceList = S['SavePriceList'];
export type PriceListLine = S['SalesPriceListLineDto'];
export type SavePriceListLine = S['SavePriceListLine'];
export type RoundingRule = S['PriceRoundingRuleDto'];
export type PriceChange = S['PriceChangeDto'];
export type PriceChangeLine = S['PriceChangeLineDto'];
export type PriceChangeDetail = S['PriceChangeDetail'];
export type PriceChangeLineInput = S['PriceChangeLineInput'];
export type SavePriceChange = S['SavePriceChange'];
export type PreviewPriceChange = S['PreviewPriceChange'];
export type PriceQuote = S['PriceQuote'];
export type PriceChainLevel = S['PriceChainLevel'];

/** Valorile enumerarilor din Erp.Sales.Contracts si Erp.Sales.Application.Pricing (aceleasi numere ca pe server). */
export const ListKind = { sales: 1, retail: 2 } as const;
export const Direction = { nearest: 1, up: 2, down: 3 } as const;
export const TargetKind = { variant: 1, valueGroup: 2, item: 3 } as const;
export const LineView = { today: 1, currentAndFuture: 2, history: 3 } as const;
export const ChangeMethod = { percent: 1, amount: 2, newPrice: 3, copy: 4 } as const;
export const ChangeStatus = { draft: 1, pending: 2, approved: 3, applied: 4, cancelled: 9 } as const;
export const CHANGE_METHODS = [1, 2, 3, 4] as const;
export const CHANGE_STATUSES = [1, 2, 3, 4, 9] as const;

export const pricingKeys = {
  all: ['sales', 'pricing'] as const,
  lists: ['sales', 'pricing', 'lists'] as const,
  partnerLists: (partnerId: number) => ['sales', 'pricing', 'lists', 'partner', partnerId] as const,
  lines: (listId: number, view: number) => ['sales', 'pricing', 'lines', listId, view] as const,
  variantLines: (variantId: number) => ['sales', 'pricing', 'variant-lines', variantId] as const,
  rules: ['sales', 'pricing', 'rules'] as const,
  changes: (listId: number | undefined, status: number | undefined) => ['sales', 'pricing', 'changes', listId ?? 0, status ?? 0] as const,
  change: (id: number) => ['sales', 'pricing', 'change', id] as const,
  variations: ['sales', 'pricing', 'variations'] as const,
  quote: (args: QuoteArgs) => ['sales', 'pricing', 'quote', args] as const,
};

export interface PriceCorrection {
  readonly key: string;
  readonly oldPrice: string;
  readonly newPrice: string;
}

/** Variatiile procentuale ale preturilor corectate in formular, calculate de server, pe cheia randului. */
export function usePriceVariations(rows: readonly PriceCorrection[]) {
  return usePreview(pricingKeys.variations, rows.length === 0 ? null : rows, async (corrected, signal) => {
    const body = { lines: corrected.map(({ oldPrice, newPrice }) => ({ oldPrice, newPrice })) };
    const result = unwrap(await api.POST('/api/sales/price-changes/variations', { body, signal }));
    return Object.fromEntries(corrected.map((l, i) => [l.key, result[i]?.changePct ?? null]));
  });
}

/**
 * Variatia aratata pe rand: cea venita cu randul cat pretul e neatins; dupa o corectura, ultima estimata pentru rand (sau cea initiala) pana raspunde
 * serverul pentru pretul nou (UI-12). Null pentru un pret invalid, fara pret vechi sau cand estimarea a esuat
 * (estimates null).
 */
export function shownVariation(
  row: { readonly key: string; readonly oldPrice: string | null; readonly newPrice: string; readonly served?: { newPrice: string; changePct: string | null } },
  estimates: Readonly<Record<string, string | null>> | null | undefined,
): string | null {
  const price = parseNumber(row.newPrice);
  if (row.oldPrice === null || Number.isNaN(price) || price < 0) return null;
  const initial = row.served?.changePct ?? null;
  if (row.newPrice === row.served?.newPrice) return initial;
  return estimates === null ? null : (estimates?.[row.key] ?? initial);
}

export interface QuoteArgs {
  readonly partnerId?: number;
  readonly priceListId?: number;
  readonly itemVariantId: number;
  readonly qty: number;
  readonly date: string;
  readonly currencyCode: string;
}

export function usePriceLists(partnerId?: number) {
  return useQuery({
    queryKey: partnerId === undefined ? pricingKeys.lists : pricingKeys.partnerLists(partnerId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/price-lists', { params: { query: partnerId === undefined ? {} : { partnerId } }, signal })),
  });
}

export function usePriceListLines(listId: number | undefined, view: number) {
  return useQuery({
    queryKey: pricingKeys.lines(listId ?? 0, view),
    enabled: listId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/price-list-lines', { params: { query: { priceListId: listId ?? 0, view } }, signal })),
  });
}

/** Istoricul de pret al unei variante in toate listele firmei (liniile ei si cele de pe model), macheta v2-10. */
export function useVariantPriceHistory(variantId: number | undefined) {
  return useQuery({
    queryKey: pricingKeys.variantLines(variantId ?? 0),
    enabled: variantId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/price-list-lines', { params: { query: { itemVariantId: variantId ?? 0, view: LineView.history } }, signal })),
  });
}

export function useRoundingRules() {
  return useQuery({ queryKey: pricingKeys.rules, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/rounding-rules', { signal })) });
}

export function usePriceChanges(listId: number | undefined, status: number | undefined) {
  return useQuery({
    queryKey: pricingKeys.changes(listId, status),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/sales/price-changes', {
          params: { query: { ...(listId === undefined ? {} : { priceListId: listId }), ...(status === undefined ? {} : { status }) } },
          signal,
        }),
      ),
  });
}

export function usePriceChange(id: number | undefined) {
  return useQuery({
    queryKey: pricingKeys.change(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/price-changes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function usePriceQuote(args: QuoteArgs | undefined) {
  return useQuery({
    queryKey: pricingKeys.quote(args ?? { itemVariantId: 0, qty: 0, date: '', currencyCode: '' }),
    enabled: args !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/sales/price-quote', {
          params: {
            query: {
              itemVariantId: args?.itemVariantId ?? 0,
              qty: args?.qty ?? 1,
              date: args?.date ?? '',
              currencyCode: args?.currencyCode ?? 'RON',
              ...(args?.partnerId === undefined ? {} : { partnerId: args.partnerId }),
              ...(args?.priceListId === undefined ? {} : { priceListId: args.priceListId }),
            },
          },
          signal,
        }),
      ),
  });
}

export const pricingApi = {
  async saveList(body: SavePriceList) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/price-lists', { body }))
      : unwrap(await api.PUT('/api/sales/price-lists/{id}', { params: { path: { id: body.id } }, body }));
  },
  async assign(partnerId: number | null, customerGroupId: number | null, priceListId: number | null) {
    return unwrap(await api.POST('/api/sales/price-lists/assign', { body: { partnerId, customerGroupId, priceListId } }));
  },
  async saveLine(body: SavePriceListLine) {
    const priceListId = body.priceListId;
    return body.id == null
      ? unwrap(await api.POST('/api/sales/price-lists/{priceListId}/lines', { params: { path: { priceListId } }, body }))
      : unwrap(await api.PUT('/api/sales/price-lists/{priceListId}/lines/{id}', { params: { path: { priceListId, id: body.id } }, body }));
  },
  async deleteLine(priceListId: number, id: number, rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/price-lists/{priceListId}/lines/{id}/delete', {
        params: { path: { priceListId, id } },
        body: { priceListId, id, rowVersion },
      }),
    );
  },
  async preview(body: PreviewPriceChange) {
    return unwrap(await api.POST('/api/sales/price-changes/preview', { body }));
  },
  async saveChange(body: SavePriceChange) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/price-changes', { body }))
      : unwrap(await api.PUT('/api/sales/price-changes/{id}', { params: { path: { id: body.id } }, body }));
  },
  async changeAction(action: 'submit' | 'return' | 'approve' | 'cancel', id: number, rowVersion: string) {
    const options = { params: { path: { id } }, body: { id, rowVersion } };
    switch (action) {
      case 'submit':
        return unwrap(await api.POST('/api/sales/price-changes/{id}/submit', options));
      case 'return':
        return unwrap(await api.POST('/api/sales/price-changes/{id}/return', options));
      case 'approve':
        return unwrap(await api.POST('/api/sales/price-changes/{id}/approve', options));
      default:
        return unwrap(await api.POST('/api/sales/price-changes/{id}/cancel', options));
    }
  },
};

/** O linie e in vigoare la data data (ISO aaaa-ll-zz). */
export const inEffect = (line: Pick<PriceListLine, 'validFrom' | 'validTo'>, date: string) =>
  line.validFrom <= date && (line.validTo == null || line.validTo >= date);

/** Textul tintei unei linii: varianta (cod · denumire) sau modelul, cu „toate variantele”. */
export const targetText = (line: Pick<PriceListLine, 'variantCode' | 'variantName' | 'itemCode' | 'itemName' | 'itemVariantId'>) =>
  line.itemVariantId == null ? `${line.itemCode} · ${line.itemName}` : `${line.variantCode ?? ''} · ${line.variantName ?? ''}`;

/** Descrierea unei reguli de rotunjire pentru un nivel din lant: pasul, terminatia si sensul. */
export function roundingText(level: Pick<PriceChainLevel, 'roundingStep' | 'roundingEnding' | 'roundingDirection'>): string | null {
  if (level.roundingStep == null) return null;
  const step = level.roundingStep.replace('.', ',');
  const ending = level.roundingEnding == null ? '' : ` / ,${level.roundingEnding.split('.')[1] ?? '00'}`;
  const arrow = level.roundingDirection === Direction.up ? '↑' : level.roundingDirection === Direction.down ? '↓' : '≈';
  return `${step}${ending} ${arrow}`;
}
