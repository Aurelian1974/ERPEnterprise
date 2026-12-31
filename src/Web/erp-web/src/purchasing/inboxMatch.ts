import type { InboxLine } from './invoicesApi';

/** Articolul ales sau propus la potrivirea liniilor din inbox; `itemId` e articolul din care se iau unitățile de măsură. */
export interface PickedItem {
  readonly id: number;
  readonly label: string;
  readonly itemId?: number | undefined;
}

/** Articolul pe care sunt deja toate liniile alese: de confirmat sau de corectat; liniile pe articole diferite nu propun nimic. */
export function commonProposal(lines: readonly InboxLine[]): PickedItem | undefined {
  const [first] = lines;
  if (first === undefined || first.itemVariantId === null || lines.some((l) => l.itemVariantId !== first.itemVariantId)) return undefined;
  return {
    id: first.itemVariantId,
    label: `${first.variantCode ?? ''} · ${first.variantName ?? ''}`,
    itemId: first.itemId ?? undefined,
  };
}

/**
 * UM-ul propus pentru articolul ales: cel în care sunt deja potrivite cu el liniile alese. `mixed` = liniile sunt în unități diferite (codul de unitate al furnizorului sau
 * UM-ul potrivit), deci un singur UM le-ar schimba cantitatea; `undefined` = nu se știe, rămâne UM-ul de bază al articolului.
 */
export function commonUom(lines: readonly InboxLine[], variantId: number): number | 'mixed' | undefined {
  const matched = lines.filter((l) => l.itemVariantId === variantId && l.uomId !== null);
  const units = new Set(matched.map((l) => l.uomId));
  if (units.size > 1) return 'mixed';
  const [unit] = units;
  if (matched.length < lines.length && new Set(lines.map((l) => l.uneceCode)).size > 1) return 'mixed';
  return unit ?? undefined;
}

/** Unitățile furnizorului de pe liniile alese. UM-ul ales de om ține cât nu vine o linie în altă unitate, oricum ar fi ea potrivită deja. */
export const lineUnits = (lines: readonly InboxLine[]): readonly string[] => lines.map((l) => l.uneceCode ?? '');

const common = <T>(values: readonly T[]): T | undefined => (new Set(values).size === 1 ? values[0] : undefined);

/** Centrul de cost și proiectul comune liniilor alese, aduse de regula care le-a potrivit: propuse și în regula nouă, altfel rescrierea ei le-ar șterge. */
export const commonTargets = (lines: readonly InboxLine[]) => ({
  costCenterId: common(lines.map((l) => l.costCenterId)) ?? null,
  costCenterCode: common(lines.map((l) => l.costCenterCode)) ?? null,
  projectId: common(lines.map((l) => l.projectId)) ?? null,
  projectCode: common(lines.map((l) => l.projectCode)) ?? null,
});

/** Lungimea tiparului unei reguli pe denumire (purch.SupplierItemMatchRule.Pattern). */
export const PATTERN_LENGTH = 300;

/**
 * Tiparul propus pentru regula pe denumire: cuvintele cu care încep toate denumirile alese, până la primul care are cifre (luna, contractul), urmate
 * de orice text. Fără un început comun, tiparul rămâne de scris.
 */
export function suggestPattern(names: readonly string[]): string {
  const [first = [], ...others] = names.map((name) => name.trim().split(/\s+/));
  const lower = (word: string | undefined) => word?.toLocaleLowerCase('ro');
  const end = first.findIndex((word, i) => /[\d*]/.test(word) || others.some((words) => lower(words[i]) !== lower(word)));
  const words = end < 0 ? first : first.slice(0, end);
  return words.join('') === '' ? '' : `${words.join(' ').slice(0, PATTERN_LENGTH - 1)}*`;
}
