import { isRouteErrorResponse, Link, useRouteError } from 'react-router';
import { t } from '../i18n';

/**
 * Eroarea neprevazuta a unui ecran (randare sau incarcare): in locul paginii goale, mesajul, detaliul tehnic si reincarcarea. Sub AppShell
 * meniul ramane; pe ruta radacina (eroare in shell) apare singura.
 */
export function RouteErrorPage() {
  const error = useRouteError();
  const detail = isRouteErrorResponse(error) ? `${error.status} ${error.statusText}` : error instanceof Error ? error.message : String(error);
  return (
    <div className="page" role="alert">
      <h1>{t('routeError.title')}</h1>
      <p className="sub2">{t('routeError.text')}</p>
      <pre className="muted small route-error-detail">{detail}</pre>
      <p className="actions">
        <button type="button" className="btn primary" onClick={() => window.location.reload()}>
          {t('routeError.reload')}
        </button>
        <Link to="/">{t('notFound.back')}</Link>
      </p>
    </div>
  );
}
