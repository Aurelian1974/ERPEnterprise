import { describe, expect, it } from 'vitest';
import { reportLines } from './ConsignmentPage';
import {
  freeQty,
  loadPct,
  orderPicks,
  receiptIssues,
  reversalPicks,
  uninvoicedByCustomer,
  type ConsignmentStock,
  type NoteLine,
  type OrderDetail,
  type Uninvoiced,
} from './deliveryApi';
import { manualNoteErrors } from './DeliveryNotesPages';
import { pickPayload } from './DeliveryOrdersPages';
import { ruleErrors } from './DeliverySettingsTab';

const noteLine = (id: number, qtyBase: number, reversedQtyBase = 0) => ({ id, qtyBase, reversedQtyBase, reversibleQtyBase: null }) as unknown as NoteLine;

describe('restul liber al comenzii (V4 3.1)', () => {
  it('scade avizele in ciorna si pregatirea', () => {
    expect(freeQty({ openQtyBase: 10, draftDeliveryQtyBase: 3, preparingQtyBase: 2 })).toBe(5);
    expect(freeQty({ openQtyBase: 2, draftDeliveryQtyBase: 3, preparingQtyBase: 0 })).toBe(0);
  });

  it('alege doar liniile de articol cu rest', () => {
    const picks = orderPicks(7, [
      { id: 1, kind: 1, openQtyBase: 4, draftDeliveryQtyBase: 0, preparingQtyBase: 0 },
      { id: 2, kind: 2, openQtyBase: 4, draftDeliveryQtyBase: 0, preparingQtyBase: 0 },
      { id: 3, kind: 1, openQtyBase: 4, draftDeliveryQtyBase: 4, preparingQtyBase: 0 },
    ]);
    expect(picks).toEqual([{ sourceDocumentType: 'Sales.Order', sourceDocumentId: 7, sourceLineId: 1, qty: '4', amount: null, amountRon: null }]);
  });
});

describe('stornarea si confirmarea avizului', () => {
  it('stornarea ia doar cantitati pozitive, cel mult cat se mai poate storna', () => {
    const lines = [noteLine(1, 10, 4), noteLine(2, 5)];
    expect(reversalPicks(9, lines, { 1: 6, 2: 0 }).map((p) => [p.sourceLineId, p.qty])).toEqual([[1, '6']]);
    expect(reversalPicks(9, lines, { 1: 7 })).toEqual([]);
  });

  it('primirea sub livrat cere motiv, peste livrat e eroare', () => {
    const lines = [noteLine(1, 10), noteLine(2, 5), noteLine(3, 2)];
    expect(receiptIssues(lines, { 1: 8, 2: 6 }, {})).toEqual({ over: [2], missingReason: [1] });
    expect(receiptIssues(lines, { 1: 8 }, { 1: 3 })).toEqual({ over: [], missingReason: [] });
  });
});

describe('pregatirea dispozitiei (V4 3.3)', () => {
  const order = {
    lines: [
      { id: 1, qtyRequested: 10, differenceReasonId: null },
      { id: 2, qtyRequested: 4, differenceReasonId: null },
    ],
    picks: [
      { id: 11, lineId: 1, lotId: 5, serialId: null, lotCode: 'L5', expiryDate: null, qtyProposed: 6, qtyPicked: null },
      { id: 12, lineId: 1, lotId: 6, serialId: null, lotCode: 'L6', expiryDate: null, qtyProposed: 4, qtyPicked: null },
      { id: 21, lineId: 2, lotId: null, serialId: null, lotCode: null, expiryDate: null, qtyProposed: 4, qtyPicked: null },
    ],
  } as unknown as OrderDetail;

  it('fara modificari ia cantitatea propusa', () => {
    const r = pickPayload(order, { qty: {}, reason: {} });
    expect(r.over).toEqual([]);
    expect(r.missingReason).toEqual([]);
    expect(r.lines[0]?.picks.map((p) => p.qtyPicked)).toEqual(['6', '4']);
  });

  it('lipsa cere motiv, surplusul si valorile negative sunt refuzate', () => {
    expect(pickPayload(order, { qty: { 12: '2' }, reason: {} }).missingReason).toEqual([1]);
    const withReason = pickPayload(order, { qty: { 12: '2' }, reason: { 1: 3 } });
    expect(withReason.missingReason).toEqual([]);
    expect(withReason.lines[0]?.differenceReasonId).toBe(3);
    expect(pickPayload(order, { qty: { 21: '5' }, reason: {} }).over).toEqual([2]);
    expect(pickPayload(order, { qty: { 21: '-1' }, reason: {} }).invalid).toEqual([2]);
  });
});

