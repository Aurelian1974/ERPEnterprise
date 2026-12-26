import { useCallback, useEffect, useState, useSyncExternalStore } from 'react';
import { notifyManager, useQueryClient, type Query, type QueryCache } from '@tanstack/react-query';
import { t } from '../i18n';
import { loadErrors } from './LoadError';

/** Citirile ecranului a caror ultima incercare a esuat; cele din fundal ale cadrului (`meta.background`) nu tin de ecran. */
const isFailed = (query: Query) => query.isActive() && query.state.status === 'error' && query.meta?.background !== true;
/** Date afisate care nu s-au putut reciti. */
const isStale = (query: Query) => isFailed(query) && query.state.data !== undefined;

/**
 * Exista date vechi despre care ecranul nu spune nimic. `LoadError` primeste numai textul erorii, nu si citirea, deci se socotesc la un
 * loc: erorile din pagina acopera intai citirile care n-au adus niciodata date (ecranul le arata mereu, si in taburile ascunse), iar din
 * cele vizibile, ce ramane acopera datele vechi. O eroare ascunsa sau a altei citiri nu mai tine deci locul anuntului.
 */
const hasUntold = (cache: QueryCache) => {
  const failed = cache.getAll().filter(isFailed);
  const stale = failed.filter(isStale).length;
  const { visible, hidden } = loadErrors.count();
  const neverLoaded = Math.max(0, failed.length - stale - hidden);
  return stale > Math.max(0, visible - neverLoaded);
};

/** Cat asteapta anuntul: ecranul afla de eroare la un pas dupa cache, iar anuntul comun ar clipi inaintea mesajului propriu (UI-12). */
export const reloadErrorDelay = 200;

/**
 * Ecranul isi pastreaza datele si formularele cand o recitire esueaza (UI-12, UI-18), deci starea si versiunea de pe el pot fi vechi,
 * iar actiunea urmatoare ar fi refuzata fara o cauza vizibila. Anuntul sta o singura data, in cadrul aplicatiei, pentru toate ecranele;
 * cele care isi arata singure eroarea (`LoadError`) nu o primesc de doua ori.
 */
export function ReloadError() {
  const queryClient = useQueryClient();
  const cache = queryClient.getQueryCache();
  const isUntold = useSyncExternalStore(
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
    () => hasUntold(cache),
  );
  const [isDue, setIsDue] = useState(false);
  useEffect(() => {
    if (!isUntold) {
      return undefined;
    }
    const timer = setTimeout(() => setIsDue(true), reloadErrorDelay);
    return () => {
      clearTimeout(timer);
      setIsDue(false);
    };
  }, [isUntold]);
  if (!isUntold || !isDue) {
    return null;
  }
  return (
    <div className="banner error reload-error" role="alert">
      {t('app.reloadError')}{' '}
      <button type="button" className="btn ghost" onClick={() => void queryClient.refetchQueries({ predicate: isStale })}>
        {t('app.retry')}
      </button>
    </div>
  );
}
