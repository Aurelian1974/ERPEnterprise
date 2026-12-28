import { decimalOf, decimalOrNull } from '../format/money';
import type { components } from '../api/schema';
import type { ApprovalRuleInput } from './needsApi';
import { parseDecimal, wrongSupplierEmail } from './purchasingApi';

type S = components['schemas'];
export type SavePurchaseRequest = S['SavePurchaseRequest'];
export type SaveRfq = S['SaveRfq'];
export type SaveSupplierQuotation = S['SaveSupplierQuotation'];

// Formularele A2 (02.04 A2 3.1, 3.4, 3.5; ecranele a2-01, a2-03, a2-04): referatul, cererea de ofertă manuală (CO-MAN) și oferta manuală (OF-MAN).
// Numerele se țin ca text (format românesc) până la trimitere; regulile de fond (UM-ul din set, seria, aprobarea) le aplică serverul.

/** Felul bunului pe linia necodificată (A2 3.1): 1 stocabil, 2 nestocabil, 3 serviciu, 4 imobilizare. */
export const ITEM_KINDS = [1, 2, 3, 4] as const;
/** Prioritatea referatului: 1 normală, 2 urgentă. */
export const PRIORITIES = [1, 2] as const;

/** O linie comună formularelor: varianta din catalog sau, la referat și la cererea de ofertă, o descriere liberă cu UM-ul. */
export interface FormLine {
  readonly key: number;
  readonly itemVariantId: number | null;
  readonly itemId: number | null;
  readonly variantLabel: string;
  readonly description: string;
  readonly itemKind: number;
  readonly uomId: number | null;
  readonly qty: string;
  /** Referat: prețul estimat (gol = propus de server); cerere: prețul estimat în lei; ofertă: prețul unitar. */
  readonly price: string;
  readonly discountPct: string;
  readonly leadTimeDays: string;
  readonly notes: string;
}

let lineKey = 0;
export const emptyFormLine = (): FormLine => ({
  key: ++lineKey,
  itemVariantId: null,
  itemId: null,
  variantLabel: '',
  description: '',
  itemKind: 1,
  uomId: null,
  qty: '',
  price: '',
  discountPct: '',
  leadTimeDays: '',
  notes: '',
});

export type LineError = Partial<Record<'variant' | 'uom' | 'qty' | 'price' | 'discount' | 'lead', true>>;
export interface FormErrors<F extends string> {
  readonly header: Partial<Record<F | 'lines', true>>;
  readonly lines: ReadonlyMap<number, LineError>;
}

export const hasErrors = <F extends string>(e: FormErrors<F>) => Object.keys(e.header).length > 0 || e.lines.size > 0;

const optional = (text: string) => (text.trim() === '' ? null : text.trim());
const optionalNumber = (text: string) => (text.trim() === '' ? null : parseDecimal(text));
const badNumber = (text: string, min = 0) => text.trim() !== '' && (Number.isNaN(parseDecimal(text)) || parseDecimal(text) < min);
const badInteger = (text: string) => text.trim() !== '' && !/^\d{1,4}$/.test(text.trim());

/** Linia: varianta sau (când se permite) descrierea cu UM-ul; cantitatea pozitivă; numerele opționale valide. */
function lineErrors(l: FormLine, options: { readonly allowFreeText: boolean; readonly priceRequired: boolean }): LineError {
  const e: { -readonly [K in keyof LineError]: true } = {};
  const free = l.itemVariantId === null;
  if (free && (!options.allowFreeText || l.description.trim() === '')) e.variant = true;
  if (free && options.allowFreeText && l.uomId === null) e.uom = true;
  const qty = parseDecimal(l.qty);
  if (Number.isNaN(qty) || qty <= 0) e.qty = true;
  if ((options.priceRequired && l.price.trim() === '') || badNumber(l.price)) e.price = true;
  if (badNumber(l.discountPct) || parseDecimal(l.discountPct) > 100) e.discount = true;
  if (badInteger(l.leadTimeDays)) e.lead = true;
  return e;
}

function collect(lines: readonly FormLine[], check: (l: FormLine) => LineError) {
  const map = new Map<number, LineError>();
  for (const l of lines) {
    const e = check(l);
    if (Object.keys(e).length > 0) map.set(l.key, e);
  }
  return map;
}

// ── Referatul ────────────────────────────────────────────────────────────────

export interface RequestHeader {
  readonly neededBy: string;
  readonly priority: number;
  readonly warehouseId: number | null;
  readonly justification: string;
}

export type RequestField = 'neededBy';

/** Linia necodificată a referatului cere descrierea, UM-ul și prețul estimat (validatorul serverului). */
export function validateRequest(h: RequestHeader, lines: readonly FormLine[]): FormErrors<RequestField> {
  const header: Partial<Record<RequestField | 'lines', true>> = {};
  if (h.neededBy === '') header.neededBy = true;
  if (lines.length === 0) header.lines = true;
  return { header, lines: collect(lines, (l) => lineErrors(l, { allowFreeText: true, priceRequired: l.itemVariantId === null })) };
}

