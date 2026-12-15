import { decimalOf } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

// Vanzari V5 (02.03): facturile, facturarea in masa, avansurile, e-Factura emisa, facturarea recurenta si setarile facturarii (ecranele v5-01…v5-09).

type S = components['schemas'];
export type InvoiceRow = S['SalesInvoiceRow'];
export type InvoiceDetail = S['SalesInvoiceDetail'];
export type InvoiceHeader = S['SalesInvoiceHeaderDto'];
export type InvoiceLine = S['SalesInvoiceLineDto'];
export type InvoiceVat = S['SalesInvoiceVatDto'];
export type SaveInvoice = S['SaveInvoice'];
export type InvoiceLineInput = S['SalesInvoiceLineInput'];
export type AdvanceBalance = S['AdvanceBalanceDto'];
export type IssueAdvance = S['IssueAdvanceInvoice'];
export type MassFilter = S['MassInvoicingFilter'];
export type MassPreview = S['MassInvoicingPreview'];
export type MassProposal = S['MassInvoicingProposal'];
export type MassRun = S['MassInvoicingRunDto'];
export type PlanRow = S['BillingPlanRow'];
export type PlanDetail = S['BillingPlanDetail'];
export type SavePlan = S['SaveBillingPlan'];
export type PlanLineInput = S['BillingPlanLineInput'];
export type BillingSummary = S['BillingRunSummary'];
export type EInvoiceSubmission = S['EInvoiceSubmissionDto'];
export type EInvoiceIssue = S['EInvoiceIssueDto'];
export type EInvoiceXml = S['EInvoiceXml'];
export type InvoicingSettings = S['SalesInvoicingSettingsDto'];
export type SaveInvoicingSettings = S['SaveSalesInvoicingSettings'];
export type EInvoiceRule = S['EInvoiceScopeRuleDto'];
export type InvoiceAsset = S['InvoiceAssetDto'];
export type InvoiceAssetPreview = S['InvoiceAssetPreviewDto'];
export type AssetSaleGap = S['AssetSaleGapDto'];

/** Comportamentul facturii de vanzare a mijloacelor fixe (FV-MF, Mijloace fixe M5.3): liniile sunt fise, nu articole. */
export const ASSET_SALE = 'Invoice.AssetSale';
export type SaveEInvoiceRule = S['SaveEInvoiceScopeRule'];
export type ScheduleTemplate = S['PaymentScheduleTemplateDto'];
export type SaveScheduleTemplate = S['SavePaymentScheduleTemplate'];
export type GenPick = S['GenerationPick'];
export type InvoiceSend = S['SalesDocumentSendDto'];

/** Valorile enumerarilor de pe server (aceleasi numere). */
export const InvoiceStatus = { draft: 1, validated: 3, paid: 4, reversed: 8, cancelled: 9 } as const;
export const InvoiceKind = { standard: 1, advance: 2, recurring: 3, consignment: 4, withDelivery: 5 } as const;
export const LineSource = { deliveryNote: 1, order: 2, billingPlan: 3, consignmentReport: 4, manual: 5, advanceSettlement: 6 } as const;
/** Starea e-Factura: 0 nu se trimite, 1 de trimis, 2 incarcata, 3 validata, 4 respinsa, 5 eroare de transmitere, 6 intarziata. */
export const EInvStatus = { notSent: 0, toSend: 1, sent: 2, valid: 3, rejected: 4, error: 5, late: 6 } as const;
export const PlanStatus = { draft: 1, active: 3, closed: 4, suspended: 5 } as const;
export const Frequency = { monthly: 1, quarterly: 2, yearly: 3, everyN: 4 } as const;
export const MassItemStatus = { planned: 1, created: 2, validated: 3, failed: 5 } as const;

export const INVOICE_STATUSES = [1, 3, 4, 8, 9] as const;
export const INVOICE_KINDS = [1, 2, 3, 4, 5] as const;
export const EINV_STATUSES = [0, 1, 2, 3, 4, 5, 6] as const;
export const PLAN_STATUSES = [1, 3, 5, 4] as const;
export const FREQUENCIES = [1, 2, 3, 4] as const;

