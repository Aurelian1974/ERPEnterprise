import { describe, expect, it } from 'vitest';
import { manualInvoiceErrors } from './InvoicesPages';
import { planErrors } from './InvoicingPages';
import { settingsErrors } from './InvoicingSettingsTab';
import {
  EInvStatus, InvoiceKind, InvoiceStatus, daysLeft, invoiceActions, planPeriodAmount, runnable, splitDays, validSendTimes, validTime, vatSummary, type MassProposal,
} from './invoicesApi';

const header = (status: number, eInvoiceStatus: number, invoiceKind: number = InvoiceKind.standard) => ({ status, eInvoiceStatus, invoiceKind, advanceSettledAmount: 0 });

describe('actiunile facturii (V5 3.1, 3.9)', () => {
  it('ciorna se valideaza, se sterge si isi regularizeaza avansul; avansul nu se regularizeaza pe el insusi', () => {
    expect(invoiceActions(header(InvoiceStatus.draft, EInvStatus.toSend))).toMatchObject({ validate: true, remove: true, settle: true, submit: false, correct: false });
    expect(invoiceActions(header(InvoiceStatus.draft, EInvStatus.toSend, InvoiceKind.advance)).settle).toBe(false);
  });

  it('factura emisa se trimite cand e de trimis, respinsa sau cu eroare; se corecteaza doar dupa respingere sau eroare', () => {
    expect(invoiceActions(header(InvoiceStatus.validated, EInvStatus.toSend))).toMatchObject({ validate: false, submit: true, response: false, correct: false });
    expect(invoiceActions(header(InvoiceStatus.validated, EInvStatus.toSend), true).response).toBe(true);
    expect(invoiceActions(header(InvoiceStatus.validated, EInvStatus.rejected))).toMatchObject({ submit: true, response: false, correct: true });
    expect(invoiceActions(header(InvoiceStatus.validated, EInvStatus.sent))).toMatchObject({ submit: false, response: true });
    expect(invoiceActions(header(InvoiceStatus.paid, EInvStatus.valid))).toMatchObject({ submit: false, response: false, correct: false });
    expect(invoiceActions(header(InvoiceStatus.validated, EInvStatus.notSent)).submit).toBe(false);
  });
});

describe('rezumatul TVA (v5-04)', () => {
  it('grupeaza pe categorie si cota si scade regularizarea avansului', () => {
    const rows = vatSummary([
      { vatCategoryCode: 'S', vatPercent: 21, netAmount: 1392, vatAmount: 292.32 },
      { vatCategoryCode: 'S', vatPercent: 21, netAmount: -696, vatAmount: -146.16 },
      { vatCategoryCode: 'S', vatPercent: 11, netAmount: 100, vatAmount: 11 },
    ]);
    expect(rows).toEqual([{ category: 'S', percent: 21, base: 696, vat: 146.16 }, { category: 'S', percent: 11, base: 100, vat: 11 }]);
  });
});

describe('facturarea intermediara si setarile (v5-09)', () => {
  it('zilele lunii sunt 1–27, distincte si ordonate', () => {
    expect(splitDays('20; 10, 10')).toBe('10,20');
    expect(splitDays('  ')).toBeNull();
    expect(splitDays('10,28')).toBe(false);
    expect(splitDays('x')).toBe(false);
  });

  it('ora si orele de trimitere au forma HH:mm', () => {
    expect([validTime('18:00'), validTime('24:00'), validTime('7:5')]).toEqual([true, false, false]);
    expect([validSendTimes('12:00, 20:00'), validSendTimes(''), validSendTimes('12:00,25:00')]).toEqual([true, false, false]);
  });

  it('formularul cere orele doar la trimiterea la ore fixe si termenul intre 1 si 30', () => {
    const base = {
      massInvoicingMode: 1, massInvoicingTime: '18:00', massInvoicingAutoValidate: false, emailOnValidation: false, eInvoiceSendMode: 1, eInvoiceSendTimes: null,
      eInvoiceForeignPartners: false, eInvoiceAttachPdf: false, eInvoiceSendDeadlineDays: 5, uninvoicedVatAtMonthEnd: 1, publicAuthorityMaxTermDays: 60,
      cashPaymentLimitCheck: true, cashPaymentLimitAmount: 5000, rowVersion: 'AA==',
    };
    const texts = { deadline: '5', publicTerm: '60', cashLimit: '5000' };
    expect(Object.values(settingsErrors(base, texts)).some(Boolean)).toBe(false);
    expect(settingsErrors({ ...base, eInvoiceSendMode: 2 }, texts).sendTimes).toBe(true);
    expect(settingsErrors(base, { ...texts, deadline: '31' }).deadline).toBe(true);
    expect(settingsErrors({ ...base, massInvoicingTime: '6' }, texts).time).toBe(true);
  });
});

