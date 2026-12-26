import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { usePreview } from '../components/usePreview';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import { compareDecimals, decimalOf, positiveDecimal, subtractDecimals } from '../format/money';
import type { OrderRow } from './ordersApi';
import { decimalText, parseDecimal } from './purchasingApi';

export type ReceiptRow = components['schemas']['GoodsReceiptRow'];
export type ReceiptsToday = components['schemas']['GoodsReceiptToday'];
export type ReceiptDetail = components['schemas']['GoodsReceiptDetail'];
export type ReceiptHeader = components['schemas']['GoodsReceiptHeaderDto'];
export type ReceiptLine = components['schemas']['GoodsReceiptLineDto'];
export type ReceiptTracking = components['schemas']['ReceiptTrackingDto'];
export type ReceiptDiscrepancy = components['schemas']['ReceiptDiscrepancyDto'];
export type ReceiptReport = components['schemas']['ReceiptReportDto'];
export type ReceiptRetailView = components['schemas']['ReceiptRetailView'];
export type ReceiptReportMember = components['schemas']['ReceiptReportMemberDto'];
export type CommitteeMember = components['schemas']['ReceiptCommitteeMemberDto'];
export type DiscrepancyInput = components['schemas']['DiscrepancyDecisionInput'];
export type ReceiptLineInput = components['schemas']['GoodsReceiptLineInput'];
export type ReceiptTrackingInput = components['schemas']['ReceiptTrackingInput'];
export type SaveReceipt = components['schemas']['SaveGoodsReceipt'];
export type DeliveryNoteRow = components['schemas']['DeliveryNoteRow'];
export type DeliveryNoteDetail = components['schemas']['DeliveryNoteDetail'];
export type SaveDeliveryNote = components['schemas']['SaveSupplierDeliveryNote'];
export type DeliveryNoteLineInput = components['schemas']['DeliveryNoteLineInput'];
export type GenerationPickBody = components['schemas']['GenerationPick'];

/** Starile NIR-ului (A4 3.7): „partial facturat” si „returnat partial” se calculeaza din legaturi. */
export const ReceiptStatus = { draft: 1, counting: 2, validated: 3, reversed: 4, cancelled: 9 } as const;
export const STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.receipt.status.1',
  2: 'purch.receipt.status.2',
  3: 'purch.receipt.status.3',
  4: 'purch.receipt.status.4',
  9: 'purch.receipt.status.9',
};
export const STATUS_PILL: Record<number, string> = { 1: 'pill warn', 2: 'pill info', 3: 'pill ok', 4: 'pill off', 9: 'pill bad' };

/** Numarul documentului furnizorului pe aviz si pe NIR: limita din validarile serverului. */
export const SUPPLIER_DOC_NO_MAX = 40;

/** Starile avizului (A4 3.1). */
export const NoteStatus = { arrived: 1, inReceipt: 2, received: 3, cancelled: 9 } as const;
export const NOTE_LABEL: Record<number, TextKey> = {
  1: 'purch.note.status.1',
  2: 'purch.note.status.2',
  3: 'purch.note.status.3',
  9: 'purch.note.status.9',
};

/** Tipurile diferentei (A4 3.4) si deciziile. */
export const DISCREPANCY_LABEL: Record<number, TextKey> = {
  1: 'purch.receipt.diff.1',
  2: 'purch.receipt.diff.2',
  3: 'purch.receipt.diff.3',
  4: 'purch.receipt.diff.4',
  5: 'purch.receipt.diff.5',
};
export const DECISION_LABEL: Record<number, TextKey> = { 1: 'purch.receipt.decision.1', 2: 'purch.receipt.decision.2', 3: 'purch.receipt.decision.3' };
export const DiscrepancyKind = { shortage: 1, surplus: 2, damaged: 3, wrongItem: 4, shortShelfLife: 5 } as const;
export const Decision = { accepted: 1, refused: 2, claimed: 3 } as const;
export const Role = { chairperson: 1, member: 2, external: 3 } as const;
export const ROLE_LABEL: Record<number, TextKey> = { 1: 'purch.receipt.role.1', 2: 'purch.receipt.role.2', 3: 'purch.receipt.role.3' };

export const receiptKeys = {
  all: ['purchasing', 'receipts'] as const,
  amounts: ['purchasing', 'receipt-amounts'] as const,
  today: ['purchasing', 'receipts', 'today'] as const,
  detail: (id: number) => ['purchasing', 'receipts', 'detail', id] as const,
  report: (id: number) => ['purchasing', 'receipts', 'report', id] as const,
  committee: (warehouseId: number) => ['purchasing', 'receipts', 'committee', warehouseId] as const,
  notes: ['purchasing', 'delivery-notes'] as const,
  note: (id: number) => ['purchasing', 'delivery-notes', 'detail', id] as const,
};

