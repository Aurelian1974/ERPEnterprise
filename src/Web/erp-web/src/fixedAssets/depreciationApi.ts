import { decimalOf, decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';
import { typedDecimal } from '../format/typedNumber';

// Mijloace fixe › amortizarea (02.15 M3): planul fisei pe regimuri (m3-02). Sumele vin ca text de pe server; interfata nu calculeaza sume (UI-05).

export type AssetDepreciationPlan = components['schemas']['AssetDepreciationPlanDto'];
export type DepreciationScheduleRow = components['schemas']['DepreciationScheduleRowDto'];

export type UsageReadingRow = components['schemas']['UsageReadingRowDto'];
export type UsageReadingInput = components['schemas']['UsageReadingInput'];

export const depreciationKeys = {
  plan: (assetId: number) => ['fixed-assets', 'assets', 'depreciation-plan', assetId] as const,
  readings: (periodMonth: string) => ['fixed-assets', 'usage-readings', periodMonth] as const,
};

export function useDepreciationPlan(assetId: number) {
  return useQuery({
    queryKey: depreciationKeys.plan(assetId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/assets/{id}/depreciation-plan', { params: { path: { id: assetId } }, signal })),
  });
}

/** O luna a planului cu randurile regimurilor (BOOK, TAX, IFRS) pe coloane. */
export interface PlanMonth {
  readonly periodMonth: string;
  readonly books: ReadonlyMap<string, DepreciationScheduleRow>;
}

/** Ordinea regimurilor pe coloane: contabil, fiscal, IFRS, apoi altele. */
export function bookOrder(codes: Iterable<string>): string[] {
  const rank = (code: string) => ['BOOK', 'TAX', 'IFRS'].indexOf(code) + 1 || 9;
  return [...new Set(codes)].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b));
}

/** Lunile planului in ordine, cu regimurile fiecarei luni. */
export function planMonths(rows: readonly DepreciationScheduleRow[]): PlanMonth[] {
  const months = new Map<string, Map<string, DepreciationScheduleRow>>();
  for (const row of rows) {
    const books = months.get(row.periodMonth) ?? new Map<string, DepreciationScheduleRow>();
    books.set(row.bookCode, row);
    months.set(row.periodMonth, books);
  }
  return [...months.entries()].sort(([a], [b]) => a.localeCompare(b)).map(([periodMonth, books]) => ({ periodMonth, books }));
}

/** Anul de functionare al unei luni a planului (12 luni de la inceputul amortizarii, M1 3.6). */
export const operatingYear = (monthNo: number) => Math.floor((monthNo - 1) / 12) + 1;

const MONTHS = ['ian', 'feb', 'mar', 'apr', 'mai', 'iun', 'iul', 'aug', 'sep', 'oct', 'nov', 'dec'];

/** Luna planului ca „dec 2026” (din „2026-12-01”). */
export function monthLabel(periodMonth: string): string {
  const [year, month] = periodMonth.split('-');
  return `${MONTHS[Number(month) - 1] ?? month ?? ''} ${year ?? ''}`.trim();
}

/** Documentul care a produs versiunea planului; null = completarea planurilor lipsa. */
export function sourceKey(documentType: string | null | undefined): TextKey {
  switch (documentType) {
    case 'FixedAssets.AssetCommissioning':
      return 'fa.plan.source.commissioning';
    case 'FixedAssets.AssetIntake':
      return 'fa.plan.source.intake';
    case 'FixedAssets.AssetValueChange':
      return 'fa.plan.source.valueChange';
    case 'FixedAssets.AssetConservation':
      return 'fa.plan.source.conservation';
    case null:
    case undefined:
      return 'fa.plan.source.completed';
    default:
      return 'fa.plan.source.other';
  }
}

