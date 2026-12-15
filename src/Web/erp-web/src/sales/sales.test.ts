import { describe, expect, it } from 'vitest';
import { draftOfTerms, termsErrors, toSaveTerms } from './CustomerTermsPanel';
import { toSaveNomenclature } from './SalesNomenclaturesTab';
import { draftOfSalesSettings, salesSettingsErrors, toSaveSalesSettings } from './SalesSettingsTab';
import {
  NomenclatureKind,
  ReleaseState,
  checkPointLabels,
  dateText,
  exposurePct,
  numberText,
  optionalNumber,
  parseNumber,
  releaseState,
  zoneTree,
  type CustomerTermsDetail,
  type SalesSettings,
  type SalesZone,
} from './salesApi';

const settings: SalesSettings = {
  allowInvoiceWithDelivery: true,
  allowAdvanceInvoices: true,
  deliveryTolerancePct: '0',
  underDeliveryAutoClosePct: '2.5',
  reserveOnConfirm: true,
  reservationExpiryDays: 14,
  creditCheckMode: 2,
  creditCheckPoints: 5,
  creditExposureIncludesOrders: true,
  overdueBlockDays: 30,
  creditReleaseValidHours: 48,
  quoteValidityDays: 30,
  requiresCustomerOrderRef: false,
  defaultInvoiceGrouping: 1,
  uninvoicedDeliveryAlertDays: 5,
  maxPaymentTermDays: 60,
  defaultDeliveryWarehouseId: null,
  defaultPaymentMethodId: 2,
  eInvoiceSendDeadlineDays: 5,
  eInvoiceDeadlineKind: 1,
  eInvoiceCreditNoteFormat: 381,
  rowVersion: 'AAA=',
};

const terms: CustomerTermsDetail = {
  partnerId: 7,
  partnerName: 'Cafe Unirii SRL',
  fiscalCode: 'RO1',
  isCustomer: true,
  partnerType: 1,
  customerGroupId: 3,
  salesChannelId: null,
  priceListId: null,
  currencyCode: 'RON',
  paymentTermDays: null,
  paymentMethodId: null,
  creditLimitAmount: '10000',
  creditCheckMode: null,
  overdueBlockDays: null,
  cashOnly: false,
  payerPartnerId: null,
  salesAgentId: 4,
  salesZoneId: null,
  shippingMethodId: null,
  defaultWarehouseId: null,
  invoiceGrouping: 1,
  requiresCustomerOrderRef: false,
  requiresCustomerItemCodes: false,
  printCustomerNames: false,
  printValuesOnDeliveryNote: true,
  allowPartialDelivery: true,
  reservationPriority: 5,
  requiredAdvancePct: null,
  consignmentReportFrequency: null,
  incoterm: 'DAP',
  incotermPlace: 'Cluj',
  transportModeCode: null,
  transactionNatureCode: null,
  defaultQuoteTransactionTypeId: null,
  defaultOrderTransactionTypeId: 11,
  defaultDeliveryTransactionTypeId: null,
  defaultInvoiceTransactionTypeId: 12,
  returnPolicyId: null,
  emailOnValidation: null,
  invoiceEmail: null,
  isBlocked: false,
  blockReason: null,
  notes: null,
  rowVersion: 'AQI=',
  groupPriceListId: null,
  effectivePaymentTermDays: 15,
  effectivePaymentMethodId: 2,
  effectiveCreditCheckMode: 2,
  effectiveOverdueBlockDays: 30,
  maxPaymentTermDays: 60,
};

describe('numerele din formulare', () => {
  it('citeste formatul romanesc si cel invariant', () => {
    expect(parseNumber('1.232,10')).toBe(1232.1);
    expect(parseNumber('0,5')).toBe(0.5);
    expect(parseNumber('0.5')).toBe(0.5);
    expect(parseNumber('abc')).toBeNaN();
    expect(optionalNumber('  ')).toBeNull();
    expect(numberText(2.5)).toBe('2,5');
    expect(numberText(null)).toBe('');
  });

  it('afiseaza datele zz.ll.aaaa', () => {
    expect(dateText('2026-11-29')).toBe('29.11.2026');
    expect(dateText('2026-11-29T10:42:00', true)).toBe('29.11.2026 10:42');
    expect(dateText(null)).toBe('—');
  });
});

