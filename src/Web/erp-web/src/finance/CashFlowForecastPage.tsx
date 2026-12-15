import { useMemo, useState } from 'react';
import { useOutletContext } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';
import {
  buildChart,
  cashFlowKeys,
  chartBox,
  firstBreach,
  FlowDirection,
  GranularityValue,
  periodLabel,
  pointsAttribute,
  type CashFlowScenario,
} from './cashFlowApi';
import { CashFlowVsActual } from './CashFlowVsActual';
import { useTreasuryAccounts } from './treasuryApi';

type Scenario = 'base' | 'prudent' | 'both';

const granularities = [
  { value: GranularityValue.day, label: 'cf.gran.day' },
  { value: GranularityValue.week, label: 'cf.gran.week' },
  { value: GranularityValue.month, label: 'cf.gran.month' },
] as const;

const scenarios = [
  { value: 'base', label: 'cf.scn.base' },
  { value: 'prudent', label: 'cf.scn.prudent' },
  { value: 'both', label: 'cf.scn.both' },
] as const;

/** Planificare › Prognoză cash-flow (02.02, F5 3.5–3.7, 4.4; macheta f5-03). */
export function CashFlowForecastPage() {
  const user = useOutletContext<CurrentUser>();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const accounts = useTreasuryAccounts('');
  const [granularity, setGranularity] = useState<number>(GranularityValue.week);
  const [scenario, setScenario] = useState<Scenario>('base');
  const [account, setAccount] = useState<number | undefined>();
  const [error, setError] = useState<string | undefined>();
  const [view, setView] = useState<'forecast' | 'vsActual'>('forecast');
  const prudent = scenario !== 'base';

  const forecast = useQuery({
    queryKey: [...cashFlowKeys.all, 'forecast', granularity, account ?? 0, prudent],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/cash-flow/forecast', {
          params: {
            query: {
              granularity,
              prudent,
              ...(account === undefined ? {} : { treasuryAccountId: account }),
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });
  const rules = useQuery({
    queryKey: [...cashFlowKeys.all, 'alert-rules'],
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/alert-rules')),
  });
  const data = forecast.data;
  const threshold = (rules.data ?? []).find(
    (r) => r.isActive && (account === undefined ? r.treasuryAccountId === null : r.treasuryAccountId === account),
  )?.minBalanceRon;
  const chart = useMemo(
    () => (data === undefined ? undefined : buildChart(data.base.periods, scenario === 'base' ? undefined : data.prudent?.periods, threshold)),
    [data, scenario, threshold],
  );
  const breach = data !== undefined && threshold !== undefined ? firstBreach(data.base.periods, threshold) : undefined;
  const canSnapshot = user.permissions.includes('Fin.CashFlow.Snapshot');

  const snapshot = exclusive(async () => {
    setError(undefined);
    try {
      unwrap(
        await api.POST('/api/finance/cash-flow/snapshots', {
          body: { granularity, isAutomatic: false, ...(account === undefined ? {} : { treasuryAccountId: account }) },
        }),
      );
      notify(t('cf.snapshotSaved'));
      await queryClient.invalidateQueries({ queryKey: cashFlowKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.planning')} › {t('menu.cashFlow')}
      </div>
      <div className="head">
        <div>
          <h1>{t('cf.title')}</h1>
          <div className="sub2">{t('cf.subtitle')}</div>
        </div>
        {canSnapshot && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => void snapshot()}>
              {t('cf.snapshot')}
            </button>
          </div>
        )}
      </div>
      <ErrorBanner message={error} />
      <div className="chips-row" role="group" aria-label={t('cf.view')}>
        <button type="button" className={view === 'forecast' ? 'chip on' : 'chip'} aria-pressed={view === 'forecast'} onClick={() => setView('forecast')}>
          {t('cf.view.forecast')}
        </button>
        <button type="button" className={view === 'vsActual' ? 'chip on' : 'chip'} aria-pressed={view === 'vsActual'} onClick={() => setView('vsActual')}>
          {t('cf.view.vsActual')}
        </button>
      </div>
      {view === 'vsActual' ? (
        <CashFlowVsActual />
      ) : (
        <>
          <section className="card chips-row" aria-label={t('cf.filters')}>
            <div role="group" aria-label={t('cf.granularity')}>
              {granularities.map((g) => (
                <button
                  key={g.value}
                  type="button"
                  className={granularity === g.value ? 'chip on' : 'chip'}
                  aria-pressed={granularity === g.value}
                  onClick={() => setGranularity(g.value)}
                >
                  {t(g.label)}
                </button>
              ))}
            </div>
            <div role="group" aria-label={t('cf.scenario')}>
              {scenarios.map((s) => (
                <button
                  key={s.value}
                  type="button"
                  className={scenario === s.value ? 'chip on' : 'chip'}
                  aria-pressed={scenario === s.value}
                  onClick={() => setScenario(s.value)}
                >
                  {t(s.label)}
                </button>
              ))}
            </div>
            <label className="inline-field">
              {t('cf.account')}
              <select className="cell-input" value={account ?? ''} onChange={(e) => setAccount(e.target.value === '' ? undefined : Number(e.target.value))}>
                <option value="">{t('cf.allAccounts')}</option>
                {(accounts.data?.accounts ?? [])
                  .filter((a) => a.isActive)
                  .map((a) => (
                    <option key={a.id} value={a.id}>
                      {a.code} · {a.currencyCode}
                    </option>
                  ))}
              </select>
            </label>
            {data !== undefined && (
              <span className="muted small">{t('cf.opening', { amount: formatAmount(data.openingBalanceRon), date: isoToRo(data.start) })}</span>
            )}
          </section>
          {forecast.isError && <LoadError message={forecast.error.message} onRetry={() => void forecast.refetch()} />}
          {breach !== undefined && threshold !== undefined && (
            <p className="note bad" role="alert">
              {t('cf.alert', { period: periodLabel(breach.start, breach.end), balance: formatAmount(breach.closingRon), threshold: formatAmount(threshold) })}
            </p>
          )}
          {data !== undefined && chart !== undefined && (
            <>
              <section className="card" aria-label={t('cf.chart')}>
                <div className="muted small">
                  <span style={{ color: '#2f6fed' }}>● {t('cf.legend.base')}</span>
                  {scenario !== 'base' && <span style={{ color: '#e0a21b', marginLeft: 18 }}>● {t('cf.legend.prudent')}</span>}
                </div>
                <svg viewBox="0 0 1080 255" width="100%" height="235" role="img" aria-label={t('cf.chart')}>
                  {chart.ticks.map((tick) => (
                    <g key={tick.y}>
                      <line x1={chartBox.left} x2={chartBox.right} y1={tick.y} y2={tick.y} stroke="#eef1f5" />
                      <text x={chartBox.left - 8} y={tick.y + 4} textAnchor="end" fontSize="10.5" fill="#8a94a3">
                        {formatAmount(`${tick.value.toString()}.00`).replace(/,00$/, '')}
                      </text>
                    </g>
                  ))}
                  {chart.thresholdY !== undefined && (
                    <g>
                      <line x1={chartBox.left} x2={chartBox.right} y1={chart.thresholdY} y2={chart.thresholdY} stroke="#d14343" strokeDasharray="5 4" />
                      <text x={chartBox.left + 8} y={chart.thresholdY - 4} fontSize="10.5" fill="#d14343" fontWeight="700">
                        {t('cf.threshold')}
                      </text>
                    </g>
                  )}
                  {scenario !== 'base' && chart.prudent.length > 0 && (
                    <polyline points={pointsAttribute(chart.prudent)} fill="none" stroke="#e0a21b" strokeWidth="2" strokeDasharray="6 4" />
                  )}
                  {scenario !== 'prudent' && <polyline points={pointsAttribute(chart.base)} fill="none" stroke="#2f6fed" strokeWidth="2.5" />}
                  {data.base.periods.map((p, i) => {
                    const x = chart.base[i]?.x ?? 0;
                    return (
                      <text key={p.start} x={x} y={246} textAnchor="middle" fontSize="10.5" fill="#8a94a3">
                        {periodLabel(p.start, p.end)}
                      </text>
                    );
                  })}
                </svg>
              </section>
              {scenario !== 'prudent' && <ScenarioTable data={data.base} title={t('cf.scn.base')} />}
              {scenario !== 'base' && data.prudent !== null && <ScenarioTable data={data.prudent} title={t('cf.scn.prudent')} />}
            </>
          )}
          {forecast.isPending && (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )}
        </>
      )}
    </div>
  );
}

function ScenarioTable({ data, title }: { readonly data: CashFlowScenario; readonly title: string }) {
  const hasUncertain = data.uncertainRon.some((v) => v !== '0.00' && v !== '0');
  const hasUnconfirmed = data.unconfirmedCommitmentsRon.some((v) => v !== '0.00' && v !== '0');
  return (
    <section className="card" aria-label={title}>
      <h2>{title}</h2>
      <div className="table-scroll">
        <table className="partner-list">
          <thead>
            <tr>
              <th scope="col">{t('cf.col.lei')}</th>
              {data.periods.map((p) => (
                <th key={p.start} scope="col" className="num">
                  {periodLabel(p.start, p.end)}
                </th>
              ))}
              <th scope="col" className="num">
                {t('cf.col.total')}
              </th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <th scope="row">{t('cf.row.opening')}</th>
              {data.periods.map((p) => (
                <td key={p.start} className="num">
                  {formatAmount(p.openingRon)}
                </td>
              ))}
              <td />
            </tr>
            {data.rows.map((r) => (
              <tr key={r.categoryId}>
                <th scope="row">{r.name}</th>
                {r.amountsRon.map((v, i) => (
                  <td key={data.periods[i]?.start ?? i} className={r.direction === FlowDirection.out ? 'num neg' : 'num'}>
                    {formatAmount(v)}
                  </td>
                ))}
                <td className="num strong">{formatAmount(r.totalRon)}</td>
              </tr>
            ))}
            <tr className="strong">
              <th scope="row">{t('cf.row.closing')}</th>
              {data.periods.map((p) => (
                <td key={p.start} className="num strong">
                  {formatAmount(p.closingRon)}
                </td>
              ))}
              <td />
            </tr>
            {hasUncertain && (
              <tr>
                <th scope="row">{t('cf.row.uncertain')}</th>
                {data.uncertainRon.map((v, i) => (
                  <td key={data.periods[i]?.start ?? i} className="num muted">
                    {formatAmount(v)}
                  </td>
                ))}
                <td />
              </tr>
            )}
            {hasUnconfirmed && (
              <tr>
                <th scope="row">{t('cf.row.unconfirmed')}</th>
                {data.unconfirmedCommitmentsRon.map((v, i) => (
                  <td key={data.periods[i]?.start ?? i} className="num muted">
                    {formatAmount(v)}
                  </td>
                ))}
                <td />
              </tr>
            )}
          </tbody>
        </table>
      </div>
      <p className="muted small">
        {t('cf.minimum', { amount: formatAmount(data.minimumBalanceRon), date: data.minimumBalanceDate === null ? '—' : isoToRo(data.minimumBalanceDate) })}
      </p>
    </section>
  );
}
