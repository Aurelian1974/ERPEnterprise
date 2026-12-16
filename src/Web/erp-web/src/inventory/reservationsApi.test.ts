import { describe, expect, it } from 'vitest';
import {
  availabilityTotals,
  projectedDaysToShow,
  ReservationKind,
  ReservationStatus,
  takeOverCandidates,
  type AvailabilityRow,
  type ProjectedView,
  type ReservationItem,
} from './reservationsApi';

const reservation = (over: Partial<ReservationItem>): ReservationItem => ({
  id: 1,
  kind: ReservationKind.Firm,
  status: ReservationStatus.Active,
  warehouseId: 10,
  warehouseCode: 'DEP-CJ',
  depotId: null,
  itemVariantId: 5,
  variantCode: 'APA05',
  variantName: 'Apă minerală 0,5 L',
  lotId: null,
  lotCode: null,
  serialId: null,
  serialNo: null,
  sourceModule: 'SALES',
  sourceDocumentType: 'CV',
  sourceDocumentId: 4421,
  sourceLineId: 1,
  partnerId: null,
  partnerName: null,
  requiredDate: '2026-12-02',
  priority: 5,
  qtyRequested: '3000',
  qtyReserved: '3000',
  qtyWaiting: '0',
  qtyConsumed: '0',
  expiresAt: null,
  createdAt: '2026-11-26T10:00:00Z',
  reason: null,
  rowVersion: 'AAAAAAAAB9E=',
  ...over,
});

describe('takeOverCandidates', () => {
  it('offers firm open reservations on the same key, latest delivery and lowest priority first (s5-05)', () => {
    const target = reservation({ id: 99, sourceDocumentId: 4436, qtyReserved: '0', qtyWaiting: '480', requiredDate: '2026-11-27' });
    const rows = [
      target,
      reservation({ id: 2, sourceDocumentId: 4433, qtyReserved: '360', requiredDate: '2026-11-28' }),
      reservation({ id: 3, sourceDocumentId: 4421, requiredDate: '2026-12-02' }),
      reservation({ id: 4, sourceDocumentId: 820, requiredDate: '2026-11-28', priority: 7 }),
      reservation({ id: 5, kind: ReservationKind.Tentative }),
      reservation({ id: 6, status: ReservationStatus.Delivered }),
      reservation({ id: 7, warehouseId: 11 }),
      reservation({ id: 8, serialId: 3, qtyReserved: '1' }),
      reservation({ id: 9, qtyReserved: '0', qtyWaiting: '50' }),
    ];

    expect(takeOverCandidates(target, rows).map((r) => r.id)).toEqual([3, 4, 2]);
  });
});

describe('availabilityTotals', () => {
  it('sums the invariant quantities of all warehouses (s5-01 cards)', () => {
    const row = (onHand: string, unavailable: string, reserved: string, available: string, waiting: string, inTransitIn: string): AvailabilityRow => ({
      warehouseId: 1,
      warehouseCode: 'X',
      warehouseName: 'X',
      depotId: null,
      isBlocked: false,
      onHand,
      unavailable,
      reserved,
      available,
      waiting,
      inTransitIn,
    });
    expect(availabilityTotals([row('9600', '0', '1200', '8400', '0', '0'), row('5760', '1920', '3840', '0', '240', '1200')])).toEqual({
      onHand: '15360',
      unavailable: '1920',
      reserved: '5040',
      available: '8400',
      waiting: '240',
      inTransit: '1200',
    });
  });
});

describe('projectedDaysToShow', () => {
  it('keeps the first day, the days with flows and the day the projection turns negative', () => {
    const day = (d: string, projected: string, isNegative = false) => ({ day: d, incoming: '0', outgoing: '0', projected, isNegative });
    const view: ProjectedView = {
      warehouseId: 1,
      itemVariantId: 5,
      availableToday: '0',
      firstNegativeDay: '2026-12-01',
      days: [day('2026-11-26', '0'), day('2026-11-27', '1200'), day('2026-11-28', '1200'), day('2026-12-01', '-640', true), day('2026-12-02', '-640', true)],
      flows: [{ day: '2026-11-27', kind: 1, reference: 'NP 000812', incoming: '1200', outgoing: '0', isFlagged: false }],
    };
    expect(projectedDaysToShow(view).map((d) => d.day)).toEqual(['2026-11-26', '2026-11-27', '2026-12-01']);
  });
});
