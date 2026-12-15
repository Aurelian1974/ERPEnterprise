import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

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
  quote: (args: QuoteArgs) => ['sales', 'pricing', 'quote', args] as const,
};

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

/** Marja procentuala a unui pret fata de cost (null fara cost sau fara pret). */
export function marginPct(price: number | null | undefined, cost: number | null | undefined): number | null {
  if (price == null || cost == null || price <= 0) return null;
  return Math.round(((price - cost) / price) * 1000) / 10;
}

/** Variatia procentuala dintre pretul vechi si cel nou, cu o zecimala (null fara pret vechi). */
export function changePct(oldPrice: number | null | undefined, newPrice: number): number | null {
  if (oldPrice == null || oldPrice === 0) return null;
  return Math.round(((newPrice - oldPrice) / oldPrice) * 1000) / 10;
}

/** Descrierea unei reguli de rotunjire pentru un nivel din lant: pasul, terminatia si sensul. */
export function roundingText(level: Pick<PriceChainLevel, 'roundingStep' | 'roundingEnding' | 'roundingDirection'>): string | null {
  if (level.roundingStep == null) return null;
  const step = String(level.roundingStep).replace('.', ',');
  const ending = level.roundingEnding == null ? '' : ` / ,${String(level.roundingEnding).split('.')[1] ?? '00'}`;
  const arrow = level.roundingDirection === Direction.up ? '↑' : level.roundingDirection === Direction.down ? '↓' : '≈';
  return `${step}${ending} ${arrow}`;
}
