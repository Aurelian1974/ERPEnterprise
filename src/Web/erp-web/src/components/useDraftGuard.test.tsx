import { act, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { unsavedChanges, useUnsavedChanges } from './UnsavedChanges';
import { useDraftGuard } from './useDraftGuard';

afterEach(() => unsavedChanges.clear());

const show = (draft: unknown) => renderHook((d: unknown) => useDraftGuard(d), { initialProps: draft });

describe('garda formularelor cu useState (UI-18)', () => {
  it('schița are modificări cât diferă de cea de pornire', () => {
    const { rerender, unmount } = show(['', 1]);
    expect(unsavedChanges.any()).toBe(false);
    rerender(['a', 1]);
    expect(unsavedChanges.any()).toBe(true);
    rerender(['', 1]);
    expect(unsavedChanges.any()).toBe(false);
    rerender(['a', 1]);
    unmount();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('bifele și sumele pe rând nu depind de ordine', () => {
    const { rerender } = show([
      new Set([1, 2]),
      new Map([
        [1, '5'],
        [2, '6'],
      ]),
    ]);
    rerender([
      new Set([2, 1]),
      new Map([
        [2, '6'],
        [1, '5'],
      ]),
    ]);
    expect(unsavedChanges.any()).toBe(false);
    rerender([
      new Set([1]),
      new Map([
        [1, '5'],
        [2, '6'],
      ]),
    ]);
    expect(unsavedChanges.any()).toBe(true);
    rerender([
      new Set([1, 2]),
      new Map([
        [1, '5'],
        [2, '7'],
      ]),
    ]);
    expect(unsavedChanges.any()).toBe(true);
  });

  it('după salvare, ce a rămas în formular e punctul de pornire al modificărilor următoare', () => {
    const { result, rerender } = show('a');
    rerender('b');
    act(() => {
      result.current.markClean();
      // Curat imediat, înainte de randare: navigarea de după salvare nu e oprită.
      expect(unsavedChanges.any()).toBe(false);
    });
    expect(unsavedChanges.any()).toBe(false);
    rerender('c');
    expect(unsavedChanges.any()).toBe(true);
    rerender('b');
    expect(unsavedChanges.any()).toBe(false);
  });
});

describe('ce întreabă alegerea altui rând', () => {
  it('numai de fișă, nu de modificările ecranului întreg, care rămân păzite', async () => {
    const page = renderHook((d: boolean) => useUnsavedChanges(d, 'page'), { initialProps: true });
    await expect(unsavedChanges.confirmDiscard('form')).resolves.toBe(true);
    expect(unsavedChanges.isAsking()).toBe(false);

    const form = renderHook((d: boolean) => useUnsavedChanges(d), { initialProps: true });
    const asked = unsavedChanges.confirmDiscard('form');
    expect(unsavedChanges.isAsking()).toBe(true);
    unsavedChanges.answer(true);
    await expect(asked).resolves.toBe(true);
    expect(unsavedChanges.anyInForm()).toBe(false);
    expect(unsavedChanges.any()).toBe(true);
    form.unmount();
    page.unmount();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('un formular rămas pe ecran cu ce era scris în el e din nou păzit după „Renunț”; cel salvat nu', async () => {
    const stays = renderHook(() => useUnsavedChanges(true));
    const saved = renderHook(() => useUnsavedChanges(true));
    saved.result.current.markClean();
    const asked = unsavedChanges.confirmDiscard();
    unsavedChanges.answer(true);
    await asked;
    expect(unsavedChanges.any()).toBe(false);
    await new Promise((resolve) => setTimeout(resolve, 5));
    expect(unsavedChanges.any()).toBe(true);
    stays.unmount();
    expect(unsavedChanges.any()).toBe(false);
  });
});
