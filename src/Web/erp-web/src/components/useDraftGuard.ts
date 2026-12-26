import { useCallback, useState } from 'react';
import { useUnsavedChanges, type ChangeScope } from './UnsavedChanges';

/** Textul unei schite, pentru comparatie; bifele (Set) si sumele pe rand (Map) nu depind de ordinea in care au fost facute. */
const draftText = (draft: unknown): string =>
  JSON.stringify([draft], (_key, value: unknown) => {
    if (value instanceof Set) {
      return [...(value as Set<unknown>)].map(String).sort();
    }
    if (value instanceof Map) {
      return [...(value as Map<unknown, unknown>)].map(([k, v]) => [String(k), v]).sort((a, b) => (String(a[0]) < String(b[0]) ? -1 : 1));
    }
    return value;
  });

/**
 * Garda modificarilor nesalvate (UI-18) pentru formularele care isi tin valorile in `useState`: schita are modificari cat
 * difera de cea de la prima randare. In `draft` intra numai ce scrie, alege sau bifeaza utilizatorul (nu filtrele si nu
 * valorile propuse de server, care se schimba singure la reincarcare). Pentru React Hook Form se foloseste
 * `useUnsavedChanges(form.formState.isDirty)`.
 *
 * `markClean` se apeleaza dupa salvarea reusita, in acelasi pas cu golirea campurilor: ce ramane in formular devine punctul
 * de pornire al modificarilor urmatoare.
 */
export function useDraftGuard(draft: unknown, scope?: ChangeScope): { markClean: () => void } {
  const text = draftText(draft);
  const [saved, setSaved] = useState(text);
  const [rebase, setRebase] = useState(false);
  if (rebase) {
    // Ajustare la randare (UI-19): schita salvata e cea din randarea de dupa markClean, cu campurile deja golite.
    setRebase(false);
    setSaved(text);
  }
  const guard = useUnsavedChanges(!rebase && text !== saved, scope);
  const announce = guard.markClean;
  const markClean = useCallback(() => {
    announce();
    setRebase(true);
  }, [announce]);
  return { markClean };
}
