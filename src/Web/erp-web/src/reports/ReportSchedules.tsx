import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import type { DiscardScope } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { useUsers } from '../users/userApi';
import {
  FileFormat,
  Frequency,
  RunStatus,
  scheduleApi,
  scheduleKeys,
  scheduleTime,
  useReportSchedules,
  type ReportSchedule,
  type SaveSchedule,
} from './reportSchedulesApi';

const DAYS = [1, 2, 3, 4, 5, 6, 7] as const;
const DAY_KEYS = [
  'reports.sched.day1',
  'reports.sched.day2',
  'reports.sched.day3',
  'reports.sched.day4',
  'reports.sched.day5',
  'reports.sched.day6',
  'reports.sched.day7',
] as const;
const STATUS_KEYS: Record<number, 'reports.sched.status1' | 'reports.sched.status2' | 'reports.sched.status3' | 'reports.sched.status4'> = {
  [RunStatus.Sent]: 'reports.sched.status1',
  [RunStatus.Skipped]: 'reports.sched.status2',
  [RunStatus.Partial]: 'reports.sched.status3',
  [RunStatus.Failed]: 'reports.sched.status4',
};

/** O descriere scurta a programarii: „Zilnic la 09:00”, „Luni la 08:30”, „Ziua 15 a lunii la 10:00”. */
export function scheduleSummary(s: Pick<ReportSchedule, 'frequency' | 'runTime' | 'dayOfWeek' | 'dayOfMonth'>): string {
  if (s.frequency === Frequency.Weekly && s.dayOfWeek !== null) {
    return t('reports.sched.summaryWeekly', { day: t(DAY_KEYS[s.dayOfWeek - 1] ?? 'reports.sched.day1'), time: s.runTime });
  }
  if (s.frequency === Frequency.Monthly && s.dayOfMonth !== null) {
    return t('reports.sched.summaryMonthly', { day: s.dayOfMonth, time: s.runTime });
  }
  return t('reports.sched.summaryDaily', { time: s.runTime });
}

const formatLabel = (format: number) => (format === FileFormat.Pdf ? 'PDF' : format === FileFormat.Csv ? 'CSV' : 'Excel');

/**
 * Programarea trimiterii unei vizualizari pe email (02.01, 3.5; A4.3): lista programarilor cu bifa „Activa”, ultimul rezultat, stergerea si formularul
 * de programare noua (frecventa, ora, format, destinatari). Raportul ajunge la fiecare destinatar doar cu ce are dreptul sa vada.
 */
