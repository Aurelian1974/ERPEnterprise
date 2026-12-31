import { useCallback, useEffect, useState, useSyncExternalStore } from 'react';
import { notifyManager, useQueryClient, type Query, type QueryCache } from '@tanstack/react-query';
import { isRefusal, isUnseen } from '../api/problem';
import { t } from '../i18n';
import { loadErrors } from './LoadError';

/** Citirile ecranului a caror ultima incercare a esuat; cele cu `meta.background` (notificarile cadrului) nu tin de el. */
const isFailed = (query: Query) => query.isActive() && query.state.status === 'error' && query.meta?.background !== true;
/** Date afisate care nu s-au putut reciti; fara ele, citirea nu a adus niciodata nimic. */
const isStale = (query: Query) => query.state.data !== undefined;
/**
 * Lipsa despre care nu se spune nimic: ce nu are voie utilizatorul sa vada (UI-07), estimarea refuzata, al carei motiv il da salvarea, si datele
 * fara de care ecranul lucreaza (`meta.optional`). Datele deja afisate nu intra aici: cand nu se pot reciti, se spune.
 */
const isExpected = ({ state, meta }: Query) =>
  state.data === undefined && (isUnseen(state.error) || meta?.optional === true || (meta?.estimate === true && isRefusal(state.error)));
const causeOf = (query: Query) => query.state.error?.message ?? '';
const names = (text: string, query: Query) => causeOf(query) !== '' && text.includes(causeOf(query));

/**
 * Citirile esuate despre care ecranul nu spune nimic. `LoadError` primeste numai textul, nu si citirea, deci fiecare eroare din pagina acopera
 * citirile a caror cauza o scrie sau, cu un text propriu, pe prima ramasa: intai una care n-a adus niciodata date, apoi una cu date vechi.
 * Eroarea vizibila acopera toate citirile fara date din aceeasi cauza; cea dintr-un tab ascuns, numai pe a ei, iar datele vechi deloc.
 */
const untoldReads = (cache: QueryCache): readonly Query[] => {
  const failed = cache.getAll().filter(isFailed);
  const errors = loadErrors.shown().map((error) => ({ ...error, givesCause: failed.some((query) => names(error.text, query)) }));
  // Textele proprii la urma, iar lipsurile asteptate dupa celelalte: altfel ar tine locul unei citiri pe care o spune altcineva.
  let left = failed.sort((a, b) => Number(isExpected(a)) - Number(isExpected(b)));
  for (const { text, isHidden, givesCause } of errors.sort((a, b) => Number(b.givesCause) - Number(a.givesCause))) {
    const about = givesCause ? left.filter((query) => names(text, query)) : left;
    const missing = about.filter((query) => !isStale(query));
    const [first] = missing;
    const told =
      first === undefined
        ? about.slice(0, isHidden ? 0 : 1)
        : missing.filter((query) => (isHidden ? query === first : givesCause || causeOf(query) === causeOf(first)));
    left = left.filter((query) => !told.includes(query));
  }
  return left.filter((query) => !isExpected(query));
};

/** Ce e de anuntat: datele vechi de pe ecran au intaietate, fiindca actiunea urmatoare ar pleca de la ele. */
const judge = (cache: QueryCache): string | undefined => {
  const untold = untoldReads(cache);
  if (untold.length === 0) {
    return undefined;
  }
  if (untold.some(isStale)) {
    return t('app.reloadError');
  }
  const reasons = [...new Set(untold.filter((query) => isRefusal(query.state.error)).map(causeOf))];
  return reasons.length === 0 ? t('app.loadPartError') : t('app.loadPartRefused', { reason: reasons.join(' ') });
};

/** Cat asteapta anuntul: ecranul afla de eroare la un pas dupa cache, iar anuntul comun ar clipi inaintea mesajului propriu (UI-12). */
export const reloadErrorDelay = 200;

/**
 * Ecranul isi pastreaza datele si formularele cand o recitire esueaza (UI-12, UI-18), deci starea si versiunea de pe el pot fi vechi,
 * iar actiunea urmatoare ar fi refuzata fara o cauza vizibila. La fel o lista de alegere care nu s-a citit niciodata: selectorul ramane gol,
 * iar formularul cere un camp care nu se poate completa. Anuntul sta o singura data, in cadrul aplicatiei, pentru toate ecranele; cele care
 * isi arata singure eroarea (`LoadError`) nu o primesc de doua ori.
 */
export function ReloadError() {
  const queryClient = useQueryClient();
  const cache = queryClient.getQueryCache();
  // Numai semnul ca s-a schimbat ceva in erorile de pe ecran; ce e de spus se judeca dupa ce ecranul si-a desenat mesajele.
  const failures = useSyncExternalStore(
    useCallback(
      (listener: () => void) => {
        const leaveCache = cache.subscribe(notifyManager.batchCalls(listener));
        const leaveErrors = loadErrors.subscribe(listener);
        return () => {
          leaveCache();
          leaveErrors();
        };
      },
      [cache],
    ),
    () => {
      const failed = cache.getAll().filter(isFailed);
      return failed.length === 0 ? '' : JSON.stringify([failed.map((query) => [query.queryHash, query.state.errorUpdateCount]), loadErrors.shown()]);
    },
  );
  const [notice, setNotice] = useState<string | undefined>();
  useEffect(() => {
    // Anuntul de care nu mai e nevoie pleaca pe loc, ca sa nu stea langa mesajul propriu al ecranului; unul nou isi asteapta intarzierea.
    const isNeeded = failures !== '' && judge(cache) !== undefined;
    const timer = setTimeout(() => setNotice(isNeeded ? judge(cache) : undefined), isNeeded ? reloadErrorDelay : 0);
    return () => clearTimeout(timer);
  }, [cache, failures]);
  if (failures === '' || notice === undefined) {
    return null;
  }
  return (
    <div className="banner error reload-error" role="alert">
      {notice}{' '}
      <button
        type="button"
        className="btn ghost"
        onClick={() => void queryClient.refetchQueries({ predicate: (query) => isFailed(query) && !isExpected(query) })}
      >
        {t('app.retry')}
      </button>
    </div>
  );
}
