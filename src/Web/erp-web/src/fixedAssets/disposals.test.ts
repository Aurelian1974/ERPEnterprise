import { describe, expect, it } from 'vitest';
import {
  bookOf,
  chargeDecisionPath,
  contractMismatches,
  hasImputedCharge,
  disposalErrors,
  emptyCharge,
  hasCondition,
  investmentAccountValid,
  isManualKind,
  needsApproval,
  type DisposalDraft,
} from './disposalsApi';

// Ieșirile (02.15 M5.1, M5.2, M5.5): erorile de formă ale ciornei casării (cu materialele recuperate), ale donației și aportului, valorile pe regim
// și aprobarea cerută.

const draft = (patch: Partial<DisposalDraft> = {}): DisposalDraft => ({
  kind: 'SCRAP',
  transactionTypeId: 1,
  date: '2026-12-15',
  reasonId: null,
  notes: '',
  partner: null,
  contractRef: '',
  isSponsorship: false,
  investmentAccountCode: '',
  toInUseCause: null,
  assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Stivuitor Balkancar', incomeAmount: '', charge: emptyCharge, inUseItem: null }],
  members: [{ employeeId: 7, isChairman: true, role: 'Președinte' }],
  warehouseId: null,
  recoveries: [],
  ...patch,
});

