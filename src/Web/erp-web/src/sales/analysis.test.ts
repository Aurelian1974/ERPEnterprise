import { describe, expect, it } from 'vitest';
import { ro } from '../i18n/ro';
import {
  AGE_BUCKETS,
  CATALOG_REPORTS,
  EXCEPTION_CODES,
  isMarginState,
  isNoFilters,
  achievementPill,
  achievementWidth,
  changePct,
  marginExportUrl,
  monthRange,
  monthText,
  orderTrace,
  previousMonth,
} from './analysisApi';
import { settingInvalid } from './ReportSettingsTab';

// Vanzari V7.1: regulile ecranelor de rapoarte, tinte, comisioane si drumul documentului (v7-01…v7-08).
describe('perioadele rapoartelor', () => {
  it('luna unei date are prima si ultima zi, inclusiv in februarie', () => {
    expect(monthRange('2026-11-17')).toEqual({ from: '2026-11-01', to: '2026-11-30', year: 2026, month: 11 });
    expect(monthRange('2028-02-10').to).toBe('2028-02-29');
  });

  it('extrasul de comision se calculeaza pentru luna incheiata, si peste an', () => {
    expect(previousMonth('2026-12-05')).toEqual({ year: 2026, month: 11 });
    expect(previousMonth('2027-01-03')).toEqual({ year: 2026, month: 12 });
    expect(monthText(2026, 3)).toBe('03.2026');
  });

  it('exportul poarta aceleasi filtre ca ecranul', () => {
    expect(marginExportUrl('2026-11-01', '2026-11-30', 2)).toBe('/api/sales/reports/sales-margin/export?from=2026-11-01&to=2026-11-30&groupBy=2');
  });
});

describe('realizarea tintei', () => {
  it('e verde de la 100 %, galbena de la 80 % si rosie sub, neutra fara tinta', () => {
    expect(achievementPill(104.66)).toBe('pill ok');
    expect(achievementPill(98.7)).toBe('pill warn');
    expect(achievementPill(79.99)).toBe('pill off');
    expect(achievementPill(null)).toBe('pill');
  });

  it('bara se opreste la 100 %', () => {
    expect(achievementWidth(104.66)).toBe('100%');
    expect(achievementWidth(98.7)).toBe('98.7%');
    expect(achievementWidth(null)).toBe('0%');
  });

  it('variatia fata de luna trecuta lipseste cand luna trecuta e zero', () => {
    expect(changePct(110, 100)).toBe(10);
    expect(changePct(90, 100)).toBe(-10);
    expect(changePct(50, 0)).toBeNull();
  });
});

describe('drumul documentului', () => {
  it('arata sursele intai, apoi documentul cerut si ce s-a generat din el (V7-A9)', () => {
    const nodes = [
      { depth: 1, id: 'aviz' },
      { depth: 0, id: 'comanda' },
      { depth: 2, id: 'retur' },
      { depth: -1, id: 'oferta' },
    ];
    expect(orderTrace(nodes).map((n) => n.id)).toEqual(['oferta', 'comanda', 'aviz', 'retur']);
    expect(nodes[0]?.id).toBe('aviz');
  });
});

describe('setarile rapoartelor', () => {
  it('ziua calculului de comision e intreaga, intre 1 si 28', () => {
    expect(settingInvalid('commissionCalcDay', '3')).toBe(false);
    expect(settingInvalid('commissionCalcDay', '29')).toBe(true);
    expect(settingInvalid('commissionCalcDay', '2,5')).toBe(true);
    expect(settingInvalid('commissionCalcDay', '')).toBe(true);
  });

  it('procentele accepta zecimale cu virgula, intre limite', () => {
    expect(settingInvalid('serviceCompleteTolerancePct', '2,5')).toBe(false);
    expect(settingInvalid('serviceCompleteTolerancePct', '101')).toBe(true);
    expect(settingInvalid('classAPct', '0')).toBe(true);
  });
});

// Vanzari V7 (capitolul 10): rapoartele din catalog.
describe('alte rapoarte', () => {
  it('fiecare fila si fiecare treapta de vechime are textul ei', () => {
    const texts: Record<string, string> = ro;
    for (const key of CATALOG_REPORTS) {
      expect(texts[`sales.cr.tab.${key}`]).toBeTruthy();
      expect(texts[`sales.cr.help.${key}`]).toBeTruthy();
    }
    for (const bucket of AGE_BUCKETS) expect(texts[`sales.cr.age.${bucket}`]).toBeTruthy();
  });
});

describe('vizualizările programate și excepțiile', () => {
  it('starea salvată a marjei are o grupare cunoscută; rapoartele fără filtre acceptă orice obiect', () => {
    expect(isMarginState({ groupBy: 3 })).toBe(true);
    expect(isMarginState({ groupBy: 9 })).toBe(false);
    expect(isMarginState({ groupBy: '3' })).toBe(false);
    expect(isNoFilters({})).toBe(true);
    expect(isNoFilters([])).toBe(false);
    expect(isNoFilters(null)).toBe(false);
  });

  it('fiecare tip de excepție din jurnal are text', () => {
    const texts = ro as Record<string, string>;
    for (const code of EXCEPTION_CODES) expect(texts[`sales.an.exc.code.${code}`]).toBeTruthy();
  });
});
