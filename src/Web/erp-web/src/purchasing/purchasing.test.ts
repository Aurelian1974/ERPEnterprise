import { describe, expect, it } from 'vitest';
import { allowedUnits, catalogStats, suppliersWithCatalog, itemUomIds, ItemSource, toSaveItem, validateItem, emptyItem, type SupplierItem } from './catalogApi';
import { copyOfList, draftOfList, newDraft, priceText, toSaveList, validateList, PriceListStatus, type PriceListDetail } from './pricesApi';
import { decimalText, draftOfSettings, parseDecimal, settingsErrors, toSaveSettings, type PurchaseSettings } from './purchasingApi';
import { groupTotals, LinkState, trailSteps, type DocumentTrail, type TrailLink } from './trailApi';

const settings: PurchaseSettings = {
  allowInvoiceWithReceipt: true,
  receiptTolerancePct: '2',
  underDeliveryAutoClosePct: '0',
  requiresOrder: 1,
  requiresOrderAboveAmount: '10000',
  blindReceipt: false,
  receiptDateRule: 1,
  priceVarianceTolerancePct: '0.5',
  priceVarianceToleranceAmount: '10',
  qtyVarianceTolerancePct: '0',
  eInvoiceAutoMatch: true,
  eInvoiceAutoLearn: true,
  eInvoiceAutoDraft: false,
  defaultReceiptWarehouseId: 3,
  orderPdfTemplateId: null,
  rowVersion: 'AAA=',
  orderConfirmationRequired: true,
  orderConfirmationReminderDays: 3,
  overdueReminderDays: 2,
  orderReapprovalTolerancePct: '5',
  orderSendMode: 2,
  receiveServicesOnReceipt: true,
  invoiceApprovalWithoutOrderAboveRon: '5000',
  paymentBlockOnDifferences: true,
  domesticEInvoiceRequired: 1,
  vatRoundingToleranceRon: '1',
  goodsInTransitReclass: true,
  inboxAssignment: 1,
  registrationDeadlineDays: 5,
  importCostRate: 1,
  intraEuCostRate: 1,
  waitForCostsOnImportReceipt: false,
  viesCheckOnInvoice: true,
  defaultCustomsBrokerId: null,
  landedCostAutoValidateBelowRon: '500',
  needReviewDays: 7,
  rfqRequiredAboveRon: '20000',
  minQuotesAboveRon: '20000',
  minQuotesCount: 3,
  rfqResponseDays: 5,
  quoteComparisonBasis: 1,
  quoteWeightPrice: 70,
  quoteWeightLeadTime: 15,
  quoteWeightPaymentTerm: 10,
  quoteWeightRating: 5,
  approvalReminderHours: 24,
  freightItemVariantId: 12,
  freightItemLabel: 'TRANSP · Transport',
};

describe('setările de achiziții (a1-06)', () => {
  it('citește numerele românește și invariant, refuză textul invalid', () => {
    expect(parseDecimal('0,50')).toBe(0.5);
    expect(parseDecimal('2.5')).toBe(2.5);
    expect(Number.isNaN(parseDecimal(''))).toBe(true);
    expect(Number.isNaN(parseDecimal('abc'))).toBe(true);
    expect(Number.isNaN(parseDecimal('-1'))).toBe(true);
    expect(decimalText(0.5)).toBe('0,5');
  });

  it('formularul se întoarce la aceleași valori la trimitere', () => {
    expect(toSaveSettings(draftOfSettings(settings))).toEqual({ ...settings, freightItemLabel: undefined });
    expect(toSaveSettings({ ...draftOfSettings(settings), freightItem: undefined }).freightItemVariantId).toBe(0);
  });

  it('procentele peste 100 și numerele lipsă sunt erori pe câmp', () => {
    const draft = { ...draftOfSettings(settings), receiptTolerancePct: '101', priceVarianceToleranceAmount: '', requiresOrderAboveAmount: 'x' };
    expect(settingsErrors(draft)).toEqual({ receiptTolerancePct: 'range', priceVarianceToleranceAmount: 'invalid', requiresOrderAboveAmount: 'invalid' });
    expect(settingsErrors({ ...draftOfSettings(settings), requiresOrderAboveAmount: '' })).toEqual({});
  });

  it('grupul „Necesar și oferte”: zilele și orele sunt întregi în limitele serverului, ponderile însumează 100', () => {
    const base = draftOfSettings(settings);
    expect(settingsErrors({ ...base, needReviewDays: '0', rfqResponseDays: '2,5', minQuotesCount: '21', approvalReminderHours: '' })).toEqual({
      needReviewDays: 'invalid',
      rfqResponseDays: 'invalid',
      minQuotesCount: 'invalid',
      approvalReminderHours: 'invalid',
    });
    expect(settingsErrors({ ...base, quoteWeightPrice: '60' })).toEqual({ quoteWeightPrice: 'weights' });
    expect(settingsErrors({ ...base, quoteWeightPrice: '60', quoteWeightRating: '15' })).toEqual({});
    expect(toSaveSettings({ ...base, quoteComparisonBasis: 2, needReviewDays: '14', minQuotesAboveRon: '30000,5' })).toMatchObject({
      quoteComparisonBasis: 2,
      needReviewDays: 14,
      minQuotesAboveRon: '30000.5',
    });
  });
});

