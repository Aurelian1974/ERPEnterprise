import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges, type DiscardScope } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useRereadOnRefusal } from '../components/useRereadOnRefusal';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { ReportSchedules } from './ReportSchedules';
import { parseViewState, reportViewApi, reportViewKeys, useReportViews, useShareRoles, type ReportView, type SaveView } from './reportViewsApi';

/**
 * Raza formularelor de aici (vizualizarea și programarea ei): alt formular început pe ecranul raportului nu intră în întrebarea lor, iar un
 * ecran care schimbă raportul de sub vizualizări întreabă numai de ele.
 */
export const SAVED_VIEWS: DiscardScope = 'card:saved-views';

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
  const queryClient = useQueryClient();
  const views = useReportViews(reportCode);
  const user = useCurrentUser();
  const { busy, error, setError, run } = useServerAction(reportViewKeys.report(reportCode));
  // Vizualizarea schimbată din altă fereastră: formularul redeschis după refuz pleacă de la versiunea ei de acum.
  const write = useRereadOnRefusal(reportViewKeys.report(reportCode));
  // undefined = nealeasa inca: se foloseste vizualizarea implicita proprie, daca exista (derivata, nu copiata in stare).
  const [picked, setPicked] = useState<number | null | undefined>(undefined);
  // Actualizarea suprascrie vizualizarea aleasa, cu versiunea de la deschiderea formularului (si o poate redenumi); „Salvează vizualizarea” creează alta.
  const [editing, setEditing] = useState<ReportView | 'new' | undefined>();
  const [scheduling, setScheduling] = useState(false);
  const [round, setRound] = useState(0);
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

  const choose = (id: number | null) =>
    unsavedChanges.whenDiscarded(() => {
      setPicked(id);
      setEditing(undefined);
      const view = list.find((v) => v.id === id);
      const restored = parseViewState(view?.filtersJson, isState);
      if (restored !== undefined) onApply(restored);
    }, SAVED_VIEWS);

  // Sub un formular deschis, vizualizarea implicita devine alegere: alta implicita, sosita la recitire, l-ar muta pe ea.
  const startEdit = (form: ReportView | 'new') => {
    setError(undefined);
    setPicked(selected);
    setEditing(form);
  };
  // Vizualizarea noua devine cea aleasa, deci programarea inceputa la cea veche s-ar inchide odata cu salvarea.
  const startNew = () => unsavedChanges.whenDiscarded(() => startEdit('new'), SAVED_VIEWS);

  const submit = async (view: Pick<SaveView, 'name' | 'isDefault' | 'sharedWithRoleId'>, markClean: () => void) => {
    const target = editing === 'new' ? undefined : editing;
    const answers: number[] = [];
    const filtersJson = JSON.stringify(state);
    await run(
      () => write(() => reportViewApi.save({ ...view, id: target?.id ?? null, reportCode, filtersJson, rowVersion: target?.rowVersion ?? null })),
      'reports.views.saved',
      ({ id, rowVersion, formerDefault }) => {
        markClean();
        // Daca recitirea esueaza, modificarea urmatoare pleaca de la ce s-a salvat acum, nu de la versiunea veche.
        queryClient.setQueryData<readonly ReportView[]>(reportViewKeys.report(reportCode), (views) =>
          views?.map((v) => {
            if (v.id === id) return { ...v, ...view, filtersJson, rowVersion };
            return v.id === formerDefault?.id ? { ...v, isDefault: false, rowVersion: formerDefault.rowVersion } : v;
          }),
        );
        answers.push(id);
      },
    );
    // Dupa recitire: pana atunci lista nu are vizualizarea noua si alegerea s-ar arata goala.
    for (const id of answers) {
      setPicked(id);
      setEditing(undefined);
    }
  };

  const drop = (view: ReportView) =>
    unsavedChanges.whenDiscarded(() => {
      // Programarea la care s-a renuntat se goleste si daca stergerea e refuzata.
      setRound((n) => n + 1);
      void run(() => reportViewApi.remove(view.id), 'reports.views.deleted').then((done) => {
        if (done === true) {
          setPicked(null);
        }
      });
    }, SAVED_VIEWS);

  const toggleSchedules = () => {
    if (scheduling) {
      unsavedChanges.whenDiscarded(() => setScheduling(false), SAVED_VIEWS);
    } else {
      setPicked(selected);
      setScheduling(true);
    }
  };

  const owned = current?.isOwner === true;
  const canSchedule = user.data?.permissions.includes('Core.ReportSchedule.Manage') === true;
  return (
    <div className="saved-views" role="group" aria-label={t('reports.views.title')}>
      <label>
        <span className="muted">{t('reports.views.title')}</span>{' '}
        <select value={selected ?? ''} onChange={(e) => choose(e.target.value === '' ? null : Number(e.target.value))}>
          <option value="">{t('reports.views.none')}</option>
          {list.map((v) => (
            <option key={v.id} value={v.id}>
              {v.name}
              {v.isDefault ? ` ★` : ''}
              {v.isOwner ? '' : ` (${v.ownerName})`}
            </option>
          ))}
        </select>
      </label>
      {views.isLoadingError && <LoadError message={problemText(views.error)} onRetry={() => void views.refetch()} />}
      {editing === undefined && (
        <>
          <button type="button" className="btn" disabled={busy} onClick={startNew}>
            {t('reports.views.saveNew')}
          </button>
          {owned && (
            <button type="button" className="btn" disabled={busy} onClick={() => startEdit(current)}>
              {t('reports.views.update')}
            </button>
          )}
          {owned && (
            <button type="button" className="btn ghost" disabled={busy} onClick={() => drop(current)}>
              {t('reports.views.delete')}
            </button>
          )}
          {owned && canSchedule && (
            <button type="button" className="btn" aria-expanded={scheduling} onClick={toggleSchedules}>
              {t('reports.sched.button')}
            </button>
          )}
        </>
      )}
      {editing !== undefined && (
        <ViewForm
          key={editing === 'new' ? 'new' : editing.id}
          view={editing === 'new' ? undefined : editing}
          companyId={user.data?.companyId ?? 0}
          busy={busy}
          onSave={(view, markClean) => void submit(view, markClean)}
          onCancel={() => setEditing(undefined)}
        />
      )}
      <ErrorBanner message={error} />
      {owned && canSchedule && scheduling && editing !== 'new' && <ReportSchedules key={`${current.id}-${round}`} viewId={current.id} scope={SAVED_VIEWS} />}
    </div>
  );
}

