import { compareDecimals, decimalOf, subtractDecimals } from '../format/money';
import { useCallback, useMemo, useState } from 'react';
import { Link } from 'react-router';
import { unnumbered } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import {
  EXCEPTION_CODES,
  MARGIN_GROUPS,
  NO_FILTERS,
  SALES_REPORT_CODE,
  ignoreFilters,
  isMarginState,
  isNoFilters,
  SALES_DOC_TYPES,
  StatementStatus,
  TARGET_DIMENSIONS,
  TARGET_MEASURES,
  achievementPill,
  achievementWidth,
  analysisApi,
  marginExportUrl,
  monthRange,
  monthText,
  orderTrace,
  previousMonth,
  useCommissionStatement,
  useCommissionStatements,
  useSalesDashboard,
  useSalesExceptions,
  useFindSalesDocument,
  useSalesLotTrace,
  useSalesMargin,
  useSalesTargets,
  useSalesTrace,
  useServiceLevel,
  type SalesMarginRowDto,
  type SalesTargetRow,
  type TargetImportResult,
} from './analysisApi';
import { downloadFile } from '../api/download';
import { fileToBase64 } from '../purchasing/pricesApi';
import { useRunner } from './DocumentParts';
import { PartnerPicker } from '../inventory/LotPickers';
import { groupPath, useItemLookups } from '../items/itemApi';
import { SavedViews } from '../reports/SavedViews';
import { NomenclatureKind, dateText, errorText, moneyText, numberText, parseNumber, useSalesAgents, useSalesNomenclature, useSalesZones } from './salesApi';

/** Dimensiunile pentru care serverul generează ținte din luna anterioară (echipa se ia din agenți). */
const GENERATED_DIMENSIONS = [1, 2, 4, 5, 6] as const;

const pct = (value: number | string | null | undefined) => (value == null ? '—' : `${numberText(value)} %`);
const failed = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

function Head({ title, subtitle, children }: { readonly title: TextKey; readonly subtitle: TextKey; readonly children?: React.ReactNode }) {
  return (
    <>
      <div className="crumb">
        {t('module.Sales')} › {t('sales.an.reports')} › {t(title)}
      </div>
      <div className="head">
        <div>
          <h1>{t(title)}</h1>
          <div className="sub2">{t(subtitle)}</div>
        </div>
        {children !== undefined && <div className="actions">{children}</div>}
      </div>
    </>
  );
}

function Kpi({
  label,
  value,
  note,
  tone,
}: {
  readonly label: TextKey;
  readonly value: string;
  readonly note?: string | undefined;
  readonly tone?: string | undefined;
}) {
  return (
    <div className="kpi">
      <div className="kpi-label">{t(label)}</div>
      <div className={tone === undefined ? 'kpi-value' : `kpi-value ${tone}`}>{value}</div>
      {note !== undefined && <div className="muted small">{note}</div>}
    </div>
  );
}

