import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { usePreview } from '../components/usePreview';
import { unwrap } from '../api/problem';
import { t, type TextKey } from '../i18n';
import type { LineChartSeries } from '../components/LineChart';
import type { components } from '../api/schema';

// Rapoarte și trasabilitate (02.04 A7): tabloul de bord, performanța și evaluarea furnizorilor, drumul documentului, analiza achizițiilor, jurnalul de excepții.

type S = components['schemas'];
export type Dashboard = S['PurchasingDashboard'];
export type RankingRow = S['SupplierRankingRow'];
export type SupplierPerformance = S['SupplierPerformanceDto'];
export type Evaluation = S['SupplierEvaluationDetail'];
export type EvaluationRow = S['SupplierEvaluationRow'];
export type DocumentTrace = S['DocumentTraceDto'];
export type TraceNode = S['TraceNodeDto'];
export type SpendRow = S['SpendRow'];
export type ExceptionRow = S['ExceptionLogRow'];
export type PriceHistory = S['PriceHistoryDto'];
export type PricePoint = S['PricePoint'];

/** Clasa furnizorului: 1 A · 2 B · 3 C · 9 date insuficiente. */
export const CLASS_LABEL: Record<number, string> = { 1: 'A', 2: 'B', 3: 'C', 9: '—' };
export const CLASS_PILL: Record<number, string> = { 1: 'pill ok', 2: 'pill warn', 3: 'pill bad', 9: 'pill off' };
export const ALERT_LABEL: Record<number, TextKey> = {
  1: 'purch.dash.alert.1',
  2: 'purch.dash.alert.2',
  3: 'purch.dash.alert.3',
  4: 'purch.dash.alert.4',
  5: 'purch.dash.alert.5',
  6: 'purch.dash.alert.6',
  7: 'purch.dash.alert.7',
  8: 'purch.dash.alert.8',
  9: 'purch.dash.alert.9',
};
export const EVAL_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.eval.status.1',
  2: 'purch.eval.status.2',
  3: 'purch.eval.status.3',
  9: 'purch.eval.status.9',
};
export const DECISION_LABEL: Record<number, TextKey> = { 1: 'purch.eval.decision.1', 2: 'purch.eval.decision.2', 3: 'purch.eval.decision.3' };
export const PENDING_LABEL: Record<string, TextKey> = {
  NOT_RECEIVED: 'purch.trace.pending.NOT_RECEIVED',
  NOT_INVOICED: 'purch.trace.pending.NOT_INVOICED',
  DIFFERENCE_UNDECIDED: 'purch.trace.pending.DIFFERENCE_UNDECIDED',
  CREDIT_EXPECTED: 'purch.trace.pending.CREDIT_EXPECTED',
  PAYMENT_BLOCKED: 'purch.trace.pending.PAYMENT_BLOCKED',
};

/** Ruta ecranului unui document de pe drum (doar documentele care au fișă în aplicație). */
export function documentRoute(docType: string, id: number): string | null {
  switch (docType) {
    case 'Purchasing.PurchaseOrder':
      return `/achizitii/comenzi/${String(id)}`;
    case 'Purchasing.GoodsReceipt':
      return `/achizitii/receptii/${String(id)}`;
    case 'Purchasing.SupplierDeliveryNote':
      return `/achizitii/receptii/avize/${String(id)}`;
    case 'Purchasing.SupplierReturn':
      return `/achizitii/retururi/${String(id)}`;
    case 'Purchasing.SupplierInvoice':
    case 'Purchasing.SupplierCreditNote':
      return `/achizitii/facturi/${String(id)}`;
    case 'Purchasing.ImportCustomsDeclaration':
      return `/achizitii/dvi/${String(id)}`;
    case 'Purchasing.PurchaseRequest':
      return `/achizitii/referate/${String(id)}`;
    case 'Purchasing.PurchaseNeed':
      return `/achizitii/necesar/${String(id)}`;
    case 'Purchasing.RequestForQuotation':
      return `/achizitii/cereri-oferta/${String(id)}`;
    case 'Purchasing.SupplierQuotation':
      return `/achizitii/oferte/${String(id)}`;
    case 'Purchasing.SupplierEvaluation':
      return `/achizitii/rapoarte/evaluari/${String(id)}`;
    default:
      return null;
  }
}

/** Numele scurt al tipului de document (ultima parte a codului), pentru nodurile fără număr. */
export const docTypeShort = (docType: string) => docType.split('.').pop() ?? docType;

