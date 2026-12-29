import { describe, expect, it } from 'vitest';
import { calendarSummary, d300Sections, deductedVatOf, monthRange, pairRows, previousMonth } from './taxModel';

const line = (rowCode: string, columnCode: string, value: string, isManual = false) => ({
  rowCode,
  columnCode,
  label: rowCode,
  isManual,
  calculatedValue: value,
  manualValue: null,
  manualReason: null,
});

describe('taxModel', () => {
  it('computes month ranges and the previous month', () => {
    expect(monthRange('2026-02')).toEqual({ from: '2026-02-01', to: '2026-02-28' });
    expect(previousMonth('2026-01-15')).toBe('2025-12');
  });

  it('splits D300 lines into sections and pairs base with VAT', () => {
    const lines = [line('L-S21', 'BASE', '1000.00'), line('L-S21', 'VAT', '210.00'), line('A-S21', 'VAT', '95.00'), line('TOTAL', 'DUE', '115.00')];
    const s = d300Sections(lines);
    expect(pairRows(s.sales)).toEqual([{ rowCode: 'L-S21', label: 'L-S21', base: '1000.00', vat: '210.00' }]);
    expect(pairRows(s.purchases)[0]?.base).toBe('0.00');
    expect(s.totals).toHaveLength(1);
    expect(s.prorataPercent).toBeUndefined();
  });

  it('shows the deducted VAT of a supplier invoice row only when it differs from the row VAT (R209)', () => {
    expect(deductedVatOf({ vatRon: '42.00', deductibleVatRon: '31.50' })).toBe('31.50');
    expect(deductedVatOf({ vatRon: '21.00', deductibleVatRon: '0.00' })).toBe('0.00');
    expect(deductedVatOf({ vatRon: '0.00', deductibleVatRon: '-10.50' })).toBe('-10.50');
    expect(deductedVatOf({ vatRon: '21.00', deductibleVatRon: '21.00' })).toBeUndefined();
    expect(deductedVatOf({ vatRon: '21.00', deductibleVatRon: null })).toBeUndefined();
    expect(deductedVatOf({ vatRon: '21.00' })).toBeUndefined();
  });

  it('separates the prorata adjustment from the manual rows (C4.3b, C4.2b)', () => {
    const s = d300Sections([
      line('L-REG', 'VAT', '50.00'),
      line('PRORATA', 'PERCENT', '60.00'),
      line('PRORATA', 'VAT', '40.00'),
      line('ADJUST', 'COLLECTED', '0.00', true),
      line('CARRIED', 'VAT', '500.00', true),
    ]);
    expect(s.sales.map((l) => l.rowCode)).toEqual(['L-REG']);
    expect(s.adjustments.map((l) => l.rowCode)).toEqual(['PRORATA']);
    expect(s.manual.map((l) => `${l.rowCode}/${l.columnCode}`)).toEqual(['ADJUST/COLLECTED', 'CARRIED/VAT']);
    expect(s.prorataPercent).toBe('60.00');
  });

  it('counts the calendar items', () => {
    const item = (status: number | null, needsReview = false) => ({
      formCode: 'D300',
      formName: '',
      periodFrom: '',
      periodTo: '',
      dueDate: '',
      returnId: null,
      status,
      needsReview,
      amountDue: null,
    });
    expect(calendarSummary([item(null), item(3), item(4, true)])).toEqual({ toFile: 2, review: 1, ready: 1, filed: 1 });
  });
});
