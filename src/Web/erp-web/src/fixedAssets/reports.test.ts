import { describe, expect, it } from 'vitest';
import { exportQuery, reportFrom, visibleReports } from './reportsApi';

describe('Mijloace fixe › rapoartele (M2.7f)', () => {
  it('intrările în perioadă cer dreptul de valori', () => {
    expect(visibleReports(false).map((r) => r.code)).toEqual(['without-commissioning', 'warranty-expiring', 'fully-depreciated']);
    expect(visibleReports(true).map((r) => r.code)).toEqual(['without-commissioning', 'warranty-expiring', 'intakes', 'fully-depreciated']);
  });

  it('alege raportul din adresă numai dacă e vizibil', () => {
    expect(reportFrom('warranty-expiring', false)).toBe('warranty-expiring');
    expect(reportFrom('intakes', false)).toBe('without-commissioning');
    expect(reportFrom('intakes', true)).toBe('intakes');
    expect(reportFrom(null, true)).toBe('without-commissioning');
  });

  it('exportul trimite doar filtrul raportului ales', () => {
    const filters = { minAgeDays: 30, days: 60, from: '2026-12-01', to: '2026-12-09' };
    expect(exportQuery('without-commissioning', filters, 'Excel')).toEqual({ minAgeDays: 30, format: 'Excel' });
    expect(exportQuery('warranty-expiring', filters, 'Pdf')).toEqual({ days: 60, format: 'Pdf' });
    expect(exportQuery('intakes', filters, 'Csv')).toEqual({ from: '2026-12-01', to: '2026-12-09', format: 'Csv' });
  });
});

describe('Mijloace fixe › rapoartele M3 (M3.9)', () => {
  it('arată amortizarea lunii numai cu dreptul de amortizare', () => {
    expect(visibleReports(false, false).map((r) => r.code)).toEqual(['without-commissioning', 'warranty-expiring', 'fully-depreciated']);
    expect(visibleReports(true, true).map((r) => r.code)).toContain('depreciation-month');
    expect(reportFrom('depreciation-month', false, false)).toBe('without-commissioning');
    expect(reportFrom('depreciation-month', false, true)).toBe('depreciation-month');
  });

  it('exportă luna aleasă și raportul fișelor amortizate complet', () => {
    const filters = { minAgeDays: 0, days: 60, from: '2026-12-01', to: '2026-12-09', month: '2026-11-01' };
    expect(exportQuery('depreciation-month', filters, 'Excel')).toEqual({ periodMonth: '2026-11-01', format: 'Excel' });
    expect(exportQuery('fully-depreciated', filters, 'Pdf')).toEqual({ format: 'Pdf' });
  });
});