export const reportsKeys = {
  all: ['purchasing', 'a7'] as const,
  dashboard: ['purchasing', 'a7', 'dashboard'] as const,
  ranking: ['purchasing', 'a7', 'ranking'] as const,
  supplier: (id: number) => ['purchasing', 'a7', 'supplier', id] as const,
  evaluations: ['purchasing', 'a7', 'evaluations'] as const,
  evaluation: (id: number) => ['purchasing', 'a7', 'evaluation', id] as const,
  trace: (type: string, id: number) => ['purchasing', 'a7', 'trace', type, id] as const,
  spend: (groupBy: number) => ['purchasing', 'a7', 'spend', groupBy] as const,
  dependency: ['purchasing', 'a7', 'dependency'] as const,
  exceptions: (from: string, to: string) => ['purchasing', 'a7', 'exceptions', from, to] as const,
  comparison: (groupBy: number) => ['purchasing', 'a7', 'comparison', groupBy] as const,
  paymentTerms: ['purchasing', 'a7', 'payment-terms'] as const,
  byApprover: (from: string, to: string) => ['purchasing', 'a7', 'exceptions-by-approver', from, to] as const,
  repeated: (from: string, to: string) => ['purchasing', 'a7', 'exceptions-repeated', from, to] as const,
  reports: ['purchasing', 'a7', 'reports'] as const,
  priceHistory: (variantId: number) => ['purchasing', 'a7', 'price-history', variantId] as const,
};

export function useDashboard() {
  return useQuery({ queryKey: reportsKeys.dashboard, queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/dashboard', { signal })) });
}

export function useRanking() {
  return useQuery({
    queryKey: reportsKeys.ranking,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/performance', { params: { query: {} }, signal })),
  });
}

export function useSupplierPerformance(partnerId: number | undefined) {
  return useQuery({
    queryKey: reportsKeys.supplier(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/purchasing/performance/{partnerId}', {
          params: { path: { partnerId: partnerId ?? 0 }, query: {} },
          signal,
        }),
      ),
  });
}

export function useEvaluations() {
  return useQuery({
    queryKey: reportsKeys.evaluations,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/evaluations', { params: { query: {} }, signal })),
  });
}

export function useEvaluation(id: number | undefined) {
  return useQuery({
    queryKey: reportsKeys.evaluation(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/evaluations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useTrace(documentType: string, documentId: number | undefined) {
  return useQuery({
    queryKey: reportsKeys.trace(documentType, documentId ?? 0),
    enabled: documentId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/purchasing/trace', {
          params: { query: { DocumentType: documentType, DocumentId: documentId ?? 0 } },
          signal,
        }),
      ),
  });
}

export function useSpend(groupBy: number) {
  return useQuery({
    queryKey: reportsKeys.spend(groupBy),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/analysis/spend', { params: { query: { GroupBy: groupBy } }, signal })),
  });
}

export function useDependency() {
  return useQuery({
    queryKey: reportsKeys.dependency,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/analysis/dependency', { params: { query: {} }, signal })),
  });
}

export function useExceptions(from: string, to: string) {
  return useQuery({
    queryKey: reportsKeys.exceptions(from, to),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/exceptions', { params: { query: { From: from, To: to } }, signal })),
  });
}

export function useSpendComparison(groupBy: number) {
  return useQuery({
    queryKey: reportsKeys.comparison(groupBy),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/analysis/spend-comparison', { params: { query: { GroupBy: groupBy } }, signal })),
  });
}

export function usePaymentTerms() {
  return useQuery({
    queryKey: reportsKeys.paymentTerms,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/analysis/payment-terms', { params: { query: {} }, signal })),
  });
}

export function useExceptionsByApprover(from: string, to: string) {
  return useQuery({
    queryKey: reportsKeys.byApprover(from, to),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/exceptions/by-approver', { params: { query: { From: from, To: to } }, signal })),
  });
}

export function useRepeatedExceptions(from: string, to: string) {
  return useQuery({
    queryKey: reportsKeys.repeated(from, to),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/exceptions/repeated', { params: { query: { From: from, To: to } }, signal })),
  });
}

export function usePriceHistory(variantId: number | undefined) {
  return useQuery({
    queryKey: reportsKeys.priceHistory(variantId ?? 0),
    enabled: variantId !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/purchasing/analysis/price-history', {
          params: { query: { ItemVariantId: variantId ?? 0 } },
          signal,
        }),
      ),
  });
}

