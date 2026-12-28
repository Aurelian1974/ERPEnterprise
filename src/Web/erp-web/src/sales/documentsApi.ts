import { addDecimals, compareDecimals, decimalOf, decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { numberText, optionalNumber, parseNumber } from './salesApi';

// Vanzari V3 (02.03): ofertele, comenzile, proformele, aprobarea pe valoare, importul comenzilor si setarile lor (ecranele v3-01…v3-12).

type S = components['schemas'];
export type QuoteRow = S['QuoteRow'];
export type QuoteDetail = S['QuoteDetail'];
export type QuoteHeader = S['QuoteHeaderDto'];
export type QuoteLine = S['QuoteLineDto'];
export type SaveQuote = S['SaveQuote'];
export type QuoteLineInput = S['QuoteLineInput'];
export type SalesOrderRow = S['SalesOrderRow'];
export type SalesOrderDetail = S['SalesOrderDetail'];
export type SalesOrderHeader = S['SalesOrderHeaderDto'];
export type SalesOrderLine = S['SalesOrderLineDto'];
export type SaveSalesOrder = S['SaveSalesOrder'];
export type OrderLineInput = S['SalesOrderLineInput'];
export type SalesOrderConfirmation = S['SalesOrderConfirmation'];
export type RevisionRow = S['SalesRevisionRow'];
export type SendRow = S['SalesDocumentSendDto'];
export type ApprovalEntry = S['ApprovalEntryDto'];
export type ApprovalRule = S['SalesApprovalRuleDto'];
export type SaveApprovalRule = S['SaveSalesApprovalRule'];
export type ProformaRow = S['ProformaRow'];
export type ProformaDetail = S['ProformaDetail'];
export type ProformaHeader = S['ProformaHeaderDto'];
export type SaveProforma = S['SaveProforma'];
export type ImportRow = S['OrderImportRow'];
export type ImportDetail = S['OrderImportDetail'];
export type ImportMessage = S['OrderImportMessageDto'];
export type ImportLine = S['OrderImportLineDto'];
export type ImportProfile = S['OrderImportProfileDto'];
export type SaveImportProfile = S['SaveOrderImportProfile'];
export type ImportResult = S['OrderImportResult'];
export type DocumentSettings = S['SalesDocumentSettingsDto'];
export type LinePromise = S['SalesOrderLinePromiseDto'];
export type SchedulePromise = S['SalesOrderSchedulePromiseDto'];
export type ApprovalContext = S['SalesApprovalContextDto'];
export type SaveDocumentSettings = S['SaveSalesDocumentSettings'];

/** Valorile enumerarilor de pe server (aceleasi numere). */
export const QuoteStatus = { draft: 1, pending: 2, closed: 4, approved: 5, sent: 6, accepted: 7, cancelled: 9, lost: 10, expired: 11 } as const;
export const OrderStatus = { draft: 1, pending: 2, confirmed: 3, closed: 4, cancelled: 9 } as const;
export const ProformaStatus = { draft: 1, issued: 3, paid: 4, cancelled: 9 } as const;
export const ProformaKind = { full: 1, advance: 2 } as const;
export const LineKind = { item: 1, text: 2 } as const;
export const QuoteKind = { standard: 1, framework: 2 } as const;
export const Channel = { email: 1, edi: 2, manual: 3 } as const;
export const DocType = { quote: 1, order: 2, proforma: 3 } as const;
export const ImportFormat = { excel: 1, csv: 2, edifact: 3, ubl: 4 } as const;
export const MessageStatus = { created: 1, confirmed: 2, duplicate: 3, error: 4 } as const;
export const MatchStatus = { certain: 1, probable: 2, noMatch: 3, notListed: 4, ignored: 5 } as const;
export const ApprovalAction = { requested: 1, approved: 2, rejected: 3 } as const;
/** Motivele de pe server (ReasonKind): pierderea ofertei, inchiderea restului comenzii, anularea. */
export const ReasonKind = { quoteLost: 1, lineClose: 2, cancel: 7 } as const;

export const QUOTE_STATUSES = [1, 2, 5, 6, 7, 10, 11, 9] as const;
export const ORDER_STATUSES = [1, 2, 3, 4, 9] as const;
export const PROFORMA_STATUSES = [1, 3, 4, 9] as const;
export const IMPORT_FORMATS = [1, 2, 3, 4] as const;

const pill = (tone: string) => `pill ${tone}`.trim();
export const QUOTE_PILL: Record<number, string> = {
  1: pill(''),
  2: pill('warn'),
  5: pill('info'),
  6: pill('info'),
  7: pill('ok'),
  4: pill('off'),
  9: pill('off'),
  10: pill('bad'),
  11: pill('off'),
};
export const ORDER_PILL: Record<number, string> = { 1: pill(''), 2: pill('warn'), 3: pill('ok'), 4: pill('off'), 9: pill('off') };
export const PROFORMA_PILL: Record<number, string> = { 1: pill(''), 3: pill('info'), 4: pill('ok'), 9: pill('off') };
export const MATCH_PILL: Record<number, string> = { 1: pill('ok'), 2: pill('warn'), 3: pill('bad'), 4: pill('warn'), 5: pill('off') };

export const quoteStatusKey = (s: number) => `sales.quote.status.${s}` as TextKey;
export const orderStatusKey = (s: number) => `sales.order.status.${s}` as TextKey;
export const proformaStatusKey = (s: number) => `sales.pf.status.${s}` as TextKey;

/** Numarul documentului sau, pentru ciorna fara numar, „ciornă #Id”. */
export const docLabel = (prefix: string, number: string | null | undefined, id: number) => (number == null ? `#${id}` : `${prefix} ${number}`);

export const docKeys = {
  all: ['sales', 'docs'] as const,
  quotes: (filter: QuoteFilter) => ['sales', 'docs', 'quotes', filter] as const,
  quoteCounters: ['sales', 'docs', 'quotes', 'counters'] as const,
  quote: (id: number) => ['sales', 'docs', 'quote', id] as const,
  revisions: (type: number, id: number) => ['sales', 'docs', 'revisions', type, id] as const,
  orders: (filter: OrderFilter) => ['sales', 'docs', 'orders', filter] as const,
  orderCounters: ['sales', 'docs', 'orders', 'counters'] as const,
  order: (id: number) => ['sales', 'docs', 'order', id] as const,
  sends: (id: number) => ['sales', 'docs', 'sends', id] as const,
  approvals: (type: number, id: number) => ['sales', 'docs', 'approvals', type, id] as const,
  approvalContext: (type: number, id: number) => ['sales', 'docs', 'approval-context', type, id] as const,
  linePromise: (id: number, lineId: number) => ['sales', 'docs', 'order', id, 'promise', lineId] as const,
  rules: ['sales', 'docs', 'approval-rules'] as const,
  proformas: (filter: ProformaFilter) => ['sales', 'docs', 'proformas', filter] as const,
  proforma: (id: number) => ['sales', 'docs', 'proforma', id] as const,
  imports: ['sales', 'docs', 'imports'] as const,
  import: (id: number) => ['sales', 'docs', 'import', id] as const,
  profiles: ['sales', 'docs', 'import-profiles'] as const,
  settings: ['sales', 'docs', 'settings'] as const,
};

export interface QuoteFilter {
  readonly status?: number;
  readonly search?: string;
  readonly expiringSoon?: boolean;
  readonly unanswered?: boolean;
  readonly partnerId?: number;
}

export interface OrderFilter {
  readonly status?: number;
  readonly search?: string;
  readonly onlyHolds?: boolean;
  /** 1 = in risc (data de risc dupa cea promisa), 2 = intarziate (data promisa trecuta, cu rest deschis). */
  readonly attention?: 1 | 2;
  readonly partnerId?: number;
}

export interface ProformaFilter {
  readonly status?: number;
  readonly partnerId?: number;
  readonly salesOrderId?: number;
  readonly search?: string;
}

/** Parametrii de cautare fara campurile goale (serverul nu primeste „undefined”). */
function query<T extends object>(filter: T): Partial<T> {
  return Object.fromEntries(Object.entries(filter).filter(([, v]) => v !== undefined && v !== '' && v !== false)) as Partial<T>;
}

export function useQuotes(filter: QuoteFilter) {
  return useQuery({
    queryKey: docKeys.quotes(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/quotes', { params: { query: query(filter) }, signal })),
  });
}

/** Contoarele din capul listei de oferte (v3-01), din toate ofertele pe care le vede utilizatorul. */
export function useQuoteCounters() {
  return useQuery({
    queryKey: docKeys.quoteCounters,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/quotes/counters', { signal })),
  });
}

export function useQuote(id: number | undefined) {
  return useQuery({
    queryKey: docKeys.quote(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/quotes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useRevisions(type: typeof DocType.quote | typeof DocType.order, id: number) {
  return useQuery({
    queryKey: docKeys.revisions(type, id),
    queryFn: async ({ signal }) =>
      type === DocType.quote
        ? unwrap(await api.GET('/api/sales/quotes/{id}/revisions', { params: { path: { id } }, signal }))
        : unwrap(await api.GET('/api/sales/orders/{id}/revisions', { params: { path: { id } }, signal })),
  });
}

export function useSalesOrders(filter: OrderFilter) {
  return useQuery({
    queryKey: docKeys.orders(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/orders', { params: { query: query(filter) }, signal })),
  });
}

/** Contoarele din capul listei de comenzi (v3-04), din toate comenzile pe care le vede utilizatorul. */
export function useSalesOrderCounters() {
  return useQuery({
    queryKey: docKeys.orderCounters,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/orders/counters', { signal })),
  });
}

export function useSalesOrder(id: number | undefined) {
  return useQuery({
    queryKey: docKeys.order(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/orders/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useOrderSends(id: number) {
  return useQuery({
    queryKey: docKeys.sends(id),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/orders/{id}/sends', { params: { path: { id } }, signal })),
  });
}

export function useApprovalHistory(type: number, id: number, enabled = true) {
  return useQuery({
    queryKey: docKeys.approvals(type, id),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/approvals/history', { params: { query: { documentType: type, id } }, signal })),
  });
}

/** Contextul deciziei de aprobare (v3-11): valoarea fata de limita autorului, termenul fata de conditii, rolurile care pot aproba. */
export function useApprovalContext(type: number, id: number, enabled = true) {
  return useQuery({
    queryKey: docKeys.approvalContext(type, id),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/approvals/context', { params: { query: { documentType: type, id } }, signal })),
  });
}

/** Analiza promisiunii unei linii (v3-06): disponibilul la data ceruta, lipsa, acoperirea si propunerea de impartire. */
export function useLinePromise(id: number, lineId: number | null) {
  return useQuery({
    queryKey: docKeys.linePromise(id, lineId ?? 0),
    enabled: lineId !== null,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/orders/{id}/lines/{lineId}/promise', { params: { path: { id, lineId: lineId ?? 0 } }, signal })),
  });
}

export function useApprovalRules() {
  return useQuery({
    queryKey: docKeys.rules,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/approval-rules', { params: { query: { kind: 2 } }, signal })),
  });
}

export function useProformas(filter: ProformaFilter, enabled = true) {
  return useQuery({
    queryKey: docKeys.proformas(filter),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/proformas', { params: { query: query(filter) }, signal })),
  });
}

export function useProforma(id: number | undefined) {
  return useQuery({
    queryKey: docKeys.proforma(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/proformas/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useOrderImports() {
  return useQuery({ queryKey: docKeys.imports, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/order-imports', { signal })) });
}

export function useOrderImport(id: number | undefined) {
  return useQuery({
    queryKey: docKeys.import(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/order-imports/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useImportProfiles() {
  return useQuery({ queryKey: docKeys.profiles, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/order-import-profiles', { signal })) });
}

export function useDocumentSettings() {
  return useQuery({ queryKey: docKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/document-settings', { signal })) });
}

const byId = (id: number) => ({ params: { path: { id } } });

export const docsApi = {
  async saveQuote(body: SaveQuote) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/quotes', { body }))
      : unwrap(await api.PUT('/api/sales/quotes/{id}', { ...byId(body.id), body }));
  },
  async deleteQuote(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async submitQuote(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/submit', { ...byId(id), body: { id, rowVersion } }));
  },
  async sendQuote(id: number, channel: number, recipient: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/send', { ...byId(id), body: { id, channel, recipient, rowVersion } }));
  },
  async reviseQuote(id: number, reason: string, recalculatePrices: boolean, quote: SaveQuote) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/revise', { ...byId(id), body: { id, reason, recalculatePrices, quote } }));
  },
  async acceptQuote(body: S['RecordQuoteAcceptance']) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/accept', { ...byId(body.id), body }));
  },
  async loseQuote(id: number, reasonId: number, competitorName: string | null, competitorPriceNote: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/lost', { ...byId(id), body: { id, reasonId, competitorName, competitorPriceNote, rowVersion } }));
  },
  async cancelQuote(id: number, reasonId: number, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/quotes/{id}/cancel', { ...byId(id), body: { id, reasonId, note, rowVersion } }));
  },
  async orderFromQuote(quoteId: number, customerOrderRef: string | null, customerOrderDate: string | null) {
    return unwrap(
      await api.POST('/api/sales/orders/from-quote', {
        body: { quoteId, transactionTypeId: null, customerOrderRef, customerOrderDate, deliveryPointId: null },
      }),
    );
  },
  async revisionSnapshot(type: number, id: number, revision: number): Promise<string> {
    const path = { params: { path: { id, revision } }, parseAs: 'text' as const };
    return type === DocType.quote
      ? unwrap(await api.GET('/api/sales/quotes/{id}/revisions/{revision}', path))
      : unwrap(await api.GET('/api/sales/orders/{id}/revisions/{revision}', path));
  },
  async saveOrder(body: SaveSalesOrder) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/orders', { body }))
      : unwrap(await api.PUT('/api/sales/orders/{id}', { ...byId(body.id), body }));
  },
  async deleteOrder(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async confirmOrder(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/confirm', { ...byId(id), body: { id, rowVersion } }));
  },
  async reviseOrder(id: number, reason: string, order: SaveSalesOrder) {
    return unwrap(await api.POST('/api/sales/orders/{id}/revise', { ...byId(id), body: { id, reason, order } }));
  },
  async closeLines(id: number, lineIds: number[] | null, reasonId: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/close-lines', { ...byId(id), body: { id, lineIds, reasonId, rowVersion } }));
  },
  async reopenLine(id: number, lineId: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/reopen-line', { ...byId(id), body: { id, lineId, rowVersion } }));
  },
  async cancelOrder(id: number, reasonId: number, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/cancel', { ...byId(id), body: { id, reasonId, note, rowVersion } }));
  },
  async sendOrder(id: number, channel: number, recipient: string | null) {
    return unwrap(await api.POST('/api/sales/orders/{id}/send', { ...byId(id), body: { id, channel, recipient } }));
  },
  async releaseAdvance(id: number, reason: string, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/orders/{id}/release-advance', { ...byId(id), body: { id, reason, rowVersion } }));
  },
  async decide(documentType: number, id: number, approve: boolean, comment: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/approvals/decide', { body: { documentType, id, approve, comment, rowVersion } }));
  },
  async saveRule(body: SaveApprovalRule) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/approval-rules', { body }))
      : unwrap(await api.PUT('/api/sales/approval-rules/{id}', { ...byId(body.id), body }));
  },
  async saveProforma(body: SaveProforma) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/proformas', { body }))
      : unwrap(await api.PUT('/api/sales/proformas/{id}', { ...byId(body.id), body }));
  },
  async issueProforma(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/proformas/{id}/issue', { ...byId(id), body: { id, rowVersion } }));
  },
  async sendProforma(id: number, channel: number, recipient: string | null) {
    return unwrap(await api.POST('/api/sales/proformas/{id}/send', { ...byId(id), body: { id, channel, recipient } }));
  },
  async cancelProforma(id: number, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/proformas/{id}/cancel', { ...byId(id), body: { id, note, rowVersion } }));
  },
  async unlinkPayment(id: number, paymentId: number) {
    return unwrap(await api.POST('/api/sales/proformas/{id}/payments/{paymentId}/unlink', { params: { path: { id, paymentId } } }));
  },
  async importOrders(format: number, profileId: number | null, fileName: string, content: string) {
    return unwrap(await api.POST('/api/sales/order-imports', { body: { format, profileId, fileName, content } }));
  },
  async resolveLine(importLineId: number, ignore: boolean, itemVariantId: number | null, uomId: number | null, learn: boolean) {
    return unwrap(
      await api.POST('/api/sales/order-import-lines/{id}/resolve', {
        ...byId(importLineId),
        body: { importLineId, ignore, itemVariantId, uomId, learn },
      }),
    );
  },
  async saveProfile(body: SaveImportProfile) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/order-import-profiles', { body }))
      : unwrap(await api.PUT('/api/sales/order-import-profiles/{id}', { ...byId(body.id), body }));
  },
  async saveSettings(body: SaveDocumentSettings) {
    return unwrap(await api.PUT('/api/sales/document-settings', { body }));
  },
};

// ---------- Formularul ofertei si al comenzii ----------

export interface ScheduleDraft {
  readonly requestedDate: string;
  readonly qty: string;
  readonly promisedDate: string | null;
}

/** O linie in formular: numerele raman text (format romanesc) pana la trimitere; LineNo leaga linia de cea salvata. */
export interface LineDraft {
  readonly key: number;
  readonly lineNo: number | null;
  readonly kind: number;
  readonly itemVariantId: number | null;
  readonly variantLabel: string;
  readonly itemId: number | null;
  readonly uomId: number | null;
  readonly qty: string;
  readonly description: string;
  readonly unitPrice: string;
  readonly discountPct: string;
  readonly alternativeGroup: string;
  readonly isPrincipal: boolean;
  readonly isOptional: boolean;
  readonly leadTimeText: string;
  readonly quoteLineId: number | null;
  readonly schedules: readonly ScheduleDraft[];
}

export interface DocDraft {
  readonly id: number | null;
  readonly docDate: string;
  readonly partnerId: number | null;
  readonly partnerName: string;
  readonly deliveryPointId: number | null;
  readonly reference: string;
  readonly referenceDate: string | null;
  readonly currencyCode: string;
  readonly priceListId: number | null;
  readonly paymentTermDays: string;
  readonly warehouseId: number | null;
  readonly requestedDate: string | null;
  readonly validUntil: string | null;
  readonly advancePct: string;
  readonly reservationPriority: string;
  readonly quoteKind: number;
  readonly quoteEmail: string;
  readonly tentativeReserve: boolean;
  readonly noteToCustomer: string;
  readonly noteToWarehouse: string;
  readonly internalNote: string;
  readonly lines: readonly LineDraft[];
  readonly rowVersion: string | null;
}

let nextKey = 1;
export const newKey = () => nextKey++;

export const emptyLine = (kind: number = LineKind.item): LineDraft => ({
  key: newKey(),
  lineNo: null,
  kind,
  itemVariantId: null,
  variantLabel: '',
  itemId: null,
  uomId: null,
  qty: '',
  description: '',
  unitPrice: '',
  discountPct: '',
  alternativeGroup: '',
  isPrincipal: true,
  isOptional: false,
  leadTimeText: '',
  quoteLineId: null,
  schedules: [],
});

export const newDraft = (today: string): DocDraft => ({
  id: null,
  docDate: today,
  partnerId: null,
  partnerName: '',
  deliveryPointId: null,
  reference: '',
  referenceDate: null,
  currencyCode: '',
  priceListId: null,
  paymentTermDays: '',
  warehouseId: null,
  requestedDate: null,
  validUntil: null,
  advancePct: '',
  reservationPriority: '',
  quoteKind: QuoteKind.standard,
  quoteEmail: '',
  tentativeReserve: false,
  noteToCustomer: '',
  noteToWarehouse: '',
  internalNote: '',
  lines: [emptyLine()],
  rowVersion: null,
});

const variantLabel = (code: string | null | undefined, name: string | null | undefined) => [code, name].filter((x) => x != null && x !== '').join(' · ');

export function draftOfQuote(q: QuoteDetail): DocDraft {
  const h = q.header;
  return {
    id: h.id,
    docDate: h.docDate,
    partnerId: h.partnerId,
    partnerName: h.partnerName,
    deliveryPointId: h.deliveryPointId,
    reference: h.customerRfqRef ?? '',
    referenceDate: h.customerRfqDate,
    currencyCode: h.currencyCode,
    priceListId: h.priceListId,
    paymentTermDays: numberText(h.paymentTermDays),
    warehouseId: h.warehouseId,
    requestedDate: h.requestedDate,
    validUntil: h.validUntil,
    advancePct: '',
    reservationPriority: '',
    quoteKind: h.kind,
    quoteEmail: h.quoteEmail ?? '',
    tentativeReserve: h.tentativeReserve,
    noteToCustomer: h.noteToCustomer ?? '',
    noteToWarehouse: '',
    internalNote: h.internalNote ?? '',
    rowVersion: h.rowVersion,
    lines: q.lines.map((l) => ({
      key: newKey(),
      lineNo: l.lineNo,
      kind: l.kind,
      itemVariantId: l.itemVariantId,
      variantLabel: variantLabel(l.variantCode, l.variantName),
      itemId: null,
      uomId: l.uomId,
      qty: numberText(l.qty),
      description: l.description ?? '',
      unitPrice: l.isPriceOverridden ? numberText(l.unitPrice) : '',
      discountPct: Number(l.manualDiscountPct) === 0 ? '' : numberText(l.manualDiscountPct),
      alternativeGroup: l.alternativeGroup ?? '',
      isPrincipal: l.isPrincipal,
      isOptional: l.isOptional,
      leadTimeText: l.leadTimeText ?? '',
      quoteLineId: null,
      schedules: l.schedules.map((s) => ({ requestedDate: s.requestedDate, qty: numberText(s.qty), promisedDate: null })),
    })),
  };
}

export function draftOfOrder(o: SalesOrderDetail): DocDraft {
  const h = o.header;
  return {
    id: h.id,
    docDate: h.docDate,
    partnerId: h.partnerId,
    partnerName: h.partnerName,
    deliveryPointId: h.deliveryPointId,
    reference: h.customerOrderRef ?? '',
    referenceDate: h.customerOrderDate,
    currencyCode: h.currencyCode,
    priceListId: h.priceListId,
    paymentTermDays: numberText(h.paymentTermDays),
    warehouseId: h.warehouseId,
    requestedDate: h.requestedDate,
    validUntil: null,
    advancePct: Number(h.advancePct) === 0 ? '' : numberText(h.advancePct),
    reservationPriority: numberText(h.reservationPriority),
    quoteKind: QuoteKind.standard,
    quoteEmail: '',
    tentativeReserve: false,
    noteToCustomer: h.noteToCustomer ?? '',
    noteToWarehouse: h.noteToWarehouse ?? '',
    internalNote: h.internalNote ?? '',
    rowVersion: h.rowVersion,
    lines: o.lines.map((l) => ({
      key: newKey(),
      lineNo: l.lineNo,
      kind: l.kind,
      itemVariantId: l.itemVariantId,
      variantLabel: variantLabel(l.variantCode, l.variantName),
      itemId: null,
      uomId: l.uomId,
      qty: numberText(l.qty),
      description: l.description ?? '',
      unitPrice: l.isPriceOverridden ? numberText(l.unitPrice) : '',
      discountPct: Number(l.manualDiscountPct) === 0 ? '' : numberText(l.manualDiscountPct),
      alternativeGroup: '',
      isPrincipal: true,
      isOptional: false,
      leadTimeText: '',
      quoteLineId: l.quoteLineId,
      schedules: l.schedules.map((s) => ({ requestedDate: s.requestedDate, qty: numberText(s.qty), promisedDate: s.isPromiseManual ? s.promisedDate : null })),
    })),
  };
}

/**
 * Comanda cu impartirea propusa aplicata (v3-06): livrarea `scheduleIndex` a liniei `lineNo` devine partile propuse de server
 * (cantitatile vin calculate de server; interfata doar le copiaza). Celelalte livrari si linii raman neschimbate.
 */
export function withSplit(
  d: DocDraft,
  lineNo: number,
  scheduleIndex: number,
  parts: readonly { readonly date: string; readonly qty: number | string }[],
): DocDraft {
  return {
    ...d,
    lines: d.lines.map((l) =>
      l.lineNo !== lineNo
        ? l
        : {
            ...l,
            schedules: l.schedules.flatMap((s, i) =>
              i !== scheduleIndex ? [s] : parts.map((p) => ({ requestedDate: p.date, qty: numberText(p.qty), promisedDate: null })),
            ),
          },
    ),
  };
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());
const intOrNull = (value: string) => {
  const n = optionalNumber(value);
  return n === null || Number.isNaN(n) ? null : n;
};

/** Livrarile unei linii: una singura la data ceruta din antet nu se trimite (serverul o face din antet). */
function schedulesOf(l: LineDraft) {
  return l.schedules.length === 0 ? null : l.schedules.map((s) => ({ requestedDate: s.requestedDate, qty: parseNumber(s.qty), promisedDate: s.promisedDate }));
}

export function toSaveQuote(d: DocDraft): SaveQuote {
  return {
    id: d.id,
    transactionTypeId: null,
    kind: d.quoteKind,
    docDate: d.docDate,
    partnerId: d.partnerId ?? 0,
    contactId: null,
    quoteEmail: text(d.quoteEmail),
    deliveryPointId: d.deliveryPointId,
    salesAgentId: null,
    salesChannelId: null,
    customerRfqRef: text(d.reference),
    customerRfqDate: d.referenceDate,
    rfqSource: null,
    currencyCode: text(d.currencyCode),
    priceListId: d.priceListId,
    paymentTermDays: intOrNull(d.paymentTermDays),
    paymentMethodId: null,
    shippingMethodId: null,
    incoterm: null,
    incotermPlace: null,
    warehouseId: d.warehouseId,
    requestedDate: d.requestedDate,
    validUntil: d.validUntil,
    tentativeReserve: d.tentativeReserve,
    nextFollowUpDate: null,
    noteToCustomer: text(d.noteToCustomer),
    internalNote: text(d.internalNote),
    rowVersion: d.rowVersion,
    lines: d.lines.map((l) => ({
      lineNo: l.lineNo,
      kind: l.kind,
      itemVariantId: l.kind === LineKind.item ? l.itemVariantId : null,
      uomId: l.kind === LineKind.item ? l.uomId : null,
      qty: l.kind === LineKind.item ? decimalOf(parseNumber(l.qty)) : null,
      description: text(l.description),
      alternativeGroup: text(l.alternativeGroup)?.toUpperCase() ?? null,
      isPrincipal: l.alternativeGroup.trim() === '' ? true : l.isPrincipal,
      isOptional: l.isOptional,
      unitPrice: decimalOrNull(optionalNumber(l.unitPrice)),
      manualDiscountPct: decimalOf(optionalNumber(l.discountPct) ?? 0),
      leadTimeText: text(l.leadTimeText),
      schedules: schedulesOf(l)?.map((s) => ({ requestedDate: s.requestedDate, qty: decimalOf(s.qty) })) ?? null,
    })),
  };
}

export function toSaveOrder(d: DocDraft): SaveSalesOrder {
  return {
    id: d.id,
    transactionTypeId: null,
    docDate: d.docDate,
    partnerId: d.partnerId ?? 0,
    deliveryPointId: d.deliveryPointId,
    salesAgentId: null,
    salesChannelId: null,
    customerOrderRef: text(d.reference),
    customerOrderDate: d.referenceDate,
    currencyCode: text(d.currencyCode),
    priceListId: d.priceListId,
    paymentTermDays: intOrNull(d.paymentTermDays),
    paymentMethodId: null,
    shippingMethodId: null,
    incoterm: null,
    incotermPlace: null,
    warehouseId: d.warehouseId,
    requestedDate: d.requestedDate,
    allowPartialDelivery: null,
    reservationPriority: intOrNull(d.reservationPriority),
    advancePct: decimalOrNull(optionalNumber(d.advancePct)),
    noteToCustomer: text(d.noteToCustomer),
    noteToWarehouse: text(d.noteToWarehouse),
    internalNote: text(d.internalNote),
    rowVersion: d.rowVersion,
    lines: d.lines.map((l) => ({
      lineNo: l.lineNo,
      kind: l.kind,
      itemVariantId: l.kind === LineKind.item ? l.itemVariantId : null,
      uomId: l.kind === LineKind.item ? l.uomId : null,
      qty: l.kind === LineKind.item ? decimalOf(parseNumber(l.qty)) : null,
      description: text(l.description),
      unitPrice: decimalOrNull(optionalNumber(l.unitPrice)),
      manualDiscountPct: decimalOf(optionalNumber(l.discountPct) ?? 0),
      warehouseId: null,
      minShelfLifeDays: null,
      quoteLineId: l.quoteLineId,
      schedules: schedulesOf(l)?.map((s) => ({ ...s, qty: decimalOf(s.qty) })) ?? null,
    })),
  };
}

export type LineErrors = Partial<Record<'item' | 'qty' | 'unitPrice' | 'discountPct' | 'description' | 'schedules', true>>;

export interface DraftErrors {
  readonly partner?: true;
  readonly lines?: true;
  readonly paymentTermDays?: true;
  readonly advancePct?: true;
  readonly byLine: ReadonlyMap<number, LineErrors>;
}

const badNumber = (value: string, { required = false, max }: { required?: boolean; max?: number } = {}) => {
  if (value.trim() === '') return required;
  const n = parseNumber(value);
  return Number.isNaN(n) || n < 0 || (max !== undefined && n > max);
};

/** Transele acopera exact cantitatea liniei (numere deja verificate). */
const sameTotal = (schedules: readonly { qty: string }[], qty: string) =>
  !Number.isNaN(parseNumber(qty)) && compareDecimals(addDecimals(...schedules.map((s) => decimalOf(parseNumber(s.qty)))), decimalOf(parseNumber(qty))) === 0;

/** Validarea din formular (aceleasi reguli simple ca pe server); intervalele de afaceri si preturile le verifica serverul. */
export function validateDraft(d: DocDraft): DraftErrors {
  const byLine = new Map<number, LineErrors>();
  for (const l of d.lines) {
    const e: LineErrors = {};
    if (l.kind === LineKind.item) {
      if (l.itemVariantId === null) e.item = true;
      if (badNumber(l.qty, { required: true }) || parseNumber(l.qty) === 0) e.qty = true;
      if (badNumber(l.unitPrice)) e.unitPrice = true;
      if (badNumber(l.discountPct, { max: 100 })) e.discountPct = true;
      if (
        l.schedules.length > 0 &&
        (l.schedules.some((s) => s.requestedDate === '' || badNumber(s.qty, { required: true })) || !sameTotal(l.schedules, l.qty))
      ) {
        e.schedules = true;
      }
    } else if (l.description.trim() === '') {
      e.description = true;
    }
    if (Object.keys(e).length > 0) byLine.set(l.key, e);
  }
  return {
    ...(d.partnerId === null ? { partner: true as const } : {}),
    ...(d.lines.length === 0 ? { lines: true as const } : {}),
    ...(badNumber(d.paymentTermDays) || !Number.isInteger(parseNumber(d.paymentTermDays || '0')) ? { paymentTermDays: true as const } : {}),
    ...(badNumber(d.advancePct, { max: 100 }) ? { advancePct: true as const } : {}),
    byLine,
  };
}

export const draftHasErrors = (e: DraftErrors) =>
  e.partner === true || e.lines === true || e.paymentTermDays === true || e.advancePct === true || e.byLine.size > 0;

// ---------- Semnele comenzii, vederile listelor ----------

export type OrderSign = 'credit' | 'advance' | 'approval' | 'late' | 'risk' | 'reserved' | 'pending';

/** Semnele unei comenzi in lista (v3-04): creditul, avansul, aprobarea si acoperirea din orizont. */
export function orderSigns(
  r: Pick<SalesOrderRow, 'status' | 'creditHold' | 'advanceHold' | 'approvalHold' | 'isFullyReserved'> & Partial<Pick<SalesOrderRow, 'atRisk' | 'isLate'>>,
): OrderSign[] {
  const signs: OrderSign[] = [];
  if (r.status === OrderStatus.pending || r.approvalHold) signs.push('approval');
  if (r.creditHold) signs.push('credit');
  if (r.advanceHold) signs.push('advance');
  if (r.isLate === true) signs.push('late');
  else if (r.atRisk === true) signs.push('risk');
  if (r.status === OrderStatus.confirmed) signs.push(r.isFullyReserved ? 'reserved' : 'pending');
  return signs;
}

export const ORDER_VIEWS = ['open', 'atRisk', 'late', 'drafts', 'toApprove', 'holds', 'closed', 'all'] as const;
export type OrderViewKey = (typeof ORDER_VIEWS)[number];
/** Vederile cu contor, cu numerele serverului (SalesOrderCounter). */
export const OrderCounter = { open: 1, atRisk: 2, late: 3, drafts: 4, toApprove: 5, holds: 6 } as const;

export function orderViewFilter(view: OrderViewKey): Pick<OrderFilter, 'status' | 'onlyHolds' | 'attention'> {
  switch (view) {
    case 'open':
      return { status: OrderStatus.confirmed };
    case 'atRisk':
      return { status: OrderStatus.confirmed, attention: 1 };
    case 'late':
      return { status: OrderStatus.confirmed, attention: 2 };
    case 'drafts':
      return { status: OrderStatus.draft };
    case 'toApprove':
      return { status: OrderStatus.pending };
    case 'holds':
      return { onlyHolds: true };
    case 'closed':
      return { status: OrderStatus.closed };
    default:
      return {};
  }
}

export const QUOTE_VIEWS = ['all', 'drafts', 'toApprove', 'sent', 'expiring', 'unanswered', 'accepted', 'lost'] as const;
export type QuoteViewKey = (typeof QUOTE_VIEWS)[number];
/** Vederile cu contor, cu numerele serverului (QuoteCounter). */
export const QuoteCounter = { toApprove: 1, expiring: 2, unanswered: 3 } as const;

export function quoteViewFilter(view: QuoteViewKey): Pick<QuoteFilter, 'status' | 'expiringSoon' | 'unanswered'> {
  switch (view) {
    case 'drafts':
      return { status: QuoteStatus.draft };
    case 'toApprove':
      return { status: QuoteStatus.pending };
    case 'sent':
      return { status: QuoteStatus.sent };
    case 'expiring':
      return { expiringSoon: true };
    case 'unanswered':
      return { unanswered: true };
    case 'accepted':
      return { status: QuoteStatus.accepted };
    case 'lost':
      return { status: QuoteStatus.lost };
    default:
      return {};
  }
}

// ---------- Acceptarea ofertei (v3-03) ----------

export interface AcceptRow {
  readonly lineId: number;
  readonly group: string | null;
  readonly accepted: boolean;
  readonly qty: string;
}

/** Propunerea de acceptare: liniile principale fara optionale, cu cantitatea ofertata. */
export function acceptRowsOf(lines: readonly QuoteLine[]): AcceptRow[] {
  return lines
    .filter((l) => l.kind === LineKind.item)
    .map((l) => ({
      lineId: l.id,
      group: l.alternativeGroup,
      accepted: l.isAccepted ?? (l.isPrincipal && !l.isOptional),
      qty: numberText(l.acceptedQty ?? l.qty),
    }));
}

/** Bifarea unei alternative scoate celelalte linii ale grupului (o singura alternativa pe grup, 52217). */
export function toggleAccept(rows: readonly AcceptRow[], lineId: number, accepted: boolean): AcceptRow[] {
  const group = rows.find((r) => r.lineId === lineId)?.group ?? null;
  return rows.map((r) => {
    if (r.lineId === lineId) return { ...r, accepted };
    if (accepted && group !== null && r.group === group) return { ...r, accepted: false };
    return r;
  });
}

// ---------- Compararea reviziilor (v3-09) ----------

export interface FieldChange {
  readonly field: string;
  readonly before: unknown;
  readonly after: unknown;
}

export interface LineChange {
  readonly lineNo: number;
  readonly kind: 'added' | 'removed' | 'changed';
  readonly fields: readonly FieldChange[];
}

export interface RevisionDiff {
  readonly header: readonly FieldChange[];
  readonly lines: readonly LineChange[];
}

type Snapshot = Record<string, unknown> & { Lines?: Record<string, unknown>[] | null };

const HEADER_FIELDS = [
  'DocDate',
  'CustomerOrderRef',
  'CurrencyCode',
  'PriceListId',
  'PaymentTermDays',
  'WarehouseId',
  'DeliveryPointId',
  'RequestedDate',
  'ValidUntil',
  'AdvancePct',
  'ReservationPriority',
  'NetAmount',
  'TotalAmount',
  'NoteToCustomer',
  'NoteToWarehouse',
];
const LINE_FIELDS = ['ItemVariantId', 'Qty', 'Description', 'UnitPrice', 'ManualDiscountPct', 'NetAmount', 'AlternativeGroup', 'IsOptional', 'Schedules'];

const same = (a: unknown, b: unknown) => JSON.stringify(a ?? null) === JSON.stringify(b ?? null);

/** Schedules: doar data ceruta si cantitatea (Id-urile si cantitatea de baza nu conteaza in comparatie). */
const normalizeLineField = (field: string, value: unknown): unknown =>
  field === 'Schedules' && Array.isArray(value)
    ? (value as Record<string, unknown>[]).map((s) => `${String(s.RequestedDate)} × ${String(s.Qty)}`).join(', ')
    : value;

/** Diferentele dintre doua versiuni (instantaneele JSON ale serverului sau versiunea curenta in aceeasi forma). */
export function diffSnapshots(before: Snapshot, after: Snapshot): RevisionDiff {
  const header = HEADER_FIELDS.filter((f) => (f in before || f in after) && !same(before[f], after[f])).map((field) => ({
    field,
    before: before[field] ?? null,
    after: after[field] ?? null,
  }));
  const oldLines = new Map((before.Lines ?? []).map((l) => [Number(l.LineNo), l]));
  const newLines = new Map((after.Lines ?? []).map((l) => [Number(l.LineNo), l]));
  const lineNos = [...new Set([...oldLines.keys(), ...newLines.keys()])].sort((a, b) => a - b);
  const lines: LineChange[] = [];
  for (const lineNo of lineNos) {
    const o = oldLines.get(lineNo);
    const n = newLines.get(lineNo);
    if (o === undefined) lines.push({ lineNo, kind: 'added', fields: [] });
    else if (n === undefined) lines.push({ lineNo, kind: 'removed', fields: [] });
    else {
      const fields = LINE_FIELDS.map((field) => ({ field, before: normalizeLineField(field, o[field]), after: normalizeLineField(field, n[field]) })).filter(
        (c) => !same(c.before, c.after),
      );
      if (fields.length > 0) lines.push({ lineNo, kind: 'changed', fields });
    }
  }
  return { header, lines };
}

/** Versiunea curenta a documentului in forma instantaneului (numele campurilor ca pe server). */
export function snapshotOfQuote(q: QuoteDetail): Snapshot {
  const h = q.header;
  return {
    DocDate: h.docDate,
    CurrencyCode: h.currencyCode,
    PriceListId: h.priceListId,
    PaymentTermDays: h.paymentTermDays,
    WarehouseId: h.warehouseId,
    DeliveryPointId: h.deliveryPointId,
    RequestedDate: h.requestedDate,
    ValidUntil: h.validUntil,
    NetAmount: h.netAmount,
    TotalAmount: h.totalAmount,
    NoteToCustomer: h.noteToCustomer,
    Lines: q.lines.map((l) => ({
      LineNo: l.lineNo,
      ItemVariantId: l.itemVariantId,
      Qty: l.qty,
      Description: l.description,
      UnitPrice: l.unitPrice,
      ManualDiscountPct: l.manualDiscountPct,
      NetAmount: l.netAmount,
      AlternativeGroup: l.alternativeGroup,
      IsOptional: l.isOptional,
      Schedules: l.schedules.map((s) => ({ RequestedDate: s.requestedDate, Qty: s.qty })),
    })),
  };
}

export function snapshotOfOrder(o: SalesOrderDetail): Snapshot {
  const h = o.header;
  return {
    DocDate: h.docDate,
    CustomerOrderRef: h.customerOrderRef,
    CurrencyCode: h.currencyCode,
    PriceListId: h.priceListId,
    PaymentTermDays: h.paymentTermDays,
    WarehouseId: h.warehouseId,
    DeliveryPointId: h.deliveryPointId,
    RequestedDate: h.requestedDate,
    AdvancePct: h.advancePct,
    ReservationPriority: h.reservationPriority,
    NetAmount: h.netAmount,
    TotalAmount: h.totalAmount,
    NoteToCustomer: h.noteToCustomer,
    NoteToWarehouse: h.noteToWarehouse,
    Lines: o.lines.map((l) => ({
      LineNo: l.lineNo,
      ItemVariantId: l.itemVariantId,
      Qty: l.qty,
      Description: l.description,
      UnitPrice: l.unitPrice,
      ManualDiscountPct: l.manualDiscountPct,
      NetAmount: l.netAmount,
      Schedules: l.schedules.map((s) => ({ RequestedDate: s.requestedDate, Qty: s.qty })),
    })),
  };
}

/** Instantaneul JSON al serverului, cu numerele ca numere (SQL le scrie ca numere zecimale). */
export function parseSnapshot(json: string): Snapshot {
  const value: unknown = JSON.parse(json);
  return typeof value === 'object' && value !== null ? (value as Snapshot) : {};
}