export function toSaveRequest(id: number | null, h: RequestHeader, lines: readonly FormLine[], rowVersion: string | null): SavePurchaseRequest {
  return {
    id,
    requesterUserId: null,
    costCenterId: null,
    projectId: null,
    warehouseId: h.warehouseId,
    neededBy: h.neededBy,
    priority: h.priority,
    justification: optional(h.justification),
    rowVersion,
    lines: lines.map((l) => {
      const free = l.itemVariantId === null;
      return {
        itemVariantId: l.itemVariantId,
        description: free ? optional(l.description) : null,
        itemKind: free ? l.itemKind : null,
        uomId: l.uomId,
        qty: decimalOf(parseDecimal(l.qty)),
        estimatedUnitPrice: decimalOrNull(optionalNumber(l.price)),
        suggestedPartnerId: null,
        neededBy: null,
        warehouseId: null,
        costCenterId: null,
        projectId: null,
        notes: optional(l.notes),
      };
    }),
  };
}

// ── Cererea de ofertă manuală (CO-MAN) ───────────────────────────────────────

export interface RfqSupplier {
  readonly partnerId: number;
  readonly partnerName: string;
  readonly contactEmail: string;
}

export interface RfqHeader {
  readonly responseDueAt: string;
  readonly deliveryWarehouseId: number | null;
  readonly deliveryDate: string;
  readonly currencyCode: string;
  readonly incoterm: string;
  readonly message: string;
}

export type RfqField = 'suppliers' | 'responseDueAt' | 'contactEmail';

/** Adresa scrisă la un furnizor nu e bună; câmpul gol înseamnă adresa din condițiile lui. */
export const wrongContact = (s: RfqSupplier) => wrongSupplierEmail(s.contactEmail);

/** Cererea are cel puțin o linie și un furnizor invitat; termenul de răspuns gol = implicitul din setări. */
export function validateRfq(h: RfqHeader, lines: readonly FormLine[], suppliers: readonly RfqSupplier[]): FormErrors<RfqField> {
  const header: Partial<Record<RfqField | 'lines', true>> = {};
  if (lines.length === 0) header.lines = true;
  if (suppliers.length === 0) header.suppliers = true;
  if (suppliers.some(wrongContact)) header.contactEmail = true;
  if (h.responseDueAt !== '' && h.deliveryDate !== '' && h.responseDueAt > h.deliveryDate) header.responseDueAt = true;
  return { header, lines: collect(lines, (l) => lineErrors(l, { allowFreeText: true, priceRequired: false })) };
}

export function toSaveRfq(h: RfqHeader, lines: readonly FormLine[], suppliers: readonly RfqSupplier[]): SaveRfq {
  return {
    id: null,
    responseDueAt: optional(h.responseDueAt),
    deliveryWarehouseId: h.deliveryWarehouseId,
    deliveryDate: optional(h.deliveryDate),
    currencyCode: optional(h.currencyCode),
    incoterm: optional(h.incoterm),
    messageToSuppliers: optional(h.message),
    language: 'ro',
    rowVersion: null,
    lines: lines.map((l) => ({
      itemVariantId: l.itemVariantId,
      description: l.itemVariantId === null ? optional(l.description) : null,
      uomId: l.uomId,
      qty: decimalOf(parseDecimal(l.qty)),
      neededBy: null,
      specification: optional(l.notes),
      estimatedUnitPriceRon: decimalOrNull(optionalNumber(l.price)),
    })),
    suppliers: suppliers.map((s) => ({ partnerId: s.partnerId, contactEmail: optional(s.contactEmail), language: 'ro' })),
  };
}

/** Un furnizor se invită o singură dată. */
export const addSupplier = (list: readonly RfqSupplier[], s: RfqSupplier): readonly RfqSupplier[] =>
  list.some((x) => x.partnerId === s.partnerId) ? list : [...list, s];

// ── Oferta manuală (OF-MAN) ──────────────────────────────────────────────────

export interface QuotationHeader {
  readonly partnerId: number | null;
  readonly partnerName: string;
  readonly supplierReference: string;
  readonly quoteDate: string;
  readonly validUntil: string;
  readonly currencyCode: string;
  readonly paymentTermDays: string;
  readonly leadTimeDays: string;
  readonly incoterm: string;
  readonly incotermPlace: string;
  readonly freight: string;
  readonly minOrder: string;
  readonly notes: string;
}

export type QuotationField = 'partnerId' | 'quoteDate' | 'validUntil' | 'currencyCode' | 'paymentTermDays' | 'leadTimeDays' | 'freight' | 'minOrder';

