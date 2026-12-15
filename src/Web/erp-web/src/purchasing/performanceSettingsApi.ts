import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { decimalOf } from '../format/money';
import { decimalText, parseDecimal } from './purchasingApi';

export type PerformanceSettings = components['schemas']['PerformanceSettingsDto'];
export type SavePerformanceSettingsBody = components['schemas']['SavePerformanceSettings'];
export type EvaluationCriterion = components['schemas']['EvaluationCriterionDefDto'];

export const performanceSettingsKeys = {
  settings: ['purchasing', 'performance-settings'] as const,
  criteria: ['purchasing', 'evaluation-criteria'] as const,
};

/** Configurare › Achiziții › Performanță (02.04, A7 3.3, 3.6): ponderile scorului, clasele, fereastra livrărilor, evaluarea și criteriile manuale. */
export function usePerformanceSettings() {
  return useQuery({
    queryKey: performanceSettingsKeys.settings,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/performance-settings', { signal })),
  });
}

export function useEvaluationCriteria() {
  return useQuery({
    queryKey: performanceSettingsKeys.criteria,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/evaluation-criteria', { signal })),
  });
}

export const performanceSettingsApi = {
  save: async (body: SavePerformanceSettingsBody) => unwrap(await api.PUT('/api/purchasing/performance-settings', { body })),
  saveCriteria: async (criteria: readonly EvaluationCriterion[]) =>
    unwrap(await api.PUT('/api/purchasing/evaluation-criteria', { body: { criteria: [...criteria] } })),
};

export const WEIGHT_KEYS = ['scoreWeightDelivery', 'scoreWeightQuality', 'scoreWeightPrice', 'scoreWeightInvoicing', 'scoreWeightResponsiveness'] as const;

/** Câmpurile numerice, cu limitele serverului (usp_PerformanceSettings_Save) și dacă sunt întregi. */
export const PERFORMANCE_LIMITS = {
  otdEarlyDays: [0, 30, true],
  otdLateDays: [0, 30, true],
  completeTolerancePct: [0, 100, false],
  scoreWeightDelivery: [0, 100, true],
  scoreWeightQuality: [0, 100, true],
  scoreWeightPrice: [0, 100, true],
  scoreWeightInvoicing: [0, 100, true],
  scoreWeightResponsiveness: [0, 100, true],
  classAMin: [0, 100, false],
  classBMin: [0, 100, false],
  minDeliveriesForScore: [1, 1000, true],
  leadTimeProposalDays: [0, 365, false],
  evaluationFrequencyMonths: [1, 60, true],
  evaluationMinSpendRon: [0, Number.MAX_SAFE_INTEGER, false],
  autoWeightPct: [0, 100, true],
  singleSourceSharePct: [0, 100, false],
} as const;
export type PerformanceNumberKey = keyof typeof PERFORMANCE_LIMITS;

export type PerformanceDraft = Record<PerformanceNumberKey, string> & { readonly buyerDataScope: number; readonly rowVersion: string };
export type PerformanceProblem = 'invalid' | 'range' | 'weights' | 'classes';
export type PerformanceErrors = Partial<Record<PerformanceNumberKey, PerformanceProblem>>;

const NUMBER_KEYS = Object.keys(PERFORMANCE_LIMITS) as PerformanceNumberKey[];

export function performanceDraft(s: PerformanceSettings): PerformanceDraft {
  const numbers = Object.fromEntries(NUMBER_KEYS.map((k) => [k, decimalText(s[k])])) as Record<PerformanceNumberKey, string>;
  return { ...numbers, buyerDataScope: s.buyerDataScope, rowVersion: s.rowVersion };
}

