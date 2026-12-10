import { describe, expect, it } from 'vitest';
import { addCandidates, applyPlaceToAll, operationPill, scannedLine, transferErrors, type TransferDraft, type TransferLine, type TransferLineDraft } from './transfersApi';

const line = (assetId: number, locationId: number | null, costCenterId: number | null): TransferLineDraft => ({
  assetId, inventoryNumber: `MF ${assetId}`, name: 'Laptop', from: '—', locationId, responsibleEmployeeId: null, costCenterId, departmentId: assetId,
});

const draft: TransferDraft = { transactionTypeId: 1, date: '2026-11-25', reasonId: null, fromEmployeeId: null, toEmployeeId: null, notes: '', lines: [line(1, 2, 3)] };

describe('Mijloace fixe › bonul de mișcare (M4.1)', () => {
  it('cere tranzacția, data și cel puțin o fișă', () => {
    expect(transferErrors(draft)).toEqual([]);
    expect(transferErrors({ ...draft, transactionTypeId: null, date: '', lines: [] }))
      .toEqual(['fa.bmf.transactionRequired', 'fa.bmf.dateRequired', 'fa.bmf.linesRequired']);
  });

  it('aplică locul primei linii pe toate, fără să schimbe departamentul fiecărei fișe', () => {
    const all = applyPlaceToAll([line(1, 10, 20), line(2, null, null)]);
    expect(all.map((l) => [l.locationId, l.costCenterId, l.departmentId])).toEqual([[10, 20, 1], [10, 20, 2]]);
    expect(applyPlaceToAll([])).toEqual([]);
  });

  it('adaugă selecția în masă fără dubluri, cu locul curent ca loc nou', () => {
    const added = addCandidates([line(1, 2, 3)], [
      { assetId: 1, inventoryNumber: 'MF 1', name: 'Laptop', locationId: null, responsibleEmployeeId: null, costCenterId: null, departmentId: null, validFrom: '2026-11-10' },
      { assetId: 7, inventoryNumber: 'MF 7', name: 'Monitor', locationId: 4, responsibleEmployeeId: null, costCenterId: 5, departmentId: null, validFrom: '2026-11-10' },
    ], () => 'Cluj');
    expect(added.map((l) => l.assetId)).toEqual([1, 7]);
    expect(added[1]).toMatchObject({ locationId: 4, costCenterId: 5, responsibleEmployeeId: null, from: 'Cluj' });
  });

  it('recunoaște eticheta scanată fără majuscule și refuză fișele străine sau primite', () => {
    const lines = [
      { assetId: 1, inventoryNumber: 'MF 000434', receivedAt: null },
      { assetId: 2, inventoryNumber: 'MF 000435', receivedAt: '2026-11-26T10:13:00' },
    ] as unknown as TransferLine[];
    expect(scannedLine(lines, ' mf 000434 ')).toEqual({ assetId: 1 });
    expect(scannedLine(lines, 'MF 000435')).toEqual({ error: 'fa.bmf.scanDone' });
    expect(scannedLine(lines, 'MF 999999')).toEqual({ error: 'fa.bmf.scanUnknown' });
  });

  it('starea validată e verde, ciorna galbenă, celelalte stinse', () => {
    expect([1, 3, 8, 9].map(operationPill)).toEqual(['pill warn', 'pill ok', 'pill off', 'pill off']);
  });
});
