import { describe, expect, it } from 'vitest';
import { ruleSummary } from './DiscountRulesPage';
import {
  BLOCKED_LEVEL,
  DiscountCalc,
  DiscountKind,
  DiscountLevel,
  documentBits,
  freeGoodsEffectivePct,
  freeGoodsQty,
  isBlocked,
  previousPeriod,
  rebateFor,
} from './discountsApi';
import { pctInvalid } from './PriceSettingsTab';

// Vanzari V2.2: regulile ecranelor de discount, bonus in marfa si rabat (v2-03…v2-09, v6-06).
describe('bonusul in marfa', () => {
  it('se acorda numai pentru multiplii intregi ai cantitatii cumparate (V2-A8)', () => {
    expect(freeGoodsQty(11, 12, 1, null)).toEqual({ times: 0, free: 0, capped: false });
    expect(freeGoodsQty(12, 12, 1, null)).toEqual({ times: 1, free: 1, capped: false });
    expect(freeGoodsQty(30, 12, 1, null)).toEqual({ times: 2, free: 2, capped: false });
  });

  it('se opreste la plafonul pe document', () => {
    expect(freeGoodsQty(600, 12, 1, 20)).toEqual({ times: 50, free: 20, capped: true });
    expect(freeGoodsQty(240, 12, 1, 20)).toEqual({ times: 20, free: 20, capped: false });
  });

  it('nu se acorda fara cantitati valide', () => {
    expect(freeGoodsQty(24, 0, 1, null).free).toBe(0);
    expect(freeGoodsQty(0, 12, 1, null).free).toBe(0);
  });

  it('are discountul efectiv raportat la toata marfa livrata', () => {
    expect(freeGoodsEffectivePct(12, 1)).toBe(7.7);
    expect(freeGoodsEffectivePct(0, 0)).toBe(0);
  });
});

describe('rabatul pe rulaj', () => {
  const tiers = [
    { threshold: 100000, value: 2 },
    { threshold: 50000, value: 1 },
    { threshold: 250000, value: 3 },
  ];

  it('retroactiv se aplica pe tot rulajul, la pragul atins (V2-A15)', () => {
    expect(rebateFor(120000, tiers, true)).toEqual({ pct: 2, amount: 2400, next: 250000 });
    expect(rebateFor(300000, tiers, true)).toEqual({ pct: 3, amount: 9000, next: null });
  });

  it('in trepte se aplica doar peste fiecare prag', () => {
    expect(rebateFor(120000, tiers, false)).toEqual({ pct: 2, amount: 900, next: 250000 });
  });

  it('sub primul prag nu exista rabat', () => {
    expect(rebateFor(49999.99, tiers, true)).toEqual({ pct: 0, amount: 0, next: 50000 });
  });

  it('perioada incheiata cea mai recenta e luna, trimestrul sau anul dinainte', () => {
    expect(previousPeriod('2026-12-05', 1)).toEqual({ from: '2026-11-01', to: '2026-11-30' });
    expect(previousPeriod('2026-12-05', 2)).toEqual({ from: '2026-07-01', to: '2026-09-30' });
    expect(previousPeriod('2026-12-05', 3)).toEqual({ from: '2025-01-01', to: '2025-12-31' });
    expect(previousPeriod('2026-01-15', 1)).toEqual({ from: '2025-12-01', to: '2025-12-31' });
    expect(previousPeriod('2026-02-10', 2)).toEqual({ from: '2025-10-01', to: '2025-12-31' });
  });
});

describe('regulile de discount', () => {
  const base = {
    kind: DiscountKind.automatic,
    level: DiscountLevel.line,
    calc: DiscountCalc.percent,
    value: null,
    maxValue: null,
    isPromotion: false,
    tierCount: 0,
  };

  it('au rezumatul din lista: felul, nivelul sau promotia si valoarea', () => {
    expect(ruleSummary({ ...base, value: '5' })).toBe('Automat · linie · 5 %');
    expect(ruleSummary({ ...base, isPromotion: true, value: '10' })).toBe('Automat · promoție · 10 %');
    expect(ruleSummary({ ...base, tierCount: 3 })).toBe('Automat · linie · 3 praguri');
    expect(ruleSummary({ ...base, calc: DiscountCalc.freeGoods })).toBe('Automat · bonus în marfă');
    expect(ruleSummary({ ...base, kind: DiscountKind.optional, level: DiscountLevel.document, maxValue: '3' })).toBe('Opțional · document · ≤ 3 %');
  });

  it('au felurile de documente pe biti', () => {
    expect(documentBits(3)).toEqual([1, 2]);
    expect(documentBits(31)).toEqual([1, 2, 4, 8, 16]);
    expect(documentBits(0)).toEqual([]);
  });

  it('au exceptiile blocate deosebite de cele care se aproba', () => {
    expect(isBlocked({ requiredLevel: BLOCKED_LEVEL })).toBe(true);
    expect(isBlocked({ requiredLevel: 2 })).toBe(false);
  });

  it('au procentele setarilor intre limite: discountul de la 0, marja de la -100', () => {
    expect(pctInvalid('30')).toBe(false);
    expect(pctInvalid('')).toBe(true);
    expect(pctInvalid('-5')).toBe(true);
    expect(pctInvalid('-5', -100)).toBe(false);
    expect(pctInvalid('101')).toBe(true);
  });
});