/** Oferta are furnizorul, datele (valabilitatea nu e înaintea ofertei), moneda și prețul pe fiecare linie din catalog. */
export function validateQuotation(h: QuotationHeader, lines: readonly FormLine[]): FormErrors<QuotationField> {
  const header: Partial<Record<QuotationField | 'lines', true>> = {};
  if (h.partnerId === null) header.partnerId = true;
  if (h.quoteDate === '') header.quoteDate = true;
  if (h.validUntil === '' || (h.quoteDate !== '' && h.validUntil < h.quoteDate)) header.validUntil = true;
  if (h.currencyCode.trim() === '') header.currencyCode = true;
  if (badInteger(h.paymentTermDays)) header.paymentTermDays = true;
  if (badInteger(h.leadTimeDays)) header.leadTimeDays = true;
  if (badNumber(h.freight)) header.freight = true;
  if (badNumber(h.minOrder)) header.minOrder = true;
  if (lines.length === 0) header.lines = true;
  return { header, lines: collect(lines, (l) => lineErrors(l, { allowFreeText: false, priceRequired: true })) };
}

export function toSaveQuotation(h: QuotationHeader, lines: readonly FormLine[]): SaveSupplierQuotation {
  const int = (text: string) => (text.trim() === '' ? null : Number(text.trim()));
  return {
    id: null,
    partnerId: h.partnerId ?? 0,
    rfqId: null,
    supplierReference: optional(h.supplierReference),
    quoteDate: h.quoteDate,
    validUntil: h.validUntil,
    currencyCode: h.currencyCode.trim(),
    paymentTermDays: int(h.paymentTermDays),
    leadTimeDays: int(h.leadTimeDays),
    incoterm: optional(h.incoterm),
    incotermPlace: optional(h.incotermPlace),
    freightAmount: decimalOf(optionalNumber(h.freight) ?? 0),
    minOrderAmount: decimalOrNull(optionalNumber(h.minOrder)),
    notes: optional(h.notes),
    register: true,
    replaceActive: false,
    rowVersion: null,
    lines: lines.map((l) => ({
      rfqLineId: null,
      itemVariantId: l.itemVariantId,
      description: null,
      uomId: l.uomId,
      qty: decimalOf(parseDecimal(l.qty)),
      minQty: '0',
      unitPrice: decimalOf(parseDecimal(l.price)),
      discountPct: decimalOf(optionalNumber(l.discountPct) ?? 0),
      leadTimeDays: int(l.leadTimeDays),
      isAlternative: false,
      notes: optional(l.notes),
    })),
  };
}

// ── Regulile de aprobare (a2-06) ─────────────────────────────────────────────

export const APPROVER_KINDS = [1, 2, 3] as const;

/** Regula nouă: nivelul general următor (cel mult 3), pragul ultimei reguli generale, aprobator rol, un aprobator. */
export function newRule(rows: readonly ApprovalRuleInput[]): ApprovalRuleInput {
  const general = rows.filter((r) => r.costCenterId === null);
  const last = general.reduce<ApprovalRuleInput | undefined>((best, r) => (best === undefined || r.level > best.level ? r : best), undefined);
  return {
    level: Math.min((last?.level ?? 0) + 1, 3),
    thresholdRon: last?.thresholdRon ?? '0',
    basis: 1,
    costCenterId: null,
    approverKind: 1,
    approverRoleId: null,
    minApprovers: 1,
    userIds: [],
  };
}

export type RuleProblem = 'role' | 'users' | 'level' | 'threshold' | 'min';

/**
 * Ce ar refuza serverul (53106), pe rânduri: rolul lipsă, mai puțini utilizatori decât minimul, nivel în afara 1–3, prag negativ, minim sub 1; plus
 * regulile generale cu niveluri neconsecutive de la 1 sau praguri care nu cresc (raportate pe rândul care strică ordinea).
 */
export function ruleProblems(rows: readonly ApprovalRuleInput[]): ReadonlyMap<number, ReadonlySet<RuleProblem>> {
  const map = new Map<number, Set<RuleProblem>>();
  const add = (i: number, p: RuleProblem) => map.set(i, (map.get(i) ?? new Set<RuleProblem>()).add(p));
  rows.forEach((r, i) => {
    if (r.approverKind === 1 && r.approverRoleId === null) add(i, 'role');
    if (r.approverKind === 2 && (r.userIds?.length ?? 0) < r.minApprovers) add(i, 'users');
    if (!Number.isInteger(r.level) || r.level < 1 || r.level > 3) add(i, 'level');
    if (Number.isNaN(parseDecimal(r.thresholdRon))) add(i, 'threshold');
    if (!Number.isInteger(r.minApprovers) || r.minApprovers < 1) add(i, 'min');
  });
  const general = rows
    .map((r, i) => ({ r, i }))
    .filter((x) => x.r.costCenterId === null)
    .sort((a, b) => a.r.level - b.r.level);
  general.forEach((x, k) => {
    if (x.r.level !== k + 1) add(x.i, 'level');
    const previous = general[k - 1];
    if (previous !== undefined && parseDecimal(x.r.thresholdRon) <= parseDecimal(previous.r.thresholdRon)) add(x.i, 'threshold');
  });
  return map;
}
