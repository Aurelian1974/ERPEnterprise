import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { DateInput } from '../components/DateInput';
import { LineChart, type LineChartSeries } from '../components/LineChart';
import { barWidth, maxDecimal } from '../format/money';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { money } from './DocumentParts';
import { monthLabel } from './depreciationApi';

// Mijloace fixe › Rapoarte › Tablou de bord (m7-07, pasul M7.7a): indicatorii la o dată (regimul contabil, fără obiectele de inventar în valori),
// valoarea netă pe grupe, amortizarea pe 7 luni (luna fără AML validat e estimată) și lista „De făcut” cu legăturile spre ecrane.

export type FixedAssetDashboard = components['schemas']['FixedAssetDashboardDto'];

export const dashboardKeys = { all: ['fa', 'dashboard'] as const, at: (asOf: string) => [...dashboardKeys.all, asOf] as const };

export function useFixedAssetDashboard(asOf: string) {
  return useQuery({
    queryKey: dashboardKeys.at(asOf),
    queryFn: async () => unwrap(await api.GET('/api/fixed-assets/reports/dashboard', { params: { query: { asOf } } })),
    placeholderData: (previous) => previous,
  });
}

const percent = (value: number | string | null | undefined) =>
  value == null ? '—' : `${value.toLocaleString('ro-RO', { minimumFractionDigits: 1, maximumFractionDigits: 1 })}%`;

/** Rândurile listei „De făcut”, în ordinea machetei; cele cu zero nu apar. Legăturile deschid ecranul filtrat exact pe rândurile numărate (plan 5.1, E9). */
export function todoItems(todo: FixedAssetDashboard['todo']): { key: TextKey; count: number; to: string }[] {
  const items: { key: TextKey; count: number | null | undefined; to: string }[] = [
    { key: 'fa.dash.todo.pendingIntakes', count: todo.pendingIntakes, to: '/mijloace-fixe/de-preluat' },
    { key: 'fa.dash.todo.awaitingCommissioning', count: todo.awaitingCommissioning, to: '/mijloace-fixe/rapoarte?raport=without-commissioning&vechime=30' },
    { key: 'fa.dash.todo.unconfirmedTransfers', count: todo.unconfirmedTransfers, to: '/mijloace-fixe/bonuri-miscare?neconfirmate=1' },
    { key: 'fa.dash.todo.unconfirmedInUse', count: todo.unconfirmedInUse, to: '/mijloace-fixe/fisa-folosinta?neconfirmate=1' },
    { key: 'fa.dash.todo.openHandovers', count: todo.openHandovers, to: '/mijloace-fixe/predari-plecare?deschise=1' },
    { key: 'fa.dash.todo.warranties', count: todo.warrantiesExpiring, to: '/mijloace-fixe/rapoarte?raport=warranty-expiring&zile=90' },
    { key: 'fa.dash.todo.fullyDepreciated', count: todo.fullyDepreciated, to: '/mijloace-fixe/rapoarte?raport=fully-depreciated' },
    { key: 'fa.dash.todo.contracts', count: todo.contractsExpiring, to: '/mijloace-fixe/bunuri-terti?expira=1' },
  ];
  return items.filter((i): i is { key: TextKey; count: number; to: string } => i.count != null && i.count > 0);
}

export function FixedAssetDashboardPage() {
  const [asOf, setAsOf] = useState(todayIso);
  const dashboard = useFixedAssetDashboard(asOf);
  const data = dashboard.data;
  const series = useMemo<LineChartSeries[]>(
    () =>
      data === undefined
        ? []
        : [
            {
              key: 'actual',
              name: t('fa.dash.depreciation'),
              points: data.months.map((m) => ({ x: new Date(`${m.periodMonth}T00:00:00`), y: Number(m.isEstimate ? m.planned : m.amount) })),
            },
            {
              key: 'plan',
              name: t('fa.dash.plan'),
              dashed: true,
              points: data.months.map((m) => ({ x: new Date(`${m.periodMonth}T00:00:00`), y: Number(m.planned) })),
            },
          ],
    [data],
  );

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faReports')} › {t('menu.faDashboard')}
      </div>
      <div className="head">
        <h1>{t('menu.faDashboard')}</h1>
        <div className="actions">
          <label className="inline-field">
            {t('fa.dash.asOf')}
            <DateInput
              aria-label={t('fa.dash.asOf')}
              value={asOf}
              onChange={(v) => {
                if (v !== '') setAsOf(v);
              }}
            />
          </label>
        </div>
      </div>
      {dashboard.isError && data === undefined && <LoadError message={dashboard.error.message} onRetry={() => void dashboard.refetch()} />}
      {data !== undefined && <DashboardBody data={data} series={series} />}
    </div>
  );
}

