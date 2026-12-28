import { t } from '../i18n';

/** Antetul firmei pe care se verifica permisiunile; 0 = nivelul instalarii (grupuri si firme noi). */
export const companyHeader = 'X-Company-Id';

/**
 * Eroarea unui apel API, din ProblemDetails (NET-10): mesajul in „detail” (RFC 9457), codul stabil, erorile pe camp. La o cerere refuzata la validare,
 * „detail” spune doar ca datele nu sunt valide, deci mesajul e cel al campurilor (unice, unite cu „ · ”): orice ecran care il arata spune si motivul.
 */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;

  constructor(status: number, problem: unknown) {
    const body = typeof problem === 'object' && problem !== null ? (problem as Record<string, unknown>) : {};
    const fieldErrors = typeof body.errors === 'object' && body.errors !== null ? (body.errors as Record<string, string[]>) : {};
    const messages = [...new Set(Object.values(fieldErrors).flat())];
    // „title” e numele statusului HTTP; ramane rezerva pentru raspunsurile fara „detail”.
    const general = typeof body.detail === 'string' ? body.detail : typeof body.title === 'string' ? body.title : t('app.loadError');
    super(messages.length > 0 ? messages.join(' · ') : general);
    this.status = status;
    this.code = typeof body.code === 'string' ? body.code : undefined;
    this.fieldErrors = fieldErrors;
  }
}

/** Mesajul unei erori pentru un banner; o eroare care nu vine de la API devine `fallback`. */
export const problemMessage = (error: unknown, fallback: string = t('common.notSaved')): string => (error instanceof ApiError ? error.message : fallback);

/**
 * Ca `problemMessage`, dar o eroare aruncata de ecran inainte de cerere („suma nu e valida”) isi pastreaza textul: `fallback` e numai
 * pentru ce nu e o eroare.
 */
export const errorMessage = (error: unknown, fallback: string = t('common.notSaved')): string =>
  problemMessage(error, error instanceof Error ? error.message : fallback);

/** Datele raspunsului sau ApiError; folosit de toate apelurile din ecrane. */
export function unwrap<T>(result: { data?: T; error?: unknown; response: Response }): T {
  if (result.data !== undefined) {
    return result.data;
  }
  throw new ApiError(result.response.status, result.error);
}

/** Serverul a raspuns si a refuzat cererea (400-499: validare, drepturi, lipsa, conflict); reteaua cazuta si 5xx nu sunt refuzuri. */
export const isRefusal = (error: unknown): boolean => error instanceof ApiError && error.status >= 400 && error.status < 500;

/**
 * Reincercarea unei interogari: un refuz nu se schimba la reincercare si se arata imediat; celelalte erori (retea, 5xx) se reincearca de
 * cel mult trei ori, ca implicitul TanStack Query.
 */
export const retryQuery = (failureCount: number, error: unknown): boolean => !isRefusal(error) && failureCount < 3;

/** Optiunile de cerere pentru o firma anume (sau instalarea), independent de firma curenta din antet. */
export function forCompany(companyId: number) {
  return { headers: { [companyHeader]: String(companyId) } };
}
