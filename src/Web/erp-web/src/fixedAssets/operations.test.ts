import { describe, expect, it } from 'vitest';
import {
  ESTIMATE,
  estimateErrors,
  estimateLineBody,
  RECLASS,
  type EstimateLineDraft,
  impairmentErrors,
  impairmentLineBody,
  revaluationErrors,
  revaluationLineBody,
  revaluationReportPath,
  improvementSources,
  nextMonth,
  valueChangeErrors,
  type ImpairmentLineDraft,
  type PendingIntake,
  type ValueChangeDraft,
  type ValueChangeLineDraft,
} from './valueChangesApi';
import {
  addCandidates,
  applyPlaceToAll,
  operationPill,
  scannedLine,
  transferErrors,
  type TransferDraft,
  type TransferLine,
  type TransferLineDraft,
} from './transfersApi';
import { conservationErrors, monthsSince, settingsMask, suspendedBooks } from './conservationsApi';
import { emptyTarget, MERGE, newRestructureDraft, restructureErrors, restructureTargetsBody, SPLIT } from './restructuresApi';

const line = (assetId: number, locationId: number | null, costCenterId: number | null): TransferLineDraft => ({
  assetId,
  inventoryNumber: `MF ${assetId}`,
  name: 'Laptop',
  from: '—',
  locationId,
  responsibleEmployeeId: null,
  costCenterId,
  departmentId: assetId,
  custodyId: assetId === 1 ? 9 : null,
});

const draft: TransferDraft = {
  transactionTypeId: 1,
  date: '2026-11-25',
  reasonId: null,
  fromEmployeeId: null,
  toEmployeeId: null,
  notes: '',
  lines: [line(1, 2, 3)],
};

