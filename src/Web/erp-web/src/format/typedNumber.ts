import { t } from '../i18n';
import { inputNumber } from './money';

// Numerele scrise de utilizator, citite într-un singur fel în toate ecranele (R239). Valoarea pusă de ecran într-un câmp are virgulă
// zecimală (`decimalText`): textul de pe server („1500.000”) pus ca atare ar fi luat drept o scriere ambiguă.

const WITH_COMMA = /^-?(\d+|\d{1,3}(\.\d{3})+),\d+$/;
const WITH_POINT = /^-?\d+(\.\d+)?$/;
/** Punct urmat de exact trei cifre, fără virgulă: „1.500” poate fi 1500 sau 1,5. Cu partea întreagă 0 („0.125”) e numai zecimală. */
const AMBIGUOUS = /^-?(?!0+\.)\d+(\.\d{3})+$/;

const compact = (text: string) => text.replace(/\s/g, '');

/** Numărul scris de utilizator („1500,25”, „1.500,25”, „1 500”, „1.5”) ca text invariant; undefined dacă lipsește, e greșit sau ambiguu. */
export function typedDecimal(text: string): string | undefined {
  const value = compact(text);
  if (WITH_COMMA.test(value)) {
    return value.replace(/\./g, '').replace(',', '.');
  }
  return WITH_POINT.test(value) && !AMBIGUOUS.test(value) ? value : undefined;
}

/**
 * Ca `typedDecimal`, pentru o cerere. Textul care nu se poate citi pleacă între ghilimele, formă pe care niciun cititor de pe server nu o ia drept
 * număr, deci cererea e refuzată. Gol nu poate pleca: la un câmp opțional ar însemna „fără valoare” și ar șterge tăcut ce era salvat.
 */
export const decimalForApi = (text: string): string => typedDecimal(text) ?? (text.trim() === '' ? '' : `„${text.trim()}”`);

/** Ca `decimalForApi`, pentru un câmp opțional: gol = fără valoare. */
export const optionalDecimalForApi = (text: string): string | null => (text.trim() === '' ? null : decimalForApi(text));

/** Ca `typedDecimal`, ca număr pentru verificările din ecran; NaN dacă nu se poate citi sau nu încape în nicio coloană. */
export const typedNumber = (text: string): number => inputNumber(Number(typedDecimal(text) ?? Number.NaN));

/** Cantitate sau preț scris de utilizator: nenegativ, cel mult 13 cifre întregi și 6 zecimale (decimal(19,6)). */
export const isQuantity = (text: string): boolean => /^\d{1,13}(\.\d{1,6})?$/.test(typedDecimal(text) ?? '');

/** Sumă scrisă de utilizator: nenegativă, cu cel mult două zecimale. */
export const isMoney = (text: string, digits = 15): boolean => new RegExp(`^\\d{1,${String(digits)}}(\\.\\d{1,2})?$`).test(typedDecimal(text) ?? '');

/** Mesajul pentru o scriere ambiguă, cu ambele scrieri clare; undefined dacă textul nu e ambiguu. */
export function ambiguousNumberMessage(text: string): string | undefined {
  const value = compact(text);
  if (!AMBIGUOUS.test(value)) {
    return undefined;
  }
  const whole = value.replace(/\./g, '');
  const [first = '', ...groups] = value.split('.');
  const fraction = (groups[0] ?? '').replace(/0+$/, '');
  const decimal = groups.length > 1 ? undefined : fraction === '' ? first : `${first},${fraction}`;
  return decimal === undefined ? t('number.grouped', { typed: value, whole }) : t('number.ambiguous', { typed: value, whole, decimal });
}

/** Eroarea unui câmp numeric din schema unui formular: scrierea ambiguă își arată variantele, restul primește textul câmpului. */
export const typedNumberError =
  (otherwise: string) =>
  (issue: { readonly input?: unknown }): string =>
    (typeof issue.input === 'string' ? ambiguousNumberMessage(issue.input) : undefined) ?? otherwise;
