import { useEffect, useRef, useState } from 'react';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { ReportSchedules } from './ReportSchedules';
import { parseViewState, useReportViewActions, useReportViews, useShareRoles } from './reportViewsApi';

interface Props<T> {
  /** Codul raportului, de forma modul.Raport (de exemplu purch.Spend). */
  readonly reportCode: string;
  /** Starea curenta a filtrelor, serializata in vizualizare. */
  readonly state: T;
  /** Aplica o stare salvata pe ecran. */
  readonly onApply: (state: T) => void;
  /** Verifica forma unei stari citite din JSON (o vizualizare veche sau stricata se ignora). */
  readonly isState: (value: unknown) => value is T;
}

/**
 * Vizualizarile salvate ale unui raport (02.01, 3.5; A4.1): alegerea unei vizualizari, salvarea starii curente ca vizualizare noua sau peste cea aleasa,
 * partajarea pe un rol, vizualizarea implicita (aplicata la deschidere) si stergerea. Doar proprietarul modifica sau sterge.
 */
export function SavedViews<T>({ reportCode, state, onApply, isState }: Props<T>) {
  const views = useReportViews(reportCode);
  const user = useCurrentUser();
  const { save, remove } = useReportViewActions(reportCode);
  const { notify } = useNotifier();
  // undefined = nealeasa inca: se foloseste vizualizarea implicita proprie, daca exista (derivata, nu copiata in stare).
  const [picked, setPicked] = useState<number | null | undefined>(undefined);
  const [editing, setEditing] = useState(false);
  // Actualizarea suprascrie vizualizarea aleasa (si o poate redenumi); „Salvează vizualizarea” creează alta.
  const [overwrite, setOverwrite] = useState(false);
  const [scheduling, setScheduling] = useState(false);
  const [name, setName] = useState('');
  const [isDefault, setIsDefault] = useState(false);
  const [roleId, setRoleId] = useState<number | null>(null);
  const [error, setError] = useState<string | undefined>();
  const roles = useShareRoles(user.data?.companyId ?? 0, editing);
  const defaultApplied = useRef(false);

  const list = views.data ?? [];
  const defaultView = list.find((v) => v.isOwner && v.isDefault && parseViewState(v.filtersJson, isState) !== undefined);
  const selected = picked === undefined ? (defaultView?.id ?? null) : picked;
  const current = list.find((v) => v.id === selected);

  // Vizualizarea implicita proprie se aplica o singura data, la prima incarcare (nu la fiecare reincarcare a listei).
  useEffect(() => {
    if (defaultApplied.current || views.data === undefined) return;
    defaultApplied.current = true;
    const restored = parseViewState(views.data.find((v) => v.isOwner && v.isDefault)?.filtersJson, isState);
    if (restored !== undefined) onApply(restored);
  }, [views.data, isState, onApply]);

  const choose = (id: number | null) => {
    setPicked(id);
    setEditing(false);
    const view = list.find((v) => v.id === id);
    const restored = parseViewState(view?.filtersJson, isState);
    if (restored !== undefined) onApply(restored);
  };

  const startEdit = (fromCurrent: boolean) => {
    setError(undefined);
    setOverwrite(fromCurrent);
    setName(fromCurrent && current !== undefined ? current.name : '');
    setIsDefault(fromCurrent && current !== undefined ? current.isDefault : false);
    setRoleId(fromCurrent && current !== undefined ? (current.sharedWithRoleId ?? null) : null);
    setEditing(true);
  };

  const submit = async () => {
    setError(undefined);
    try {
      const id = await save.mutateAsync({
        id: overwrite ? (current?.id ?? null) : null,
        reportCode,
        name: name.trim(),
        filtersJson: JSON.stringify(state),
        sharedWithRoleId: roleId,
        isDefault,
        rowVersion: overwrite ? (current?.rowVersion ?? null) : null,
      });
      setPicked(id);
      setEditing(false);
      notify(t('reports.views.saved'));
    } catch (e) {
      setError(problemText(e));
    }
  };

  const drop = async () => {
    if (current?.id === null || current === undefined) return;
    setError(undefined);
    try {
      await remove.mutateAsync(current.id as number);
      setPicked(null);
      setEditing(false);
      notify(t('reports.views.deleted'));
    } catch (e) {
      setError(problemText(e));
    }
  };

  const owned = current?.isOwner === true;
  const canSchedule = user.data?.permissions.includes('Core.ReportSchedule.Manage') === true;
  const busy = save.isPending || remove.isPending;
  return (
    <div className="saved-views" role="group" aria-label={t('reports.views.title')}>
      <label>
        <span className="muted">{t('reports.views.title')}</span>{' '}
        <select value={selected ?? ''} onChange={(e) => choose(e.target.value === '' ? null : Number(e.target.value))}>
          <option value="">{t('reports.views.none')}</option>
          {list.map((v) => (
            <option key={v.id} value={v.id as number}>
              {v.name}
              {v.isDefault ? ` ★` : ''}
              {v.isOwner ? '' : ` (${v.ownerName})`}
            </option>
          ))}
        </select>
      </label>
      {!editing && (
        <>
          <button type="button" className="btn" disabled={busy} onClick={() => startEdit(false)}>
            {t('reports.views.saveNew')}
          </button>
          {owned && (
            <button type="button" className="btn" disabled={busy} onClick={() => startEdit(true)}>
              {t('reports.views.update')}
            </button>
          )}
          {owned && (
            <button type="button" className="btn ghost" disabled={busy} onClick={() => void drop()}>
              {t('reports.views.delete')}
            </button>
          )}
          {owned && canSchedule && (
            <button type="button" className="btn" aria-expanded={scheduling} onClick={() => setScheduling((v) => !v)}>
              {t('reports.sched.button')}
            </button>
          )}
        </>
      )}
      {editing && (
        <span className="saved-views-form">
          <input
            aria-label={t('reports.views.name')}
            placeholder={t('reports.views.name')}
            value={name}
            maxLength={100}
            onChange={(e) => setName(e.target.value)}
          />
          <label>
            <input type="checkbox" checked={isDefault} onChange={(e) => setIsDefault(e.target.checked)} /> {t('reports.views.default')}
          </label>
          {roles.data !== undefined && (
            <select
              aria-label={t('reports.views.share')}
              value={roleId ?? ''}
              onChange={(e) => setRoleId(e.target.value === '' ? null : Number(e.target.value))}
            >
              <option value="">{t('reports.views.private')}</option>
              {roles.data.map((r) => (
                <option key={r.id} value={r.id}>
                  {t('reports.views.sharedWith', { role: r.name })}
                </option>
              ))}
            </select>
          )}
          <button type="button" className="btn primary" disabled={busy || name.trim() === ''} onClick={() => void submit()}>
            {t('common.save')}
          </button>
          <button type="button" className="btn ghost" disabled={busy} onClick={() => setEditing(false)}>
            {t('common.cancel')}
          </button>
        </span>
      )}
      <ErrorBanner message={error} />
      {owned && canSchedule && scheduling && current?.id !== null && current !== undefined && <ReportSchedules viewId={current.id as number} />}
    </div>
  );
}