const pill = (tone: string) => `pill ${tone}`.trim();
export const INVOICE_PILL: Record<number, string> = { 1: pill(''), 3: pill('info'), 4: pill('ok'), 8: pill('off'), 9: pill('off') };
export const EINV_PILL: Record<number, string> = {
  0: pill('off'),
  1: pill('warn'),
  2: pill('info'),
  3: pill('ok'),
  4: pill('bad'),
  5: pill('bad'),
  6: pill('bad'),
};
export const PLAN_PILL: Record<number, string> = { 1: pill(''), 3: pill('ok'), 4: pill('off'), 5: pill('warn') };
export const MASS_PILL: Record<number, string> = { 1: pill(''), 2: pill('info'), 3: pill('ok'), 5: pill('bad') };

export const invoiceStatusKey = (s: number) => `sales.inv.status.${s}` as TextKey;
export const invoiceKindKey = (k: number) => `sales.inv.kind.${k}` as TextKey;
export const eInvStatusKey = (s: number) => `sales.einv.status.${s}` as TextKey;
export const planStatusKey = (s: number) => `sales.bp.status.${s}` as TextKey;
export const frequencyKey = (f: number) => `sales.bp.freq.${f}` as TextKey;
export const massStatusKey = (s: number) => `sales.mass.status.${s}` as TextKey;

/** Eticheta facturii: numarul fiscal sau, pentru ciorna, „#Id”. */
export const invoiceLabel = (number: string | null | undefined, id: number) => (number == null ? `#${id}` : number);

export interface InvoiceFilter {
  readonly status?: number;
  readonly kind?: number;
  readonly partnerId?: number;
  readonly search?: string;
  readonly from?: string;
  readonly to?: string;
}

export interface PlanFilter {
  readonly status?: number;
  readonly partnerId?: number;
  readonly search?: string;
}

export const invoiceKeys = {
  list: (filter: InvoiceFilter) => ['sales', 'docs', 'invoices', filter] as const,
  one: (id: number) => ['sales', 'docs', 'invoice', id] as const,
  submissions: (id: number) => ['sales', 'docs', 'invoice', id, 'e-invoice'] as const,
  sends: (id: number) => ['sales', 'docs', 'invoice', id, 'sends'] as const,
  advances: (partnerId: number) => ['sales', 'docs', 'open-advances', partnerId] as const,
  assets: (search: string) => ['sales', 'docs', 'invoice-assets', search] as const,
  assetPreview: (assetId: number, docDate: string, netPrice: number, discountPct: number) =>
    ['sales', 'docs', 'invoice-asset-preview', assetId, docDate, netPrice, discountPct] as const,
  assetSalesCheck: (from: string, to: string) => ['sales', 'docs', 'asset-sales-check', from, to] as const,
  runs: ['sales', 'docs', 'mass-runs'] as const,
  run: (id: number) => ['sales', 'docs', 'mass-run', id] as const,
  plans: (filter: PlanFilter) => ['sales', 'docs', 'billing-plans', filter] as const,
  plan: (id: number) => ['sales', 'docs', 'billing-plan', id] as const,
  planForecast: (from: string, to: string) => ['sales', 'docs', 'billing-plan-forecast', from, to] as const,
  priceIndexes: ['sales', 'docs', 'consumer-price-indexes'] as const,
  issues: ['sales', 'docs', 'e-invoice-issues'] as const,
  settings: ['sales', 'docs', 'invoicing-settings'] as const,
  scopeRules: ['sales', 'docs', 'e-invoice-scope-rules'] as const,
  templates: ['sales', 'docs', 'payment-schedule-templates'] as const,
};

