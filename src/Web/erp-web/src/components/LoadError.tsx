import { t } from '../i18n';

/** Eroarea de incarcare a unui ecran sau a unei fise, cu reincercare (erorile nu se inghit, AGENTS.md). */
export function LoadError({ message, onRetry }: { readonly message?: string | undefined; readonly onRetry: () => void }) {
  return (
    <div className="banner error" role="alert">
      {message ?? t('app.loadError')}{' '}
      <button type="button" className="btn ghost" onClick={onRetry}>
        {t('app.retry')}
      </button>
    </div>
  );
}
