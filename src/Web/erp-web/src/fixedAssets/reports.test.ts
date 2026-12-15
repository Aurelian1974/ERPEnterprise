import { describe, expect, it } from 'vitest';
import { exportQuery, reportFrom, reportSections, visibleReports } from './reportsApi';
import { numberRegisterPrintPath } from './registerReportsApi';

describe('Mijloace fixe › rapoartele (M2.7f)', () => {
  it('intrările în perioadă cer dreptul de valori', () => {
    expect(visibleReports(false).map((r) => r.code)).toEqual([
      'without-commissioning',
      'warranty-expiring',
      'number-register',
      'fully-depreciated',
      'by-responsible',
      'movements',
      'conservations',
    ]);
    expect(visibleReports(true).map((r) => r.code)).toEqual([
      'without-commissioning',
      'warranty-expiring',
      'intakes',
      'number-register',
      'group-balance',
      'fully-depreciated',
      'by-responsible',
      'movements',
      'value-changes',
      'impairments',
      'conservations',
      'disposals',
      'disposal-results',
      'charges',
      'recovered-materials',
    ]);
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
    expect(visibleReports(false, false).map((r) => r.code)).toEqual([
      'without-commissioning',
      'warranty-expiring',
      'number-register',
      'fully-depreciated',
      'by-responsible',
      'movements',
      'conservations',
    ]);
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

describe('rapoartele M4 (M4.9)', () => {
  const filters = { minAgeDays: 0, days: 60, from: '2026-12-01', to: '2026-12-10', employeeId: 7, atDate: '2026-12-05', year: 2026, assetGroupId: null };

  it('trimite la export responsabilul și data, anul și grupa, perioada mișcărilor', () => {
    expect(exportQuery('by-responsible', filters, 'Pdf')).toEqual({ employeeId: 7, to: '2026-12-05', format: 'Pdf' });
    expect(exportQuery('value-changes', filters, 'Excel')).toEqual({ year: 2026, format: 'Excel' });
    expect(exportQuery('value-changes', { ...filters, assetGroupId: 3 }, 'Excel')).toEqual({ year: 2026, assetGroupId: 3, format: 'Excel' });
    expect(exportQuery('movements', filters, 'Csv')).toEqual({ from: '2026-12-01', to: '2026-12-10', format: 'Csv' });
    expect(exportQuery('conservations', filters, 'Csv')).toEqual({ format: 'Csv' });
  });

  it('modernizările și deprecierile cer dreptul de valori', () => {
    expect(visibleReports(false).map((r) => r.code)).toEqual(expect.not.arrayContaining(['value-changes', 'impairments']));
    expect(visibleReports(true).map((r) => r.code)).toEqual(
      expect.arrayContaining(['by-responsible', 'movements', 'value-changes', 'impairments', 'conservations']),
    );
  });
});

describe('rapoartele M5 (M5.7)', () => {
  const filters = { minAgeDays: 0, days: 60, from: '2026-01-01', to: '2026-12-11', employeeId: null, atDate: '2026-12-11', year: 2026, assetGroupId: null };

  it('trimite la export perioada cu grupa sau angajatul ales și anul rezultatului', () => {
    expect(exportQuery('disposals', filters, 'Excel')).toEqual({ from: '2026-01-01', to: '2026-12-11', format: 'Excel' });
    expect(exportQuery('disposals', { ...filters, assetGroupId: 4 }, 'Excel')).toEqual({
      from: '2026-01-01',
      to: '2026-12-11',
      assetGroupId: 4,
      format: 'Excel',
    });
    expect(exportQuery('disposals', { ...filters, transactionTypeId: 9 }, 'Pdf')).toEqual({
      from: '2026-01-01',
      to: '2026-12-11',
      transactionTypeId: 9,
      format: 'Pdf',
    });
    expect(exportQuery('disposal-results', filters, 'Pdf')).toEqual({ year: 2026, format: 'Pdf' });
    expect(exportQuery('charges', { ...filters, employeeId: 9 }, 'Csv')).toEqual({ from: '2026-01-01', to: '2026-12-11', employeeId: 9, format: 'Csv' });
    expect(exportQuery('recovered-materials', filters, 'Csv')).toEqual({ from: '2026-01-01', to: '2026-12-11', format: 'Csv' });
  });

  it('rapoartele ieșirilor cer dreptul de valori', () => {
    const m5 = ['disposals', 'disposal-results', 'charges', 'recovered-materials'];
    expect(visibleReports(false).map((r) => r.code)).toEqual(expect.not.arrayContaining(m5));
    expect(visibleReports(true).map((r) => r.code)).toEqual(expect.arrayContaining(m5));
  });
});

describe('Mijloace fixe › registrele (M7.4)', () => {
  it('arată situația amortizării cu dreptul de amortizare și obiectele în folosință cu dreptul lor', () => {
    expect(visibleReports(true, true).map((r) => r.code)).toContain('depreciation-statement');
    expect(visibleReports(true, false).map((r) => r.code)).not.toContain('depreciation-statement');
    expect(visibleReports(false, false, true).map((r) => r.code)).toContain('in-use-grouped');
    expect(reportFrom('in-use-grouped', false, false, false)).toBe('without-commissioning');
  });

  it('exportă anul balanței, luna situației, registrul întreg și gruparea obiectelor în folosință', () => {
    const filters = { minAgeDays: 0, days: 60, from: '2026-12-01', to: '2026-12-09', month: '2026-11-01', year: 2026, atDate: '2026-12-31', groupBy: 2 };
    expect(exportQuery('group-balance', filters, 'Excel')).toEqual({ from: '2026-01-01', to: '2026-11-01', format: 'Excel' });
    expect(exportQuery('depreciation-statement', { ...filters, assetGroupId: 7 }, 'Pdf')).toEqual({
      periodMonth: '2026-11-01',
      assetGroupId: 7,
      format: 'Pdf',
    });
    expect(exportQuery('number-register', filters, 'Csv')).toEqual({ format: 'Csv' });
    expect(exportQuery('depreciation-statement', { ...filters, bookCode: 'TAX' }, 'Excel')).toEqual({
      periodMonth: '2026-11-01',
      bookCode: 'TAX',
      format: 'Excel',
    });
    expect(numberRegisterPrintPath({ search: ' MF ', includeDisposed: true, includeCancelled: false, includeComponents: true })).toBe(
      '/api/fixed-assets/reports/number-register/print?includeDisposed=true&includeCancelled=false&includeComponents=true&search=MF',
    );
    expect(exportQuery('in-use-grouped', filters, 'Excel')).toEqual({ to: '2026-12-31', days: 2, format: 'Excel' });
  });
});

describe('banda rapoartelor pe secțiuni (m7-05)', () => {
  it('grupează rapoartele vizibile și omite secțiunile goale', () => {
    expect(reportSections(visibleReports(false)).map((x) => [x.code, x.reports.length])).toEqual([
      ['register', 3],
      ['depreciation', 1],
      ['operations', 3],
    ]);
    expect(reportSections(visibleReports(true, true, true)).map((x) => x.code)).toEqual(['register', 'depreciation', 'operations', 'disposals', 'inUse']);
  });
});
