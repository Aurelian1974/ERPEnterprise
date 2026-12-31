import { describe, expect, it } from 'vitest';
import {
  activeRun,
  bookOrder,
  exceptionKey,
  forecastGroupRows,
  forecastYearLabel,
  nextJanuary,
  taxYears,
  monthLabel,
  runStatusKey,
  type DepreciationRunListItem,
  monthOf,
  operatingYear,
  parseReadingsCsv,
  phaseKey,
  planMonths,
  previousMonth,
  sourceKey,
  unitsOf,
  type DepreciationScheduleRow,
} from './depreciationApi';

const row = (bookCode: string, periodMonth: string, monthNo = 1): DepreciationScheduleRow => ({
  bookCode,
  periodMonth,
  monthNo,
  planVersion: 1,
  openingNet: '100.00',
  amount: '10.00',
  closingNet: '90.00',
  methodPhase: 1,
  isSuspended: false,
  units: null,
  realized: null,
});

describe('Mijloace fixe › planul de amortizare (M3.2)', () => {
  it('regimurile apar în ordinea contabil, fiscal, IFRS', () => {
    expect(bookOrder(['TAX', 'IFRS', 'BOOK', 'TAX'])).toEqual(['BOOK', 'TAX', 'IFRS']);
  });

  it('lunile se grupează pe regimuri, în ordine', () => {
    const months = planMonths([row('TAX', '2027-01-01', 2), row('BOOK', '2026-12-01'), row('TAX', '2026-12-01'), row('BOOK', '2027-01-01', 2)]);
    expect(months.map((m) => m.periodMonth)).toEqual(['2026-12-01', '2027-01-01']);
    expect([...(months[0]?.books.keys() ?? [])].sort()).toEqual(['BOOK', 'TAX']);
  });

  it('anul de funcționare are 12 luni de la începutul amortizării', () => {
    expect([1, 12, 13, 24, 25].map(operatingYear)).toEqual([1, 1, 2, 2, 3]);
  });

  it('luna se scrie scurt, în română', () => {
    expect(monthLabel('2026-12-01')).toBe('dec 2026');
    expect(monthLabel('2027-01-01')).toBe('ian 2027');
  });

  it('faza și documentul sursă au texte', () => {
    expect(phaseKey(2)).toBe('fa.plan.phase.degressive');
    expect(phaseKey(1)).toBe('fa.plan.phase.linear');
    expect(sourceKey('FixedAssets.AssetCommissioning')).toBe('fa.plan.source.commissioning');
    expect(sourceKey(null)).toBe('fa.plan.source.completed');
    expect(sourceKey('FixedAssets.Altceva')).toBe('fa.plan.source.other');
  });
});

describe('Mijloace fixe › citirile utilajelor (M3.3)', () => {
  it('luna implicită e cea anterioară', () => {
    expect(previousMonth('2026-12-10')).toBe('2026-11-01');
    expect(previousMonth('2027-01-05')).toBe('2026-12-01');
  });

  it('unitățile acceptă virgula zecimală și refuză textul', () => {
    expect(unitsOf(' 412 ')).toBe(412);
    expect(unitsOf('412,5')).toBe(412.5);
    expect(unitsOf('1 240')).toBe(1240);
    expect(unitsOf('-3')).toBeUndefined();
    expect(unitsOf('abc')).toBeUndefined();
    expect(unitsOf('')).toBeUndefined();
  });

  it('luna din CSV se scrie în trei forme', () => {
    expect(monthOf('2026-11')).toBe('2026-11-01');
    expect(monthOf('2026-11-01')).toBe('2026-11-01');
    expect(monthOf('11.2026')).toBe('2026-11-01');
    expect(monthOf('13.2026')).toBeUndefined();
  });

  it('CSV-ul sare antetul și raportează rândurile greșite', () => {
    const parsed = parseReadingsCsv('Nr. inventar;Luna;Unitati;Contor\r\nMF 000377;11.2026;412;9626\nMF 000378;2026-11;296,5;\nMF 000391;noiembrie;10;\n');
    expect(parsed.readings).toEqual([
      { assetId: null, inventoryNumber: 'MF 000377', periodMonth: '2026-11-01', units: '412', meterValue: '9626' },
      { assetId: null, inventoryNumber: 'MF 000378', periodMonth: '2026-11-01', units: '296.5', meterValue: null },
    ]);
    expect(parsed.fileRows).toEqual([2, 3]);
    expect(parsed.rejected).toEqual([4]);
  });
});

