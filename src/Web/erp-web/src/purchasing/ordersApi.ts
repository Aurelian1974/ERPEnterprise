import { compareDecimals, decimalOf, subtractDecimals } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { pagedQuery } from '../components/useListPage';
import { usePreview } from '../components/usePreview';
import { PAGE_SIZE } from '../partners/partnerApi';
import { parseDecimal, wrongSupplierEmail } from './purchasingApi';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';

export type OrderRow = components['schemas']['PurchaseOrderRow'];
export type OrderDetail = components['schemas']['PurchaseOrderDetail'];
export type OrderHeader = components['schemas']['PurchaseOrderHeaderDto'];
export type OrderLine = components['schemas']['PurchaseOrderLineDto'];
export type OrderSchedule = components['schemas']['PurchaseOrderScheduleDto'];
export type OrderRevisionRow = components['schemas']['PurchaseOrderRevisionRow'];
export type ApprovalPlan = components['schemas']['ApprovalPlan'];
export type PendingApproval = components['schemas']['PendingApprovalDto'];
export type ConfirmLineInput = components['schemas']['ConfirmLineInput'];
export type ReviseOrder = components['schemas']['RevisePurchaseOrder'];
export type OrderLineInput = components['schemas']['OrderLineInput'];

/** Starile comenzii (A3 3.2). „Partial primita”, „intarziata” si „neconfirmata” sunt calculate, nu stari. */
export const OrderStatus = { draft: 1, pendingApproval: 2, confirmed: 3, closed: 4, approved: 5, sent: 6, cancelled: 9 } as const;

/** Vederile comenzilor, cu numerele serverului (OrderListView); `dueByToday` (cu cele întârziate) și `open` (în lucru) nu sunt filtre ale listei. */
export const OrderView = {
  toApprove: 1,
  toSend: 2,
  unconfirmed: 3,
  dueThisWeek: 4,
  overdue: 5,
  receivedNotInvoiced: 6,
  all: 7,
  dueByToday: 8,
  open: 9,
} as const;
export type OrderViewKey = Exclude<keyof typeof OrderView, 'dueByToday' | 'open'>;
export const ORDER_VIEWS: readonly OrderViewKey[] = ['all', 'toApprove', 'toSend', 'unconfirmed', 'dueThisWeek', 'overdue', 'receivedNotInvoiced'];

export const STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.order.status.1',
  2: 'purch.order.status.2',
  3: 'purch.order.status.3',
  4: 'purch.order.status.4',
  5: 'purch.order.status.5',
  6: 'purch.order.status.6',
  9: 'purch.order.status.9',
};
export const STATUS_PILL: Record<number, string> = {
  1: 'pill off',
  2: 'pill warn',
  3: 'pill ok',
  4: 'pill off',
  5: 'pill info',
  6: 'pill info',
  9: 'pill bad',
};

/** Sursa pretului unei linii (A3 3.3). */
export const PRICE_SOURCE_LABEL: Record<number, TextKey> = {
  1: 'purch.order.priceSource.1',
  2: 'purch.order.priceSource.2',
  3: 'purch.order.priceSource.3',
  4: 'purch.order.priceSource.4',
  5: 'purch.order.priceSource.5',
};

export const orderKeys = {
  all: ['purchasing', 'orders'] as const,
  list: (criteria: OrderCriteria) => ['purchasing', 'orders', 'list', criteria.view, criteria.search.trim(), criteria.page] as const,
  dueByToday: ['purchasing', 'orders', 'due-by-today'] as const,
  counters: ['purchasing', 'orders', 'counters'] as const,
  detail: (id: number) => ['purchasing', 'orders', 'detail', id] as const,
  plan: (id: number) => ['purchasing', 'orders', 'plan', id] as const,
  revisions: (id: number) => ['purchasing', 'orders', 'revisions', id] as const,
  snapshot: (id: number, revision: number) => ['purchasing', 'orders', 'snapshot', id, revision] as const,
  pending: ['purchasing', 'approvals', 'pending'] as const,
  amounts: ['purchasing', 'order-amounts'] as const,
  confirmedPrices: (id: number) => ['purchasing', 'confirmed-prices', id] as const,
};

/** Registrul comenzilor (a3-01): vederea, textul căutat și pagina (de la 1), toate aplicate pe server, pe toate comenzile firmei. */
export interface OrderCriteria {
  readonly view: number;
  readonly search: string;
  readonly page: number;
}

