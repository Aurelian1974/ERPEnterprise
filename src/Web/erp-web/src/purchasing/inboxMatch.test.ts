import { describe, expect, it } from 'vitest';
import type { ItemDetail, ItemLookups } from '../items/itemApi';
import { PATTERN_LENGTH, commonProposal, commonTargets, commonUom, itemPrefill, suggestPattern, unitName, unitOfLines } from './inboxMatch';
import type { InboxLine } from './invoicesApi';

describe('potrivirea liniilor din inbox', () => {
  it.each([
    [['Chirie decembrie 2026'], 'Chirie decembrie*'],
    [['Abonament'], 'Abonament*'],
    [['  Energie   electrică 12/2026 ', 'ENERGIE electrică reactivă'], 'Energie electrică*'],
    // Fără început comun sau cu o cifră pe primul loc, tiparul se scrie de om.
    [['Croissant cu unt', 'Plăcintă cu mere'], ''],
    [['3M bandă adezivă'], ''],
    [['Taxă* specială'], ''],
    [[], ''],
  ])('tiparul propus pentru %j e „%s”', (names, pattern) => {
    expect(suggestPattern(names)).toBe(pattern);
  });

  it('tiparul propus încape în regulă', () => {
    expect(suggestPattern([`${'a'.repeat(200)} ${'b'.repeat(200)}`])).toHaveLength(PATTERN_LENGTH);
  });

  const line = (patch: Partial<InboxLine>) =>
    ({ itemVariantId: 5, itemId: 50, uomId: 1, uneceCode: 'H87', variantCode: 'SRV', variantName: 'Servicii', ...patch }) as InboxLine;

  it('se propune numai articolul comun tuturor liniilor', () => {
    expect(commonProposal([line({}), line({})])).toEqual({ id: 5, label: 'SRV · Servicii', itemId: 50 });
    expect(commonProposal([line({}), line({ itemVariantId: 6 })])).toBeUndefined();
    expect(commonProposal([line({}), line({ itemVariantId: null })])).toBeUndefined();
    expect(commonProposal([line({ itemVariantId: null })])).toBeUndefined();
    expect(commonProposal([])).toBeUndefined();
  });

  it.each([
    ['potrivite în același UM, din unități diferite ale furnizorului', [line({}), line({ uneceCode: 'C62' })], 5, 1],
    ['potrivite cu articolul în UM-uri diferite', [line({}), line({ uomId: 2 })], 5, 'mixed'],
    ['una potrivită, alta nu, în aceeași unitate', [line({ uomId: 2 }), line({ itemVariantId: null, uomId: null })], 5, 2],
    ['una potrivită, alta nu, în unități diferite', [line({ uomId: 2 }), line({ itemVariantId: null, uomId: null, uneceCode: 'XBX' })], 5, 'mixed'],
    ['potrivite cu alt articol, în aceeași unitate a furnizorului', [line({}), line({ uomId: 2 })], 6, undefined],
    ['potrivite cu alt articol, în unități diferite', [line({}), line({ uneceCode: 'XBX' })], 6, 'mixed'],
  ])('UM-ul liniilor %s', (_, lines, variantId, expected) => {
    expect(commonUom(lines, variantId)).toBe(expected);
  });

  it('centrul de cost și proiectul se propun numai când sunt ale tuturor liniilor', () => {
    const adm = { costCenterId: 4, costCenterCode: 'ADM' };
    const p1 = { projectId: 8, projectCode: 'P1' };
    const none = { costCenterId: null, costCenterCode: null, projectId: null, projectCode: null };
    expect(commonTargets([line({ ...adm, ...p1 }), line({ ...adm, projectId: null, projectCode: null })])).toEqual({ ...none, ...adm });
    expect(commonTargets([line({ ...adm, ...p1 }), line(none)])).toEqual(none);
  });
});

