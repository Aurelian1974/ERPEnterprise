import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/problem';
import { t } from '../i18n';
import {
  controlDiffers,
  draftOfInvoice,
  emptyInvoiceLine,
  hasShownErrors,
  invoiceSchema,
  isEditableInvoice,
  isFromEInvoice,
  keepsRate,
  newInvoiceDraft,
  previewOf,
  remapInvoiceErrors,
  takesWarehouse,
  toSaveInvoice,
  vatRateOf,
  withoutHiddenVat,
  withVat,
  type InvoiceDraft,
  type InvoiceLineDraft,
} from './invoiceForm';
import type { InvoiceDetail } from './invoicesApi';

// Modelul facturii de furnizor scrise în ecran (A5 4.2, 4.6; R315): ce pleacă la server din ce e scris, salvat sau golit.

const savedLine = (patch: object = {}) => ({
  id: 11,
  lineNumber: 1,
  lineKind: 2,
  itemVariantId: 5,
  itemId: 50,
  variantCode: 'EN',
  variantName: 'Energie',
  uomId: 1,
  qty: '1500',
  unitPrice: '0.75',
  discountPct: '0',
  vatRateId: 1,
  vatOperationType: 'A-S21',
  costCenterId: 4,
  costCenterCode: 'ADM',
  projectId: null,
  projectCode: null,
  sourceDocumentType: null,
  sourceLineId: null,
  advanceInvoiceId: null,
  notes: 'Energie activă',
  ...patch,
});
const detail = (header: object = {}, lines: readonly object[] = [savedLine()], vat: readonly object[] = []) =>
  ({
    header: {
      id: 7,
      status: 1,
      docKind: 1,
      behavior: 'SupplierInvoice.Manual',
      partnerId: 3,
      partnerName: 'Electrica',
      supplierDocNo: 'E-7',
      documentDate: '2026-12-20',
      receivedDate: null,
      accountingDate: '2026-12-20',
      currencyCode: 'RON',
      supplierTotalAmount: null,
      notes: null,
      warehouseId: null,
      eInvoiceStatus: 5,
      eInvoiceIndexNo: null,
      costCenterId: null,
      projectId: null,
      rowVersion: 'V7',
      ...header,
    },
    lines,
    vat,
    schedule: [{ dueDate: '2027-01-19' }],
  }) as unknown as InvoiceDetail;

const line = (patch: Partial<InvoiceLineDraft> = {}): InvoiceLineDraft => ({
  ...emptyInvoiceLine(),
  itemVariantId: 5,
  uomId: 1,
  qty: '2',
  unitPrice: '1.500,5',
  ...patch,
});
const draft = (patch: Partial<InvoiceDraft> = {}): InvoiceDraft => ({
  ...newInvoiceDraft('2026-12-31'),
  partnerId: 3,
  supplierDocNo: 'F 1',
  lines: [line()],
  ...patch,
});
const first = (d: InvoiceDraft) => toSaveInvoice(d).lines[0];
/** Greșelile formularului: câmpul (calea lui) și mesajul. */
const errorsIn = (d: InvoiceDraft) => Object.fromEntries((invoiceSchema.safeParse(d).error?.issues ?? []).map((i) => [i.path.join('.'), i.message]));

