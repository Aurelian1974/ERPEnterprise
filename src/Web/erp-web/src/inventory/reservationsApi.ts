import { addDecimals } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

type Schemas = components['schemas'];
export type ReservationItem = Schemas['ReservationItemDto'];
export type ReservationDetail = Schemas['ReservationDetailDto'];
export type ReservationLog = Schemas['ReservationLogDto'];
export type AvailabilityRow = Schemas['AvailabilityRowDto'];
export type ProjectedView = Schemas['ProjectedAvailabilityViewDto'];
export type ProjectedDay = Schemas['ProjectedDayDto'];
export type ProjectedFlowRow = Schemas['ProjectedFlowDto'];

/** Starea rezervarii (S5 3.2): 1 activa, 2 in asteptare, 3 partial livrata, 4 livrata, 5 expirata, 6 anulata, 7 neacoperita. */
export const ReservationStatus = { Active: 1, Waiting: 2, PartiallyDelivered: 3, Delivered: 4, Expired: 5, Cancelled: 6, Uncovered: 7 } as const;

/** Felul rezervarii: 1 ferma (blocheaza), 2 provizorie (doar in proiectat). */
export const ReservationKind = { Firm: 1, Tentative: 2 } as const;

const openStatuses: readonly number[] = [
  ReservationStatus.Active,
  ReservationStatus.Waiting,
  ReservationStatus.PartiallyDelivered,
  ReservationStatus.Uncovered,
];

export const isOpen = (status: number): boolean => openStatuses.includes(status);

export const reservationStatusLabel = (status: number): TextKey =>
  (
    ({
      1: 'inv.res.status.active',
      2: 'inv.res.status.waiting',
      3: 'inv.res.status.partial',
      4: 'inv.res.status.delivered',
      5: 'inv.res.status.expired',
      6: 'inv.res.status.cancelled',
      7: 'inv.res.status.uncovered',
    }) as Record<number, TextKey>
  )[status] ?? 'inv.res.status.active';

/** Pastila starii: verde activa, galben in asteptare, rosu neacoperita, gri cele inchise. */
export const reservationStatusTone = (status: number): string =>
  (({ 1: 'ok', 2: 'warn', 3: 'ok', 4: 'off', 5: 'off', 6: 'off', 7: 'bad' }) as Record<number, string>)[status] ?? 'ok';

export const reservationActionLabel = (action: number): TextKey =>
  (
    ({
      1: 'inv.res.action.create',
      2: 'inv.res.action.adjust',
      3: 'inv.res.action.consume',
      4: 'inv.res.action.release',
      5: 'inv.res.action.expire',
      6: 'inv.res.action.cancel',
      7: 'inv.res.action.uncover',
      8: 'inv.res.action.allocate',
      9: 'inv.res.action.takeOver',
      10: 'inv.res.action.extend',
      11: 'inv.res.action.priority',
    }) as Record<number, TextKey>
  )[action] ?? 'inv.res.action.adjust';

export const flowKindLabel = (kind: number): TextKey =>
  (
    ({
      1: 'inv.proj.kind.transit',
      2: 'inv.proj.kind.waiting',
      3: 'inv.proj.kind.tentative',
      4: 'inv.proj.kind.purchase',
      5: 'inv.proj.kind.sales',
      6: 'inv.proj.kind.production',
      7: 'inv.proj.kind.other',
    }) as Record<number, TextKey>
  )[kind] ?? 'inv.proj.kind.other';

/** Referinta documentului sursa: „CV 4433”, sau „Manuală” pentru rezervarile manuale. */
export const sourceLabel = (r: Pick<ReservationItem, 'sourceModule' | 'sourceDocumentType' | 'sourceDocumentId'>, manual: string): string =>
  r.sourceModule === 'MANUAL' ? manual : `${r.sourceDocumentType} ${r.sourceDocumentId}`;

/** Totalurile disponibilului pe gestiuni (cardurile machetei s5-01), cu numerele invariante ale serverului. */
export function availabilityTotals(rows: readonly AvailabilityRow[]): {
  onHand: string;
  unavailable: string;
  reserved: string;
  available: string;
  waiting: string;
  inTransit: string;
} {
  const sum = (pick: (r: AvailabilityRow) => string) => addDecimals(...rows.map(pick));
  return {
    onHand: sum((r) => r.onHand),
    unavailable: sum((r) => r.unavailable),
    reserved: sum((r) => r.reserved),
    available: sum((r) => r.available),
    waiting: sum((r) => r.waiting),
    inTransit: sum((r) => r.inTransitIn),
  };
}