/** Textul fazei metodei (DepreciationPhase pe server): 1 liniar, 2 degresiv, 3 primul an (accelerat), 4 fara faza. */
export function phaseKey(phase: number): TextKey {
  return phase === 2 ? 'fa.plan.phase.degressive' : phase === 3 ? 'fa.plan.phase.firstYear' : phase === 4 ? 'fa.plan.phase.none' : 'fa.plan.phase.linear';
}

/** Fisele pe unitati produse ale lunii (m3-04); la schimbarea lunii ramane tabelul anterior pana vin datele (UI-12). */
export function useUsageReadings(periodMonth: string) {
  return useQuery({
    queryKey: depreciationKeys.readings(periodMonth),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/usage-readings', { params: { query: { periodMonth } }, signal })),
    placeholderData: keepPreviousData,
  });
}

/** Salveaza citirile (1 manual, 2 import); intoarce numarul fiselor atinse. */
export async function saveUsageReadings(readings: UsageReadingInput[], source: 1 | 2): Promise<number> {
  return unwrap(await api.POST('/api/fixed-assets/usage-readings', { body: { readings, source } }));
}

/** Prima zi a lunii anterioare celei date (luna citirilor implicite: amortizarea se calculeaza dupa sfarsitul lunii). */
export function previousMonth(todayIso: string): string {
  const [year, month] = todayIso.split('-').map(Number);
  const y = month === 1 ? (year ?? 0) - 1 : (year ?? 0);
  const m = month === 1 ? 12 : (month ?? 1) - 1;
  return `${String(y)}-${String(m).padStart(2, '0')}-01`;
}

/** Unitatile introduse („412”, „412,5”); undefined daca textul nu e un numar pozitiv sau e ambiguu. */
export function unitsOf(text: string): number | undefined {
  const value = typedDecimal(text);
  return value !== undefined && /^\d+(\.\d{1,4})?$/.test(value) ? Number(value) : undefined;
}

/** Luna din CSV: „2026-11”, „2026-11-01” sau „11.2026” → „2026-11-01”; undefined altfel. */
export function monthOf(text: string): string | undefined {
  const value = text.trim();
  const iso = /^(\d{4})-(\d{2})(-01)?$/.exec(value);
  const ro = /^(\d{1,2})\.(\d{4})$/.exec(value);
  const [year, month] = iso !== null ? [iso[1], iso[2]] : ro !== null ? [ro[2], ro[1]?.padStart(2, '0')] : [undefined, undefined];
  return year !== undefined && month !== undefined && Number(month) >= 1 && Number(month) <= 12 ? `${year}-${month}-01` : undefined;
}

/** Rezultatul citirii fisierului CSV: citirile valide, cu randul din fisier al fiecareia, si randurile respinse (numarul randului din fisier). */
export interface ParsedReadings {
  readonly readings: UsageReadingInput[];
  readonly fileRows: number[];
  readonly rejected: number[];
}

/**
 * Importul CSV din m3-04: coloanele numarul de inventar, luna, unitatile si contorul (optional), separate prin „;” sau tab (virgula ramane zecimala);
 * primul rand se sare daca e antet.
 */
export function parseReadingsCsv(text: string): ParsedReadings {
  const readings: UsageReadingInput[] = [];
  const fileRows: number[] = [];
  const rejected: number[] = [];
  text.split(/\r?\n/).forEach((line, index) => {
    if (line.trim() === '') {
      return;
    }
    const cells = line.split(/[;\t]/).map((c) => c.trim().replace(/^"|"$/g, ''));
    const month = monthOf(cells[1] ?? '');
    const units = unitsOf(cells[2] ?? '');
    const meter = (cells[3] ?? '') === '' ? null : unitsOf(cells[3] ?? '');
    if ((cells[0] ?? '') === '' || month === undefined || units === undefined || meter === undefined) {
      if (index > 0) {
        rejected.push(index + 1);
      }
      return;
    }
    readings.push({ assetId: null, inventoryNumber: cells[0] ?? null, periodMonth: month, units: decimalOf(units), meterValue: decimalOrNull(meter) });
    fileRows.push(index + 1);
  });
  return { readings, fileRows, rejected };
}

