import { inputNumber } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { Option } from '../components/Field';
import { t, type TextKey } from '../i18n';

// Vanzari V1 (02.03): configurarea modulului — setarile firmei, nomenclatoarele, conditiile clientilor, catalogul clientilor,
// punctele de livrare, agentii, zonele si portofoliile, expunerea de credit si deblocarile unice.

type S = components['schemas'];
export type SalesSettings = S['SalesSettingsDto'];
export type SaveSalesSettings = S['SaveSalesSettings'];
export type SalesNomenclatureRow = S['SalesNomenclatureRow'];
export type SaveSalesNomenclature = S['SaveSalesNomenclature'];
export type CustomerTermsListItem = S['CustomerTermsListItem'];
export type CustomerTermsDetail = S['CustomerTermsDetail'];
export type SaveCustomerTerms = S['SaveCustomerTerms'];
export type DeliveryPoint = S['DeliveryPointDto'];
export type SaveDeliveryPoint = S['SaveDeliveryPoint'];
export type CreditExposure = S['CreditExposure'];
export type CreditRelease = S['CreditReleaseDto'];
export type GrantCreditRelease = S['GrantCreditRelease'];
export type CustomerItem = S['CustomerItemDto'];
export type SaveCustomerItem = S['SaveCustomerItem'];
export type SalesZone = S['SalesZoneDto'];
export type SaveSalesZone = S['SaveSalesZone'];
export type SalesAgent = S['SalesAgentDto'];
export type SaveSalesAgent = S['SaveSalesAgent'];
export type AgentPortfolioRow = S['AgentPortfolioDto'];
export type SaveAgentPortfolio = S['SaveAgentPortfolio'];
export type PaymentMethod = S['PaymentMethodDto'];
export type SavePaymentMethod = S['SavePaymentMethod'];
export type PaymentMethods = S['PaymentMethodsDto'];

/** Valorile enumerarilor din Erp.Sales.Contracts (aceleasi numere ca pe server). */
export const NomenclatureKind = { customerGroup: 1, salesChannel: 2, shippingMethod: 3, reasonCode: 4 } as const;
export const CreditMode = { none: 0, warn: 1, block: 2 } as const;
export const CheckPoint = { orderConfirm: 1, deliveryOrder: 2, delivery: 4 } as const;
export const ReleaseState = { open: 1, consumed: 2, revoked: 3, expired: 4 } as const;
export const ItemSource = { manual: 1, import: 2, learned: 3 } as const;
/** Motivele de tip deblocare de credit (ReasonKind.CreditRelease). */
export const REASON_CREDIT_RELEASE = 5;

export const INVOICE_GROUPINGS = [1, 2, 3, 4, 5] as const;
export const AGENT_KINDS = [1, 2, 3, 4] as const;
export const REASON_KINDS = [1, 2, 3, 4, 5, 6, 7, 8] as const;
export const SHIPPING_KINDS = [1, 2, 3, 4] as const;
export const PAYMENT_KINDS = [1, 2, 3, 4, 5, 6, 7] as const;

export const salesKeys = {
  settings: ['sales', 'settings'] as const,
  nomenclature: (kind: number) => ['sales', 'nomenclature', kind] as const,
  customers: (onlyBlocked: boolean) => ['sales', 'customers', onlyBlocked] as const,
  customersAll: ['sales', 'customers'] as const,
  formerLimits: ['sales', 'customers', 'former-limits'] as const,
  terms: (partnerId: number) => ['sales', 'terms', partnerId] as const,
  points: (partnerId: number) => ['sales', 'points', partnerId] as const,
  exposure: (partnerId: number) => ['sales', 'exposure', partnerId] as const,
  releases: (partnerId: number | undefined) => ['sales', 'releases', partnerId ?? 0] as const,
  releasesAll: ['sales', 'releases'] as const,
  customerItems: (partnerId: number) => ['sales', 'customer-items', partnerId] as const,
  zones: ['sales', 'zones'] as const,
  agents: ['sales', 'agents'] as const,
  portfolio: (agentId: number) => ['sales', 'portfolio', agentId] as const,
  portfolioAll: ['sales', 'portfolio'] as const,
  paymentMethods: ['core', 'payment-methods'] as const,
};

