import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import { pagedQuery } from '../components/useListPage';
import { PAGE_SIZE } from '../partners/partnerApi';
import { typedDecimal } from '../format/typedNumber';
import { parseDecimal } from './purchasingApi';

export type InvoiceRow = components['schemas']['SupplierInvoiceRow'];
export type InvoiceDetail = components['schemas']['SupplierInvoiceDetail'];
export type InvoiceLine = components['schemas']['SupplierInvoiceLineDto'];
export type InvoiceMatch = components['schemas']['InvoiceMatchDto'];
export type InvoiceReceiptInput = components['schemas']['InvoiceReceiptInput'];
export type SaveInvoice = components['schemas']['SaveSupplierInvoice'];
export type PreviewInvoice = components['schemas']['PreviewSupplierInvoice'];
export type InvoicePreview = components['schemas']['InvoicePreview'];
export type InboxRow = components['schemas']['InboxItemRow'];
export type InboxDetail = components['schemas']['InboxItemDetail'];
export type InboxLine = components['schemas']['InboxLineDto'];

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

/**
 * Motivul notei de credit din factură (A5 4.11): „facturat în plus” sau „se refacturează” (numai linii întregi) pe liniile cu NIR; „reducere de preț” scade
 * valoarea liniilor de marfă recepționate sau de imobilizare nepreluate în registru, fără cantitate.
 */
export const CreditReason = { overInvoiced: 1, toBeReinvoiced: 2, priceRebate: 3 } as const;
export const CREDIT_REASON_LABEL: Record<number, TextKey> = {
  1: 'purch.invoice.credit.reason.1',
  2: 'purch.invoice.credit.reason.2',
  3: 'purch.invoice.credit.reason.3',
};

/** Linia de factură venită dintr-o linie de NIR: pe ea nota de credit cere motivul. */
export const isReceiptLine = (line: InvoiceLine) => line.sourceDocumentType === 'Purchasing.GoodsReceipt';

/** Linia cu NIR: venită din el sau, la factura sosită înaintea mărfii, cea din care s-a făcut (R218). „Se refacturează” îi eliberează NIR-ul. */
const hasReceipt = (line: InvoiceLine) => isReceiptLine(line) || line.isReceivedAfter;

/** Factura cu recepție (FF-REC, A5 4.3): la validare se face și NIR-ul mărfii ei. */
export const makesReceipt = (behavior: string) => behavior === 'SupplierInvoice.WithReceipt';

/** Marfa care intră în stoc la validarea facturii cu recepție; aceeași regulă ca pe server (`InvoiceReceiptService.GoodsLines`). */
export const receivedLines = (invoice: InvoiceDetail) =>
  invoice.lines.filter((l) => l.lineKind === 1 && l.isStockable && Number(l.qtyBase) > 0 && l.nonStockAssetKind === 0);

/** Linia cu minus (avansul regularizat din factura finală) nu are cantitate de creditat: serverul refuză orice cantitate din ea. */
export const isCreditable = (line: InvoiceLine) => Number(line.qtyBase) > 0;

/**
 * Reducerea de preț se scrie pe liniile cu plus de marfă și de imobilizare (R214), în afara imobilizării luate din NIR; că marfa e recepționată și că imobilizarea nu e
 * încă în registru verifică serverul.
 */
export const isRebatable = (line: InvoiceLine) => Number(line.netAmount) > 0 && (line.nonStockAssetKind > 0 ? !isReceiptLine(line) : line.lineKind === 1);

/** La „se refacturează” linia cu NIR intră numai întreagă: cantitatea ei, nemodificabilă. */
export const creditsWholeLine = (line: InvoiceLine, reason: number | null) => reason === CreditReason.toBeReinvoiced && hasReceipt(line);

/** Linia e aleasă dacă are tastată o cantitate validă mai mare ca zero (și la „se refacturează”: zero sau un text nevalid nu aleg linia). */
export const creditChosen = (line: InvoiceLine, quantities: Readonly<Record<number, string>>) => parseDecimal(quantities[line.id] ?? '') > 0;

/** Cantitatea de creditat a unei linii în asistentul notei: toată linia la „se refacturează” pe linia cu NIR aleasă, altfel textul introdus. */
export function creditQtyOf(line: InvoiceLine, reason: number | null, quantities: Readonly<Record<number, string>>): string {
  return creditsWholeLine(line, reason) && creditChosen(line, quantities) ? line.qtyBase : (quantities[line.id] ?? '');
}