// Fisa de amortizare lunara AML (02.15 M3 3.2, macheta m3-01): lista lunilor, documentul, simularea si actiunile.

export type DepreciationRun = components['schemas']['DepreciationRunDto'];
export type DepreciationRunListItem = components['schemas']['DepreciationRunListItemDto'];

export const runKeys = {
  all: ['fixed-assets', 'depreciation-runs'] as const,
  list: (year: number) => ['fixed-assets', 'depreciation-runs', 'list', year] as const,
  one: (id: number) => ['fixed-assets', 'depreciation-runs', 'one', id] as const,
  simulation: (periodMonth: string) => ['fixed-assets', 'depreciation-runs', 'simulate', periodMonth] as const,
};

/** Starea documentului AML: 0 simulare, 1 ciorna, 3 validat, 8 stornat, 9 anulat. */
export function runStatusKey(status: number): TextKey {
  switch (status) {
    case 1:
      return 'fa.run.status.draft';
    case 3:
      return 'fa.run.status.validated';
    case 8:
      return 'fa.run.status.reversed';
    case 9:
      return 'fa.run.status.cancelled';
    default:
      return 'fa.run.status.simulation';
  }
}

/** Felul exceptiei din fisa (fa.DepreciationRunException.Kind). */
export function exceptionKey(kind: string): TextKey {
  switch (kind) {
    case 'NO_COMMISSIONING':
      return 'fa.run.exception.noCommissioning';
    case 'NO_READING':
      return 'fa.run.exception.noReading';
    case 'COST_CENTER_MISSING':
      return 'fa.run.exception.costCenter';
    case 'SUSPENDED':
      return 'fa.run.exception.suspended';
    case 'FULLY_DEPRECIATED':
      return 'fa.run.exception.fullyDepreciated';
    default:
      return 'fa.run.exception.other';
  }
}

/** Documentul activ al lunii (ciorna sau validat), din lista anului; undefined daca luna nu are unul. */
export function activeRun(runs: readonly DepreciationRunListItem[], periodMonth: string): DepreciationRunListItem | undefined {
  return runs.find((r) => r.periodMonth === periodMonth && (r.status === 1 || r.status === 3));
}

export function useDepreciationRuns(year: number) {
  return useQuery({
    queryKey: runKeys.list(year),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/depreciation-runs', { params: { query: { year } }, signal })),
    placeholderData: keepPreviousData,
  });
}

export function useDepreciationRun(id: number | undefined) {
  return useQuery({
    queryKey: runKeys.one(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/depreciation-runs/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });
}

/** Simularea lunii fara document (nimic scris). */
export function useDepreciationSimulation(periodMonth: string, enabled: boolean) {
  return useQuery({
    queryKey: runKeys.simulation(periodMonth),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/depreciation-runs/simulate', { params: { query: { periodMonth } }, signal })),
    enabled,
    placeholderData: keepPreviousData,
  });
}

export const runApi = {
  generate: async (periodMonth: string) => unwrap(await api.POST('/api/fixed-assets/depreciation-runs', { body: { periodMonth } })),
  validate: async (id: number, rowVersion: string) =>
    unwrap(await api.POST('/api/fixed-assets/depreciation-runs/{id}/validate', { params: { path: { id } }, body: { id, rowVersion } })),
  reverse: async (id: number, rowVersion: string, reason: string) =>
    unwrap(await api.POST('/api/fixed-assets/depreciation-runs/{id}/reverse', { params: { path: { id } }, body: { id, reason, rowVersion } })),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(await api.POST('/api/fixed-assets/depreciation-runs/{id}/cancel', { params: { path: { id } }, body: { id, rowVersion } })),
};

// Proiectia amortizarii (M3.8, macheta m3-05): calculul e pe server (planurile curente si investitiile in curs cu data PIF estimata); ecranul doar aseaza.
export type DepreciationForecast = components['schemas']['DepreciationForecastDto'];
export type ForecastYear = components['schemas']['ForecastYearDto'];
export type ForecastConstruction = components['schemas']['ForecastConstructionDto'];

export interface ForecastFilter {
  readonly fromMonth: string;
  readonly years: number;
  readonly bookCode: string;
  readonly includeConstructions: boolean;
}

export const forecastKeys = {
  all: ['fixed-assets', 'depreciation-forecast'] as const,
  one: (f: ForecastFilter) => ['fixed-assets', 'depreciation-forecast', f.fromMonth, f.years, f.bookCode, f.includeConstructions] as const,
};

export function useDepreciationForecast(filter: ForecastFilter) {
  return useQuery({
    queryKey: forecastKeys.one(filter),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/depreciation-forecast', { params: { query: { ...filter } }, signal })),
    placeholderData: keepPreviousData,
  });
}

export const forecastApi = {
  setEstimatedCommissioning: async (id: number, estimatedCommissioningDate: string | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/constructions/{id}/estimated-commissioning', {
        params: { path: { id } },
        body: { id, estimatedCommissioningDate },
      }),
    ),
};

