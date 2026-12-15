import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Vanzari V2.2 (02.03): regulile de discount, bonusul in marfa, setarile de pret, preturile comenzii cu exceptiile lor, acordurile de rabat si deconturile.

type S = components['schemas'];
export type DiscountRuleRow = S['DiscountRuleListItem'];
export type DiscountRule = S['DiscountRuleDto'];
export type SaveDiscountRule = S['SaveDiscountRule'];
export type DiscountTarget = S['DiscountTargetDto'];
export type DiscountTier = S['DiscountTier'];
export type PriceSettings = S['PriceSettingsDto'];
export type SavePriceSettings = S['SavePriceSettings'];
export type OrderPricing = S['OrderPricingDto'];
export type OrderDiscount = S['DocumentDiscountDto'];
export type PriceException = S['DocumentPriceExceptionDto'];
export type RebateAgreementRow = S['RebateAgreementListItem'];
export type RebateAgreement = S['RebateAgreementDto'];
export type SaveRebateAgreement = S['SaveRebateAgreement'];
export type RebateSettlement = S['RebateSettlementDto'];

/** Valorile enumerarilor din Erp.Sales.Contracts (aceleasi numere ca pe server). */
export const DiscountKind = { automatic: 1, optional: 2 } as const;
export const DiscountLevel = { line: 1, document: 2 } as const;
export const DiscountCalc = { percent: 1, amountPerUnit: 2, amountPerDocument: 3, freeGoods: 4 } as const;
export const RuleStatus = { draft: 1, active: 2, suspended: 3, expired: 4 } as const;
export const ExceptionKind = { manualCap: 1, totalCap: 2, belowMargin: 3, belowCost: 4, missingPrice: 5 } as const;
export const AgreementStatus = { draft: 1, active: 2, closed: 3 } as const;
export const SettlementStatus = { calculated: 1, approved: 2, credited: 3 } as const;
export const RebateBasis = { netAmount: 1, quantity: 2 } as const;
/** Nivelul unei exceptii care nu se aproba (blocare). */
export const BLOCKED_LEVEL = 255;
/** Felurile de documente ale unei reguli, pe biti: oferta, comanda, proforma, factura fara sursa, factura cu livrare. */
export const DOCUMENT_BITS = [1, 2, 4, 8, 16] as const;
/** Tipurile de conditii: 1–8 pe client, 9 varianta, 10 model, 13 grupa de articole. */
export const CLIENT_TARGETS = [1, 2, 3, 4, 5, 7] as const;
export const ITEM_TARGETS = [9, 10, 13] as const;
export const REASON_PRICE_EXCEPTION = 6;

export const discountKeys = {
  all: ['sales', 'discounts'] as const,
  rules: (search: string) => ['sales', 'discounts', 'rules', search] as const,
  rule: (id: number) => ['sales', 'discounts', 'rule', id] as const,
  settings: ['sales', 'discounts', 'settings'] as const,
  orderPricing: (id: number) => ['sales', 'docs', 'order-pricing', id] as const,
  quotePricing: (id: number) => ['sales', 'docs', 'quote-pricing', id] as const,
  draftPricing: (kind: DraftPricingKind, id: number) => ['sales', 'docs', `${kind}-pricing`, id] as const,
  agreements: (status: number | undefined) => ['sales', 'discounts', 'agreements', status ?? 0] as const,
  agreement: (id: number) => ['sales', 'discounts', 'agreement', id] as const,
  settlements: (agreementId: number | undefined) => ['sales', 'discounts', 'settlements', agreementId ?? 0] as const,
  settlement: (id: number) => ['sales', 'discounts', 'settlement', id] as const,
};

