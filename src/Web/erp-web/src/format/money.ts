// Sume ca text invariant de pe server („1234.50”; UI-05, plan 5.1, E19): adunate exact, in bani (BigInt), fara number.

// Zerourile de dupa a doua zecimala („12.5000”, scala coloanei) nu schimba suma; alte cifre acolo sunt refuzate.
const CENTS = /^(-)?(\d+)(?:\.(\d{1,2})0*)?$/;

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
  return fromCents(values.reduce<bigint>((s, v) => (v == null || v === '' ? s : s + toCents(v)), 0n));
}

function fromCents(total: bigint): string {
  const negative = total < 0n;
  const abs = negative ? -total : total;
  return `${negative ? '-' : ''}${String(abs / 100n)}.${String(abs % 100n).padStart(2, '0')}`;
}

/** Suma cu semnul schimbat, exact („-12.50” -> „12.50”). */
export const negateAmount = (value: string): string => fromCents(-toCents(value));

/** Semnul unei sume: -1, 0 sau 1, fara number. */
export const amountSign = (value: string): -1 | 0 | 1 => {
  const cents = toCents(value);
  return cents > 0n ? 1 : cents < 0n ? -1 : 0;
};

/** Cea mai mica dintre doua sume, exact. */
export const minAmount = (a: string, b: string): string => (toCents(a) <= toCents(b) ? fromCents(toCents(a)) : fromCents(toCents(b)));

/** Cantitatea ca text invariant („2.5”) afisata romaneste („2,5”), fara number. */
export const quantityText = (value: string | null | undefined): string => (value == null ? '—' : value.replace('.', ','));

/** Textul de pe server pus intr-un camp de editare cu virgula zecimala („1234.5” -> „1234,5”). */
export const decimalText = (value: string): string => value.replace('.', ',');

/** Textul de pe server retrimis intr-o cerere care primeste inca numar (cererile trec la text intr-un punct separat; plan 5.1, E19). */
export const requestNumber = (value: string): number => Number(value);

export const requestNumberOrNull = (value: string | null | undefined): number | null => (value == null ? null : Number(value));

/** Coloanele sunt cel mult decimal(19,6): de la 10^13 in sus o valoare tastata nu incape nicaieri, deci e un camp gresit (ca PreviewLimits pe server). */
export const inputNumber = (value: number): number => (Math.abs(value) < 1e13 ? value : Number.NaN);

/** Numarul introdus sau calculat in interfata, ca text zecimal pentru o cerere (NET-25): cel mult sase zecimale, fara notatie stiintifica. */
export const decimalOf = (value: number): string => {
  const text = value.toFixed(6);
  return text.replace(/0+$/, '').replace(/\.$/, '');
};

export const decimalOrNull = (value: number | null | undefined): string | null => (value == null ? null : decimalOf(value));

// ---------- Adunari si scaderi exacte pe texte zecimale (R10): cantitati, preturi si sume cu oricate zecimale ----------
// Numai adunare, scadere si comparatie, care nu rotunjesc. Inmultirile, procentele si rotunjirile raman pe server (camp sau previzualizare).

const DECIMAL = /^(-)?(\d+|(?=\.\d))(?:\.(\d+))?$/;
// Atatea zecimale poate avea un decimal de pe server (un produs nerotunjit, de exemplu maximul cu toleranta): niciun raspuns nu e refuzat la randare.
const SCALE = 28;
/** Cate zecimale poate avea un text tastat; mai multe nu incap in nicio coloana. */
const TYPED_SCALE = 10;

/** Textul tastat e un numar zecimal intreg scris („2.5” sau „.5”, nu „2.” sau „2a”): se verifica inaintea adunarilor, care refuza cu exceptie un text gresit. */
export const isDecimalText = (value: string | null | undefined): value is string =>
  value != null && (DECIMAL.exec(value.trim())?.[3] ?? '').replace(/0+$/, '').length <= TYPED_SCALE && DECIMAL.test(value.trim());

function toUnits(value: string): bigint {
  const m = DECIMAL.exec(value.trim());
  const fraction = (m?.[3] ?? '').replace(/0+$/, '');
  if (m === null || fraction.length > SCALE) {
    throw new Error(`Număr zecimal invalid: ${value}`);
  }
  const units = BigInt((m[2] ?? '0') + fraction.padEnd(SCALE, '0'));
  return m[1] === undefined ? units : -units;
}

function fromUnits(units: bigint): string {
  const digits = String(units < 0n ? -units : units).padStart(SCALE + 1, '0');
  const fraction = digits.slice(-SCALE).replace(/0+$/, '');
  return `${units < 0n ? '-' : ''}${digits.slice(0, -SCALE)}${fraction === '' ? '' : `.${fraction}`}`;
}

type DecimalLike = string | null | undefined;
const unitsOf = (value: DecimalLike) => (value == null || value === '' ? 0n : toUnits(value));

/** Suma exacta, fara zerouri la coada; null/undefined se sar. */
export const addDecimals = (...values: readonly DecimalLike[]): string => fromUnits(values.reduce<bigint>((s, v) => s + unitsOf(v), 0n));

/** Primul minus toate celelalte, exact. */
export const subtractDecimals = (from: DecimalLike, ...values: readonly DecimalLike[]): string =>
  fromUnits(values.reduce<bigint>((s, v) => s - unitsOf(v), unitsOf(from)));

export const negateDecimal = (value: DecimalLike): string => fromUnits(-unitsOf(value));

export const absDecimal = (value: DecimalLike): string => fromUnits(unitsOf(value) < 0n ? -unitsOf(value) : unitsOf(value));

/** -1, 0 sau 1, dupa cum a e mai mic, egal sau mai mare decat b (implicit zero). */
export const compareDecimals = (a: DecimalLike, b: DecimalLike = '0'): -1 | 0 | 1 => {
  const difference = unitsOf(a) - unitsOf(b);
  return difference < 0n ? -1 : difference > 0n ? 1 : 0;
};

/** Cea mai mare dintre valori, exact; „0” pentru o lista goala sau numai cu valori negative. */
export const maxDecimal = (values: readonly DecimalLike[]): string => values.reduce<string>((m, v) => (compareDecimals(v, m) > 0 ? (v ?? m) : m), '0');

/** Latimea unei bare de grafic, 0–100: numai geometrie, nu un procent de afisat (procentele vin de la server). */
export const barWidth = (value: DecimalLike, max: DecimalLike): number => {
  const [v, m] = [unitsOf(value), unitsOf(max)];
  return v <= 0n || m <= 0n ? 0 : v >= m ? 100 : Number((v * 10_000n) / m) / 100;
};

/** Valoarea, dar cel putin zero (restul unei cantitati). */
export const positiveDecimal = (value: string): string => (compareDecimals(value) < 0 ? '0' : value);
