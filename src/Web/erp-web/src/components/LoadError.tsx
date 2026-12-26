import { useLayoutEffect, useRef } from 'react';
import { t } from '../i18n';

const listeners = new Set<() => void>();
const mounted = new Set<HTMLElement>();
const changed = () => {
  for (const listener of listeners) {
    listener();
  }
};

/** Erorile de incarcare din pagina, pentru `ReloadError`: cate se vad si cate stau intr-un tab tinut montat, dar ascuns. */
export const loadErrors = {
  count: (): { readonly visible: number; readonly hidden: number } => {
    const hidden = [...mounted].filter((element) => element.closest('[hidden]') !== null).length;
    return { visible: mounted.size - hidden, hidden };
  },
  subscribe: (listener: () => void): (() => void) => {
    listeners.add(listener);
    return () => listeners.delete(listener);
  },
};

/** Eroarea de incarcare a unui ecran sau a unei fise, cu reincercare (erorile nu se inghit, AGENTS.md). */
export function LoadError({ message, onRetry }: { readonly message?: string | undefined; readonly onRetry: () => void }) {
  const banner = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const element = banner.current;
    if (element === null) {
      return undefined;
    }
    mounted.add(element);
    return () => {
      mounted.delete(element);
      changed();
    };
  }, []);
  // La fiecare randare: tabul care o cuprinde se poate ascunde fara ca eroarea sa se demonteze.
  useLayoutEffect(changed);
  return (
    <div ref={banner} className="banner error" role="alert">
      {message ?? t('app.loadError')}{' '}
      <button type="button" className="btn ghost" onClick={onRetry}>
        {t('app.retry')}
      </button>
    </div>
  );
}
