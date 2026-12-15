import { decimalOf } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type SalesMarginRowDto = components['schemas']['SalesMarginRow'];

// Vanzari V7.1 (02.03): tabloul de bord, vanzari si marja, tintele, extrasele de comision, nivelul de servire, drumul documentului, jurnalul de exceptii
// si setarile rapoartelor.

type S = components['schemas'];
export type SalesDashboard = S['SalesDashboard'];
export type SalesMarginReport = S['SalesMarginReport'];
export type SalesMarginRow = S['SalesMarginRow'];
export type SalesTargetRow = S['SalesTargetRow'];
export type ServiceLevelReport = S['ServiceLevelReport'];
export type CommissionScheme = S['CommissionSchemeDto'];
export type SaveCommissionScheme = S['SaveCommissionScheme'];
export type CommissionStatement = S['CommissionStatementItem'];
export type CommissionStatementDetail = S['CommissionStatementDetail'];
export type SalesException = S['SalesExceptionRow'];
export type SalesTraceNode = S['SalesTraceNodeDto'];
export type ReportSettings = S['ReportSettingsDto'];
export type SaveReportSettings = S['SaveReportSettings'];
export type OrderBookReport = S['OrderBookReport'];
export type DeliveredNotInvoicedReport = S['DeliveredNotInvoicedReport'];
export type CustomerAbcReport = S['CustomerAbcReport'];
export type CustomerActivityReport = S['CustomerActivityReport'];
export type PriceHistoryReport = S['PriceHistoryReport'];
export type PromotionsReport = S['PromotionsReport'];
export type TargetImportResult = S['TargetImportDto'];

/** Rapoartele din catalogul V7 (capitolul 10) afișate pe pagina „Alte rapoarte”. */
export const CATALOG_REPORTS = ['orderBook', 'uninvoiced', 'abc', 'activity', 'prices', 'promotions'] as const;
export type CatalogReport = (typeof CATALOG_REPORTS)[number];

/** Gruparile raportului „Vanzari si marja” (aceleasi numere ca pe server). */
export const MARGIN_GROUPS = [1, 2, 3, 4, 5, 6, 7] as const;

/** Codurile vizualizărilor salvate ale rapoartelor V7 care se pot programa pe e-mail (aceleași ca în SalesReportCodes). */
export const SALES_REPORT_CODE = {
  margin: 'sales.Margin',
  service: 'sales.ServiceLevel',
  orderBook: 'sales.OrderBook',
  uninvoiced: 'sales.DeliveredNotInvoiced',
  abc: 'sales.CustomerAbc',
  activity: 'sales.CustomerActivity',
} as const;

/** Starea unei vizualizări fără filtre proprii (perioada rulării programate e fixă). */
export type NoFilters = Readonly<Record<string, never>>;
export const NO_FILTERS: NoFilters = {};
export const isNoFilters = (value: unknown): value is NoFilters => typeof value === 'object' && value !== null && !Array.isArray(value);
export const ignoreFilters = (): void => undefined;
export const isMarginState = (value: unknown): value is { readonly groupBy: number } =>
  typeof value === 'object' && value !== null && (MARGIN_GROUPS as readonly unknown[]).includes((value as { groupBy?: unknown }).groupBy);
/** Dimensiunile si masurile tintelor. */
export const TARGET_DIMENSIONS = [1, 2, 3, 4, 5, 6] as const;
export const TARGET_MEASURES = [1, 2, 3, 4] as const;
export const StatementStatus = { calculated: 1, approved: 2, exported: 3 } as const;
export const CommissionBasis = { collectedMargin: 1, collectedNet: 2, invoicedNet: 3 } as const;
export const EXCEPTION_CODES = [
  'PRICE_EXCEPTION',
  'ORDER_VALUE_APPROVAL',
  'CREDIT_NOTE_APPROVAL',
  'CREDIT_RELEASE',
  'SALES_REASSIGN',
  'PICK_DIFFERENCE',
  'DELIVERY_REVERSED_AFTER_DISPATCH',
  'RETURN_POLICY_OVERRIDE',
] as const;
export const SALES_DOC_TYPES = [
  'Sales.Quote',
  'Sales.Order',
  'Sales.Proforma',
  'Sales.DeliveryOrder',
  'Sales.DeliveryNote',
  'Sales.Invoice',
  'Sales.CreditNote',
  'Sales.CustomerReturn',
] as const;