/** Ziua „aaaa-ll-zz” ca Date locala (miezul noptii), pentru axa graficului. */
const dayDate = (iso: string) => {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y ?? 1970, (m ?? 1) - 1, d ?? 1);
};

/**
 * Seriile graficului istoricului de prețuri (A7 3.7): pe furnizor, prețul facturat (faptul 3) și, punctat, costul complet din recepții (faptul 2, cu cheltuielile
 * de achiziție), în ordinea datelor. Furnizorii apar în ordinea primei apariții.
 */
export function priceHistorySeries(points: readonly PricePoint[]): LineChartSeries[] {
  const series = new Map<string, { key: string; name: string; points: { x: Date; y: number }[]; dashed: boolean }>();
  const add = (key: string, name: string, dashed: boolean, date: string, y: number) => {
    const s = series.get(key) ?? { key, name, points: [], dashed };
    s.points.push({ x: dayDate(date), y });
    series.set(key, s);
  };
  for (const p of [...points].sort((a, b) => a.date.localeCompare(b.date))) {
    if (p.factType === 3) add(`p-${String(p.partnerId)}`, p.partnerName, false, p.date, Number(p.unitPriceRon));
    if (p.factType === 2 && p.unitCostRon !== null && p.unitCostRon !== undefined) {
      add(`c-${String(p.partnerId)}`, t('purch.analysis.fullCostOf', { supplier: p.partnerName }), true, p.date, Number(p.unitCostRon));
    }
  }
  return [...series.values()];
}

export function useReports() {
  return useQuery({ queryKey: reportsKeys.reports, queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/reports', { signal })) });
}

/** Ce se scrie în ciorna evaluării: notele pe criterii, decizia cu motivul ei și planul de acțiuni. */
export interface EvaluationDraft {
  readonly ratings: Readonly<Record<number, number | null>>;
  readonly decision: number | null;
  readonly reason: string;
  readonly actions: readonly S['EvaluationActionInput'][];
}

export const reportsApi = {
  buildPerformance: async () => unwrap(await api.POST('/api/purchasing/performance/build', { body: { month: null } })),
  decideProposal: async (id: number, accept: boolean) =>
    unwrap(await api.POST('/api/purchasing/lead-time-proposals/{id}/decide', { params: { path: { id } }, body: { id, accept } })),
  createEvaluation: async (partnerId: number) =>
    unwrap(await api.POST('/api/purchasing/evaluations', { body: { partnerId, periodFrom: null, periodTo: null } })),
  launchCampaign: async (name: string) =>
    unwrap(await api.POST('/api/purchasing/evaluations/campaigns', { body: { name, periodFrom: null, periodTo: null, partnerIds: null } })),
  /** Salvarea ciornei cu versiunea de la care pornește schița: serverul refuză să acopere ce a scris altcineva între timp. */
  saveEvaluation: async (evaluation: Evaluation, draft: EvaluationDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/purchasing/evaluations/{id}', {
        params: { path: { id: evaluation.header.id } },
        body: {
          id: evaluation.header.id,
          decision: draft.decision,
          decisionReason: draft.reason === '' ? null : draft.reason,
          actions: [...draft.actions],
          rowVersion,
          criteria: evaluation.criteria.map((c) => ({
            criterionId: c.criterionId,
            rating: draft.ratings[c.criterionId] ?? null,
            notes: c.notes ?? null,
            expiresOn: c.expiresOn ?? null,
          })),
        },
      }),
    ),
  submitEvaluation: async (id: number) => unwrap(await api.POST('/api/purchasing/evaluations/{id}/submit', { params: { path: { id } } })),
  approveEvaluation: async (id: number) => unwrap(await api.POST('/api/purchasing/evaluations/{id}/approve', { params: { path: { id } } })),
  sendEvaluation: async (id: number) => unwrap(await api.POST('/api/purchasing/evaluations/{id}/send', { params: { path: { id } } })),
  returnEvaluation: async (id: number, comment: string) =>
    unwrap(await api.POST('/api/purchasing/evaluations/{id}/return', { params: { path: { id } }, body: { id, comment } })),
};

/** Scorul manual al notelor alese în formular, calculat de server ca la salvare (A7 3.3); null = nicio notă schimbată, deci scorul din antet. */
export function useManualScore(ratings: readonly (number | null)[] | null) {
  return usePreview(['purchasing', 'evaluation-score'], ratings === null ? null : { ratings }, async (body, signal) =>
    unwrap(await api.POST('/api/purchasing/evaluations/score-preview', { body: { ratings: [...body.ratings] }, signal })),
  );
}
