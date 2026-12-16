import { describe, expect, it } from 'vitest';
import { ruleSummary } from './DiscountRulesPage';
import { BLOCKED_LEVEL, DiscountCalc, DiscountKind, DiscountLevel, documentBits, isBlocked, previousPeriod, nextThreshold } from './discountsApi';
import { pctInvalid } from './PriceSettingsTab';

// Vanzari V2.2: regulile ecranelor de discount, bonus in marfa si rabat (v2-03…v2-09, v6-06).
describe('rabatul pe rulaj', () => {
  it('urmatorul prag e primul peste rulaj, in orice ordine ar fi treptele', () => {
    const tiers = [{ threshold: '100000' }, { threshold: '50000' }, { threshold: '250000' }];
    expect(nextThreshold('120000.00', tiers)).toBe('250000');
    expect(nextThreshold('49999.99', tiers)).toBe('50000');
    expect(nextThreshold('250000', tiers)).toBeNull();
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
