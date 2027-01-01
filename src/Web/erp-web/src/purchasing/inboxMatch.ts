import { isGtin } from '../items/barcodes';
import type { ItemPrefill } from '../items/ItemForm';
import type { ItemDetail, ItemLookups } from '../items/itemApi';
import { itemUomIds } from './catalogApi';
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

/** Valoarea comună a liniilor alese; `undefined` când diferă sau lipsește. */
function common<T>(lines: readonly InboxLine[], read: (line: InboxLine) => T | null): T | undefined {
  const [first, ...others] = lines.map(read);
  return first === undefined || first === null || others.some((value) => value !== first) ? undefined : first;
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

/** Centrul de cost și proiectul comune liniilor alese, aduse de regula care le-a potrivit: propuse și în regula nouă, altfel rescrierea ei le-ar șterge. */
export const commonTargets = (lines: readonly InboxLine[]) => ({
  costCenterId: common(lines, (l) => l.costCenterId) ?? null,
  costCenterCode: common(lines, (l) => l.costCenterCode) ?? null,
  projectId: common(lines, (l) => l.projectId) ?? null,
  projectCode: common(lines, (l) => l.projectCode) ?? null,
});

/** Unitățile noastre pentru unitatea liniilor alese: corespondența furnizorului (A1 3.5) trece înaintea codului UN/ECE; niciuna când liniile au unități diferite. */
function ourUnits(lines: readonly InboxLine[], { units }: ItemLookups): readonly number[] {
  const unece = common(lines, (l) => l.uneceCode);
  if (unece === undefined) return [];
  const mapped = lines[0]?.supplierUomId ?? null;
  return mapped === null ? units.filter((u) => u.uneceCode === unece).map((u) => u.id) : [mapped];
}

/** Unitățile de pe liniile alese, pentru mesaj: codul furnizorului și, când are o corespondență, unitatea noastră. */
export const unitNames = (lines: readonly InboxLine[], { units }: ItemLookups) =>
  [
    ...new Set(
      lines.map((l) => {
        const ours = units.find((u) => u.id === l.supplierUomId)?.code;
        return `${l.uneceCode ?? '—'}${ours === undefined ? '' : ` = ${ours}`}`;
      }),
    ),
  ].join(', ');

/** Categoriile la care procentul din XML e cota articolului; la taxare inversă, import sau furnizor neplătitor, 0% ține de operațiune. */
const ITEM_RATE_CATEGORIES: readonly string[] = ['S', 'Z', 'E'];

/** EAN-8 sau EAN-13 completat de furnizor cu zerouri la 14 cifre: codul se salvează cum e pe etichetă, altfel scanarea nu l-ar găsi. */
const labelCode = (gtin: string) => gtin.replace(/^(?:0{6}(?=\d{8}$)|0(?=\d{13}$))/, '');

/**
 * Fișa articolului nou, completată din liniile alese (R314): denumirea primei linii, iar cota în vigoare, setul de UM și codul de bare numai când sunt aceleași pe
 * toate. Dintre seturile cu aceeași unitate de bază se propune cel mai simplu; ce nu se poate afla din XML rămâne propunerea obișnuită a fișei. Codul de bare se
 * salvează pe unitatea de bază, deci se ia numai odată cu setul: altfel codul baxului ar ajunge pe bucată.
 */
export function itemPrefill(lines: readonly InboxLine[], lookups: ItemLookups, today: string): ItemPrefill {
  const name = lines[0]?.name.trim().slice(0, 250);
  const category = common(lines, (l) => l.vatCategory);
  const percent = common(lines, (l) => Number(l.vatRatePct));
  const rate = lookups.vatRates.find(
    (r) => ITEM_RATE_CATEGORIES.includes(r.category) && r.category === category && Number(r.percent) === percent && r.validTo === null && r.validFrom <= today,
  );
  const units = ourUnits(lines, lookups);
  const [set] = lookups.uomSets
    .filter((s) => s.isActive && s.lines.some((l) => l.isBase && units.includes(l.uomId)))
    .sort((a, b) => a.lines.length - b.lines.length);
  const gtin = common(lines, (l) => l.gtin?.trim() ?? null);
  return {
    ...(name === undefined ? {} : { name }),
    ...(rate === undefined ? {} : { defaultVatRateId: rate.id }),
    ...(set === undefined ? {} : { uomSetId: set.id }),
    ...(set === undefined || gtin === undefined || !isGtin(gtin) ? {} : { barcode: labelCode(gtin) }),
  };
}

/** Unitatea articolului care corespunde unității liniilor alese; `undefined` când articolul nu o are sau liniile au unități diferite. */
export function unitOfLines(lines: readonly InboxLine[], item: ItemDetail, lookups: ItemLookups): number | undefined {
  const units = ourUnits(lines, lookups);
  return itemUomIds(item, lookups.uomSets)?.find((id) => units.includes(id));
}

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
