import { describe, expect, it } from 'vitest';
import { copyOf, pickStatus, setRole, splitFlags, toSaveBody, toggleStatus, withBehavior, type GenerationLine, type TransactionAdmin } from './transactionsApi';

const nirCf: TransactionAdmin = {
  id: 7,
  companyId: null,
  companyName: null,
  module: 'purch',
  documentType: 'Purchasing.GoodsReceipt',
  behavior: 'GoodsReceipt.FromPurchaseOrder',
  behaviorKnown: true,
  code: 'NIR-CF',
  name: 'NIR din comanda furnizorului',
  mode: 2,
  consumptionGroup: 'RECEIVE',
  overTolerancePct: '0',
  limitsConsumption: true,
  allowManualLines: false,
  allowCostCenter: true,
  postingFlags: ['Import'],
  defaultsJson: '{"warehouse":"DEP-CJ"}',
  description: null,
  isSystem: true,
  isActive: true,
  sortOrder: 10,
  copiedFromId: null,
  copiedFromCode: null,
  usedDocuments: 14,
  sources: [{ sourceDocumentType: 'Purchasing.Order', isPrimary: true, level: 1, measure: 1, allowedStatuses: [3, 4], filterCode: null, isRequired: true }],
  roles: [
    { roleId: 2, isDefault: true },
    { roleId: 3, isDefault: false },
  ],
  createdAt: '2026-11-20T08:00:00',
  modifiedAt: null,
  rowVersion: 'AAAA',
};

describe('tranzactiile (a1-01)', () => {
  it('copierea pastreaza comportamentul si sursele, dar nu codul, versiunea si implicitele rolurilor', () => {
    const copy = copyOf(nirCf);
    expect(copy).toMatchObject({ id: null, copiedFromId: 7, code: '', behavior: nirCf.behavior, rowVersion: null, isActive: true });
    expect(copy.sources).toEqual([{ sourceDocumentType: 'Purchasing.Order', allowedStatuses: [3, 4], filterCode: '' }]);
    expect(copy.roles).toEqual([
      { roleId: 2, isDefault: false },
      { roleId: 3, isDefault: false },
    ]);
  });

  it('trimite semnalele separate, valorile implicite goale ca null si sursele fara filtru ca null', () => {
    const body = toSaveBody({ ...copyOf(nirCf), code: ' NIR-CF-PAL ', name: ' Paleți ', postingFlags: 'X_PALET; Import  X_PALET', defaultsJson: '  ' });
    expect(body).toMatchObject({ id: null, copiedFromId: 7, code: 'NIR-CF-PAL', name: 'Paleți', defaultsJson: null, description: null });
    expect(body.postingFlags).toEqual(['X_PALET', 'Import', 'X_PALET']);
    expect(body.sources[0]).toEqual({ sourceDocumentType: 'Purchasing.Order', allowedStatuses: [3, 4], filterCode: null });
    expect(splitFlags('')).toEqual([]);
  });

  it('schimbarea comportamentului reia sursele din comportament (lista goala)', () => {
    expect(withBehavior(copyOf(nirCf), 'GoodsReceipt.FromAdvice')).toMatchObject({ behavior: 'GoodsReceipt.FromAdvice', sources: [] });
  });

  it('un rol bifat ca implicit poate folosi tranzactia; debifat dispare, odata cu implicita lui', () => {
    // Copia pornește de la aceeași ordine: un rol scos și pus la loc nu rămâne modificare nesalvată.
    const { roles: copied } = copyOf({
      ...nirCf,
      roles: [
        { roleId: 9, isDefault: true },
        { roleId: 2, isDefault: false },
      ],
    });
    expect(setRole(setRole(copied, 9, { allowed: false }), 9, { allowed: true })).toEqual(copied);
    let roles = setRole([], 5, { isDefault: true });
    expect(roles).toEqual([{ roleId: 5, isDefault: true }]);
    roles = setRole(roles, 5, { allowed: true, isDefault: false });
    expect(roles).toEqual([{ roleId: 5, isDefault: false }]);
    roles = setRole(roles, 5, { allowed: true });
    expect(roles).toEqual([{ roleId: 5, isDefault: false }]);
    expect(setRole(roles, 5, { allowed: false })).toEqual([]);
  });

  it('starile permise raman ordonate si fara dubluri', () => {
    expect(toggleStatus([4], 3, true)).toEqual([3, 4]);
    expect(toggleStatus([3, 4], 3, true)).toEqual([3, 4]);
    expect(toggleStatus([3, 4], 4, false)).toEqual([3]);
  });
});

describe('asistentul de generare (a1-02)', () => {
  // CF 2280, linia APA05: 3.840 comandat, 1.920 primit, toleranta 2 %
  const line: GenerationLine = {
    documentId: 1,
    lineId: 11,
    label: 'APA05',
    unit: 'buc',
    total: '3840',
    consumed: '1920',
    inDraft: '0',
    closed: '0',
    available: '1920',
    maxTakeable: '1996.8',
    overTolerancePct: '2',
  };

  it('coloreaza randul: in rest, in toleranta sau peste maxim', () => {
    expect(pickStatus(line, 1920)).toEqual({ state: 'ok', excess: '0' });
    const inTolerance = pickStatus(line, 1932);
    expect(inTolerance).toEqual({ state: 'tolerance', excess: '12' });
    expect(pickStatus(line, 1920.1).excess).toBe('0.1');
    expect(pickStatus(line, 1996.8).state).toBe('tolerance');
    expect(pickStatus(line, 1996.800001).state).toBe('over');
    expect(pickStatus(line, 1997).state).toBe('over');
    expect(pickStatus(line, null).state).toBe('empty');
    expect(pickStatus(line, 0).state).toBe('empty');
  });

  it('un maxim cu multe zecimale (toleranta 2,125 % dintr-o cantitate cu sase zecimale) nu opreste ecranul', () => {
    const fine = { ...line, total: '0.333333', available: '0.333333', maxTakeable: '0.34041632625', overTolerancePct: '2.125' };
    expect(pickStatus(fine, 0.340416)).toEqual({ state: 'tolerance', excess: '0.007083' });
    expect(pickStatus(fine, 0.340417).state).toBe('over');
  });

  it('fara limita de consum nu exista „peste maxim”', () => {
    expect(pickStatus({ ...line, maxTakeable: null }, 99999).state).toBe('tolerance');
  });
});
