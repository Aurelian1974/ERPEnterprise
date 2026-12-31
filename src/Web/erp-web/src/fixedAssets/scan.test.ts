import { beforeEach, describe, expect, it } from 'vitest';
import { ApiError } from '../api/problem';
import {
  applyScan,
  downloadLists,
  matchesSearch,
  newScan,
  scannedCode,
  readQueue,
  rejectedScans,
  scanCounters,
  storedList,
  storedScope,
  storeList,
  storeScope,
  writeQueue,
  type ScanLine,
  type ScanList,
  type ScanScope,
} from './scanApi';

// Scanarea pe telefon (02.15 M7 3.2; pasul M7.2): aplicarea locală a scanării ca pe server, contoarele locației și coada offline cu ScanId (M7-A2).

const line = (over: Partial<ScanLine>): ScanLine => ({
  id: 1,
  lineKind: 1,
  labelCode: 'MF 000402',
  name: 'Videoproiector',
  expectedLocationId: 10,
  expectedLocationName: 'Sala',
  expectedQuantity: '1',
  checkMode: 1,
  isConserved: false,
  foundQuantity: null,
  foundLocationId: null,
  condition: null,
  scannedAt: null,
  serialNumber: null,
  labelRenewal: false,
  ...over,
});

const list: ScanList = {
  header: {
    assetCountId: 7,
    number: 'INV 000012',
    countDate: '2026-12-10',
    locationId: 10,
    locationCode: 'SALA',
    locationName: 'Sala',
    committeeNo: 1,
    committeeName: 'Comisia 1',
  },
  lines: [
    line({}),
    line({ id: 2, lineKind: 2, labelCode: 'OB 000688', name: 'Scaun vizitator', expectedQuantity: '12' }),
    line({
      id: 3,
      labelCode: 'MF 000433',
      name: 'Laptop',
      expectedLocationId: 20,
      expectedLocationName: 'Birou etaj 2',
      foundLocationId: 10,
      foundQuantity: '1',
      scannedAt: '2026-12-10T08:00:00Z',
    }),
  ],
  extras: [],
};

describe('scanarea inventarului', () => {
  beforeEach(() => localStorage.clear());

  it('marchează eticheta de pe listă ca găsită, fără să țină cont de majuscule, cu starea tehnică', () => {
    const r = applyScan(list, newScan(7, 10, { code: 'mf 000402', condition: 2 }));
    expect(r.outcome).toBe('found');
    expect(r.line).toMatchObject({ foundQuantity: '1', foundLocationId: 10, condition: 2 });
    expect(scanCounters(r.list)).toEqual({ expected: 2, found: 1, missing: 1 });
  });

  it('numără pozițiile OB: cantitatea dată înlocuiește, scanarea fără cantitate adaugă una', () => {
    const counted = applyScan(list, newScan(7, 10, { code: 'OB 000688', quantity: 11 })).list;
    const plus = applyScan(counted, newScan(7, 10, { code: 'OB 000688' }));
    expect(plus.line?.foundQuantity).toBe('12');
  });

  it('semnalează bunul din altă locație, eticheta necunoscută și bunul fără etichetă', () => {
    expect(applyScan(list, newScan(7, 30, { code: 'MF 000402' })).outcome).toBe('otherLocation');
    expect(applyScan(list, newScan(7, 10, { code: 'XX-999' })).outcome).toBe('unknown');
    expect(applyScan(list, newScan(7, 10, { description: 'Tablă' })).outcome).toBe('unlabeled');
  });

  it('păstrează lista și coada pe telefon, cu identificatori diferiți pentru fiecare scanare', () => {
    storeList(list);
    expect(storedList(7, 10)?.lines).toHaveLength(3);
    const a = newScan(7, 10, { code: 'MF 000402' });
    const b = newScan(7, 10, { code: '  ', description: ' Tablă ' });
    writeQueue([a, b]);
    expect(readQueue().map((q) => q.scanId)).toEqual([a.scanId, b.scanId]);
    expect(a.scanId).not.toBe(b.scanId);
    expect(b).toMatchObject({ code: null, description: 'Tablă' });
    writeQueue([]);
    expect(readQueue()).toEqual([]);
  });

  it('găsește bunul cu eticheta deteriorată după cod, denumire sau serie, fără diacritice (pasul M7.7a)', () => {
    const projector = line({ name: 'Videoproiector Epson în sală', serialNumber: 'X7KQ-0042' });
    expect(matchesSearch(projector, '')).toBe(true);
    expect(matchesSearch(projector, 'epson in sala')).toBe(true);
    expect(matchesSearch(projector, 'x7kq')).toBe(true);
    expect(matchesSearch(projector, '000402')).toBe(true);
    expect(matchesSearch(projector, 'laptop')).toBe(false);
  });

  it('scanarea „etichetă de reînnoit” marchează linia și pleacă în coadă cu marcajul', () => {
    const scan = newScan(7, 10, { code: 'MF 000402', labelRenewal: true });
    expect(scan.labelRenewal).toBe(true);
    const r = applyScan(list, scan);
    expect(r.line).toMatchObject({ foundQuantity: '1', labelRenewal: true });
    expect(applyScan(r.list, newScan(7, 10, { code: 'MF 000402' })).line?.labelRenewal).toBe(true);
    expect(newScan(7, 10, { code: 'MF 000402' }).labelRenewal).toBe(false);
  });
});

