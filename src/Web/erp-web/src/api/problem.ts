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

/** Poziția pusă de server în fața mesajului unui rând al cererii: „Linia 3: …”, „Rândul 2: …”, „Linia 3, rândul 1: …” (R260). */
const rowPosition = /^(?:Linia|Rândul) \d+(?:, (?:linia|rândul) \d+)*: /;

/** Mesajul fără poziția rândului, pentru ecranul care spune el despre care rând e vorba. */
export const withoutRow = (message: string): string => message.replace(rowPosition, '');

/**
 * Cum se recunoaște pe ecran un rând trimis: numărul lui (coloana „#” sau, fără ea, poziția în tabel), ce scrie pe el când ecranul nu numără
 * rândurile (contul, numărul de inventar, documentul) sau nimic, când rândul nu se vede.
 */
export type RowPlace = number | string | undefined;

/** Poziția rândului în tabelul de pe ecran, de la 1; un rând care nu e acolo nu are poziție. */
export const positionIn =
  <R>(shown: readonly R[]) =>
  (row: R): number | undefined => {
    const index = shown.indexOf(row);
    return index < 0 ? undefined : index + 1;
  };

/** Mesajul unui rând, cu locul lui de pe ecran în fața textului pus de server. */
function placed(message: string, place: RowPlace): string {
  if (place === undefined || place === '') return withoutRow(message);
  return typeof place === 'number'
    ? message.replace(/^(Linia|Rândul) \d+/, (_, name: string) => `${name} ${String(place)}`)
    : message.replace(/^(?:Linia|Rândul) \d+/, () => place);
}

/** Refuzul cu mesajele de pe câmpuri rescrise. */
function withMessages(error: ApiError, rewrite: (field: string, message: string) => string): ApiError {
  const errors = Object.fromEntries(Object.entries(error.fieldErrors).map(([field, messages]) => [field, messages.map((m) => rewrite(field, m))]));
  return new ApiError(error.status, { detail: error.message, code: error.code, errors });
}

/**
 * Refuzul cu rândul numit ca pe ecran. Serverul numără rândurile primite, iar ecranul poate să trimită numai o parte din ele sau să le numere altfel:
 * `sent` = rândurile, în ordinea din cerere; `place` = locul unui rând pe ecran; `list` = numele listei din cerere, când sunt mai multe.
 */
export function atShownRow<R>(error: unknown, sent: readonly R[], place: (row: R) => RowPlace, list?: string): unknown {
  if (!(error instanceof ApiError)) return error;
  return withMessages(error, (field, message) => {
    const [, name, index] = /^(?:\w+\.)*(\w+)\[(\d+)\]/.exec(field) ?? [];
    const row = index === undefined || (list !== undefined && name !== list) ? undefined : sent[Number(index)];
    return row === undefined ? message : placed(message, place(row));
  });
}

/** Refuzul fără numere de rând, când cererea trimite rânduri calculate, care nu sunt pe ecran. */
export const withoutRows = (error: unknown): unknown => (error instanceof ApiError ? withMessages(error, (_, message) => withoutRow(message)) : error);

/** Cererea al cărei refuz nu numără rândurile (`withoutRows`): ecranul trimite într-o listă un singur lucru, ales sau scris fără tabel. */
export async function unnumbered<T>(request: Promise<T>): Promise<T> {
  try {
    return await request;
  } catch (e) {
    throw withoutRows(e);
  }
}

/** Cererea al cărei refuz numește rândul ca pe ecran (`atShownRow`). */
export async function withShownRows<T, R>(
  request: Promise<T> | (() => Promise<T>),
  sent: readonly R[],
  place: (row: R) => RowPlace,
  list?: string,
): Promise<T> {
  try {
    return await (typeof request === 'function' ? request() : request);
  } catch (e) {
    throw atShownRow(e, sent, place, list);
  }
}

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
 * Utilizatorul nu are voie sa vada datele: fara sesiune, fara drept sau o inregistrare pe care serverul n-o arata (raspunde „nu exista” si cand e a
 * altui proprietar ori a unei gestiuni fara acces).
 */
export const isUnseen = (error: unknown): boolean => error instanceof ApiError && [401, 403, 404].includes(error.status);

/**
 * Reincercarea unei interogari: un refuz nu se schimba la reincercare si se arata imediat; celelalte erori (retea, 5xx) se reincearca de
 * cel mult trei ori, ca implicitul TanStack Query.
 */
export const retryQuery = (failureCount: number, error: unknown): boolean => !isRefusal(error) && failureCount < 3;

/** Optiunile de cerere pentru o firma anume (sau instalarea), independent de firma curenta din antet. */
export function forCompany(companyId: number) {
  return { headers: { [companyHeader]: String(companyId) } };
}
