import { decimalOf, decimalOrNull } from '../format/money';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { decimalText, parseDecimal } from './purchasingApi';
import type { CustomsDetail, ImportShipment, InvoiceTrade } from './importApi';

// Formularele de editare ale importului (02.04 A6): liniile DVI-ului, datele de comerț exterior ale facturii, ratele vamale, grupurile de țări și dosarul de import.
// Câmpurile se țin ca text (format românesc) și se transformă în corpul cererii abia la salvare; serverul recalculează taxele și TVA-ul.

type CustomsLineInput = components['schemas']['CustomsLineInput'];
type SaveCustoms = components['schemas']['SaveCustomsDeclaration'];
type TradeSave = components['schemas']['InvoiceTradeSave'];
export type DutyRate = components['schemas']['DutyRateDto'];
export type CountryGroup = components['schemas']['CountryGroupDto'];
type SaveDutyRate = components['schemas']['SaveCustomsDutyRate'];
type SaveCountryGroup = components['schemas']['SaveCustomsCountryGroup'];
type SaveShipment = components['schemas']['SaveImportShipment'];

const text = (value: number | string | null | undefined) => (value === null || value === undefined ? '' : decimalText(value));
const code = (value: string) => (value.trim() === '' ? null : value.trim().toUpperCase());
const optional = (value: string) => (value.trim() === '' ? null : value.trim());
/** Număr opțional: gol → null, altfel valoarea (NaN dacă textul e invalid, prins de validare). */
const optionalNumber = (value: string) => (value.trim() === '' ? null : parseDecimal(value));
const invalidOptional = (value: string) => value.trim() !== '' && Number.isNaN(parseDecimal(value));
const invalidRequired = (value: string) => Number.isNaN(parseDecimal(value));

export const CN_PATTERN = /^(\d{8}|\d{10})$/;
export const MRN_PATTERN = /^[A-Z0-9]{18}$/;
export const COUNTRY_PATTERN = /^[A-Z]{2}$/;

export interface CustomsLineDraft {
  key: string;
  id: number | null;
  ncCode: string;
  originCountryCode: string;
  preferenceCode: string;
  proofOfOriginType: string;
  proofOfOriginNo: string;
  netMassKg: string;
  supplementaryQty: string;
  invoiceValueCurrency: string;
  customsValueRon: string;
  dutyRatePct: string;
  dutyRon: string;
  additionalDutyRatePct: string;
  additionalDutyRon: string;
  exciseRon: string;
  otherTaxesRon: string;
  vatRatePct: string;
  vatRon: string;
  invoiceLineIds: number[];
}

export interface CustomsDraft {
  mrn: string;
  declarationDate: string;
  customsOfficeCode: string;
  dispatchCountryCode: string;
  originCountryCode: string;
  preferenceCode: string;
  proofOfOriginType: string;
  proofOfOriginNo: string;
  customsExchangeRate: string;
  customsRegime: string;
  vatPaymentMode: number;
  notes: string;
  brokerPartnerId: number | null;
  lines: CustomsLineDraft[];
  rowVersion: string;
}

let lineSeq = 0;
const newKey = () => `n${String(++lineSeq)}`;

export function emptyCustomsLine(): CustomsLineDraft {
  return {
    key: newKey(),
    id: null,
    ncCode: '',
    originCountryCode: '',
    preferenceCode: '',
    proofOfOriginType: '',
    proofOfOriginNo: '',
    netMassKg: '',
    supplementaryQty: '',
    invoiceValueCurrency: '0',
    customsValueRon: '',
    dutyRatePct: '',
    dutyRon: '',
    additionalDutyRatePct: '',
    additionalDutyRon: '',
    exciseRon: '0',
    otherTaxesRon: '0',
    vatRatePct: '',
    vatRon: '',
    invoiceLineIds: [],
  };
}

