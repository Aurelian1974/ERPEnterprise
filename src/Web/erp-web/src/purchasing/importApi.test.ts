import { describe, expect, it } from 'vitest';
import { batchSummary, cnText, dutyGap, type CustomsLine, type NomenclatureLine } from './importApi';

const line = (over: Partial<NomenclatureLine>): NomenclatureLine =>
  ({
    id: 1,
    nomenclature: 'CN',
    changeKind: 1,
    key: '38011010',
    code: '38011010',
    kind: 5,
    oldNameRo: null,
    newNameRo: 'Grafit',
    oldSupplementaryUom: null,
    newSupplementaryUom: null,
    oldParentKey: null,
    parentKey: '380110',
    replacements: null,
    replacementCode: null,
    reviewItems: false,
    decision: 0,
    decisionReason: null,
    usageCount: 0,
    ...over,
  }) as NomenclatureLine;

describe('importul (A6)', () => {
  it('scrie codul NC8 ca în nomenclatorul oficial', () => {
    expect(cnText('39191080')).toBe('3919 10 80');
    expect(cnText('3919108000')).toBe('3919108000');
    expect(cnText(null)).toBe('');
  });

  it('rezumă propunerile importului INS pe nomenclator și fel de schimbare', () => {
    const groups = batchSummary([
      line({}),
      line({ id: 2, changeKind: 2, decision: 1 }),
      line({ id: 3, kind: 9, code: null }),
      line({ id: 4, nomenclature: 'DT', kind: null }),
    ]);
    expect(groups).toEqual([
      { nomenclature: 'CN', changeKind: 1, total: 2, nc8: 1, decided: 0 },
      { nomenclature: 'CN', changeKind: 2, total: 1, nc8: 1, decided: 1 },
      { nomenclature: 'DT', changeKind: 1, total: 1, nc8: 0, decided: 0 },
    ]);
  });

  it('arată diferența de taxă doar peste 1 leu față de propunere', () => {
    const dvi = { dutyRon: '2890.74', additionalDutyRon: '0', proposedDutyRon: '2890.74', proposedAdditionalRon: null } as unknown as CustomsLine;
    expect(dutyGap(dvi)).toBeNull();
    expect(dutyGap({ ...dvi, dutyRon: '2900' } as CustomsLine)).toBeCloseTo(9.26, 2);
    expect(dutyGap({ ...dvi, proposedDutyRon: null } as CustomsLine)).toBeNull();
  });
});