export function ReportSchedules({ viewId, scope }: { readonly viewId: number; /** Raza gărzii programării începute. */ readonly scope?: DiscardScope }) {
  const schedules = useReportSchedules(viewId, true);
  const { busy, error, setError, run } = useServerAction(scheduleKeys.all);
  const [adding, setAdding] = useState(false);

  return (
    <section className="report-schedules" aria-label={t('reports.sched.title')}>
      <h3>{t('reports.sched.title')}</h3>
      <ErrorBanner message={error} />
      {schedules.isLoadingError && <LoadError message={problemText(schedules.error)} onRetry={() => void schedules.refetch()} />}
      {schedules.data?.length === 0 && !adding && <p className="muted">{t('reports.sched.none')}</p>}
      <ul className="report-schedule-list">
        {(schedules.data ?? []).map((s) => (
          <li key={s.id}>
            <label>
              <input
                type="checkbox"
                checked={s.isActive}
                disabled={busy}
                aria-label={`${t('reports.sched.active')}: ${scheduleSummary(s)}`}
                onChange={(e) => {
                  const isActive = e.target.checked;
                  void run(() => scheduleApi.setActive(s.id, isActive), isActive ? 'reports.sched.activated' : 'reports.sched.deactivated');
                }}
              />{' '}
              {t('reports.sched.active')}
            </label>
            <span className={s.isActive ? '' : 'muted'}>
              {scheduleSummary(s)} · {formatLabel(s.format)} · {s.recipients.map((r) => r.displayName).join(', ')}
              {s.sendOnlyIfRows ? ` · ${t('reports.sched.onlyIfRows')}` : ''}
            </span>
            {s.isActive && s.nextRunAt !== null && <span className="muted"> · {t('reports.sched.next', { when: scheduleTime(s.nextRunAt) })}</span>}
            {s.lastRunAt !== null && s.lastStatus !== null && (
              <span className="muted">
                {' '}
                · {t('reports.sched.last', { when: scheduleTime(s.lastRunAt), status: t(STATUS_KEYS[s.lastStatus] ?? 'reports.sched.status4') })}
              </span>
            )}
            <button type="button" className="btn small ghost" disabled={busy} onClick={() => void run(() => scheduleApi.remove(s.id), 'reports.sched.deleted')}>
              {t('reports.views.delete')}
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
          {t('reports.sched.add')}
        </button>
      )}
      {adding && (
        <ScheduleForm
          viewId={viewId}
          scope={scope}
          busy={busy}
          onSave={(body) =>
            void run(
              () => scheduleApi.save(body),
              'reports.sched.saved',
              () => setAdding(false),
            )
          }
          onCancel={() => setAdding(false)}
        />
      )}
    </section>
  );
}

/** Programarea nouă: „Anulează” și salvarea o demontează, deci ce s-a ales în ea nu mai e o modificare nesalvată. */
function ScheduleForm({
  viewId,
  scope,
  busy,
  onSave,
  onCancel,
}: {
  readonly viewId: number;
  readonly scope: DiscardScope | undefined;
  readonly busy: boolean;
  readonly onSave: (body: SaveSchedule) => void;
  readonly onCancel: () => void;
}) {
  const [frequency, setFrequency] = useState<number>(Frequency.Daily);
  const [time, setTime] = useState('09:00');
  const [dayOfWeek, setDayOfWeek] = useState(1);
  const [dayOfMonth, setDayOfMonth] = useState(1);
  const [format, setFormat] = useState<number>(FileFormat.Pdf);
  const [onlyIfRows, setOnlyIfRows] = useState(false);
  const [search, setSearch] = useState('');
  const [recipients, setRecipients] = useState<Record<number, string>>({});
  const users = useUsers({ search, page: 1 });
  useDraftGuard([frequency, time, dayOfWeek, dayOfMonth, format, onlyIfRows, recipients], scope);

  const create = () =>
    onSave({
      id: null,
      reportViewId: viewId,
      frequency,
      runTime: time,
      dayOfWeek: frequency === Frequency.Weekly ? dayOfWeek : null,
      dayOfMonth: frequency === Frequency.Monthly ? dayOfMonth : null,
      format,
      sendOnlyIfRows: onlyIfRows,
      isActive: true,
      recipientIds: Object.keys(recipients).map(Number),
      rowVersion: null,
    });

  const toggle = (id: number, name: string, checked: boolean) => {
    setRecipients((current) => {
      const others = Object.fromEntries(Object.entries(current).filter(([key]) => Number(key) !== id));
      return checked ? { ...others, [id]: name } : others;
    });
  };

  return (
    <div className="report-schedule-form">
      <label>
        {t('reports.sched.frequency')}{' '}
        <select value={frequency} onChange={(e) => setFrequency(Number(e.target.value))}>
          <option value={Frequency.Daily}>{t('reports.sched.daily')}</option>
          <option value={Frequency.Weekly}>{t('reports.sched.weekly')}</option>
          <option value={Frequency.Monthly}>{t('reports.sched.monthly')}</option>
        </select>
      </label>
      {frequency === Frequency.Weekly && (
        <select aria-label={t('reports.sched.weekday')} value={dayOfWeek} onChange={(e) => setDayOfWeek(Number(e.target.value))}>
          {DAYS.map((d) => (
            <option key={d} value={d}>
              {t(DAY_KEYS[d - 1] ?? 'reports.sched.day1')}
            </option>
          ))}
        </select>
      )}
      {frequency === Frequency.Monthly && (
        <label>
          {t('reports.sched.monthDay')} <input type="number" min={1} max={28} value={dayOfMonth} onChange={(e) => setDayOfMonth(Number(e.target.value))} />
        </label>
      )}
      <label>
        {t('reports.sched.time')} <input type="time" value={time} onChange={(e) => setTime(e.target.value)} />
      </label>
      <label>
        {t('reports.sched.format')}{' '}
        <select value={format} onChange={(e) => setFormat(Number(e.target.value))}>
          <option value={FileFormat.Pdf}>PDF</option>
          <option value={FileFormat.Excel}>Excel</option>
          <option value={FileFormat.Csv}>CSV</option>
        </select>
      </label>
      <label>
        <input type="checkbox" checked={onlyIfRows} onChange={(e) => setOnlyIfRows(e.target.checked)} /> {t('reports.sched.onlyIfRows')}
      </label>
      <fieldset className="report-schedule-recipients">
        <legend>{t('reports.sched.recipients')}</legend>
        <input
          type="search"
          aria-label={t('reports.sched.searchUser')}
          placeholder={t('reports.sched.searchUser')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        {Object.entries(recipients).map(([id, name]) => (
          <label key={`chosen-${id}`}>
            <input type="checkbox" checked onChange={() => toggle(Number(id), name, false)} /> {name}
          </label>
        ))}
        {users.isLoadingError && <LoadError message={problemText(users.error)} onRetry={() => void users.refetch()} />}
        {(users.data?.items ?? [])
          .filter((u) => u.isActive && u.email !== null && !(u.id in recipients))
          .map((u) => (
            <label key={u.id}>
              <input type="checkbox" checked={false} onChange={() => toggle(u.id, u.displayName, true)} /> {u.displayName}{' '}
              <span className="muted">{u.email}</span>
            </label>
          ))}
      </fieldset>
      <p className="muted">{t('reports.sched.rightsNote')}</p>
      <button type="button" className="btn primary" disabled={busy || Object.keys(recipients).length === 0} onClick={create}>
        {t('common.save')}
      </button>
      <button type="button" className="btn ghost" disabled={busy} onClick={onCancel}>
        {t('common.cancel')}
      </button>
    </div>
  );
}