describe('Mijloace fixe › bonul de mișcare (M4.1)', () => {
  it('cere tranzacția, data și cel puțin o fișă', () => {
    expect(transferErrors(draft)).toEqual([]);
    expect(transferErrors({ ...draft, transactionTypeId: null, date: '', lines: [] })).toEqual([
      'fa.bmf.transactionRequired',
      'fa.bmf.dateRequired',
      'fa.bmf.linesRequired',
    ]);
  });

  it('aplică locul primei linii pe toate, fără să schimbe departamentul fiecărei fișe', () => {
    const all = applyPlaceToAll([line(1, 10, 20), line(2, null, null)]);
    expect(all.map((l) => [l.locationId, l.costCenterId, l.departmentId, l.custodyId])).toEqual([
      [10, 20, 1, 9],
      [10, 20, 2, 9],
    ]);
    expect(applyPlaceToAll([])).toEqual([]);
  });

  it('adaugă selecția în masă fără dubluri, cu locul curent ca loc nou', () => {
    const added = addCandidates(
      [line(1, 2, 3)],
      [
        {
          assetId: 1,
          inventoryNumber: 'MF 1',
          name: 'Laptop',
          locationId: null,
          responsibleEmployeeId: null,
          costCenterId: null,
          departmentId: null,
          validFrom: '2026-11-10',
          custodyId: null,
        },
        {
          assetId: 7,
          inventoryNumber: 'MF 7',
          name: 'Monitor',
          locationId: 4,
          responsibleEmployeeId: null,
          costCenterId: 5,
          departmentId: null,
          validFrom: '2026-11-10',
          custodyId: 3,
        },
      ],
      () => 'Cluj',
    );
    expect(added.map((l) => l.assetId)).toEqual([1, 7]);
    expect(added[1]).toMatchObject({ locationId: 4, costCenterId: 5, responsibleEmployeeId: null, from: 'Cluj', custodyId: 3 });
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

const mvmLine = (patch: Partial<ValueChangeLineDraft> = {}): ValueChangeLineDraft => ({
  assetId: 5,
  inventoryNumber: 'MF 5',
  name: 'Strung',
  amount: '14.200,00',
  remainingLife: '',
  asComponent: false,
  componentName: '',
  invoiceId: null,
  invoiceLineId: null,
  source: '',
  ...patch,
});
const mvm: ValueChangeDraft = {
  transactionTypeId: 2,
  date: '2026-11-20',
  effectiveMonth: '',
  reasonId: null,
  constructionId: null,
  notes: '',
  lines: [mvmLine()],
};

describe('Mijloace fixe › modernizarea (M4.2)', () => {
  it('cere valoare pozitivă la modernizarea manuală și linia facturii la cea din factură', () => {
    expect(valueChangeErrors(mvm, false)).toEqual([]);
    expect(valueChangeErrors({ ...mvm, lines: [mvmLine({ amount: '0' })] }, false)).toEqual(['fa.mvm.amountInvalid']);
    expect(valueChangeErrors(mvm, true)).toEqual(['fa.mvm.sourceRequired']);
    expect(valueChangeErrors({ ...mvm, lines: [mvmLine({ amount: '', invoiceId: 7, invoiceLineId: 70 })] }, true)).toEqual([]);
  });

  it('cere tranzacția, data, cel puțin un bun și o durată întreagă între 1 și 1.200 de luni', () => {
    expect(valueChangeErrors({ ...mvm, transactionTypeId: null, date: '', lines: [] }, false)).toEqual([
      'fa.mvm.transactionRequired',
      'fa.mvm.dateRequired',
      'fa.mvm.linesRequired',
    ]);
    expect(valueChangeErrors({ ...mvm, lines: [mvmLine({ remainingLife: '2,5' })] }, false)).toEqual(['fa.mvm.lifeInvalid']);
    expect(valueChangeErrors({ ...mvm, lines: [mvmLine({ remainingLife: '36' })] }, false)).toEqual([]);
  });

  it('luna de efect implicită e luna următoare datei, peste an', () => {
    expect(nextMonth('2026-11-20')).toBe('2026-12-01');
    expect(nextMonth('2026-12-03')).toBe('2027-01-01');
    expect(nextMonth('')).toBe('');
  });

  it('propune numai liniile de factură cu mijloace fixe', () => {
    const pending = [
      { lineId: 1, kind: 1 },
      { lineId: 2, kind: 2 },
    ] as PendingIntake[];
    expect(improvementSources(pending).map((p) => p.lineId)).toEqual([1]);
  });
});

describe('Mijloace fixe › deprecierea (M4.3)', () => {
  const dep = (recoverable: string, amount: string): ImpairmentLineDraft => ({
    assetId: 391,
    inventoryNumber: 'MF 000391',
    name: 'Iveco',
    recoverable,
    amount,
  });

  it('cere pe fiecare bun fie valoarea recuperabilă, fie suma pozitivă', () => {
    expect(impairmentErrors('2026-11-30', [dep('48.000,00', '')])).toEqual([]);
    expect(impairmentErrors('2026-11-30', [dep('', '14.400,00')])).toEqual([]);
    expect(impairmentErrors('2026-11-30', [dep('0', '')])).toEqual([]);
    expect(impairmentErrors('2026-11-30', [dep('', '')])).toEqual(['fa.dep.valueRequired']);
    expect(impairmentErrors('2026-11-30', [dep('48.000', '100')])).toEqual(['fa.dep.valueRequired']);
    expect(impairmentErrors('2026-11-30', [dep('', '0')])).toEqual(['fa.dep.valueRequired']);
    expect(impairmentErrors('', [])).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
  });

  it('trimite valoarea recuperabilă sau suma, nu amândouă', () => {
    expect(impairmentLineBody(dep('48.000,00', ''))).toEqual({ assetId: 391, amount: null, recoverableValue: '48000', asComponent: false });
    expect(impairmentLineBody(dep('', '14.400,00'))).toEqual({ assetId: 391, amount: '14400', recoverableValue: null, asComponent: false });
  });
});

describe('reevaluarea (m4-04)', () => {
  it('tipărește procesul-verbal al reevaluării (plan 5.1, E12)', () => {
    expect(revaluationReportPath(41)).toBe('/api/fixed-assets/value-changes/41/revaluation-report');
  });
  const rev = (fairValue: string, remainingLife = '') => ({ assetId: 7, inventoryNumber: 'MF 000007', name: 'Clădire', fairValue, remainingLife });

  it('cere valoarea justă pe fiecare bun, iar durata rămasă e opțională', () => {
    expect(revaluationErrors('2026-11-30', [rev('1.080.000,00')])).toEqual([]);
    expect(revaluationErrors('2026-11-30', [rev('')])).toEqual(['fa.rev.fairValueRequired']);
    expect(revaluationErrors('2026-11-30', [rev('1.000,00', '0')])).toEqual(['fa.mvm.lifeInvalid']);
    expect(revaluationErrors('', [])).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
    // Reevaluarea în masă păstrează în ciornă fișele fără valoare (vin din import).
    expect(revaluationErrors('2026-11-30', [rev('')], true)).toEqual([]);
    expect(revaluationLineBody(rev('')).recoverableValue).toBeNull();
  });

  it('costul de înlocuire e opțional, pozitiv și cel puțin valoarea justă (răspunsul 6)', () => {
    expect(revaluationErrors('2026-11-30', [{ ...rev('18.000,00'), replacementCost: '72.000,00' }])).toEqual([]);
    expect(revaluationErrors('2026-11-30', [{ ...rev('18.000,00'), replacementCost: '10.000,00' }])).toEqual(['fa.rev.replacementCostInvalid']);
    expect(revaluationLineBody({ ...rev('18.000,00'), replacementCost: '72.000,00' }).replacementCost).toBe('72000');
    expect(revaluationLineBody(rev('18.000,00')).replacementCost).toBeNull();
  });

  it('trimite valoarea justă ca valoare recuperabilă, fără sumă', () => {
    expect(revaluationLineBody(rev('1.080.000,00', '240'))).toEqual({
      assetId: 7,
      recoverableValue: '1080000',
      remainingLifeMonths: 240,
      replacementCost: null,
      asComponent: false,
    });
  });
});

describe('estimări și reclasificări (M4.6)', () => {
  const line: EstimateLineDraft = {
    assetId: 7,
    inventoryNumber: 'MF7',
    name: 'Mașină',
    bookCode: 'BOOK',
    remainingLife: '',
    profileId: null,
    salvage: '',
    units: '',
    groupId: null,
    classificationId: null,
    cause: null,
  };

  it('cere la estimare cel puțin o estimare nouă și o valoare reziduală pozitivă', () => {
    expect(estimateErrors(ESTIMATE, '2026-12-10', [line])).toEqual(['fa.est.changeRequired']);
    expect(estimateErrors(ESTIMATE, '2026-12-10', [{ ...line, salvage: '-5' }])).toEqual(['fa.est.salvageInvalid']);
    expect(estimateErrors(ESTIMATE, '2026-12-10', [{ ...line, remainingLife: '12' }])).toEqual([]);
    // Plan 5.1 (E11): unitățile totale singure sunt o schimbare; zero sau negative sunt refuzate.
    expect(estimateErrors(ESTIMATE, '2026-12-10', [{ ...line, units: '120000' }])).toEqual([]);
    expect(estimateErrors(ESTIMATE, '2026-12-10', [{ ...line, units: '0' }])).toEqual(['fa.est.unitsInvalid']);
    expect(estimateLineBody(ESTIMATE, { ...line, units: '1500,5' })).toMatchObject({ newUnitsTotal: '1500.5' });
  });

  it('cere la reclasificare grupa nouă și cauza; durata fiscală numai la corectarea încadrării', () => {
    expect(estimateErrors(RECLASS, '2026-12-10', [line])).toEqual(['fa.est.groupRequired', 'fa.est.causeRequired']);
    expect(estimateLineBody(RECLASS, { ...line, groupId: 3, remainingLife: '12', cause: 1 })).toEqual({
      assetId: 7,
      asComponent: false,
      newAssetGroupId: 3,
      newClassificationId: null,
      reclassCause: 1,
      remainingLifeMonths: null,
    });
    expect(estimateLineBody(RECLASS, { ...line, groupId: 3, remainingLife: '100', cause: 2 })).toEqual({
      assetId: 7,
      asComponent: false,
      newAssetGroupId: 3,
      newClassificationId: null,
      reclassCause: 2,
      remainingLifeMonths: 100,
    });
    expect(estimateLineBody(ESTIMATE, { ...line, bookCode: 'TAX', remainingLife: '60', salvage: '2.400,00' })).toEqual({
      assetId: 7,
      asComponent: false,
      bookCode: 'TAX',
      remainingLifeMonths: 60,
      newDepreciationProfileId: null,
      newSalvageValue: '2400',
      newUnitsTotal: null,
    });
  });
});

describe('conservarea (M4.7)', () => {
  it('citește regimurile din masca liniei și din setări', () => {
    expect(suspendedBooks(2)).toEqual(['TAX']);
    expect(suspendedBooks(settingsMask(true, true))).toEqual(['BOOK', 'TAX', 'IFRS']);
    expect(suspendedBooks(null)).toEqual([]);
  });

  it('numără lunile suspendate până la luna curentă', () => {
    expect(monthsSince('2026-11-01', '2027-04-01')).toBe(5);
    expect(monthsSince('2027-04-01', '2026-11-01')).toBe(0);
    expect(monthsSince(null, '2027-04-01')).toBe(0);
  });

  it('cere data, fișele și o dată estimată după document', () => {
    const draft = { transactionTypeId: 1, date: '2026-10-31', effectiveMonth: '', reasonId: null, expectedEnd: '2026-10-01', notes: '', assets: [] };
    expect(conservationErrors(draft)).toEqual(['fa.mvm.linesRequired', 'fa.cns.expectedInvalid']);
  });
});

describe('compunerea și descompunerea (M4.8)', () => {
  const source = (id: number) => ({ id, inventoryNumber: `MF ${id}`, name: 'Raft' });

  it('compunerea cere cel puțin două surse și denumirea fișei noi', () => {
    const d = newRestructureDraft(MERGE, '2026-11-30');
    expect(restructureErrors({ ...d, sources: [source(1)] })).toEqual(['fa.cdm.minSources', 'fa.cdm.nameRequired']);
    const ok = { ...d, sources: [source(1), source(2)], targets: [{ ...emptyTarget(), name: 'Sistem server' }] };
    expect(restructureErrors(ok)).toEqual([]);
    expect(restructureTargetsBody(ok)).toEqual([
      {
        keepsSource: false,
        name: 'Sistem server',
        sharePercent: null,
        grossAmount: null,
        locationId: null,
        responsibleEmployeeId: null,
        costCenterId: null,
        remainingLifeMonths: null,
      },
    ]);
  });

  it('compunerea pe o fișă existentă nu cere denumirea și trimite durata prelungită (răspunsul 10)', () => {
    const d = { ...newRestructureDraft(MERGE, '2026-11-30'), sources: [source(1), source(2)], existing: source(9) };
    expect(restructureErrors(d)).toEqual([]);
    const extended = { ...d, targets: [{ ...emptyTarget(), name: 'ignorat', life: '48' }] };
    expect(restructureTargetsBody(extended).map((x) => [x.name, x.remainingLifeMonths])).toEqual([[null, 48]]);
  });

  it('descompunerea 60/40: sursa păstrează 60 %, procentele fac 100', () => {
    const d = newRestructureDraft(SPLIT, '2026-11-30');
    const keep = { ...emptyTarget(true), share: '60' };
    const moved = { ...emptyTarget(), name: 'Rafturi Timișoara', share: '40', locationId: 7, life: '48' };
    const targets = [keep, moved];
    expect(restructureErrors({ ...d, sources: [source(290)], targets })).toEqual([]);
    expect(restructureErrors({ ...d, sources: [source(290)], targets: [keep, { ...moved, share: '30' }] })).toEqual(['fa.cdm.percentTotal']);
    // 33,3 + 33,3 + 33,4 fac exact 100; 99,999999 nu.
    const thirds = ['33,3', '33,3', '33,4'].map((share, i) => ({ ...(i === 0 ? keep : moved), share }));
    expect(restructureErrors({ ...d, sources: [source(290)], targets: thirds })).toEqual([]);
    expect(restructureErrors({ ...d, sources: [source(290)], targets: [keep, { ...moved, share: '39,999999' }] })).toEqual(['fa.cdm.percentTotal']);
    expect(restructureErrors({ ...d, sources: [source(290)], targets: [keep] })).toEqual(['fa.cdm.minTargets', 'fa.cdm.percentTotal']);
    expect(restructureTargetsBody({ ...d, targets }).map((x) => [x.keepsSource, x.name, x.sharePercent, x.locationId, x.remainingLifeMonths])).toEqual([
      [true, null, '60', null, null],
      [false, 'Rafturi Timișoara', '40', 7, 48],
    ]);
  });

  it('descompunerea pe valori brute trimite valorile, nu procentele', () => {
    const d = { ...newRestructureDraft(SPLIT, '2026-11-30'), mode: 'gross' as const, sources: [source(290)] };
    const keep = { ...emptyTarget(true), share: '50.400,00' };
    const moved = { ...emptyTarget(), name: 'Rafturi Timișoara', share: '33.600,00' };
    const targets = [keep, moved];
    expect(restructureErrors({ ...d, targets })).toEqual([]);
    expect(restructureTargetsBody({ ...d, targets }).map((x) => [x.sharePercent, x.grossAmount])).toEqual([
      [null, '50400'],
      [null, '33600'],
    ]);
    expect(restructureErrors({ ...d, targets: [keep, { ...moved, share: '0' }] })).toEqual(['fa.cdm.shareInvalid']);
  });
});