/** Numele, implicita si partajarea unei vizualizari: noua sau, cu `view`, cea aleasa. */
function ViewForm({
  view,
  companyId,
  busy,
  onSave,
  onCancel,
}: {
  readonly view: ReportView | undefined;
  readonly companyId: number;
  readonly busy: boolean;
  readonly onSave: (view: Pick<SaveView, 'name' | 'isDefault' | 'sharedWithRoleId'>, markClean: () => void) => void;
  readonly onCancel: () => void;
}) {
  const [name, setName] = useState(view?.name ?? '');
  const [isDefault, setIsDefault] = useState(view?.isDefault ?? false);
  const [roleId, setRoleId] = useState<number | null>(view?.sharedWithRoleId ?? null);
  const roles = useShareRoles(companyId, true);
  const guard = useDraftGuard([name, isDefault, roleId], SAVED_VIEWS);
  return (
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
        <select aria-label={t('reports.views.share')} value={roleId ?? ''} onChange={(e) => setRoleId(e.target.value === '' ? null : Number(e.target.value))}>
          <option value="">{t('reports.views.private')}</option>
          {roles.data.map((r) => (
            <option key={r.id} value={r.id}>
              {t('reports.views.sharedWith', { role: r.name })}
            </option>
          ))}
        </select>
      )}
      <button
        type="button"
        className="btn primary"
        disabled={busy || name.trim() === ''}
        onClick={() => onSave({ name: name.trim(), isDefault, sharedWithRoleId: roleId }, guard.markClean)}
      >
        {t('common.save')}
      </button>
      <button type="button" className="btn ghost" disabled={busy} onClick={onCancel}>
        {t('common.cancel')}
      </button>
    </span>
  );
}
