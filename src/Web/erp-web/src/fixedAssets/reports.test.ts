import { describe, expect, it } from 'vitest';
import { exportQuery, reportFrom, visibleReports } from './reportsApi';

describe('Mijloace fixe › rapoartele (M2.7f)', () => {
  it('intrările în perioadă cer dreptul de valori', () => {
    expect(visibleReports(false).map((r) => r.code)).toEqual(['without-commissioning', 'warranty-expiring']);
    expect(visibleReports(true).map((r) => r.code)).toEqual(['without-commissioning', 'warranty-expiring', 'intakes']);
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
