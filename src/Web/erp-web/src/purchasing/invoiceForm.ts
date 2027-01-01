import type { FieldErrors } from 'react-hook-form';
import { z } from 'zod';
import { ApiError } from '../api/problem';
import { required } from '../components/forms';
import { compareDecimals, decimalText } from '../format/money';
import { decimalForApi, isMoney, isQuantity, optionalDecimalForApi, typedDecimal } from '../format/typedNumber';
import { t } from '../i18n';
import { InvoiceStatus, makesReceipt, type InvoiceDetail, type InvoiceLine, type InvoicePreview, type PreviewInvoice, type SaveInvoice } from './invoicesApi';

// Formularul facturii de furnizor scrise în ecran (02.04 A5 4.2, 4.6; R315): factura nouă și ciorna fără linii din NIR, din comandă, din altă factură sau de avans.
// Verificările sunt de formă; perioada, dublura, cursul și toleranța TVA-ului le verifică serverul.

/** Linia salvată din care pornește una din formular: cu același articol și UM rămâne ea, cu valoarea, felul și repartizarea ei; altfel pleacă o linie nouă. */
type SavedLine = Pick<
  InvoiceLine,
  | 'id'
  | 'itemVariantId'
  | 'itemId'
  | 'variantCode'
  | 'variantName'
  | 'uomId'
  | 'vatRateId'
  | 'vatOperationType'
  | 'costCenterId'
  | 'costCenterCode'
  | 'projectId'
  | 'projectCode'
>;

const withoutMinus = (text: string) => text.trim().replace(/^-/, '');
/** Suma cu semn: factura cu minus (o scădere fără notă de credit) are totalul și TVA-ul negative. */
const isSignedMoney = (text: string) => isMoney(withoutMinus(text));
const isSignedQuantity = (text: string) => isQuantity(withoutMinus(text)) && compareDecimals(typedDecimal(text)) !== 0;
const isDiscount = (text: string) => text.trim() === '' || (isQuantity(text) && compareDecimals(typedDecimal(text), '100') <= 0);

const id = z.number().nullable();
const chosen = id.refine((v) => v !== null, t('common.required'));
const typed = (isValid: (text: string) => boolean) => z.string().refine(isValid, t('purch.order.edit.err.invalid'));

/** O linie a formularului; numerele se țin ca text, în format românesc, până la trimitere. */
const lineSchema = z
  .object({
    key: z.number(),
    saved: z.custom<SavedLine | null>(),
    itemVariantId: chosen,
    itemId: id,
    variantLabel: z.string(),
    uomId: id,
    qty: typed(isSignedQuantity),
    unitPrice: typed(isQuantity),
    discountPct: typed(isDiscount),
    /** Null = cota articolului. */
    vatRateId: id,
    costCenterId: id,
    projectId: id,
    notes: z.string().nullable(),
  })
  .superRefine((l, ctx) => {
    // Fără UM (articolul nu s-a putut citi), serverul ar pune UM-ul de cumpărare al furnizorului, iar cantitatea ar însemna altceva.
    if (l.itemVariantId !== null && l.uomId === null) ctx.addIssue({ code: 'custom', path: ['uomId'], message: t('common.required') });
  });
export type InvoiceLineDraft = z.input<typeof lineSchema>;

export const invoiceSchema = z
  .object({
    id,
    rowVersion: z.string().nullable(),
    partnerId: chosen,
    partnerName: z.string(),
    supplierDocNo: required,
    documentDate: required,
    receivedDate: z.string(),
    /** Gol = data facturii sau prima zi deschisă, puse de server. */
    accountingDate: z.string(),
    /** Goală = data facturii + termenul de plată al furnizorului, pus de server. */
    dueDate: z.string(),
    /** Gol = moneda furnizorului. */
    currencyCode: z.string(),
    controlTotal: typed((text) => text.trim() === '' || isSignedMoney(text)),
    notes: z.string(),
    warehouseId: id,
    lines: z.array(lineSchema).min(1, t('purch.invoice.edit.noLines')),
    /** TVA-ul scris de furnizor, pe cotă și tip (`vatKey`); pe cel lipsă îl calculează serverul. */
    vat: z.record(z.string(), z.object({ vatRateId: z.number(), vatOperationType: z.string(), text: typed(isSignedMoney) })),
    /** Datele e-Factura salvate pe factură, fără câmp în formular; pleacă înapoi neschimbate. */
    kept: z.object({ eInvoiceStatus: id, eInvoiceIndexNo: z.string().nullable() }),
  })
  .superRefine((d, ctx) => {
    for (const field of ['accountingDate', 'dueDate'] as const) {
      if (d[field] !== '' && d[field] < d.documentDate) ctx.addIssue({ code: 'custom', path: [field], message: t('purch.invoice.edit.beforeDocument') });
    }
  });