describe('planul, avizele nefacturate, consignatia', () => {
  it('incarcarea in procente doar cu capacitate', () => {
    expect(loadPct(1750, 3500)).toBe(50);
    expect(loadPct(100, null)).toBeNull();
    expect(loadPct(100, 0)).toBeNull();
  });

  it('grupeaza nefacturatele pe client, intai alertele', () => {
    const rows = [
      { partnerId: 1, partnerName: 'A', totalAmountRon: 100, alertKind: 0 },
      { partnerId: 2, partnerName: 'B', totalAmountRon: 50, alertKind: 2 },
      { partnerId: 1, partnerName: 'A', totalAmountRon: 20.1, alertKind: 1 },
    ] as unknown as Uninvoiced[];
    const groups = uninvoicedByCustomer(rows);
    expect(groups.map((g) => [g.partnerId, g.totalRon, g.alert])).toEqual([
      [2, 50, 2],
      [1, 120.1, 1],
    ]);
  });

  it('raportul de consum ignora golurile si refuza peste disponibil', () => {
    const stock = [
      { itemVariantId: 1, availableQtyBase: 5 },
      { itemVariantId: 2, availableQtyBase: 3 },
      { itemVariantId: 3, availableQtyBase: 3 },
    ] as unknown as ConsignmentStock[];
    expect(reportLines(stock, { 1: '2', 2: '4', 3: ' ' })).toEqual({ lines: [{ itemVariantId: 1, qtyBase: 2 }], bad: [2] });
  });

  it('avizul fara comanda si de consignatie', () => {
    const base = {
      partner: { id: 1, name: 'A' },
      warehouseId: 2,
      consignmentWarehouseId: undefined,
      docDate: '2026-12-04',
      vehicleNo: '',
      driverName: '',
      printValues: true,
      note: '',
      lines: [{ key: 1, variant: { id: 3, label: 'X' }, qty: '2', price: '', discount: '' }],
    };
    expect(manualNoteErrors(base, false)).toEqual({ partner: false, warehouse: false, consignment: false, lines: false });
    expect(manualNoteErrors(base, true).consignment).toBe(true);
    expect(manualNoteErrors({ ...base, consignmentWarehouseId: 2 }, true).consignment).toBe(true);
    expect(manualNoteErrors({ ...base, lines: [{ key: 1, variant: { id: 3, label: 'X' }, qty: '2', price: '', discount: '120' }] }, false).lines).toBe(true);
  });

  it('regula e-Transport: cod, praguri, perioada', () => {
    const value = {
      id: null,
      code: 'R',
      name: 'Regula',
      scope: 1,
      cnCodePrefixes: null,
      minGrossWeightKg: '0',
      minValueRon: '0',
      thresholdBasis: 1,
      validFrom: '2026-01-01',
      validTo: null,
      isActive: true,
      rowVersion: null,
    };
    expect(ruleErrors({ value, weight: '500', amount: '10000' })).toEqual([]);
    expect(ruleErrors({ value: { ...value, code: ' ' }, weight: '-1', amount: '0' })).toEqual(['required', 'threshold']);
    expect(ruleErrors({ value: { ...value, validTo: '2025-12-31' }, weight: '0', amount: '0' })).toEqual(['period']);
  });
});
