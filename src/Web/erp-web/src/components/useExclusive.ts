import { useCallback, useRef } from 'react';
import { forgetLeftField, refuseAmbiguousNumbers } from './ambiguousFields';
import { useNotifier } from './Notifier';
import { screenLock } from './screenLock';
import { unsavedChanges, type AskScope } from './UnsavedChanges';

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
 *
 * `asks`, al doilea argument al învelirii: acțiunea pleacă numai de la ce e salvat pe server, deci pierde ce e scris și nesalvat în raza dată
 * (UI-18). Întrebarea se pune aici, nu în funcția învelită: întâi ea, apoi căutarea numerelor. După „Renunț” scrierile de pe ecran nu mai
 * pleacă nicăieri, deci nu mai opresc acțiunea. Ca funcție, primește argumentele apelului și întoarce `undefined` când nu se pierde nimic.
 */
export function useExclusive({ blocksScreen = true }: { readonly blocksScreen?: boolean } = {}) {
  const running = useRef(false);
  const { notify } = useNotifier();
  return useCallback(
    <A extends unknown[], R>(work: (...args: A) => Promise<R>, asks?: AskScope | ((...args: A) => AskScope | undefined)) =>
      async (...args: A): Promise<R | undefined> => {
        if (running.current) {
          return undefined;
        }
        running.current = true;
        let release: (() => void) | undefined;
        try {
          const scope = typeof asks === 'function' ? asks(...args) : asks;
          let isGivenUp = scope === 'confirmed';
          if (scope === 'confirmed') {
            forgetLeftField();
          } else if (scope !== undefined) {
            const only = scope === 'screen' ? undefined : scope;
            isGivenUp = unsavedChanges.wouldAsk(only);
            if (isGivenUp && !(await unsavedChanges.confirmDiscard(only))) {
              return undefined;
            }
          }
          if (blocksScreen) {
            if (!isGivenUp) {
              if (unsavedChanges.isDiscarding()) {
                await new Promise((resolve) => setTimeout(resolve, 0));
              }
              if (refuseAmbiguousNumbers(notify)) {
                return undefined;
              }
            }
            release = screenLock.acquire();
          }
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
