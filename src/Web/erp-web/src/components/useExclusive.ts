import { useCallback, useRef } from 'react';

/**
 * O singură acțiune pe server odată în componentă: al doilea clic pe „Salvează” / „Validează” cât rulează prima cerere se ignoră
 * (altfel un dublu clic crea două documente). Funcția învelită întoarce `undefined` când a fost ignorată.
 */
export function useExclusive() {
  const running = useRef(false);
  return useCallback(
    <A extends unknown[], R>(work: (...args: A) => Promise<R>) =>
      async (...args: A): Promise<R | undefined> => {
        if (running.current) {
          return undefined;
        }
        running.current = true;
        try {
          return await work(...args);
        } finally {
          running.current = false;
        }
      },
    [],
  );
}