/** Valorile formularului, așa cum sunt scrise. */
export type InvoiceDraft = z.input<typeof invoiceSchema>;
/** Cele verificate, gata de trimis. */
export type InvoiceValues = z.output<typeof invoiceSchema>;
type TypedVat = InvoiceDraft['vat'];

let lineKey = 0;
export const emptyInvoiceLine = (): InvoiceLineDraft => ({
  key: ++lineKey,
  saved: null,
  itemVariantId: null,
  itemId: null,
  variantLabel: '',
  uomId: null,
  qty: '',
  unitPrice: '',
  discountPct: '',
  vatRateId: null,
  costCenterId: null,
  projectId: null,
  notes: null,
});

export const newInvoiceDraft = (today: string): InvoiceDraft => ({
  id: null,
  rowVersion: null,
  partnerId: null,
  partnerName: '',
  supplierDocNo: '',
  documentDate: today,
  receivedDate: today,
  accountingDate: '',
  dueDate: '',
  currencyCode: '',
  controlTotal: '',
  notes: '',
  warehouseId: null,
  lines: [emptyInvoiceLine()],
  vat: {},
  kept: { eInvoiceStatus: null, eInvoiceIndexNo: null },
});

/** Factura primită prin e-Factura: furnizorul, numărul, data, moneda și totalul de control sunt ale documentului electronic și nu se schimbă. */
export const isFromEInvoice = (d: InvoiceDraft) => d.kept.eInvoiceStatus === 4;

/** Ciorna care se modifică din formular: factură (nu avans sau notă) fără linii luate din alt document și fără regularizări de avans. */
export const isEditableInvoice = ({ header, lines }: InvoiceDetail) =>
  header.status === InvoiceStatus.draft &&
  header.docKind === 1 &&
  lines.every((l) => l.sourceDocumentType == null && l.sourceLineId == null && l.advanceInvoiceId == null && l.lineKind !== 4);

export const vatKey = (v: { readonly vatRateId: number; readonly vatOperationType: string }) => `${v.vatRateId}/${v.vatOperationType}`;

/** Articolul liniei salvate, cu UM-ul și cota ei. */
const savedItem = (l: SavedLine) => ({
  itemVariantId: l.itemVariantId,
  itemId: l.itemId,
  variantLabel: `${l.variantCode} · ${l.variantName}`,
  uomId: l.uomId,
  vatRateId: l.vatRateId,
});

export function draftOfInvoice({ header: h, lines, vat, schedule }: InvoiceDetail): InvoiceDraft {
  return {
    id: h.id,
    rowVersion: h.rowVersion,
    partnerId: h.partnerId,
    partnerName: h.partnerName,
    supplierDocNo: h.supplierDocNo,
    documentDate: h.documentDate,
    receivedDate: h.receivedDate ?? '',
    accountingDate: h.accountingDate === h.documentDate ? '' : h.accountingDate,
    dueDate: schedule[0]?.dueDate ?? '',
    currencyCode: h.currencyCode,
    controlTotal: h.supplierTotalAmount == null ? '' : decimalText(h.supplierTotalAmount),
    notes: h.notes ?? '',
    warehouseId: h.warehouseId,
    lines: lines.map((l) => ({
      key: ++lineKey,
      saved: l,
      ...savedItem(l),
      qty: decimalText(l.qty),
      unitPrice: decimalText(l.unitPrice),
      discountPct: compareDecimals(l.discountPct) === 0 ? '' : decimalText(l.discountPct),
      // Centrul de cost și proiectul din antet n-au câmp în formular: se văd pe liniile care le iau și pleacă pe ele, ca scoaterea lor de pe linie să și însemne ceva.
      costCenterId: l.costCenterId ?? h.costCenterId,
      projectId: l.projectId ?? h.projectId,
      notes: l.notes,
    })),
    vat: Object.fromEntries(
      vat.flatMap((v) =>
        v.vatDocument == null ? [] : [[vatKey(v), { vatRateId: v.vatRateId, vatOperationType: v.vatOperationType, text: decimalText(v.vatDocument) }]],
      ),
    ),
    // Starea e-Factura a facturii primite din SPV e a documentului; la celelalte o pune serverul, după țara furnizorului.
    kept: { eInvoiceStatus: h.eInvoiceStatus === 4 ? 4 : null, eInvoiceIndexNo: h.eInvoiceIndexNo },
  };
}

