import { describe, expect, it } from 'vitest';
import { documentTypes, splitLine, toLinesBody } from './documentsApi';

// Primitorul obiectelor de inventar pe bonul de consum (02.15 M6.2).

describe('bonul de consum cu obiecte de inventar (M6.2)', () => {
  it('numai bonul de consum are coloanele primitorului', () => {
    expect(documentTypes.BC?.receivers).toBe(true);
    expect(documentTypes.ND?.receivers).toBeUndefined();
  });

  it('linia trimite persoana și locația primitoare, sau null', () => {
    const base = { itemVariantId: 5, label: 'MON', qty: '3', unitCost: '', lotCode: '', expiry: '', confirmNewExpiry: false };
    const [withReceiver, without] = toLinesBody([{ ...base, employee: { id: 7, name: 'Pop Ana' }, locationId: '12' }, base]);
    expect([withReceiver?.employeeId, withReceiver?.locationId]).toEqual([7, 12]);
    expect([without?.employeeId, without?.locationId]).toEqual([null, null]);
  });

  it('„Adaugă primitor” pune după linie o copie fără primitor și fără cantitate', () => {
    const base = { itemVariantId: 5, label: 'MON', qty: '3', unitCost: '', lotCode: '', expiry: '', confirmNewExpiry: false, inventoryObject: true };
    const other = { ...base, itemVariantId: 9, label: 'SCAUN' };
    const split = splitLine([{ ...base, employee: { id: 7, name: 'Pop Ana' }, locationId: '12' }, other], 0);
    expect(split.map((l) => [l.itemVariantId, l.qty, l.employee?.id ?? null, l.locationId])).toEqual([
      [5, '3', 7, '12'],
      [5, '', null, '12'],
      [9, '3', null, undefined],
    ]);
    expect(splitLine([base], 4)).toEqual([base]);
  });
});