const run = (id: number, periodMonth: string, status: number): DepreciationRunListItem => ({
  id,
  periodMonth,
  status,
  number: null,
  bookAmount: '0.00',
  taxAmount: '0.00',
  ifrsAmount: '0.00',
  surplusAmount: '0.00',
  assetCount: 0,
  exceptionCount: 0,
  generatedAt: '2026-12-01T06:00:00Z',
  validatedAt: null,
});

describe('Mijloace fixe › amortizarea lunii (M3.6)', () => {
  it('documentul activ al lunii e ciorna sau cel validat, nu cel stornat sau anulat', () => {
    const runs = [run(1, '2026-11-01', 8), run(2, '2026-11-01', 3), run(3, '2026-12-01', 9), run(4, '2026-12-01', 1)];
    expect(activeRun(runs, '2026-11-01')?.id).toBe(2);
    expect(activeRun(runs, '2026-12-01')?.id).toBe(4);
    expect(activeRun([run(5, '2027-01-01', 9)], '2027-01-01')).toBeUndefined();
  });

  it('starea și excepțiile au texte', () => {
    expect([0, 1, 3, 8, 9].map(runStatusKey)).toEqual([
      'fa.run.status.simulation',
      'fa.run.status.draft',
      'fa.run.status.validated',
      'fa.run.status.reversed',
      'fa.run.status.cancelled',
    ]);
    expect(exceptionKey('COST_CENTER_MISSING')).toBe('fa.run.exception.costCenter');
    expect(exceptionKey('ALTCEVA')).toBe('fa.run.exception.other');
  });
});

describe('Mijloace fixe › proiecția amortizării (M3.8)', () => {
  it('începe implicit din ianuarie anul următor', () => {
    expect(nextJanuary('2026-12-10')).toBe('2027-01-01');
  });

  it('etichetează anul calendaristic sau intervalul de 12 luni', () => {
    expect(forecastYearLabel({ start: '2027-01-01', end: '2027-12-01' })).toBe('2027');
    expect(forecastYearLabel({ start: '2026-12-01', end: '2027-11-01' })).toBe('12.2026–11.2027');
  });

  it('așază grupele pe ani fără calcule, cu 0.00 unde lipsesc', () => {
    const years = [
      { year: 1, start: '2027-01-01', end: '2027-12-01', plan: '10.00', construction: '0.00', total: '10.00' },
      { year: 2, start: '2028-01-01', end: '2028-12-01', plan: '5.00', construction: '0.00', total: '5.00' },
    ];
    const rows = forecastGroupRows({
      years,
      groups: [
        { assetGroupId: 7, code: 'IT', name: 'Calculatoare', year: 2, amount: '5.00' },
        { assetGroupId: 3, code: 'CLAD', name: 'Clădiri', year: 1, amount: '10.00' },
      ],
    });
    expect(rows).toEqual([
      { id: 7, code: 'IT', name: 'Calculatoare', amounts: ['0.00', '5.00'] },
      { id: 3, code: 'CLAD', name: 'Clădiri', amounts: ['10.00', '0.00'] },
    ]);
  });
});

describe('Mijloace fixe › contabil vs fiscal (M3.7)', () => {
  it('oferă anul curent și cei patru anteriori', () => {
    expect(taxYears('2026-12-10')).toEqual([2026, 2025, 2024, 2023, 2022]);
  });
});
