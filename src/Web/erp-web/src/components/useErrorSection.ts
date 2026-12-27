import { useEffect, useRef } from 'react';
import type { FieldValues, UseFormReturn } from 'react-hook-form';

/** Câmpul cu eroare: cele comune au mesajul sub ele, cele din tabele numai marcajul. */
const WRONG = '[aria-invalid="true"], .field-error';

/**
 * Un formular împărțit pe mai multe tab-uri ale fișei, cu o singură salvare (UI-11, R232): la salvarea refuzată, de verificarea din ecran sau
 * de server, se deschide tab-ul primei erori, dacă pe cel deschis nu e niciuna. Altfel „Corectați câmpurile marcate” nu ar arăta nimic marcat.
 * Partea fiecărui tab e un `fieldset` cu `data-section`; referința întoarsă se pune pe formular.
 */
export function useErrorSection<I extends FieldValues, O>(form: UseFormReturn<I, unknown, O>, show: ((section: never) => void) | undefined) {
  const root = useRef<HTMLFormElement | null>(null);
  const latest = useRef(show);
  useEffect(() => {
    latest.current = show;
  });
  // Numărul crește la sfârșitul fiecărei trimiteri, cu erorile ei deja desenate; la scriere nu se schimbă, deci tab-ul nu sare sub utilizator.
  const { submitCount } = form.formState;
  useEffect(() => {
    if (submitCount === 0 || root.current === null) {
      return;
    }
    const wrong = [...root.current.querySelectorAll<HTMLElement>('fieldset[data-section]')].filter((part) => part.querySelector(WRONG) !== null);
    const first = wrong[0]?.dataset.section;
    if (first !== undefined && wrong.every((part) => part.hidden)) {
      latest.current?.(first as never);
    }
  }, [submitCount]);
  return root;
}