export function useDiscountRules(search: string) {
  return useQuery({
    queryKey: discountKeys.rules(search),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/discount-rules', { params: { query: search === '' ? {} : { search } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useDiscountRule(id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.rule(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/discount-rules/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Rolurile care pot primi dreptul de a adauga o regula optionala. */
export function useDiscountRoles(enabled = true) {
  return useQuery({
    queryKey: [...discountKeys.all, 'roles'] as const,
    enabled,
    staleTime: 5 * 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/discount-roles', { signal })),
  });
}

export function usePriceSettings(enabled = true) {
  return useQuery({ queryKey: discountKeys.settings, enabled, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/price-settings', { signal })) });
}

export function useOrderPricing(id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.orderPricing(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/orders/{id}/pricing', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Proforma scrisă de mână și factura fără sursă (V2 3.9): excepțiile de preț se aprobă înainte de emitere / validare. */
export type DraftPricingKind = 'proforma' | 'invoice';

export function useDraftPricing(kind: DraftPricingKind, id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.draftPricing(kind, id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) =>
      kind === 'proforma'
        ? unwrap(await api.GET('/api/sales/proformas/{id}/pricing', { params: { path: { id: id ?? 0 } }, signal }))
        : unwrap(await api.GET('/api/sales/invoices/{id}/pricing', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Prețurile ofertei (V2 3.9): aceleași discounturi și excepții ca pe comandă. */
export function useQuotePricing(id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.quotePricing(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/quotes/{id}/pricing', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useRebateAgreements(status: number | undefined) {
  return useQuery({
    queryKey: discountKeys.agreements(status),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/rebate-agreements', { params: { query: status === undefined ? {} : { status } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useRebateAgreement(id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.agreement(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/rebate-agreements/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useRebateSettlements(agreementId: number | undefined, enabled = true) {
  return useQuery({
    queryKey: discountKeys.settlements(agreementId),
    enabled,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/rebate-settlements', { params: { query: agreementId === undefined ? {} : { agreementId } }, signal })),
  });
}

export function useRebateSettlement(id: number | undefined) {
  return useQuery({
    queryKey: discountKeys.settlement(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/rebate-settlements/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export const discountsApi = {
  async saveRule(body: SaveDiscountRule) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/discount-rules', { body }))
      : unwrap(await api.PUT('/api/sales/discount-rules/{id}', { params: { path: { id: body.id } }, body }));
  },
  async setRuleStatus(id: number, status: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/discount-rules/{id}/status', { params: { path: { id } }, body: { id, status, rowVersion } }));
  },
  async saveSettings(body: SavePriceSettings) {
    return unwrap(await api.PUT('/api/sales/price-settings', { body }));
  },
  async justify(this: void, id: number, reasonId: number | null, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/price-justify', { params: { path: { id } }, body: { id, reasonId, note, rowVersion } }));
  },
  async justifyDraft(kind: DraftPricingKind, id: number, reasonId: number | null, note: string | null, rowVersion: string) {
    const body = { id, reasonId, note, rowVersion };
    return kind === 'proforma'
      ? unwrap(await api.POST('/api/sales/proformas/{id}/price-justify', { params: { path: { id } }, body }))
      : unwrap(await api.POST('/api/sales/invoices/{id}/price-justify', { params: { path: { id } }, body }));
  },
  async requestPriceApproval(kind: DraftPricingKind, id: number) {
    return kind === 'proforma'
      ? unwrap(await api.POST('/api/sales/proformas/{id}/price-approval', { params: { path: { id } } }))
      : unwrap(await api.POST('/api/sales/invoices/{id}/price-approval', { params: { path: { id } } }));
  },
  async justifyQuote(this: void, id: number, reasonId: number | null, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/price-justify', { params: { path: { id } }, body: { id, reasonId, note, rowVersion } }));
  },
  async saveAgreement(body: SaveRebateAgreement) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/rebate-agreements', { body }))
      : unwrap(await api.PUT('/api/sales/rebate-agreements/{id}', { params: { path: { id: body.id } }, body }));
  },
  async setAgreementStatus(id: number, status: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/rebate-agreements/{id}/status', { params: { path: { id } }, body: { id, status, rowVersion } }));
  },
  async calculateSettlement(agreementId: number, periodFrom: string, periodTo: string) {
    return unwrap(await api.POST('/api/sales/rebate-settlements', { body: { agreementId, periodFrom, periodTo } }));
  },
  async approveSettlement(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/rebate-settlements/{id}/approve', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async rebateCredit(settlementId: number, reasonId: number, reasonNote: string | null, rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/rebate-settlements/{id}/credit-note', {
        params: { path: { id: settlementId } },
        body: { settlementId, reasonId, reasonNote, rowVersion, docDate: null },
      }),
    );
  },
};

const round2 = (value: number) => Math.round((value + Number.EPSILON) * 100) / 100;

/** Bonusul in marfa al unei cantitati (V2 3.6.1): doar multiplii intregi ai cantitatii de cumparat, cu plafonul pe document. */
export function freeGoodsQty(
  qty: number,
  buyQty: number,
  freeQty: number,
  maxFreeQty: number | null | undefined,
): { times: number; free: number; capped: boolean } {
  if (buyQty <= 0 || freeQty <= 0 || qty <= 0) return { times: 0, free: 0, capped: false };
  const times = Math.floor(qty / buyQty);
  const raw = times * freeQty;
  const capped = maxFreeQty != null && raw > maxFreeQty;
  return { times, free: capped ? maxFreeQty : raw, capped };
}

/** Discountul efectiv al bonusului: valoarea de lista a marfii gratuite raportata la toata marfa livrata (macheta v2-04). */
export function freeGoodsEffectivePct(qty: number, free: number): number {
  return qty + free <= 0 ? 0 : Math.round((free / (qty + free)) * 1000) / 10;
}

/** Pragul atins de un rulaj si rabatul lui (V2 3.11): retroactiv pe tot rulajul, altfel in trepte, doar peste fiecare prag. */
export function rebateFor(
  turnover: number,
  tiers: readonly { threshold: number | string; value: number | string }[],
  retroactive: boolean,
): { pct: number; amount: number; next: number | null } {
  const sorted = [...tiers].sort((a, b) => Number(a.threshold) - Number(b.threshold));
  const reached = sorted.filter((x) => Number(x.threshold) <= turnover);
  const nextTier = sorted.find((x) => Number(x.threshold) > turnover);
  const next = nextTier === undefined ? null : Number(nextTier.threshold);
  const last = reached[reached.length - 1];
  if (last === undefined) return { pct: 0, amount: 0, next };
  if (retroactive) return { pct: Number(last.value), amount: round2((turnover * Number(last.value)) / 100), next };
  let total = 0;
  reached.forEach((tier, i) => {
    const upper = reached[i + 1]?.threshold ?? turnover;
    total += ((Number(upper) - Number(tier.threshold)) * Number(tier.value)) / 100;
  });
  return { pct: Number(last.value), amount: round2(total), next };
}

/** Perioada calendaristica (luna, trimestru, an) dinaintea zilei date, in ISO: perioada incheiata cea mai recenta a unui acord. */
export function previousPeriod(todayIso: string, periodKind: number): { from: string; to: string } {
  const [year = 0, month = 1] = todayIso.split('-').map(Number);
  const months = periodKind === 1 ? 1 : periodKind === 2 ? 3 : 12;
  const startMonth = Math.floor((month - 1) / months) * months;
  const iso = (d: Date) => `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}-${String(d.getUTCDate()).padStart(2, '0')}`;
  return { from: iso(new Date(Date.UTC(year, startMonth - months, 1))), to: iso(new Date(Date.UTC(year, startMonth, 0))) };
}

/** Felurile de documente bifate ale unei reguli, din masca de biti. */
export const documentBits = (mask: number) => DOCUMENT_BITS.filter((bit) => (mask & bit) !== 0);

/** O exceptie de pret e blocata (nu se aproba) sau cere un nivel de aprobare. */
export const isBlocked = (exception: Pick<PriceException, 'requiredLevel'>) => exception.requiredLevel === BLOCKED_LEVEL;
