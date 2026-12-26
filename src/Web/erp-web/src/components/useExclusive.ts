import { useCallback, useRef } from 'react';
import { screenLock } from './screenLock';

/**
 * O singură acțiune pe server odată în componentă: al doilea clic pe „Salvează” / „Validează” cât rulează prima cerere se ignoră
 * (altfel un dublu clic crea două documente). Funcția învelită întoarce `undefined` când a fost ignorată.
 *
 * Cât rulează acțiunea, cu tot cu reîncărcarea pe care o așteaptă, zona de lucru e blocată (`screenLock`, UI-18): nu se poate scrie în
 * formularul care tocmai se salvează și nu se poate deschide alt rând. De aceea funcția învelită nu are voie să aștepte un răspuns dat
 * într-un element al ecranului. `blocksScreen: false` numai pentru ce nu scrie nimic și poate dura (exportul unui raport).
 */
export function useExclusive({ blocksScreen = true }: { readonly blocksScreen?: boolean } = {}) {
  const running = useRef(false);
  return useCallback(
    <A extends unknown[], R>(work: (...args: A) => Promise<R>) =>
      async (...args: A): Promise<R | undefined> => {
        if (running.current) {
          return undefined;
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
    [blocksScreen],
  );
}