describe('factura scrisă în ecran', () => {
  it('factura nouă pleacă fără tranzacție și fără datele puse de server', () => {
    expect(toSaveInvoice(draft({ supplierDocNo: ' F 1 ', controlTotal: '3.631,21', notes: '  ' }))).toEqual({
      id: null,
      transactionTypeId: null,
      partnerId: 3,
      currencyCode: null,
      header: {
        supplierDocNo: 'F 1',
        documentDate: '2026-12-31',
        receivedDate: '2026-12-31',
        accountingDate: null,
        eInvoiceStatus: null,
        eInvoiceIndexNo: null,
        supplierTotalAmount: '3631.21',
        dueDate: null,
        costCenterId: null,
        projectId: null,
        notes: null,
        warehouseId: null,
      },
      lines: [
        {
          id: null,
          itemVariantId: 5,
          uomId: 1,
          qty: '2',
          unitPrice: '1500.5',
          discountPct: '0',
          vatRateId: null,
          vatOperationType: null,
          deductiblePct: null,
          costCenterId: 0,
          projectId: 0,
          notes: null,
        },
      ],
      vat: [],
      rowVersion: null,
    });
  });

  it('ciorna salvată: linia neatinsă rămâne ea, iar cea cu alt articol sau altă UM pleacă nouă, fără cota veche', () => {
    const opened = draftOfInvoice(detail());
    const [saved] = opened.lines as [InvoiceLineDraft];
    expect([saved.qty, saved.unitPrice, saved.discountPct]).toEqual(['1500', '0,75', '']);
    expect([opened.accountingDate, opened.dueDate, opened.rowVersion]).toEqual(['', '2027-01-19', 'V7']);
    expect(first(opened)).toMatchObject({
      id: 11,
      uomId: 1,
      qty: '1500',
      unitPrice: '0.75',
      vatRateId: 1,
      costCenterId: 4,
      projectId: 0,
      notes: 'Energie activă',
    });
    const changed = (patch: Partial<InvoiceLineDraft>) => first({ ...opened, lines: [{ ...saved, ...patch }] });
    expect(changed({ uomId: 2 })).toMatchObject({ id: null, uomId: 2 });
    expect(changed({ itemVariantId: 6, uomId: 1, vatRateId: null })).toMatchObject({ id: null, vatRateId: null });
    expect(vatRateOf({ ...saved, vatRateId: null })).toBe(1);
    // Centrul de cost golit pleacă 0: lipsa lui ar însemna, pe linia salvată, „ca înainte”.
    expect(changed({ costCenterId: null })).toMatchObject({ id: 11, costCenterId: 0 });
  });

  it('factura din e-Factura își păstrează starea și indexul; la celelalte starea o pune serverul', () => {
    expect(toSaveInvoice(draftOfInvoice(detail({ eInvoiceStatus: 4, eInvoiceIndexNo: 'S1' }))).header).toMatchObject({
      eInvoiceStatus: 4,
      eInvoiceIndexNo: 'S1',
    });
    expect(toSaveInvoice(draftOfInvoice(detail())).header.eInvoiceStatus).toBeNull();
  });

  it('se modifică numai ciorna de factură fără linii din alte documente', () => {
    expect(isEditableInvoice(detail())).toBe(true);
    for (const other of [
      detail({ status: 3 }),
      detail({ docKind: 3 }),
      detail({}, [savedLine(), savedLine({ sourceDocumentType: 'Purch.GoodsReceipt', sourceLineId: 1 })]),
      detail({}, [savedLine({ lineKind: 4 })]),
      detail({}, [savedLine({ advanceInvoiceId: 2 })]),
    ]) {
      expect(isEditableInvoice(other)).toBe(false);
    }
  });

  it('gestiunea: la factura nouă după setarea firmei, la ciornă numai dacă face deja recepția', () => {
    expect([takesWarehouse(null, true), takesWarehouse(null, false)]).toEqual([true, false]);
    expect(takesWarehouse(detail(), true)).toBe(false);
    expect(takesWarehouse(detail({ behavior: 'SupplierInvoice.WithReceipt' }), false)).toBe(true);
  });

  it('linia pusă în locul uneia cu taxare inversă din e-Factura îi ține tipul, cu cota articolului ei', () => {
    const opened = (eInvoiceStatus: number, vatOperationType: string) => draftOfInvoice(detail({ eInvoiceStatus }, [savedLine({ vatOperationType })]));
    const replaced = (d: InvoiceDraft) => first({ ...d, lines: d.lines.map((l) => ({ ...l, itemVariantId: 6, vatRateId: null })) });
    const fromSpv = opened(4, 'A-AE');
    expect(replaced(fromSpv)).toMatchObject({ id: null, vatOperationType: 'A-AE', vatRateId: null });
    expect(first(fromSpv)).toMatchObject({ id: 11, vatOperationType: null });
    expect([replaced(opened(4, 'A-S21')), replaced(opened(5, 'A-AE'))]).toMatchObject([{ vatOperationType: null }, { vatOperationType: null }]);

    const keeps = (d: InvoiceDraft) => d.lines.map((l) => keepsRate(isFromEInvoice(d), l));
    expect([opened(4, 'A-S21'), fromSpv, opened(4, 'A-IC-B'), opened(5, 'A-S21')].map(keeps)).toEqual([[true], [false], [false], [false]]);
  });

  it('centrul de cost și proiectul din antet trec pe liniile care le iau, ca scoaterea lor de pe linie să rămână', () => {
    const opened = draftOfInvoice(detail({ costCenterId: 9, projectId: 8 }, [savedLine(), savedLine({ id: 12, costCenterId: null, projectId: 7 })]));
    expect(toSaveInvoice(opened)).toMatchObject({
      header: { costCenterId: null, projectId: null },
      lines: [
        { costCenterId: 4, projectId: 8 },
        { costCenterId: 9, projectId: 7 },
      ],
    });
  });

  it('verificările de formă ale antetului și ale liniilor', () => {
    const [empty, wrong, early] = [t('common.required'), t('purch.order.edit.err.invalid'), t('purch.invoice.edit.beforeDocument')];
    expect(errorsIn(draft())).toEqual({});
    expect(errorsIn({ ...newInvoiceDraft(''), lines: [] })).toEqual({
      partnerId: empty,
      supplierDocNo: empty,
      documentDate: empty,
      lines: t('purch.invoice.edit.noLines'),
    });
    expect(errorsIn(draft({ dueDate: '2026-12-30', accountingDate: '2026-12-30', controlTotal: '1.500' }))).toEqual({
      dueDate: early,
      accountingDate: early,
      controlTotal: wrong,
    });
    const errorsOf = (patch: Partial<InvoiceLineDraft>) => errorsIn(draft({ lines: [line(patch)] }));
    expect(errorsOf({ itemVariantId: null, qty: '0', unitPrice: '-1', discountPct: '101' })).toEqual({
      'lines.0.itemVariantId': empty,
      'lines.0.qty': wrong,
      'lines.0.unitPrice': wrong,
      'lines.0.discountPct': wrong,
    });
    expect(errorsOf({ qty: '-2', discountPct: '100' })).toEqual({});
    expect(errorsOf({ uomId: null, qty: '' })).toEqual({ 'lines.0.uomId': empty, 'lines.0.qty': wrong });
  });

  it('TVA-ul furnizorului scris greșit oprește salvarea numai la cotele care se văd; cel necitibil nu pleacă', () => {
    const rate = { vatRateId: 1, vatOperationType: 'A-INT' };
    const typed = (text: string) => draft({ vat: { '1/A-INT': { ...rate, text } } });
    expect(errorsIn(typed('12a'))).toEqual({ 'vat.1/A-INT.text': t('purch.order.edit.err.invalid') });
    const errors = { vat: { '1/A-INT': { text: { type: 'custom' } } } };
    expect([hasShownErrors(errors, ['1/A-INT']), hasShownErrors(errors, []), hasShownErrors({}, [])]).toEqual([true, false, false]);
    expect([withoutHiddenVat(typed('12a').vat, []), withoutHiddenVat(typed('12a').vat, ['1/A-INT'])]).toEqual([{}, typed('12a').vat]);
    expect(withoutHiddenVat(typed('12').vat, [])).toEqual(typed('12').vat);
    expect(previewOf(typed('12a'))?.request.vat).toEqual([]);
    expect(toSaveInvoice(typed('-1,05')).vat).toEqual([{ ...rate, vatDocument: '-1.05' }]);
  });

  it('TVA-ul șters de pe cotă o scoate, deci formularul revine la ce era', () => {
    const rate = { vatRateId: 1, vatPercent: '21', vatOperationType: 'A-INT', baseAmount: '1', vatCalculated: '1', vatAmount: '1', isReverseCharge: false };
    const other = { '2/A-INT': { vatRateId: 2, vatOperationType: 'A-INT', text: '5' } };
    const written = withVat(other, rate, '1,0');
    expect(written).toEqual({ ...other, '1/A-INT': { vatRateId: 1, vatOperationType: 'A-INT', text: '1,0' } });
    expect(withVat(written, rate, ' ')).toEqual(other);
  });

  it('erorile serverului ajung pe câmpurile antetului; cele ale liniilor rămân cu numărul lor', () => {
    const problem = { detail: 'Refuzat', code: 'X', errors: { 'header.dueDate': ['a'], 'header.supplierTotalAmount': ['b'], 'lines[0].qty': ['Linia 1: c'] } };
    const error = remapInvoiceErrors(new ApiError(400, problem)) as ApiError;
    expect([error.status, error.code, error.fieldErrors]).toEqual([400, 'X', { dueDate: ['a'], controlTotal: ['b'], 'lines[0].qty': ['Linia 1: c'] }]);
    const other = new Error('Fără rețea');
    expect(remapInvoiceErrors(other)).toBe(other);
  });

  it('previzualizarea ia numai liniile complete; fără furnizor, dată sau linie completă nu se cere', () => {
    const [good, empty] = [line(), emptyInvoiceLine()];
    const shown = previewOf(draft({ lines: [empty, good] }));
    expect(shown?.keys).toEqual([good.key]);
    expect(shown?.request.lines).toHaveLength(1);
    for (const none of [draft({ lines: [empty] }), draft({ partnerId: null }), draft({ documentDate: '' })]) expect(previewOf(none)).toBeNull();
  });

  it('totalul de control se compară numai când toate liniile sunt în total', () => {
    const calculated = { totalAmount: '121.00', lines: [{ netAmount: '100' }] };
    expect(controlDiffers(draft({ controlTotal: '121' }), calculated)).toBe(false);
    expect(controlDiffers(draft({ controlTotal: '121,01' }), calculated)).toBe(true);
    expect(controlDiffers(draft({ controlTotal: '' }), calculated)).toBe(false);
    expect(controlDiffers(draft({ controlTotal: '500', lines: [line(), emptyInvoiceLine()] }), calculated)).toBe(false);
    expect(controlDiffers(draft({ controlTotal: '500' }), null)).toBe(false);
  });
});
