import { describe, expect, it } from 'vitest';
import { bookDraftsOf, bookErrors, bookInputs, lifeReasonsOf, profilesFor } from './BookParts';
import { commissioningErrors } from './CommissioningsPage';
import { emptyLine, lineErrors, lineFields, type DocumentOptions } from './DocumentParts';
import { applyGroupLives, detailsOf, wholePieces, type Intake, type PendingLine } from './documentsApi';
import { manualBooks, manualErrors, removeManualLine } from './IntakesPage';
import { OPENING_COLUMNS, openingDateOf, typedRows } from './OpeningAssetsPage';
import { picksByTransaction, transactionFor } from './PendingIntakesPage';
import type { ClassificationNode } from './fixedAssetsApi';

const classes: ClassificationNode[] = [
  {
    id: 7,
    code: '2.2.9',
    parentId: null,
    level: 3,
    name: 'Calculatoare',
    minLifeYears: '2',
    maxLifeYears: '4',
    proposedTaxLifeMonths: 48,
    proposedLifeMonths: 36,
    fiscalCategory: 2,
    isSelectable: true,
    validTo: null,
  },
  {
    id: 6,
    code: '2.2',
    parentId: null,
    level: 2,
    name: 'Grupa',
    minLifeYears: null,
    maxLifeYears: null,
    proposedTaxLifeMonths: null,
    proposedLifeMonths: null,
    fiscalCategory: 0,
    isSelectable: false,
    validTo: null,
  },
];

const options: DocumentOptions = {
  lookups: {
    transactions: [
      { id: 10, code: 'MFI-FF', name: 'Din factură', documentType: 'FixedAssets.AssetIntake', behavior: 'Intake.FromSupplierInvoice' },
      { id: 11, code: 'MFI-NIR', name: 'Din NIR', documentType: 'FixedAssets.AssetIntake', behavior: 'Intake.FromReceipt' },
    ],
    locations: [],
    employees: [],
    dimensions: [],
  },
  groups: [],
  classifications: classes,
  profiles: [],
  reasons: [],
};

const pending = (over: Partial<PendingLine>): PendingLine => ({
  invoiceId: 1,
  invoiceNumber: 'FF 1',
  invoiceDate: '2026-11-10',
  partnerId: 3,
  partnerName: 'Ditech',
  lineId: 100,
  lineNumber: 1,
  kind: 1,
  itemId: 5,
  itemVariantId: 5,
  variantCode: 'LAP',
  variantName: 'Laptop',
  qty: '5',
  remainingQty: '5',
  netAmountRon: '29450.00',
  nonDeductibleVatRon: '0.00',
  valueRon: '29450.00',
  unitValueRon: '5890.00',
  costCenterId: 4,
  projectId: null,
  ageDays: 3,
  sourceDocumentType: 'Purchasing.SupplierInvoice',
  proposedAssetGroupId: 2,
  proposedClassificationId: 7,
  ...over,
});

