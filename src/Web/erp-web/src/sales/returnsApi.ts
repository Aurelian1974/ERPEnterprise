import { usePreview } from '../components/usePreview';
import { compareDecimals, decimalOf } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { parseNumber } from './salesApi';

// Vanzari V6 (02.03): retururile de la clienti, notele de credit (storno, retur, reduceri), aprobarea lor si setarile (ecranele v6-01…v6-08).

type S = components['schemas'];
export type ReturnRow = S['CustomerReturnRow'];
export type ReturnDetail = S['CustomerReturnDetail'];
export type ReturnHeader = S['CustomerReturnHeaderDto'];
export type ReturnLine = S['CustomerReturnLineDto'];
export type SaveReturn = S['SaveReturn'];
export type ReturnPolicy = S['ReturnPolicyDto'];
export type SaveReturnPolicy = S['SaveReturnPolicy'];
export type ReturnSettings = S['ReturnSettingsDto'];
export type SaveReturnSettings = S['SaveReturnSettings'];
export type PriceDifferenceInput = S['PriceDifferenceInput'];
export type CreateValueCredit = S['CreateValueCredit'];

/** Valorile enumerarilor de pe server (aceleasi numere). */
export const ReturnStatus = { draft: 1, approved: 2, received: 3, closed: 4, verified: 5, cancelled: 9 } as const;
export const Disposition = { restock: 1, scrap: 2, toSupplier: 3, repair: 4, pending: 5 } as const;
export const CreditKind = { fullReversal: 1, partialReversal: 2, fromReturn: 3, priceDifference: 4, rebate: 5, valueDiscount: 6, deposit: 7 } as const;
export const CreditApproval = { pending: 1, approved: 2, rejected: 3 } as const;
/** Motivele din nomenclator: 3 retur, 4 storno. */
export const ReasonKind = { customerReturn: 3, reversal: 4 } as const;

export const RETURN_STATUSES = [1, 2, 3, 5, 4, 9] as const;
export const DISPOSITIONS = [1, 2, 3, 4] as const;
export const CREDIT_KINDS = [1, 2, 3, 4, 5, 6] as const;

const pill = (tone: string) => `pill ${tone}`.trim();
export const RETURN_PILL: Record<number, string> = { 1: pill(''), 2: pill('info'), 3: pill('warn'), 4: pill('ok'), 5: pill('info'), 9: pill('off') };
export const APPROVAL_PILL: Record<number, string> = { 1: pill('warn'), 2: pill('ok'), 3: pill('bad') };

export const returnStatusKey = (s: number) => `sales.ret.status.${s}` as TextKey;
export const dispositionKey = (d: number) => `sales.ret.disposition.${d}` as TextKey;
export const creditKindKey = (k: number) => `sales.cn.kind.${k}` as TextKey;
export const creditApprovalKey = (s: number) => `sales.cn.approval.${s}` as TextKey;

export interface ReturnFilter {
  readonly status?: number;
  readonly partnerId?: number;
  readonly search?: string;
  readonly pending?: boolean;
}

export interface CreditFilter {
  readonly status?: number;
  readonly approval?: number;
  readonly search?: string;
}

export const returnKeys = {
  list: (filter: ReturnFilter) => ['sales', 'docs', 'returns', filter] as const,
  one: (id: number) => ['sales', 'docs', 'return', id] as const,
  policies: ['sales', 'docs', 'return-policies'] as const,
  settings: ['sales', 'docs', 'return-settings'] as const,
  credits: (filter: CreditFilter) => ['sales', 'docs', 'credit-notes', filter] as const,
  priceDifference: (invoiceId: number) => ['sales', 'docs', 'price-difference', invoiceId] as const,
  creditRules: ['sales', 'docs', 'approval-rules', 3] as const,
};

function query<T extends object>(filter: T): Partial<T> {
  return Object.fromEntries(Object.entries(filter).filter(([, v]) => v !== undefined && v !== '' && v !== false)) as Partial<T>;
}

const byId = (id: number) => ({ params: { path: { id } } });

/** Valoarea notei pentru diferentele completate (negativa), calculata de server ca la creare; null = nimic valid de estimat. */
export function usePriceDifferencePreview(invoiceId: number, lines: readonly { invoiceLineId: number; priceDifference: string }[] | null) {
  return usePreview(
    returnKeys.priceDifference(invoiceId),
    lines === null ? null : { invoiceId, lines: lines.map((l) => ({ ...l, qtyBase: null })) },
    async (body, signal) => unwrap(await api.POST('/api/sales/invoices/{id}/price-difference/preview', { ...byId(invoiceId), body, signal })),
  )?.netAmount;
}