/**
 * Ce rămâne din cele tastate la schimbarea motivului: la ieșirea din „se refacturează” liniile cu NIR se golesc (bifa liniei întregi nu rămâne drept cantitate
 * la alt motiv), iar la intrarea și la ieșirea din „reducere de preț” se golesc toate (cantitățile nu devin valori, nici invers).
 */
export function creditQuantitiesOnReason(
  lines: readonly InvoiceLine[],
  quantities: Readonly<Record<number, string>>,
  from: number | null,
  to: number | null,
): Readonly<Record<number, string>> {
  if (from === to) return quantities;
  if (from === CreditReason.priceRebate || to === CreditReason.priceRebate) return {};
  if (from !== CreditReason.toBeReinvoiced) return quantities;
  const receiptLines = new Set(lines.filter(hasReceipt).map((l) => l.id));
  return Object.fromEntries(Object.entries(quantities).filter(([id]) => !receiptLines.has(Number(id))));
}

/** Textul scris, exact cum e, dacă e un număr mai mare ca zero: trecut prin `number`, o valoare mare ar pleca schimbată. */
function positiveText(text: string): string | undefined {
  const value = typedDecimal(text);
  return value !== undefined && Number(value) > 0 ? value : undefined;
}

/** Liniile alese pentru nota de credit (cantitatea în UM de bază); liniile goale sau zero nu se trimit. */
export function creditPicks(invoiceId: number, lines: readonly InvoiceLine[], reason: number | null, quantities: Readonly<Record<number, string>>) {
  return lines.flatMap((l) => {
    // Linia întreagă pleacă numai bifată, cu cantitatea ei, textul serverului: citit ca text scris, „1.125” ar fi ambiguu.
    const whole = creditChosen(l, quantities) ? l.qtyBase : undefined;
    const qty = creditsWholeLine(l, reason) ? whole : positiveText(quantities[l.id] ?? '');
    return qty !== undefined
      ? [
          {
            sourceDocumentType: 'Purchasing.SupplierInvoice',
            sourceDocumentId: invoiceId,
            sourceLineId: l.id,
            qty,
            amount: null,
            amountRon: null,
          },
        ]
      : [];
  });
}

/** Reducerile de preț scrise pe linii: valoarea fără TVA, în moneda facturii; liniile goale sau zero nu se trimit. */
export function rebatePicks(invoiceId: number, lines: readonly InvoiceLine[], amounts: Readonly<Record<number, string>>) {
  return lines.filter(isRebatable).flatMap((l) => {
    const netAmount = positiveText(amounts[l.id] ?? '');
    return netAmount !== undefined ? [{ invoiceId, invoiceLineId: l.id, netAmount }] : [];
  });
}

/** Tranzacția notei de credit din factură (comportamentul `CreditNote.FromInvoice`, de exemplu FS-FF): cea implicită a utilizatorului, altfel prima. */
export function creditTransactionOf<T extends { behavior: string; isDefault: boolean }>(transactions: readonly T[]): T | undefined {
  const fromInvoice = transactions.filter((x) => x.behavior === 'CreditNote.FromInvoice');
  return fromInvoice.find((x) => x.isDefault) ?? fromInvoice[0];
}

/** Antetul notei de credit făcute din factură: numărul și data documentului furnizorului; restul îl pune serverul. */
const noteHeader = (supplierDocNo: string, documentDate: string, creditReason: number | null) => ({
  supplierDocNo: supplierDocNo.trim(),
  documentDate,
  receivedDate: null,
  accountingDate: null,
  eInvoiceStatus: null,
  eInvoiceIndexNo: null,
  supplierTotalAmount: null,
  dueDate: null,
  costCenterId: null,
  projectId: null,
  notes: null,
  creditReason,
});

/**
 * Motivul e cerut numai dacă printre liniile alese e cel puțin una venită din NIR. Cel ales pleacă mereu: ce linii au NIR acum știe serverul, nu fișa citită mai demult,
 * și tot el îl scoate de pe nota fără linii cu NIR.
 */