/** Linia salvată care rămâne: același articol, în aceeași UM. */
export const savedLineOf = (l: InvoiceLineDraft): SavedLine | null =>
  l.saved !== null && l.saved.itemVariantId === l.itemVariantId && l.saved.uomId === l.uomId ? l.saved : null;

/** Cota liniei: cea aleasă, altfel cea salvată pe ea; null = a articolului. */
export const vatRateOf = (l: InvoiceLineDraft): number | null => l.vatRateId ?? savedLineOf(l)?.vatRateId ?? null;

const isComplete = (l: InvoiceLineDraft) => lineSchema.safeParse(l).success;

/**
 * Formularul are greșeli care se văd. TVA-ul scris greșit la o cotă care nu mai e pe nicio linie (`shownVat`) nu se vede, deci nu se anunță și nici nu oprește salvarea
 * (`withoutHiddenVat`).
 */
export const hasShownErrors = ({ vat, ...others }: FieldErrors<InvoiceDraft>, shownVat: readonly string[]) =>
  Object.keys(others).length > 0 || shownVat.some((key) => vat?.[key] !== undefined);

/** TVA-ul furnizorului fără textele greșite de la cotele care nu se văd: ele nu ajung oricum la server. */
export const withoutHiddenVat = (vat: TypedVat, shownVat: readonly string[]): TypedVat =>
  Object.fromEntries(Object.entries(vat).filter(([key, { text }]) => shownVat.includes(key) || isSignedMoney(text)));

/** TVA-ul scris pe o cotă; textul șters scoate cota, deci formularul revine la ce era. */
export function withVat(vat: TypedVat, v: InvoicePreview['vat'][number], text: string): TypedVat {
  const others = Object.fromEntries(Object.entries(vat).filter(([key]) => key !== vatKey(v)));
  return text.trim() === '' ? others : { ...others, [vatKey(v)]: { vatRateId: v.vatRateId, vatOperationType: v.vatOperationType, text } };
}

const REVERSE_CHARGE = 'A-AE';
/** Tipurile fără TVA pe factură (taxarea inversă și importul): cota lor e a articolului, nu a documentului electronic. */
const RATE_OF_ITEM: readonly string[] = [REVERSE_CHARGE, 'A-IC-B', 'A-IC-S', 'A-IMP'];

/** Cota e a documentului electronic, deci rămâne pe linie și cu alt articol. */
export const keepsRate = (fromEInvoice: boolean, l: InvoiceLineDraft) => fromEInvoice && !(l.saved !== null && RATE_OF_ITEM.includes(l.saved.vatOperationType));

/** Articolul ales pe linie, cu UM-ul lui de ales și cota lui, dacă nu rămâne cea a documentului; cel salvat revine cu tot ce avea, deci nu rămâne o modificare. */
export const withItem = (
  l: InvoiceLineDraft,
  picked: { readonly id: number; readonly label: string; readonly itemId?: number } | undefined,
  keepRate: boolean,
): Partial<InvoiceLineDraft> =>
  l.saved !== null && picked?.id === l.saved.itemVariantId
    ? savedItem(l.saved)
    : {
        itemVariantId: picked?.id ?? null,
        itemId: picked?.itemId ?? null,
        variantLabel: picked?.label ?? '',
        uomId: null,
        ...(keepRate ? {} : { vatRateId: null }),
      };

/** Câmpurile formularului cu numele lor din cerere; erorile liniilor rămân în mesaj, cu numărul liniei pus de server. */
export const INVOICE_FIELDS = ['partnerId', 'supplierDocNo', 'documentDate', 'accountingDate', 'dueDate', 'controlTotal'] as const;

/** Erorile serverului, cu numele câmpurilor din formular: cele ale antetului vin ca „header.dueDate”. */
export function remapInvoiceErrors(error: unknown): unknown {
  if (!(error instanceof ApiError)) return error;
  const nameOf = (field: string) => field.replace(/^header\./, '').replace(/^supplierTotalAmount$/, 'controlTotal');
  const errors = Object.fromEntries(Object.entries(error.fieldErrors).map(([field, messages]) => [nameOf(field), messages]));
  return new ApiError(error.status, { detail: error.message, code: error.code, errors });
}

