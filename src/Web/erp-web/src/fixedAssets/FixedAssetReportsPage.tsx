import { useRef, useState } from 'react';
import { DateInput } from '../components/DateInput';
import { Link, useSearchParams } from 'react-router';
import { downloadFile } from '../api/download';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { tabKeyTarget } from '../components/tabs';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { ExportButtons, type ExportFormat } from '../reports/ExportButtons';
import { dateText } from '../sales/salesApi';
import {
  STALE_DAYS,
  exportQuery,
  reportFrom,
  useAssetIntakeSummary,
  useAssetsWithoutCommissioning,
  useDepreciationMonthReport,
  useExpiringWarranties,
  useFullyDepreciatedAssets,
  visibleReports,
  reportSections,
  type FaReport,
} from './reportsApi';
import { monthLabel, previousMonth } from './depreciationApi';
import { DisposalChargesReport, DisposalRegisterReport, DisposalResultsReport, RecoveredMaterialsReport } from './DisposalReports';
import { DepreciationStatementReport, GroupBalanceReport, InUseGroupedReport, NumberRegisterReport } from './RegisterReports';
import { ByResponsibleReport, ConservationsReport, ImpairmentsReport, MovementsReport, ValueChangesReport } from './OperationReports';

const money = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));
const assetLink = (id: number, number: string, name: string) => (
  <Link to={`/mijloace-fixe/fise?id=${id}`}>
    <span className="mono">{number}</span> {name}
  </Link>
);

