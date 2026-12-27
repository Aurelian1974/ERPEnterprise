import { useEffect, type Dispatch, type SetStateAction } from 'react';
import { t } from '../i18n';

/**
 * Refuzul „schimbat între timp de altcineva” (`app.changedByOther`), pus de ecranele fără versiune pe server, ține cât conflictul: când câmpul
 * ajunge la valoarea colegului, nu mai e nimic de salvat, deci nici o altă trimitere care să șteargă eroarea. Celelalte erori rămân.
 */
export function useConflictError(isChanged: boolean, setError: Dispatch<SetStateAction<string | undefined>>) {
  useEffect(() => {
    if (!isChanged) return undefined;
    return () => setError((error) => (error === t('app.changedByOther') ? undefined : error));
  }, [isChanged, setError]);
}