/** Ciorna formularului din fișa DVI-ului; legăturile cu liniile facturii vin din sursele liniei și se păstrează la salvare. */
export function customsDraft(detail: CustomsDetail): CustomsDraft {
  const h = detail.header;
  return {
    mrn: h.mrn,
    declarationDate: h.declarationDate,
    customsOfficeCode: h.customsOfficeCode ?? '',
    dispatchCountryCode: h.dispatchCountryCode ?? '',
    originCountryCode: h.originCountryCode ?? '',
    preferenceCode: h.preferenceCode,
    proofOfOriginType: h.proofOfOriginType ?? '',
    proofOfOriginNo: h.proofOfOriginNo ?? '',
    customsExchangeRate: text(h.customsExchangeRate),
    customsRegime: h.customsRegime,
    vatPaymentMode: h.vatPaymentMode,
    notes: h.notes ?? '',
    brokerPartnerId: h.brokerPartnerId ?? null,
    rowVersion: h.rowVersion,
    lines: detail.lines.map((l) => ({
      key: `l${String(l.id)}`,
      id: l.id,
      ncCode: l.ncCode,
      originCountryCode: l.originCountryCode ?? '',
      preferenceCode: l.preferenceCode,
      proofOfOriginType: l.proofOfOriginType ?? '',
      proofOfOriginNo: l.proofOfOriginNo ?? '',
      netMassKg: text(l.netMassKg),
      supplementaryQty: text(l.supplementaryQty),
      invoiceValueCurrency: text(l.invoiceValueCurrency),
      customsValueRon: text(l.customsValueRon),
      dutyRatePct: text(l.dutyRatePct),
      dutyRon: text(l.dutyRon),
      additionalDutyRatePct: text(l.additionalDutyRatePct),
      additionalDutyRon: text(l.additionalDutyRon),
      exciseRon: text(l.exciseRon),
      otherTaxesRon: text(l.otherTaxesRon),
      vatRatePct: text(l.vatRatePct),
      vatRon: text(l.vatRon),
      invoiceLineIds: detail.sources.filter((s) => s.lineId === l.id).map((s) => s.invoiceLineId),
    })),
  };
}

/** Problemele care opresc salvarea, cu cheia câmpului (antet) sau `lines.<index>.<câmp>`; aceleași reguli ca validatorul serverului. */
export function customsProblems(d: CustomsDraft): Record<string, TextKey> {
  const problems: Record<string, TextKey> = {};
  if (!MRN_PATTERN.test(d.mrn.trim().toUpperCase())) problems.mrn = 'purch.imp.err.mrn';
  if (d.declarationDate === '') problems.declarationDate = 'purch.imp.err.required';
  const exchangeRate = parseDecimal(d.customsExchangeRate);
  if (!(exchangeRate > 0)) problems.customsExchangeRate = Number.isNaN(exchangeRate) ? 'validation.number' : 'purch.imp.err.positive';
  for (const [key, value] of [
    ['dispatchCountryCode', d.dispatchCountryCode],
    ['originCountryCode', d.originCountryCode],
  ] as const) {
    if (value.trim() !== '' && !COUNTRY_PATTERN.test(value.trim().toUpperCase())) problems[key] = 'purch.imp.err.country';
  }
  if (d.lines.length === 0) problems.lines = 'purch.imp.err.noLines';
  d.lines.forEach((l, i) => {
    const at = (field: string) => `lines.${String(i)}.${field}`;
    if (!CN_PATTERN.test(l.ncCode.replaceAll(' ', ''))) problems[at('ncCode')] = 'purch.imp.err.cn';
    if (l.originCountryCode.trim() !== '' && !COUNTRY_PATTERN.test(l.originCountryCode.trim().toUpperCase()))
      problems[at('originCountryCode')] = 'purch.imp.err.country';
    for (const field of ['netMassKg', 'invoiceValueCurrency', 'customsValueRon', 'exciseRon', 'otherTaxesRon', 'vatRatePct'] as const) {
      if (invalidRequired(l[field])) problems[at(field)] = 'purch.imp.err.number';
    }
    for (const field of ['supplementaryQty', 'dutyRatePct', 'dutyRon', 'additionalDutyRatePct', 'additionalDutyRon', 'vatRon'] as const) {
      if (invalidOptional(l[field])) problems[at(field)] = 'purch.imp.err.number';
    }
    if (!invalidRequired(l.vatRatePct) && parseDecimal(l.vatRatePct) > 100) problems[at('vatRatePct')] = 'purch.imp.err.percent';
  });
  return problems;
}

