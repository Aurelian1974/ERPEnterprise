// Sume ca text invariant de pe server („1234.50”; UI-05, plan 5.1, E19): adunate exact, in bani (BigInt), fara number.

const CENTS = /^(-)?(\d+)(?:\.(\d{1,2}))?$/;

function toCents(value: string): bigint {
  const m = CENTS.exec(value.trim());
  if (m === null) {
    throw new Error(`Sumă invalidă: ${value}`);
  }
  const cents = BigInt(m[2] ?? '0') * 100n + BigInt((m[3] ?? '').padEnd(2, '0'));
  return m[1] === undefined ? cents : -cents;
}

/** Suma exacta a unor valori cu cel mult doua zecimale; null/undefined se sar. Rezultatul are mereu doua zecimale. */
export function sumAmounts(values: readonly (string | null | undefined)[]): string {
  const total = values.reduce<bigint>((s, v) => (v == null || v === '' ? s : s + toCents(v)), 0n);
  const negative = total < 0n;
  const abs = negative ? -total : total;
  return `${negative ? '-' : ''}${String(abs / 100n)}.${String(abs % 100n).padStart(2, '0')}`;
}

/** Cantitatea ca text invariant („2.5”) afisata romaneste („2,5”), fara number. */
export const quantityText = (value: string | null | undefined): string => (value == null ? '—' : value.replace('.', ','));

/** Textul de pe server pus intr-un camp de editare cu virgula zecimala („1234.5” -> „1234,5”). */
export const decimalText = (value: string): string => value.replace('.', ',');

/** Textul de pe server retrimis intr-o cerere care primeste inca numar (cererile trec la text intr-un punct separat; plan 5.1, E19). */
export const requestNumber = (value: string): number => Number(value);

export const requestNumberOrNull = (value: string | null | undefined): number | null => (value == null ? null : Number(value));

/** Numarul introdus sau calculat in interfata, ca text zecimal pentru o cerere (NET-25): cel mult sase zecimale, fara notatie stiintifica. */
export const decimalOf = (value: number): string => {
  const text = value.toFixed(6);
  return text.replace(/0+$/, '').replace(/\.$/, '');
};

export const decimalOrNull = (value: number | null | undefined): string | null => (value == null ? null : decimalOf(value));
