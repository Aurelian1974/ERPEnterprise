import { useState } from 'react';
import { CircleAlert, CircleCheck, CircleX, Ellipsis, Redo2 } from 'lucide-react';
import { Link, useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { formatAmount } from './cashApi';
import { blocks, closeStepLink, defaultPeriod, runSummary } from './closingModel';
import { downloadFile } from '../api/download';
import { monthName, periodStateKey } from './AccountingPeriodsPage';
import { LoadError } from '../components/LoadError';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { checklistKey, CloseChecklistSettings } from './CloseChecklistSettings';

type Step = components['schemas']['CloseStepDto'];
type Run = components['schemas']['CloseRunDto'];

const periodKeys = { all: ['finance', 'periods'] as const };

/** Alegerea lunii (an si luna), comuna ecranelor de inchidere. */
export function usePeriodPicker() {
  const years = useQuery({ queryKey: periodKeys.all, queryFn: async () => unwrap(await api.GET('/api/finance/periods')) });
  const [picked, setPicked] = useState<number | undefined>();
  const all = (years.data ?? []).flatMap((y) => y.periods.map((p) => ({ ...p, year: y.year })));
  const period =
    all.find((p) => p.id === picked) ??
    (() => {
      const d = defaultPeriod(years.data ?? []);
      return all.find((p) => p.id === d?.id);
    })();
  const picker = (
    <select
      className="cell-input"
      aria-label={t('close.month')}
      value={period?.id ?? ''}
      onChange={(e) => {
        // Alta luna inlocuieste ecranul: ce e tastat si nesalvat se pierde numai cu acordul utilizatorului (UI-18).
        const next = Number(e.target.value);
        void unsavedChanges.confirmReplace().then((discard) => {
          if (discard) setPicked(next);
        });
      }}
    >
      {all.map((p) => (
        <option key={p.id} value={p.id}>
          {monthName(p.startDate)} {p.year} · {t(periodStateKey(p.status))}
        </option>
      ))}
    </select>
  );
  return { years, period, picker };
}

const StepIcon = ({ step: s }: { readonly step: Step }) => {
  const Icon = s.outcome === 1 ? CircleCheck : s.outcome === 3 ? Ellipsis : s.overrideReason != null ? Redo2 : s.severity === 2 ? CircleAlert : CircleX;
  return <Icon size={16} aria-hidden="true" />;
};
const iconClass = (s: Step) => (s.outcome === 1 ? 'check-ok' : blocks(s) ? 'check-bad' : '');

/**
 * Inchideri › Inchiderea lunii (02.02, C3 3.3, 4.1; macheta c3-02): lista de verificari a lunii, rulata oricand; pasul ales cu problemele lui,
 * trecerea peste un pas blocant cu motiv (unde se poate), inchiderea operativa si inchiderea lunii (cu notele de inchidere).
 */
export function MonthClosePage() {
  const exclusive = useExclusive();
  const user = useOutletContext<CurrentUser>();
  const can = (permission: string) => user.permissions.includes(permission);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const { years, period, picker } = usePeriodPicker();
  const [selected, setSelected] = useState<string | undefined>();
  const [error, setError] = useState<string | undefined>();
  const run = useQuery({
    queryKey: ['finance', 'close-run', period?.id ?? 0],
    enabled: period !== undefined,
    queryFn: async () => unwrap(await api.GET('/api/finance/periods/{id}/close-run', { params: { path: { id: period?.id ?? 0 } } })),
  });
  const checklist = useQuery({ queryKey: checklistKey, queryFn: async () => unwrap(await api.GET('/api/finance/close-checklist')) });
  const manual = new Set((checklist.data?.steps ?? []).filter((s) => !s.isSystem).map((s) => s.code));
  const r: Run | null | undefined = run.data;
  const steps = r?.steps ?? [];
  const summary = runSummary(steps);
  const current = steps.find((s) => s.stepCode === selected) ?? steps.find(blocks) ?? steps[0];

  const act = exclusive(async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
      await queryClient.invalidateQueries({ queryKey: ['finance', 'close-run'] });
    }
  });
  /**
   * Actiunile lunii reiau rularea, deci panoul pasului se reface: nota ori motivul tastat se pierde numai cu acordul
   * utilizatorului (UI-18). Daca actiunea esueaza, panoul ramane cum era, cu modificarile pazite.
   */
  const actOnMonth = (action: () => Promise<unknown>, message: TextKey) => {
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) void act(action, message);
    });
  };
  const p = period;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.closing')} › {t('menu.monthClose')}
      </div>
      <div className="head">
        <div>
          <h1>{t('close.title')}</h1>
          <div className="sub2">{p === undefined ? t('period.noYears') : t(`period.means.${String(p.status)}` as TextKey)}</div>
        </div>
        <div className="actions">
          {picker}
          {p !== undefined && r != null && (
            <button
              type="button"
              className="btn ghost"
              onClick={() =>
                void act(
                  async () => downloadFile(`/api/finance/periods/${String(p.id)}/close-report`, { format: 'Pdf' }, `Inchiderea_${p.startDate.slice(0, 7)}.pdf`),
                  'close.reportDone',
                )
              }
            >
              {t('close.report')}
            </button>
          )}
          {p !== undefined && p.status === 1 && can('Fin.Period.SoftClose') && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                actOnMonth(
                  async () =>
                    unwrap(
                      await api.POST('/api/finance/periods/{id}/soft-close', { params: { path: { id: p.id } }, body: { id: p.id, rowVersion: p.rowVersion } }),
                    ),
                  'period.softClosed',
                )
              }
            >
              {t('period.softClose')}
            </button>
          )}
          {p !== undefined && p.status < 3 && can('Fin.Period.SoftClose') && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                actOnMonth(async () => unwrap(await api.POST('/api/finance/periods/{id}/close-run', { params: { path: { id: p.id } } })), 'close.ran')
              }
            >
              {t('close.run')}
            </button>
          )}
          {p !== undefined && p.status < 3 && can('Fin.Period.Close') && (
            <button
              type="button"
              className="btn primary"
              disabled={r != null && !r.canClose}
              onClick={() =>
                actOnMonth(
                  async () =>
                    unwrap(await api.POST('/api/finance/periods/{id}/close', { params: { path: { id: p.id } }, body: { id: p.id, rowVersion: p.rowVersion } })),
                  'period.closed',
                )
              }
            >
              {t('period.close')}
            </button>
          )}
        </div>
      </div>
      <ErrorBanner message={error} />
      {years.isError && <LoadError message={years.error.message} onRetry={() => void years.refetch()} />}
      {run.isError && <LoadError message={run.error.message} onRetry={() => void run.refetch()} />}
      {r == null ? (
        <p className="muted">{t('close.notRun')}</p>
      ) : (
        <>
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('close.blocking')}</div>
              <div className={summary.blocking > 0 ? 'kpi-value bad' : 'kpi-value ok'}>{summary.blocking}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('close.warnings')}</div>
              <div className="kpi-value">{summary.warnings}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('close.ok')}</div>
              <div className="kpi-value ok">{summary.ok}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('close.overridden')}</div>
              <div className="kpi-value">{summary.overridden}</div>
            </div>
          </div>
          <div className="split">
            <section className="card" aria-label={t('close.checklist')}>
              <h2>{t('close.checklist')}</h2>
              <p className="muted small">{t('close.ranAt', { when: r.startedAt.slice(0, 16).replace('T', ' '), who: r.startedByName ?? '' })}</p>
              <table className="partner-list cash-list">
                <tbody>
                  {steps.map((s) => (
                    <tr
                      key={s.stepCode}
                      className={s.stepCode === current?.stepCode ? 'picked' : undefined}
                      onClick={() => {
                        // Alt pas inlocuieste panoul: motivul si nota nesalvate se pierd numai cu acordul utilizatorului (UI-18).
                        // Pasul deja deschis nu inlocuieste nimic, deci nu intreaba.
                        if (s.stepCode === current?.stepCode) return;
                        void unsavedChanges.confirmReplace().then((discard) => {
                          if (discard) setSelected(s.stepCode);
                        });
                      }}
                    >
                      <td className={iconClass(s)}>
                        <StepIcon step={s} />
                      </td>
                      <td>
                        <span className="strong">{s.name}</span>
                        <div className="muted small">{s.summary}</div>
                      </td>
                      <td className="small muted">
                        {manual.has(s.stepCode)
                          ? t('close.manualStep')
                          : s.severity === 2
                            ? t('close.warning')
                            : s.allowOverride
                              ? t('close.blockingStep')
                              : t('close.noOverride')}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
            {current !== undefined && (
              <StepDetail
                key={`${String(r.id)}-${current.stepCode}`}
                runId={r.id}
                step={current}
                canOverride={can('Fin.Period.CloseOverride')}
                link={p === undefined ? undefined : closeStepLink(current.stepCode, p.startDate)}
                onOverride={(reason) =>
                  act(
                    async () =>
                      unwrap(
                        await api.POST('/api/finance/period-close-runs/{id}/override', {
                          params: { path: { id: r.id } },
                          body: { runId: r.id, stepCode: current.stepCode, reason },
                        }),
                      ),
                    'close.overriddenDone',
                  )
                }
                canConfirm={manual.has(current.stepCode) && p !== undefined && p.status < 3 && can('Fin.Period.SoftClose')}
                onConfirm={(confirm, note) =>
                  act(async () => {
                    const id = p?.id ?? 0;
                    unwrap(
                      await api.POST('/api/finance/periods/{id}/close-steps/confirm', {
                        params: { path: { id } },
                        body: { periodId: id, stepCode: current.stepCode, confirm, note },
                      }),
                    );
                    return unwrap(await api.POST('/api/finance/periods/{id}/close-run', { params: { path: { id } } }));
                  }, 'close.stepConfirmed')
                }
              />
            )}
          </div>
        </>
      )}
      {checklist.data !== undefined && can('Fin.Period.ManageChecklist') && <CloseChecklistSettings checklist={checklist.data} />}
    </div>
  );
}