export const analysisKeys = {
  all: ['sales', 'docs', 'analysis'] as const,
  dashboard: ['sales', 'docs', 'analysis', 'dashboard'] as const,
  margin: (from: string, to: string, groupBy: number) => ['sales', 'docs', 'analysis', 'margin', from, to, groupBy] as const,
  targets: (year: number, month: number) => ['sales', 'docs', 'analysis', 'targets', year, month] as const,
  service: (from: string, to: string) => ['sales', 'docs', 'analysis', 'service', from, to] as const,
  schemes: ['sales', 'docs', 'analysis', 'schemes'] as const,
  statements: (year: number, month: number | undefined) => ['sales', 'docs', 'analysis', 'statements', year, month ?? 0] as const,
  statement: (id: number) => ['sales', 'docs', 'analysis', 'statement', id] as const,
  exceptions: (from: string, to: string, code: string) => ['sales', 'docs', 'analysis', 'exceptions', from, to, code] as const,
  trace: (type: string, id: number) => ['sales', 'docs', 'analysis', 'trace', type, id] as const,
  settings: ['sales', 'docs', 'analysis', 'settings'] as const,
  catalog: (report: string, ...args: readonly (string | number)[]) => ['sales', 'docs', 'analysis', 'catalog', report, ...args] as const,
};

export function useSalesDashboard() {
  return useQuery({ queryKey: analysisKeys.dashboard, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/dashboard', { signal })) });
}

export function useSalesMargin(from: string, to: string, groupBy: number) {
  return useQuery({
    queryKey: analysisKeys.margin(from, to, groupBy),
    enabled: from !== '' && to !== '' && from <= to,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/sales-margin', { params: { query: { from, to, groupBy } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useSalesTargets(year: number, month: number) {
  return useQuery({
    queryKey: analysisKeys.targets(year, month),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/targets', { params: { query: { year, month } }, signal })),
    placeholderData: (previous) => previous,
  });
}

const validRange = (from: string, to: string) => from !== '' && to !== '' && from <= to;

export function useOrderBook(enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('orderBook'),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/order-book', { signal })),
    placeholderData: (previous) => previous,
  });
}

export function useDeliveredNotInvoiced(enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('uninvoiced'),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/delivered-not-invoiced', { signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCustomerAbc(from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('abc', from, to),
    enabled: enabled && validRange(from, to),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/customer-abc', { params: { query: { from, to } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCustomerActivity(from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('activity', from, to),
    enabled: enabled && validRange(from, to),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/customer-activity', { params: { query: { from, to } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCustomerPriceHistory(partnerId: number | undefined, from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('prices', partnerId ?? 0, from, to),
    enabled: enabled && partnerId !== undefined && validRange(from, to),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/reports/price-history', { params: { query: { partnerId: partnerId ?? 0, from, to } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function usePromotionsReport(from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: analysisKeys.catalog('promotions', from, to),
    enabled: enabled && validRange(from, to),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/promotions', { params: { query: { from, to } }, signal })),
    placeholderData: (previous) => previous,
  });
}

/** Treapta de vechime a livratului nefacturat (aceleași numere ca pe server). */
export const AGE_BUCKETS = [1, 2, 3, 4] as const;