describe('ciorna ieșirii', () => {
  it('cere data, cel puțin o fișă și o comisie fără repetări, cu un singur președinte', () => {
    expect(disposalErrors(draft())).toEqual([]);
    expect(disposalErrors(draft({ date: '', assets: [] }))).toEqual(['fa.mvm.dateRequired', 'fa.mvm.linesRequired']);
    expect(disposalErrors(draft({ members: [{ employeeId: null, isChairman: false, role: '' }] }))).toEqual(['fa.pif.memberRequired']);
    expect(
      disposalErrors(
        draft({
          members: [
            { employeeId: 7, isChairman: true, role: '' },
            { employeeId: 7, isChairman: true, role: '' },
          ],
        }),
      ),
    ).toEqual(['fa.pif.oneChairman', 'fa.pif.duplicateMember']);
  });

  it('cere gestiunea, cantitatea pozitivă și prețul cel puțin zero pentru materialele recuperate', () => {
    const metal = { itemVariantId: 5, label: 'FIER-VECHI · Fier vechi', uomCode: 'kg', qty: '1700', unitPrice: '0,50' };
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [metal] }))).toEqual([]);
    expect(disposalErrors(draft({ recoveries: [metal] }))).toEqual(['fa.imf.recoveryWarehouseRequired']);
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [{ ...metal, qty: '0', unitPrice: '-1' }] }))).toEqual([
      'fa.imf.recoveryQtyInvalid',
      'fa.imf.recoveryPriceInvalid',
    ]);
    expect(disposalErrors(draft({ warehouseId: 3, recoveries: [{ ...metal, unitPrice: '0' }] }))).toEqual([]);
  });

  it('cere beneficiarul și contractul la donație, iar la aport și contul titlurilor și valoarea de aport', () => {
    const partner = { id: 9, name: 'Asociația Exemplu' };
    expect(disposalErrors(draft({ kind: 'DONATION', members: [] }))).toEqual(['fa.imf.partnerRequired', 'fa.imf.contractRequired']);
    expect(disposalErrors(draft({ kind: 'DONATION', members: [], partner, contractRef: 'C-14', isSponsorship: true }))).toEqual([]);
    expect(disposalErrors(draft({ kind: 'CONTRIBUTION', members: [], partner, contractRef: 'AGA 3', investmentAccountCode: '267' }))).toEqual([
      'fa.imf.investmentAccountInvalid',
      'fa.imf.contributionValueInvalid',
    ]);
    const contribution = draft({
      kind: 'CONTRIBUTION',
      members: [],
      partner,
      contractRef: 'AGA 3',
      investmentAccountCode: '263.1',
      assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Presă', incomeAmount: '16.000,00', charge: emptyCharge, inUseItem: null }],
    });
    expect(disposalErrors(contribution)).toEqual([]);
    expect([investmentAccountValid('265'), investmentAccountValid('261.01'), investmentAccountValid('2651'), investmentAccountValid('264')]).toEqual([
      true,
      true,
      false,
      false,
    ]);
    expect([isManualKind('DONATION'), isManualKind('CONTRIBUTION'), isManualKind('SALE')]).toEqual([true, true, false]);
  });

  it('cere tratamentul fiecărei fișe lipsă și, la imputare, o singură persoană și suma pozitivă', () => {
    const asset = { id: 402, inventoryNumber: 'MF 000402', name: 'Videoproiector', incomeAmount: '', inUseItem: null };
    const shortage = (charge: Partial<typeof emptyCharge>) =>
      draft({ kind: 'SHORTAGE', members: [], assets: [{ ...asset, charge: { ...emptyCharge, ...charge } }] });
    expect(disposalErrors(shortage({}))).toEqual(['fa.imf.treatmentRequired']);
    expect(disposalErrors(shortage({ treatment: 2 }))).toEqual([]);
    expect(disposalErrors(shortage({ treatment: 1 }))).toEqual(['fa.imf.chargePersonRequired', 'fa.imf.chargeAmountInvalid']);
    expect(disposalErrors(shortage({ treatment: 1, employeeId: 7, partner: { id: 9, name: 'Terț' }, amount: '2.100,00' }))).toEqual([
      'fa.imf.chargePersonRequired',
    ]);
    expect(disposalErrors(shortage({ treatment: 1, employeeId: 7, amount: '2.100,00' }))).toEqual([]);
    expect(isManualKind('SHORTAGE')).toBe(true);
  });

  it('trecerea în OB cere articolul obiect de inventar pe fiecare fișă (M6.4) și motivul (răspunsul 2)', () => {
    const toOb = (item: { id: number; label: string } | null, cause: number | null = 3): DisposalDraft => ({
      kind: 'TO_OB',
      transactionTypeId: 1,
      date: '2026-12-15',
      reasonId: null,
      notes: '',
      partner: null,
      contractRef: '',
      isSponsorship: false,
      investmentAccountCode: '',
      toInUseCause: cause,
      members: [],
      warehouseId: null,
      recoveries: [],
      assets: [{ id: 5, inventoryNumber: 'MF 000005', name: 'Imprimantă', incomeAmount: '', charge: emptyCharge, inUseItem: item }],
    });
    expect(disposalErrors(toOb(null))).toEqual(['fa.imf.inUseItemRequired']);
    expect(disposalErrors(toOb({ id: 9, label: 'OB-IMP · Imprimantă' }))).toEqual([]);
    expect(disposalErrors(toOb({ id: 9, label: 'OB-IMP · Imprimantă' }, null))).toEqual(['fa.imf.toInUseCauseRequired']);
    expect(isManualKind('TO_OB')).toBe(true);
    expect([hasCondition('SCRAP'), hasCondition('TO_OB'), hasCondition('DONATION')]).toEqual([true, true, false]);
  });

  it('găsește valorile liniei pe regim și cere aprobarea numai la casare și trecerea în OB', () => {
    const books = [
      {
        lineId: 1,
        bookCode: 'BOOK',
        grossValue: '64300.00',
        accumulatedDepreciation: '64300.00',
        exitDepreciation: '0.00',
        exitMonths: 0,
        impairment: '0.00',
        revaluationReserve: '0.00',
        netValue: '0.00',
      },
    ];
    expect(bookOf(books, 1, 'BOOK')?.grossValue).toBe('64300.00');
    expect(bookOf(books, 1, 'TAX')).toBeUndefined();
    expect([needsApproval('SCRAP'), needsApproval('TO_OB'), needsApproval('SALE')]).toEqual([true, true, false]);
  });

  it('tipărește decizia de imputare numai cu o fișă imputată cu sumă (plan 5.1, E15)', () => {
    const charge = {
      assetId: 7,
      treatment: 1,
      employeeId: 3,
      employeeName: 'Mihnea Pavel',
      partnerId: null,
      partnerName: null,
      amount: '2100.00',
      isCalamity: false,
      dueDate: null,
      decisionRef: null,
    };
    expect(hasImputedCharge({ charges: [charge] })).toBe(true);
    expect(hasImputedCharge({ charges: [{ ...charge, treatment: 2, amount: null }] })).toBe(false);
    expect(hasImputedCharge({ charges: [] })).toBe(false);
    expect(chargeDecisionPath(34)).toBe('/api/fixed-assets/disposals/34/charge-decision');
  });

  it('la donație semnalează valoarea din contract diferită de valoarea netă și refuză o valoare negativă (răspunsul 4)', () => {
    const books = [
      {
        lineId: 1,
        bookCode: 'BOOK',
        grossValue: '30000.00',
        accumulatedDepreciation: '18000.00',
        exitDepreciation: '0.00',
        exitMonths: 0,
        impairment: '0.00',
        revaluationReserve: '0.00',
        netValue: '12000.00',
      },
      {
        lineId: 2,
        bookCode: 'BOOK',
        grossValue: '5000.00',
        accumulatedDepreciation: '1000.00',
        exitDepreciation: '0.00',
        exitMonths: 0,
        impairment: '0.00',
        revaluationReserve: '0.00',
        netValue: '4000.00',
      },
    ];
    expect(
      contractMismatches(
        [
          { id: 1, inventoryNumber: 'MF 1', contractValue: '15000.00' },
          { id: 2, inventoryNumber: 'MF 2', contractValue: '4000.00' },
          { id: 3, inventoryNumber: 'MF 3', contractValue: null },
        ],
        books,
      ),
    ).toEqual(['MF 1']);
    const donation = (contractValue: string) =>
      draft({
        kind: 'DONATION',
        members: [],
        partner: { id: 9, name: 'Asociația Exemplu' },
        contractRef: 'C-14',
        assets: [{ id: 118, inventoryNumber: 'MF 000118', name: 'Presă', incomeAmount: '', charge: emptyCharge, inUseItem: null, contractValue }],
      });
    expect(disposalErrors(donation('15.000,00'))).toEqual([]);
    expect(disposalErrors(donation('-1'))).toEqual(['fa.imf.contractValueInvalid']);
  });
});
