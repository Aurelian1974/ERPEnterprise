import { describe, expect, it } from 'vitest';
import { ro } from '../i18n/ro';
import {
  ITEM_KINDS, PRIORITIES, addSupplier, emptyFormLine, hasErrors, toSaveQuotation, toSaveRequest, toSaveRfq, validateQuotation, validateRequest, validateRfq,
  type FormLine, type QuotationHeader,
} from './needsForms';

// Achizitii A2: formularele referatului, cererii de oferta manuale (CO-MAN) si ofertei manuale (OF-MAN).
const line = (patch: Partial<FormLine>): FormLine => ({ ...emptyFormLine(), ...patch });

describe('referatul', () => {
  const header = { neededBy: '2026-12-20', priority: 1, warehouseId: null, justification: '  Birou nou ' };

  it('linia necodificată cere descrierea, UM-ul și prețul estimat; cea din catalog își poate lăsa prețul gol', () => {
    const free = line({ description: '', qty: '2' });
    const coded = line({ itemVariantId: 7, qty: '1,5' });
    const e = validateRequest(header, [free, coded]);
    expect(e.lines.get(free.key)).toEqual({ variant: true, uom: true, price: true });
    expect(e.lines.has(coded.key)).toBe(false);
    expect(validateRequest({ ...header, neededBy: '' }, []).header).toEqual({ neededBy: true, lines: true });
  });

  it('trimite descrierea și felul bunului doar pe linia necodificată, iar prețul gol rămâne de propus pe server', () => {
    const save = toSaveRequest(null, header, [line({ description: 'Scaun ergonomic', itemKind: 4, uomId: 3, qty: '2', price: '1250,50' }),
      line({ itemVariantId: 7, uomId: 1, qty: '1,5', description: 'ignorat' })], null);
    expect(save.justification).toBe('Birou nou');
    expect(save.lines[0]).toMatchObject({ itemVariantId: null, description: 'Scaun ergonomic', itemKind: 4, qty: 2, estimatedUnitPrice: 1250.5 });
    expect(save.lines[1]).toMatchObject({ itemVariantId: 7, description: null, itemKind: null, qty: 1.5, estimatedUnitPrice: null });
  });
});

describe('cererea de ofertă manuală', () => {
  const header = { responseDueAt: '', deliveryWarehouseId: null, deliveryDate: '', currencyCode: '', incoterm: '', message: '' };

  it('cere un furnizor invitat, iar termenul de răspuns nu trece de data de livrare', () => {
    const lines = [line({ itemVariantId: 5, qty: '10' })];
    expect(validateRfq(header, lines, []).header).toEqual({ suppliers: true });
    const suppliers = addSupplier(addSupplier([], { partnerId: 4, partnerName: 'A', contactEmail: '' }), { partnerId: 4, partnerName: 'A', contactEmail: 'x' });
    expect(suppliers).toHaveLength(1);
    expect(hasErrors(validateRfq({ ...header, responseDueAt: '2026-12-20', deliveryDate: '2026-12-15' }, lines, suppliers))).toBe(true);
    expect(hasErrors(validateRfq(header, lines, suppliers))).toBe(false);
  });

  it('termenul gol înseamnă implicitul din setări; specificația vine din observațiile liniei', () => {
    const save = toSaveRfq(header, [line({ description: 'Paleți EUR', uomId: 2, qty: '100', notes: 'tratați termic' })],
      [{ partnerId: 4, partnerName: 'A', contactEmail: '' }]);
    expect(save).toMatchObject({ id: null, responseDueAt: null, language: 'ro', suppliers: [{ partnerId: 4, contactEmail: null, language: 'ro' }] });
    expect(save.lines[0]).toMatchObject({ itemVariantId: null, description: 'Paleți EUR', uomId: 2, qty: 100, specification: 'tratați termic', estimatedUnitPriceRon: null });
  });
});

describe('oferta manuală', () => {
  const header: QuotationHeader = {
    partnerId: 9, partnerName: 'Furnizor', supplierReference: ' OF-12 ', quoteDate: '2026-12-08', validUntil: '2026-12-31', currencyCode: 'EUR',
    paymentTermDays: '30', leadTimeDays: '', incoterm: '', incotermPlace: '', freight: '120,5', minOrder: '', notes: '',
  };

  it('linia are articol din catalog și preț; valabilitatea nu e înaintea ofertei; zilele sunt întregi', () => {
    const free = line({ description: 'necodificat', qty: '1', price: '2' });
    const e = validateQuotation({ ...header, validUntil: '2026-12-01', paymentTermDays: '3,5' }, [free, line({ itemVariantId: 3, qty: '1', price: '' })]);
    expect(e.header).toMatchObject({ validUntil: true, paymentTermDays: true });
    expect(e.lines.get(free.key)?.variant).toBe(true);
    expect([...e.lines.values()].some((x) => x.price === true)).toBe(true);
  });

  it('se înregistrează direct, fără cerere, cu transportul și discountul ca numere', () => {
    const save = toSaveQuotation(header, [line({ itemVariantId: 3, uomId: 1, qty: '50', price: '4,25', discountPct: '5', leadTimeDays: '7' })]);
    expect(save).toMatchObject({ rfqId: null, supplierReference: 'OF-12', paymentTermDays: 30, leadTimeDays: null, freightAmount: 120.5, minOrderAmount: null, register: true });
    expect(save.lines[0]).toMatchObject({ rfqLineId: null, qty: 50, minQty: 0, unitPrice: 4.25, discountPct: 5, leadTimeDays: 7, isAlternative: false });
  });
});

it('fiecare prioritate și fel de bun are text', () => {
  const texts = ro as Record<string, string>;
  for (const p of PRIORITIES) expect(texts[`purch.form.priority.${p}`]).toBeTruthy();
  for (const k of ITEM_KINDS) expect(texts[`purch.form.itemKind.${k}`]).toBeTruthy();
});
