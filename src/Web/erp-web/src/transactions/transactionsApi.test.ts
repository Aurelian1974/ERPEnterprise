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
    expect(pickStatus(line, 1920)).toEqual({ state: 'ok', excess: 0, excessPct: 0 });
    const inTolerance = pickStatus(line, 1932);
    expect(inTolerance.state).toBe('tolerance');
    expect(inTolerance.excess).toBe(12);
    expect(inTolerance.excessPct.toFixed(2)).toBe('0.31');
    expect(pickStatus(line, 1997).state).toBe('over');
    expect(pickStatus(line, null).state).toBe('empty');
    expect(pickStatus(line, 0).state).toBe('empty');
  });

  it('fara limita de consum nu exista „peste maxim”', () => {
    expect(pickStatus({ ...line, maxTakeable: null }, 99999).state).toBe('tolerance');
  });
});
