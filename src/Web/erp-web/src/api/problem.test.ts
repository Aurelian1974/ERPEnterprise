import { describe, expect, it } from 'vitest';
import { ApiError, atShownRow, positionIn, problemMessage, retryQuery, unnumbered, withoutRow, withoutRows, withShownRows } from './problem';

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

describe('rândul numit ca pe ecran (R260)', () => {
  const shown = ['a', 'b', 'c', 'd'];
  const refused = new ApiError(400, {
    code: 'CORE_VALIDATION',
    errors: {
      'lines[1].qty': ['Linia 2: Cantitatea: mai mare decât 0.', 'Valoare greșită.'],
      'lines[0].allocations[2].qty': ['Linia 1, rândul 3: Cantitatea: de completat.'],
      'header.name': ['Denumirea: de completat.'],
    },
  });

  it('refuzul numără rândurile trimise, iar ecranul le spune pe ale lui', () => {
    const error = atShownRow(refused, ['b', 'd'], positionIn(shown)) as ApiError;
    expect(error).toMatchObject({ status: 400, code: 'CORE_VALIDATION' });
    expect(error.fieldErrors).toEqual({
      'lines[1].qty': ['Linia 4: Cantitatea: mai mare decât 0.', 'Valoare greșită.'],
      'lines[0].allocations[2].qty': ['Linia 2, rândul 3: Cantitatea: de completat.'],
      'header.name': ['Denumirea: de completat.'],
    });
    expect(error.message).toContain('Linia 4: Cantitatea');
  });

  it('rândul trimis care nu se vede rămâne fără număr', () => {
    const error = atShownRow(refused, ['b', 'd'], positionIn(['b'])) as ApiError;
    expect(error.fieldErrors['lines[1].qty']).toEqual(['Cantitatea: mai mare decât 0.', 'Valoare greșită.']);
    expect(error.fieldErrors['lines[0].allocations[2].qty']).toEqual(['Linia 1, rândul 3: Cantitatea: de completat.']);
  });

  it('ecranul care nu numără rândurile spune ce scrie pe rând; poziția din lista interioară rămâne', () => {
    const error = atShownRow(refused, ['b', 'd'], (row) => `MF-$&-${row}`) as ApiError;
    expect(error.fieldErrors['lines[1].qty']).toEqual(['MF-$&-d: Cantitatea: mai mare decât 0.', 'Valoare greșită.']);
    expect(error.fieldErrors['lines[0].allocations[2].qty']).toEqual(['MF-$&-b, rândul 3: Cantitatea: de completat.']);
  });

  it('din mai multe liste ale cererii se numește numai cea dată, și când lista e într-un obiect al cererii', () => {
    const several = new ApiError(400, {
      errors: { 'order.lines[0].qty': ['Linia 1: Cantitatea: de completat.'], 'order.charges[0].amount': ['Rândul 1: Suma: de completat.'] },
    });
    expect((atShownRow(several, ['b'], positionIn(shown), 'lines') as ApiError).fieldErrors).toEqual({
      'order.lines[0].qty': ['Linia 2: Cantitatea: de completat.'],
      'order.charges[0].amount': ['Rândul 1: Suma: de completat.'],
    });
  });

  it('rândurile calculate și lucrul trimis singur într-o listă nu au număr', async () => {
    expect((withoutRows(refused) as ApiError).message).not.toMatch(/Linia|rândul/);
    await expect(unnumbered(Promise.reject(refused))).rejects.toThrow(/^Cantitatea: /);
    await expect(unnumbered(Promise.resolve(7))).resolves.toBe(7);
  });

  it('cererea reușită își dă răspunsul, iar altă eroare trece neschimbată', async () => {
    const network = new TypeError('Failed to fetch');
    const place = positionIn(shown);
    await expect(withShownRows(Promise.resolve(7), ['b'], place)).resolves.toBe(7);
    await expect(withShownRows(() => Promise.resolve(7), ['b'], place)).resolves.toBe(7);
    await expect(withShownRows(Promise.reject(network), ['b'], place)).rejects.toBe(network);
    await expect(withShownRows(() => Promise.reject(refused), ['a', 'c'], place)).rejects.toThrow('Linia 3: Cantitatea');
    expect(withoutRows(network)).toBe(network);
  });

  it.each([
    ['Rândul 2: Codul are 1–10 caractere.', 'Codul are 1–10 caractere.'],
    ['Linia 3, rândul 1: Cantitatea: de completat.', 'Cantitatea: de completat.'],
    ['Linia 3 nu se mai poate factura.', 'Linia 3 nu se mai poate factura.'],
  ])('mesajul „%s” fără poziție', (message, expected) => {
    expect(withoutRow(message)).toBe(expected);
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