/** Mijloace fixe › Rapoarte (02.15 M2 10): fișele fără PIF, garanțiile care expiră și intrările în perioadă, cu exportul motorului comun. */
export function FixedAssetReportsPage() {
  const user = useCurrentUser();
  const canViewValues = user.data?.permissions.includes('FixedAssets.Asset.ViewValues') ?? false;
  const [params, setParams] = useSearchParams();
  const canViewDepreciation = user.data?.permissions.includes('FixedAssets.Depreciation.View') ?? false;
  const canViewInUse = user.data?.permissions.includes('FixedAssets.InUse.View') ?? false;
  const report = reportFrom(params.get('raport'), canViewValues, canViewDepreciation, canViewInUse);
  const reports = visibleReports(canViewValues, canViewDepreciation, canViewInUse);
  const today = todayIso();
  // Parametrii din tabloul de bord (plan 5.1, E9): vechimea fișelor fără PIF și fereastra garanțiilor.
  const [minAgeDays, setMinAgeDays] = useState(() => (params.get('vechime') === String(STALE_DAYS) ? STALE_DAYS : 0));
  const [days, setDays] = useState(() => ([30, 60, 90, 180].includes(Number(params.get('zile'))) ? Number(params.get('zile')) : 60));
  const [from, setFrom] = useState(`${today.slice(0, 8)}01`);
  const [to, setTo] = useState(today);
  const [month, setMonth] = useState(() => previousMonth(today));
  const [employeeId, setEmployeeId] = useState<number | null>(null);
  const [atDate, setAtDate] = useState(today);
  const [year, setYear] = useState(Number(today.slice(0, 4)));
  const [assetGroupId, setAssetGroupId] = useState<number | null>(null);
  const [transactionTypeId, setTransactionTypeId] = useState<number | null>(null);
  const [bookCode, setBookCode] = useState('BOOK');
  const [groupBy, setGroupBy] = useState(1);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const { notify } = useNotifier();
  const buttons = useRef(new Map<FaReport, HTMLButtonElement>());

  const open = (code: FaReport, focus = false) => {
    setParams({ raport: code }, { replace: true });
    if (focus) {
      buttons.current.get(code)?.focus();
    }
  };

  const onExport = async (format: ExportFormat) => {
    setBusy(true);
    setError(undefined);
    try {
      await downloadFile(
        `/api/fixed-assets/reports/${report}/export`,
        exportQuery(report, { minAgeDays, days, from, to, month, employeeId, atDate, year, assetGroupId, groupBy, transactionTypeId, bookCode }, format),
      );
      notify(t('fa.report.downloaded'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faReports')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faReports')}</h1>
          <div className="sub2">{t('fa.report.subtitle')}</div>
        </div>
        <div className="actions">
          <ExportButtons busy={busy} onExport={(format) => void onExport(format)} />
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="tabs report-sections" role="tablist" aria-label={t('menu.faReports')}>
        {reportSections(reports).map((section) => (
          <div key={section.code} className="tab-section" role="presentation">
            <span className="tab-section-label" aria-hidden="true">
              {t(section.label)}
            </span>
            {section.reports.map((r) => {
              const index = reports.indexOf(r);
              return (
                <button
                  key={r.code}
                  ref={(b) => {
                    if (b === null) {
                      buttons.current.delete(r.code);
                    } else {
                      buttons.current.set(r.code, b);
                    }
                  }}
                  type="button"
                  role="tab"
                  id={`fa-report-${r.code}`}
                  aria-selected={report === r.code}
                  aria-controls="fa-report-panel"
                  tabIndex={report === r.code ? 0 : -1}
                  className={report === r.code ? 'tab on' : 'tab'}
                  onClick={() => open(r.code)}
                  onKeyDown={(event) => {
                    const target = tabKeyTarget(index, event.key, reports.length);
                    const next = target === undefined ? undefined : reports[target]?.code;
                    if (next !== undefined) {
                      event.preventDefault();
                      open(next, true);
                    }
                  }}
                >
                  {t(r.label)}
                </button>
              );
            })}
          </div>
        ))}
      </div>
      <section className="card" role="tabpanel" id="fa-report-panel" aria-labelledby={`fa-report-${report}`}>
        {report === 'without-commissioning' && <WithoutCommissioning minAgeDays={minAgeDays} onMinAgeDays={setMinAgeDays} />}
        {report === 'warranty-expiring' && <Warranties days={days} onDays={setDays} />}
        {report === 'intakes' && <Intakes from={from} to={to} onFrom={setFrom} onTo={setTo} />}
        {report === 'depreciation-month' && <DepreciationMonth month={month} onMonth={setMonth} />}
        {report === 'fully-depreciated' && <FullyDepreciated />}
        {report === 'by-responsible' && <ByResponsibleReport employeeId={employeeId} atDate={atDate} onEmployee={setEmployeeId} onDate={setAtDate} />}
        {report === 'movements' && <MovementsReport from={from} to={to} onFrom={setFrom} onTo={setTo} />}
        {report === 'value-changes' && <ValueChangesReport year={year} groupId={assetGroupId} onYear={setYear} onGroup={setAssetGroupId} />}
        {report === 'impairments' && <ImpairmentsReport />}
        {report === 'conservations' && <ConservationsReport />}
        {report === 'disposals' && (
          <DisposalRegisterReport
            from={from}
            to={to}
            groupId={assetGroupId}
            transactionTypeId={transactionTypeId}
            onFrom={setFrom}
            onTo={setTo}
            onGroup={setAssetGroupId}
            onTransaction={setTransactionTypeId}
          />
        )}
        {report === 'disposal-results' && <DisposalResultsReport year={year} onYear={setYear} />}
        {report === 'charges' && <DisposalChargesReport from={from} to={to} employeeId={employeeId} onFrom={setFrom} onTo={setTo} onEmployee={setEmployeeId} />}
        {report === 'recovered-materials' && <RecoveredMaterialsReport from={from} to={to} onFrom={setFrom} onTo={setTo} />}
        {report === 'number-register' && <NumberRegisterReport />}
        {report === 'group-balance' && <GroupBalanceReport year={year} month={month} onYear={setYear} onMonth={setMonth} />}
        {report === 'depreciation-statement' && (
          <DepreciationStatementReport
            month={month}
            groupId={assetGroupId}
            bookCode={bookCode}
            onMonth={setMonth}
            onGroup={setAssetGroupId}
            onBook={setBookCode}
          />
        )}
        {report === 'in-use-grouped' && <InUseGroupedReport atDate={atDate} groupBy={groupBy} onDate={setAtDate} onGroupBy={setGroupBy} />}
      </section>
    </div>
  );
}

function WithoutCommissioning({ minAgeDays, onMinAgeDays }: { readonly minAgeDays: number; readonly onMinAgeDays: (value: number) => void }) {
  const rows = useAssetsWithoutCommissioning(minAgeDays, true);
  const values = (rows.data ?? []).some((r) => r.bookGross != null);
  return (
    <>
      <div className="toolbar">
        <label className="check">
          <input type="checkbox" checked={minAgeDays === STALE_DAYS} onChange={(e) => onMinAgeDays(e.target.checked ? STALE_DAYS : 0)} />
          {t('fa.report.staleOnly', { days: STALE_DAYS })}
        </label>
      </div>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th>{t('fa.report.intakeDate')}</th>
            <th className="num">{t('fa.report.age')}</th>
            <th>{t('fa.report.intake')}</th>
            <th>{t('fa.report.location')}</th>
            <th>{t('fa.report.responsible')}</th>
            {values && <th className="num">{t('fa.report.bookValue')}</th>}
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={r.id}>
              <td>{assetLink(r.id, r.inventoryNumber, r.name)}</td>
              <td className="mono">{r.assetGroupCode}</td>
              <td>{dateText(r.intakeDate)}</td>
              <td className="num">{r.ageDays > STALE_DAYS ? <span className="pill warn">{r.ageDays}</span> : r.ageDays}</td>
              <td>
                {r.intakeId == null ? (
                  '—'
                ) : (
                  <Link to={`/mijloace-fixe/intrari?id=${r.intakeId}`}>{[r.transactionCode, r.intakeNumber].filter(Boolean).join(' ')}</Link>
                )}
              </td>
              <td>{r.locationName ?? '—'}</td>
              <td>{r.responsibleName ?? '—'}</td>
              {values && <td className="num">{money(r.bookGross)}</td>}
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={values ? 8 : 7} className="muted">
                {t('fa.report.emptyWithoutCommissioning')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

function Warranties({ days, onDays }: { readonly days: number; readonly onDays: (value: number) => void }) {
  const rows = useExpiringWarranties(days, true);
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.window')}{' '}
          <select value={days} onChange={(e) => onDays(Number(e.target.value))}>
            {[30, 60, 90, 180].map((d) => (
              <option key={d} value={d}>
                {t('fa.report.days', { days: d })}
              </option>
            ))}
          </select>
        </label>
      </div>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th>{t('fa.report.serial')}</th>
            <th>{t('fa.report.warrantyUntil')}</th>
            <th className="num">{t('fa.report.daysLeft')}</th>
            <th>{t('fa.report.supplier')}</th>
            <th>{t('fa.report.location')}</th>
            <th>{t('fa.report.responsible')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={r.id}>
              <td>{assetLink(r.id, r.inventoryNumber, r.name)}</td>
              <td className="mono">{r.assetGroupCode}</td>
              <td>{r.serialNumber ?? '—'}</td>
              <td>{dateText(r.warrantyUntil)}</td>
              <td className="num">{r.daysLeft <= 15 ? <span className="pill warn">{r.daysLeft}</span> : r.daysLeft}</td>
              <td>{r.supplierName ?? '—'}</td>
              <td>{r.locationName ?? '—'}</td>
              <td>{r.responsibleName ?? '—'}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={8} className="muted">
                {t('fa.report.emptyWarranties')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

function Intakes({
  from,
  to,
  onFrom,
  onTo,
}: {
  readonly from: string;
  readonly to: string;
  readonly onFrom: (v: string) => void;
  readonly onTo: (v: string) => void;
}) {
  const summary = useAssetIntakeSummary(from, to, true);
  const data = summary.data;
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.from')} <DateInput value={from} onChange={onFrom} aria-label={t('fa.report.from')} />
        </label>
        <label>
          {t('fa.report.to')} <DateInput value={to} onChange={onTo} aria-label={t('fa.report.to')} />
        </label>
        <span className="muted small">{t('fa.report.intakesNote')}</span>
      </div>
      {summary.isError && <LoadError message={problemMessage(summary.error)} onRetry={() => void summary.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.mode')}</th>
            <th>{t('fa.report.group')}</th>
            <th className="num">{t('fa.report.assets')}</th>
            <th className="num">{t('fa.report.intakeValue')}</th>
          </tr>
        </thead>
        <tbody>
          {(data?.rows ?? []).map((r) => (
            <tr key={`${r.acquisitionModeCode}-${r.assetGroupCode}`}>
              <td>{r.acquisitionModeName}</td>
              <td>
                <span className="mono">{r.assetGroupCode}</span> {r.assetGroupName}
              </td>
              <td className="num">{r.assets}</td>
              <td className="num">{money(r.value)}</td>
            </tr>
          ))}
          {data?.rows.length === 0 && (
            <tr>
              <td colSpan={4} className="muted">
                {t('fa.report.emptyIntakes')}
              </td>
            </tr>
          )}
        </tbody>
        {data !== undefined && data.rows.length > 0 && (
          <tfoot>
            <tr>
              <th colSpan={2}>{t('fa.report.total')}</th>
              <th className="num">{data.assets}</th>
              <th className="num">{money(data.value)}</th>
            </tr>
          </tfoot>
        )}
      </table>
    </>
  );
}

function DepreciationMonth({ month, onMonth }: { readonly month: string; readonly onMonth: (v: string) => void }) {
  const report = useDepreciationMonthReport(month, true);
  const data = report.data;
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.month')}{' '}
          <input
            type="month"
            value={month.slice(0, 7)}
            onChange={(e) => {
              if (e.target.value !== '') {
                onMonth(`${e.target.value}-01`);
              }
            }}
          />
        </label>
        <span className="muted small">{t('fa.report.depreciationMonthNote')}</span>
      </div>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.group')}</th>
            <th className="num">{data === undefined ? '' : monthLabel(data.previousMonth)}</th>
            <th className="num">{t('fa.report.assets')}</th>
            <th className="num">{data === undefined ? '' : monthLabel(data.periodMonth)}</th>
            <th className="num">{t('fa.report.assets')}</th>
            <th className="num">{t('fa.report.difference')}</th>
          </tr>
        </thead>
        <tbody>
          {(data?.groups ?? []).map((g) => (
            <tr key={g.assetGroupId}>
              <td>
                <span className="mono">{g.code}</span> {g.name}
              </td>
              <td className="num">{money(g.previous)}</td>
              <td className="num">{g.previousAssets}</td>
              <td className="num">{money(g.current)}</td>
              <td className="num">{g.currentAssets}</td>
              <td className="num">{money(g.difference)}</td>
            </tr>
          ))}
          {data?.groups.length === 0 && (
            <tr>
              <td colSpan={6} className="muted">
                {t('fa.report.emptyDepreciation')}
              </td>
            </tr>
          )}
        </tbody>
        {data !== undefined && data.groups.length > 0 && (
          <tfoot>
            <tr>
              <th>{t('fa.report.total')}</th>
              <th className="num">{money(data.previous)}</th>
              <th className="num">{data.previousAssets}</th>
              <th className="num">{money(data.current)}</th>
              <th className="num">{data.currentAssets}</th>
              <th className="num">{money(data.difference)}</th>
            </tr>
          </tfoot>
        )}
      </table>
    </>
  );
}

function FullyDepreciated() {
  const rows = useFullyDepreciatedAssets(true);
  const values = (rows.data ?? []).some((r) => r.gross != null);
  return (
    <>
      <p className="muted small">{t('fa.report.fullyDepreciatedNote')}</p>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th>{t('fa.report.commissioning')}</th>
            <th>{t('fa.report.lastMonth')}</th>
            <th>{t('fa.report.location')}</th>
            <th>{t('fa.report.responsible')}</th>
            {values && (
              <>
                <th className="num">{t('fa.report.intakeValue')}</th>
                <th className="num">{t('fa.report.accumulated')}</th>
              </>
            )}
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={r.id}>
              <td>{assetLink(r.id, r.inventoryNumber, r.name)}</td>
              <td className="mono">{r.assetGroupCode}</td>
              <td>{dateText(r.commissioningDate)}</td>
              <td>{r.lastDepreciatedMonth == null ? '—' : monthLabel(r.lastDepreciatedMonth)}</td>
              <td>{r.locationName ?? '—'}</td>
              <td>{r.responsibleName ?? '—'}</td>
              {values && (
                <>
                  <td className="num">{money(r.gross)}</td>
                  <td className="num">{money(r.depreciation)}</td>
                </>
              )}
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={values ? 8 : 6} className="muted">
                {t('fa.report.emptyFullyDepreciated')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
