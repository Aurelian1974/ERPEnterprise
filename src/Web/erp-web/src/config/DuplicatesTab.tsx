import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { errorMessage, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';

type Entity = 1 | 2;

/** Ce se muta si ce ramane la unire (02.01, 3.6 punctul 7; N5.4-N5.7), dupa tipul inregistrarii. */
export const MERGE_EFFECTS: Readonly<Record<Entity, { readonly moves: readonly TextKey[]; readonly stays: readonly TextKey[] }>> = {
  1: {
    moves: ['dup.moves.partners.1', 'dup.moves.partners.2', 'dup.moves.partners.3', 'dup.moves.partners.4', 'dup.moves.partners.5'],
    stays: ['dup.stays.partners.1', 'dup.stays.partners.2'],
  },
  2: {
    moves: ['dup.moves.items.1', 'dup.moves.items.2', 'dup.moves.items.3', 'dup.moves.items.4'],
    stays: ['dup.stays.items.1', 'dup.stays.items.2'],
  },
};

/** Motivele perechii in romana („denumire, e-mail”). */
export function reasonsText(reasons: string): string {
  return reasons
    .split(',')
    .filter((r) => r !== '')
    .map((r) => t(`dup.reason.${r}` as TextKey))
    .join(', ');
}

/**
 * Configurare › Dubluri (02.01, 3.6 punctul 7): perechile posibile de parteneri sau articole dublate, cu motivul; „Unește” muta
 * datele inregistrarii renuntate pe cea pastrata si o dezactiveaza (ireversibil), „Nu sunt dubluri” ascunde perechea.
 */
export function DuplicatesTab({ user }: { readonly user: CurrentUser }) {
  const canPartners = user.permissions.includes('Core.Partner.Manage');
  const canItems = user.permissions.includes('Core.Item.Manage');
  const [entity, setEntity] = useState<Entity>(canPartners ? 1 : 2);
  const [confirm, setConfirm] = useState<{ keep: number; remove: number; keepName: string; removeName: string } | undefined>();
  const { busy, error, setError, run } = useServerAction(['core', 'duplicates', entity], entity === 1 ? ['core', 'partners'] : ['core', 'items']);
  const query = useQuery({
    queryKey: ['core', 'duplicates', entity],
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/duplicates/{entityType}', { params: { path: { entityType: entity } }, signal })),
  });

  const closeConfirm = () => setConfirm(undefined);
  const merge = (keep: number, remove: number) =>
    run(
      async () => {
        const body = { keepId: keep, removeId: remove };
        return unwrap(entity === 1 ? await api.POST('/api/core/duplicates/1/merge', { body }) : await api.POST('/api/core/duplicates/2/merge', { body }));
      },
      'dup.merged',
      closeConfirm,
    );
  const ignore = (first: number, second: number) =>
    run(
      async () => {
        const body = { firstId: first, secondId: second };
        return unwrap(entity === 1 ? await api.POST('/api/core/duplicates/1/ignore', { body }) : await api.POST('/api/core/duplicates/2/ignore', { body }));
      },
      'dup.ignored',
      closeConfirm,
    );

  return (
    <section className="card duplicates" aria-labelledby="dup-title">
      <div className="card-head">
        <h2 id="dup-title">{t('dup.title')}</h2>
        <div className="chips-row">
          {canPartners && (
            <button
              type="button"
              className={entity === 1 ? 'chip on' : 'chip'}
              aria-pressed={entity === 1}
              onClick={() => {
                setEntity(1);
                setConfirm(undefined);
              }}
            >
              {t('dup.partners')}
            </button>
          )}
          {canItems && (
            <button
              type="button"
              className={entity === 2 ? 'chip on' : 'chip'}
              aria-pressed={entity === 2}
              onClick={() => {
                setEntity(2);
                setConfirm(undefined);
              }}
            >
              {t('dup.items')}
            </button>
          )}
        </div>
      </div>
      <p className="muted small">{t(entity === 1 ? 'dup.hint.partners' : 'dup.hint.items')}</p>
      {confirm === undefined && <ErrorBanner message={error} />}
      {query.isError && <LoadError message={errorMessage(query.error, t('app.loadError'))} onRetry={() => void query.refetch()} />}
      {confirm !== undefined && (
        <div className="banner warn" role="alertdialog" aria-label={t('dup.confirmTitle')}>
          <p>{t('dup.confirm', { remove: confirm.removeName, keep: confirm.keepName })}</p>
          <p className="small">
            <strong>{t('dup.moves')}</strong>
          </p>
          <ul className="small">
            {MERGE_EFFECTS[entity].moves.map((k) => (
              <li key={k}>{t(k)}</li>
            ))}
          </ul>
          <p className="small">
            <strong>{t('dup.stays')}</strong>
          </p>
          <ul className="small">
            {MERGE_EFFECTS[entity].stays.map((k) => (
              <li key={k}>{t(k)}</li>
            ))}
          </ul>
          {error !== undefined && <ErrorBanner message={`${t('dup.refused')} ${error}`} />}
          <div className="actions">
            <button
              type="button"
              className="btn ghost"
              onClick={() => {
                setConfirm(undefined);
                setError(undefined);
              }}
            >
              {t('common.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={() => void merge(confirm.keep, confirm.remove)}>
              {t('dup.mergeNow')}
            </button>
          </div>
        </div>
      )}
      {query.data !== undefined && query.data.length === 0 && <p className="muted">{t('dup.none')}</p>}
      {query.data !== undefined && query.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('dup.first')}</th>
              <th scope="col">{t('dup.second')}</th>
              <th scope="col">{t('dup.reasons')}</th>
              <th scope="col">{t('dup.actions')}</th>
            </tr>
          </thead>
          <tbody>
            {query.data.map((p) => (
              <tr key={`${p.firstId}-${p.secondId}`}>
                <td>
                  <strong>{p.firstName}</strong>
                  <div className="muted small">
                    {p.firstCode}
                    {p.firstFiscalCode == null ? '' : ` · ${p.firstFiscalCode}`}
                  </div>
                </td>
                <td>
                  <strong>{p.secondName}</strong>
                  <div className="muted small">
                    {p.secondCode}
                    {p.secondFiscalCode == null ? '' : ` · ${p.secondFiscalCode}`}
                  </div>
                </td>
                <td>{reasonsText(p.reasons)}</td>
                <td className="dup-actions">
                  <button
                    type="button"
                    className="btn ghost small"
                    disabled={busy}
                    onClick={() => {
                      setError(undefined);
                      setConfirm({ keep: p.firstId, remove: p.secondId, keepName: p.firstName, removeName: p.secondName });
                    }}
                  >
                    {t('dup.keepFirst')}
                  </button>
                  <button
                    type="button"
                    className="btn ghost small"
                    disabled={busy}
                    onClick={() => {
                      setError(undefined);
                      setConfirm({ keep: p.secondId, remove: p.firstId, keepName: p.secondName, removeName: p.firstName });
                    }}
                  >
                    {t('dup.keepSecond')}
                  </button>
                  <button type="button" className="btn ghost small" disabled={busy} onClick={() => void ignore(p.firstId, p.secondId)}>
                    {t('dup.notDuplicate')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