const detail: PriceListDetail = {
  header: {
    id: 5,
    partnerId: 7,
    partnerName: 'Izvorul',
    code: 'IC-2026-11',
    name: 'Noiembrie',
    currencyCode: 'RON',
    pricesIncludeVat: false,
    validFrom: '2026-11-01',
    validTo: null,
    sourceQuotationId: null,
    status: PriceListStatus.active,
    notes: null,
    lineCount: 2,
    rowVersion: 'AAB=',
  },
  lines: [
    {
      id: 1,
      itemVariantId: 11,
      variantCode: 'APA05',
      variantName: 'Apă',
      uomId: 2,
      uomCode: 'buc',
      minQty: '0',
      unitPrice: '1.21',
      discountPct: '0',
      validFrom: null,
      validTo: null,
    },
    {
      id: 2,
      itemVariantId: 11,
      variantCode: 'APA05',
      variantName: 'Apă',
      uomId: 2,
      uomCode: 'buc',
      minQty: '4800',
      unitPrice: '1.18',
      discountPct: '0',
      validFrom: null,
      validTo: null,
    },
  ],
};

describe('listele de prețuri (a1-05)', () => {
  it('lista citită se retrimite fără pierderi, cu pragurile ca numere', () => {
    const body = toSaveList(draftOfList(detail));
    expect(body.lines.map((l) => [l.minQty, l.unitPrice])).toEqual([
      ['0', '1.21'],
      ['4800', '1.18'],
    ]);
    expect(body).toMatchObject({ id: 5, partnerId: 7, validTo: null, rowVersion: 'AAB=' });
  });

  it('refuză aceeași variantă, UM și prag de două ori (53006) și câmpurile lipsă', () => {
    const draft = draftOfList(detail);
    const first = draft.lines[0];
    if (first === undefined) throw new Error('lipsește linia');
    const duplicated = { ...draft, lines: [...draft.lines, { ...first, key: 999 }] };
    expect(validateList(duplicated).lines.get(999)).toEqual({ duplicate: true });
    const empty = validateList(newDraft('2026-12-02'));
    expect(Object.keys(empty.header).sort()).toEqual(['code', 'name', 'partnerId']);
    expect(empty.lines.size).toBe(1);
  });

  it('data de sfârșit înaintea celei de început e eroare', () => {
    const draft = draftOfList(detail);
    expect(validateList({ ...draft, header: { ...draft.header, validTo: '2026-10-31' } }).header.validTo).toBe('order');
  });

  it('„copiază ca listă nouă” pornește ciorna fără cod, cu liniile și moneda', () => {
    const copy = copyOfList(draftOfList(detail), '2026-12-02');
    expect(copy.header).toMatchObject({
      id: null,
      code: '',
      rowVersion: null,
      status: PriceListStatus.draft,
      validFrom: '2026-12-02',
      validTo: '',
      currencyCode: 'RON',
    });
    expect(copy.lines).toHaveLength(2);
  });

  it('prețul se afișează cu 4 zecimale, românește', () => {
    expect(priceText(1.18)).toBe('1,1800');
  });
});

const row = (patch: Partial<SupplierItem>): SupplierItem => ({
  id: 1,
  companyId: null,
  partnerId: 7,
  partnerName: 'Izvorul',
  itemVariantId: 11,
  variantCode: 'APA05',
  variantName: 'Apă',
  supplierCode: 'IC-0500-PET',
  supplierName: null,
  gtin: null,
  purchaseUomId: 2,
  purchaseUomCode: 'bax',
  minOrderQty: '40',
  orderMultiple: '1',
  leadTimeDays: 3,
  isPreferred: true,
  countryOfOriginCode: null,
  lastPrice: '1.21',
  lastPriceCurrency: 'RON',
  lastPurchaseDate: null,
  source: ItemSource.manual,
  isActive: true,
  variantIsActive: true,
  rowVersion: 'AAC=',
  ...patch,
});