describe('articolul nou din liniile inbox-ului (R314)', () => {
  const line = (patch: Partial<InboxLine>) =>
    ({ name: 'Apă plată 0,5 L', gtin: '5941234500018', uneceCode: 'H87', vatCategory: 'S', vatRatePct: '11.00', ...patch }) as InboxLine;
  const rate = (id: number, category: string, percent: string, validFrom = '2025-08-01', validTo: string | null = null) => ({
    id,
    category,
    percent,
    validFrom,
    validTo,
  });
  const set = (id: number, isActive: boolean, ...units: readonly number[]) => ({ id, isActive, lines: units.map((uomId, i) => ({ uomId, isBase: i === 0 })) });
  const lookups = {
    vatRates: [
      rate(1, 'S', '21.00'),
      rate(2, 'S', '11.00', '2027-01-01'),
      rate(3, 'S', '11.00'),
      rate(4, 'S', '19.00', '2017-01-01', '2025-07-31'),
      rate(5, 'E', '0.00'),
      rate(6, 'AE', '0.00'),
      rate(7, 'O', '0.00'),
    ],
    units: [
      { id: 1, uneceCode: 'H87' },
      { id: 2, uneceCode: 'KGM' },
      { id: 3, uneceCode: 'XBX', code: 'bax' },
    ],
    uomSets: [set(10, true, 1, 3), set(11, true, 1), set(12, false, 2), set(13, true, 2)],
  } as unknown as ItemLookups;
  const prefill = (...lines: readonly InboxLine[]) => itemPrefill(lines, lookups, '2026-12-31');

  it('ia denumirea, cota în vigoare, cel mai simplu set cu unitatea liniei și codul de bare', () => {
    expect(prefill(line({}))).toEqual({ name: 'Apă plată 0,5 L', defaultVatRateId: 3, uomSetId: 11, barcode: '5941234500018' });
    expect(prefill(line({ uneceCode: 'KGM', vatCategory: 'E', vatRatePct: '0' }))).toMatchObject({ defaultVatRateId: 5, uomSetId: 13 });
  });

  it.each([
    ['taxare inversă', { vatCategory: 'AE', vatRatePct: '0' }],
    ['furnizor neplătitor', { vatCategory: 'O', vatRatePct: '0' }],
    ['cotă ieșită din vigoare', { vatRatePct: '19' }],
  ])('cota rămâne cea obișnuită a fișei: %s', (_, patch) => {
    expect(prefill(line(patch))).not.toHaveProperty('defaultVatRateId');
  });

  it('codul de bare greșit și denumirea prea lungă nu trec în fișă', () => {
    expect(prefill(line({ gtin: '5941234500019', name: 'x'.repeat(300) }))).toEqual({ name: 'x'.repeat(250), defaultVatRateId: 3, uomSetId: 11 });
  });

  it.each([
    ['05941234500018', '5941234500018'],
    ['00000096385074', '96385074'],
    ['15941234500015', '15941234500015'],
  ])('codul de bare %s se ia cum e pe etichetă: %s', (gtin, barcode) => {
    expect(prefill(line({ gtin }))).toMatchObject({ barcode });
  });

  it.each([
    ['unitatea nu e baza niciunui set activ', [line({ uneceCode: 'XBX' })]],
    ['unitatea nu e în nomenclator', [line({ uneceCode: 'C62' })]],
    ['liniile au unități diferite', [line({}), line({ uneceCode: 'KGM' })]],
  ])('codul de bare nu se ia fără unitatea lui: %s', (_, lines) => {
    expect(prefill(...lines)).toEqual({ name: 'Apă plată 0,5 L', defaultVatRateId: 3 });
  });

  it('corespondența furnizorului trece înaintea codului UN/ECE: bucata lui e baxul nostru', () => {
    const boxed = line({ supplierUomId: 3 });
    const item = (uomSetId: number) => ({ uomSetId, baseUomId: 1, uoms: [] }) as unknown as ItemDetail;
    // Niciun set nu are baxul ca bază: nu se propune nici setul, nici codul lui de bare.
    expect(prefill(boxed)).toEqual({ name: 'Apă plată 0,5 L', defaultVatRateId: 3 });
    expect([unitOfLines([boxed], item(10), lookups), unitOfLines([boxed], item(11), lookups)]).toEqual([3, undefined]);
    expect([[boxed, boxed], [line({ uneceCode: 'KGM' })], [line({ uneceCode: null })]].map((lines) => unitName(lines, lookups))).toEqual([
      'H87 = bax',
      'KGM',
      '—',
    ]);
  });

  it('din mai multe linii se ia numai ce au toate la fel, cu denumirea primei linii', () => {
    expect(prefill(line({}), line({ name: 'Altă apă', gtin: '96385074', uneceCode: 'KGM' }))).toEqual({ name: 'Apă plată 0,5 L', defaultVatRateId: 3 });
    expect(prefill(line({}), line({ vatRatePct: '21', gtin: null }))).toEqual({ name: 'Apă plată 0,5 L', uomSetId: 11 });
  });

  it('unitatea liniei se caută în setul articolului și în excepțiile lui', () => {
    const item = { uomSetId: 11, baseUomId: 1, uoms: [] as { uomId: number }[] } as unknown as ItemDetail;
    expect(unitOfLines([line({})], item, lookups)).toBe(1);
    expect(unitOfLines([line({ uneceCode: 'XBX' })], item, lookups)).toBeUndefined();
    expect(unitOfLines([line({ uneceCode: 'XBX' })], { ...item, uoms: [{ uomId: 3 }] } as unknown as ItemDetail, lookups)).toBe(3);
    expect(unitOfLines([line({}), line({ uneceCode: 'XBX' })], item, lookups)).toBeUndefined();
    expect(unitOfLines([line({ uneceCode: null })], item, lookups)).toBeUndefined();
  });
});
