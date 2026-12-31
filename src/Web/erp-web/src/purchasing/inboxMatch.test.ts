import { describe, expect, it } from 'vitest';
import { PATTERN_LENGTH, commonProposal, commonTargets, commonUom, suggestPattern } from './inboxMatch';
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
