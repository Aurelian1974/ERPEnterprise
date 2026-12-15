import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { formatDate } from '../format/date';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { useSubstituteActions, useSubstitutes } from './substitutesApi';
import { useUsers } from './userApi';
import { isoToday } from './userModel';

/**
 * Inlocuitorii aprobatorului pe perioada (02.01, 3.4; A2): lista cu perioadele (cea in curs e marcata) si formularul unei inlocuiri noi. Pe perioada ei,
 * inlocuitorul vede si decide documentele aprobatorului in Achizitii si Finante; decizia ramane inregistrata „in locul” aprobatorului.
 */
export function SubstitutesPanel({ userId, active }: { readonly userId: number; readonly active: boolean }) {
  const substitutes = useSubstitutes(userId, active);
  const { save, remove } = useSubstituteActions();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [adding, setAdding] = useState(false);
  const [search, setSearch] = useState('');
  const [chosen, setChosen] = useState<{ readonly id: number; readonly name: string } | undefined>();
  const [from, setFrom] = useState(isoToday());
  const [to, setTo] = useState(isoToday());
  const [reason, setReason] = useState('');
  const users = useUsers({ search, page: 1 });
  const busy = save.isPending || remove.isPending;

  const run = async (work: () => Promise<unknown>, done: string) => {
    setError(undefined);
    try {
      await work();
      notify(done);
      return true;
    } catch (e) {
      setError(problemText(e));
      return false;
    }
  };

  const create = async () => {
    if (chosen === undefined) {
      return;
    }
    const ok = await run(
      () =>
        save.mutateAsync({
          id: null,
          userId,
          substituteUserId: chosen.id,
          validFrom: from,
          validTo: to,
          reason: reason.trim() === '' ? null : reason.trim(),
          rowVersion: null,
        }),
      t('substitutes.saved'),
    );
    if (ok) {
      setAdding(false);
      setChosen(undefined);
      setSearch('');
      setReason('');
    }
  };

  const rows = substitutes.data ?? [];
  return (
    <section className="substitutes" aria-label={t('substitutes.title')}>
      <h3>{t('substitutes.title')}</h3>
      <p className="muted">{t('substitutes.note')}</p>
      <ErrorBanner message={error} />
      {rows.length === 0 && !adding && <p className="muted">{t('substitutes.none')}</p>}
      <ul className="substitute-list">
        {rows.map((s) => (
          <li key={s.id}>
            <strong>{s.substituteName}</strong>
            <span>
              {' '}
              · {formatDate(new Date(s.validFrom))} – {formatDate(new Date(s.validTo))}
            </span>
            {s.isCurrent && <span className="badge"> {t('substitutes.current')}</span>}
            {s.reason !== null && <span className="muted"> · {s.reason}</span>}
            <button
              type="button"
              className="btn small ghost"
              disabled={busy}
              onClick={() => void run(() => remove.mutateAsync(s.id), t('substitutes.deleted'))}
            >
              {t('substitutes.delete')}
            </button>
          </li>
        ))}
      </ul>
      {!adding && (
        <button
          type="button"
          className="btn"
          disabled={busy}
          onClick={() => {
            setError(undefined);
            setAdding(true);
          }}
        >
          {t('substitutes.add')}
        </button>
      )}
      {adding && (
        <div className="substitute-form">
          <label>
            {t('substitutes.user')} <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t('substitutes.searchUser')} />
          </label>
          {chosen !== undefined && <p>{t('substitutes.chosen', { name: chosen.name })}</p>}
          <ul className="substitute-candidates">
            {(users.data?.items ?? [])
              .filter((u) => u.isActive && u.id !== userId)
              .map((u) => (
                <li key={u.id}>
                  <button
                    type="button"
                    className="btn small ghost"
                    aria-pressed={chosen?.id === u.id}
                    onClick={() => setChosen({ id: u.id, name: u.displayName })}
                  >
                    {u.displayName}
                  </button>
                </li>
              ))}
          </ul>
          <label>
            {t('substitutes.from')} <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
          </label>
          <label>
            {t('substitutes.to')} <input type="date" value={to} min={from} onChange={(e) => setTo(e.target.value)} />
          </label>
          <label>
            {t('substitutes.reason')} <input type="text" maxLength={200} value={reason} onChange={(e) => setReason(e.target.value)} />
          </label>
          <button type="button" className="btn primary" disabled={busy || chosen === undefined || to < from} onClick={() => void create()}>
            {t('common.save')}
          </button>
          <button type="button" className="btn ghost" disabled={busy} onClick={() => setAdding(false)}>
            {t('common.cancel')}
          </button>
        </div>
      )}
    </section>
  );
}