/** Parametrii de cautare fara campurile goale. */
function query<T extends object>(filter: T): Partial<T> {
  return Object.fromEntries(Object.entries(filter).filter(([, v]) => v !== undefined && v !== '')) as Partial<T>;
}

export function useInvoices(filter: InvoiceFilter, enabled = true) {
  return useQuery({
    queryKey: invoiceKeys.list(filter),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices', { params: { query: query(filter) }, signal })),
  });
}

export function useInvoice(id: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.one(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useInvoiceSends(id: number, enabled = true) {
  return useQuery({
    queryKey: invoiceKeys.sends(id),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices/{id}/sends', { params: { path: { id } }, signal })),
  });
}

export function useSubmissions(id: number, enabled = true) {
  return useQuery({
    queryKey: invoiceKeys.submissions(id),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices/{id}/e-invoice/submissions', { params: { path: { id } }, signal })),
  });
}

export function useOpenAdvances(partnerId: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.advances(partnerId ?? 0),
    enabled: partnerId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/partners/{partnerId}/open-advances', { params: { path: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

/** Fisele care se pot vinde pe factura FV-MF (cautare dupa numarul de inventar sau denumire). */
export function useInvoiceAssets(search: string) {
  return useQuery({
    queryKey: invoiceKeys.assets(search),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices/assets', { params: { query: search === '' ? {} : { search } }, signal })),
  });
}

/**
 * Previzualizarea iesirii fisei la pretul fara TVA scris si discountul liniei (plan 5.1, E14): valorile pe regim si rezultatul estimat; pretul net il
 * calculeaza serverul ca la salvare, clientul doar afiseaza.
 */
export function useInvoiceAssetPreview(assetId: number | undefined, docDate: string, netPrice: number | undefined, discountPct = 0) {
  return useQuery({
    queryKey: invoiceKeys.assetPreview(assetId ?? 0, docDate, netPrice ?? 0, discountPct),
    enabled: assetId !== undefined && netPrice !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/sales/invoices/assets/{assetId}/preview', {
          params: {
            path: { assetId: assetId ?? 0 },
            query: discountPct > 0 ? { docDate, netPrice: netPrice ?? 0, discountPct } : { docDate, netPrice: netPrice ?? 0 },
          },
          signal,
        }),
      ),
  });
}

