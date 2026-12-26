import { useCallback, useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react';
import { unsavedChanges } from './UnsavedChanges';

/** Modul „inregistrare noua” al selectiei, pentru ecranele care il au. */
export const NEW_MODE = ['new'] as const;

/**
 * Selectia unui ecran cu lista si fisa, in care fisa deschisa implicit e a primului rand (UI-12, UI-18).
 *
 * - Randul deschis implicit se tine minte: ramane deschis cat e in lista (o salvare sau o reincarcare care aduce alt rand
 *   pe primul loc nu muta fisa). Daca iese din lista cat fisa are modificari nesalvate, devine alegere explicita: fisa
 *   ramane deschisa si dupa salvare (cand formularul se marcheaza curat inaintea reincarcarii listei), pana la alta
 *   alegere sau la schimbarea filtrului.
 * - `select` (alegerea altui rand sau a unui mod special, de exemplu 'new') intreaba inainte sa piarda modificarile nesalvate.
 * - `reset` (s-a schimbat filtrul listei) readuce fisa pe primul rand numai daca nu are modificari nesalvate.
 * - `initial` e randul deschis de la inceput (de exemplu cel cerut prin adresa).
 * - `set` schimba selectia fara intrebare: dupa salvarea proprie a fisei, cand formularul s-a marcat deja curat, sau, cu
 *   `undefined`, dupa stergerea ori inchiderea ei (atunci se uita si randul implicit, iar fisa trece pe primul rand).
 *
 * Mutarea fisei deschise se face intr-un efect de asezare, nu la randare: efectul formularului, care isi anunta modificarile
 * la garda, ruleaza inaintea celui de aici, deci prima tasta sosita in aceeasi randare cu lista reincarcata e vazuta; fiind
 * de asezare, mutarea se vede in acelasi cadru (UI-12).
 */
export function useGuardedSelection<K extends string | number, S extends string = never>(
  keys: readonly K[],
  specials: readonly S[] = [],
  initial?: K,
): {
  /** Alegerea explicita: un rand, un mod special sau nimic. */
  readonly selected: K | S | undefined;
  /** Randul a carui fisa e deschisa: cel ales sau cel implicit; nimic intr-un mod special. */
  readonly current: K | undefined;
  /** `accepted` ruleaza odata cu schimbarea selectiei (aceeasi randare), numai daca alegerea a fost acceptata. */
  readonly select: (next: K | S, accepted?: () => void) => Promise<boolean>;
  readonly reset: () => void;
  readonly set: (next: K | S | undefined) => void;
} {
  const [selected, setSelected] = useState<K | S | undefined>(initial);
  const [implicit, setImplicit] = useState<K | undefined>();
  const hasChanges = useSyncExternalStore(unsavedChanges.subscribe, unsavedChanges.anyInForm);
  const first = keys[0];
  const follow = selected === undefined && first !== implicit && (implicit === undefined || !keys.includes(implicit));
  const asking = useRef<{ readonly next: K | S; readonly answer: Promise<boolean> } | undefined>(undefined);
  // UI-19, exceptie: starea se schimba intr-un efect fiindca garda e un depozit din afara React, pe care formularele il scriu
  // in efectele lor; decizia se poate lua numai dupa ele, nu la randare.
  useLayoutEffect(() => {
    if (follow && (implicit === undefined || !unsavedChanges.anyInForm())) {
      // Fara fisa deschisa nu e nimic de pierdut; altfel fisa se muta numai fara modificari nesalvate.
      // eslint-disable-next-line react-hooks/set-state-in-effect -- UI-19, exceptie: garda se poate citi numai dupa efectele formularelor
      setImplicit(first);
    } else if (follow) {
      // Fisa cu modificari nesalvate, iesita din lista, ramane aleasa: nici salvarea ei (formularul se marcheaza curat
      // inaintea reincarcarii listei), nici „Renunt” la alegerea altui rand nu o muta intai pe primul rand.
      setSelected(implicit);
    }
  }, [follow, hasChanges, first, implicit]);

  const special = selected !== undefined && (specials as readonly (K | S)[]).includes(selected);
  // Cat nu e nimic deschis, primul rand se arata din prima randare, fara un cadru gol (UI-12).
  const current = special ? undefined : ((selected as K | undefined) ?? implicit ?? first);
  const shown = special ? selected : current;

  const select = useCallback(
    (next: K | S, accepted?: () => void): Promise<boolean> => {
      // Aceeasi alegere ceruta de doua ori (clicul pe butonul din rand urca si la rand) intreaba o singura data.
      if (asking.current?.next === next) {
        return asking.current.answer;
      }
      if (next === shown) {
        setSelected(next);
        accepted?.();
        return Promise.resolve(true);
      }
      const answer: Promise<boolean> = unsavedChanges.confirmDiscard('form').then((discard) => {
        if (asking.current?.answer === answer) {
          asking.current = undefined;
        }
        if (discard) {
          setSelected(next);
          accepted?.();
        }
        return discard;
      });
      asking.current = { next, answer };
      return answer;
    },
    [shown],
  );
  const set = useCallback((next: K | S | undefined) => {
    setSelected(next);
    if (next === undefined) {
      setImplicit(undefined);
    }
  }, []);
  const reset = useCallback(() => {
    if (unsavedChanges.anyInForm()) {
      // Fisa cu modificari nesalvate ramane deschisa, oricare ar fi lista filtrata.
      setSelected((s) => s ?? current);
    } else {
      setSelected(undefined);
      setImplicit(undefined);
    }
  }, [current]);
  return { selected, current, select, reset, set };
}