/** Ianuarie urmator: implicitul ecranului (anii calendaristici din macheta). */
export function nextJanuary(todayIsoDate: string): string {
  return `${Number(todayIsoDate.slice(0, 4)) + 1}-01-01`;
}

/** Eticheta unui an al proiectiei: anul calendaristic cand incepe in ianuarie, altfel intervalul „12.2026–11.2027”. */
export function forecastYearLabel(year: Pick<ForecastYear, 'start' | 'end'>): string {
  const mm = (iso: string) => `${iso.slice(5, 7)}.${iso.slice(0, 4)}`;
  return year.start.slice(5, 7) === '01' ? year.start.slice(0, 4) : `${mm(year.start)}–${mm(year.end)}`;
}

/** Grupele ca randuri, cu suma pe fiecare an al proiectiei (lipsa = „0.00”); fara calcule, doar asezare. */
export function forecastGroupRows(
  forecast: Pick<DepreciationForecast, 'groups' | 'years'>,
): { readonly id: number; readonly code: string; readonly name: string; readonly amounts: readonly string[] }[] {
  const rows = new Map<number, { id: number; code: string; name: string; amounts: string[] }>();
  for (const g of forecast.groups) {
    let row = rows.get(g.assetGroupId);
    if (row === undefined) {
      row = { id: g.assetGroupId, code: g.code, name: g.name, amounts: forecast.years.map(() => '0.00') };
      rows.set(g.assetGroupId, row);
    }
    const index = forecast.years.findIndex((y) => y.year === g.year);
    if (index >= 0) {
      row.amounts[index] = g.amount;
    }
  }
  return [...rows.values()];
}

// Contabil vs fiscal (M3.7, macheta m3-03): amortizarea contabila, fiscala si partea deductibila pe an, calculate pe server (plafonul lunar pe bun).
export type TaxDepreciationDifferences = components['schemas']['TaxDepreciationDifferencesDto'];

export const taxDepreciationKeys = {
  all: ['fixed-assets', 'tax-depreciation'] as const,
  year: (year: number) => ['fixed-assets', 'tax-depreciation', year] as const,
};

export function useTaxDepreciation(year: number) {
  return useQuery({
    queryKey: taxDepreciationKeys.year(year),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/tax-depreciation', { params: { query: { year } }, signal })),
    placeholderData: keepPreviousData,
  });
}

/** Anii oferiti in ecran: anul curent si cei patru anteriori, cel mai recent primul. */
export function taxYears(todayIsoDate: string): number[] {
  const year = Number(todayIsoDate.slice(0, 4));
  return [year, year - 1, year - 2, year - 3, year - 4];
}