export function useServiceLevel(from: string, to: string) {
  return useQuery({
    queryKey: analysisKeys.service(from, to),
    enabled: from !== '' && to !== '' && from <= to,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/service-level', { params: { query: { from, to } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCommissionSchemes(enabled = true) {
  return useQuery({
    queryKey: analysisKeys.schemes,
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/commission-schemes', { signal })),
  });
}

export function useCommissionStatements(year: number, month: number | undefined) {
  return useQuery({
    queryKey: analysisKeys.statements(year, month),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/commission-statements', { params: { query: month === undefined ? { year } : { year, month } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCommissionStatement(id: number | undefined) {
  return useQuery({
    queryKey: analysisKeys.statement(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/commission-statements/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useSalesExceptions(from: string, to: string, code: string) {
  return useQuery({
    queryKey: analysisKeys.exceptions(from, to, code),
    enabled: from !== '' && to !== '' && from <= to,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/exception-log', { params: { query: code === '' ? { from, to } : { from, to, exceptionCode: code } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useFindSalesDocument(documentType: string, number: string) {
  return useQuery({
    queryKey: analysisKeys.catalog('find', documentType, number),
    enabled: number.trim() !== '',
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/trace/find', { params: { query: { documentType, number } }, signal })),
  });
}

export function useSalesLotTrace(lotCode: string) {
  return useQuery({
    queryKey: analysisKeys.catalog('lot', lotCode),
    enabled: lotCode.trim() !== '',
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/reports/lot-trace', { params: { query: { lotCode } }, signal })),
  });
}

export function useSalesTrace(documentType: string, documentId: number | undefined) {
  return useQuery({
    queryKey: analysisKeys.trace(documentType, documentId ?? 0),
    enabled: documentId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/reports/trace', { params: { query: { documentType, documentId: documentId ?? 0 } }, signal })),
  });
}

export function useReportSettings() {
  return useQuery({ queryKey: analysisKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/report-settings', { signal })) });
}

export const analysisApi = {
  async saveTargets(year: number, month: number, targets: S['SalesTargetInput'][]) {
    return unwrap(await api.PUT('/api/sales/targets', { body: { year, month, targets } }));
  },
  async importTargets(year: number, month: number, fileName: string, fileBase64: string, confirm: boolean) {
    return unwrap(await api.POST('/api/sales/targets/import', { body: { year, month, fileName, fileBase64, confirm } }));
  },
  async generateTargets(year: number, month: number, dimension: number, growthPct: number) {
    return unwrap(await api.POST('/api/sales/targets/generate', { body: { year, month, dimension, growthPct: decimalOf(growthPct) } }));
  },
  async saveScheme(body: SaveCommissionScheme) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/commission-schemes', { body }))
      : unwrap(await api.PUT('/api/sales/commission-schemes/{id}', { params: { path: { id: body.id } }, body }));
  },
  async setAgentScheme(agentId: number, schemeId: number | null) {
    return unwrap(await api.PUT('/api/sales/agents/{agentId}/commission-scheme', { params: { path: { agentId } }, body: { agentId, schemeId } }));
  },
  async calculate(year: number, month: number) {
    return unwrap(await api.POST('/api/sales/commission-statements/calculate', { body: { year, month, agentId: null } }));
  },
  async approve(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/commission-statements/{id}/approve', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async exportStatement(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/commission-statements/{id}/export', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async finalize(year: number, month: number) {
    return unwrap(await api.POST('/api/sales/fact/finalize', { body: { year, month } }));
  },
  async saveSettings(body: SaveReportSettings) {
    return unwrap(await api.PUT('/api/sales/report-settings', { body }));
  },
};

/** Adresa exportului CSV al raportului de vanzari si marja (aceleasi filtre ca pe ecran; coloanele le hotaraste serverul dupa drepturi). */
export const marginExportUrl = (from: string, to: string, groupBy: number) =>
  `/api/sales/reports/sales-margin/export?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}&groupBy=${groupBy}`;

const pad = (n: number) => String(n).padStart(2, '0');

/** Prima si ultima zi a lunii unei date ISO. */
export function monthRange(iso: string): { from: string; to: string; year: number; month: number } {
  const [year = 0, month = 1] = iso.split('-').map(Number);
  const last = new Date(Date.UTC(year, month, 0)).getUTCDate();
  return { from: `${year}-${pad(month)}-01`, to: `${year}-${pad(month)}-${pad(last)}`, year, month };
}

/** Luna dinaintea unei date ISO: luna incheiata pentru care se calculeaza extrasele de comision. */
export function previousMonth(iso: string): { year: number; month: number } {
  const [year = 0, month = 1] = iso.split('-').map(Number);
  return month === 1 ? { year: year - 1, month: 12 } : { year, month: month - 1 };
}

/** Luna ca text „ll.aaaa”. */
export const monthText = (year: number, month: number) => `${pad(month)}.${year}`;

/** Culoarea realizarii: verde de la 100 %, galben de la 80 %, altfel rosu; fara tinta, neutra. */
export function achievementPill(value: number | string | null | undefined): string {
  if (value == null) return 'pill';
  const pct = Number(value);
  return pct >= 100 ? 'pill ok' : pct >= 80 ? 'pill warn' : 'pill off';
}

/** Latimea barei de realizare, plafonata la 100 %. */
export const achievementWidth = (pct: number | string | null | undefined) => `${Math.max(0, Math.min(100, Number(pct ?? 0)))}%`;

/** Nodurile drumului in ordinea afisarii: sursele de la cea mai indepartata, documentul cerut, apoi cele generate din el. */
export function orderTrace<T extends { readonly depth: number }>(nodes: readonly T[]): T[] {
  return [...nodes].sort((a, b) => a.depth - b.depth);
}

/** Variatia fata de luna trecuta, in procente cu o zecimala; null cand luna trecuta e zero. */
export function changePct(current: number, previous: number): number | null {
  return previous === 0 ? null : Math.round(((current - previous) / Math.abs(previous)) * 1000) / 10;
}