export function useReturns(filter: ReturnFilter) {
  return useQuery({
    queryKey: returnKeys.list(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/returns', { params: { query: query(filter) }, signal })),
  });
}

export function useReturn(id: number | undefined) {
  return useQuery({
    queryKey: returnKeys.one(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/returns/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useReturnPolicies() {
  return useQuery({ queryKey: returnKeys.policies, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/return-policies', { signal })) });
}

export function useReturnSettings() {
  return useQuery({ queryKey: returnKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/return-settings', { signal })) });
}

/** Notele de credit: facturile cu IsReversal, dupa stare si dupa starea aprobarii. */
export function useCreditNotes(filter: CreditFilter) {
  return useQuery({
    queryKey: returnKeys.credits(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/invoices', { params: { query: { ...query(filter), credit: true } }, signal })),
  });
}

/** Plafoanele de aprobare ale notelor de credit (regulile de tip 3). */
export function useCreditApprovalRules() {
  return useQuery({
    queryKey: returnKeys.creditRules,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/approval-rules', { params: { query: { kind: 3 } }, signal })),
  });
}

export const returnsApi = {
  async save(body: SaveReturn) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/returns', { body }))
      : unwrap(await api.PUT('/api/sales/returns/{id}', { ...byId(body.id), body }));
  },
  async approve(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/returns/{id}/approve', { ...byId(id), body: { id, rowVersion } }));
  },
  async cancel(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/returns/{id}/cancel', { ...byId(id), body: { id, rowVersion } }));
  },
  async receive(id: number, lines: readonly { lineId: number; qtyReceived: number }[] | null, rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/returns/{id}/receive', {
        ...byId(id),
        body: { id, lines: lines === null ? null : lines.map((l) => ({ ...l, qtyReceived: decimalOf(l.qtyReceived) })), rowVersion },
      }),
    );
  },
  async decide(id: number, lines: readonly { lineId: number; disposition: number; note: string | null }[], rowVersion: string) {
    return unwrap(
      await api.POST('/api/sales/returns/{id}/disposition', {
        ...byId(id),
        body: { id, lines: lines.map((l) => ({ ...l, disposition: l.disposition })), rowVersion },
      }),
    );
  },
  async creditNote(id: number) {
    return unwrap(await api.POST('/api/sales/returns/{id}/credit-note', { ...byId(id), body: { returnId: id } }));
  },
  async savePolicy(body: SaveReturnPolicy) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/return-policies', { body }))
      : unwrap(await api.PUT('/api/sales/return-policies/{id}', { ...byId(body.id), body }));
  },
  async saveSettings(body: SaveReturnSettings) {
    return unwrap(await api.PUT('/api/sales/return-settings', { body }));
  },
  async reverse(invoiceId: number, reasonId: number, reasonNote: string | null, lines: readonly { invoiceLineId: number; qtyBase: number }[] | null = null) {
    return unwrap(
      await api.POST('/api/sales/invoices/{id}/reversal', {
        ...byId(invoiceId),
        body: { invoiceId, reasonId, reasonNote, lines: lines === null ? null : lines.map((l) => ({ ...l, qtyBase: decimalOf(l.qtyBase) })) },
      }),
    );
  },
  async reverseAndReinvoice(invoiceId: number, reasonId: number, reasonNote: string | null) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/reverse-and-reinvoice', { ...byId(invoiceId), body: { invoiceId, reasonId, reasonNote } }));
  },
  async reinvoice(invoiceId: number) {
    return unwrap(await api.POST('/api/sales/invoices/{id}/reinvoice', byId(invoiceId)));
  },
  async priceDifference(invoiceId: number, reasonId: number, reasonNote: string | null, lines: readonly PriceDifferenceInput[]) {
    return unwrap(
      await api.POST('/api/sales/invoices/{id}/price-difference', { ...byId(invoiceId), body: { invoiceId, reasonId, reasonNote, lines: [...lines] } }),
    );
  },
  async valueCredit(body: CreateValueCredit) {
    return unwrap(await api.POST('/api/sales/credit-notes/value', { body }));
  },
  async submitForApproval(id: number, comment: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/credit-notes/{id}/submit', { ...byId(id), body: { id, comment, rowVersion } }));
  },
  async decideApproval(id: number, approve: boolean, comment: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/credit-notes/{id}/decide', { ...byId(id), body: { id, approve, comment, rowVersion } }));
  },
};

/** Ce se poate face cu un retur, dupa stare: ciorna si returul autorizat se primesc, cel receptionat asteapta deciziile, cel verificat nota de credit. */
export function returnActions(h: Pick<ReturnHeader, 'status' | 'creditNoteId'>, lines: readonly Pick<ReturnLine, 'creditQty'>[]) {
  const open = h.status === ReturnStatus.draft || h.status === ReturnStatus.approved;
  return {
    approve: h.status === ReturnStatus.draft,
    receive: open,
    cancel: open,
    decide: h.status === ReturnStatus.received,
    credit: h.status === ReturnStatus.verified && h.creditNoteId == null && lines.some((l) => Number(l.creditQty) > 0),
  };
}

/** Ce se poate face cu o factura sau cu o nota de credit in privinta stornarii si a aprobarii. */
export function creditActions(h: { status: number; isReversal?: boolean; approvalStatus?: number | null; invoiceKind?: number }) {
  const note = h.isReversal === true;
  const draft = h.status === 1;
  const issued = h.status === 3 || h.status === 4;
  return {
    reverse: !note && issued,
    priceDifference: !note && issued,
    reinvoice: !note && h.status === 8,
    submit: note && draft && (h.approvalStatus == null || h.approvalStatus === CreditApproval.rejected),
    decide: note && draft && h.approvalStatus === CreditApproval.pending,
  };
}

/** Facturile initiale ale unei note de credit: cea din antet (storno), altfel cele de pe linii (diferenta de pret, retur), fara dubluri. */
export function creditOriginals(invoice: {
  header: { reversedInvoiceId?: number | null; reversedInvoiceNumber?: string | null };
  lines: readonly { originalInvoiceId?: number | null; originalInvoiceNumber?: string | null }[];
}): { id: number; number: string | null }[] {
  const found = new Map<number, string | null>();
  if (invoice.header.reversedInvoiceId != null) found.set(invoice.header.reversedInvoiceId, invoice.header.reversedInvoiceNumber ?? null);
  for (const l of invoice.lines) {
    if (l.originalInvoiceId != null && !found.has(l.originalInvoiceId)) found.set(l.originalInvoiceId, l.originalInvoiceNumber ?? null);
  }
  return [...found].map(([id, number]) => ({ id, number }));
}

export interface ReturnLineDraft {
  readonly lineId: number;
  readonly qty: string;
  readonly max: string;
}

/** Liniile alese ale unui retur din aviz: cantitate pozitiva, cel mult ce a ramas de returnat; macar o linie. */
export function returnLineErrors(lines: readonly ReturnLineDraft[]) {
  const chosen = lines.filter((l) => l.qty.trim() !== '');
  const bad = chosen
    .filter((l) => {
      const v = parseNumber(l.qty);
      return Number.isNaN(v) || v <= 0 || compareDecimals(decimalOf(v), l.max) > 0;
    })
    .map((l) => l.lineId);
  return { none: chosen.length === 0, bad };
}

/** Diferenta de pret pe o linie: pozitiva si mai mica decat pretul facturat. */
export function priceDifferenceError(text: string, unitPrice: number) {
  if (text.trim() === '') return false;
  const v = parseNumber(text);
  return Number.isNaN(v) || v <= 0 || v >= unitPrice;
}

/** Erorile politicii de retur: cod si nume, 1–3650 zile, valabilitatea autorizarii 1–365, taxa 0–100 %. */
export function policyErrors(p: { code: string; name: string; maxDays: string; approvalValidDays: string; restockingFeePct: string }) {
  const days = Number(p.maxDays);
  const valid = Number(p.approvalValidDays);
  const fee = parseNumber(p.restockingFeePct);
  return {
    code: p.code.trim() === '',
    name: p.name.trim() === '',
    maxDays: !Number.isInteger(days) || days < 1 || days > 3650,
    approvalValidDays: !Number.isInteger(valid) || valid < 1 || valid > 365,
    restockingFeePct: Number.isNaN(fee) || fee < 0 || fee > 100,
  };
}

/** Erorile setarilor: fereastra SGR 1–3650 zile, ziua deconturilor 1–28. */
export function returnSettingsErrors(x: { sgrDays: string; rebateDay: string }) {
  const sgr = Number(x.sgrDays);
  const day = Number(x.rebateDay);
  return { sgrDays: !Number.isInteger(sgr) || sgr < 1 || sgr > 3650, rebateDay: !Number.isInteger(day) || day < 1 || day > 28 };
}