export function useSalesSettings() {
  return useQuery({ queryKey: salesKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/settings', { signal })) });
}

export function useSalesNomenclature(kind: number) {
  return useQuery({
    queryKey: salesKeys.nomenclature(kind),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/nomenclatures/{kind}', { params: { path: { kind } }, signal })),
  });
}

export function usePaymentMethods() {
  return useQuery({ queryKey: salesKeys.paymentMethods, queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/payment-methods', { signal })) });
}

export function useCustomers(onlyBlocked = false, enabled = true) {
  return useQuery({
    queryKey: salesKeys.customers(onlyBlocked),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/customers', { params: { query: onlyBlocked ? { onlyBlocked } : {} }, signal })),
  });
}

/** Limitele de credit ramase pe fisa partenerului (Nucleu), pentru clientii fara limita in conditii. */
export function useFormerCreditLimits(enabled: boolean) {
  return useQuery({
    queryKey: salesKeys.formerLimits,
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/customers/former-credit-limits', { signal })),
  });
}

export function useCustomerTerms(partnerId: number | undefined) {
  return useQuery({
    queryKey: salesKeys.terms(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/customers/{partnerId}/terms', { params: { path: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

export function useDeliveryPoints(partnerId: number | undefined) {
  return useQuery({
    queryKey: salesKeys.points(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/customers/{partnerId}/delivery-points', { params: { path: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

export function useExposure(partnerId: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: salesKeys.exposure(partnerId ?? 0),
    enabled: enabled && partnerId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/customers/{partnerId}/exposure', { params: { path: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

export function useCreditReleases(partnerId: number | undefined, enabled = true) {
  return useQuery({
    queryKey: salesKeys.releases(partnerId),
    enabled,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/credit-releases', { params: { query: partnerId === undefined ? {} : { partnerId } }, signal })),
  });
}

export function useCustomerItems(partnerId: number | undefined) {
  return useQuery({
    queryKey: salesKeys.customerItems(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/customer-items', { params: { query: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

export function useSalesZones() {
  return useQuery({ queryKey: salesKeys.zones, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/zones', { signal })) });
}

export function useSalesAgents() {
  return useQuery({ queryKey: salesKeys.agents, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/agents', { signal })) });
}

export function useAgentPortfolio(agentId: number | undefined) {
  return useQuery({
    queryKey: salesKeys.portfolio(agentId ?? 0),
    enabled: agentId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/portfolio', { params: { query: { agentId: agentId ?? 0 } }, signal })),
  });
}

export const salesApi = {
  async saveSettings(body: SaveSalesSettings) {
    return unwrap(await api.PUT('/api/sales/settings', { body }));
  },
  async saveNomenclature(body: SaveSalesNomenclature) {
    return body.id === null
      ? unwrap(await api.POST('/api/sales/nomenclatures', { body }))
      : unwrap(await api.PUT('/api/sales/nomenclatures/{id}', { params: { path: { id: body.id } }, body }));
  },
  async savePaymentMethod(body: SavePaymentMethod) {
    return body.id === null
      ? unwrap(await api.POST('/api/core/payment-methods', { body }))
      : unwrap(await api.PUT('/api/core/payment-methods/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveTerms(body: SaveCustomerTerms) {
    return unwrap(await api.PUT('/api/sales/customers/{partnerId}/terms', { params: { path: { partnerId: body.partnerId } }, body }));
  },
  async saveDeliveryPoint(body: SaveDeliveryPoint) {
    const path = { partnerId: body.partnerId };
    return body.id === null
      ? unwrap(await api.POST('/api/sales/customers/{partnerId}/delivery-points', { params: { path }, body }))
      : unwrap(await api.PUT('/api/sales/customers/{partnerId}/delivery-points/{id}', { params: { path: { ...path, id: body.id } }, body }));
  },
  async grantRelease(body: GrantCreditRelease) {
    return unwrap(await api.POST('/api/sales/credit-releases', { body }));
  },
  async revokeRelease(id: number, note: string | null) {
    return unwrap(await api.POST('/api/sales/credit-releases/{id}/revoke', { params: { path: { id } }, body: { id, note } }));
  },
  async saveCustomerItem(body: SaveCustomerItem) {
    return body.id === null
      ? unwrap(await api.POST('/api/sales/customer-items', { body }))
      : unwrap(await api.PUT('/api/sales/customer-items/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveZone(body: SaveSalesZone) {
    return body.id === null
      ? unwrap(await api.POST('/api/sales/zones', { body }))
      : unwrap(await api.PUT('/api/sales/zones/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveAgent(body: SaveSalesAgent) {
    return body.id === null
      ? unwrap(await api.POST('/api/sales/agents', { body }))
      : unwrap(await api.PUT('/api/sales/agents/{id}', { params: { path: { id: body.id } }, body }));
  },
  async savePortfolio(body: SaveAgentPortfolio) {
    return body.id === null
      ? unwrap(await api.POST('/api/sales/portfolio', { body }))
      : unwrap(await api.PUT('/api/sales/portfolio/{id}', { params: { path: { id: body.id } }, body }));
  },
  async reassign(fromAgentId: number, toAgentId: number, onDate: string) {
    return unwrap(await api.POST('/api/sales/portfolio/reassign', { body: { fromAgentId, toAgentId, onDate } }));
  },
};

/** Utilizatorii pentru legarea agentului (cere Core.User.Manage; fara drept lista ramane goala si se pastreaza legatura existenta). */
export async function searchUsers(text: string): Promise<Option[]> {
  try {
    const page = unwrap(
      await api.GET('/api/core/users', { params: { query: text === '' ? { Page: 1, PageSize: 20 } : { Search: text, Page: 1, PageSize: 20 } } }),
    );
    return page.items.map((u) => ({ value: String(u.id), text: u.displayName === '' ? u.userName : `${u.displayName} · ${u.userName}` }));
  } catch (e) {
    if (e instanceof ApiError) {
      return [];
    }
    throw e;
  }
}

/** Numar din text romanesc („0,50”) sau invariant („0.50”); gol, invalid sau prea mare → NaN. */
export function parseNumber(text: string): number {
  const raw = text.trim();
  // „1.232,10” (cu separator de mii) sau „0.5” (invariant).
  const value = raw.includes(',') ? raw.replace(/\./g, '').replace(',', '.') : raw;
  const number = /^-?\d+(\.\d+)?$/.test(value) ? Number(value) : Number.NaN;
  return inputNumber(number);
}

/** Textul unui numar optional pentru un camp de formular (format romanesc, fara grupare). */
export const numberText = (value: number | string | null | undefined) => (value === null || value === undefined ? '' : String(value).replace('.', ','));

/** Gol → null; altfel numarul sau NaN (eroare de camp). */
export const optionalNumber = (text: string) => (text.trim() === '' ? null : parseNumber(text));

const money = new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
export const moneyText = (value: number | string | null | undefined) => (value === null || value === undefined ? '—' : money.format(Number(value)));

/** Data ISO (aaaa-ll-zz sau cu ora) afisata zz.ll.aaaa; ora adaugata cand withTime. */
export function dateText(value: string | null | undefined, withTime = false): string {
  if (value === null || value === undefined || value === '') {
    return '—';
  }
  const [date, time] = value.split('T');
  const [y, m, d] = (date ?? '').split('-');
  const text = `${d ?? ''}.${m ?? ''}.${y ?? ''}`;
  return withTime && time !== undefined ? `${text} ${time.slice(0, 5)}` : text;
}

/** Bitii momentelor de verificare a creditului, ca lista de chei de text. */
export function checkPointLabels(points: number): TextKey[] {
  const labels: TextKey[] = [];
  if ((points & CheckPoint.orderConfirm) !== 0) labels.push('sales.point.1');
  if ((points & CheckPoint.deliveryOrder) !== 0) labels.push('sales.point.2');
  if ((points & CheckPoint.delivery) !== 0) labels.push('sales.point.4');
  return labels;
}

/** Starea afisata a unei deblocari: cea de pe server, iar una deschisa trecuta de termen e expirata. */
export function releaseState(release: Pick<CreditRelease, 'state' | 'validUntil'>, now: Date = new Date()): number {
  return release.state === ReleaseState.open && new Date(release.validUntil) < now ? ReleaseState.expired : release.state;
}

/** Arborele zonelor in ordinea afisarii (parinte urmat de copii), cu adancimea pentru indentare. */
export function zoneTree(zones: readonly SalesZone[]): { zone: SalesZone; depth: number }[] {
  const byParent = new Map<number | null, SalesZone[]>();
  for (const zone of zones) {
    const key = zone.parentZoneId ?? null;
    byParent.set(key, [...(byParent.get(key) ?? []), zone]);
  }
  const result: { zone: SalesZone; depth: number }[] = [];
  const seen = new Set<number>();
  const walk = (parent: number | null, depth: number) => {
    for (const zone of [...(byParent.get(parent) ?? [])].sort((a, b) => a.code.localeCompare(b.code))) {
      if (seen.has(zone.id)) continue;
      seen.add(zone.id);
      result.push({ zone, depth });
      walk(zone.id, depth + 1);
    }
  };
  walk(null, 0);
  // Zonele al caror parinte lipseste din lista (inactiv filtrat) apar la radacina.
  for (const zone of zones)
    if (!seen.has(zone.id)) {
      seen.add(zone.id);
      result.push({ zone, depth: 0 });
    }
  return result;
}

/** Normalizare pentru cautare: fara diacritice si fara majuscule. */
export const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

export const errorText = (error: unknown): string => {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : t('app.loadError');
  const fields = Object.values(error.fieldErrors).flat();
  return fields.length > 0 ? [...new Set(fields)].join(' · ') : error.message;
};
