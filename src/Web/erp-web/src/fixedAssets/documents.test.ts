import { describe, expect, it } from 'vitest';
import { commissioningErrors } from './CommissioningsPage';
import { emptyLine, lineErrors, lineFields, type DocumentOptions } from './DocumentParts';
import { detailsOf, wholePieces, type Intake, type PendingLine } from './documentsApi';
import { manualErrors } from './IntakesPage';
import { OPENING_COLUMNS, openingDateOf, typedRows } from './OpeningAssetsPage';
import { picksByTransaction, transactionFor } from './PendingIntakesPage';
import type { ClassificationNode } from './fixedAssetsApi';

const classes: ClassificationNode[] = [
  { id: 7, code: '2.2.9', parentId: null, level: 3, name: 'Calculatoare', minLifeYears: 2, maxLifeYears: 4, fiscalCategory: 2, isSelectable: true, validTo: null },
  { id: 6, code: '2.2', parentId: null, level: 2, name: 'Grupa', minLifeYears: null, maxLifeYears: null, fiscalCategory: 0, isSelectable: false, validTo: null },
];

const options: DocumentOptions = {
  lookups: {
    transactions: [
      { id: 10, code: 'MFI-FF', name: 'Din factură', documentType: 'FixedAssets.AssetIntake', behavior: 'Intake.FromSupplierInvoice' },
      { id: 11, code: 'MFI-NIR', name: 'Din NIR', documentType: 'FixedAssets.AssetIntake', behavior: 'Intake.FromReceipt' },
    ],
    locations: [], employees: [], dimensions: [],
  },
  groups: [],
  classifications: classes,
};

const pending = (over: Partial<PendingLine>): PendingLine => ({
  invoiceId: 1, invoiceNumber: 'FF 1', invoiceDate: '2026-11-10', partnerId: 3, partnerName: 'Ditech', lineId: 100, lineNumber: 1, kind: 1, itemId: 5,
  itemVariantId: 5, variantCode: 'LAP', variantName: 'Laptop', qty: 5, remainingQty: 5, netAmountRon: 29450, nonDeductibleVatRon: 0, valueRon: 29450,
  unitValueRon: 5890, costCenterId: 4, projectId: null, ageDays: 3, sourceDocumentType: 'Purchasing.SupplierInvoice', proposedAssetGroupId: 2,
  proposedClassificationId: 7, ...over,
});

describe('Mijloace fixe › documentele (M2.7b)', () => {
  it('verifică linia fișei și trimite clasa după cod', () => {
    const line = { ...emptyLine(2), name: 'Laptop', classificationCode: '2.2.9', manufactureYear: '2026' };
    expect(lineErrors(line, classes)).toEqual({});
    expect(lineFields(line, classes)).toMatchObject({ name: 'Laptop', assetGroupId: 2, classificationId: 7, manufactureYear: 2026, serialNumber: null });
    expect(lineErrors({ ...emptyLine(), classificationCode: '2.2' }, classes))
      .toEqual({ name: 'fa.doc.nameRequired', assetGroupId: 'fa.doc.groupRequired', classificationCode: 'fa.doc.classUnknown' });
  });

  it('cere la intrarea manuală valoarea pozitivă și bucățile întregi', () => {
    const line = { ...emptyLine(2), name: 'Strung' };
    expect(manualErrors([{ line, value: '12.500,00', pieces: '2' }], options)).toEqual({});
    expect(manualErrors([{ line, value: '0', pieces: '1,5' }], options)).toEqual({ 'lines.0.value': 'fa.intake.valueInvalid', 'lines.0.pieces': 'fa.intake.piecesInvalid' });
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
    expect(groups.map((g) => [g.transactionTypeId, g.sourceDocumentType, g.lines.map((l) => [l.invoiceLineId, l.pieces, l.classificationId])]))
      .toEqual([[10, 'Purchasing.SupplierInvoice', [[100, 5, 7]]], [11, 'Purchasing.GoodsReceipt', [[200, 1, 7]]]]);
    expect([wholePieces(5), wholePieces(2.5), wholePieces(0)]).toEqual([5, 0, 0]);
  });

  it('verifică comisia PIF-ului și observațiile', () => {
    const draft = { date: '2026-11-28', notes: '', members: [{ employeeId: 1, isChairman: true, role: '' }], findings: [{ assetId: 9, finding: 1, observations: '' }] };
    expect(commissioningErrors(draft)).toEqual([]);
    expect(commissioningErrors({
      ...draft,
      members: [...draft.members, { employeeId: 1, isChairman: true, role: '' }, { employeeId: null, isChairman: false, role: '' }],
      findings: [{ assetId: 9, finding: 2, observations: ' ' }],
    })).toEqual(['fa.pif.memberRequired', 'fa.pif.oneChairman', 'fa.pif.duplicateMember', 'fa.pif.observationsRequired']);
  });

  it('păstrează regimurile liniilor ciornei generate ca detalii', () => {
    const intake = {
      lines: [{
        lineNumber: 1, name: 'Laptop', assetGroupId: 2, classificationId: 7, locationId: 3, responsibleEmployeeId: null, costCenterId: 4, departmentId: null,
        serialNumber: 'SN', manufactureYear: null, warrantyUntil: null, notes: null,
        books: [{ bookCode: 'BOOK', depreciationProfileId: 1, usefulLifeMonths: 36, lifeReasonId: null, priorDepreciationMonths: 0, priorAccumulatedDepreciation: 0,
          salvageValue: 0, unitsTotal: null, depreciationStart: null }],
      }],
    } as unknown as Intake;
    expect(detailsOf(intake)).toEqual([expect.objectContaining({ lineNumber: 1, locationId: 3, books: [expect.objectContaining({ bookCode: 'BOOK', usefulLifeMonths: 36 })] })]);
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
    expect(typed[0]).toHaveLength(25);
    expect(typed[0]?.slice(0, 3)).toEqual(['MF 1', 'Strung', '']);
  });
});