export function creditNeedsReason(lines: readonly InvoiceLine[], picks: ReturnType<typeof creditPicks>): boolean {
  return picks.some((p) => lines.some((l) => l.id === p.sourceLineId && isReceiptLine(l)));
}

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
/** Pasul care a găsit articolul liniei (`MatchStep` din Contracts, A1 4.3); 0 = ales de om. */
export const MATCH_STEP_LABEL: Record<number, TextKey> = {
  0: 'purch.inbox.step.0',
  1: 'purch.inbox.step.1',
  2: 'purch.inbox.step.2',
  3: 'purch.inbox.step.3',
  4: 'purch.inbox.step.4',
  5: 'purch.inbox.step.5',
  6: 'purch.inbox.step.6',
  7: 'purch.inbox.step.7',
  8: 'purch.inbox.step.8',
  9: 'purch.inbox.step.9',
  10: 'purch.inbox.step.10',
};
export const INBOX_STATUS_PILL: Record<number, string> = { 1: 'pill warn', 2: 'pill info', 3: 'pill ok', 4: 'pill off', 8: 'pill off', 9: 'pill bad' };

/** Categoriile de TVA fără procent ale e-Facturii (UBL); la cota normală (S) se arată procentul. */
export const VAT_CATEGORY_LABEL: Partial<Record<string, TextKey>> = {
  Z: 'purch.inbox.vat.Z',
  E: 'purch.inbox.vat.E',
  AE: 'purch.inbox.vat.AE',
  K: 'purch.inbox.vat.K',
  G: 'purch.inbox.vat.G',
  O: 'purch.inbox.vat.O',
};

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
  preview: ['purchasing', 'invoice-preview'] as const,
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

export function useInvoices(criteria: InvoiceCriteria) {
  return useQuery({
    queryKey: invoiceKeys.list(criteria),
    ...pagedQuery(criteria.page),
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
  /** Cu gestiune, factura se înregistrează ca factură cu recepție: marfa intră în stoc la validarea ei. */
  async registerInbox(id: number, warehouseId?: number) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/register', { params: { path: { id }, query: warehouseId === undefined ? {} : { warehouseId } } }));
  },
  async matchInbox(body: components['schemas']['MatchInboxLines']) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/lines/match', { params: { path: { id: body.itemId } }, body }));
  },
  async refreshInbox(id: number) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/refresh', { params: { path: { id } } }));
  },
  async ignoreInbox(id: number, reason: string, reject: boolean) {
    return unwrap(await api.POST('/api/purchasing/inbox/{id}/ignore', { params: { path: { id } }, body: { id, reason: reason.trim(), reject } }));
  },
  async preview(body: PreviewInvoice, signal: AbortSignal) {
    return unwrap(await api.POST('/api/purchasing/invoices/preview', { body, signal }));
  },
  async save(body: SaveInvoice) {
    return unwrap(
      body.id === null
        ? await api.POST('/api/purchasing/invoices', { body })
        : await api.PUT('/api/purchasing/invoices/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  async setLineKind(invoiceId: number, lineId: number, lineKind: number) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/{id}/lines/{lineId}/kind', {
        params: { path: { id: invoiceId, lineId } },
        body: { invoiceId, lineId, lineKind },
      }),
    );
  },
  /** `receipt`: data și loturile recepției, numai la factura care o face (`makesReceipt`). */
  async validate(id: number, receipt: InvoiceReceiptInput | null) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/validate', { params: { path: { id } }, body: receipt }));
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
  async generateCreditNote(
    transactionTypeId: number,
    picks: ReturnType<typeof creditPicks>,
    supplierDocNo: string,
    documentDate: string,
    creditReason: number | null,
  ) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/credit-notes/generate', {
        body: { transactionTypeId, picks, header: noteHeader(supplierDocNo, documentDate, creditReason) },
      }),
    );
  },
  /** Nota de reducere de preț; tranzacția o alege serverul (nota manuală implicită a utilizatorului, FS-MAN), iar motivul îl pune el. */
  async generateRebateNote(picks: ReturnType<typeof rebatePicks>, supplierDocNo: string, documentDate: string) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/credit-notes/rebate', {
        body: { transactionTypeId: null, picks, header: noteHeader(supplierDocNo, documentDate, null) },
      }),
    );
  },
  async reverse(id: number, reason: string) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/reverse', { params: { path: { id } }, body: { id, reason: reason.trim() } }));
  },
};