export function customsPayload(id: number, d: CustomsDraft): SaveCustoms {
  return {
    id,
    mrn: d.mrn.trim().toUpperCase(),
    declarationDate: d.declarationDate,
    customsOfficeCode: optional(d.customsOfficeCode),
    brokerPartnerId: d.brokerPartnerId,
    dispatchCountryCode: code(d.dispatchCountryCode),
    originCountryCode: code(d.originCountryCode),
    preferenceCode: optional(d.preferenceCode),
    proofOfOriginType: optional(d.proofOfOriginType),
    proofOfOriginNo: optional(d.proofOfOriginNo),
    customsExchangeRate: decimalOf(parseDecimal(d.customsExchangeRate)),
    customsRegime: optional(d.customsRegime),
    vatPaymentMode: d.vatPaymentMode,
    notes: optional(d.notes),
    rowVersion: d.rowVersion,
    lines: d.lines.map((l): CustomsLineInput => ({
      id: l.id,
      ncCode: l.ncCode.replaceAll(' ', ''),
      originCountryCode: code(l.originCountryCode),
      preferenceCode: optional(l.preferenceCode),
      proofOfOriginType: optional(l.proofOfOriginType),
      proofOfOriginNo: optional(l.proofOfOriginNo),
      netMassKg: decimalOf(parseDecimal(l.netMassKg)),
      supplementaryQty: decimalOrNull(optionalNumber(l.supplementaryQty)),
      invoiceValueCurrency: decimalOf(parseDecimal(l.invoiceValueCurrency)),
      customsValueRon: decimalOf(parseDecimal(l.customsValueRon)),
      dutyRatePct: decimalOrNull(optionalNumber(l.dutyRatePct)),
      dutyRon: decimalOrNull(optionalNumber(l.dutyRon)),
      additionalDutyRatePct: decimalOrNull(optionalNumber(l.additionalDutyRatePct)),
      additionalDutyRon: decimalOrNull(optionalNumber(l.additionalDutyRon)),
      exciseRon: decimalOf(parseDecimal(l.exciseRon)),
      otherTaxesRon: decimalOf(parseDecimal(l.otherTaxesRon)),
      vatRatePct: decimalOf(parseDecimal(l.vatRatePct)),
      vatRon: decimalOrNull(optionalNumber(l.vatRon)),
      invoiceLineIds: l.invoiceLineIds,
    })),
  };
}

export interface TradeLineDraft {
  lineId: number;
  lineNumber: number;
  originCountryCode: string;
  cnCode: string;
  netMassKg: string;
  supplementaryQty: string;
}
export interface TradeDraft {
  incoterm: string;
  incotermPlace: string;
  transportModeCode: string;
  transactionNatureCode: string;
  containerOrVehicleNo: string;
  dispatchCountryCode: string;
  supplyDate: string;
  lines: TradeLineDraft[];
}

export function tradeDraft(t: InvoiceTrade): TradeDraft {
  return {
    incoterm: t.incoterm ?? '',
    incotermPlace: t.incotermPlace ?? '',
    transportModeCode: t.transportModeCode ?? '',
    transactionNatureCode: t.transactionNatureCode ?? '',
    containerOrVehicleNo: t.containerOrVehicleNo ?? '',
    dispatchCountryCode: t.dispatchCountryCode ?? '',
    supplyDate: t.supplyDate ?? '',
    lines: t.lines.map((l) => ({
      lineId: l.lineId,
      lineNumber: l.lineNumber,
      originCountryCode: l.originCountryCode ?? '',
      cnCode: l.cnCode ?? '',
      netMassKg: text(l.netMassKg),
      supplementaryQty: text(l.supplementaryQty),
    })),
  };
}

export function tradeProblems(d: TradeDraft): Record<string, TextKey> {
  const problems: Record<string, TextKey> = {};
  if (d.dispatchCountryCode.trim() !== '' && !COUNTRY_PATTERN.test(d.dispatchCountryCode.trim().toUpperCase()))
    problems.dispatchCountryCode = 'purch.imp.err.country';
  d.lines.forEach((l, i) => {
    const at = (field: string) => `lines.${String(i)}.${field}`;
    if (l.cnCode.trim() !== '' && !CN_PATTERN.test(l.cnCode.replaceAll(' ', ''))) problems[at('cnCode')] = 'purch.imp.err.cn';
    if (l.originCountryCode.trim() !== '' && !COUNTRY_PATTERN.test(l.originCountryCode.trim().toUpperCase()))
      problems[at('originCountryCode')] = 'purch.imp.err.country';
    if (invalidOptional(l.netMassKg)) problems[at('netMassKg')] = 'purch.imp.err.number';
    if (invalidOptional(l.supplementaryQty)) problems[at('supplementaryQty')] = 'purch.imp.err.number';
  });
  return problems;
}