export function useMassRuns() {
  return useQuery({ queryKey: invoiceKeys.runs, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/mass-invoicing/runs', { signal })) });
}

export function useMassRun(id: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.run(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/mass-invoicing/runs/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useBillingPlans(filter: PlanFilter) {
  return useQuery({
    queryKey: invoiceKeys.plans(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/billing-plans', { params: { query: query(filter) }, signal })),
  });
}

export function useBillingPlan(id: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.plan(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/billing-plans/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Facturile viitoare ale planurilor active, cu data emiterii in interval (prorata si indexarea fixa aplicate). */
export function useBillingPlanForecast(from: string, to: string) {
  return useQuery({
    queryKey: invoiceKeys.planForecast(from, to),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/billing-plans/forecast', { params: { query: { from, to } }, signal })),
  });
}

/** Indicii preturilor de consum (INS) introdusi anual; ii aplica planurile indexate dupa IPC. */
export function useConsumerPriceIndexes() {
  return useQuery({
    queryKey: invoiceKeys.priceIndexes,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/consumer-price-indexes', { signal })),
  });
}

export function useEInvoiceIssues() {
  return useQuery({ queryKey: invoiceKeys.issues, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/e-invoice/issues', { signal })) });
}

export function useInvoicingSettings() {
  return useQuery({ queryKey: invoiceKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoicing-settings', { signal })) });
}

export function useEInvoiceRules() {
  return useQuery({ queryKey: invoiceKeys.scopeRules, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/e-invoice/scope-rules', { signal })) });
}

export function useScheduleTemplates() {
  return useQuery({
    queryKey: invoiceKeys.templates,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/payment-schedule-templates', { signal })),
  });
}

const byId = (id: number) => ({ params: { path: { id } } });

export const invoicesApi = {
  async generate(transactionTypeId: number, picks: readonly GenPick[], docDate: string | null = null) {
    return unwrap(await api.POST('/api/sales/invoices/generate', { body: { transactionTypeId, picks: [...picks], docDate } }));
  },
  async save(body: SaveInvoice) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/invoices', { body }))
      : unwrap(await api.PUT('/api/sales/invoices/{id}', { ...byId(body.id), body }));
  },
  async remove(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async send(id: number, channel: number, recipient: string | null) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/send', { ...byId(id), body: { id, channel, recipient } }));
  },
  async validate(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/validate', { ...byId(id), body: { id, rowVersion } }));
  },
  async issueAdvance(body: IssueAdvance) {
    return unwrap(await api.POST('/api/sales/invoices/advance', { body }));
  },
  async settleAdvances(id: number, advanceIds: readonly number[] | null, rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/invoices/{id}/settle-advances', {
        ...byId(id),
        body: { invoiceId: id, advances: advanceIds === null ? null : advanceIds.map((a) => ({ advanceInvoiceId: a })), rowVersion },
      }),
    );
  },
  async preview(filter: MassFilter) {
    return unwrap(await api.POST('/api/sales/mass-invoicing/preview', { body: { filter } }));
  },
  async runMass(filter: MassFilter, groupKeys: readonly string[] | null, autoValidate: boolean | null) {
    return unwrap(await api.POST('/api/sales/mass-invoicing/runs', { body: { filter, groupKeys: groupKeys === null ? null : [...groupKeys], autoValidate } }));
  },
  async savePlan(body: SavePlan) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/billing-plans', { body }))
      : unwrap(await api.PUT('/api/sales/billing-plans/{id}', { ...byId(body.id), body }));
  },
  async planAction(action: 'activate' | 'close' | 'delete', id: number, rowVersion: string) {
    const body = { id, rowVersion };
    switch (action) {
      case 'activate':
        return unwrap(await api.POST('/api/sales/billing-plans/{id}/activate', { ...byId(id), body }));
      case 'close':
        return unwrap(await api.POST('/api/sales/billing-plans/{id}/close', { ...byId(id), body }));
      default:
        return unwrap(await api.POST('/api/sales/billing-plans/{id}/delete', { ...byId(id), body }));
    }
  },
  async suspendPlan(id: number, reason: string, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/billing-plans/{id}/suspend', { ...byId(id), body: { id, reason, rowVersion } }));
  },
  async indexPlan(id: number, pct: number, effectiveFrom: string, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/billing-plans/{id}/index', { ...byId(id), body: { id, pct: decimalOf(pct), effectiveFrom, rowVersion } }));
  },
  async savePriceIndex(year: number, pct: number) {
    return unwrap(await api.PUT('/api/sales/consumer-price-indexes/{year}', { params: { path: { year } }, body: { year, pct: decimalOf(pct) } }));
  },
  async runDue(onDate: string | null) {
    return unwrap(await api.POST('/api/sales/billing-plans/run-due', { body: { onDate } }));
  },
  async eInvoiceXml(id: number) {
    return unwrap(await api.GET('/api/sales/invoices/{id}/e-invoice/xml', byId(id)));
  },
  /** „Valideaza la ANAF” (02.14 I4): FCN pentru nota de credit UBL 381, FACT1 altfel; mesajele ANAF asa cum sunt. */
  async validateAtAnaf(id: number) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/e-invoice/anaf-validation', byId(id)));
  },
  async submitEInvoice(id: number) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/e-invoice/submit', byId(id)));
  },
  async recordResponse(id: number, status: number, uploadIndex: number | null, messages: readonly string[] | null) {
    return unwrap(
      await api.POST('/api/sales/invoices/{id}/e-invoice/response', {
        ...byId(id),
        body: { invoiceId: id, status: status as S['SalesEInvoiceStatus'], uploadIndex, messages: messages === null ? null : [...messages] },
      }),
    );
  },
  async correctEInvoice(id: number, buyerReference: string | null, rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/invoices/{id}/e-invoice/correct', { ...byId(id), body: { invoiceId: id, buyerReference, lines: null, rowVersion } }),
    );
  },
  async saveSettings(body: SaveInvoicingSettings) {
    return unwrap(await api.PUT('/api/sales/invoicing-settings', { body }));
  },
  async saveRule(body: SaveEInvoiceRule) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/e-invoice/scope-rules', { body }))
      : unwrap(await api.PUT('/api/sales/e-invoice/scope-rules/{id}', { ...byId(body.id), body }));
  },
  async saveTemplate(body: SaveScheduleTemplate) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/payment-schedule-templates', { body }))
      : unwrap(await api.PUT('/api/sales/payment-schedule-templates/{id}', { ...byId(body.id), body }));
  },
};

// ---------- Regulile ecranelor (testate in invoicing.test.ts) ----------

/**
 * Ce se poate face cu factura in starea ei (permisiunile se verifica separat). Raspunsul ANAF se inregistreaza pe o incercare pregatita:
 * dupa „Trimite” (incercarea ramane de trimis cand transmiterea automata nu e activa) sau pe factura incarcata.
 */
export function invoiceActions(
  h: Pick<InvoiceHeader, 'status' | 'invoiceKind' | 'eInvoiceStatus' | 'advanceSettledAmount'> & Partial<Pick<InvoiceHeader, 'currencyCode' | 'amountDue'>>,
  pendingAttempt = false,
) {
  const draft = h.status === InvoiceStatus.draft;
  const issued = h.status === InvoiceStatus.validated || h.status === InvoiceStatus.paid;
  const e = h.eInvoiceStatus;
  return {
    send: issued,
    // Chitanța din factură (v5-07): factura în lei, validată și neîncasată integral, cu rest de plată.
    cash: h.status === InvoiceStatus.validated && h.currencyCode === 'RON' && Number(h.amountDue ?? 0) > 0,
    validate: draft,
    remove: draft,
    settle: draft && h.invoiceKind !== InvoiceKind.advance && h.invoiceKind !== InvoiceKind.recurring,
    submit: issued && (e === EInvStatus.toSend || e === EInvStatus.rejected || e === EInvStatus.error || e === EInvStatus.late),
    response: issued && (e === EInvStatus.sent || (pendingAttempt && (e === EInvStatus.toSend || e === EInvStatus.late))),
    correct: issued && (e === EInvStatus.rejected || e === EInvStatus.error),
  };
}

/** Chitanța nouă în casă pornită din factură (v5-07): clientul, restul de plată și factura, citite de documentul de casă. */
export function cashReceiptPath(h: Pick<InvoiceHeader, 'id' | 'number' | 'partnerId' | 'partnerName' | 'amountDue'>): string {
  const query = new URLSearchParams({
    nou: '1',
    fel: '1',
    partener: String(h.partnerId),
    nume: h.partnerName,
    suma: Number(h.amountDue).toFixed(2),
    factura: String(h.id),
  });
  if (h.number != null) query.set('numar', h.number);
  return `/finante/trezorerie/casa/document?${query.toString()}`;
}

/** Rezumatul TVA al liniilor (pe categorie si cota), cu regularizarile avansului scazute din baza. */
export function vatSummary(lines: readonly Pick<InvoiceLine, 'vatCategoryCode' | 'vatPercent' | 'netAmount' | 'vatAmount'>[]) {
  const map = new Map<string, { category: string; percent: number; base: number; vat: number }>();
  for (const l of lines) {
    const key = `${l.vatCategoryCode}|${l.vatPercent}`;
    const g = map.get(key) ?? { category: l.vatCategoryCode, percent: Number(l.vatPercent), base: 0, vat: 0 };
    g.base = Math.round((g.base + Number(l.netAmount)) * 100) / 100;
    g.vat = Math.round((g.vat + Number(l.vatAmount)) * 100) / 100;
    map.set(key, g);
  }
  return [...map.values()].sort((a, b) => b.percent - a.percent || a.category.localeCompare(b.category));
}

/** Zilele de facturare intermediara (decadele) din termenii clientului: numere 1–27, distincte, ordonate; null daca textul e gol, false daca e gresit. */
export function splitDays(text: string): string | null | false {
  const parts = text.split(/[,;\s]+/).filter((p) => p !== '');
  if (parts.length === 0) return null;
  const days = parts.map(Number);
  if (days.some((d) => !Number.isInteger(d) || d < 1 || d > 27)) return false;
  return [...new Set(days)].sort((a, b) => a - b).join(',');
}

/** Ora facturarii in masa „HH:mm” (00:00–23:59). */
export const validTime = (text: string) => /^([01]\d|2[0-3]):[0-5]\d$/.test(text.trim());

/** Orele de trimitere e-Factura „HH:mm,HH:mm” (cel putin una cand modul e la ore fixe). */
export function validSendTimes(text: string) {
  const parts = text
    .split(',')
    .map((p) => p.trim())
    .filter((p) => p !== '');
  return parts.length > 0 && parts.every(validTime);
}

/** Valoarea pe perioada a planului: suma cantitate × pret pe liniile valabile la data data (sau toate, fara data). */
export function planPeriodAmount(
  lines: readonly { qty: number | string; unitPrice: number | string; validFrom?: string | null; validTo?: string | null }[],
  on?: string,
) {
  return lines
    .filter((l) => on === undefined || ((l.validFrom == null || l.validFrom <= on) && (l.validTo == null || l.validTo >= on)))
    .reduce((sum, l) => Math.round((sum + Number(l.qty) * Number(l.unitPrice)) * 100) / 100, 0);
}

/** Propunerile facturarii in masa care se pot rula: fara probleme blocante; selectia implicita le contine pe toate. */
export const runnable = (proposals: readonly MassProposal[]) => proposals.filter((p) => p.issues.length === 0).map((p) => p.groupKey);

/** Zilele ramase pana la termenul e-Factura (negativ = depasit; null fara termen). */
export function daysLeft(deadline: string | null | undefined, today: string): number | null {
  if (deadline == null) return null;
  const ms = Date.parse(deadline.slice(0, 10)) - Date.parse(today);
  return Math.round(ms / 86_400_000);
}

/**
 * Regula e-Factura in vigoare pentru un tip de client la o data (V5 3.7, V5.5), ca la validare: doar regulile active din interval, a firmei inaintea
 * celei livrate, apoi cea mai recenta.
 */
export function ruleInForce(rules: readonly EInvoiceRule[], scope: number, date: string): EInvoiceRule | undefined {
  return rules
    .filter((r) => r.isActive && r.partnerScope === scope && r.validFrom <= date && (r.validTo == null || r.validTo >= date))
    .sort((a, b) => Number(a.isSystem) - Number(b.isSystem) || b.validFrom.localeCompare(a.validFrom))[0];
}

/** Transele unui sablon de scadente: 1–12, procente pozitive cu suma exact 100, zile intregi 0–730 distincte (V5 3.8). */
export function templateLinesError(lines: readonly { pct: string; days: string }[]): TextKey | null {
  if (lines.length === 0 || lines.length > 12) return 'sales.tpl.err.count';
  const pcts = lines.map((l) => Number(l.pct.replace(',', '.')));
  const days = lines.map((l) => Number(l.days));
  if (pcts.some((p) => !Number.isFinite(p) || p <= 0) || days.some((d) => !Number.isInteger(d) || d < 0 || d > 730)) return 'sales.tpl.err.values';
  if (new Set(days).size !== days.length) return 'sales.tpl.err.days';
  if (Math.round(pcts.reduce((a, b) => a + b, 0) * 10_000) !== 1_000_000) return 'sales.tpl.err.sum';
  return null;
}