const toLine =
  (fromEInvoice: boolean) =>
  (l: InvoiceLineDraft): SaveInvoice['lines'][number] => {
    return {
      id: savedLineOf(l)?.id ?? null,
      itemVariantId: l.itemVariantId ?? 0,
      uomId: l.uomId,
      qty: decimalForApi(l.qty),
      unitPrice: decimalForApi(l.unitPrice),
      // Golite în formular, reducerea, centrul de cost și proiectul pleacă 0: lipsa lor ar însemna, pe linia salvată, „ca înainte”.
      discountPct: optionalDecimalForApi(l.discountPct) ?? '0',
      vatRateId: vatRateOf(l),
      // Tipul îl pune serverul; linia pusă în locul uneia cu taxare inversă din e-Factura îl ține pe al ei, fiindcă totalul documentului e fără TVA.
      vatOperationType: fromEInvoice && savedLineOf(l) === null && l.saved?.vatOperationType === REVERSE_CHARGE ? REVERSE_CHARGE : null,
      deductiblePct: null,
      costCenterId: l.costCenterId ?? 0,
      projectId: l.projectId ?? 0,
      notes: l.notes,
    };
  };

const toVat = (vat: TypedVat): SaveInvoice['vat'] =>
  Object.values(vat).flatMap(({ vatRateId, vatOperationType, text }) =>
    isSignedMoney(text) ? [{ vatRateId, vatOperationType, vatDocument: decimalForApi(text) }] : [],
  );

const optional = (text: string) => (text.trim() === '' ? null : text.trim());

export function toSaveInvoice(d: InvoiceDraft): SaveInvoice {
  return {
    id: d.id,
    transactionTypeId: null,
    partnerId: d.partnerId ?? 0,
    currencyCode: optional(d.currencyCode),
    header: {
      supplierDocNo: d.supplierDocNo.trim(),
      documentDate: d.documentDate,
      receivedDate: optional(d.receivedDate),
      accountingDate: optional(d.accountingDate),
      ...d.kept,
      costCenterId: null,
      projectId: null,
      supplierTotalAmount: optionalDecimalForApi(d.controlTotal),
      dueDate: optional(d.dueDate),
      notes: optional(d.notes),
      warehouseId: d.warehouseId,
    },
    lines: d.lines.map(toLine(isFromEInvoice(d))),
    vat: toVat(d.vat),
    rowVersion: d.rowVersion,
  };
}

/** Cererea de previzualizare a liniilor complete, cu cheile lor; null cât lipsesc furnizorul, data sau orice linie completă. */
export function previewOf(d: InvoiceDraft): { readonly keys: readonly number[]; readonly request: PreviewInvoice } | null {
  const ready = d.lines.filter(isComplete);
  if (d.partnerId === null || d.documentDate === '' || ready.length === 0) return null;
  return {
    keys: ready.map((l) => l.key),
    request: {
      id: d.id,
      partnerId: d.partnerId,
      currencyCode: optional(d.currencyCode),
      documentDate: d.documentDate,
      lines: ready.map(toLine(isFromEInvoice(d))),
      vat: toVat(d.vat),
    },
  };
}

/** Totalul de pe factura furnizorului diferă de cel calculat: validarea o va refuza (53405). */
export const totalDiffers = (control: string | null | undefined, calculated: string) => control != null && compareDecimals(control, calculated) !== 0;

/** Totalul de control scris, față de cel previzualizat, când toate liniile sunt în el. */
export function controlDiffers(d: InvoiceDraft, preview: Pick<InvoicePreview, 'totalAmount' | 'lines'> | null | undefined): boolean {
  return (
    preview != null &&
    preview.lines.length === d.lines.length &&
    isSignedMoney(d.controlTotal) &&
    totalDiffers(typedDecimal(d.controlTotal), preview.totalAmount)
  );
}

/** Factura nouă poate avea gestiune dacă firma admite factura cu recepție; ciorna numai dacă e deja una. */
export const takesWarehouse = (invoice: InvoiceDetail | null, allowed: boolean) => (invoice === null ? allowed : makesReceipt(invoice.header.behavior));
