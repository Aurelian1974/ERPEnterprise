import { describe, expect, it } from 'vitest';
import {
  CommissionRole,
  commissionComplete,
  countProgress,
  CountStatus,
  finalizeChecks,
  imputationTotals,
  keyLabel,
  lineState,
  settlementParts,
  type CountDetail,
  type CountDifference,
  type CountListLine,
  type Imputation,
  type Settlement,
} from './countsApi';

const line = (over: Partial<CountListLine>): CountListLine => ({
  itemVariantId: 1,
  variantCode: 'APA05',
  variantName: 'Apă minerală 0,5 L',
  baseUomCode: 'buc',
  lotId: 7,
  lotCode: 'L2611-07',
  ckuCode: 'APA05·L2611-07·270114',
  expiryDate: '2027-01-14',
  newLotCode: null,
  newExpiryDate: null,
  serialId: null,
  serialNo: null,
  binCode: null,
  inSnapshot: true,
  bookQty: null,
  round1: '936',
  round2: null,
  round3: null,
  isCounted: true,
  recountRound: null,
  finalQty: null,
  isForeignSerial: false,
  foreignWarehouseCode: null,
  unitCost: '1.21',
  ...over,
});

const difference = (over: Partial<CountDifference>): CountDifference => ({
  id: 1,
  itemVariantId: 1,
  variantCode: 'APA05',
  variantName: 'Apă',
  lotId: 7,
  lotCode: 'L2611-07',
  expiryDate: null,
  newLotCode: null,
  newExpiryDate: null,
  serialId: null,
  serialNo: null,
  binCode: null,
  bookQty: '960',
  countedQty: '936',
  diffQty: '-24',
  unitCost: '1.21',
  diffValue: '-29.04',
  isForeignSerial: false,
  shrinkageQty: '6',
  compensatedQty: '18',
  lotCorrectionQty: '0',
  chargeableQty: '0',
  nonChargeableQty: '0',
  nonChargeableReason: null,
  replacementPrice: '1.21',
  unsettledQty: '0',
  isDepreciationProposal: false,
  depreciationPct: null,
  depreciationReason: null,
  rowVersion: 'AAAAAAAAB9E=',
  ...over,
});

describe('commissionComplete', () => {
  it('needs a president and a member; keepers only attend (S6 3.1, 54659)', () => {
    expect(commissionComplete([{ role: CommissionRole.President }, { role: CommissionRole.Attends }])).toBe(false);
    expect(commissionComplete([{ role: CommissionRole.President }, { role: CommissionRole.Member }])).toBe(true);
  });
});

describe('lineState', () => {
  it('shows the requested recount before the count, a found lot, a confirmed zero and a serial of another warehouse (s6-02)', () => {
    expect(lineState(line({ recountRound: 2 }))).toBe('inv.count.line.recount');
    expect(lineState(line({ inSnapshot: false }))).toBe('inv.count.line.found');
    expect(lineState(line({ round1: '0' }))).toBe('inv.count.line.zero');
    expect(lineState(line({ round1: null, isCounted: false }))).toBe('inv.count.line.toFind');
    expect(lineState(line({ isForeignSerial: true }))).toBe('inv.count.line.foreignSerial');
    expect(lineState(line({}))).toBe('inv.count.line.counted');
  });

  it('labels the key with the serial, the CKU or the new lot', () => {
    expect(keyLabel(line({ serialNo: 'DZ20-260688' }))).toBe('DZ20-260688');
    expect(keyLabel(line({}))).toBe('APA05·L2611-07·270114');
    expect(keyLabel(line({ ckuCode: null, lotCode: null, newLotCode: 'NEIDENTIFICAT' }))).toBe('APA05·NEIDENTIFICAT');
  });
});

describe('settlement helpers', () => {
  it('lists only the modes with a quantity (s6-03)', () => {
    expect(settlementParts(difference({})).map((p) => [p.key, p.qty])).toEqual([
      ['inv.count.mode.compensation', '18'],
      ['inv.count.mode.shrinkage', '6'],
    ]);
  });

  it('sums the imputed value and VAT per person, rounded to bani (s6-04)', () => {
    const rows = [
      { id: 1, personName: 'Andreea Pop', amount: '8.36', vatAmount: '0.92' },
      { id: 2, personName: 'Andreea Pop', amount: '0.45', vatAmount: '0.09' },
    ] as Imputation[];
    expect(imputationTotals(rows)).toEqual([{ person: 'Andreea Pop', amount: '8.81', vat: '1.01', total: '9.82' }]);
  });

  it('blocks the finalization until the approval and the signed minutes are there (s6-05)', () => {
    const count = { status: CountStatus.Settled } as CountDetail;
    const settlement = {
      summary: { unsettledLines: 0, needsApproval: true, approvedAt: null },
      shrinkage: [{ shrinkageQty: '9.6', admittedQty: '9.6' }],
    } as unknown as Settlement;
    expect(
      finalizeChecks(count, settlement, false)
        .filter((c) => !c.ok)
        .map((c) => c.key),
    ).toEqual(['inv.count.check.approval', 'inv.count.check.minutes']);
    expect(countProgress(1046, 1214)).toBe(86);
  });
});