function DashboardBody({ data, series }: { readonly data: FixedAssetDashboard; readonly series: LineChartSeries[] }) {
  const k = data.kpis;
  const current = data.months[data.months.length - 1];
  // Graficul si barele cer coordonate numerice (doar desen; sumele afisate raman textul de pe server, plan 5.1, E19a).
  const maxNet = maxDecimal(data.groups.map((g) => g.net));
  const todo = todoItems(data.todo);
  const runState = k.runStatus === 3 ? t('fa.dash.runValidated') : k.runStatus === 1 ? t('fa.dash.runDraft') : t('fa.dash.runNone');
  return (
    <>
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('fa.dash.gross')}</div>
          <div className="kpi-value">{money(k.gross)}</div>
          <div className="muted small">{t('fa.dash.assetCount', { count: k.assetCount })}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.dash.net')}</div>
          <div className="kpi-value">{money(k.net)}</div>
          <div className="muted small">{t('fa.dash.wear', { value: percent(k.wearPercent) })}</div>
        </div>
        <div className={k.runStatus === 3 ? 'kpi' : 'kpi warn'}>
          <div className="kpi-label">{t('fa.dash.monthDepreciation')}</div>
          <div className="kpi-value">{money(k.runStatus === 3 ? k.monthDepreciation : (current?.planned ?? k.monthDepreciation))}</div>
          <div className="muted small">{runState}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.dash.construction')}</div>
          <div className="kpi-value">{money(k.constructionAmount)}</div>
          <div className="muted small">{t('fa.dash.constructionCount', { count: k.constructionCount })}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.dash.inUse')}</div>
          <div className="kpi-value">{money(k.inUseValue)}</div>
          <div className="muted small">{t('fa.dash.inUsePersons', { count: k.inUsePersons })}</div>
        </div>
      </div>
      <div className="dash-grid">
        <section className="card">
          <h2>{t('fa.dash.byGroup')}</h2>
          {data.groups.length === 0 && <p className="muted">{t('fa.dash.noAssets')}</p>}
          <ul className="hbars">
            {data.groups.map((g) => (
              <li key={g.groupCode}>
                <span className="hbar-label" title={g.groupName}>{`${g.groupCode} · ${g.groupName}`}</span>
                <span className="hbar-track">
                  <span className="hbar-fill" style={{ width: `${String(barWidth(g.net, maxNet))}%` }} />
                </span>
                <span className="num">{money(g.net)}</span>
              </li>
            ))}
          </ul>
        </section>
        <section className="card">
          <h2>{t('fa.dash.todo')}</h2>
          <ul className="plain-list">
            {todo.map((i) => (
              <li key={i.key}>
                <Link to={i.to}>{t(i.key, { count: i.count })}</Link>
              </li>
            ))}
            {data.todo.openCountId != null && (
              <li>
                <Link to={`/mijloace-fixe/inventarieri?id=${String(data.todo.openCountId)}`}>
                  {t('fa.dash.todo.openCount', { number: data.todo.openCountNumber ?? '' })}
                </Link>
              </li>
            )}
            {todo.length === 0 && data.todo.openCountId == null && <li className="muted">{t('fa.dash.todo.none')}</li>}
          </ul>
        </section>
      </div>
      <section className="card">
        <h2>{t('fa.dash.months')}</h2>
        <LineChart series={series} yTitle={t('fa.dash.amountRon')} label={t('fa.dash.months')} height="240px" />
        <p className="muted small">
          {data.months
            .filter((m) => m.isEstimate)
            .map((m) => monthLabel(m.periodMonth))
            .join(', ') === ''
            ? t('fa.dash.allValidated')
            : t('fa.dash.estimated', {
                months: data.months
                  .filter((m) => m.isEstimate)
                  .map((m) => monthLabel(m.periodMonth))
                  .join(', '),
              })}
        </p>
      </section>
    </>
  );
}