/**
 * Rezervarile de la care se poate prelua pentru o rezervare destinatie (macheta s5-05): ferme, nefinalizate, cu marfa blocata, pe aceeasi gestiune si
 * variante, nu pe serie, alta decat destinatia; intai cele cu livrarea cea mai indepartata, apoi prioritatea cea mai mica (numarul cel mai mare).
 */
export function takeOverCandidates(target: ReservationItem, rows: readonly ReservationItem[]): ReservationItem[] {
  return rows
    .filter(
      (r) =>
        r.id !== target.id &&
        r.kind === ReservationKind.Firm &&
        isOpen(r.status) &&
        Number(r.qtyReserved) > 0 &&
        r.serialId == null &&
        r.warehouseId === target.warehouseId &&
        r.itemVariantId === target.itemVariantId &&
        (target.lotId == null || r.lotId === target.lotId),
    )
    .sort((a, b) => b.requiredDate.localeCompare(a.requiredDate) || b.priority - a.priority || b.id - a.id);
}

/** Zilele de aratat din proiectat (macheta s5-04): prima zi, zilele cu fluxuri si cele in care proiectatul devine negativ. */
export function projectedDaysToShow(view: ProjectedView): ProjectedDay[] {
  const withFlows = new Set(view.flows.map((f) => f.day));
  return view.days.filter((d, i) => i === 0 || withFlows.has(d.day) || (d.isNegative && !view.days[i - 1]?.isNegative));
}

export const reservationKeys = {
  all: ['inventory', 'reservations'] as const,
  list: (warehouse: number | undefined, variant: number | undefined, openOnly: boolean, waitingOnly: boolean) =>
    ['inventory', 'reservations', 'list', warehouse ?? 0, variant ?? 0, openOnly, waitingOnly] as const,
  detail: (id: number) => ['inventory', 'reservations', 'detail', id] as const,
  availability: (variant: number) => ['inventory', 'reservations', 'availability', variant] as const,
  projected: (warehouse: number, variant: number, days: number) => ['inventory', 'reservations', 'projected', warehouse, variant, days] as const,
};

export const useReservations = (warehouse: number | undefined, variant: number | undefined, openOnly: boolean, waitingOnly = false, enabled = true) =>
  useQuery({
    queryKey: reservationKeys.list(warehouse, variant, openOnly, waitingOnly),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/reservations', {
          params: {
            query: {
              ...(warehouse === undefined ? {} : { WarehouseId: warehouse }),
              ...(variant === undefined ? {} : { ItemVariantId: variant }),
              OpenOnly: openOnly,
              WaitingOnly: waitingOnly,
            },
          },
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
    enabled,
  });

export const useReservation = (id: number | undefined) =>
  useQuery({
    queryKey: reservationKeys.detail(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/reservations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });

export const useAvailability = (variant: number | undefined) =>
  useQuery({
    queryKey: reservationKeys.availability(variant ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/availability', { params: { query: { ItemVariantId: variant ?? 0 } }, signal })),
    enabled: variant !== undefined,
    placeholderData: keepPreviousData,
  });

export const useProjected = (warehouse: number | undefined, variant: number | undefined, days: number) =>
  useQuery({
    queryKey: reservationKeys.projected(warehouse ?? 0, variant ?? 0, days),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/availability/projected', {
          params: { query: { WarehouseId: warehouse ?? 0, ItemVariantId: variant ?? 0, Days: days } },
          signal,
        }),
      ),
    enabled: warehouse !== undefined && variant !== undefined,
    placeholderData: keepPreviousData,
  });

export const reservationsApi = {
  async create(body: Schemas['CreateManualReservation']) {
    return unwrap(await api.POST('/api/inventory/reservations', { body }));
  },
  async extend(id: number, expiresAt: string, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/reservations/{id}/extend', { params: { path: { id } }, body: { id, expiresAt, rowVersion } }));
  },
  async priority(id: number, priority: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/reservations/{id}/priority', { params: { path: { id } }, body: { id, priority, rowVersion } }));
  },
  async cancel(id: number, reason: string, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/reservations/{id}/cancel', { params: { path: { id } }, body: { id, reason, rowVersion } }));
  },
  async allocate(id: number) {
    return unwrap(await api.POST('/api/inventory/reservations/{id}/allocate', { params: { path: { id } } }));
  },
  async takeOver(targetId: number, sourceId: number, qty: string, reason: string) {
    return unwrap(
      await api.POST('/api/inventory/reservations/{id}/take-over', {
        params: { path: { id: targetId } },
        body: { sourceId, targetId, qty, reason },
      }),
    );
  },
};

/** Sfarsitul zilei alese (ora Romaniei aproximata ca 23:59 UTC) ca moment de expirare trimis serverului. */
export const expiryFromDate = (isoDate: string): string => `${isoDate}T23:59:00Z`;
