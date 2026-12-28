import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { z } from 'zod';
import { ApiError } from '../api/problem';
import { t } from '../i18n';
import { isMoney, optionalDecimalForApi, typedNumberError } from '../format/typedNumber';

/**
 * Erorile 400 pe camp de la server ajung la campurile formularului (UI-10); restul (403, 409) devin mesajul de sus.
 * Intoarce mesajul pentru banner, daca exista.
 */
export function applyServerErrors<T extends FieldValues>(error: unknown, setError: UseFormSetError<T>, fields: readonly string[]): string | undefined {
  if (!(error instanceof ApiError)) {
    return t('app.loadError');
  }
  // Localitatea din Romania negasita in SIRUTA (D5, N1.9): mesajul sta pe campul localitate al formularului de adresa.
  if (error.code === 'CORE_CITY_REQUIRED' && fields.includes('city')) {
    setError('city' as Path<T>, { type: 'server', message: error.message });
    return undefined;
  }
  // Erorile fara camp in formular (ex. „lines[0].factorToBase”) ajung in banner cu textul lor, nu doar titlul generic.
  const unmatched: string[] = [];
  for (const [field, messages] of Object.entries(error.fieldErrors)) {
    if (fields.includes(field)) {
      setError(field as Path<T>, { type: 'server', message: messages.join(' ') });
    } else {
      unmatched.push(...messages);
    }
  }
  if (Object.keys(error.fieldErrors).length === 0) {
    return error.message;
  }
  return unmatched.length === 0 ? undefined : [...new Set(unmatched)].join(' · ');
}

/** Câmpul golit la loc revine la felul lui de gol (null, nu „”), altfel formularul ar rămâne modificat fără nicio schimbare. */
export const emptyLike = (text: string, initial: unknown): string | null => (text === '' && initial === null ? null : text);

/** Alegerea multiplă cu aceleași valori ca la citire revine la ordinea lor: scoasă și aleasă la loc, o valoare nu e o modificare. */
export const choiceLike = (chosen: readonly string[], initial: unknown): readonly string[] =>
  Array.isArray(initial) && initial.length === chosen.length && chosen.every((v) => initial.includes(v)) ? (initial as readonly string[]) : chosen;

export const required = z.string().trim().min(1, t('common.required'));
export const optionalText = z
  .string()
  .trim()
  .nullable()
  .transform((v) => (v === null || v === '' ? null : v));
export const optionalPhone = optionalText.refine((v) => v === null || /^\+?[0-9][0-9 .()/-]{5,28}$/.test(v), t('validation.phone'));
/**
 * Numai adresa, fără nume în față („Ion <ion@exemplu.ro>”) și fără separatorul rămas la lipire („ion@exemplu.ro;”): la ea pleacă emailurile, iar serverul
 * (`EmailAddresses.IsValid`) refuză orice altceva. Lista „de pe server” din forms.test.ts e aceeași cu cea din `EmailAddressesTests`. Ecranul e mai strict: cere un punct în domeniu și
 * refuză punctul de la capăt, ghilimelele („"ion"@exemplu.ro”) și adresa IP („ion@[10.0.0.1]”), pe care serverul le-ar primi.
 */
export const isEmailAddress = (text: string, maxLength = 254) =>
  text.length <= maxLength && /^[^\s@<>()[\]\\,;:".]+(\.[^\s@<>()[\]\\,;:".]+)*@[^\s@<>()[\]\\,;:".]+(\.[^\s@<>()[\]\\,;:".]+)+$/.test(text);
export const optionalEmail = optionalText.refine((v) => v === null || isEmailAddress(v), t('validation.email'));
export const code = required.max(20).regex(/^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$/, t('validation.code'));

/** Suma introdusa in format romanesc (200,00 sau 200.00) -> sir zecimal invariant pentru API (UI-05). */
export const money = z
  .string()
  .trim()
  .nullable()
  .refine((v) => v === null || v === '' || isMoney(v, 17), { error: typedNumberError(t('validation.money')) })
  .transform((v) => (v === null ? null : optionalDecimalForApi(v)));

/** Afisarea unei sume invariante in format romanesc, fara separator de mii (camp editabil). */
export const moneyForInput = (value: string | null) => (value === null ? '' : value.replace('.', ','));

/** Codul ISO al Romaniei: acolo judetul e obligatoriu (serverul il cere, usp_Company_Save / usp_Branch_Save / usp_Location_Save). */
export const ROMANIA = 'RO';

/**
 * Regula adresei din Romania, pe campuri, inainte de trimitere (A3; D5, N1.11): judetul, apoi localitatea aleasa din nomenclatorul
 * SIRUTA al judetului (codul), nu doar scrisa; serverul refuza oricum (CORE_CITY_REQUIRED, usp_City_Resolve).
 */
export function requireRomanianAddress(
  values: { countryCode: string | null; countyCode: string | null; citySirutaCode?: number | null | undefined },
  ctx: z.RefinementCtx,
): void {
  if (values.countryCode !== ROMANIA) {
    return;
  }
  if (values.countyCode === null || values.countyCode === '') {
    ctx.addIssue({ code: 'custom', path: ['countyCode'], message: t('validation.countyRequired') });
  } else if (values.citySirutaCode === null || values.citySirutaCode === undefined) {
    ctx.addIssue({ code: 'custom', path: ['city'], message: t('validation.cityRequired') });
  }
}