/** Vânzări › Rapoarte › Tablou de bord (02.03, V7 4.1; macheta v7-01): luna curentă, ținta, comenzile deschise, restanțele și primii clienți. */
export function SalesDashboardPage() {
  const dashboard = useSalesDashboard();
  const d = dashboard.data;
  const change = d?.monthChangePct ?? null;
  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesDashboard" subtitle="sales.an.dash.subtitle" />
      {d === undefined ? (
        failed(dashboard)
      ) : (
        <>
          <div className="kpi-row">
            <Kpi
              label="sales.an.dash.monthNet"
              value={moneyText(d.monthNetRon)}
              note={change === null ? undefined : t('sales.an.dash.vsPrev', { pct: numberText(change), prev: moneyText(d.prevNetRon) })}
            />
            {d.showsMargin && <Kpi label="sales.an.dash.margin" value={moneyText(d.monthMarginRon)} note={pct(d.monthMarginPct)} />}
            <Kpi
              label="sales.an.dash.target"
              value={pct(d.achievementPct)}
              tone={d.achievementPct != null && Number(d.achievementPct) >= 100 ? 'ok' : undefined}
              note={d.targetValue == null ? t('sales.an.dash.noTarget') : t('sales.an.dash.targetOf', { target: moneyText(d.targetValue) })}
            />
            <Kpi label="sales.an.dash.customers" value={String(d.monthCustomers)} />
            <Kpi label="sales.an.dash.openOrders" value={moneyText(d.openOrdersRon)} note={t('sales.an.dash.orders', { count: d.openOrders })} />
            <Kpi label="sales.an.dash.overdue" value={String(d.overdueInvoices)} />
          </div>
          <div className="split">
            <section className="card" aria-label={t('sales.an.dash.months')}>
              <h2>{t('sales.an.dash.months')}</h2>
              {d.months.length === 0 ? (
                <p className="muted">{t('sales.an.empty')}</p>
              ) : (
                <table className="simple">
                  <thead>
                    <tr>
                      <th scope="col">{t('sales.an.col.month')}</th>
                      <th scope="col" className="num">
                        {t('sales.an.col.net')}
                      </th>
                      {d.showsMargin && (
                        <th scope="col" className="num">
                          {t('sales.an.col.margin')}
                        </th>
                      )}
                    </tr>
                  </thead>
                  <tbody>
                    {d.months.map((m) => (
                      <tr key={m.periodMonth}>
                        <td>{monthText(monthRange(m.periodMonth).year, monthRange(m.periodMonth).month)}</td>
                        <td className="num">{moneyText(m.netAmountRon)}</td>
                        {d.showsMargin && <td className="num">{moneyText(m.marginRon)}</td>}
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </section>
            <section className="card" aria-label={t('sales.an.dash.top')}>
              <h2>{t('sales.an.dash.top')}</h2>
              {d.topCustomers.length === 0 ? (
                <p className="muted">{t('sales.an.empty')}</p>
              ) : (
                <table className="simple">
                  <thead>
                    <tr>
                      <th scope="col">{t('sales.an.col.customer')}</th>
                      <th scope="col">{t('sales.an.dash.abc')}</th>
                      <th scope="col" className="num">
                        {t('sales.an.col.net')}
                      </th>
                      {d.showsMargin && (
                        <th scope="col" className="num">
                          {t('sales.an.col.margin')}
                        </th>
                      )}
                      <th scope="col" className="num" title={t('sales.an.dash.yearHelp')}>
                        {t('sales.an.dash.year')}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {d.topCustomers.map((c) => (
                      <tr key={c.partnerId}>
                        <td>{c.partnerName}</td>
                        <td>
                          <span className="pill">{c.class}</span>
                        </td>
                        <td className="num">{moneyText(c.netAmountRon)}</td>
                        {d.showsMargin && <td className="num">{moneyText(c.marginRon)}</td>}
                        <td className="num">{c.changePct == null ? '—' : `${Number(c.changePct) > 0 ? '+' : ''}${pct(c.changePct)}`}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
              <p className="muted small">
                <Link to="/vanzari/rapoarte/marja">{t('sales.an.dash.toMargin')}</Link> · <Link to="/vanzari/tinte">{t('menu.salesTargets')}</Link>
              </p>
            </section>
          </div>
          <section className="card" aria-label={t('sales.an.dash.agents')}>
            <h2>{t('sales.an.dash.agents')}</h2>
            {d.agents.length === 0 ? (
              <p className="muted">{t('sales.an.empty')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.an.group.1')}</th>
                    <th scope="col" className="num">
                      {t('sales.an.col.net')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.target')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.achievement')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {d.agents.map((a) => (
                    <tr key={a.agentId}>
                      <td>{a.agentName}</td>
                      <td className="num">{moneyText(a.netAmountRon)}</td>
                      <td className="num">{a.targetValue == null ? '—' : moneyText(a.targetValue)}</td>
                      <td className="num">
                        {a.achievementPct == null ? (
                          '—'
                        ) : (
                          <span className={Number(a.achievementPct) >= 100 ? 'pill ok' : 'pill warn'}>{pct(a.achievementPct)}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </>
      )}
    </div>
  );
}

function Period({ from, to, onChange }: { readonly from: string; readonly to: string; readonly onChange: (from: string, to: string) => void }) {
  return (
    <>
      <label className="inline-field">
        {t('sales.an.from')} <DateInput value={from} onChange={(v) => onChange(v ?? '', to)} aria-label={t('sales.an.from')} />
      </label>
      <label className="inline-field">
        {t('sales.an.to')} <DateInput value={to} onChange={(v) => onChange(from, v ?? '')} aria-label={t('sales.an.to')} />
      </label>
    </>
  );
}

/** Vânzări › Rapoarte › Vânzări și marjă (02.03, V7 4.1; macheta v7-02): vânzarea netă, costul și marja din rândurile de vânzare, pe grupări. */
export function SalesMarginPage() {
  const month = monthRange(todayIso());
  const [range, setRange] = useState({ from: month.from, to: month.to });
  const [groupBy, setGroupBy] = useState<number>(1);
  const viewState = useMemo(() => ({ groupBy }), [groupBy]);
  const applyView = useCallback((state: { readonly groupBy: number }) => setGroupBy(state.groupBy), []);
  const report = useSalesMargin(range.from, range.to, groupBy);
  const user = useCurrentUser();
  const canFinalize = user.data?.permissions.includes('Sales.Fact.Reassign') ?? false;
  const { busy, error, run, download } = useRunner();
  const r = report.data;
  const end = monthRange(range.to);

  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesMargin" subtitle="sales.an.margin.subtitle">
        <a className="btn ghost" href={marginExportUrl(range.from, range.to, groupBy)} download>
          {t('sales.an.export')}
        </a>
        <button
          type="button"
          className="btn ghost"
          disabled={busy}
          onClick={() =>
            void download(
              () => downloadFile('/api/sales/reports/sales-margin/export-xlsx', { from: range.from, to: range.to, groupBy }, 'vanzari-marja.xlsx'),
              t('sales.an.exported'),
            )
          }
        >
          {t('sales.an.exportXlsx')}
        </button>
        {canFinalize && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() =>
              void run(
                () => analysisApi.finalize(end.year, end.month),
                (rows) => t('sales.an.margin.finalized', { rows, month: monthText(end.year, end.month) }),
              )
            }
          >
            {t('sales.an.margin.finalize', { month: monthText(end.year, end.month) })}
          </button>
        )}
      </Head>
      {error !== undefined && <ErrorBanner message={error} />}
      <SavedViews reportCode={SALES_REPORT_CODE.margin} state={viewState} onApply={applyView} isState={isMarginState} />
      <section className="card">
        <div className="toolbar">
          <Period from={range.from} to={range.to} onChange={(from, to) => setRange({ from, to })} />
          <label className="inline-field">
            {t('sales.an.groupBy')}{' '}
            <select className="cell-input" value={groupBy} onChange={(e) => setGroupBy(Number(e.target.value))}>
              {MARGIN_GROUPS.map((g) => (
                <option key={g} value={g}>
                  {t(`sales.an.group.${g}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        </div>
        {r === undefined ? (
          failed(report)
        ) : r.rows.length === 0 ? (
          <p className="muted">{t('sales.an.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t(`sales.an.group.${r.groupBy}` as TextKey)}</th>
                <th scope="col" className="num">
                  {t('sales.an.col.qty')}
                </th>
                <th scope="col" className="num">
                  {t('sales.an.col.net')}
                </th>
                {r.showsMargin && (
                  <>
                    <th scope="col" className="num">
                      {t('sales.an.col.initialCost')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.initialMargin')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.costCorrection')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.cost')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.margin')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.marginPct')}
                    </th>
                  </>
                )}
                <th scope="col" className="num">
                  {t('sales.an.col.collected')}
                </th>
                <th scope="col">{t('sales.an.col.final')}</th>
              </tr>
            </thead>
            <tbody>
              {r.rows.map((row) => (
                <tr key={row.keyId ?? 0}>
                  <td>{row.name ?? t('sales.an.unassigned')}</td>
                  <td className="num">{numberText(row.qtyBase)}</td>
                  <td className="num">{moneyText(row.netAmountRon)}</td>
                  {r.showsMargin && (
                    <>
                      <InitialCost row={row} />
                      <td className="num">{moneyText(row.costAmountRon)}</td>
                      <td className="num">{moneyText(row.marginRon)}</td>
                      <td className="num">{pct(row.marginPct)}</td>
                    </>
                  )}
                  <td className="num">{moneyText(row.collectedAmountRon)}</td>
                  <td>
                    <span className={row.finalRows === row.rowsCount ? 'pill ok' : 'pill warn'}>
                      {t(row.finalRows === row.rowsCount ? 'sales.an.final' : 'sales.an.provisional')}
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th scope="row">{t('sales.an.total')}</th>
                <td className="num">{numberText(r.total.qtyBase)}</td>
                <td className="num">{moneyText(r.total.netAmountRon)}</td>
                {r.showsMargin && (
                  <>
                    <InitialCost row={r.total} />
                    <td className="num">{moneyText(r.total.costAmountRon)}</td>
                    <td className="num">{moneyText(r.total.marginRon)}</td>
                    <td className="num">{pct(r.total.marginPct)}</td>
                  </>
                )}
                <td className="num">{moneyText(r.total.collectedAmountRon)}</td>
                <td />
              </tr>
            </tfoot>
          </table>
        )}
        {r !== undefined && r.costChanges.length > 0 && (
          <p className="muted small">
            {t('sales.an.margin.changes')}{' '}
            {r.costChanges.map((c) => `${t(`sales.an.adjust.${Math.min(c.adjustmentKind, 4)}` as TextKey)}: ${moneyText(c.amountRon)}`).join(' · ')}
          </p>
        )}
        <p className="muted small">{t('sales.an.margin.help')}</p>
      </section>
    </div>
  );
}

/** Costul de la validare (provizoriu), marja lui și corecția venită din Stocuri până azi (macheta v7-02); doar cu dreptul de marjă. */
function InitialCost({ row }: { readonly row: SalesMarginRowDto }) {
  const initial = row.provisionalCostRon ?? '0';
  const correction = subtractDecimals(row.costAmountRon, initial);
  return (
    <>
      <td className="num">{moneyText(initial)}</td>
      <td className="num">{moneyText(subtractDecimals(row.netAmountRon, initial))}</td>
      <td className="num">{compareDecimals(correction) === 0 ? '—' : moneyText(correction)}</td>
    </>
  );
}

const EMPTY_TARGET = { dimension: 1, dimensionId: '', measure: 1, value: '' };
const DEFAULT_GROWTH = '5';

/** Vânzări › Rapoarte › Ținte (02.03, V7 3.3; macheta v7-03): țintele lunii pe agent, zonă, echipă, grupă, canal sau client și realizatul lor. */
export function SalesTargetsPage() {
  const [day, setDay] = useState(todayIso());
  const { year, month } = monthRange(day);
  const targets = useSalesTargets(year, month);
  const agents = useSalesAgents();
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.Target.Manage') ?? false;
  const { busy, error, run } = useRunner();
  const [draft, setDraft] = useState(EMPTY_TARGET);
  const [partner, setPartner] = useState<{ id: number; name: string }>();
  const [growth, setGrowth] = useState(DEFAULT_GROWTH);
  const [generateFor, setGenerateFor] = useState<number>(1);
  const targetGuard = useDraftGuard([draft, partner?.id]);
  const generateGuard = useDraftGuard([growth, generateFor]);
  /** Ce e inceput se salveaza pe luna aleasa: la alta luna intreaba si, dupa acord, goleste formularele (UI-18). */
  const changeDay = (next: string) => {
    const to = monthRange(next);
    if (to.year === year && to.month === month) {
      setDay(next);
      return;
    }
    const started = unsavedChanges.anyInForm();
    unsavedChanges.whenDiscarded(() => {
      setDay(next);
      if (!started) return;
      setDraft(EMPTY_TARGET);
      setPartner(undefined);
      setGrowth(DEFAULT_GROWTH);
      setGenerateFor(1);
      targetGuard.markClean();
      generateGuard.markClean();
    }, 'form');
  };
  const zones = useSalesZones();
  const channels = useSalesNomenclature(NomenclatureKind.salesChannel);
  const itemLookups = useItemLookups();
  const dimensionId = draft.dimension === 6 ? partner?.id : draft.dimensionId === '' ? undefined : Number(draft.dimensionId);
  const options: readonly { id: number; name: string }[] =
    draft.dimension === 1 || draft.dimension === 3
      ? (agents.data ?? []).map((a) => ({ id: a.id, name: a.name }))
      : draft.dimension === 2
        ? (zones.data ?? []).map((z) => ({ id: z.id, name: `${z.code} · ${z.name}` }))
        : draft.dimension === 4
          ? (itemLookups.data?.groups ?? []).map((g) => ({ id: g.id, name: groupPath(itemLookups.data?.groups ?? [], g.id) }))
          : draft.dimension === 5
            ? (channels.data ?? []).filter((c) => c.isActive).map((c) => ({ id: c.id, name: `${c.code} · ${c.name}` }))
            : [];
  const value = parseNumber(draft.value);
  const growthPct = parseNumber(growth);
  const rows = targets.data ?? [];

  const add = () =>
    run(
      () =>
        unnumbered(
          analysisApi.saveTargets(year, month, [
            { dimension: draft.dimension, dimensionId: dimensionId ?? 0, measure: draft.measure, targetValue: decimalOf(value) },
          ]),
        ),
      t('sales.an.target.saved'),
      () => {
        setDraft({ ...draft, dimensionId: '', value: '' });
        setPartner(undefined);
        targetGuard.markClean();
      },
    );
  const remove = (row: SalesTargetRow) =>
    run(
      () =>
        unnumbered(analysisApi.saveTargets(year, month, [{ dimension: row.dimension, dimensionId: row.dimensionId, measure: row.measure, targetValue: null }])),
      t('sales.an.target.removed'),
    );
  const measureValue = (row: SalesTargetRow, v: number | string) => (row.measure === 3 || row.measure === 4 ? numberText(v) : moneyText(v));

  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesTargets" subtitle="sales.an.target.subtitle" />
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="toolbar">
          <label className="inline-field">
            {t('sales.an.monthOf')} <DateInput value={day} onChange={(v) => changeDay(v ?? todayIso())} aria-label={t('sales.an.monthOf')} />
          </label>
          <strong>{monthText(year, month)}</strong>
        </div>
        {targets.data === undefined ? (
          failed(targets)
        ) : rows.length === 0 ? (
          <p className="muted">{t('sales.an.target.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.an.col.dimension')}</th>
                <th scope="col">{t('sales.an.col.measure')}</th>
                <th scope="col" className="num">
                  {t('sales.an.col.target')}
                </th>
                <th scope="col" className="num">
                  {t('sales.an.col.realized')}
                </th>
                <th scope="col">{t('sales.an.col.achievement')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id}>
                  <td>
                    {row.name ?? `#${row.dimensionId}`}
                    <div className="muted small">{t(`sales.an.dim.${row.dimension}` as TextKey)}</div>
                  </td>
                  <td>{t(`sales.an.measure.${row.measure}` as TextKey)}</td>
                  <td className="num">{measureValue(row, row.targetValue)}</td>
                  <td className="num">{measureValue(row, row.realized)}</td>
                  <td>
                    <span className={achievementPill(row.achievementPct)}>{pct(row.achievementPct)}</span>
                    <div className="progress" role="img" aria-label={pct(row.achievementPct)}>
                      <span style={{ width: achievementWidth(row.achievementPct) }} />
                    </div>
                    {row.reachedOn != null && <div className="muted small">{t('sales.an.target.reachedOn', { date: dateText(row.reachedOn) })}</div>}
                  </td>
                  <td>
                    {canManage && (
                      <button type="button" className="link-button" disabled={busy} onClick={() => void remove(row)}>
                        {t('sales.an.target.remove')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {canManage && (
        <section className="card" aria-label={t('sales.an.target.add')}>
          <h2>{t('sales.an.target.add')}</h2>
          <div className="toolbar">
            <label className="inline-field">
              {t('sales.an.col.dimension')}{' '}
              <select
                className="cell-input"
                value={draft.dimension}
                onChange={(e) => setDraft({ ...draft, dimension: Number(e.target.value), dimensionId: '' })}
              >
                {TARGET_DIMENSIONS.map((d) => (
                  <option key={d} value={d}>
                    {t(`sales.an.dim.${d}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            {draft.dimension === 6 ? (
              <PartnerPicker value={partner} onChange={setPartner} placeholder={t('sales.an.dim.6')} />
            ) : (
              <label className="inline-field">
                {t(`sales.an.dim.${draft.dimension}` as TextKey)}{' '}
                <select className="cell-input" value={draft.dimensionId} onChange={(e) => setDraft({ ...draft, dimensionId: e.target.value })}>
                  <option value="">{t('sales.an.pick')}</option>
                  {options.map((o) => (
                    <option key={o.id} value={o.id}>
                      {o.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
            <label className="inline-field">
              {t('sales.an.col.measure')}{' '}
              <select className="cell-input" value={draft.measure} onChange={(e) => setDraft({ ...draft, measure: Number(e.target.value) })}>
                {TARGET_MEASURES.map((m) => (
                  <option key={m} value={m}>
                    {t(`sales.an.measure.${m}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="inline-field">
              {t('sales.an.col.target')}{' '}
              <input className="cell-input num" inputMode="decimal" value={draft.value} onChange={(e) => setDraft({ ...draft, value: e.target.value })} />
            </label>
            <button
              type="button"
              className="btn"
              disabled={busy || dimensionId === undefined || Number.isNaN(value) || value < 0 || draft.value.trim() === ''}
              onClick={() => void add()}
            >
              {t('common.save')}
            </button>
          </div>
          <div className="toolbar">
            <label className="inline-field">
              {t('sales.an.target.growth')} <input className="cell-input num" inputMode="decimal" value={growth} onChange={(e) => setGrowth(e.target.value)} />
            </label>
            <label className="inline-field">
              {t('sales.an.col.dimension')}{' '}
              <select className="cell-input" value={generateFor} onChange={(e) => setGenerateFor(Number(e.target.value))}>
                {GENERATED_DIMENSIONS.map((d) => (
                  <option key={d} value={d}>
                    {t(`sales.an.dim.${d}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <button
              type="button"
              className="btn ghost"
              disabled={busy || Number.isNaN(growthPct)}
              onClick={() =>
                void run(
                  () => analysisApi.generateTargets(year, month, generateFor, growthPct),
                  (created) => t('sales.an.target.generated', { created }),
                  () => generateGuard.markClean(),
                )
              }
            >
              {t('sales.an.target.generate')}
            </button>
          </div>
          <p className="muted small">{t('sales.an.target.help')}</p>
        </section>
      )}
      {canManage && <TargetImport year={year} month={month} />}
    </div>
  );
}

/** Importul țintelor lunii din Excel (V7 3.3): întâi verificarea, apoi salvarea, numai dacă toate rândurile sunt corecte. */
function TargetImport({ year, month }: { readonly year: number; readonly month: number }) {
  const { busy, error, run } = useRunner();
  const [file, setFile] = useState<File>();
  // Verificarea tine de luna pentru care s-a facut: pe alta luna fisierul se verifica din nou.
  const period = `${year}-${month}`;
  const [checked, setChecked] = useState<{ readonly period: string; readonly result: TargetImportResult }>();
  const result = checked?.period === period ? checked.result : undefined;
  const send = async (confirm: boolean) => {
    if (file === undefined) return;
    const content = await fileToBase64(file);
    await run(
      () => analysisApi.importTargets(year, month, file.name, content, confirm),
      (r) =>
        r.importedRows > 0 ? t('sales.an.import.saved', { count: r.importedRows }) : t('sales.an.import.checked', { valid: r.validRows, errors: r.errorRows }),
      (r) => {
        setChecked({ period, result: r });
        if (r.importedRows > 0) setFile(undefined);
      },
    );
  };
  return (
    <section className="card" aria-label={t('sales.an.import.title')}>
      <h2>{t('sales.an.import.title')}</h2>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="toolbar">
        <button type="button" className="btn ghost" onClick={() => void downloadFile('/api/sales/targets/template', {}, 'tinte.xlsx')}>
          {t('sales.an.import.template')}
        </button>
        <input
          type="file"
          accept=".xlsx"
          aria-label={t('sales.an.import.file')}
          onChange={(e) => {
            setFile(e.target.files?.[0]);
            setChecked(undefined);
          }}
        />
        <button type="button" className="btn ghost" disabled={busy || file === undefined} onClick={() => void send(false)}>
          {t('sales.an.import.check')}
        </button>
        <button
          type="button"
          className="btn"
          disabled={busy || file === undefined || result === undefined || result.errorRows > 0 || result.validRows === 0}
          onClick={() => void send(true)}
        >
          {t('sales.an.import.save', { month: monthText(year, month) })}
        </button>
      </div>
      {result !== undefined && result.errors.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" className="num">
                {t('sales.an.import.row')}
              </th>
              <th scope="col">{t('sales.an.import.code')}</th>
              <th scope="col">{t('sales.an.import.error')}</th>
            </tr>
          </thead>
          <tbody>
            {result.errors.map((e, i) => (
              <tr key={`${e.row}-${i}`}>
                <td className="num">{e.row}</td>
                <td>{e.code ?? '—'}</td>
                <td>{e.message}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.an.import.help')}</p>
    </section>
  );
}

const statementPill: Record<number, string> = { 1: 'pill warn', 2: 'pill ok', 3: 'pill info' };

/** Vânzări › Rapoarte › Comisioane (02.03, V7 3.4, 4.2; macheta v7-04): extrasele lunii, liniile lor pe facturi încasate, aprobarea și exportul. */
export function CommissionStatementsPage() {
  const previous = previousMonth(todayIso());
  const [day, setDay] = useState(`${previous.year}-${String(previous.month).padStart(2, '0')}-01`);
  const { year, month } = monthRange(day);
  const statements = useCommissionStatements(year, month);
  const user = useCurrentUser();
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const [selected, setSelected] = useState<number | undefined>();
  const rows = statements.data ?? [];
  const currentId = selected ?? rows[0]?.id;
  const { busy, error, run } = useRunner();

  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesCommissions" subtitle="sales.an.cms.subtitle">
        {can('Sales.Commission.Manage') && (
          <button
            type="button"
            className="btn"
            disabled={busy}
            onClick={() =>
              void run(
                () => analysisApi.calculate(year, month),
                (written) => t('sales.an.cms.calculated', { written }),
              )
            }
          >
            {t('sales.an.cms.calculate', { month: monthText(year, month) })}
          </button>
        )}
      </Head>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesCommissions')}>
          <div className="toolbar">
            <label className="inline-field">
              {t('sales.an.monthOf')}{' '}
              <DateInput
                value={day}
                onChange={(v) => {
                  setDay(v ?? day);
                  setSelected(undefined);
                }}
                aria-label={t('sales.an.monthOf')}
              />
            </label>
            <strong>{monthText(year, month)}</strong>
          </div>
          {statements.data === undefined ? (
            failed(statements)
          ) : rows.length === 0 ? (
            <p className="muted">{t('sales.an.cms.empty')}</p>
          ) : (
            <table className="simple pick-list">
              <thead>
                <tr>
                  <th scope="col">{t('sales.an.col.statement')}</th>
                  <th scope="col" className="num">
                    {t('sales.an.col.base')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.an.col.total')}
                  </th>
                  <th scope="col">{t('sales.an.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((s) => (
                  <tr key={s.id} className={s.id === currentId ? 'current' : ''} onClick={() => setSelected(s.id)}>
                    <td>
                      <button type="button" className="link-button" aria-current={s.id === currentId} onClick={() => setSelected(s.id)}>
                        {s.number}
                      </button>
                      <div className="muted small">{s.agentName}</div>
                    </td>
                    <td className="num">{moneyText(s.baseAmountRon)}</td>
                    <td className="num">{moneyText(s.totalRon)}</td>
                    <td>
                      <span className={statementPill[s.status] ?? 'pill'}>{t(`sales.an.cms.status.${s.status}` as TextKey)}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card">
          {currentId === undefined ? (
            <p className="muted">{t('sales.an.cms.pick')}</p>
          ) : (
            <StatementCard key={currentId} id={currentId} canApprove={can('Sales.Commission.Approve')} busy={busy} run={run} />
          )}
        </section>
      </div>
    </div>
  );
}

function StatementCard({
  id,
  canApprove,
  busy,
  run,
}: {
  readonly id: number;
  readonly canApprove: boolean;
  readonly busy: boolean;
  readonly run: ReturnType<typeof useRunner>['run'];
}) {
  const detail = useCommissionStatement(id);
  const user = useCurrentUser();
  const showsMargin = user.data?.permissions.includes('Sales.Report.ViewMargin') ?? false;
  if (detail.data === undefined) return failed(detail);
  const s = detail.data.statement;
  return (
    <>
      <div className="card-head">
        <h2>
          {s.number} · {s.agentName}
        </h2>
        <span className={statementPill[s.status] ?? 'pill'}>{t(`sales.an.cms.status.${s.status}` as TextKey)}</span>
      </div>
      <div className="kpi-row">
        <Kpi label="sales.an.col.base" value={moneyText(s.baseAmountRon)} note={t(`sales.an.basis.${s.basis}` as TextKey)} />
        <Kpi label="sales.an.cms.rate" value={pct(s.ratePct)} note={`${s.schemeCode} · ${s.schemeName}`} />
        <Kpi label="sales.an.cms.commission" value={moneyText(s.commissionRon)} />
        <Kpi
          label="sales.an.cms.bonus"
          value={moneyText(s.bonusRon)}
          note={s.achievementPct == null ? t('sales.an.dash.noTarget') : t('sales.an.cms.achievement', { pct: numberText(s.achievementPct) })}
        />
        <Kpi label="sales.an.col.total" value={moneyText(s.totalRon)} tone="ok" />
      </div>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('sales.an.col.invoice')}</th>
            <th scope="col">{t('sales.an.col.customer')}</th>
            <th scope="col" className="num">
              {t('sales.an.col.net')}
            </th>
            {showsMargin && (
              <th scope="col" className="num">
                {t('sales.an.cms.invoiceMargin')}
              </th>
            )}
            <th scope="col" className="num">
              {t('sales.an.col.collected')}
            </th>
            <th scope="col" className="num">
              {t('sales.an.col.base')}
            </th>
            <th scope="col" className="num">
              {t('sales.an.cms.commission')}
            </th>
          </tr>
        </thead>
        <tbody>
          {detail.data.lines.map((l) => (
            <tr key={l.id}>
              <td>
                <Link to={`/vanzari/facturi/${l.invoiceId}`}>{l.invoiceNumber ?? `#${l.invoiceId}`}</Link>
                <div className="muted small">{dateText(l.docDate)}</div>
              </td>
              <td>{l.partnerName}</td>
              <td className="num">{moneyText(l.netAmountRon)}</td>
              {showsMargin && <td className="num">{moneyText(l.marginAmountRon)}</td>}
              <td className="num">{moneyText(l.collectedRon)}</td>
              <td className="num">{moneyText(l.baseAmountRon)}</td>
              <td className="num">{moneyText(l.commissionRon)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {detail.data.lines.length === 0 && <p className="muted">{t('sales.an.cms.noLines')}</p>}
      {s.approvedAt != null && (
        <p className="muted small">{t('sales.an.cms.approvedBy', { name: s.approvedByName ?? '—', date: dateText(s.approvedAt, true) })}</p>
      )}
      {canApprove && s.status !== StatementStatus.exported && (
        <div className="actions">
          {s.status === StatementStatus.calculated && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() => void run(() => analysisApi.approve(s.id, s.rowVersion), t('sales.an.cms.approved'))}
            >
              {t('sales.an.cms.approve')}
            </button>
          )}
          {s.status === StatementStatus.approved && (
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() => void run(() => analysisApi.exportStatement(s.id, s.rowVersion), t('sales.an.cms.exported'))}
            >
              {t('sales.an.cms.export')}
            </button>
          )}
        </div>
      )}
    </>
  );
}

/** Vânzări › Rapoarte › Nivel de servire (02.03, V7 3.5, 4.3; macheta v7-05): OTIF, la timp, complet și vânzările pierdute pe motiv și articol. */
export function ServiceLevelPage() {
  const month = monthRange(todayIso());
  const [range, setRange] = useState({ from: month.from, to: month.to });
  const report = useServiceLevel(range.from, range.to);
  const r = report.data;
  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesServiceLevel" subtitle="sales.an.svc.subtitle" />
      <SavedViews reportCode={SALES_REPORT_CODE.service} state={NO_FILTERS} onApply={ignoreFilters} isState={isNoFilters} />
      <section className="card">
        <div className="toolbar">
          <Period from={range.from} to={range.to} onChange={(from, to) => setRange({ from, to })} />
        </div>
        {r === undefined ? (
          failed(report)
        ) : (
          <>
            <div className="kpi-row">
              <Kpi
                label="sales.an.svc.otif"
                value={pct(r.otifPct)}
                note={t('sales.an.svc.lines', { part: r.otif, all: r.lines })}
                tone={r.otifPct != null && Number(r.otifPct) >= 95 ? 'ok' : undefined}
              />
              <Kpi label="sales.an.svc.onTime" value={pct(r.onTimePct)} note={t('sales.an.svc.lines', { part: r.onTime, all: r.lines })} />
              <Kpi label="sales.an.svc.complete" value={pct(r.completePct)} note={t('sales.an.svc.lines', { part: r.complete, all: r.lines })} />
              <Kpi label="sales.an.svc.fillRate" value={pct(r.fillRatePct)} />
              <Kpi label="sales.an.svc.lost" value={moneyText(r.lostAmountRon)} />
            </div>
            <h2>{t('sales.an.svc.byCustomer')}</h2>
            {r.customers.length === 0 ? (
              <p className="muted">{t('sales.an.empty')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.an.col.customer')}</th>
                    <th scope="col" className="num">
                      {t('sales.an.col.lines')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.svc.otifShort')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.svc.fillShort')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {r.customers.map((c) => (
                    <tr key={c.partnerId}>
                      <td>{c.partnerName}</td>
                      <td className="num">{c.lines}</td>
                      <td className="num">{pct(c.otifPct)}</td>
                      <td className="num">{pct(c.fillRatePct)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <h2>{t('sales.an.svc.lostTitle')}</h2>
            {r.lost.length === 0 ? (
              <p className="muted">{t('sales.an.svc.noLost')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.an.col.item')}</th>
                    <th scope="col">{t('sales.an.col.reason')}</th>
                    <th scope="col" className="num">
                      {t('sales.an.col.lines')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.col.qty')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.an.svc.lost')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {r.lost.map((l) => (
                    <tr key={`${l.itemVariantId}-${l.reasonId ?? 0}`}>
                      <td>
                        {l.variantCode} · {l.variantName}
                      </td>
                      <td>{l.reasonName ?? '—'}</td>
                      <td className="num">{l.lines}</td>
                      <td className="num">{numberText(l.lostQty)}</td>
                      <td className="num">{moneyText(l.lostAmountRon)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </>
        )}
        <p className="muted small">{t('sales.an.svc.help')}</p>
      </section>
    </div>
  );
}

const DOC_ROUTE: Record<string, string> = {
  'Sales.Quote': '/vanzari/oferte',
  'Sales.Order': '/vanzari/comenzi',
  'Sales.Proforma': '/vanzari/proforme',
  'Sales.DeliveryOrder': '/vanzari/dispozitii',
  'Sales.DeliveryNote': '/vanzari/avize',
  'Sales.Invoice': '/vanzari/facturi',
  'Sales.CreditNote': '/vanzari/facturi',
  'Sales.CustomerReturn': '/vanzari/retururi',
};
const docTypeText = (type: string) => (DOC_ROUTE[type] === undefined ? type : t(`sales.an.doc.${type}` as TextKey));

/** Vânzări › Rapoarte › Drumul documentului (02.03, V7 3.6, 4.4; macheta v7-06): de la ofertă la încasare, cu ce așteaptă fiecare ramură. */
export function SalesTracePage() {
  const [type, setType] = useState<string>('Sales.Order');
  const [idText, setIdText] = useState('');
  const [asked, setAsked] = useState<{ type: string; id: number } | undefined>();
  const [search, setSearch] = useState<{ type: string; number: string }>({ type: 'Sales.Order', number: '' });
  const trace = useSalesTrace(asked?.type ?? type, asked?.id);
  const found = useFindSalesDocument(search.type, search.number);
  // „#123” = identificatorul; altfel textul e numărul documentului (căutare după început).
  const byId = /^#\d+$/.test(idText.trim());
  const id = byId ? Number(idText.trim().slice(1)) : Number.NaN;
  const nodes = trace.data === undefined ? [] : orderTrace(trace.data.nodes);
  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesTrace" subtitle="sales.an.trace.subtitle" />
      <section className="card">
        <form
          className="toolbar"
          onSubmit={(e) => {
            e.preventDefault();
            if (byId && Number.isInteger(id) && id > 0) setAsked({ type, id });
            else if (idText.trim() !== '') setSearch({ type, number: idText.trim() });
          }}
        >
          <label className="inline-field">
            {t('sales.an.trace.type')}{' '}
            <select className="cell-input" value={type} onChange={(e) => setType(e.target.value)}>
              {SALES_DOC_TYPES.map((x) => (
                <option key={x} value={x}>
                  {docTypeText(x)}
                </option>
              ))}
            </select>
          </label>
          <label className="inline-field">
            {t('sales.an.trace.id')} <input className="cell-input num" inputMode="numeric" value={idText} onChange={(e) => setIdText(e.target.value)} />
          </label>
          <button type="submit" className="btn" disabled={idText.trim() === ''}>
            {t('sales.an.trace.show')}
          </button>
        </form>
        {search.number !== '' &&
          !byId &&
          (found.data === undefined ? (
            failed(found)
          ) : found.data.length === 0 ? (
            <p className="muted">{t('sales.an.trace.notFound')}</p>
          ) : (
            <ul className="plain-list">
              {found.data.map((f) => (
                <li key={f.documentId}>
                  <button
                    type="button"
                    className="link-button"
                    onClick={() => {
                      setAsked({ type: search.type, id: f.documentId });
                      setSearch({ ...search, number: '' });
                    }}
                  >
                    {docTypeText(search.type)} {f.number ?? `#${f.documentId}`}
                  </button>
                  <span className="muted small">
                    {' '}
                    · {dateText(f.docDate)}
                    {f.partnerName == null ? '' : ` · ${f.partnerName}`}
                  </span>
                </li>
              ))}
            </ul>
          ))}
        {asked === undefined ? (
          <p className="muted">{t('sales.an.trace.pick')}</p>
        ) : trace.data === undefined ? (
          failed(trace)
        ) : (
          <ol className="trail-steps">
            {nodes.map((n) => (
              <li
                key={`${n.documentType}-${n.documentId}`}
                className={n.depth === 0 ? 'trail-current' : 'trail-step'}
                style={{ paddingInlineStart: `${Math.max(0, Math.abs(n.depth) - 1) * 16}px` }}
                aria-current={n.depth === 0 ? 'true' : undefined}
              >
                <div>
                  {DOC_ROUTE[n.documentType] === undefined ? (
                    <strong>
                      {docTypeText(n.documentType)} #{n.documentId}
                    </strong>
                  ) : (
                    <Link to={`${DOC_ROUTE[n.documentType]}/${n.documentId}`}>
                      <strong className={n.isCancelled ? 'struck' : undefined}>
                        {docTypeText(n.documentType)} {n.number ?? `#${n.documentId}`}
                      </strong>
                    </Link>
                  )}
                  {n.depth === 0 && <span className="pill info">{t('sales.an.trace.this')}</span>}
                  {n.pending != null && <span className="pill warn">{t(`sales.an.pending.${n.pending}` as TextKey)}</span>}
                  {n.isCancelled && <span className="pill off">{t('sales.an.trace.cancelled')}</span>}
                  <div className="muted small">
                    {[
                      n.docDate == null ? undefined : dateText(n.docDate),
                      n.partnerName ?? undefined,
                      n.valueRon == null ? undefined : moneyText(n.valueRon),
                      n.collectedRon == null ? undefined : t('sales.an.trace.collected', { amount: moneyText(n.collectedRon) }),
                      n.validatedByName == null ? undefined : t('sales.an.trace.by', { name: n.validatedByName }),
                    ]
                      .filter((x) => x !== undefined)
                      .join(' · ')}
                  </div>
                </div>
              </li>
            ))}
          </ol>
        )}
        <p className="muted small">{t('sales.an.trace.help')}</p>
      </section>
      <LotTrail />
    </div>
  );
}

/** Drumul pe lot (V7 3.6): avizele care au scos lotul, cu clientul, comanda, facturile și retururile. */
function LotTrail() {
  const [text, setText] = useState('');
  const [lot, setLot] = useState('');
  const trail = useSalesLotTrace(lot);
  const r = trail.data;
  return (
    <section className="card" aria-label={t('sales.an.lot.title')}>
      <h2>{t('sales.an.lot.title')}</h2>
      <form
        className="toolbar"
        onSubmit={(e) => {
          e.preventDefault();
          setLot(text.trim());
        }}
      >
        <label className="inline-field">
          {t('sales.an.lot.code')} <input className="cell-input" value={text} maxLength={50} onChange={(e) => setText(e.target.value)} />
        </label>
        <button type="submit" className="btn" disabled={text.trim() === ''}>
          {t('sales.an.trace.show')}
        </button>
      </form>
      {lot === '' ? (
        <p className="muted">{t('sales.an.lot.pick')}</p>
      ) : r === undefined ? (
        failed(trail)
      ) : r.rows.length === 0 ? (
        <p className="muted">{t('sales.an.lot.empty')}</p>
      ) : (
        <>
          <p className="muted small">{t('sales.an.lot.summary', { qty: numberText(r.qtyBase), customers: r.customers })}</p>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.an.lot.note')}</th>
                <th scope="col">{t('sales.an.col.customer')}</th>
                <th scope="col">{t('sales.an.col.item')}</th>
                <th scope="col" className="num">
                  {t('sales.an.col.qty')}
                </th>
                <th scope="col">{t('sales.an.lot.expiry')}</th>
                <th scope="col">{t('sales.an.lot.order')}</th>
                <th scope="col">{t('sales.an.lot.invoices')}</th>
                <th scope="col">{t('sales.an.lot.returns')}</th>
              </tr>
            </thead>
            <tbody>
              {r.rows.map((x, i) => (
                <tr key={`${x.deliveryNoteId}-${x.itemVariantId}-${i}`}>
                  <td>
                    <Link to={`/vanzari/avize/${x.deliveryNoteId}`}>{x.deliveryNoteNumber ?? `#${x.deliveryNoteId}`}</Link>
                    <div className="muted small">{dateText(x.docDate)}</div>
                  </td>
                  <td>{x.partnerName}</td>
                  <td>
                    {x.variantCode} · {x.variantName}
                  </td>
                  <td className="num">{numberText(x.qtyBase)}</td>
                  <td>{x.expiryDate == null ? '—' : dateText(x.expiryDate)}</td>
                  <td>{x.orderId == null ? '—' : <Link to={`/vanzari/comenzi/${x.orderId}`}>{x.orderNumber ?? `#${x.orderId}`}</Link>}</td>
                  <td>
                    {x.invoices.length === 0 ? (
                      <span className="pill warn">{t('sales.an.pending.NOT_INVOICED')}</span>
                    ) : (
                      x.invoices.map((d) => (
                        <Link key={d.id} to={`/vanzari/facturi/${d.id}`}>
                          {d.number}{' '}
                        </Link>
                      ))
                    )}
                  </td>
                  <td>
                    {x.returns.length === 0
                      ? '—'
                      : x.returns.map((d) => (
                          <Link key={d.id} to={`/vanzari/retururi/${d.id}`}>
                            {d.number}{' '}
                          </Link>
                        ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </section>
  );
}

/** Vânzări › Rapoarte › Jurnal de excepții (02.03, V7 3.7; macheta v7-07): aprobările peste reguli, cine le-a cerut, cine le-a aprobat și de ce. */
export function SalesExceptionLogPage() {
  const month = monthRange(todayIso());
  const [range, setRange] = useState({ from: month.from, to: month.to });
  const [code, setCode] = useState('');
  const log = useSalesExceptions(range.from, range.to, code);
  const rows = log.data ?? [];
  return (
    <div className="page wide purchasing-page sales-panel">
      <Head title="menu.salesExceptionLog" subtitle="sales.an.exc.subtitle" />
      <section className="card">
        <div className="toolbar">
          <Period from={range.from} to={range.to} onChange={(from, to) => setRange({ from, to })} />
          <label className="inline-field">
            {t('sales.an.exc.kind')}{' '}
            <select className="cell-input" value={code} onChange={(e) => setCode(e.target.value)}>
              <option value="">{t('sales.an.exc.all')}</option>
              {EXCEPTION_CODES.map((c) => (
                <option key={c} value={c}>
                  {t(`sales.an.exc.code.${c}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        </div>
        {log.data === undefined ? (
          failed(log)
        ) : rows.length === 0 ? (
          <p className="muted">{t('sales.an.exc.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.an.col.when')}</th>
                <th scope="col">{t('sales.an.exc.kind')}</th>
                <th scope="col">{t('sales.an.col.document')}</th>
                <th scope="col">{t('sales.an.col.customer')}</th>
                <th scope="col" className="num">
                  {t('sales.an.col.amount')}
                </th>
                <th scope="col">{t('sales.an.col.approvedBy')}</th>
                <th scope="col">{t('sales.an.col.reason')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((e) => (
                <tr key={e.id}>
                  <td>{dateText(e.occurredAt, true)}</td>
                  <td>
                    {(EXCEPTION_CODES as readonly string[]).includes(e.exceptionCode) ? t(`sales.an.exc.code.${e.exceptionCode}` as TextKey) : e.exceptionCode}
                  </td>
                  <td>
                    {DOC_ROUTE[e.docType] === undefined ? (
                      (e.docNumber ?? docTypeText(e.docType))
                    ) : (
                      <Link to={`${DOC_ROUTE[e.docType]}/${e.docId}`}>{e.docNumber ?? `#${e.docId}`}</Link>
                    )}
                  </td>
                  <td>
                    {e.partnerName ?? '—'}
                    {e.agentName != null && <div className="muted small">{e.agentName}</div>}
                  </td>
                  <td className="num">{moneyText(e.amountRon)}</td>
                  <td>
                    {e.approvedByName}
                    {e.requestedBy !== e.approvedBy && <div className="muted small">{t('sales.an.exc.requestedBy', { name: e.requestedByName })}</div>}
                  </td>
                  <td>{e.reason}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.an.exc.help')}</p>
      </section>
    </div>
  );
}
