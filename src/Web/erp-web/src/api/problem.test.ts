import { describe, expect, it } from 'vitest';
import { ApiError, retryQuery } from './problem';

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