describe('scanarea offline în toate locațiile comisiei (plan 5.1, E20)', () => {
  beforeEach(() => localStorage.clear());

  const place = (locationId: number, locationCode: string): ScanScope => ({
    assetCountId: 7,
    number: 'INV 000012',
    countDate: '2026-12-10',
    locationId,
    locationCode,
    locationName: locationCode,
    committeeNo: 1,
    committeeName: 'Comisia 1',
    expected: 2,
    found: 0,
    finishedAt: null,
  });

  it('descarcă lista fiecărei locații și reaplică peste ea scanările din coadă', async () => {
    writeQueue([newScan(7, 10, { code: 'MF 000402' })]);
    const other: ScanList = { ...list, header: { ...list.header, locationId: 20, locationCode: 'BIROU' }, lines: [line({ id: 9, labelCode: 'MF 000500' })] };
    const saved = await downloadLists([place(10, 'SALA'), place(20, 'BIROU')], (_countId, locationId) => Promise.resolve(locationId === 10 ? list : other));
    expect(saved).toBe(2);
    expect(storedList(7, 10)?.lines[0]?.foundQuantity).toBe('1');
    expect(storedList(7, 20)?.lines[0]?.labelCode).toBe('MF 000500');
  });

  it('păstrează locațiile comisiei pe telefon pentru pagina fără legătură cu serverul', () => {
    expect(storedScope()).toBeUndefined();
    storeScope([place(10, 'SALA')]);
    expect(storedScope()?.map((s) => s.locationCode)).toEqual(['SALA']);
  });
});

describe('codul DataMatrix cu denumirea (plan 5.1, E10)', () => {
  it('păstrează numai numărul de inventar, până la separator', () => {
    expect(scannedCode('MF 000402|Videoproiector Epson')).toBe('MF 000402');
    expect(scannedCode(' OB 000688 ')).toBe('OB 000688');
    expect(newScan(7, 10, { code: 'MF 000402|Videoproiector' }).code).toBe('MF 000402');
  });
});

describe('lotul refuzat pe rând (R137)', () => {
  const batch = [newScan(7, 10, { code: 'MF 1' }), newScan(7, 10, { code: 'X'.repeat(41) }), newScan(7, 10, { code: 'MF 2' })];
  const refused = (status: number, errors: Record<string, string[]>) => new ApiError(status, { detail: 'Datele trimise nu sunt valide.', errors });

  it('numește numai scanările din erorile pe `scans[i]`, cu mesajele lor', () => {
    const rejected = rejectedScans(
      refused(400, {
        'scans[1].code': ['Rândul 2: Codul are cel mult 40 de caractere.'],
        'scans[1].description': ['Rândul 2: Descrierea are cel mult 400 de caractere.'],
      }),
      batch,
    );
    expect([...(rejected?.entries() ?? [])]).toEqual([
      [batch[1]?.scanId, ['Codul are cel mult 40 de caractere.', 'Descrierea are cel mult 400 de caractere.']],
    ]);
  });

  it('refuzul care privește tot lotul nu numește scanări', () => {
    expect(rejectedScans(refused(400, { scans: ['Fiecare scanare are alt identificator.'] }), batch)).toBeUndefined();
    expect(rejectedScans(refused(400, { 'scans[3].code': ['Codul are cel mult 40 de caractere.'] }), batch)).toBeUndefined();
    expect(rejectedScans(refused(400, {}), batch)).toBeUndefined();
    expect(rejectedScans(refused(409, { 'scans[1].code': ['x'] }), batch)).toBeUndefined();
    expect(rejectedScans(new TypeError('Failed to fetch'), batch)).toBeUndefined();
  });
});
