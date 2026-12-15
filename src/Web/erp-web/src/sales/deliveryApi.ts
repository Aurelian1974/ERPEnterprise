import { decimalOf, decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { transactionApi } from '../transactions/transactionsApi';

// Vanzari V4 (02.03): avizele, dispozitiile de livrare, planurile, e-Transport, consignatia si setarile livrarii (ecranele v4-01…v4-10).

type S = components['schemas'];
export type NoteRow = S['SalesDeliveryNoteRow'];
export type NoteDetail = S['SalesDeliveryNoteDetail'];
export type NoteHeader = S['SalesDeliveryNoteHeaderDto'];
export type NoteLine = S['SalesDeliveryNoteLineDto'];
export type NoteLot = S['SalesDeliveryNoteLotDto'];
export type SaveNote = S['SaveDeliveryNote'];
export type NoteLineInput = S['SalesDeliveryNoteLineInput'];
export type Uninvoiced = S['UninvoicedDeliveryDto'];
export type OrderRow = S['DeliveryOrderRow'];
export type OrderDetail = S['DeliveryOrderDetail'];
export type OrderLine = S['DeliveryOrderLineDto'];
export type OrderPick = S['DeliveryOrderPickDto'];
export type PickLineInput = S['DeliveryPickLineInput'];
export type PlanRow = S['DeliveryPlanRow'];
export type PlanDetail = S['DeliveryPlanDetail'];
export type SavePlan = S['SaveDeliveryPlan'];
export type Vehicle = S['VehicleDto'];
export type SaveVehicle = S['SaveVehicle'];
export type ETransportRule = S['ETransportRuleDto'];
export type SaveETransportRule = S['SaveETransportRule'];
export type Declaration = S['ETransportDeclarationRow'];
export type ConsignmentReportRow = S['ConsignmentReportRow'];
export type ConsignmentReportDetail = S['ConsignmentReportDetail'];
export type SaveConsignmentReport = S['SaveConsignmentReport'];
export type ConsignmentStock = S['ConsignmentStockDto'];
export type DeliverySettings = S['SalesDeliverySettingsDto'];
export type SaveDeliverySettings = S['SaveSalesDeliverySettings'];
export type GenPick = S['GenerationPick'];

/** Valorile enumerarilor de pe server (aceleasi numere). */
export const NoteStatus = { draft: 1, validated: 3, closed: 4, dispatched: 6, delivered: 7, reversed: 8, cancelled: 9 } as const;
export const DoStatus = { draft: 1, released: 3, closed: 4, picking: 5, picked: 6, cancelled: 9 } as const;
export const PlanStatus = { planned: 1, loaded: 3, completed: 4, dispatched: 6 } as const;
export const ReportStatus = { draft: 1, validated: 3, invoiced: 4, cancelled: 9 } as const;
/** Starea e-Transport a avizului: 0 nu e cazul, 1 necesar, 2 cerut, 3 obtinut, 4 respins, 5 anulat. */
export const EtStatus = { none: 0, needed: 1, requested: 2, obtained: 3, rejected: 4, cancelled: 5 } as const;
/** Motivele: stornarea (7) si diferenta la pregatire sau la primire (8). */
export const DeliveryReason = { reversal: 7, difference: 8 } as const;

export const NOTE_STATUSES = [1, 3, 6, 7, 4, 8, 9] as const;
export const DO_STATUSES = [1, 3, 5, 6, 4, 9] as const;
export const PLAN_STATUSES = [1, 3, 6, 4] as const;
export const REPORT_STATUSES = [1, 3, 4, 9] as const;

const pill = (tone: string) => `pill ${tone}`.trim();
export const NOTE_PILL: Record<number, string> = {
  1: pill(''),
  3: pill('info'),
  4: pill('off'),
  6: pill('warn'),
  7: pill('ok'),
  8: pill('off'),
  9: pill('off'),
};
export const DO_PILL: Record<number, string> = { 1: pill(''), 3: pill('info'), 4: pill('off'), 5: pill('warn'), 6: pill('ok'), 9: pill('off') };
export const PLAN_PILL: Record<number, string> = { 1: pill(''), 3: pill('info'), 4: pill('off'), 6: pill('warn') };
export const ET_PILL: Record<number, string> = { 0: pill('off'), 1: pill('warn'), 2: pill('info'), 3: pill('ok'), 4: pill('bad'), 5: pill('off') };
export const REPORT_PILL: Record<number, string> = { 1: pill(''), 3: pill('info'), 4: pill('ok'), 9: pill('off') };

export const noteStatusKey = (s: number) => `sales.dn.status.${s}` as TextKey;
export const doStatusKey = (s: number) => `sales.do.status.${s}` as TextKey;
export const planStatusKey = (s: number) => `sales.plan.status.${s}` as TextKey;
export const etStatusKey = (s: number) => `sales.et.status.${s}` as TextKey;
export const reportStatusKey = (s: number) => `sales.csg.status.${s}` as TextKey;

/** Eticheta avizului: numarul fiscal sau, pentru ciorna, „ciornă #Id”. */
export const noteLabel = (number: string | null | undefined, id: number) => (number == null ? `#${id}` : number);

export const deliveryKeys = {
  notes: (filter: NoteFilter) => ['sales', 'docs', 'delivery-notes', filter] as const,
  note: (id: number) => ['sales', 'docs', 'delivery-note', id] as const,
  declarations: (id: number) => ['sales', 'docs', 'delivery-note', id, 'etransport'] as const,
  uninvoiced: (partnerId: number | undefined) => ['sales', 'docs', 'uninvoiced', partnerId ?? 0] as const,
  orders: (filter: DoFilter) => ['sales', 'docs', 'delivery-orders', filter] as const,
  order: (id: number) => ['sales', 'docs', 'delivery-order', id] as const,
  plans: (filter: PlanFilter) => ['sales', 'docs', 'delivery-plans', filter] as const,
  plan: (id: number) => ['sales', 'docs', 'delivery-plan', id] as const,
  vehicles: ['sales', 'docs', 'vehicles'] as const,
  rules: ['sales', 'docs', 'etransport-rules'] as const,
  reports: (filter: ReportFilter) => ['sales', 'docs', 'consignment-reports', filter] as const,
  report: (id: number) => ['sales', 'docs', 'consignment-report', id] as const,
  stock: (warehouseId: number) => ['sales', 'docs', 'consignment-stock', warehouseId] as const,
  settings: ['sales', 'docs', 'delivery-settings'] as const,
};

export interface NoteFilter {
  readonly status?: number;
  readonly partnerId?: number;
  readonly salesOrderId?: number;
  readonly deliveryOrderId?: number;
  readonly deliveryPlanId?: number;
  readonly search?: string;
}

export interface DoFilter {
  readonly status?: number;
  readonly warehouseId?: number;
  readonly plannedDate?: string;
  readonly search?: string;
}

export interface PlanFilter {
  readonly fromDate?: string;
  readonly toDate?: string;
  readonly warehouseId?: number;
  readonly status?: number;
}

export interface ReportFilter {
  readonly partnerId?: number;
  readonly status?: number;
}

/** Parametrii de cautare fara campurile goale. */
function query<T extends object>(filter: T): Partial<T> {
  return Object.fromEntries(Object.entries(filter).filter(([, v]) => v !== undefined && v !== '')) as Partial<T>;
}

export function useDeliveryNotes(filter: NoteFilter, enabled = true) {
  return useQuery({
    queryKey: deliveryKeys.notes(filter),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-notes', { params: { query: query(filter) }, signal })),
  });
}

export function useDeliveryNote(id: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.note(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-notes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useDeclarations(id: number, enabled = true) {
  return useQuery({
    queryKey: deliveryKeys.declarations(id),
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-notes/{id}/etransport', { params: { path: { id } }, signal })),
  });
}

export function useUninvoiced(partnerId: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.uninvoiced(partnerId),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/delivery-notes/uninvoiced', { params: { query: partnerId === undefined ? {} : { partnerId } }, signal })),
  });
}

export function useDeliveryOrders(filter: DoFilter, enabled = true) {
  return useQuery({
    queryKey: deliveryKeys.orders(filter),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-orders', { params: { query: query(filter) }, signal })),
  });
}

export function useDeliveryOrder(id: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.order(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-orders/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useDeliveryPlans(filter: PlanFilter) {
  return useQuery({
    queryKey: deliveryKeys.plans(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-plans', { params: { query: query(filter) }, signal })),
  });
}

export function useDeliveryPlan(id: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.plan(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-plans/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useVehicles() {
  return useQuery({ queryKey: deliveryKeys.vehicles, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/vehicles', { signal })) });
}

export function useETransportRules() {
  return useQuery({ queryKey: deliveryKeys.rules, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/etransport/rules', { signal })) });
}

export function useConsignmentReports(filter: ReportFilter) {
  return useQuery({
    queryKey: deliveryKeys.reports(filter),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/consignment/reports', { params: { query: query(filter) }, signal })),
  });
}

export function useConsignmentReport(id: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.report(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/consignment/reports/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useConsignmentStock(warehouseId: number | undefined) {
  return useQuery({
    queryKey: deliveryKeys.stock(warehouseId ?? 0),
    enabled: warehouseId !== undefined,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/sales/consignment/stock/{warehouseId}', { params: { path: { warehouseId: warehouseId ?? 0 } }, signal })),
  });
}

export function useDeliverySettings() {
  return useQuery({ queryKey: deliveryKeys.settings, queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/delivery-settings', { signal })) });
}

const byId = (id: number) => ({ params: { path: { id } } });

/** Tranzactia cu codul dat a documentului (implicita rolului daca are acelasi cod); erori clare cand lipseste. */
export async function transactionFor(documentType: string, code: string): Promise<number> {
  const list = await transactionApi.forDocument(documentType, new AbortController().signal);
  const found = list.filter((x) => x.code === code);
  const chosen = found.find((x) => x.isDefault) ?? found[0];
  if (chosen === undefined) throw new Error(code);
  return chosen.id;
}

export const deliveryApi = {
  async generateNote(transactionTypeId: number, picks: readonly GenPick[], docDate: string | null = null) {
    return unwrap(await api.POST('/api/sales/delivery-notes/generate', { body: { transactionTypeId, picks: [...picks], docDate } }));
  },
  async saveNote(body: SaveNote) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/delivery-notes', { body }))
      : unwrap(await api.PUT('/api/sales/delivery-notes/{id}', { ...byId(body.id), body }));
  },
  async deleteNote(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/delivery-notes/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async validateNote(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/delivery-notes/{id}/validate', { ...byId(id), body: { id, rowVersion } }));
  },
  async reverseNote(transactionTypeId: number, picks: readonly GenPick[], reasonId: number, reasonNote: string | null) {
    return unwrap(await api.POST('/api/sales/delivery-notes/reverse', { body: { transactionTypeId, picks: [...picks], reasonId, reasonNote } }));
  },
  async dispatchNote(id: number) {
    return unwrap(await api.POST('/api/sales/delivery-notes/{id}/dispatch', { ...byId(id), body: { id, dispatchAt: null } }));
  },
  async confirmNote(
    id: number,
    deliveredAt: string,
    receivedByName: string | null,
    lines: readonly { lineId: number; receivedQtyBase: number; reasonId: number | null }[],
    rowVersion: string,
  ) {
    return unwrap(
      await api.POST('/api/sales/delivery-notes/{id}/confirm', {
        ...byId(id),
        body: {
          id,
          deliveredAt,
          receivedByName,
          podAttachmentId: null,
          lines: lines.map((l) => ({ ...l, receivedQtyBase: decimalOf(l.receivedQtyBase) })),
          rowVersion,
        },
      }),
    );
  },
  async setTransport(
    id: number,
    body: {
      carrierPartnerId: number | null;
      vehicleNo: string | null;
      trailerNo: string | null;
      driverName: string | null;
      delegateName: string | null;
      delegateIdDocument: string | null;
    },
    rowVersion: string,
  ) {
    return unwrap(await api.PUT('/api/sales/delivery-notes/{id}/transport', { ...byId(id), body: { id, ...body, rowVersion } }));
  },
  async requestUit(id: number) {
    return unwrap(await api.POST('/api/sales/delivery-notes/{id}/etransport/request', { ...byId(id), body: { deliveryNoteId: id } }));
  },
  async recordUit(id: number, uit: string, validUntil: string) {
    return unwrap(await api.POST('/api/sales/delivery-notes/{id}/etransport/uit', { ...byId(id), body: { deliveryNoteId: id, uit, validUntil } }));
  },
  async generateOrder(transactionTypeId: number, picks: readonly GenPick[], plannedDate: string | null, noteToWarehouse: string | null) {
    return unwrap(
      await api.POST('/api/sales/delivery-orders/generate', {
        body: { transactionTypeId, picks: [...picks], plannedDate, assignedToUserId: null, noteToWarehouse },
      }),
    );
  },
  async saveOrder(
    id: number,
    body: {
      plannedDate: string;
      priority: number | null;
      packagesCount: number | null;
      palletsCount: number | null;
      grossWeightKg: number | null;
      noteToWarehouse: string | null;
      lines: { salesOrderLineId: number; qtyBase: number }[] | null;
    },
    rowVersion: string,
  ) {
    return unwrap(
      await api.PUT('/api/sales/delivery-orders/{id}', {
        ...byId(id),
        body: {
          id,
          assignedToUserId: null,
          volumeM3: null,
          ...body,
          grossWeightKg: decimalOrNull(body.grossWeightKg),
          lines: body.lines?.map((l) => ({ ...l, qtyBase: decimalOf(l.qtyBase) })) ?? null,
          rowVersion,
        },
      }),
    );
  },
  async orderAction(action: 'release' | 'withdraw' | 'cancel' | 'complete' | 'reopen', id: number, rowVersion: string) {
    const body = { id, rowVersion };
    switch (action) {
      case 'release':
        return unwrap(await api.POST('/api/sales/delivery-orders/{id}/release', { ...byId(id), body }));
      case 'withdraw':
        return unwrap(await api.POST('/api/sales/delivery-orders/{id}/withdraw', { ...byId(id), body }));
      case 'cancel':
        return unwrap(await api.POST('/api/sales/delivery-orders/{id}/cancel', { ...byId(id), body }));
      case 'complete':
        return unwrap(await api.POST('/api/sales/delivery-orders/{id}/complete', { ...byId(id), body }));
      default:
        return unwrap(await api.POST('/api/sales/delivery-orders/{id}/reopen', { ...byId(id), body }));
    }
  },
  async deleteOrder(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/delivery-orders/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async recordPick(id: number, lines: readonly PickLineInput[]) {
    return unwrap(await api.POST('/api/sales/delivery-orders/{id}/pick', { ...byId(id), body: { id, lines: [...lines] } }));
  },
  async notesFromOrder(id: number) {
    return unwrap(await api.POST('/api/sales/delivery-orders/{id}/notes', { ...byId(id), body: { id, transactionTypeId: null, docDate: null } }));
  },
  async savePlan(body: SavePlan) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/delivery-plans', { body }))
      : unwrap(await api.PUT('/api/sales/delivery-plans/{id}', { ...byId(body.id), body }));
  },
  async planAction(action: 'load' | 'dispatch' | 'complete', id: number, rowVersion: string) {
    switch (action) {
      case 'load':
        return unwrap(await api.POST('/api/sales/delivery-plans/{id}/load', { ...byId(id), body: { id, rowVersion } }));
      case 'dispatch':
        return unwrap(await api.POST('/api/sales/delivery-plans/{id}/dispatch', { ...byId(id), body: { id, rowVersion, dispatchAt: null } }));
      default:
        return unwrap(await api.POST('/api/sales/delivery-plans/{id}/complete', { ...byId(id), body: { id, rowVersion } }));
    }
  },
  async saveVehicle(body: SaveVehicle) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/vehicles', { body }))
      : unwrap(await api.PUT('/api/sales/vehicles/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveRule(body: SaveETransportRule) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/etransport/rules', { body }))
      : unwrap(await api.PUT('/api/sales/etransport/rules/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveReport(body: SaveConsignmentReport) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/consignment/reports', { body }))
      : unwrap(await api.PUT('/api/sales/consignment/reports/{id}', { ...byId(body.id), body }));
  },
  async validateReport(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/consignment/reports/{id}/validate', { ...byId(id), body: { id, rowVersion } }));
  },
  async deleteReport(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/consignment/reports/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
  async saveSettings(body: SaveDeliverySettings) {
    return unwrap(await api.PUT('/api/sales/delivery-settings', { body }));
  },
};

// ---------- Regulile ecranelor (testate in delivery.test.ts) ----------

/** Restul liber al liniei comenzii: deschis, fara avizele in ciorna si fara ce e in pregatire pe dispozitii. */
export const freeQty = (l: { openQtyBase?: number | string; draftDeliveryQtyBase: number | string; preparingQtyBase: number | string }) =>
  Math.max(0, Math.round((Number(l.openQtyBase ?? 0) - Number(l.draftDeliveryQtyBase) - Number(l.preparingQtyBase)) * 1e6) / 1e6);

/** Liniile de articol ale comenzii cu rest liber, ca alegeri pentru aviz sau dispozitie (cantitatea in UM de baza). */
export function orderPicks(
  orderId: number,
  lines: readonly { id: number; kind: number; openQtyBase?: number | string; draftDeliveryQtyBase: number | string; preparingQtyBase: number | string }[],
): GenPick[] {
  return lines
    .filter((l) => l.kind === 1 && freeQty(l) > 0)
    .map((l) => ({
      sourceDocumentType: 'Sales.Order',
      sourceDocumentId: orderId,
      sourceLineId: l.id,
      qty: decimalOf(freeQty(l)),
      amount: null,
      amountRon: null,
    }));
}

/** Alegerile stornarii: liniile avizului cu cantitatea ceruta (pozitiva, cel mult cat se mai poate storna). */
export function reversalPicks(noteId: number, lines: readonly NoteLine[], qty: Readonly<Record<number, number>>): GenPick[] {
  return lines.flatMap((l) => {
    const value = qty[l.id] ?? 0;
    const max = l.reversibleQtyBase ?? Number(l.qtyBase) - Number(l.reversedQtyBase);
    return value > 0 && value <= Number(max)
      ? [{ sourceDocumentType: 'Sales.DeliveryNote', sourceDocumentId: noteId, sourceLineId: l.id, qty: decimalOf(value), amount: null, amountRon: null }]
      : [];
  });
}

/** Confirmarea livrarii: o linie primita sub livrat cere motiv; peste livrat e eroare. */
export function receiptIssues(lines: readonly NoteLine[], received: Readonly<Record<number, number>>, reasons: Readonly<Record<number, number | undefined>>) {
  return {
    over: lines.filter((l) => (received[l.id] ?? Number(l.qtyBase)) > Number(l.qtyBase)).map((l) => l.id),
    missingReason: lines.filter((l) => (received[l.id] ?? Number(l.qtyBase)) < Number(l.qtyBase) && reasons[l.id] === undefined).map((l) => l.id),
  };
}

/** Diferenta de pregatire a liniei dispozitiei: cerut minus pregatit (pozitiv = lipsa). */
export const pickShortage = (line: Pick<OrderLine, 'qtyRequested' | 'qtyPicked'>) => Number(line.qtyRequested) - Number(line.qtyPicked);

/** Incarcatura planului fata de capacitatea vehiculului, in procente (null fara capacitate). */
export function loadPct(totalKg: number, capacityKg: number | null | undefined): number | null {
  return capacityKg == null || capacityKg <= 0 ? null : Math.round((totalKg / capacityKg) * 100);
}

/** Avizele nefacturate grupate pe client, cu totalul si cea mai mare alerta (0 normal, 1 peste zilele de alerta, 2 luna trecuta). */
export function uninvoicedByCustomer(rows: readonly Uninvoiced[]) {
  const groups = new Map<number, { partnerId: number; partnerName: string; rows: Uninvoiced[]; totalRon: number; alert: number }>();
  for (const r of rows) {
    const g = groups.get(r.partnerId) ?? { partnerId: r.partnerId, partnerName: r.partnerName, rows: [], totalRon: 0, alert: 0 };
    g.rows.push(r);
    g.totalRon = Math.round((g.totalRon + Number(r.totalAmountRon)) * 100) / 100;
    g.alert = Math.max(g.alert, r.alertKind);
    groups.set(r.partnerId, g);
  }
  return [...groups.values()].sort((a, b) => b.alert - a.alert || b.totalRon - a.totalRon);
}
