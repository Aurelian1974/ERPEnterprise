import { useState } from 'react';
import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { errorMessage, problemMessage } from '../api/problem';
import { t, type TextKey } from '../i18n';
import { useNotifier } from './Notifier';
import type { AskScope } from './UnsavedChanges';
import { useExclusive } from './useExclusive';

/** Textul notificarii: cheia lui sau textul facut din raspunsul serverului. */
type DoneText<R> = TextKey | ((result: R) => string);

/** Unde se arată eroarea: în pagină (`error`, pusă de ecran lângă butoane), ca notificare, la ecranele fără loc pentru ea, sau în ambele. */
type ErrorPlace = 'page' | 'toast' | 'both';

function useAction(place: ErrorPlace, usualAsks: AskScope | undefined, queryKeys: readonly QueryKey[], blocksScreen = true) {
  const exclusive = useExclusive({ blocksScreen });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  type Call = [action: () => Promise<unknown>, done: DoneText<unknown>, onDone?: (result: unknown) => void, asks?: AskScope];
  const perform = async (...[action, done, onDone]: Call): Promise<boolean> => {
    setBusy(true);
    setError(undefined);
    try {
      const result = await action();
      if (result === false) {
        return false;
      }
      onDone?.(result);
      for (const queryKey of queryKeys) {
        await queryClient.invalidateQueries({ queryKey });
      }
      notify(typeof done === 'function' ? done(result) : t(done));
      return true;
    } catch (e) {
      if (place !== 'page') {
        notify(errorMessage(e), 'error');
      }
      if (place !== 'toast') {
        setError(place === 'both' ? errorMessage(e) : problemMessage(e));
      }
      return false;
    } finally {
      setBusy(false);
    }
  };
  const locked = exclusive(perform, (...call) => call[3] ?? usualAsks);
  const run = <R>(action: () => Promise<R | false>, done: DoneText<R>, onDone?: (result: R) => void, asks?: AskScope) =>
    locked(action, done as DoneText<unknown>, onDone as ((result: unknown) => void) | undefined, asks);
  return { busy, error, setError, run };
}

/**
 * O scriere pe server cu tot ce o însoțește: o singură cerere odată și zona de lucru blocată (`useExclusive`), eroarea, recitirea
 * datelor (`queryKeys`) și notificarea. `run` întoarce true numai la reușită; o acțiune care întoarce `false` e renunțarea
 * utilizatorului, deci nu se reîncarcă și nu se anunță nimic.
 *
 * `onDone` rulează imediat după răspunsul reușit, cu rezultatul lui, înaintea recitirii: acolo se golesc câmpurile salvate și se
 * marchează garda curată, altfel o recitire eșuată le-ar lăsa ca nesalvate și a doua apăsare le-ar trimite din nou.
 *
 * `asks`: acțiunea pleacă de la ce e salvat și întreabă întâi de ce se pierde (`useExclusive`); nu se întreabă în `action`.
 */
export const useServerAction = (...queryKeys: readonly QueryKey[]) => useAction('page', undefined, queryKeys);

/**
 * Acțiunile unui document salvat: validare, aprobare, anulare, stornare. Pleacă întotdeauna versiunea de pe server, deci ce e scris și
 * nesalvat în fișă se pierde numai cu acordul utilizatorului (UI-18). Salvarea schiței din fișă folosește `useServerAction`.
 */
export const useDocumentAction = (...queryKeys: readonly QueryKey[]) => useAction('page', 'form', queryKeys);

/** Ca `useServerAction`, pentru ecranele care arată eroarea ca notificare: cu erorile pe câmp ale serverului, nu numai textul general. */
export const useToastAction = (...queryKeys: readonly QueryKey[]) => {
  const { busy, run } = useAction('toast', undefined, queryKeys);
  return { busy, run };
};

/** Ca `useDocumentAction`, cu eroarea ca notificare. */
export const useToastDocumentAction = (...queryKeys: readonly QueryKey[]) => {
  const { busy, run } = useAction('toast', 'form', queryKeys);
  return { busy, run };
};

/** Ca `useServerAction`, cu eroarea și în pagină, și ca notificare: fișele lungi, unde butonul poate fi departe de mesaj. */
export const useAnnouncedAction = (...queryKeys: readonly QueryKey[]) => useAction('both', undefined, queryKeys);

/** Descărcarea unui fișier (PDF, export): nu scrie nimic, deci nu recitește date și nu blochează zona de lucru cât durează. */
export const useDownload = () => useAction('both', undefined, [], false);
