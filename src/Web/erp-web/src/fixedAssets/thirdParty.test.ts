import { describe, expect, it } from 'vitest';
import { expiresWithin, saveBody, totalsByAccount, type ThirdPartyAsset, type ThirdPartyDraft } from './thirdPartyApi';

const row = (o: Partial<ThirdPartyAsset>): ThirdPartyAsset => ({
  id: 1,
  kind: 1,
  offBalanceAccountCode: '8031',
  inventoryNumber: null,
  name: 'Bun',
  ownerPartnerId: 5,
  ownerName: 'Proprietar',
  contractNumber: null,
  contractStart: null,
  contractEnd: null,
  declaredValue: '0.00',
  locationId: 2,
  locationName: 'Loc',
  employeeId: null,
  employeeName: null,
  receivedOn: '2026-12-01',
  returnedOn: null,
  status: 1,
  notes: null,
  rowVersion: 'AA==',
  ...o,
});

describe('bunurile terților (M6.7, m6-05)', () => {
  it('totalizează pe 8031 și 8033 numai bunurile în evidență', () => {
    expect(
      totalsByAccount([
        row({ declaredValue: '142000.00' }),
        row({ declaredValue: '21500.10' }),
        row({ offBalanceAccountCode: '8033', declaredValue: '4800.00' }),
        row({ offBalanceAccountCode: '8033', declaredValue: '999.00', status: 2 }),
      ]),
    ).toEqual([
      { account: '8031', total: '163500.10' },
      { account: '8033', total: '4800.00' },
    ]);
  });

  it('contractul expiră în fereastră numai dacă bunul e activ și are sfârșit', () => {
    expect(expiresWithin(row({ contractEnd: '2027-01-31' }), '2026-12-11', 90)).toBe(true);
    expect(expiresWithin(row({ contractEnd: '2028-05-31' }), '2026-12-11', 90)).toBe(false);
    expect(expiresWithin(row({ contractEnd: null }), '2026-12-11', 90)).toBe(false);
    expect(expiresWithin(row({ contractEnd: '2027-01-31', status: 2 }), '2026-12-11', 90)).toBe(false);
  });

  it('trimite câmpurile goale ca null și persoana lipsă fără Id', () => {
    const draft: ThirdPartyDraft = {
      id: null,
      kind: 2,
      inventoryNumber: ' ',
      allocateNumber: true,
      name: ' Paleți ',
      owner: { id: 7, name: 'Client' },
      contractNumber: '',
      contractStart: '',
      contractEnd: '2027-03-31',
      declaredValue: 3_360,
      locationId: 4,
      employeeId: 0,
      receivedOn: '2026-12-01',
      notes: '',
      rowVersion: null,
    };
    expect(saveBody(draft)).toEqual({
      id: null,
      kind: 2,
      inventoryNumber: null,
      name: 'Paleți',
      ownerPartnerId: 7,
      contractNumber: null,
      contractStart: null,
      contractEnd: '2027-03-31',
      declaredValue: '3360',
      locationId: 4,
      employeeId: null,
      receivedOn: '2026-12-01',
      notes: null,
      rowVersion: null,
      allocateNumber: true,
    });
    expect(saveBody({ ...draft, inventoryNumber: 'BT-7' }).allocateNumber).toBe(false);
  });
});
