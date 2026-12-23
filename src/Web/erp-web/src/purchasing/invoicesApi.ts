import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import { PAGE_SIZE } from '../partners/partnerApi';

export type InvoiceRow = components['schemas']['SupplierInvoiceRow'];
export type InvoiceDetail = components['schemas']['SupplierInvoiceDetail'];
export type InvoiceLine = components['schemas']['SupplierInvoiceLineDto'];
export type InvoiceMatch = components['schemas']['InvoiceMatchDto'];
export type InboxRow = components['schemas']['InboxItemRow'];
export type InboxDetail = components['schemas']['InboxItemDetail'];

/** Starea facturii de furnizor (A5 3.4). */
export const InvoiceStatus = { draft: 1, inApproval: 2, validated: 3, reversed: 4, cancelled: 9 } as const;
export const INVOICE_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.invoice.status.1',
  2: 'purch.invoice.status.2',
  3: 'purch.invoice.status.3',
  4: 'purch.invoice.status.4',
  9: 'purch.invoice.status.9',
};
export const INVOICE_STATUS_PILL: Record<number, string> = { 1: 'pill warn', 2: 'pill info', 3: 'pill ok', 4: 'pill off', 9: 'pill bad' };
/** Felul documentului: factură, avans, notă de credit. */
/** Felul liniei (A5 regula 3, A6 4.3); doar liniile de serviciu (2, 3, 6) își schimbă felul în ciornă. */
export const LINE_KIND_LABEL: Record<number, TextKey> = {
  1: 'purch.invoice.lineKind.1',
  2: 'purch.invoice.lineKind.2',
  3: 'purch.invoice.lineKind.3',
  4: 'purch.invoice.lineKind.4',
  5: 'purch.invoice.lineKind.5',
  6: 'purch.invoice.lineKind.6',
};
export const SERVICE_LINE_KINDS = [2, 3, 6] as const;

export const INVOICE_KIND_LABEL: Record<number, TextKey> = { 1: 'purch.invoice.kind.1', 2: 'purch.invoice.kind.2', 3: 'purch.invoice.kind.3' };
/** Motivul blocării la plată (A5 3.2). */
export const BLOCK_REASON_LABEL: Record<number, TextKey> = {
  1: 'purch.invoice.block.1',
  2: 'purch.invoice.block.2',
  3: 'purch.invoice.block.3',
  4: 'purch.invoice.block.4',
};
/** Rezultatul potrivirii pe linie (A5 3.3). */
export const MATCH_RESULT_LABEL: Record<number, TextKey> = {
  1: 'purch.invoice.match.1',
  2: 'purch.invoice.match.2',
  3: 'purch.invoice.match.3',
  4: 'purch.invoice.match.4',
  5: 'purch.invoice.match.5',
  6: 'purch.invoice.match.6',
};
export const MATCH_DECISION_LABEL: Record<number, TextKey> = { 1: 'purch.invoice.decision.1', 2: 'purch.invoice.decision.2', 3: 'purch.invoice.decision.3' };
/** Starea elementului din inbox (A5 3.1). */
export const INBOX_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.inbox.status.1',
  2: 'purch.inbox.status.2',
  3: 'purch.inbox.status.3',
  4: 'purch.inbox.status.4',
  8: 'purch.inbox.status.8',
  9: 'purch.inbox.status.9',
};
export const INBOX_STATUS_PILL: Record<number, string> = { 1: 'pill warn', 2: 'pill info', 3: 'pill ok', 4: 'pill off', 8: 'pill off', 9: 'pill bad' };

/** Diferențele peste toleranță: cantitate sau preț (cele care cer o decizie). */
export function needsDecision(match: InvoiceMatch): boolean {
  return (match.result === 3 || match.result === 4) && (match.decision === null || match.decision === undefined);
}

/** Numărul nostru sau, în ciornă, numărul furnizorului. */
export function invoiceLabel(number: string | null | undefined, supplierDocNo: string): string {
  return number ?? supplierDocNo;
}

