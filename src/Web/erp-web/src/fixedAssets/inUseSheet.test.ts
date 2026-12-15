import { describe, expect, it } from 'vitest';
import { sheetQuery, unconfirmedIds, type InUseSheetFilters } from './inUseApi';

const base: InUseSheetFilters = {
  mode: 'person',
  employeeId: null,
  locationId: null,
  date: '2026-12-05',
  from: '2026-01-01',
  includeAssets: true,
  includeThirdParty: false,
  showValues: true,
};

describe('fișa obiectelor de inventar (M6.5, m6-03)', () => {
  it('cere persoana sau locația înainte de interogare', () => {
    expect(sheetQuery(base)).toBeUndefined();
    expect(sheetQuery({ ...base, mode: 'location', employeeId: 7 })).toBeUndefined();
  });

  it('trimite persoana cu mijloacele fixe și locația fără ele', () => {
    expect(sheetQuery({ ...base, employeeId: 7 })).toEqual({
      employeeId: 7,
      date: '2026-12-05',
      from: '2026-01-01',
      includeAssets: true,
      includeThirdParty: false,
      showValues: true,
    });
    expect(sheetQuery({ ...base, mode: 'location', locationId: 3, from: '', showValues: false })).toEqual({
      locationId: 3,
      date: '2026-12-05',
      includeAssets: false,
      includeThirdParty: false,
      showValues: false,
    });
  });

  it('alege pozițiile neconfirmate pentru „Bunurile mele”', () => {
    expect(
      unconfirmedIds([
        { id: 1, lastConfirmedOn: '2026-12-02' },
        { id: 2, lastConfirmedOn: null },
      ]),
    ).toEqual([2]);
  });
});
