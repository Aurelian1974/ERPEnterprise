import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { t } from '../i18n';
import { applyServerErrors, isEmailAddress, money, optionalEmail } from './forms';

describe('formulare', () => {
  it('erorile 400 ajung pe câmpuri, fără banner când toate sunt ale formularului', () => {
    const setError = vi.fn();
    const error = new ApiError(400, { detail: 'Datele trimise nu sunt valide.', code: 'CORE_VALIDATION', errors: { fiscalCode: ['CUI-ul nu este valid.'] } });

    const banner = applyServerErrors(error, setError, ['fiscalCode', 'name']);

    expect(setError).toHaveBeenCalledWith('fiscalCode', { type: 'server', message: 'CUI-ul nu este valid.' });
    expect(banner).toBeUndefined();
  });

  it('erorile fără câmp în formular apar în banner cu textul lor', () => {
    const error = new ApiError(400, {
      detail: 'Datele trimise nu sunt valide.',
      code: 'CORE_VALIDATION',
      errors: { 'lines[0].factorToBase': ['UM de bază are factorul 1.'] },
    });
    expect(applyServerErrors(error, vi.fn(), ['code'])).toBe('UM de bază are factorul 1.');
  });

  it('mesajul erorii vine din „detail”; „title” (numele statusului) e numai rezervă', () => {
    expect(new ApiError(409, { type: 'about:blank', title: 'Conflict', detail: 'Perioada este închisă.' }).message).toBe('Perioada este închisă.');
    expect(new ApiError(404, { title: 'Not Found' }).message).toBe('Not Found');
  });

  it('adresa de email e numai adresa, ca pe server: fără nume în față și fără paranteze', () => {
    expect(isEmailAddress('ion.pop+erp@exemplu.ro')).toBe(true);
    for (const good of ["o'neil@exemplu.ro", 'ion@sub.exemplu.ro']) expect(isEmailAddress(good)).toBe(true);
    for (const wrong of ['', 'ion', 'ion@exemplu', 'Ion <ion@exemplu.ro>', '<ion@exemplu.ro>', 'ion@exemplu.ro, ana@exemplu.ro', `${'a'.repeat(250)}@b.ro`])
      expect(isEmailAddress(wrong)).toBe(false);
    // Aceleași texte ca în EmailAddressesTests (Erp.Core.Tests): serverul le refuză pe toate.
    for (const wrong of [
      'ion@exemplu.ro;',
      'ion@exemplu.ro,',
      'ion,ana@exemplu.ro',
      'ion;ana@exemplu.ro',
      'mailto:ion@exemplu.ro',
      '.ion@exemplu.ro',
      'ion..pop@exemplu.ro',
      'ion@exemplu..ro',
      'ion@.exemplu.ro',
      '(ion)@exemplu.ro',
      'ion[1]@exemplu.ro',
      'ion"pop@exemplu.ro',
      'ion\\pop@exemplu.ro',
      'ion@exem:plu.ro',
    ])
      expect(isEmailAddress(wrong), wrong).toBe(false);
    // Aici ecranul e mai strict decât serverul.
    for (const wrong of ['ion.@exemplu.ro', 'ion@exemplu.ro.', '"ion"@exemplu.ro', 'ion@[10.0.0.1]', 'ion@localhost'])
      expect(isEmailAddress(wrong), wrong).toBe(false);
    expect(isEmailAddress('ion@exemplu.ro', 14)).toBe(true);
    expect(isEmailAddress('ion@exemplu.ro', 13)).toBe(false);
    expect(optionalEmail.parse(' ion@exemplu.ro ')).toBe('ion@exemplu.ro');
    expect(optionalEmail.parse('')).toBeNull();
    expect(optionalEmail.safeParse('<ion@exemplu.ro>').error?.issues.map((i) => i.message)).toEqual([t('validation.email')]);
  });

  it('un conflict 409 devine mesajul de sus', () => {
    const banner = applyServerErrors(new ApiError(409, { detail: 'Codul firmei există deja.', code: 'CORE_DUPLICATE_CODE' }), vi.fn(), ['code']);
    expect(banner).toBe('Codul firmei există deja.');
  });

  it('localitatea negăsită în SIRUTA ajunge pe câmpul localitate (N1.9)', () => {
    const setError = vi.fn();
    const error = new ApiError(400, { detail: 'Alegeți localitatea din nomenclatorul SIRUTA al județului.', code: 'CORE_CITY_REQUIRED' });

    expect(applyServerErrors(error, setError, ['city', 'countyCode'])).toBeUndefined();
    expect(setError).toHaveBeenCalledWith('city', { type: 'server', message: 'Alegeți localitatea din nomenclatorul SIRUTA al județului.' });
    expect(applyServerErrors(error, vi.fn(), ['code'])).toBe('Alegeți localitatea din nomenclatorul SIRUTA al județului.');
  });

  it('suma în format românesc pleacă la API ca șir zecimal invariant', () => {
    expect(money.parse('200,50')).toBe('200.50');
    expect(money.parse('')).toBeNull();
    expect(money.parse('1.234,56')).toBe('1234.56');
    expect(money.safeParse('1.234').error?.issues[0]?.message).toBe('„1.234” se poate citi în două feluri. Scrieți 1234 sau 1,234.');
    expect(money.safeParse('1,234').error?.issues[0]?.message).toBe(t('validation.money'));
  });
});
