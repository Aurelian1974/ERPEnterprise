import { useState } from 'react';
import { useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { useUnsavedChanges, type AskScope } from '../components/UnsavedChanges';
import { ProfitAppropriationStep } from './ProfitAppropriationStep';
import { OpeningBalancesSection } from './OpeningBalancesSection';
import { decimalForApi, typedNumber } from '../format/typedNumber';
import { decimalText } from '../format/money';

/**
 * Inchideri › Inchiderea anului (02.02, C3 3.6, 4.3; macheta c3-05): anii firmei cu starea lor; pentru anul ales, cifrele rezervei legale si
 * propunerea, contarea rezervei, inchiderea anului (soldurile reportate si preluarea rezultatului), repartizarea profitului din hotararea AGA,
 * blocarea si deblocarea cu motiv.
 */
export function YearClosePage() {
  const user = useOutletContext<CurrentUser>();
  const can = (permission: string) => user.permissions.includes(permission);
  const years = useQuery({ queryKey: ['finance', 'periods'], queryFn: async () => unwrap(await api.GET('/api/finance/periods')) });
  const list = years.data ?? [];
  const selection = useGuardedSelection(list.map((y) => y.year));
  const year = list.find((y) => y.year === selection.current) ?? list[0];

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.closing')} › {t('menu.yearClose')}
      </div>
      <div className="head">
        <div>
          <h1>{t('year.title')}</h1>
          <div className="sub2">{t('year.subtitle')}</div>
        </div>
      </div>
      {years.isError && <LoadError message={years.error.message} onRetry={() => void years.refetch()} />}
      {list.length === 0 ? (
        <p className="muted">{t('period.noYears')}</p>
      ) : (
        <div className="split">
          <section className="card" aria-label={t('year.title')}>
            <table className="partner-list cash-list">
              <tbody>
                {list.map((y) => (
                  <tr key={y.id} className={y.year === year?.year ? 'picked' : undefined} onClick={() => void selection.select(y.year)}>
                    <td>
                      <span className="strong">{y.year}</span>
                      <div className="muted small">{t('year.monthsClosed', { closed: y.periods.filter((p) => p.status >= 3).length })}</div>
                    </td>
                    <td>
                      <span className={y.status === 1 ? 'pill ok' : 'pill'}>{t(`period.yearState.${String(y.status)}` as TextKey)}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
          {year !== undefined && <YearDetail key={year.year} year={year.year} can={can} />}
        </div>
      )}
    </div>
  );
}

function YearDetail({ year, can }: { readonly year: number; readonly can: (permission: string) => boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [amount, setAmount] = useState<string | undefined>();
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string | undefined>();
  const state = useQuery({
    queryKey: ['finance', 'year-close', year],
    queryFn: async () => unwrap(await api.GET('/api/finance/fiscal-years/{year}/close', { params: { path: { year } } })),
  });
  const s = state.data;
  const canClose = s?.status === 1 && can('Fin.FiscalYear.Close');
  const guard = useUnsavedChanges(canClose && amount !== undefined && typedNumber(amount) !== Number(s.proposedReserve));
  const steps = useQuery({
    queryKey: ['finance', 'year-close-steps', year],
    queryFn: async () => unwrap(await api.GET('/api/finance/fiscal-years/{year}/close-steps', { params: { path: { year } } })),
  });
  const dates = steps.data;
  const done = (at: string | null | undefined) =>
    at == null ? null : <div className="small check-ok">{t('year.doneAt', { date: isoToRo(at.slice(0, 10)) })}</div>;
  type Act = [action: () => Promise<unknown>, message: TextKey, asks?: AskScope];
  const perform = async (...[action, message]: Act) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const act = exclusive(perform, (...call) => call[2]);
  if (s === undefined) {
    return (
      <section className="card">
        {state.isError ? (
          <LoadError message={state.error.message} onRetry={() => void state.refetch()} />
        ) : (
          <p role="status" className="muted">
            {t('app.loading')}
          </p>
        )}
      </section>
    );
  }
  const reserve = amount ?? decimalText(s.proposedReserve);
  // Inchiderea si blocarea nu iau in seama suma sau repartizarea nesalvata si ii inchid formularul: intreaba intai (UI-18).
  const closeYear = () =>
    act(
      async () => {
        setAmount(undefined);
        return unwrap(await api.POST('/api/finance/fiscal-years/{year}/close', { params: { path: { year } } }));
      },
      'year.closed',
      'form',
    );
  const lockYear = () =>
    act(async () => unwrap(await api.POST('/api/finance/fiscal-years/{year}/lock', { params: { path: { year } } })), 'year.locked', 'form');

  return (
    <section className="card" aria-label={String(year)}>
      <h2>
        {t('year.fiscal', { year })} <span className="pill">{t(`period.yearState.${String(s.status)}` as TextKey)}</span>
      </h2>
      {[state, steps].map((q, i) => q.isError && <LoadError key={i} message={q.error.message} onRetry={() => void q.refetch()} />)}
      <p className="muted small">
        {t('year.figures', { profit: formatAmount(s.grossProfit), capital: formatAmount(s.shareCapital), reserve: formatAmount(s.existingReserve) })}
      </p>
      <ol className="year-steps">
        <li>
          <span className="strong">{t('year.step.reserve')}</span>
          {done(dates?.reservePostedAt)}
          <div className="small">{t('year.reserveHint', { proposed: formatAmount(s.proposedReserve) })}</div>
          {canClose && (
            <div className="row-between">
              <label>
                {t('year.reserveAmount')}
                <input className="cell-input num" value={reserve} onChange={(e) => setAmount(e.target.value)} />
              </label>
              <label>
                {t('period.reason')}
                <input className="cell-input" maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
              </label>
              <button
                type="button"
                className="btn"
                onClick={() =>
                  void act(async () => {
                    unwrap(
                      await api.POST('/api/finance/fiscal-years/{year}/legal-reserve', {
                        params: { path: { year } },
                        body: { year, amount: decimalForApi(reserve), reason: reason.trim() === '' ? null : reason.trim() },
                      }),
                    );
                    guard.markClean();
                    setAmount(undefined);
                  }, 'year.reservePosted')
                }
              >
                {t('year.postReserve')}
              </button>
            </div>
          )}
        </li>
        <li>
          <span className="strong">{t('year.step.months')}</span>
          {dates?.profitTaxPostedAt != null && <div className="small">{t('year.profitTaxAt', { date: isoToRo(dates.profitTaxPostedAt.slice(0, 10)) })}</div>}
          {done(dates?.lastMonthClosedAt)}
          <div className={s.openMonths === 0 ? 'small check-ok' : 'small check-bad'}>
            {s.openMonths === 0 ? t('year.allClosed') : t('year.openMonths', { count: s.openMonths })}
          </div>
        </li>
        <li>
          <span className="strong">{t('year.step.close')}</span>
          {done(dates?.closedAt)}
          <div className="small">{s.nextYearExists ? t('year.closeHint') : t('year.noNextYear')}</div>
          {canClose && (
            <button type="button" className="btn primary" disabled={s.openMonths > 0 || !s.nextYearExists} onClick={() => void closeYear()}>
              {t('year.close')}
            </button>
          )}
        </li>
        {s.status >= 2 && (
          <li>
            <span className="strong">{t('year.step.appropriation')}</span>
            {done(dates?.appropriatedAt)}
            <ProfitAppropriationStep key={s.status} year={year} canDraft={s.status === 2 && can('Fin.FiscalYear.Close')} />
          </li>
        )}
        <li>
          <span className="strong">{t('year.step.lock')}</span>
          {done(dates?.lockedAt)}
          <div className="small">{s.status === 3 ? t('year.lockedHint') : t('year.lockHint')}</div>
          {s.status === 2 && can('Fin.FiscalYear.Lock') && (
            <button type="button" className="btn" onClick={() => void lockYear()}>
              {t('year.lock')}
            </button>
          )}
          {s.status === 3 && can('Fin.FiscalYear.Unlock') && (
            <div className="row-between">
              <label>
                {t('period.reason')}
                <input className="cell-input wide-input" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
              </label>
              <button
                type="button"
                className="btn"
                disabled={reason.trim() === ''}
                onClick={() =>
                  void act(
                    async () =>
                      unwrap(await api.POST('/api/finance/fiscal-years/{year}/unlock', { params: { path: { year } }, body: { year, reason: reason.trim() } })),
                    'year.unlocked',
                  )
                }
              >
                {t('year.unlock')}
              </button>
            </div>
          )}
        </li>
      </ol>
      <ErrorBanner message={error} />
      <OpeningBalancesSection canImport={can('Fin.OpeningBalance.Import')} />
    </section>
  );
}