export const invoiceKeys = {
  all: ['purchasing', 'invoices'] as const,
  list: (criteria: InvoiceCriteria) =>
    ['purchasing', 'invoices', 'list', criteria.status ?? 0, criteria.blockedOnly, criteria.search.trim(), criteria.page] as const,
  detail: (id: number) => ['purchasing', 'invoices', 'detail', id] as const,
  inbox: (status: number | undefined) => ['purchasing', 'invoices', 'inbox', status ?? 0] as const,
  inboxItem: (id: number) => ['purchasing', 'invoices', 'inbox-item', id] as const,
};

/** Registrul facturilor (a5-05): starea, „blocate la plată”, textul căutat și pagina (de la 1), toate aplicate pe server. */
export interface InvoiceCriteria {
  readonly status: number | undefined;
  readonly blockedOnly: boolean;
  readonly search: string;
  readonly page: number;
}

export const invoiceQuery = (criteria: InvoiceCriteria) => ({
  ...(criteria.status === undefined ? {} : { Status: criteria.status }),
  ...(criteria.blockedOnly ? { BlockedOnly: true } : {}),
  ...(criteria.search.trim() === '' ? {} : { Search: criteria.search.trim() }),
  Skip: (criteria.page - 1) * PAGE_SIZE,
  Take: PAGE_SIZE,
});

/** Ultima pagină care mai are rânduri pentru un total dat (cel puțin prima). */
export const lastPage = (total: number) => Math.max(1, Math.ceil(total / PAGE_SIZE));

export function useInvoices(criteria: InvoiceCriteria) {
  return useQuery({
    queryKey: invoiceKeys.list(criteria),
    // Pagina anterioară rămâne afișată cât se încarcă următoarea (UI-12).
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/invoices/register', { params: { query: invoiceQuery(criteria) }, signal })),
  });
}

export function useInvoice(id: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/invoices/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useInbox(status?: number) {
  return useQuery({
    queryKey: invoiceKeys.inbox(status),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/inbox', { params: { query: status === undefined ? {} : { Status: status } }, signal })),
  });
}

export function useInboxItem(id: number | undefined) {
  return useQuery({
    queryKey: invoiceKeys.inboxItem(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/inbox/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Conținutul unui fișier încărcat, în base64 (XML-ul facturii sau arhiva ZIP din SPV). */
export async function fileToBase64(file: Blob): Promise<string> {
  const bytes = new Uint8Array(await file.arrayBuffer());
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

export const invoiceApi = {
  async importFile(fileName: string, contentBase64: string) {
    return unwrap(await api.POST('/api/purchasing/inbox/import', { body: { fileName, contentBase64 } }));
  },
  async registerInbox(id: number) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/register', { params: { path: { id } } }));
  },
  async refreshInbox(id: number) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/refresh', { params: { path: { id } } }));
  },
  async ignoreInbox(id: number, reason: string, reject: boolean) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/ignore', { params: { path: { id } }, body: { id, reason: reason.trim(), reject } }));
  },
  async setLineKind(invoiceId: number, lineId: number, lineKind: number) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/{id}/lines/{lineId}/kind', {
        params: { path: { id: invoiceId, lineId } },
        body: { invoiceId, lineId, lineKind },
      }),
    );
  },
  async validate(id: number) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/validate', { params: { path: { id } } }));
  },
  async cancel(id: number) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/cancel', { params: { path: { id } } }));
  },
  async submit(id: number) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/submit', { params: { path: { id } } }));
  },
  async withdraw(id: number) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/withdraw', { params: { path: { id } } }));
  },
  async approve(id: number, decision: number, comment: string | null) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/approval', { params: { path: { id } }, body: { id, decision, comment } }));
  },
  async decide(id: number, matchId: number, decision: number, reason: string | null) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/{id}/matches/{matchId}/decide', {
        params: { path: { id, matchId } },
        body: { invoiceId: id, matchId, decision, reason },
      }),
    );
  },
  async setBlock(id: number, blocked: boolean) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/payment-block', { params: { path: { id } }, body: { id, blocked } }));
  },
  async reverse(id: number, reason: string) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/reverse', { params: { path: { id } }, body: { id, reason: reason.trim() } }));
  },
};
