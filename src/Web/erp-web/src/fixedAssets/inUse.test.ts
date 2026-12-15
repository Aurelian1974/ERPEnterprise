import { describe, expect, it } from 'vitest';
import { inUseErrors, pendingLines, serialNumberOf, splitLine, type InUseLineDraft } from './inUseApi';

// Darea în folosință (02.15 M6 3.1; pasul M6.1): regulile ciornei din ecranul m6-02.

const line = (patch: Partial<InUseLineDraft> = {}): InUseLineDraft => ({
  lineNumber: 1,
  sourceLineId: 10,
  itemId: 5,
  itemLabel: 'MON · Monitor',
  quantity: '3',
  unitValue: '1240',
  employeeId: null,
  locationId: null,
  costCenterId: null,
  ...patch,
});

describe('darea în folosință (M6.1)', () => {
  it('ciorna cere data, linii, articolul, cantitatea pozitivă și valoarea unitară zecimală', () => {
    expect(inUseErrors({ date: '', notes: '', lines: [] })).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
    expect(inUseErrors({ date: '2026-12-11', notes: '', lines: [line({ itemId: null, quantity: '0', unitValue: '-1' })] })).toEqual([
      'fa.inuse.itemRequired',
      'fa.inuse.quantityInvalid',
      'fa.inuse.valueInvalid',
    ]);
    expect(inUseErrors({ date: '2026-12-11', notes: '', lines: [line({ quantity: '2,5', unitValue: '10.123456' })] })).toEqual([]);
  });

  it('liniile fără persoană și fără locație sunt „de dat în folosință”', () => {
    expect(pendingLines([line(), line({ employeeId: 7 }), line({ locationId: 3 })])).toBe(1);
  });

  it('împărțirea unei linii a bonului lasă o bucată și mută restul pe o linie nouă fără primitor', () => {
    const split = splitLine([line({ employeeId: 7 })], 1);
    expect(split.map((l) => [l.lineNumber, l.sourceLineId, l.quantity, l.employeeId])).toEqual([
      [1, 10, '1', 7],
      [2, 10, '2', null],
    ]);
    expect(splitLine([line({ quantity: '1' })], 1)).toHaveLength(1);
    expect(splitLine([line({ quantity: '2.5' })], 1)).toHaveLength(1);
  });
});

describe('seria obiectului de inventar (plan 5.1, E9)', () => {
  it('trimite seria fără spațiile de la capete, iar textul gol o șterge', () => {
    expect(serialNumberOf('  SN-1 ')).toBe('SN-1');
    expect(serialNumberOf('   ')).toBeNull();
  });
});