/** Erorile de câmp înainte de trimitere: intervalele, ponderile care dau 100 (pe prima pondere) și clasa B sub clasa A (pe clasa B). */
export function performanceErrors(d: PerformanceDraft): PerformanceErrors {
  const errors: PerformanceErrors = {};
  for (const key of NUMBER_KEYS) {
    const [min, max, integer] = PERFORMANCE_LIMITS[key];
    const value = parseDecimal(d[key]);
    if (Number.isNaN(value) || (integer && !Number.isInteger(value))) errors[key] = 'invalid';
    else if (value < min || value > max) errors[key] = 'range';
  }
  if (WEIGHT_KEYS.every((k) => errors[k] === undefined) && WEIGHT_KEYS.reduce((sum, k) => sum + parseDecimal(d[k]), 0) !== 100)
    errors.scoreWeightDelivery = 'weights';
  if (errors.classAMin === undefined && errors.classBMin === undefined && parseDecimal(d.classBMin) >= parseDecimal(d.classAMin)) errors.classBMin = 'classes';
  return errors;
}

export function performancePayload(d: PerformanceDraft): SavePerformanceSettingsBody {
  const numbers = Object.fromEntries(NUMBER_KEYS.map((k) => [k, PERFORMANCE_LIMITS[k][2] ? parseDecimal(d[k]) : decimalOf(parseDecimal(d[k]))])) as Pick<
    SavePerformanceSettingsBody,
    PerformanceNumberKey
  >;
  return { ...numbers, buyerDataScope: d.buyerDataScope, rowVersion: d.rowVersion };
}

/** Un rând din lista criteriilor; key e local (rândurile noi n-au încă Id). */
export interface CriterionDraft {
  readonly key: string;
  readonly id: number | null;
  readonly code: string;
  readonly name: string;
  readonly isRequired: boolean;
  readonly hasExpiry: boolean;
  readonly sortOrder: string;
  readonly isActive: boolean;
  readonly usedCount: number;
}

export const criterionDrafts = (rows: readonly EvaluationCriterion[]): CriterionDraft[] =>
  rows.map((c) => ({
    key: `c${String(c.id)}`,
    id: c.id,
    code: c.code,
    name: c.name,
    isRequired: c.isRequired,
    hasExpiry: c.hasExpiry,
    sortOrder: String(c.sortOrder),
    isActive: c.isActive,
    usedCount: c.usedCount ?? 0,
  }));

export const newCriterion = (rows: readonly CriterionDraft[], seq: number): CriterionDraft => ({
  key: `n${String(seq)}`,
  id: null,
  code: '',
  name: '',
  isRequired: true,
  hasExpiry: false,
  sortOrder: String(rows.reduce((max, r) => Math.max(max, Number.isInteger(parseDecimal(r.sortOrder)) ? parseDecimal(r.sortOrder) : 0), 0) + 1),
  isActive: true,
  usedCount: 0,
});

export type CriteriaErrors = Record<string, 'code' | 'name' | 'sort' | 'duplicate' | 'noActive'>;

/** Erorile listei, cu cheia `<key>.<câmp>`; „noActive” pe cheia `list`. */
export function criteriaErrors(rows: readonly CriterionDraft[]): CriteriaErrors {
  const errors: CriteriaErrors = {};
  const seen = new Set<string>();
  for (const r of rows) {
    const code = r.code.trim().toUpperCase();
    if (!/^[A-Z0-9_]{1,30}$/.test(code)) errors[`${r.key}.code`] = 'code';
    else if (seen.has(code)) errors[`${r.key}.code`] = 'duplicate';
    seen.add(code);
    if (r.name.trim() === '' || r.name.trim().length > 200) errors[`${r.key}.name`] = 'name';
    const sort = parseDecimal(r.sortOrder);
    if (!Number.isInteger(sort) || sort > 32767) errors[`${r.key}.sortOrder`] = 'sort';
  }
  if (!rows.some((r) => r.isActive)) errors.list = 'noActive';
  return errors;
}

export const criteriaPayload = (rows: readonly CriterionDraft[]): EvaluationCriterion[] =>
  rows.map((r) => ({
    id: r.id,
    code: r.code.trim().toUpperCase(),
    name: r.name.trim(),
    isRequired: r.isRequired,
    hasExpiry: r.hasExpiry,
    sortOrder: parseDecimal(r.sortOrder),
    isActive: r.isActive,
    usedCount: 0,
  }));