export function tradePayload(d: TradeDraft): TradeSave {
  return {
    incoterm: code(d.incoterm),
    incotermPlace: optional(d.incotermPlace),
    transportModeCode: optional(d.transportModeCode),
    transactionNatureCode: optional(d.transactionNatureCode),
    containerOrVehicleNo: optional(d.containerOrVehicleNo),
    dispatchCountryCode: code(d.dispatchCountryCode),
    supplyDate: d.supplyDate === '' ? null : d.supplyDate,
    lines: d.lines.map((l) => ({
      lineId: l.lineId,
      originCountryCode: code(l.originCountryCode),
      cnCode: l.cnCode.trim() === '' ? null : l.cnCode.replaceAll(' ', ''),
      netMassKg: decimalOrNull(optionalNumber(l.netMassKg)),
      supplementaryQty: decimalOrNull(optionalNumber(l.supplementaryQty)),
    })),
  };
}

/** Rata vamală (A6 3.1): pe o țară, pe un grup sau erga omnes (niciuna). */
export interface DutyRateDraft {
  id: number | null;
  cnCode: string;
  scope: 'all' | 'country' | 'group';
  countryCode: string;
  countryGroupId: number | null;
  preferenceCode: string;
  measureType: number;
  ratePct: string;
  proofOfOriginType: string;
  validFrom: string;
  validTo: string;
}

export function dutyRateDraft(rate: DutyRate | undefined, today: string): DutyRateDraft {
  if (rate === undefined) {
    return {
      id: null,
      cnCode: '',
      scope: 'all',
      countryCode: '',
      countryGroupId: null,
      preferenceCode: '100',
      measureType: 1,
      ratePct: '',
      proofOfOriginType: '',
      validFrom: today,
      validTo: '',
    };
  }
  const scope =
    rate.countryCode !== null && rate.countryCode !== undefined
      ? 'country'
      : rate.countryGroupId !== null && rate.countryGroupId !== undefined
        ? 'group'
        : 'all';
  return {
    id: rate.id,
    cnCode: rate.cnCode,
    scope,
    countryCode: rate.countryCode ?? '',
    countryGroupId: rate.countryGroupId ?? null,
    preferenceCode: rate.preferenceCode,
    measureType: rate.measureType,
    ratePct: decimalText(rate.ratePct),
    proofOfOriginType: rate.proofOfOriginType ?? '',
    validFrom: rate.validFrom,
    validTo: rate.validTo ?? '',
  };
}

export function dutyRateProblems(d: DutyRateDraft): Record<string, TextKey> {
  const problems: Record<string, TextKey> = {};
  if (!CN_PATTERN.test(d.cnCode.replaceAll(' ', ''))) problems.cnCode = 'purch.imp.err.cn';
  if (d.scope === 'country' && !COUNTRY_PATTERN.test(d.countryCode.trim().toUpperCase())) problems.countryCode = 'purch.imp.err.country';
  if (d.scope === 'group' && d.countryGroupId === null) problems.countryGroupId = 'purch.imp.err.required';
  const rate = parseDecimal(d.ratePct);
  if (Number.isNaN(rate) || rate > 1000) problems.ratePct = 'purch.imp.err.rate';
  if (d.validFrom === '') problems.validFrom = 'purch.imp.err.required';
  if (d.validTo !== '' && d.validFrom !== '' && d.validTo < d.validFrom) problems.validTo = 'purch.imp.err.validTo';
  return problems;
}

export function dutyRatePayload(d: DutyRateDraft): SaveDutyRate {
  return {
    id: d.id,
    cnCode: d.cnCode.replaceAll(' ', ''),
    countryCode: d.scope === 'country' ? d.countryCode.trim().toUpperCase() : null,
    countryGroupId: d.scope === 'group' ? d.countryGroupId : null,
    preferenceCode: optional(d.preferenceCode),
    measureType: d.measureType,
    ratePct: decimalOf(parseDecimal(d.ratePct)),
    proofOfOriginType: optional(d.proofOfOriginType),
    validFrom: d.validFrom,
    validTo: d.validTo === '' ? null : d.validTo,
  };
}

/** Țările grupului, scrise despărțite prin virgulă sau spațiu; codurile se normalizează și se deduplică. */
export function countryList(value: string): string[] {
  return [
    ...new Set(
      value
        .split(/[\s,;]+/)
        .map((c) => c.trim().toUpperCase())
        .filter((c) => c !== ''),
    ),
  ];
}

export interface CountryGroupDraft {
  id: number | null;
  code: string;
  name: string;
  isActive: boolean;
  countries: string;
}

