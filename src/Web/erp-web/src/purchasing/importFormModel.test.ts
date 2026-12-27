import { describe, expect, it } from 'vitest';
import type { CustomsDetail, ImportShipment, InvoiceTrade } from './importApi';
import {
  countryGroupPayload,
  countryGroupProblems,
  countryList,
  customsDraft,
  customsPayload,
  customsProblems,
  dutyRateDraft,
  dutyRatePayload,
  dutyRateProblems,
  emptyCustomsLine,
  shipmentDraft,
  shipmentPayload,
  shipmentProblems,
  tradeDraft,
  tradePayload,
  tradeProblems,
} from './importFormModel';

const first = <T>(items: readonly T[]): T => {
  const item = items[0];
  if (item === undefined) throw new Error('lista e goală');
  return item;
};

const detail = {
  header: {
    id: 7,
    number: null,
    transactionTypeId: 1,
    partnerId: 3,
    partnerName: 'Shenzhen Pack',
    mrn: '26ROCT1234567890AB',
    declarationDate: '2026-12-05',
    customsOfficeCode: 'ROCT1970',
    brokerPartnerId: null,
    dispatchCountryCode: 'CN',
    originCountryCode: 'CN',
    preferenceCode: '100',
    proofOfOriginType: null,
    proofOfOriginNo: null,
    customsCurrencyCode: 'USD',
    customsExchangeRate: '4.5821',
    customsRegime: '4000',
    vatPaymentMode: 2,
    customsValueRon: '45821',
    dutyRon: '2978.37',
    exciseRon: '0',
    otherTaxesRon: '0',
    vatBaseRon: '48799.37',
    vatRon: '10247.87',
    status: 1,
    reversalOfId: null,
    notes: null,
    rowVersion: 'AAAA',
  },
  lines: [
    {
      id: 11,
      itemNo: 1,
      ncCode: '39191080',
      originCountryCode: 'CN',
      preferenceCode: '100',
      proofOfOriginType: null,
      proofOfOriginNo: null,
      netMassKg: '1250.5',
      supplementaryQty: null,
      invoiceValueCurrency: '10000',
      customsValueRon: '45821',
      proposedDutyRatePct: '6.5',
      proposedDutyRon: '2978.37',
      proposedAdditionalRon: '0',
      proposedVatRon: '10247.87',
      dutyRatePct: '6.5',
      dutyRon: '2978.37',
      additionalDutyRatePct: '0',
      additionalDutyRon: '0',
      exciseRon: '0',
      otherTaxesRon: '0',
      vatBaseRon: '48799.37',
      vatRatePct: '21',
      vatRon: '10247.87',
    },
  ],
  sources: [
    { lineId: 11, invoiceId: 5, invoiceLineId: 51, itemVariantId: 9, netAmountRon: '30000' },
    { lineId: 11, invoiceId: 5, invoiceLineId: 52, itemVariantId: 9, netAmountRon: '15821' },
  ],
} as CustomsDetail;

