import { decimalOf } from '../format/money';
import { parseDecimal } from './purchasingApi';
import type { DeliveryNoteLineInput, SaveDeliveryNote, SaveReceipt } from './receiptsApi';

/** Documentul furnizorului pe care se face NIR-ul manual (A4 3.2): avizul, factura sau nimic (cere dreptul Purch.Receipt.NoSupplierDoc la validare). */
export const DocKind = { deliveryNote: 1, invoice: 2, none: 3 } as const;

/** O linie a formularului de NIR sau de aviz manual; numerele se tin ca text (format romanesc) pana la trimitere. */
export interface ManualLine {
  readonly key: number;
  readonly itemVariantId: number | null;
  readonly itemId: number | null;
  readonly variantLabel: string;
  readonly uomId: number | null;
  readonly qty: string;
  /** NIR: gol = pretul din lista furnizorului. Aviz: pretul declarat, optional. */
  readonly unitPrice: string;
  readonly lot: string;
  readonly expiry: string;
}

export interface ManualHeader {
  readonly transactionTypeId: number | null;
  readonly partnerId: number | null;
  readonly partnerName: string;
  readonly warehouseId: number | null;
  readonly date: string;
  readonly currencyCode: string;
  readonly docKind: number;
  readonly docNo: string;
  readonly docDate: string;
  readonly vehicleNo: string;
  readonly driverName: string;
  readonly transportUit: string;
  readonly notes: string;
}

let lineKey = 0;
export const emptyManualLine = (): ManualLine => ({
  key: ++lineKey,
  itemVariantId: null,
  itemId: null,
  variantLabel: '',
  uomId: null,
  qty: '',
  unitPrice: '',
  lot: '',
  expiry: '',
});

export const newManualHeader = (today: string, transactionTypeId: number | null): ManualHeader => ({
  transactionTypeId,
  partnerId: null,
  partnerName: '',
  warehouseId: null,
  date: today,
  currencyCode: '',
  docKind: DocKind.deliveryNote,
  docNo: '',
  docDate: today,
  vehicleNo: '',
  driverName: '',
  transportUit: '',
  notes: '',
});

export type ManualField = 'partnerId' | 'warehouseId' | 'date' | 'docNo' | 'docDate' | 'lines' | 'transaction';
export interface ManualErrors {
  readonly header: Partial<Record<ManualField, string>>;
  readonly lines: ReadonlyMap<number, Partial<Record<'variant' | 'qty' | 'price', true>>>;
}

const optional = (text: string) => (text.trim() === '' ? null : text.trim());

/** Validari de formular; regulile de fond (gestiune, stoc, comanda) le aplica serverul. */
export function validateManual(h: ManualHeader, lines: readonly ManualLine[], kind: 'receipt' | 'note'): ManualErrors {
  const header: { -readonly [K in ManualField]?: string } = {};
  if (h.transactionTypeId === null) header.transaction = 'required';
  if (h.partnerId === null) header.partnerId = 'required';
  if (h.warehouseId === null) header.warehouseId = 'required';
  if (h.date === '') header.date = 'required';
  const needsDoc = kind === 'note' || h.docKind !== DocKind.none;
  if (needsDoc && h.docNo.trim() === '') header.docNo = 'required';
  if (needsDoc && h.docDate === '') header.docDate = 'required';
  if (lines.length === 0) header.lines = 'required';
  const lineErrors = new Map<number, Partial<Record<'variant' | 'qty' | 'price', true>>>();
  for (const l of lines) {
    const e: { variant?: true; qty?: true; price?: true } = {};
    if (l.itemVariantId === null) e.variant = true;
    const qty = parseDecimal(l.qty);
    if (Number.isNaN(qty) || qty <= 0) e.qty = true;
    if (l.unitPrice.trim() !== '' && Number.isNaN(parseDecimal(l.unitPrice))) e.price = true;
    if (Object.keys(e).length > 0) lineErrors.set(l.key, e);
  }
  return { header, lines: lineErrors };
}

export const manualHasErrors = (e: ManualErrors) => Object.keys(e.header).length > 0 || e.lines.size > 0;

/** NIR-ul manual (NIR-MAN): cantitatea numarata = acceptata; loturile si termenele se completeaza pe fisa NIR-ului, pe randurile de urmarire. */
export function toSaveManualReceipt(h: ManualHeader, lines: readonly ManualLine[]): SaveReceipt {
  return {
    id: null,
    transactionTypeId: h.transactionTypeId,
    partnerId: h.partnerId ?? 0,
    depotId: null,
    warehouseId: h.warehouseId ?? 0,
    receiptDate: h.date,
    currencyCode: optional(h.currencyCode),
    docKind: h.docKind as SaveReceipt['docKind'],
    supplierDocNo: h.docKind === DocKind.none ? null : optional(h.docNo),
    supplierDocDate: h.docKind === DocKind.none ? null : optional(h.docDate),
    notes: optional(h.notes),
    rowVersion: null,
    lines: lines.map((l) => ({
      id: null,
      itemVariantId: l.itemVariantId ?? 0,
      uomId: l.uomId,
      countedQty: decimalOf(parseDecimal(l.qty)),
      refusedQty: null,
      unitPrice: l.unitPrice.trim() === '' ? null : decimalOf(parseDecimal(l.unitPrice)),
      discountPct: null,
      vatRateId: null,
      costCenterId: null,
      projectId: null,
      closeSourceRemainder: false,
      overToleranceReason: null,
      notes: null,
      tracking: null,
    })),
  };
}

/** Avizul manual (AV-MAN): se inregistreaza la sosire, fara comanda; lotul si termenul declarate se propun la NIR. */
export function toSaveManualNote(h: ManualHeader, lines: readonly ManualLine[]): SaveDeliveryNote {
  return {
    id: null,
    transactionTypeId: h.transactionTypeId,
    partnerId: h.partnerId ?? 0,
    depotId: null,
    warehouseId: h.warehouseId ?? 0,
    supplierDocNo: h.docNo.trim(),
    supplierDocDate: h.docDate,
    arrivedAt: null,
    vehicleNo: optional(h.vehicleNo),
    driverName: optional(h.driverName),
    carrierPartnerId: null,
    transportUit: optional(h.transportUit),
    notes: optional(h.notes),
    rowVersion: null,
    lines: lines.map<DeliveryNoteLineInput>((l) => ({
      itemVariantId: l.itemVariantId ?? 0,
      uomId: l.uomId,
      qty: decimalOf(parseDecimal(l.qty)),
      supplierItemCode: null,
      declaredLotCode: optional(l.lot),
      declaredExpiryDate: optional(l.expiry),
      unitPrice: l.unitPrice.trim() === '' ? null : decimalOf(parseDecimal(l.unitPrice)),
    })),
  };
}
