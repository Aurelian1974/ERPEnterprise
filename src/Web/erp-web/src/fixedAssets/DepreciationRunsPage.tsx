import { useRef, useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { tabKeyTarget } from '../components/tabs';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import {
  activeRun,
  exceptionKey,
  monthLabel,
  previousMonth,
  runApi,
  runKeys,
  runStatusKey,
  useDepreciationRun,
  useDepreciationRuns,
  useDepreciationSimulation,
  type DepreciationRun,
} from './depreciationApi';
import { useExclusive } from '../components/useExclusive';

const TABS = [
  ['groups', 'fa.run.tab.groups'],
  ['costCenters', 'fa.run.tab.costCenters'],
  ['catchUps', 'fa.run.tab.catchUps'],
  ['grants', 'fa.run.tab.grants'],
  ['exceptions', 'fa.run.tab.exceptions'],
] as const satisfies readonly (readonly [string, TextKey])[];
type Tab = (typeof TABS)[number][0];

/** Luna din adresa („?luna=2026-11”) sau luna trecuta. */
function monthFrom(param: string | null): string {
  return param !== null && /^\d{4}-(0[1-9]|1[0-2])$/.test(param) ? `${param}-01` : previousMonth(todayIso());
}

/**
 * Mijloace fixe › Amortizare › Amortizarea lunii (02.15 M3 3.2, macheta m3-01): documentul AML al lunii (sau simularea, cat luna nu are document), cu
 * totalurile pe regim, defalcarea pe grupe si centre de cost, recuperarile, exceptiile si nota care va rezulta; generarea, validarea si contarea,
 * stornarea si anularea ciornei. Cotele vin din planuri si nu se editeaza; sumele vin ca text de pe server (UI-05).
 */
export function DepreciationRunsPage() {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const [params, setParams] = useSearchParams();
  const month = monthFrom(params.get('luna'));
  const year = Number(month.slice(0, 4));
  const runs = useDepreciationRuns(year);
  const active = runs.data === undefined ? undefined : activeRun(runs.data, month);
  const run = useDepreciationRun(active?.id);
  const simulation = useDepreciationSimulation(month, runs.data !== undefined && active === undefined);
  const doc: DepreciationRun | undefined = active === undefined ? simulation.data : run.data;
  const [tab, setTab] = useState<Tab>('groups');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const [reversing, setReversing] = useState(false);
  const [reason, setReason] = useState('');
  const buttons = useRef(new Map<Tab, HTMLButtonElement>());
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  const setMonth = (value: string) => {
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        next.set('luna', value.slice(0, 7));
        return next;
      },
      { replace: true },
    );
    setError(undefined);
    setReversing(false);
  };

  const act = exclusive(async (work: () => Promise<unknown>, message: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await work();
      await queryClient.invalidateQueries({ queryKey: runKeys.all });
      setReversing(false);
      setReason('');
      notify(t(message, { month: monthLabel(month) }));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  const open = (key: Tab, focus = false) => {
    setTab(key);
    if (focus) {
      buttons.current.get(key)?.focus();
    }
  };

  const loadError = runs.isError ? runs.error : run.isError ? run.error : simulation.isError ? simulation.error : undefined;
  const status = doc?.status ?? 0;
  const blocking = doc?.exceptions.filter((e) => e.isBlocking).length ?? 0;
  const rowVersion = doc?.rowVersion ?? '';
  const id = doc?.id ?? 0;

  const panel = (key: Tab, content: ReactNode) => (
    <div role="tabpanel" id={`fa-run-panel-${key}`} aria-labelledby={`fa-run-tab-${key}`} hidden={tab !== key}>
      {tab === key && content}
    </div>
  );

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.depreciation')} › {doc?.number ?? t('menu.faDepreciation')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faDepreciation')}</h1>
          <div className="sub2">{t('fa.run.subtitle')}</div>
        </div>
        <div className="actions">
          <label>
            {t('fa.run.month')}{' '}
            <input
              type="month"
              value={month.slice(0, 7)}
              onChange={(e) => {
                if (e.target.value !== '') {
                  setMonth(e.target.value);
                }
              }}
            />
          </label>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {loadError !== undefined && (
        <LoadError message={problemMessage(loadError)} onRetry={() => void queryClient.invalidateQueries({ queryKey: runKeys.all })} />
      )}
      {doc === undefined && loadError === undefined && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {doc !== undefined && (
        <>
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('fa.run.assets')}</div>
              <div className="kpi-value">{doc.assetCount}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('fa.run.book')}</div>
              <div className="kpi-value">{formatAmount(doc.bookAmount)}</div>
              <div className="muted small">{t('fa.run.bookHint')}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('fa.run.tax')}</div>
              <div className="kpi-value">{formatAmount(doc.taxAmount)}</div>
              <div className="muted small">{t('fa.run.taxHint')}</div>
            </div>
            {Number(doc.grantRelease) !== 0 && (
              <div className="kpi">
                <div className="kpi-label">{t('fa.run.grant')}</div>
                <div className="kpi-value">{formatAmount(doc.grantRelease)}</div>
                <div className="muted small">{t('fa.run.grantHint')}</div>
              </div>
            )}
            {Number(doc.surplusAmount) !== 0 && (
              <div className="kpi">
                <div className="kpi-label">{t('fa.run.surplus')}</div>
                <div className="kpi-value">{formatAmount(doc.surplusAmount)}</div>
                <div className="muted small">{t('fa.run.surplusHint')}</div>
              </div>
            )}
            <div className={blocking > 0 ? 'kpi bad' : 'kpi'}>
              <div className="kpi-label">{t('fa.run.exceptions')}</div>
              <div className="kpi-value">{doc.exceptions.length}</div>
              <div className="muted small">{t('fa.run.blocking', { count: blocking })}</div>
            </div>
          </div>
          <div className="card">
            <div className="head">
              <div>
                <h2>
                  {doc.number ?? t('fa.run.title', { month: monthLabel(month) })}{' '}
                  <span className={status === 3 ? 'pill ok' : status === 1 ? 'pill warn' : 'pill'}>{t(runStatusKey(status))}</span>
                </h2>
                <div className="muted small">
                  {status === 0
                    ? t('fa.run.simulationNote')
                    : t('fa.run.generated', { by: t(doc.generatedBy === 1 ? 'fa.run.byJob' : 'fa.run.byUser'), at: dateText(doc.generatedAt, true) })}
                  {doc.validatedAt != null && ` · ${t('fa.run.validatedAt', { at: dateText(doc.validatedAt, true) })}`}
                </div>
              </div>
              <div className="actions">
                {(status === 0 || status === 1) && can('FixedAssets.Depreciation.Generate') && (
                  <button
                    type="button"
                    className="btn ghost"
                    disabled={busy}
                    onClick={() => void act(() => runApi.generate(month), status === 1 ? 'fa.run.regenerated' : 'fa.run.generatedOk')}
                  >
                    {t(status === 1 ? 'fa.run.regenerate' : 'fa.run.generate')}
                  </button>
                )}
                {status === 1 && can('FixedAssets.Depreciation.Generate') && (
                  <button type="button" className="btn ghost" disabled={busy} onClick={() => void act(() => runApi.cancel(id, rowVersion), 'fa.run.cancelled')}>
                    {t('fa.run.cancel')}
                  </button>
                )}
                {status === 1 && can('FixedAssets.Depreciation.Validate') && (
                  <button
                    type="button"
                    className="btn"
                    disabled={busy || blocking > 0}
                    onClick={() => void act(() => runApi.validate(id, rowVersion), 'fa.run.validated')}
                  >
                    {t('fa.run.validate')}
                  </button>
                )}
                {status === 3 && can('FixedAssets.Depreciation.Reverse') && !reversing && (
                  <button type="button" className="btn ghost" onClick={() => setReversing(true)}>
                    {t('fa.doc.reverse')}
                  </button>
                )}
              </div>
            </div>
            {reversing && (
              <fieldset>
                <legend>{t('fa.doc.reverse')}</legend>
                <label className="stacked">
                  {t('fa.doc.reason')}
                  <input className="cell-input" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
                </label>
                <p className="muted small">{t('fa.run.reverseHint')}</p>
                <div className="actions">
                  <button type="button" className="btn ghost" onClick={() => setReversing(false)}>
                    {t('common.cancel')}
                  </button>
                  <button
                    type="button"
                    className="btn danger"
                    disabled={busy || reason.trim() === ''}
                    onClick={() => void act(() => runApi.reverse(id, rowVersion, reason.trim()), 'fa.run.reversed')}
                  >
                    {t('fa.doc.reverse')}
                  </button>
                </div>
              </fieldset>
            )}
            <div className="tabs" role="tablist" aria-label={t('menu.faDepreciation')}>
              {TABS.map(([key, label], index) => (
                <button
                  key={key}
                  ref={(b) => {
                    if (b === null) {
                      buttons.current.delete(key);
                    } else {
                      buttons.current.set(key, b);
                    }
                  }}
                  type="button"
                  role="tab"
                  id={`fa-run-tab-${key}`}
                  aria-selected={tab === key}
                  aria-controls={`fa-run-panel-${key}`}
                  tabIndex={tab === key ? 0 : -1}
                  className={tab === key ? 'tab on' : 'tab'}
                  onClick={() => open(key)}
                  onKeyDown={(event) => {
                    const target = tabKeyTarget(index, event.key, TABS.length);
                    const next = target === undefined ? undefined : TABS[target]?.[0];
                    if (next !== undefined) {
                      event.preventDefault();
                      open(next, true);
                    }
                  }}
                >
                  {t(label)}{' '}
                  {key === 'catchUps'
                    ? doc.catchUps.length
                    : key === 'exceptions'
                      ? doc.exceptions.length
                      : key === 'grants'
                        ? (doc.grantReleases ?? []).length
                        : ''}
                </button>
              ))}
            </div>
            {panel('groups', <GroupsTable doc={doc} />)}
            {panel('costCenters', <CostCentersTable doc={doc} />)}
            {panel('catchUps', <CatchUpsTable doc={doc} />)}
            {panel('grants', <GrantReleasesTable doc={doc} />)}
            {panel('exceptions', <ExceptionsTable doc={doc} />)}
          </div>
          <div className="card">
            <h2>{t('fa.run.note')}</h2>
            {(doc.note ?? []).length === 0 ? (
              <p className="muted">{t('fa.run.noteEmpty')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('fa.run.debit')}</th>
                    <th scope="col">{t('fa.run.credit')}</th>
                    <th scope="col" className="num">
                      {t('fa.run.amount')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {(doc.note ?? []).map((n) => (
                    <tr key={n.creditAccount ?? '-'}>
                      <td className="mono">6811</td>
                      <td className="mono">{n.creditAccount ?? '—'}</td>
                      <td className="num">{formatAmount(n.amount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <p className="muted small">{t('fa.run.closeHint')}</p>
          </div>
        </>
      )}
      {runs.data !== undefined && runs.data.length > 0 && (
        <div className="card">
          <h2>{t('fa.run.history', { year })}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.run.month')}</th>
                <th scope="col">{t('fa.run.number')}</th>
                <th scope="col">{t('fa.run.status')}</th>
                <th scope="col" className="num">
                  {t('fa.run.assets')}
                </th>
                <th scope="col" className="num">
                  {t('fa.run.book')}
                </th>
                <th scope="col" className="num">
                  {t('fa.run.tax')}
                </th>
                <th scope="col" className="num">
                  {t('fa.run.exceptions')}
                </th>
              </tr>
            </thead>
            <tbody>
              {runs.data.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`?luna=${r.periodMonth.slice(0, 7)}`}>{monthLabel(r.periodMonth)}</Link>
                  </td>
                  <td className="mono">{r.number ?? '—'}</td>
                  <td>{t(runStatusKey(r.status))}</td>
                  <td className="num">{r.assetCount}</td>
                  <td className="num">{formatAmount(r.bookAmount)}</td>
                  <td className="num">{formatAmount(r.taxAmount)}</td>
                  <td className="num">{r.exceptionCount}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function GroupsTable({ doc }: { readonly doc: DepreciationRun }) {
  const groups = doc.groups ?? [];
  if (groups.length === 0) {
    return <p className="muted">{t('fa.run.noLines')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.run.group')}</th>
          <th scope="col">{t('fa.run.account')}</th>
          <th scope="col" className="num">
            {t('fa.run.assets')}
          </th>
          <th scope="col" className="num">
            {t('fa.run.book')}
          </th>
          <th scope="col" className="num">
            {t('fa.run.tax')}
          </th>
          <th scope="col" className="num">
            {t('fa.run.difference')}
          </th>
        </tr>
      </thead>
      <tbody>
        {groups.map((g) => (
          <tr key={g.assetGroupId}>
            <td>
              <span className="mono">{g.code}</span> {g.name}
            </td>
            <td className="mono">{g.account ?? '—'}</td>
            <td className="num">{g.lines}</td>
            <td className="num">{formatAmount(g.book)}</td>
            <td className="num">{formatAmount(g.tax)}</td>
            <td className="num">{formatAmount(g.difference)}</td>
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr>
          <th scope="row" colSpan={3}>
            {t('fa.run.total')}
          </th>
          <td className="num">{formatAmount(doc.bookAmount)}</td>
          <td className="num">{formatAmount(doc.taxAmount)}</td>
          <td />
        </tr>
      </tfoot>
    </table>
  );
}

function CostCentersTable({ doc }: { readonly doc: DepreciationRun }) {
  const centers = doc.costCenters ?? [];
  if (centers.length === 0) {
    return <p className="muted">{t('fa.run.noLines')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.run.costCenter')}</th>
          <th scope="col" className="num">
            {t('fa.run.assets')}
          </th>
          <th scope="col" className="num">
            {t('fa.run.book')}
          </th>
          <th scope="col" className="num">
            {t('fa.run.tax')}
          </th>
        </tr>
      </thead>
      <tbody>
        {centers.map((c) => (
          <tr key={c.costCenterId ?? 0}>
            <td className="mono">{c.code ?? t('fa.run.noCostCenter')}</td>
            <td className="num">{c.lines}</td>
            <td className="num">{formatAmount(c.book)}</td>
            <td className="num">{formatAmount(c.tax)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function CatchUpsTable({ doc }: { readonly doc: DepreciationRun }) {
  if (doc.catchUps.length === 0) {
    return <p className="muted">{t('fa.run.noCatchUps')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.reading.asset')}</th>
          <th scope="col">{t('fa.run.bookCode')}</th>
          <th scope="col">{t('fa.run.planMonth')}</th>
          <th scope="col" className="num">
            {t('fa.run.amount')}
          </th>
          <th scope="col">{t('fa.run.reason')}</th>
        </tr>
      </thead>
      <tbody>
        {doc.catchUps.map((c) => (
          <tr key={`${String(c.assetId)}-${c.bookCode}-${c.planMonth}`}>
            <td>
              <Link to={`/mijloace-fixe/fise?id=${String(c.assetId)}`}>
                <span className="mono">{c.inventoryNumber ?? '—'}</span> {c.name}
              </Link>
            </td>
            <td>{c.bookCode}</td>
            <td>{monthLabel(c.planMonth)}</td>
            <td className="num">{formatAmount(c.amount)}</td>
            <td>{c.reason ?? ''}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Reluarea 4753 / 4754 = 7584 pe grupă și centru de cost (M7.8; plan 5.1, E17); restul pe fișă e în tab-ul „Subvenții” al fișei. */
function GrantReleasesTable({ doc }: { readonly doc: DepreciationRun }) {
  if ((doc.grantReleases ?? []).length === 0) {
    return <p className="muted">{t('fa.run.noGrants')}</p>;
  }
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.run.group')}</th>
            <th scope="col">{t('fa.run.costCenter')}</th>
            <th scope="col" className="num">
              {t('fa.run.assets')}
            </th>
            <th scope="col" className="num">
              {t('fa.run.amount')}
            </th>
          </tr>
        </thead>
        <tbody>
          {(doc.grantReleases ?? []).map((g) => (
            <tr key={`${String(g.assetGroupId)}-${String(g.costCenterId ?? 0)}`}>
              <td>
                <span className="mono">{g.code}</span> {g.name}
              </td>
              <td>{g.costCenterCode ?? '—'}</td>
              <td className="num">{g.lines}</td>
              <td className="num">{formatAmount(g.amount)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small">{t('fa.run.grantNote')}</p>
    </>
  );
}

function ExceptionsTable({ doc }: { readonly doc: DepreciationRun }) {
  if (doc.exceptions.length === 0) {
    return <p className="muted">{t('fa.run.noExceptions')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.reading.asset')}</th>
          <th scope="col">{t('fa.run.bookCode')}</th>
          <th scope="col">{t('fa.run.exceptionKind')}</th>
          <th scope="col">{t('fa.run.detail')}</th>
        </tr>
      </thead>
      <tbody>
        {doc.exceptions.map((e) => (
          <tr key={`${String(e.assetId)}-${e.bookCode ?? ''}-${e.kind}`}>
            <td>
              <Link to={`/mijloace-fixe/fise?id=${String(e.assetId)}`}>
                <span className="mono">{e.inventoryNumber ?? '—'}</span> {e.name}
              </Link>
            </td>
            <td>{e.bookCode ?? '—'}</td>
            <td>
              <span className={e.isBlocking ? 'pill bad' : 'pill'}>{t(exceptionKey(e.kind))}</span>
            </td>
            <td>{e.detail ?? ''}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