export function StepDetail({
  step,
  link,
  canOverride,
  onOverride,
  canConfirm,
  onConfirm,
}: {
  readonly runId: number;
  readonly step: Step;
  readonly link: string | undefined;
  readonly canOverride: boolean;
  readonly onOverride: (reason: string) => Promise<void>;
  readonly canConfirm: boolean;
  readonly onConfirm: (confirm: boolean, note: string | null) => Promise<void>;
}) {
  const [reason, setReason] = useState('');
  const [note, setNote] = useState('');
  const noteShown = canConfirm && step.outcome !== 1;
  const reasonShown = blocks(step) && step.allowOverride && canOverride;
  // UI-18: nota si motivul tastate conteaza ca modificari nesalvate cat campul lor e pe ecran; dupa confirmare sau depasire campul dispare.
  useUnsavedChanges((noteShown && note.trim() !== '') || (reasonShown && reason.trim() !== ''));
  /** Actiunea pasului reface panoul: textul tastat in celalalt camp se pierde numai cu acordul utilizatorului (UI-18). */
  const leaving = (other: string, go: () => void) => {
    if (other.trim() === '') {
      go();
      return;
    }
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) go();
    });
  };
  return (
    <section className="card" aria-label={step.name}>
      <h2>
        {step.name} <span className={blocks(step) ? 'pill bad' : step.outcome === 1 ? 'pill ok' : 'pill warn'}>{step.summary}</span>
      </h2>
      {link !== undefined && step.outcome !== 1 && (
        <p className="small">
          <Link to={link}>{t('close.openScreen')}</Link>
        </p>
      )}
      {step.overrideReason != null && <p className="small">{t('close.overriddenBy', { reason: step.overrideReason, who: step.overriddenByName ?? '' })}</p>}
      {step.issues.length > 0 && (
        <table className="partner-list cash-list">
          <tbody>
            {step.issues.map((i, n) => (
              <tr key={n}>
                <td>{i.message}</td>
                <td className="num">{i.amount == null ? '' : formatAmount(i.amount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {!step.allowOverride && step.outcome === 2 && step.severity === 1 && !canConfirm && <p className="muted small">{t('close.cannotOverride')}</p>}
      {canConfirm && step.outcome === 1 && (
        <div className="actions">
          <button type="button" className="btn" onClick={() => void onConfirm(false, null)}>
            {t('close.unconfirmStep')}
          </button>
        </div>
      )}
      {noteShown && (
        <div className="settings-form">
          <label>
            {t('close.confirmNote')}
            <input className="cell-input wide-input" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
          </label>
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              onClick={() => leaving(reasonShown ? reason : '', () => void onConfirm(true, note.trim() === '' ? null : note.trim()))}
            >
              {t('close.confirmStep')}
            </button>
          </div>
        </div>
      )}
      {reasonShown && (
        <div className="settings-form">
          <label>
            {t('close.overrideReason')}
            <input className="cell-input wide-input" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          </label>
          <div className="actions">
            <button
              type="button"
              className="btn"
              disabled={reason.trim() === ''}
              onClick={() => leaving(noteShown ? note : '', () => void onOverride(reason.trim()))}
            >
              {t('close.override')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