export const orderQuery = (criteria: OrderCriteria) => ({
  View: criteria.view,
  ...(criteria.search.trim() === '' ? {} : { Search: criteria.search.trim() }),
  Skip: (criteria.page - 1) * PAGE_SIZE,
  Take: PAGE_SIZE,
});

export function useOrders(criteria: OrderCriteria) {
  return useQuery({
    queryKey: orderKeys.list(criteria),
    ...pagedQuery(criteria.page),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders', { params: { query: orderQuery(criteria) }, signal })),
  });
}

/** Cât aduce serverul cel mult într-o pagină de comenzi. */
const ORDER_PAGE_MAX = 100;

/** Comenzile așteptate până azi, cu cele întârziate (A4 4.1): cele mai întârziate, cel mult o pagină; `total` spune câte sunt. */
export function useOrdersDueByToday() {
  return useQuery({
    queryKey: orderKeys.dueByToday,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/orders', { params: { query: { View: OrderView.dueByToday, Take: ORDER_PAGE_MAX } }, signal })),
  });
}

/** Contoarele vederilor (A3 4.5, A4 4.1), din toate comenzile firmei. */
export function useOrderCounters() {
  return useQuery({
    queryKey: orderKeys.counters,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders/counters', { signal })),
  });
}

/** Instantaneul atribuirii pentru comanda din ofertă (CF-OF, A2 3.5.1); listă goală pentru celelalte comenzi. */
export function useOrderAward(id: number) {
  return useQuery({
    queryKey: [...orderKeys.detail(id), 'award'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders/{id}/award', { params: { path: { id } }, signal })),
  });
}

export function useOrder(id: number | undefined) {
  return useQuery({
    queryKey: orderKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useApprovalPlan(id: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: orderKeys.plan(id ?? 0),
    enabled: enabled && id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders/{id}/approval-plan', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Conditiile furnizorului (canalul de comanda si emailul); utilizatorul poate sa nu aiba dreptul de a le citi, caz in care ecranul lasa decizia serverului. */
export function useOrderSupplierTerms(partnerId: number | undefined) {
  return useQuery({
    queryKey: ['purchasing', 'supplier-terms', partnerId ?? 0] as const,
    enabled: partnerId !== undefined,
    retry: false,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/supplier-terms/{partnerId}', { params: { path: { partnerId: partnerId ?? 0 } }, signal })),
  });
}

export type ProposedPrice = components['schemas']['ProposedPrice'];

/** O linie a formularului pentru care se poate propune pretul: varianta, UM si cantitate pozitiva. */
export interface PriceRequest {
  readonly key: number;
  readonly itemVariantId: number;
  readonly uomId: number;
  readonly qty: number;
}

export function priceRequests(lines: readonly OrderLineDraft[]): PriceRequest[] {
  const requests: PriceRequest[] = [];
  for (const l of lines) {
    const qty = parse(l.qty);
    if (l.itemVariantId !== null && l.uomId !== null && !Number.isNaN(qty) && qty > 0)
      requests.push({ key: l.key, itemVariantId: l.itemVariantId, uomId: l.uomId, qty });
  }
  return requests;
}

/**
 * Pretul propus de server pentru liniile comenzii in lucru (aceeasi regula ca la salvare: lista de preturi cu praguri, apoi ultimul pret), pe cheia liniei.
 * Rezultatul anterior ramane afisat cat se incarca cel nou (fara clipire, UI-12).
 */
export function useOrderPriceProposals(partnerId: number | null, date: string, currencyCode: string, requests: readonly PriceRequest[]) {
  const enabled = partnerId !== null && date !== '' && currencyCode.length === 3 && requests.length > 0;
  return useQuery({
    queryKey: ['purchasing', 'order-prices', partnerId ?? 0, date, currencyCode, requests] as const,
    enabled,
    retry: false,
    placeholderData: keepPreviousData,
    meta: { estimate: true },
    queryFn: async ({ signal }) => {
      const rows = unwrap(
        await api.POST('/api/purchasing/orders/price-proposals', {
          body: {
            partnerId: partnerId ?? 0,
            date,
            currencyCode,
            lines: requests.map((r) => ({ itemVariantId: r.itemVariantId, uomId: r.uomId, qty: decimalOf(r.qty) })),
          },
          signal,
        }),
      );
      return new Map<number, ProposedPrice | null>(requests.map((r, i) => [r.key, rows[i] ?? null]));
    },
  });
}

export type SendRoute = 'email' | 'offline' | 'unknown';

/**
 * Cum pleaca comanda: cu adresa de email (din comanda, din conditiile furnizorului sau din fisa partenerului) pe email; fara adresa se marcheaza doar trimisa, ca transmisa pe alt
 * canal; „unknown” = conditiile nu se pot citi (lipsa dreptului), iar decizia ramane serverului. Aceeasi regula ca in PurchaseOrderSender.
 */
export function sendRoute(
  orderEmail: string | null,
  terms: { orderEmail: string | null; partnerEmail?: string | null } | undefined,
): { route: SendRoute; recipient: string | null } {
  const recipient = [orderEmail, terms?.orderEmail, terms?.partnerEmail].find((x) => x !== null && x !== undefined && x.trim() !== '')?.trim() ?? null;
  if (recipient !== null) return { route: 'email', recipient };
  return { route: terms === undefined ? 'unknown' : 'offline', recipient: null };
}

export function useOrderRevisions(id: number | undefined) {
  return useQuery({
    queryKey: orderKeys.revisions(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/orders/{id}/revisions', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Documentele care asteapta decizia utilizatorului curent. */
export function usePendingApprovals() {
  return useQuery({
    queryKey: orderKeys.pending,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/approvals/pending', { signal })),
  });
}

export function useRevisionSnapshot(id: number | undefined, revision: number | undefined) {
  return useQuery({
    queryKey: orderKeys.snapshot(id ?? 0, revision ?? -1),
    enabled: id !== undefined && revision !== undefined,
    queryFn: async ({ signal }) =>
      parseSnapshot(
        unwrap(
          await api.GET('/api/purchasing/orders/{id}/revisions/{revision}', {
            params: { path: { id: id ?? 0, revision: revision ?? 0 } },
            signal,
          }),
        ),
      ),
  });
}

export const orderApi = {
  async submit(id: number) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/submit', { params: { path: { id } } }));
  },
  async withdraw(id: number, reason: string) {
    return unwrap(
      await api.POST('/api/purchasing/orders/{id}/withdraw', { params: { path: { id } }, body: { reason: reason.trim() === '' ? null : reason.trim() } }),
    );
  },
  async remove(id: number) {
    return unwrap(await api.DELETE('/api/purchasing/orders/{id}', { params: { path: { id } } }));
  },
  async send(id: number) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/send', { params: { path: { id } } }));
  },
  async decide(documentId: number, decision: 1 | 2 | 3, comment: string) {
    return unwrap(
      await api.POST('/api/purchasing/approvals/decide', {
        body: { documentType: 'PurchaseOrder', documentId, decision, comment: comment.trim() === '' ? null : comment.trim() },
      }),
    );
  },
  async confirm(id: number, supplierRef: string, lines: ConfirmLineInput[]) {
    return unwrap(
      await api.POST('/api/purchasing/orders/{id}/confirmation', {
        params: { path: { id } },
        body: { supplierRef: supplierRef.trim() === '' ? null : supplierRef.trim(), source: 1, lines },
      }),
    );
  },
  async revise(body: ReviseOrder) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/revise', { params: { path: { id: body.id } }, body }));
  },
  async closeRest(id: number, lineId: number | null, reason: string, supplierFault = true) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/close', { params: { path: { id } }, body: { lineId, reason: reason.trim(), supplierFault } }));
  },
  async reopenLine(id: number, lineId: number) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/lines/{lineId}/reopen', { params: { path: { id, lineId } } }));
  },
  async cancel(id: number, reason: string) {
    return unwrap(await api.POST('/api/purchasing/orders/{id}/cancel', { params: { path: { id } }, body: { reason: reason.trim() } }));
  },
};

// ---------- Formate ----------

export const moneyText = (value: number | string) =>
  new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(Number(value));
export const pctText = (value: number | string) => `${new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 0 }).format(Number(value))} %`;

/** Numarul comenzii: seria CF (alocata la trimiterea spre aprobare); o ciorna nenumerotata are doar identificatorul. */
export const orderLabel = (number: string | null, id: number) => number ?? `#${id}`;

// ---------- Reguli pure ----------

/**
 * Linia pentru care serverul estimeaza valoarea: cantitatea, pretul si reducerea; cele goale se iau din propunerea serverului (ca la salvare). Null cat pretul
 * lipseste sau o valoare e invalida.
 */
export function amountLine(l: Pick<OrderLineDraft, 'qty' | 'unitPrice' | 'discountPct'>, proposed?: ProposedPrice | null) {
  const qty = parse(l.qty);
  const unitPrice = l.unitPrice.trim() === '' ? proposed?.unitPrice : decimalOrUndefined(parse(l.unitPrice));
  const discountPct = l.discountPct.trim() === '' ? (proposed?.discountPct ?? '0') : decimalOrUndefined(parse(l.discountPct));
  if (Number.isNaN(qty) || qty <= 0 || unitPrice === undefined || discountPct === undefined || Number(discountPct) > 100) return null;
  return { qty: decimalOf(qty), unitPrice, discountPct };
}

const decimalOrUndefined = (value: number) => (Number.isNaN(value) ? undefined : decimalOf(value));

/** Valorile estimate ale liniilor, pe cheia lor, cu totalul si numarul lor, calculate de server ca la salvare (UI-05). */
export function useOrderAmounts(
  lines: readonly Pick<OrderLineDraft, 'key' | 'qty' | 'unitPrice' | 'discountPct'>[],
  proposals?: ReadonlyMap<number, ProposedPrice | null>,
) {
  const ready = lines.flatMap((l) => {
    const line = amountLine(l, proposals?.get(l.key));
    return line === null ? [] : [{ key: l.key, ...line }];
  });
  return usePreview(orderKeys.amounts, ready.length === 0 ? null : ready, async (body, signal) => {
    const request = { lines: body.map(({ qty, unitPrice, discountPct }) => ({ qty, unitPrice, discountPct })) };
    const result = unwrap(await api.POST('/api/purchasing/orders/amounts-preview', { body: request, signal }));
    return { total: result.netAmount, count: body.length, byLine: Object.fromEntries(body.map((l, n) => [l.key, result.lines[n]?.netAmount ?? null])) };
  });
}

/** Alerta de pe randul listei (A3 4.5): ce are de facut utilizatorul sau ce intarzie, ca o cheie de text cu parametri. */
export function orderAlert(
  row: Pick<OrderRow, 'status' | 'isOverdue' | 'confirmationRequired' | 'currentLevel' | 'requiredLevel' | 'receivedPct' | 'invoicedPct'>,
): { readonly key: TextKey; readonly params?: Record<string, number>; readonly tone: 'warn' | 'bad' | 'info' } | undefined {
  if (row.isOverdue) return { key: 'purch.order.alert.overdue', tone: 'bad' };
  switch (row.status) {
    case OrderStatus.pendingApproval:
      return { key: 'purch.order.alert.level', params: { level: row.currentLevel, required: row.requiredLevel }, tone: 'warn' };
    case OrderStatus.approved:
      return { key: 'purch.order.alert.toSend', tone: 'info' };
    case OrderStatus.sent:
      return row.confirmationRequired ? { key: 'purch.order.alert.unconfirmed', tone: 'warn' } : undefined;
    default:
      return undefined;
  }
}

/** Starile in care comanda se poate retrage in ciorna (din „De aprobat” sau „Aprobata”). */
export const canWithdraw = (status: number) => status === OrderStatus.pendingApproval || status === OrderStatus.approved;

/** Comanda trimisa poate primi confirmare, revizie sau inchiderea restului. */
export const isAfterSend = (status: number) => status === OrderStatus.sent || status === OrderStatus.confirmed;

export const isTerminal = (status: number) => status === OrderStatus.closed || status === OrderStatus.cancelled;

/** Linia mai are cantitate nereceptionata si neinchisa (in UM de baza). */
export const hasOpenQty = (line: Pick<OrderLine, 'qtyBase' | 'receivedQty' | 'closedQty'>): boolean =>
  compareDecimals(subtractDecimals(line.qtyBase, line.receivedQty, line.closedQty)) > 0;

// ---------- Confirmare (a3-04) ----------

export interface ScheduleDiff {
  readonly qtyDelta: string | null;
  readonly daysDelta: number | null;
}

const MS_DAY = 86_400_000;
export const daysBetween = (from: string, to: string) => Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / MS_DAY);

/** Diferenta dintre ce s-a cerut si ce confirma furnizorul pe o livrare: cantitate si zile; null = neschimbat. */
export function scheduleDiff(asked: { qty: string; requestedDate: string }, confirmed: { qty: string | null; date: string | null }): ScheduleDiff {
  const delta = confirmed.qty === null ? '0' : subtractDecimals(confirmed.qty, asked.qty);
  const daysDelta = confirmed.date !== null && confirmed.date !== asked.requestedDate ? daysBetween(asked.requestedDate, confirmed.date) : null;
  return { qtyDelta: compareDecimals(delta) === 0 ? null : delta, daysDelta };
}

export interface ConfirmedPrice {
  readonly lineId: number;
  readonly confirmedUnitPrice: string;
}

/** Care preturi confirmate cer decizie (peste toleranta firmei), dupa regula serverului (53211), pe linie. */
export function useConfirmedPriceChecks(orderId: number, lines: readonly ConfirmedPrice[]) {
  return usePreview(orderKeys.confirmedPrices(orderId), lines.length === 0 ? null : lines, async (body, signal) => {
    const rows = unwrap(
      await api.POST('/api/purchasing/orders/{id}/confirmation/preview', { params: { path: { id: orderId } }, body: { orderId, lines: [...body] }, signal }),
    );
    return Object.fromEntries(rows.map((r) => [r.lineId, r]));
  });
}

type PriceChecks = Readonly<Record<number, { readonly confirmedUnitPrice: string; readonly needsDecision: boolean }>> | null | undefined;

/**
 * Starea pretului confirmat pe o linie: `over` = peste toleranta (cat se verifica un pret nou ramane ultimul raspuns, UI-12), `checking` = raspunsul nu e inca
 * pentru pretul scris. Daca verificarea a esuat (null), salvarea ramane posibila: serverul refuza oricum o diferenta nedecisa.
 */
export function priceState(unitPrice: string, confirmed: string | null, lineId: number, checks: PriceChecks): { over: boolean; checking: boolean } {
  if (confirmed === null || compareDecimals(confirmed, unitPrice) === 0) return { over: false, checking: false };
  const check = checks?.[lineId];
  return {
    over: check?.needsDecision ?? false,
    checking: checks !== null && (check === undefined || compareDecimals(check.confirmedUnitPrice, confirmed) !== 0),
  };
}

// ---------- Revizii (a3-05) ----------

export interface SnapshotLine {
  readonly LineNumber: number;
  readonly Qty: number;
  readonly UnitPrice: number;
  readonly DiscountPct: number;
  readonly NetAmount: number;
  readonly Schedules: readonly { readonly Seq: number; readonly RequestedDate: string; readonly Qty: number }[] | null;
}

export interface Snapshot {
  readonly Header: {
    readonly RequestedDate: string;
    readonly PaymentTermDays: number;
    readonly NetAmountRon: number;
    readonly NoteToSupplier: string | null;
  } | null;
  readonly Lines: readonly SnapshotLine[];
}

/** Instantaneul reviziei vine ca text JSON (eventual dublu codificat); FOR JSON PATH pune antetul si liniile in matrice cu un element. */
export function parseSnapshot(raw: unknown): Snapshot {
  let value: unknown = raw;
  for (let i = 0; i < 2 && typeof value === 'string'; i++) value = JSON.parse(value);
  const root = (value ?? {}) as { Header?: unknown; Lines?: unknown };
  const header: unknown = Array.isArray(root.Header) ? root.Header[0] : root.Header;
  return { Header: (header ?? null) as Snapshot['Header'], Lines: (Array.isArray(root.Lines) ? root.Lines : []) as SnapshotLine[] };
}

/** O versiune a comenzii in forma comuna comparatiei: dintr-un instantaneu sau din comanda curenta. */
export interface VersionView {
  readonly requestedDate: string | null;
  readonly netAmountRon: number | null;
  readonly lines: ReadonlyMap<number, { readonly qty: number; readonly unitPrice: number; readonly firstDate: string | null; readonly net: number }>;
}

export function versionOfSnapshot(s: Snapshot): VersionView {
  return {
    requestedDate: s.Header?.RequestedDate ?? null,
    netAmountRon: s.Header?.NetAmountRon ?? null,
    lines: new Map(
      s.Lines.map((l) => [l.LineNumber, { qty: l.Qty, unitPrice: l.UnitPrice, firstDate: l.Schedules?.[0]?.RequestedDate ?? null, net: l.NetAmount }]),
    ),
  };
}

export function versionOfOrder(d: OrderDetail): VersionView {
  return {
    requestedDate: d.header.requestedDate,
    netAmountRon: Number(d.header.netAmountRon),
    lines: new Map(
      d.lines.map((l) => [
        l.lineNumber,
        { qty: Number(l.qty), unitPrice: Number(l.unitPrice), firstDate: l.schedules[0]?.requestedDate ?? null, net: Number(l.netAmount) },
      ]),
    ),
  };
}

export interface DiffRow {
  readonly field: 'requestedDate' | 'quantity' | 'price' | 'delivery' | 'netAmountRon' | 'lineAdded' | 'lineRemoved';
  readonly lineNumber: number | null;
  readonly before: string;
  readonly after: string;
}

/** Diferentele dintre doua versiuni, camp cu camp: doar ce s-a schimbat (a3-05). */
export function compareVersions(
  a: VersionView,
  b: VersionView,
  format: { qty: (n: number) => string; price: (n: number) => string; money: (n: number) => string; date: (iso: string) => string },
): DiffRow[] {
  const rows: DiffRow[] = [];
  if (a.requestedDate !== b.requestedDate)
    rows.push({
      field: 'requestedDate',
      lineNumber: null,
      before: a.requestedDate === null ? '—' : format.date(a.requestedDate),
      after: b.requestedDate === null ? '—' : format.date(b.requestedDate),
    });
  for (const number of [...new Set([...a.lines.keys(), ...b.lines.keys()])].sort((x, y) => x - y)) {
    const x = a.lines.get(number);
    const y = b.lines.get(number);
    if (x === undefined && y !== undefined) {
      rows.push({ field: 'lineAdded', lineNumber: number, before: '—', after: format.qty(y.qty) });
      continue;
    }
    if (y === undefined && x !== undefined) {
      rows.push({ field: 'lineRemoved', lineNumber: number, before: format.qty(x.qty), after: '—' });
      continue;
    }
    if (x === undefined || y === undefined) continue;
    if (x.qty !== y.qty) rows.push({ field: 'quantity', lineNumber: number, before: format.qty(x.qty), after: format.qty(y.qty) });
    if (x.unitPrice !== y.unitPrice) rows.push({ field: 'price', lineNumber: number, before: format.price(x.unitPrice), after: format.price(y.unitPrice) });
    if (x.firstDate !== y.firstDate)
      rows.push({
        field: 'delivery',
        lineNumber: number,
        before: x.firstDate === null ? '—' : format.date(x.firstDate),
        after: y.firstDate === null ? '—' : format.date(y.firstDate),
      });
  }
  if (a.netAmountRon !== null && b.netAmountRon !== null && a.netAmountRon !== b.netAmountRon) {
    rows.push({ field: 'netAmountRon', lineNumber: null, before: format.money(a.netAmountRon), after: format.money(b.netAmountRon) });
  }
  return rows;
}

/** Linia existenta a comenzii ca intrare de revizie: aceleasi valori, cu cantitatea si pretul din formular; livrarile raman, iar cantitatea unica se muta pe ele. */
export function reviseLineInput(line: OrderLine, qty: number, unitPrice: number, requestedDate: string | null): OrderLineInput {
  const schedules = line.schedules.map((s) => ({ seq: s.seq, requestedDate: s.requestedDate, qty: s.qty }));
  const one = schedules.length <= 1;
  return {
    itemVariantId: line.itemVariantId,
    uomId: line.uomId,
    qty: decimalOf(qty),
    unitPrice: decimalOf(unitPrice),
    discountPct: line.discountPct,
    priceReason: line.priceReason,
    vatRateId: line.vatRateId,
    costCenterId: line.costCenterId,
    projectId: line.projectId,
    lineNumber: line.lineNumber,
    schedules: one ? [{ seq: schedules[0]?.seq ?? 1, requestedDate: requestedDate ?? schedules[0]?.requestedDate ?? '', qty: decimalOf(qty) }] : schedules,
  };
}

// ---------- Formularul comenzii manuale (CF-MAN) ----------

export type SaveOrder = components['schemas']['SavePurchaseOrder'];

export interface OrderLineDraft {
  readonly key: number;
  readonly itemVariantId: number | null;
  readonly itemId: number | null;
  readonly variantLabel: string;
  readonly uomId: number | null;
  readonly qty: string;
  /** Gol = pretul propus de lista furnizorului (serverul il completeaza). */
  readonly unitPrice: string;
  readonly discountPct: string;
  readonly priceReason: string;
  /** Livrarile unei linii cu mai multe livrari se pastreaza; cantitatea ei nu se schimba aici. */
  readonly schedules: readonly { seq: number; requestedDate: string; qty: number }[];
  readonly lineNumber: number | null;
}

export interface OrderDraft {
  readonly id: number | null;
  readonly partnerId: number | null;
  readonly partnerName: string;
  readonly docDate: string;
  readonly requestedDate: string;
  /** Data de livrare salvata (data comenzii + termenul furnizorului, calculata pe server); goala la comanda noua. */
  readonly deliveryDate: string;
  readonly deliveryWarehouseId: number | null;
  readonly currencyCode: string;
  readonly paymentTermDays: string;
  readonly advancePct: string;
  readonly language: 'ro' | 'en';
  readonly supplierEmail: string;
  readonly noteToSupplier: string;
  readonly internalNote: string;
  readonly lines: readonly OrderLineDraft[];
  readonly rowVersion: string | null;
}

let lineKey = 0;
export const emptyOrderLine = (): OrderLineDraft => ({
  key: ++lineKey,
  itemVariantId: null,
  itemId: null,
  variantLabel: '',
  uomId: null,
  qty: '',
  unitPrice: '',
  discountPct: '',
  priceReason: '',
  schedules: [],
  lineNumber: null,
});

export const newOrderDraft = (today: string): OrderDraft => ({
  id: null,
  partnerId: null,
  partnerName: '',
  docDate: today,
  requestedDate: today,
  deliveryDate: '',
  deliveryWarehouseId: null,
  currencyCode: '',
  paymentTermDays: '',
  advancePct: '',
  language: 'ro',
  supplierEmail: '',
  noteToSupplier: '',
  internalNote: '',
  lines: [emptyOrderLine()],
  rowVersion: null,
});

const num = (value: number | string) => String(value).replace('.', ',');

export function draftOfOrder(d: OrderDetail): OrderDraft {
  const h = d.header;
  return {
    id: h.id,
    partnerId: h.partnerId,
    partnerName: h.partnerName,
    docDate: h.docDate,
    requestedDate: h.requestedDate,
    deliveryDate: h.deliveryDate,
    deliveryWarehouseId: h.deliveryWarehouseId,
    currencyCode: h.currencyCode,
    paymentTermDays: String(h.paymentTermDays),
    advancePct: Number(h.advancePct) === 0 ? '' : num(h.advancePct),
    language: h.language === 'en' ? 'en' : 'ro',
    supplierEmail: h.supplierEmail ?? '',
    noteToSupplier: h.noteToSupplier ?? '',
    internalNote: h.internalNote ?? '',
    rowVersion: h.rowVersion,
    lines: d.lines.map((l) => ({
      key: ++lineKey,
      itemVariantId: l.itemVariantId,
      itemId: null,
      variantLabel: `${l.variantCode} · ${l.variantName}`,
      uomId: l.uomId,
      qty: num(l.qty),
      unitPrice: num(l.unitPrice),
      discountPct: num(l.discountPct),
      priceReason: l.priceReason ?? '',
      schedules: l.schedules.map((s) => ({ seq: s.seq, requestedDate: s.requestedDate, qty: Number(s.qty) })),
      lineNumber: l.lineNumber,
    })),
  };
}

const parse = parseDecimal;

type LineField = 'variant' | 'uom' | 'qty' | 'unitPrice' | 'discountPct';

export interface OrderErrors {
  readonly header: Partial<Record<'partnerId' | 'docDate' | 'requestedDate' | 'paymentTermDays' | 'advancePct' | 'supplierEmail' | 'lines', string>>;
  readonly lines: ReadonlyMap<number, Partial<Record<LineField, true>>>;
}

/** Erorile formularului inainte de trimitere (aceleasi reguli ca SavePurchaseOrderValidator): cheia = campul, valoarea = tipul erorii. */
export function validateOrder(d: OrderDraft): OrderErrors {
  const header: { -readonly [K in keyof OrderErrors['header']]: string } = {};
  if (d.partnerId === null) header.partnerId = 'required';
  if (d.docDate === '') header.docDate = 'required';
  if (d.requestedDate === '') header.requestedDate = 'required';
  else if (d.docDate !== '' && d.requestedDate < d.docDate) header.requestedDate = 'order';
  if (d.paymentTermDays.trim() !== '' && !/^\d+$/.test(d.paymentTermDays.trim())) header.paymentTermDays = 'invalid';
  if (d.advancePct.trim() !== '') {
    const pct = parse(d.advancePct);
    if (Number.isNaN(pct) || pct > 100) header.advancePct = 'range';
  }
  if (wrongSupplierEmail(d.supplierEmail)) header.supplierEmail = 'invalid';
  if (d.lines.length === 0) header.lines = 'required';
  const lines = new Map<number, Partial<Record<LineField, true>>>();
  for (const l of d.lines) {
    const e: Partial<Record<LineField, true>> = {};
    if (l.itemVariantId === null) e.variant = true;
    const qty = parse(l.qty);
    if (Number.isNaN(qty) || qty <= 0) e.qty = true;
    if (l.unitPrice.trim() !== '' && Number.isNaN(parse(l.unitPrice))) e.unitPrice = true;
    const discount = parse(l.discountPct === '' ? '0' : l.discountPct);
    if (Number.isNaN(discount) || discount > 100) e.discountPct = true;
    if (Object.keys(e).length > 0) lines.set(l.key, e);
  }
  return { header, lines };
}

/** Data de livrare propusa: data comenzii + termenul de livrare al furnizorului, in zile (ca serverul). */
export function deliveryDateOf(docDate: string, leadTimeDays: number): string {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(docDate)) return '';
  const day = new Date(`${docDate}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + leadTimeDays);
  return day.toISOString().slice(0, 10);
}

export const orderHasErrors = (e: OrderErrors) => Object.keys(e.header).length > 0 || e.lines.size > 0;

export function toSaveOrder(d: OrderDraft): SaveOrder {
  const optional = (text: string) => (text.trim() === '' ? null : text.trim());
  return {
    id: d.id,
    partnerId: d.partnerId ?? 0,
    docDate: d.docDate,
    currencyCode: optional(d.currencyCode),
    deliveryWarehouseId: d.deliveryWarehouseId,
    requestedDate: d.requestedDate,
    buyerUserId: null,
    paymentTermDays: d.paymentTermDays.trim() === '' ? null : Number(d.paymentTermDays),
    advancePct: d.advancePct.trim() === '' ? null : decimalOf(parse(d.advancePct)),
    incoterm: null,
    incotermPlace: null,
    transportModeCode: null,
    supplierEmail: optional(d.supplierEmail),
    language: d.language,
    noteToSupplier: optional(d.noteToSupplier),
    internalNote: optional(d.internalNote),
    transactionTypeId: null,
    rowVersion: d.rowVersion,
    lines: d.lines.map((l): OrderLineInput => {
      const qty = parse(l.qty);
      return {
        itemVariantId: l.itemVariantId ?? 0,
        uomId: l.uomId,
        qty: decimalOf(qty),
        unitPrice: l.unitPrice.trim() === '' ? null : decimalOf(parse(l.unitPrice)),
        discountPct: l.discountPct.trim() === '' ? null : decimalOf(parse(l.discountPct)),
        priceReason: optional(l.priceReason),
        vatRateId: null,
        costCenterId: null,
        projectId: null,
        // O linie cu o singura livrare isi muta cantitatea pe ea; una noua primeste livrarea implicita la data ceruta din antet.
        schedules:
          l.schedules.length === 0
            ? null
            : l.schedules.length > 1
              ? l.schedules.map((s) => ({ ...s, qty: decimalOf(s.qty) }))
              : [{ seq: l.schedules[0]?.seq ?? 1, requestedDate: l.schedules[0]?.requestedDate ?? d.requestedDate, qty: decimalOf(qty) }],
        lineNumber: l.lineNumber,
      };
    }),
  };
}

export const orderSaveApi = {
  async save(body: SaveOrder) {
    return body.id === null
      ? unwrap(await api.POST('/api/purchasing/orders', { body }))
      : unwrap(await api.PUT('/api/purchasing/orders/{id}', { params: { path: { id: body.id } }, body }));
  },
};
