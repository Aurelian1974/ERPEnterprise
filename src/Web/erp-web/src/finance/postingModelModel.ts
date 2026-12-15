import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

export type LineInput = components['schemas']['PostingModelLineInput'];

/** Componentele uzuale ale contractului de contare (C2 3.1), propuse in editorul de linii; evenimentul poate trimite si altele. */
export const commonComponents = ['Amount', 'Total', 'Net', 'Vat', 'Base', 'Difference', 'Debit', 'Credit', 'Payable', 'Receivable'] as const;

/** O linie noua de model: componenta suma, cont fix, toate dimensiunile, grupare pe cont si dimensiuni. */
export function newLine(side: 1 | 2): LineInput {
  return {
    component: 'Amount',
    filterVatCategory: null,
    filterOperationTypeCode: null,
    side,
    sign: 1,
    accountKey: 'Fixed',
    defaultAccountCode: null,
    copyDimensions: 63,
    groupBy: 1,
    descriptionTemplate: '{DocumentNumber}',
  };
}

/** Liniile unei variante noi pornesc de la varianta aleasa (copie), altfel de la o pereche debit / credit. */
export function startingLines(from: readonly LineInput[] | undefined): LineInput[] {
  return from !== undefined && from.length > 0 ? from.map((l) => ({ ...l })) : [newLine(1), newLine(2)];
}

/** Prima problema a liniilor, verificata inainte de trimitere (serverul verifica la fel si conturile). */
export function linesProblem(lines: readonly LineInput[]): TextKey | undefined {
  if (lines.length === 0) return 'models.problem.noLines';
  if (lines.some((l) => l.component.trim() === '' || l.accountKey.trim() === '')) return 'models.problem.incomplete';
  if (lines.some((l) => l.accountKey === 'Fixed' && (l.defaultAccountCode ?? '').trim() === '')) return 'models.problem.fixedAccount';
  if (!lines.some((l) => l.side === 1) || !lines.some((l) => l.side === 2)) return 'models.problem.oneSide';
  return undefined;
}

/** Liniile curatate pentru API: texte fara spatii la capete, contul implicit gol = null. */
export function cleanLines(lines: readonly LineInput[]): LineInput[] {
  return lines.map((l) => {
    const account = (l.defaultAccountCode ?? '').trim();
    return { ...l, component: l.component.trim(), defaultAccountCode: account === '' ? null : account };
  });
}

/** Data de azi (locala) ca aaaa-ll-zz. */
export function todayIso(now = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${String(now.getFullYear())}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

/** Textul optional al unui camp: gol = null. */
export function optional(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === '' ? null : trimmed;
}

/** O versiune de varianta, cat ii trebuie istoricului: Id-ul, versiunea pe care o inlocuieste si perioada. */
export interface VariantVersion {
  readonly id: number;
  readonly previousVariantId?: number | null;
  readonly validFrom: string;
  readonly validTo: string | null;
}

/**
 * Istoricul versiunilor unei variante (C2 3.2 „Versiuni”), de la cea mai veche la cea mai noua: urca pe PreviousVariantId pana la prima
 * versiune, apoi coboara pe versiunile care o inlocuiesc. O varianta fara versiuni are istoricul format doar din ea.
 */
export function versionChain<T extends VariantVersion>(variants: readonly T[], id: number): T[] {
  const byId = new Map(variants.map((v) => [v.id, v]));
  let first = byId.get(id);
  const seen = new Set<number>();
  while (first?.previousVariantId != null && byId.has(first.previousVariantId) && !seen.has(first.id)) {
    seen.add(first.id);
    first = byId.get(first.previousVariantId);
  }
  const chain: T[] = [];
  for (let v = first; v !== undefined && !chain.includes(v); v = variants.find((x) => x.previousVariantId === v?.id)) {
    chain.push(v);
  }
  return chain;
}