describe('Mijloace fixe › documentele (M2.7b)', () => {
  it('verifică linia fișei și trimite clasa după cod', () => {
    const line = { ...emptyLine(2), name: 'Laptop', classificationCode: '2.2.9', manufactureYear: '2026' };
    expect(lineErrors(line, classes)).toEqual({});
    expect(lineFields(line, classes)).toMatchObject({ name: 'Laptop', assetGroupId: 2, classificationId: 7, manufactureYear: 2026, serialNumber: null });
    expect(lineErrors({ ...emptyLine(), classificationCode: '2.2' }, classes)).toEqual({
      name: 'fa.doc.nameRequired',
      assetGroupId: 'fa.doc.groupRequired',
      classificationCode: 'fa.doc.classUnknown',
    });
  });

  it('cere la intrarea manuală valoarea pozitivă și bucățile întregi', () => {
    const line = { ...emptyLine(2), name: 'Strung' };
    expect(manualErrors([{ line, value: '12.500,00', pieces: '2' }], options)).toEqual({});
    expect(manualErrors([{ line, value: '0', pieces: '1,5' }], options)).toEqual({
      'lines.0.value': 'fa.intake.valueInvalid',
      'lines.0.pieces': 'fa.intake.piecesInvalid',
    });
    expect(manualErrors([], options)).toEqual({ lines: 'fa.intake.noLines' });
  });

  it('generează din coadă câte o cerere pe tranzacție și sursă, numai din restul întreg', () => {
    const invoice = pending({});
    const receipt = pending({ invoiceId: 2, lineId: 200, sourceDocumentType: 'Purchasing.GoodsReceipt' });
    expect([transactionFor(invoice, options), transactionFor(receipt, options)]).toEqual([10, 11]);
    const chosen = new Map([
      ['Purchasing.SupplierInvoice:100', { pieces: '5', assetGroupId: 2 }],
      ['Purchasing.GoodsReceipt:200', { pieces: '1', assetGroupId: 2 }],
    ]);
    const groups = picksByTransaction([invoice, receipt], chosen, options);
    expect(groups.map((g) => [g.transactionTypeId, g.sourceDocumentType, g.lines.map((l) => [l.invoiceLineId, l.pieces, l.classificationId])])).toEqual([
      [10, 'Purchasing.SupplierInvoice', [[100, 5, 7]]],
      [11, 'Purchasing.GoodsReceipt', [[200, 1, 7]]],
    ]);
    expect([wholePieces('5'), wholePieces('2.5'), wholePieces('0')]).toEqual([5, 0, 0]);
  });

  it('verifică comisia PIF-ului și observațiile', () => {
    const draft = {
      date: '2026-11-28',
      notes: '',
      members: [{ employeeId: 1, isChairman: true, role: '' }],
      findings: [{ assetId: 9, finding: 1, observations: '', custodyId: null }],
    };
    expect(commissioningErrors(draft)).toEqual([]);
    expect(
      commissioningErrors({
        ...draft,
        members: [...draft.members, { employeeId: 1, isChairman: true, role: '' }, { employeeId: null, isChairman: false, role: '' }],
        findings: [{ assetId: 9, finding: 2, observations: ' ', custodyId: null }],
      }),
    ).toEqual(['fa.pif.memberRequired', 'fa.pif.oneChairman', 'fa.pif.duplicateMember', 'fa.pif.observationsRequired']);
  });

  it('păstrează regimurile liniilor ciornei generate ca detalii', () => {
    const intake = {
      lines: [
        {
          lineNumber: 1,
          name: 'Laptop',
          assetGroupId: 2,
          classificationId: 7,
          locationId: 3,
          responsibleEmployeeId: null,
          costCenterId: 4,
          departmentId: null,
          serialNumber: 'SN',
          manufactureYear: null,
          warrantyUntil: null,
          notes: null,
          books: [
            {
              bookCode: 'BOOK',
              depreciationProfileId: 1,
              usefulLifeMonths: 36,
              lifeReasonId: null,
              priorDepreciationMonths: 0,
              priorAccumulatedDepreciation: 0,
              salvageValue: 0,
              unitsTotal: null,
              depreciationStart: null,
            },
          ],
        },
      ],
    } as unknown as Intake;
    expect(detailsOf(intake)).toEqual([
      expect.objectContaining({ lineNumber: 1, locationId: 3, books: [expect.objectContaining({ bookCode: 'BOOK', usefulLifeMonths: 36 })] }),
    ]);
  });
});

describe('Mijloace fixe › preluarea inițială (m2-07)', () => {
  it('data de deschidere este ultima zi a lunii dinaintea primei luni din ERP', () => {
    expect(openingDateOf('2027-01')).toBe('2026-12-31');
    expect(openingDateOf('2024-03')).toBe('2024-02-29');
    expect(openingDateOf('')).toBe('');
  });

  it('rândurile manuale păstrează ordinea coloanelor, golurile rămân goale, rândurile goale se omit', () => {
    const row = OPENING_COLUMNS.map(() => '');
    row[0] = ' MF 1 ';
    row[1] = 'Strung';
    const typed = typedRows([row, OPENING_COLUMNS.map(() => ' ')]);
    expect(typed).toHaveLength(1);
    expect(typed[0]).toHaveLength(26);
    expect(typed[0]?.slice(0, 3)).toEqual(['MF 1', 'Strung', '']);
  });
});

