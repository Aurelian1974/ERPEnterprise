import { describe, expect, it } from 'vitest';
import { addMonths, rolesChanged } from './UserForm';

describe('formularul utilizatorului', () => {
  it('trimite rolurile doar când s-au schimbat (ordinea nu contează)', () => {
    const before = [
      { roleId: 2, node: 'c-1' },
      { roleId: 3, node: 'b-4' },
    ];

    expect(
      rolesChanged(before, [
        { roleId: 3, node: 'b-4' },
        { roleId: 2, node: 'c-1' },
      ]),
    ).toBe(false);
    expect(rolesChanged(before, [{ roleId: 2, node: 'c-1' }])).toBe(true);
    expect(rolesChanged(before, [...before, { roleId: null, node: 'c-1' }])).toBe(true);
    expect(
      rolesChanged(before, [
        { roleId: 2, node: 'c-2' },
        { roleId: 3, node: 'b-4' },
      ]),
    ).toBe(true);
  });

  it('adaugă luni ca pe server, cu ziua limitată la sfârșitul lunii', () => {
    expect(addMonths('2026-01-31', 1)).toBe('2026-02-28');
    expect(addMonths('2026-11-15', 12)).toBe('2027-11-15');
  });
});