/** „Recepții de azi” (a4-01): NIR-urile în lucru, cele validate azi (ziua serverului) pe monede și ultimele 10, din gestiunile utilizatorului. */
export function useReceiptsToday() {
  return useQuery({
    queryKey: receiptKeys.today,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/receipts/today', { signal })),
  });
}

export function useReceipt(id: number | undefined) {
  return useQuery({
    queryKey: receiptKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/receipts/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Vederea la amănunt a NIR-ului (A4 4.8): goală în gestiunile la cost. */
export function useReceiptRetail(id: number | undefined) {
  return useQuery({
    queryKey: [...receiptKeys.detail(id ?? 0), 'retail'] as const,
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/receipts/{id}/retail', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useReceiptReport(id: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: receiptKeys.report(id ?? 0),
    enabled: enabled && id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/receipts/{id}/report', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useReceiptCommittee(warehouseId: number | undefined) {
  return useQuery({
    queryKey: receiptKeys.committee(warehouseId ?? 0),
    enabled: warehouseId !== undefined,
    retry: false,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/receipt-committee/{warehouseId}', { params: { path: { warehouseId: warehouseId ?? 0 } }, signal })),
  });
}

export function useDeliveryNotes(onlyPending: boolean) {
  return useQuery({
    queryKey: [...receiptKeys.notes, 'list', onlyPending] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/delivery-notes', { params: { query: { OnlyPending: onlyPending } }, signal })),
  });
}

export function useDeliveryNote(id: number | undefined) {
  return useQuery({
    queryKey: receiptKeys.note(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/delivery-notes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export const receiptApi = {
  async save(body: SaveReceipt) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/purchasing/receipts', { body })
        : await api.PUT('/api/purchasing/receipts/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  /** warehouseId gol = gestiunea propusa de sursa (comanda sau avizul); comanda fara gestiune o cere. */
  async generate(transactionTypeId: number, picks: GenerationPickBody[], receiptDate: string | null, warehouseId: number | null = null) {
    return unwrap(await api.POST('/api/purchasing/receipts/generate', { body: { transactionTypeId, picks, receiptDate, warehouseId } }));
  },
  async validate(id: number, confirmNegativeMarkup = false) {
    return unwrap(await api.POST('/api/purchasing/receipts/{id}/validate', { params: { path: { id }, query: { confirmNegativeMarkup } } }));
  },
  async cancel(id: number) {
    return unwrap(await api.POST('/api/purchasing/receipts/{id}/cancel', { params: { path: { id } } }));
  },
  async reverse(id: number, lineIds: number[] | null, reason: string) {
    return unwrap(
      await api.POST('/api/purchasing/receipts/{id}/reverse', {
        params: { path: { id } },
        body: { lineIds, reversalDate: null, reason: reason.trim() === '' ? null : reason.trim() },
      }),
    );
  },
  async finishCount(id: number) {
    return unwrap(await api.POST('/api/purchasing/receipts/{id}/finish-count', { params: { path: { id } } }));
  },
  async recount(id: number, lineIds: number[]) {
    return unwrap(await api.POST('/api/purchasing/receipts/{id}/recount', { params: { path: { id } }, body: { lineIds } }));
  },
  async decide(id: number, items: DiscrepancyInput[]) {
    return unwrap(await api.PUT('/api/purchasing/receipts/{id}/discrepancies', { params: { path: { id } }, body: { items } }));
  },
  async saveReport(id: number, conclusion: string, members: ReceiptReportMember[]) {
    return unwrap(
      await api.PUT('/api/purchasing/receipts/{id}/report', {
        params: { path: { id } },
        body: { reportDate: null, conclusion: conclusion.trim() === '' ? null : conclusion.trim(), members },
      }),
    );
  },
  async sendReport(id: number) {
    return unwrap(await api.POST('/api/purchasing/receipts/{id}/report/send', { params: { path: { id } } }));
  },
  async saveNote(body: SaveDeliveryNote) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/purchasing/delivery-notes', { body })
        : await api.PUT('/api/purchasing/delivery-notes/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  async cancelNote(id: number) {
    return unwrap(await api.POST('/api/purchasing/delivery-notes/{id}/cancel', { params: { path: { id } } }));
  },
  async generateNote(
    transactionTypeId: number,
    picks: GenerationPickBody[],
    supplierDocNo: string,
    supplierDocDate: string,
    warehouseId: number | null = null,
  ) {
    return unwrap(
      await api.POST('/api/purchasing/delivery-notes/generate', {
        body: {
          transactionTypeId,
          picks,
          supplierDocNo,
          supplierDocDate,
          arrivedAt: null,
          warehouseId,
          vehicleNo: null,
          driverName: null,
          carrierPartnerId: null,
          transportUit: null,
          notes: null,
        },
      }),
    );
  },
};

// ---------- Formate ----------

export const receiptLabel = (number: string | null, id: number) => number ?? `#${id}`;

// ---------- Reguli pure ----------

/** Un rand al listei „Receptii de azi” (a4-01): o comanda asteptata, un aviz sosit sau un NIR in lucru. */
export interface TodayRow {
  readonly key: string;
  readonly kind: 'order' | 'note' | 'receipt';
  readonly id: number;
  readonly orderNumber: string | null;
  readonly partnerName: string;
  readonly noteNumber: string | null;
  readonly receiptNumber: string | null;
  readonly state: 'overdue' | 'expected' | 'noteArrived' | 'counting' | 'draft';
  readonly daysLate: number;
  readonly expectedDate: string | null;
  readonly warehouseId: number | null;
  readonly search: string;
}

const dayDiff = (from: string, to: string) => Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000);

/**
 * Ce se vede in „Receptii de azi” (A4 4.1): comenzile cu livrare asteptata azi sau intarziata (inca neinchise), avizele sosite fara NIR validat si NIR-urile
 * in lucru (ciorna sau in numarare). Avizul care are deja un NIR in lucru apare prin NIR, nu de doua ori.
 */
export function todayRows(orders: readonly OrderRow[], notes: readonly DeliveryNoteRow[], receipts: readonly ReceiptRow[], today: string): TodayRow[] {
  const rows: TodayRow[] = [];
  for (const o of orders) {
    // 3 = Confirmata, 6 = Trimisa: comenzile care pot primi marfa.
    if (o.status !== 3 && o.status !== 6) continue;
    if (o.nextExpectedDate === null || o.nextExpectedDate > today) continue;
    const late = dayDiff(o.nextExpectedDate, today);
    rows.push({
      key: `o${o.id}`,
      kind: 'order',
      id: o.id,
      orderNumber: o.number,
      partnerName: o.partnerName,
      noteNumber: null,
      receiptNumber: null,
      state: late > 0 ? 'overdue' : 'expected',
      daysLate: late,
      expectedDate: o.nextExpectedDate,
      warehouseId: null,
      search: `${o.number ?? ''} ${o.partnerName}`.toLowerCase(),
    });
  }
  const inWork = new Set(receipts.filter((r) => r.status === ReceiptStatus.draft || r.status === ReceiptStatus.counting).map((r) => r.supplierDocNo ?? ''));
  for (const n of notes) {
    if (n.status === NoteStatus.received || n.status === NoteStatus.cancelled) continue;
    if (n.status === NoteStatus.inReceipt && inWork.has(n.supplierDocNo)) continue;
    rows.push({
      key: `n${n.id}`,
      kind: 'note',
      id: n.id,
      orderNumber: null,
      partnerName: n.partnerName,
      noteNumber: n.supplierDocNo,
      receiptNumber: null,
      state: 'noteArrived',
      daysLate: 0,
      expectedDate: null,
      warehouseId: n.warehouseId,
      search: `${n.supplierDocNo} ${n.number} ${n.partnerName}`.toLowerCase(),
    });
  }
  for (const r of receipts) {
    if (r.status !== ReceiptStatus.draft && r.status !== ReceiptStatus.counting) continue;
    rows.push({
      key: `r${r.id}`,
      kind: 'receipt',
      id: r.id,
      orderNumber: null,
      partnerName: r.partnerName,
      noteNumber: r.supplierDocNo,
      receiptNumber: r.number,
      state: r.status === ReceiptStatus.counting ? 'counting' : 'draft',
      daysLate: 0,
      expectedDate: null,
      warehouseId: r.warehouseId,
      search: `${r.number ?? ''} ${r.supplierDocNo ?? ''} ${r.partnerName}`.toLowerCase(),
    });
  }
  return rows.sort((a, b) => order(a) - order(b) || b.daysLate - a.daysLate);
}

const order = (r: TodayRow) => ({ overdue: 0, counting: 1, draft: 2, noteArrived: 3, expected: 4 })[r.state];

/** Cantitatile pe linie raman ascunse cat NIR-ul e „In numarare” (recepția oarba): API-ul le trimite goale. */
export const isCounting = (h: Pick<ReceiptHeader, 'status'>) => h.status === ReceiptStatus.counting;

/** NIR-ul se poate modifica numai in ciorna sau in numarare. */
export const isEditable = (h: Pick<ReceiptHeader, 'status' | 'isReversal'>) =>
  (h.status === ReceiptStatus.draft || h.status === ReceiptStatus.counting) && !h.isReversal;

/** Linia are lipsa sau plus fata de cantitatea de pe document: candidata la renumarare (A4 4.3 pct. 4). */
export const hasDifference = (l: Pick<ReceiptLine, 'docQty' | 'countedQty'>) => l.docQty != null && compareDecimals(l.docQty, l.countedQty) !== 0;

/** Formularul de tiparire cere valorile; in numarare ele nu exista, deci nu se tipareste. */
export const canPrint = (h: Pick<ReceiptHeader, 'status' | 'number'>) =>
  h.number !== null && (h.status === ReceiptStatus.validated || h.status === ReceiptStatus.reversed);

/** Cantitatea acceptata = numarata − refuzata, nu sub zero; gol sau invalid se socoteste zero (la refuzat) sau face rezultatul necunoscut (la numarat). */
export function acceptedOf(counted: string, refused: string): string | null {
  const c = parseDecimal(counted);
  if (Number.isNaN(c)) return null;
  const r = parseDecimal(refused);
  return positiveDecimal(subtractDecimals(decimalOf(c), decimalOf(Number.isNaN(r) ? 0 : r)));
}

/** Linia corectata in formular, pentru estimarea valorii; null cand e ca pe server sau numaratul e invalid. */
export function amountLine(
  line: Pick<ReceiptLine, 'countedQty' | 'refusedQty' | 'unitPrice' | 'discountPct'>,
  draft: { readonly counted: string; readonly refused: string; readonly price: string },
  canEditPrice: boolean,
) {
  const counted = parseDecimal(draft.counted);
  if (Number.isNaN(counted)) return null;
  const refused = parseDecimal(draft.refused);
  const price = canEditPrice ? parseDecimal(draft.price) : Number.NaN;
  const changed = {
    countedQty: decimalOf(counted),
    refusedQty: decimalOf(Number.isNaN(refused) ? 0 : refused),
    unitPrice: Number.isNaN(price) ? line.unitPrice : decimalOf(price),
    discountPct: line.discountPct,
  };
  const same = (['countedQty', 'refusedQty', 'unitPrice'] as const).every((k) => compareDecimals(changed[k], line[k]) === 0);
  return same ? null : changed;
}

/** Valorile fara TVA ale liniilor corectate, pe identificatorul lor, calculate de server ca la salvare (UI-05). */
export function useReceiptAmounts(lines: readonly ({ readonly id: number } & NonNullable<ReturnType<typeof amountLine>>)[]) {
  return usePreview(receiptKeys.amounts, lines.length === 0 ? null : lines, async (body, signal) => {
    const request = { lines: body.map(({ countedQty, refusedQty, unitPrice, discountPct }) => ({ countedQty, refusedQty, unitPrice, discountPct })) };
    const rows = unwrap(await api.POST('/api/purchasing/receipts/amounts-preview', { body: request, signal }));
    return Object.fromEntries(body.map((l, i) => [l.id, rows[i]?.netAmount ?? null]));
  });
}

const isSameQty = (text: string, qty: string) => {
  const value = parseDecimal(text);
  return !Number.isNaN(value) && compareDecimals(decimalOf(value), qty) === 0;
};

/**
 * Cand se schimba numaratul sau refuzul, daca linia are un singur rand de urmarire pe toata cantitatea acceptata de pana atunci, randul urmeaza noua cantitate acceptata
 * (serverul taie oricum urmarirea la acceptat, dar utilizatorul o vede corectata imediat).
 */
export function qtyPatch<T extends { counted: string; refused: string; tracking: readonly { qty: string }[] }>(
  draft: T,
  patch: { counted?: string; refused?: string },
): Partial<T> {
  const before = acceptedOf(draft.counted, draft.refused);
  const after = acceptedOf(patch.counted ?? draft.counted, patch.refused ?? draft.refused);
  const only = draft.tracking.length === 1 ? draft.tracking[0] : undefined;
  if (only === undefined || before === null || after === null || !isSameQty(only.qty, before)) return patch as Partial<T>;
  return { ...patch, tracking: [{ ...only, qty: decimalText(after) }] } as unknown as Partial<T>;
}

/** Valoarea NIR-urilor validate azi, pe monede, asa cum o aduna serverul (o suma intre monede diferite nu are sens); gol cand nu e niciunul. */
export function validatedTotals(today: Pick<ReceiptsToday, 'validatedTotals'>): { currency: string; amount: string }[] {
  return today.validatedTotals.map((x) => ({ currency: x.currencyCode, amount: x.netAmount }));
}

/** Serverul aduce cel mult 500 de NIR-uri in lucru: cand sunt mai multe, cate se arata si cate sunt in total; altfel null. */
export function workingOverflow(today: Pick<ReceiptsToday, 'working' | 'workingTotal'>): { shown: number; total: number } | null {
  return today.workingTotal > today.working.length ? { shown: today.working.length, total: today.workingTotal } : null;
}