describe('formularele importului (A6)', () => {
  it('DVI-ul: ciorna păstrează legăturile cu liniile facturii, iar corpul cererii are numerele din textul românesc', () => {
    const draft = customsDraft(detail);
    expect(draft.lines[0]?.invoiceLineIds).toEqual([51, 52]);
    expect(draft.customsExchangeRate).toBe('4,5821');
    expect(customsProblems(draft)).toEqual({});
    const body = customsPayload(7, { ...draft, lines: [{ ...first(draft.lines), dutyRon: '', ncCode: '3919 10 80', netMassKg: '1250,5' }] });
    expect(body.lines[0]).toMatchObject({ ncCode: '39191080', netMassKg: '1250.5', dutyRon: null, invoiceLineIds: [51, 52] });
    expect(body).toMatchObject({ id: 7, customsExchangeRate: '4.5821', rowVersion: 'AAAA', customsOfficeCode: 'ROCT1970' });
  });

  it('DVI-ul: MRN-ul, cursul, codul NC, țara și numerele invalide sunt marcate pe câmp', () => {
    const draft = customsDraft(detail);
    const problems = customsProblems({
      ...draft,
      mrn: 'SCURT',
      customsExchangeRate: '0',
      dispatchCountryCode: 'CHN',
      lines: [{ ...first(draft.lines), ncCode: '3919', netMassKg: 'x', dutyRon: 'abc', vatRatePct: '120' }, emptyCustomsLine()],
    });
    for (const unreadable of ['4.975', 'curs']) {
      expect(customsProblems({ ...draft, customsExchangeRate: unreadable })).toMatchObject({ customsExchangeRate: 'validation.number' });
    }
    expect(problems).toMatchObject({
      mrn: 'purch.imp.err.mrn',
      customsExchangeRate: 'purch.imp.err.positive',
      dispatchCountryCode: 'purch.imp.err.country',
      'lines.0.ncCode': 'purch.imp.err.cn',
      'lines.0.netMassKg': 'purch.imp.err.number',
      'lines.0.dutyRon': 'purch.imp.err.number',
      'lines.0.vatRatePct': 'purch.imp.err.percent',
      'lines.1.customsValueRon': 'purch.imp.err.number',
    });
    expect(customsProblems({ ...draft, lines: [] }).lines).toBe('purch.imp.err.noLines');
  });

  it('comerțul exterior al facturii: codurile se normalizează, câmpurile goale devin null', () => {
    const trade = {
      invoiceId: 5,
      partnerCountryCode: 'DE',
      partnerIsEu: true,
      documentDate: '2026-12-01',
      incoterm: 'DAP',
      incotermPlace: null,
      transportModeCode: '3',
      transactionNatureCode: '11',
      containerOrVehicleNo: null,
      dispatchCountryCode: 'DE',
      supplyDate: null,
      vatExigibilityDate: null,
      reverseChargeReason: null,
      viesCheck: null,
      lines: [
        {
          lineId: 51,
          lineNumber: 1,
          itemVariantId: 9,
          vatOperationType: 'AIC',
          originCountryCode: null,
          cnCode: null,
          netMassKg: null,
          supplementaryQty: null,
        },
      ],
    } as InvoiceTrade;
    const draft = tradeDraft(trade);
    const edited = {
      ...draft,
      incoterm: 'fca',
      dispatchCountryCode: 'at',
      lines: [{ ...first(draft.lines), cnCode: '8471 30 00', originCountryCode: 'cn', netMassKg: '2,5' }],
    };
    expect(tradeProblems(edited)).toEqual({});
    expect(tradePayload(edited)).toEqual({
      incoterm: 'FCA',
      incotermPlace: null,
      transportModeCode: '3',
      transactionNatureCode: '11',
      containerOrVehicleNo: null,
      dispatchCountryCode: 'AT',
      supplyDate: null,
      lines: [{ lineId: 51, originCountryCode: 'CN', cnCode: '84713000', netMassKg: '2.5', supplementaryQty: null }],
    });
    expect(tradeProblems({ ...draft, lines: [{ ...first(draft.lines), cnCode: '847' }] })['lines.0.cnCode']).toBe('purch.imp.err.cn');
  });

  it('rata vamală: e pe o țară, pe un grup sau erga omnes, cu valabilitatea în ordine', () => {
    const draft = { ...dutyRateDraft(undefined, '2026-12-08'), cnCode: '39191080', ratePct: '6,5' };
    expect(dutyRateProblems(draft)).toEqual({});
    expect(dutyRatePayload(draft)).toMatchObject({
      countryCode: null,
      countryGroupId: null,
      ratePct: '6.5',
      validFrom: '2026-12-08',
      validTo: null,
      preferenceCode: '100',
    });
    expect(dutyRatePayload({ ...draft, scope: 'country', countryCode: 'tr', countryGroupId: 4 })).toMatchObject({ countryCode: 'TR', countryGroupId: null });
    expect(dutyRateProblems({ ...draft, scope: 'group', countryGroupId: null, ratePct: '1500', validTo: '2026-01-01' })).toEqual({
      countryGroupId: 'purch.imp.err.required',
      ratePct: 'purch.imp.err.rate',
      validTo: 'purch.imp.err.validTo',
    });
    const existing = dutyRateDraft(
      {
        id: 3,
        cnCode: '39191080',
        countryCode: null,
        countryGroupId: 4,
        preferenceCode: '300',
        measureType: 1,
        ratePct: '0',
        proofOfOriginType: 'EUR.1',
        validFrom: '2026-01-01',
        validTo: null,
        source: 1,
      },
      '2026-12-08',
    );
    expect(existing).toMatchObject({ scope: 'group', countryGroupId: 4, ratePct: '0' });
  });

  it('grupul de țări: lista se scrie liber, se normalizează și se deduplică', () => {
    expect(countryList('tr, ma;  TR eg')).toEqual(['TR', 'MA', 'EG']);
    const draft = { id: null, code: 'euromed', name: 'Euro-Med', isActive: true, countries: 'tr, ma' };
    expect(countryGroupProblems(draft)).toEqual({});
    expect(countryGroupPayload(draft)).toEqual({ id: null, code: 'EUROMED', name: 'Euro-Med', isActive: true, countries: ['TR', 'MA'] });
    expect(countryGroupProblems({ ...draft, countries: 'TUR' }).countries).toBe('purch.imp.err.country');
  });

  it('dosarul de import: furnizorul e obligatoriu, sosirea după plecare, iar documentele legate rămân neschimbate', () => {
    expect(shipmentProblems(shipmentDraft(undefined)).partner).toBe('purch.imp.err.required');
    const shipment = {
      id: 2,
      number: 'IMP-0007',
      partnerId: 3,
      partnerName: 'Shenzhen Pack',
      incoterm: 'CIF',
      incotermPlace: 'Constanța',
      transportModeCode: '1',
      containerOrVehicleNo: 'MSCU1234567',
      uit: null,
      etd: '2026-11-01',
      eta: '2026-12-10',
      arrivedAt: null,
      status: 2,
      notes: null,
      documents: [{ documentType: 'Purchasing.PurchaseOrder', documentId: 40, number: 'CF 0040', status: 3 }],
      expectedCosts: [{ id: 8, component: 6, description: 'Comision vamal', estimatedRon: '800', invoiceId: null }],
      rowVersion: 'BBBB',
    } as ImportShipment;
    const draft = shipmentDraft(shipment);
    expect(shipmentProblems({ ...draft, eta: '2026-10-01' }).eta).toBe('purch.imp.err.eta');
    const body = shipmentPayload({ ...draft, expectedCosts: [{ ...first(draft.expectedCosts), estimatedRon: '950,50' }] });
    expect(body).toMatchObject({ id: 2, partnerId: 3, number: 'IMP-0007', documents: shipment.documents, rowVersion: 'BBBB' });
    expect(body.expectedCosts).toEqual([{ id: 8, component: 6, description: 'Comision vamal', estimatedRon: '950.5', invoiceId: null }]);
  });
});
