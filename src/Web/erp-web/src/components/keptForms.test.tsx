import { act, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { openRecord } from './openRecord';
import { unsavedChanges } from './UnsavedChanges';
import { useDraftGuard } from './useDraftGuard';
import { useKeptTabs } from './useKeptTabs';

afterEach(() => unsavedChanges.clear());

describe('taburile cu formulare ale unei fișe (UI-18)', () => {
  it('un tab cu formular rămâne în pagină după prima deschidere, celelalte numai cât sunt deschise', () => {
    const { result, rerender } = renderHook((tab: 'date' | 'plan' | 'tehnic') => useKeptTabs(tab, ['date', 'tehnic']), { initialProps: 'date' });
    const shown = () => (['date', 'plan', 'tehnic'] as const).filter((tab) => result.current(tab));
    expect(shown()).toEqual(['date']);
    rerender('plan');
    expect(shown()).toEqual(['date', 'plan']);
    rerender('tehnic');
    expect(shown()).toEqual(['date', 'tehnic']);
  });
});

describe('deschiderea altei înregistrări (UI-18)', () => {
  const dirty = () => {
    const { rerender } = renderHook((text: string) => useDraftGuard(text), { initialProps: '' });
    rerender('scris');
  };

  it('înregistrarea deja deschisă, la aceeași versiune, nu se redeschide și nu întreabă', () => {
    dirty();
    const open = vi.fn();
    openRecord({ id: 1, rowVersion: 'A' }, { id: 1, rowVersion: 'A' }, open);
    openRecord({ id: null }, { id: null }, open);
    expect(open).not.toHaveBeenCalled();
    expect(unsavedChanges.isAsking()).toBe(false);
  });

  it.each([
    ['altă înregistrare', { id: 2, rowVersion: 'A' }],
    ['altă versiune', { id: 1, rowVersion: 'B' }],
    ['una nouă', { id: null }],
    ['copia ei', { id: null, code: 'P-2' }],
  ])('%s se deschide numai după „Renunț”', async (_, next) => {
    dirty();
    const open = vi.fn();
    openRecord({ id: 1, rowVersion: 'A' }, next, open);
    await act(async () => {
      unsavedChanges.answer(false);
      await Promise.resolve();
    });
    expect(open).not.toHaveBeenCalled();
    openRecord({ id: 1, rowVersion: 'A' }, next, open);
    await act(async () => {
      unsavedChanges.answer(true);
      await Promise.resolve();
    });
    expect(open).toHaveBeenCalledExactlyOnceWith(next);
  });

  it('fără modificări se deschide pe loc, și de la o copie nesalvată la un formular gol', () => {
    const open = vi.fn();
    openRecord(undefined, { id: null }, open);
    openRecord({ id: null, code: 'P-2' }, { id: null, code: '' }, open);
    expect(open).toHaveBeenCalledTimes(2);
  });
});