describe('facturarea in masa si e-Factura (v5-03, v5-06)', () => {
  const proposal = (groupKey: string, issues: string[] = []) => ({ groupKey, issues }) as unknown as MassProposal;

  it('propunerile cu probleme nu se bifeaza implicit', () => {
    expect(runnable([proposal('A'), proposal('B', ['VIES']), proposal('C')])).toEqual(['A', 'C']);
  });

  it('zilele pana la termen (negativ = depasit)', () => {
    expect(daysLeft('2026-12-08', '2026-12-05')).toBe(3);
    expect(daysLeft('2026-12-01T00:00:00', '2026-12-05')).toBe(-4);
    expect(daysLeft(null, '2026-12-05')).toBeNull();
  });
});

describe('factura manuala si planul recurent (v5-07, v5-08)', () => {
  const line = (patch: object = {}) => ({ key: 1, variant: { id: 5, label: 'A' }, qty: '2', price: '', discount: '', ...patch });

  it('factura cu livrare cere gestiunea; liniile au cantitate pozitiva', () => {
    const d = { partner: { id: 1, name: 'C' }, warehouseId: undefined, docDate: '2026-12-05', customerOrderRef: '', buyerReference: '', notes: '', lines: [line()] };
    expect(manualInvoiceErrors(d, false)).toEqual({ partner: false, warehouse: false, lines: false });
    expect(manualInvoiceErrors(d, true).warehouse).toBe(true);
    expect(manualInvoiceErrors({ ...d, lines: [line({ qty: '0' })] }, false).lines).toBe(true);
    expect(manualInvoiceErrors({ ...d, lines: [line({ discount: '120' })] }, false).lines).toBe(true);
  });

  it('planul: ziua 0–28, intervalul la N luni, linia cu text cere UM, perioada in ordine', () => {
    const planLine = (patch: object = {}) => ({ key: 1, id: null, variant: undefined, text: 'Mentenanță {perioada}', qty: '1', price: '1000', vatRateId: 1, uomId: 3,
      validFrom: '', validTo: '', ...patch });
    const d = { partner: { id: 1, name: 'C' }, contractRef: '', currencyCode: 'RON', frequency: 1, intervalCount: '1', billingDay: '1', billingMode: 1,
      startDate: '2026-12-01', endDate: '', indexation: 0, indexationPct: '', autoValidate: false, paymentTermDays: '', notes: '', lines: [planLine()] };
    expect(Object.values(planErrors(d)).some(Boolean)).toBe(false);
    expect(planErrors({ ...d, billingDay: '29' }).billingDay).toBe(true);
    expect(planErrors({ ...d, frequency: 4, intervalCount: '0' }).interval).toBe(true);
    expect(planErrors({ ...d, lines: [planLine({ uomId: undefined })] }).lines).toBe(true);
    expect(planErrors({ ...d, endDate: '2026-11-30' }).period).toBe(true);
    expect(planErrors({ ...d, indexation: 1 }).indexation).toBe(true);
  });

  it('valoarea pe perioada ia liniile valabile la data data', () => {
    const lines = [{ qty: 1, unitPrice: 1000 }, { qty: 2, unitPrice: 50, validFrom: '2027-01-01' }, { qty: 1, unitPrice: 10, validTo: '2026-11-30' }];
    expect(planPeriodAmount(lines)).toBe(1110);
    expect(planPeriodAmount(lines, '2026-12-15')).toBe(1000);
  });
});
