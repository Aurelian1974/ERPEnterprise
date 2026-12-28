import { describe, expect, it } from 'vitest';
import { ApiError, problemMessage, retryQuery } from './problem';

describe('mesajul unei cereri refuzate la validare', () => {
  const refused = (errors: unknown) => new ApiError(400, { detail: 'Datele trimise nu sunt valide.', code: 'CORE_VALIDATION', errors });

  it('spune motivul de pe câmpuri, o singură dată, nu numai că datele nu sunt valide (R252)', () => {
    const error = refused({
      fileName: ['Recipisa se încarcă în format PDF.'],
      content: ['Recipisa are cel mult 10 MB.', 'Recipisa se încarcă în format PDF.'],
    });
    expect(error.message).toBe('Recipisa se încarcă în format PDF. · Recipisa are cel mult 10 MB.');
    expect(problemMessage(error)).toBe(error.message);
    expect(error.fieldErrors.content).toHaveLength(2);
  });

  it.each([undefined, null, {}])('fără erori pe câmp (%s) rămâne mesajul general', (errors) => {
    expect(refused(errors).message).toBe('Datele trimise nu sunt valide.');
  });

  it('o eroare care nu vine de la API primește textul ecranului', () => {
    expect(problemMessage(new TypeError('Failed to fetch'), 'Nu s-a putut salva.')).toBe('Nu s-a putut salva.');
  });
});

describe('retryQuery', () => {
  it.each([400, 403, 404, 409, 499])('nu reîncearcă eroarea de client %i', (status) => {
    expect(retryQuery(0, new ApiError(status, { detail: 'Vânzările nu sunt inițializate pentru firmă.' }))).toBe(false);
  });

  it.each([500, 503])('reîncearcă eroarea de server %i de cel mult trei ori', (status) => {
    const error = new ApiError(status, undefined);
    expect([0, 1, 2, 3].map((count) => retryQuery(count, error))).toEqual([true, true, true, false]);
  });

  it('reîncearcă o eroare care nu vine de la API (rețea) de cel mult trei ori', () => {
    const error = new TypeError('Failed to fetch');
    expect([0, 2, 3].map((count) => retryQuery(count, error))).toEqual([true, true, false]);
  });
});