describe('catalogul furnizorului (a1-04)', () => {
  it('rezumatul numără doar rândurile active', () => {
    expect(
      catalogStats([row({}), row({ id: 2, source: ItemSource.learned }), row({ id: 3, isActive: false, source: ItemSource.learned, isPreferred: false })]),
    ).toEqual({ active: 2, learned: 1, preferred: 2 });
  });

  it('lista furnizorilor cu catalog numără doar rândurile active, în ordinea numelui', () => {
    const list = suppliersWithCatalog([
      row({ id: 1, partnerId: 7, partnerName: 'Zeta' }),
      row({ id: 2, partnerId: 7, partnerName: 'Zeta', source: ItemSource.learned }),
      row({ id: 3, partnerId: 9, partnerName: 'Alfa' }),
      row({ id: 4, partnerId: 9, partnerName: 'Alfa', isActive: false }),
      row({ id: 5, partnerId: 11, partnerName: 'Inactiv', isActive: false }),
    ]);
    expect(list).toEqual([
      { partnerId: 9, partnerName: 'Alfa', rows: 1, learned: 0 },
      { partnerId: 7, partnerName: 'Zeta', rows: 2, learned: 1 },
    ]);
  });

  it('un rând cere varianta, UM și măcar un cod, o denumire sau un GTIN', () => {
    expect(validateItem(emptyItem())).toEqual({ variant: true, uom: true, identity: true });
    const ok = {
      ...emptyItem(),
      itemVariantId: 11,
      purchaseUomId: 2,
      supplierCode: 'X1',
      gtin: '5941234000123',
      countryOfOriginCode: 'ro',
      minOrderQty: '40,5',
    };
    expect(validateItem(ok)).toEqual({});
    expect(toSaveItem(ok, 7)).toMatchObject({ partnerId: 7, minOrderQty: '40.5', countryOfOriginCode: 'RO', source: ItemSource.manual, supplierName: null });
  });

  it('UM-urile propuse sunt cele din setul articolului; fără set, toate', () => {
    const units = [{ id: 1 }, { id: 2 }, { id: 3 }];
    expect(allowedUnits(units, [2, 3], null)).toEqual([{ id: 2 }, { id: 3 }]);
    expect(allowedUnits(units, [2], 1)).toEqual([{ id: 1 }, { id: 2 }]);
    expect(allowedUnits(units, undefined, null)).toHaveLength(3);
  });

  it('setul de UM al articolului vine din seturi, nu din excepțiile fișei', () => {
    const sets = [{ id: 6, lines: [{ uomId: 1 }, { uomId: 19 }] }];
    expect(itemUomIds({ uomSetId: 6, baseUomId: 1, uoms: [] }, sets)).toEqual([1, 19]);
    expect(itemUomIds({ uomSetId: 6, baseUomId: 1, uoms: [{ uomId: 22 }] }, sets)).toEqual([1, 19, 22]);
    expect(itemUomIds({ uomSetId: 9, baseUomId: 4, uoms: [] }, sets)).toEqual([4]);
    expect(itemUomIds(undefined, sets)).toBeUndefined();
  });

  it('GTIN-ul și țara de origine greșite sunt erori', () => {
    const bad = { ...emptyItem(), itemVariantId: 1, purchaseUomId: 1, supplierCode: 'A', gtin: '123', countryOfOriginCode: 'ROM' };
    expect(validateItem(bad)).toEqual({ gtin: true, country: true });
  });
});

const link = (patch: Partial<TrailLink>): TrailLink => ({
  direction: 1,
  depth: 1,
  source: { module: 'purch', documentType: 'Purchasing.PurchaseOrder', documentId: 1 },
  dest: { module: 'purch', documentType: 'Purchasing.GoodsReceipt', documentId: 10 },
  consumptionGroup: 'RECEIVE',
  transactionTypeId: 1,
  transactionCode: 'NIR-CF',
  transactionName: 'NIR din comandă',
  state: LinkState.active,
  qty: '1920',
  amount: null,
  amountRon: null,
  ...patch,
});

describe('drumul documentului (a1-03)', () => {
  const trail: DocumentTrail = {
    document: { module: 'purch', documentType: 'Purchasing.PurchaseOrder', documentId: 1 },
    links: [
      link({}),
      link({ dest: { module: 'purch', documentType: 'Purchasing.GoodsReceipt', documentId: 11 }, state: LinkState.draft, qty: '12' }),
      link({
        consumptionGroup: 'INVOICE',
        transactionCode: 'FF-NIR',
        qty: '1920',
        source: { module: 'purch', documentType: 'Purchasing.GoodsReceipt', documentId: 10 },
        dest: { module: 'purch', documentType: 'Purchasing.SupplierInvoice', documentId: 20 },
        depth: 2,
      }),
      link({
        direction: -1,
        source: { module: 'purch', documentType: 'Purchasing.PurchaseNeed', documentId: 5 },
        dest: { module: 'purch', documentType: 'Purchasing.PurchaseOrder', documentId: 1 },
        consumptionGroup: 'ORDER',
        qty: '5040',
      }),
    ],
  };

  it('desparte amonte și aval și ordonează după distanță', () => {
    const steps = trailSteps(trail, false);
    expect(steps.upstream.map((s) => s.other.documentId)).toEqual([5]);
    expect(steps.downstream.map((s) => s.other.documentId)).toEqual([10, 11, 20]);
  });

  it('„doar validate” scoate ciornele', () => {
    expect(trailSteps(trail, true).downstream.map((s) => s.other.documentId)).toEqual([10, 20]);
  });

  it('cantitățile se adună pe grup, separat activ și ciornă', () => {
    expect(groupTotals([link({}), link({ state: LinkState.draft, qty: '12' }), link({ state: LinkState.inactive, qty: '500' })])).toEqual([
      { group: 'RECEIVE', active: '1920', draft: '12', amountRon: '0.00' },
    ]);
  });
});
