import { describe, expect, it } from 'vitest';
import {
  criteriaErrors,
  criteriaPayload,
  criterionDrafts,
  newCriterion,
  performanceDraft,
  performanceErrors,
  performancePayload,
  type PerformanceSettings,
} from './performanceSettingsApi';

const settings: PerformanceSettings = {
  otdEarlyDays: 2,
  otdLateDays: 0,
  completeTolerancePct: '2',
  scoreWeightDelivery: 40,
  scoreWeightQuality: 30,
  scoreWeightPrice: 15,
  scoreWeightInvoicing: 10,
  scoreWeightResponsiveness: 5,
  classAMin: '85',
  classBMin: '70',
  minDeliveriesForScore: 5,
  leadTimeProposalDays: '1',
  evaluationFrequencyMonths: 12,
  evaluationMinSpendRon: '10000',
  autoWeightPct: 80,
  buyerDataScope: 0,
  singleSourceSharePct: '80',
  rowVersion: 'AAAA',
};

describe('setările performanței (A7 3.6)', () => {
  it('ciorna implicită e validă și se trimite cu numerele din textul românesc', () => {
    const draft = performanceDraft(settings);
    expect(performanceErrors(draft)).toEqual({});
    expect(performancePayload({ ...draft, completeTolerancePct: '2,5', buyerDataScope: 1 })).toMatchObject({
      completeTolerancePct: '2.5',
      buyerDataScope: 1,
      rowVersion: 'AAAA',
    });
  });

  it('ponderile care nu dau 100, clasa B peste A, întregii cu zecimale și intervalele sunt marcate pe câmp', () => {
    const draft = performanceDraft(settings);
    expect(performanceErrors({ ...draft, scoreWeightDelivery: '50' })).toEqual({ scoreWeightDelivery: 'weights' });
    expect(performanceErrors({ ...draft, classBMin: '90' })).toEqual({ classBMin: 'classes' });
    expect(performanceErrors({ ...draft, minDeliveriesForScore: '2,5', otdLateDays: '45', autoWeightPct: 'x' })).toEqual({
      minDeliveriesForScore: 'invalid',
      otdLateDays: 'range',
      autoWeightPct: 'invalid',
    });
  });
});

describe('criteriile evaluării (A7 3.3)', () => {
  const rows = criterionDrafts([
    { id: 1, code: 'CERTIFICATES', name: 'Certificări', isRequired: true, hasExpiry: true, sortOrder: 1, isActive: true, usedCount: 3 },
    { id: 2, code: 'FLEXIBILITY', name: 'Flexibilitate', isRequired: true, hasExpiry: false, sortOrder: 4, isActive: true, usedCount: 0 },
  ]);

  it('rândul nou ia ordinea următoare, codul se trimite cu majuscule și Id-ul gol', () => {
    const added = { ...newCriterion(rows, 1), code: 'esg', name: ' Sustenabilitate ' };
    expect(added.sortOrder).toBe('5');
    expect(criteriaErrors([...rows, added])).toEqual({});
    expect(criteriaPayload([...rows, added])[2]).toEqual({
      id: null,
      code: 'ESG',
      name: 'Sustenabilitate',
      isRequired: true,
      hasExpiry: false,
      sortOrder: 5,
      isActive: true,
      usedCount: 0,
    });
  });

  it('codul repetat, numele gol, ordinea invalidă și lipsa unui criteriu activ sunt refuzate', () => {
    const dup = { ...newCriterion(rows, 2), code: 'flexibility', name: '', sortOrder: '1,5' };
    expect(criteriaErrors([...rows, dup])).toEqual({ 'n2.code': 'duplicate', 'n2.name': 'name', 'n2.sortOrder': 'sort' });
    expect(criteriaErrors(rows.map((r) => ({ ...r, isActive: false }))).list).toBe('noActive');
  });
});