export function countryGroupProblems(d: CountryGroupDraft): Record<string, TextKey> {
  const problems: Record<string, TextKey> = {};
  if (d.code.trim() === '') problems.code = 'purch.imp.err.required';
  if (d.name.trim() === '') problems.name = 'purch.imp.err.required';
  const countries = countryList(d.countries);
  if (countries.length === 0) problems.countries = 'purch.imp.err.required';
  else if (countries.some((c) => !COUNTRY_PATTERN.test(c))) problems.countries = 'purch.imp.err.country';
  return problems;
}

export function countryGroupPayload(d: CountryGroupDraft): SaveCountryGroup {
  return { id: d.id, code: d.code.trim().toUpperCase(), name: d.name.trim(), isActive: d.isActive, countries: countryList(d.countries) };
}

export interface ExpectedCostDraft {
  key: string;
  id: number | null;
  component: number;
  description: string;
  estimatedRon: string;
  invoiceId: number | null;
}
export interface ShipmentDraft {
  id: number | null;
  number: string;
  partner: { id: number; name: string } | undefined;
  incoterm: string;
  incotermPlace: string;
  transportModeCode: string;
  containerOrVehicleNo: string;
  uit: string;
  etd: string;
  eta: string;
  arrivedAt: string;
  status: number;
  notes: string;
  documents: ImportShipment['documents'];
  expectedCosts: ExpectedCostDraft[];
  rowVersion: string | null;
}

export function shipmentDraft(s: ImportShipment | undefined): ShipmentDraft {
  if (s === undefined) {
    return {
      id: null,
      number: '',
      partner: undefined,
      incoterm: '',
      incotermPlace: '',
      transportModeCode: '',
      containerOrVehicleNo: '',
      uit: '',
      etd: '',
      eta: '',
      arrivedAt: '',
      status: 1,
      notes: '',
      documents: [],
      expectedCosts: [],
      rowVersion: null,
    };
  }
  return {
    id: s.id,
    number: s.number,
    partner: { id: s.partnerId, name: s.partnerName },
    incoterm: s.incoterm ?? '',
    incotermPlace: s.incotermPlace ?? '',
    transportModeCode: s.transportModeCode ?? '',
    containerOrVehicleNo: s.containerOrVehicleNo ?? '',
    uit: s.uit ?? '',
    etd: s.etd ?? '',
    eta: s.eta ?? '',
    arrivedAt: s.arrivedAt ?? '',
    status: s.status,
    notes: s.notes ?? '',
    documents: s.documents,
    rowVersion: s.rowVersion,
    expectedCosts: s.expectedCosts.map((c, i) => ({
      key: `c${String(c.id ?? i)}`,
      id: c.id ?? null,
      component: c.component,
      description: c.description,
      estimatedRon: text(c.estimatedRon),
      invoiceId: c.invoiceId ?? null,
    })),
  };
}

export function emptyExpectedCost(): ExpectedCostDraft {
  return { key: newKey(), id: null, component: 4, description: '', estimatedRon: '', invoiceId: null };
}

export function shipmentProblems(d: ShipmentDraft): Record<string, TextKey> {
  const problems: Record<string, TextKey> = {};
  if (d.partner === undefined) problems.partner = 'purch.imp.err.required';
  if (d.etd !== '' && d.eta !== '' && d.eta < d.etd) problems.eta = 'purch.imp.err.eta';
  d.expectedCosts.forEach((c, i) => {
    if (c.description.trim() === '') problems[`expectedCosts.${String(i)}.description`] = 'purch.imp.err.required';
    if (invalidOptional(c.estimatedRon)) problems[`expectedCosts.${String(i)}.estimatedRon`] = 'purch.imp.err.number';
  });
  return problems;
}

export function shipmentPayload(d: ShipmentDraft): SaveShipment {
  return {
    id: d.id,
    number: optional(d.number),
    partnerId: d.partner?.id ?? 0,
    incoterm: code(d.incoterm),
    incotermPlace: optional(d.incotermPlace),
    transportModeCode: optional(d.transportModeCode),
    containerOrVehicleNo: optional(d.containerOrVehicleNo),
    uit: optional(d.uit),
    etd: d.etd === '' ? null : d.etd,
    eta: d.eta === '' ? null : d.eta,
    arrivedAt: d.arrivedAt === '' ? null : d.arrivedAt,
    status: d.status,
    notes: optional(d.notes),
    documents: d.documents,
    expectedCosts: d.expectedCosts.map((c) => ({
      id: c.id,
      component: c.component,
      description: c.description.trim(),
      estimatedRon: decimalOrNull(optionalNumber(c.estimatedRon)),
      invoiceId: c.invoiceId,
    })),
    rowVersion: d.rowVersion,
  };
}
