import { useCallback, useRef } from 'react';
import { refuseAmbiguousNumbers } from './ambiguousFields';
import { useNotifier } from './Notifier';
import { screenLock } from './screenLock';
import { unsavedChanges } from './UnsavedChanges';

/**
 * O singură acțiune pe server odată în componentă: al doilea clic pe „Salvează” / „Validează” cât rulează prima cerere se ignoră
 * (altfel un dublu clic crea două documente). Funcția învelită întoarce `undefined` când a fost ignorată.
 *
 * Cât rulează acțiunea, cu tot cu reîncărcarea pe care o așteaptă, zona de lucru e blocată (`screenLock`, UI-18): nu se poate scrie în
 * formularul care tocmai se salvează și nu se poate deschide alt rând. De aceea funcția învelită nu are voie să aștepte un răspuns dat
 * într-un element al ecranului. `blocksScreen: false` numai pentru ce nu scrie nimic și poate dura (exportul unui raport).
 *
 * O scriere nu pornește cât pe ecran e un număr ambiguu („1.500”): `refuseAmbiguousNumbers` arată cum se scrie. După „Renunț la modificări”
 * se caută pe ecranul desenat din nou: scrierea la care s-a renunțat nu mai oprește acțiunea confirmată.
 */
export function useExclusive({ blocksScreen = true }: { readonly blocksScreen?: boolean } = {}) {
  const running = useRef(false);
  const { notify } = useNotifier();
  return useCallback(
    <A extends unknown[], R>(work: (...args: A) => Promise<R>) =>
      async (...args: A): Promise<R | undefined> => {
        if (running.current) {
          return undefined;
        }
        if (blocksScreen) {
          if (unsavedChanges.isDiscarding()) {
            running.current = true;
            await new Promise((resolve) => setTimeout(resolve, 0));
            running.current = false;
          }
          if (refuseAmbiguousNumbers(notify)) {
            return undefined;
          }
        }
        running.current = true;
        const release = blocksScreen ? screenLock.acquire() : undefined;
        try {
          return await work(...args);
        } finally {
          running.current = false;
          if (release !== undefined) {
            // După desenarea datelor recitite: TanStack Query își anunță ecranele printr-un temporizator pornit înaintea acestuia.
            setTimeout(release, 0);
          }
        }
      },
    [blocksScreen, notify],
  );
}