describe('Mijloace fixe › regimurile și componentele intrării (M2.7d)', () => {
  const books = bookDraftsOf([
    {
      bookCode: 'BOOK',
      depreciationProfileId: 1,
      usefulLifeMonths: 120,
      lifeReasonId: null,
      priorDepreciationMonths: 0,
      priorAccumulatedDepreciation: '0.00',
      salvageValue: '0.00',
      unitsTotal: null,
      depreciationStart: null,
      openingImpairment: '0.00',
      openingRevaluationReserve: '0.00',
    },
    {
      bookCode: 'TAX',
      depreciationProfileId: 2,
      usefulLifeMonths: 120,
      lifeReasonId: null,
      priorDepreciationMonths: 3,
      priorAccumulatedDepreciation: '250.00',
      salvageValue: '0.00',
      unitsTotal: null,
      depreciationStart: null,
      openingImpairment: '0.00',
      openingRevaluationReserve: '0.00',
    },
  ]);

  it('trimite profilul, durata și motivul editate și păstrează amortizarea anterioară', () => {
    const edited = books.map((b) => (b.bookCode === 'TAX' ? { ...b, life: '108', reasonId: 9 } : b));
    expect(bookInputs(edited)[1]).toMatchObject({
      bookCode: 'TAX',
      depreciationProfileId: 2,
      usefulLifeMonths: 108,
      lifeReasonId: 9,
      priorDepreciationMonths: 3,
      priorAccumulatedDepreciation: '250.00',
    });
    expect(bookErrors(edited)).toEqual({});
    expect(bookErrors(edited.map((b, i) => ({ ...b, life: i === 0 ? '0' : '12,5' })))).toEqual({ BOOK: 'fa.intake.lifeInvalid', TAX: 'fa.intake.lifeInvalid' });
  });

  it('alege profilurile permise pe regim și motivele de durată active', () => {
    const profile = (id: number, allowedBooks: number, isActive = true) => ({
      id,
      code: `P${id}`,
      name: 'Profil',
      method: 1,
      degressiveCoefficients: null,
      acceleratedFirstYearPct: null,
      switchToLinear: false,
      startConvention: 1,
      stopConvention: 1,
      roundingMode: 1,
      unitsBasis: null,
      allowedBooks,
      defaultLifeMonths: null,
      isSystem: true,
      isActive,
      rowVersion: null,
    });
    expect(profilesFor('TAX', [profile(1, 1), profile(2, 3), profile(3, 2, false)], 1).map((p) => p.id)).toEqual([1, 2]);
    const reason = (id: number, reasonKind: number, isActive = true) => ({
      id,
      kind: 'REASON',
      code: `R${id}`,
      name: 'Motiv',
      reasonKind,
      intakeBehavior: null,
      flag: false,
      isSystem: false,
      isActive,
      rowVersion: null,
    });
    expect(lifeReasonsOf([reason(1, 5), reason(2, 4), reason(3, 5, false)]).map((r) => r.id)).toEqual([1]);
  });

  it('componenta se leagă de o linie anterioară principală; eliminarea liniei renumerotează componentele', () => {
    const line = { ...emptyLine(2), name: 'Strung' };
    const lines = [
      { line, value: '100', pieces: '1' },
      { line, value: '100', pieces: '1', parent: '1' },
      { line, value: '100', pieces: '1', parent: '2' },
      { line, value: '100', pieces: '1', parent: '4' },
    ];
    const errors = manualErrors(lines, options);
    expect(errors['lines.1.parent']).toBeUndefined();
    expect(errors['lines.2.parent']).toBe('fa.intake.parentInvalid');
    expect(errors['lines.3.parent']).toBe('fa.intake.parentInvalid');
    expect(
      manualErrors(
        [
          { line, value: '100', pieces: '2' },
          { line, value: '100', pieces: '1', parent: '1' },
        ],
        options,
      )['lines.1.parent'],
    ).toBe('fa.intake.parentInvalid');
    const shifted = removeManualLine(
      [
        { line, value: '1', pieces: '1' },
        { line, value: '1', pieces: '1' },
        { line, value: '1', pieces: '1', parent: '1' },
        { line, value: '1', pieces: '1', parent: '2' },
      ],
      0,
    );
    expect(shifted.map((l) => l.parent ?? '')).toEqual(['', '', '1']);
  });

  it('regimurile editate pleacă doar dacă grupa e cea din care vin', () => {
    const line = { ...emptyLine(2), name: 'Strung' };
    expect(manualBooks({ line, value: '1', pieces: '1', books, booksGroupId: 2 })).toHaveLength(2);
    expect(manualBooks({ line, value: '1', pieces: '1', books, booksGroupId: 3 })).toBeNull();
    expect(manualBooks({ line, value: '1', pieces: '1' })).toBeNull();
  });
});

describe('Mijloace fixe › durata pe ciorna MFI-GRP (plan 5.1)', () => {
  const books = bookDraftsOf([
    {
      bookCode: 'BOOK',
      depreciationProfileId: 1,
      usefulLifeMonths: 35,
      lifeReasonId: null,
      priorDepreciationMonths: 0,
      priorAccumulatedDepreciation: '0.00',
      salvageValue: '0.00',
      unitsTotal: null,
      depreciationStart: null,
      openingImpairment: '0.00',
      openingRevaluationReserve: '0.00',
    },
    {
      bookCode: 'TAX',
      depreciationProfileId: 3,
      usefulLifeMonths: 36,
      lifeReasonId: null,
      priorDepreciationMonths: 0,
      priorAccumulatedDepreciation: '0.00',
      salvageValue: '0.00',
      unitsTotal: null,
      depreciationStart: null,
      openingImpairment: '0.00',
      openingRevaluationReserve: '0.00',
    },
  ]);
  const lives = [
    { lineNumber: 1, bookCode: 'BOOK', depreciationProfileId: 1, groupMonths: 36, sellerRemainingMonths: 35 },
    { lineNumber: 1, bookCode: 'TAX', depreciationProfileId: 2, groupMonths: 36, sellerRemainingMonths: 30 },
  ];

  it('pune durata întreagă a grupei sau pe cea rămasă la vânzător numai pe regimul cu același profil', () => {
    expect(applyGroupLives([books], [1], lives, false)[0]?.map((b) => b.life)).toEqual(['36', '36']);
    expect(applyGroupLives([books], [1], lives, true)[0]?.map((b) => b.life)).toEqual(['35', '36']);
  });
});