describe('setarile vanzarilor (v1-06)', () => {
  it('face drumul dus-intors fara pierderi si semnaleaza zilele neintregi', () => {
    const draft = draftOfSalesSettings(settings);
    expect(draft.underDeliveryAutoClosePct).toBe('2,5');
    expect(toSaveSalesSettings(draft)).toEqual(settings);
    expect(salesSettingsErrors({ ...draft, reservationExpiryDays: '1,5', deliveryTolerancePct: 'x' })).toEqual({
      reservationExpiryDays: true,
      deliveryTolerancePct: true,
    });
  });

  it('numeste momentele de verificare din biti', () => {
    expect(checkPointLabels(5)).toEqual(['sales.point.1', 'sales.point.4']);
  });
});

describe('conditiile clientului (v1-03)', () => {
  it('pastreaza campurile fara control pe ecran si trimite golurile ca null (mostenite)', () => {
    const body = toSaveTerms(terms, { ...draftOfTerms(terms), paymentTermDays: '', creditLimitAmount: '12.500,00' });
    expect(body.paymentTermDays).toBeNull();
    expect(body.creditLimitAmount).toBe('12500');
    expect([body.incoterm, body.defaultOrderTransactionTypeId, body.defaultInvoiceTransactionTypeId, body.rowVersion]).toEqual(['DAP', 11, 12, 'AQI=']);
  });

  it('cere grupa si motivul blocarii', () => {
    const errors = termsErrors({ ...draftOfTerms(terms), customerGroupId: null, isBlocked: true, blockReason: ' ' });
    expect(errors).toEqual({ customerGroupId: 'common.required', blockReason: 'sales.terms.blockReasonRequired' });
    expect(toSaveTerms(terms, { ...draftOfTerms(terms), isBlocked: false, blockReason: 'vechi' }).blockReason).toBeNull();
  });

  it('calculeaza procentul expunerii doar cu limita', () => {
    expect(exposurePct({ totalRon: '9702.1', creditLimitAmount: '10000' })).toBe(97);
    expect(exposurePct({ totalRon: '100', creditLimitAmount: null })).toBeNull();
  });

  it('arata expirata o deblocare deschisa trecuta de termen', () => {
    const now = new Date('2026-12-01T12:00:00Z');
    expect(releaseState({ state: ReleaseState.open, validUntil: '2026-11-29T10:42:00Z' }, now)).toBe(ReleaseState.expired);
    expect(releaseState({ state: ReleaseState.consumed, validUntil: '2026-11-29T10:42:00Z' }, now)).toBe(ReleaseState.consumed);
  });
});

describe('nomenclatoare si zone (v1-05, v1-08)', () => {
  it('trimite doar campurile felului de nomenclator', () => {
    const draft = {
      code: ' horeca ',
      name: 'HoReCa',
      isActive: true,
      reasonKind: 5,
      requiresNote: true,
      shippingKind: 2,
      requiresVehicle: true,
      paymentTermDays: '15',
      creditCheckMode: 2,
      paymentMethodId: 3,
    };
    const group = toSaveNomenclature(NomenclatureKind.customerGroup, null, draft, null);
    expect([group.code, group.paymentTermDays, group.reasonKind, group.shippingKind]).toEqual(['HORECA', 15, null, null]);
    const reason = toSaveNomenclature(NomenclatureKind.reasonCode, 9, draft, 'AA==');
    expect([reason.reasonKind, reason.requiresNote, reason.paymentTermDays, reason.paymentMethodId]).toEqual([5, true, null, null]);
  });

  it('ordoneaza arborele zonelor parinte-copil', () => {
    const zone = (id: number, code: string, parentZoneId: number | null, level: number): SalesZone => ({
      id,
      code,
      name: code,
      parentZoneId,
      countyCode: null,
      isActive: true,
      level,
      isUsed: false,
      rowVersion: '',
    });
    const tree = zoneTree([zone(3, 'CJ-CENTRU', 2, 3), zone(1, 'NV', null, 1), zone(2, 'CJ', 1, 2), zone(4, 'BH', 1, 2)]);
    expect(tree.map((x) => `${x.depth}:${x.zone.code}`)).toEqual(['0:NV', '1:BH', '1:CJ', '2:CJ-CENTRU']);
  });
});
