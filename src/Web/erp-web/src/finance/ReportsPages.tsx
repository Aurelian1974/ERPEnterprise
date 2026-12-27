import { useState } from 'react';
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
import { downloadFile } from './paymentOrderApi';
import { monthRange, previousMonth } from './taxModel';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { ReportExport } from './reportExport';
import { isoToRo } from '../partners/partnerModel';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { decimalForApi } from '../format/typedNumber';

type ReportRow = components['schemas']['ReportRowDto'];
type ReportColumnDef = components['schemas']['ReportColumnDto'];

const thisYear = () => new Date().getFullYear();
const today = () => todayIso();

function useCan() {
  const user = useOutletContext<CurrentUser>();
  return (permission: string) => user.permissions.includes(permission);
}

function useAct() {
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const perform = async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const act = exclusive(perform);
  const read = reading(perform);
  return { act, read, error };
}

const amount = (v: string | null | undefined) => (v == null ? '—' : formatAmount(v));

/**
 * Rapoarte › Situatii financiare (02.02, C5 3.6, 4.2; macheta c5-03): anul si tipul, formularele F10 si F20 cu anul curent si precedent,
 * verificarile (bilant echilibrat), generarea fisierului (doar pe anul inchis), depunerea; registrul inventar al anului.
 */
export function FinancialStatementsPage() {
  const can = useCan();
  const { act, read, error } = useAct();
  const [year, setYear] = useState(thisYear() - 1);
  const [kind, setKind] = useState(1);
  const [form, setForm] = useState('F10');
  const [registration, setRegistration] = useState('');
  const data = useQuery({
    queryKey: ['finance', 'statements', year, kind],
    queryFn: async () => unwrap(await api.GET('/api/finance/financial-statements/{year}', { params: { path: { year }, query: { kind } } })),
  });
  const s = data.data ?? null;
  const lines = (s?.lines ?? []).filter((l) => l.formCode === form && !/\.(90|91|C1|C2)$/.test(l.rowCode));
  const forms = [...new Set((s?.lines ?? []).map((l) => l.formCode)), ...(s?.variant != null ? ['F30'] : [])];
  const path = { params: { path: { year }, query: { kind } } };
  const canSubmit = s?.status === 3 && can('Fin.Report.StatementsSubmit');
  // Raza `page`: depunerea intreaba numai de categoria si datele F30 nesalvate, nu de propriul numar.
  const guard = useUnsavedChanges(canSubmit && registration.trim() !== '', 'page');
  // Creste cand utilizatorul renunta la categoria si la datele F30 scrise: formularele lor se refac curate.
  const [round, setRound] = useState(0);
  const show = (nextYear: number, nextKind: number) => {
    if (nextYear === year && nextKind === kind) return;
    unsavedChanges.whenDiscarded(() => {
      setYear(nextYear);
      setKind(nextKind);
      setRegistration('');
    });
  };
  /** Calculul, generarea si depunerea pornesc de la datele salvate: ce e nesalvat se pierde numai cu acord (UI-18). */
  const actOnSaved: Act = async (action, message) => {
    const hadChanges = unsavedChanges.anyInForm();
    if (!(await unsavedChanges.confirmDiscard('form'))) return;
    if (hadChanges) setRound((r) => r + 1);
    await act(action, message);
  };
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.reports')} › {t('menu.statements')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.statements')}</h1>
          <div className="sub2">{t('stmt.subtitle')}</div>
        </div>
        {can('Fin.Report.Statements') && s?.status !== 4 && (
          <button
            type="button"
            className="btn"
            onClick={() => void actOnSaved(async () => unwrap(await api.POST('/api/finance/financial-statements/{year}/calculate', path)), 'stmt.calculated')}
          >
            {s === null ? t('stmt.calculate') : t('stmt.recalculate')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {data.isError && <LoadError message={data.error.message} onRetry={() => void data.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('menu.statements')}>
          <div className="chips-row">
            <input type="number" className="cell-input num" aria-label={t('stmt.year')} value={year} onChange={(e) => show(Number(e.target.value), kind)} />
            {[1, 2].map((k) => (
              <button key={k} type="button" className={kind === k ? 'chip on' : 'chip'} aria-pressed={kind === k} onClick={() => show(year, k)}>
                {t(k === 1 ? 'stmt.annual' : 'stmt.semiannual')}
              </button>
            ))}
          </div>
          <div className="chips-row">
            {(forms.length === 0 ? ['F10', 'F20'] : forms).map((f) => (
              <button key={f} type="button" className={form === f ? 'chip on' : 'chip'} aria-pressed={form === f} onClick={() => setForm(f)}>
                {t(`stmt.form.${f}` as TextKey)}
              </button>
            ))}
          </div>
          {s === null ? (
            <p className="muted">{t('stmt.notCalculated')}</p>
          ) : form === 'F40' ? (
            <FixedAssetsForm lines={lines} />
          ) : form === 'F30' ? null : (
            <table className="partner-list cash-list">
              <thead>
                <tr>
                  <th>{t('stmt.row')}</th>
                  <th className="num">{year - 1}</th>
                  <th className="num">{year}</th>
                </tr>
              </thead>
              <tbody>
                {lines.map((l) => (
                  <tr key={l.rowCode} className={l.isTotal ? 'strong' : undefined}>
                    <td>
                      {l.label}
                      <div className="muted small">{l.rowCode}</div>
                    </td>
                    <td className="num">{amount(l.priorYear)}</td>
                    <td className="num">{amount(l.currentYear)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {/* Formular al aceleiasi situatii: ramane montat si cand se priveste alt formular (UI-18). */}
          {s !== null && (
            <div hidden={form !== 'F30'}>
              <ManualValues
                key={`${String(year)}-${String(kind)}-${String(round)}`}
                year={year}
                kind={kind}
                values={s.manualValues}
                readOnly={s.status === 4 || !can('Fin.Report.Statements')}
              />
            </div>
          )}
        </section>
        <div>
          {s !== null && (
            <section className="card" aria-label={t('stmt.state')}>
              <h2>
                {t('stmt.title', { year })} <span className={s.status === 4 ? 'pill ok' : 'pill info'}>{t(`stmt.status.${String(s.status)}` as TextKey)}</span>
              </h2>
              <p className="muted small">
                {t(`stmt.category.${String(s.entityCategory)}` as TextKey)} · {t(s.categoryConfirmed ? 'stmt.categoryConfirmed' : 'stmt.categoryProposed')}
                {s.variant != null ? ` · ${t(`stmt.variant.${s.variant}` as TextKey)}` : ''}
                {s.registrationNumber != null ? ` · ${t('stmt.registration', { number: s.registrationNumber })}` : ''}
              </p>
              {s.status < 4 && can('Fin.Report.Statements') && (
                <ConfirmCategory key={`${String(s.id)}-${String(s.entityCategory)}-${String(round)}`} year={year} kind={kind} statement={s} />
              )}
              <p className={s.isBalanced ? 'check-ok' : 'check-bad'}>{s.isBalanced ? t('stmt.balanced') : t('stmt.unbalanced')}</p>
              {s.checks.length > 0 && (
                <details open={s.failedChecks > 0}>
                  <summary className={s.failedChecks > 0 ? 'check-bad' : 'check-ok'}>
                    {s.failedChecks > 0 ? t('stmt.checksFailed', { count: s.failedChecks }) : t('stmt.checksOk')}
                  </summary>
                  <ul className="small">
                    {s.checks.map((c) => (
                      <li key={c.code} className={c.passed ? undefined : 'check-bad'}>
                        {c.description}: {amount(c.leftValue)} / {amount(c.rightValue)}
                      </li>
                    ))}
                  </ul>
                </details>
              )}
              <div className="row-between">
                {s.status < 3 && can('Fin.Report.Statements') && (
                  <button
                    type="button"
                    className="btn primary"
                    onClick={() =>
                      void actOnSaved(
                        async () =>
                          unwrap(
                            await api.POST('/api/finance/financial-statements/{year}/generate', {
                              params: { path: { year } },
                              body: { year, kind, rowVersion: s.rowVersion },
                            }),
                          ),
                        'stmt.generated',
                      )
                    }
                  >
                    {t('stmt.generate')}
                  </button>
                )}
                {s.fileName != null && (
                  <button
                    type="button"
                    className="btn"
                    onClick={() =>
                      void read(async () => {
                        const f = unwrap(await api.GET('/api/finance/financial-statements/{year}/file', path));
                        downloadFile({ fileName: f.fileName, contentType: f.contentType, contentBase64: f.content });
                      }, 'stmt.downloaded')
                    }
                  >
                    {s.fileName}
                  </button>
                )}
              </div>
              {canSubmit && (
                <div className="row-between">
                  <label>
                    {t('stmt.registrationNumber')}
                    <input className="cell-input" maxLength={50} value={registration} onChange={(e) => setRegistration(e.target.value)} />
                  </label>
                  <button
                    type="button"
                    className="btn primary"
                    disabled={registration.trim() === ''}
                    onClick={() =>
                      void actOnSaved(async () => {
                        unwrap(
                          await api.POST('/api/finance/financial-statements/{year}/submit', {
                            params: { path: { year } },
                            body: { year, kind, rowVersion: s.rowVersion, registrationNumber: registration.trim() },
                          }),
                        );
                        guard.markClean();
                        setRegistration('');
                      }, 'stmt.submitted')
                    }
                  >
                    {t('stmt.submit')}
                  </button>
                </div>
              )}
            </section>
          )}
          {can('Fin.Report.InventoryRegister') && <InventoryRegisterCard year={year} />}
        </div>
      </div>
    </div>
  );
}

function InventoryRegisterCard({ year }: { readonly year: number }) {
  const { act, read, error } = useAct();
  const data = useQuery({
    queryKey: ['finance', 'inventory-register', year],
    queryFn: async () => unwrap(await api.GET('/api/finance/inventory-register/{year}', { params: { path: { year } } })),
  });
  const r = data.data ?? null;
  const path = { params: { path: { year } } };
  return (
    <section className="card" aria-label={t('stmt.inventory')}>
      <h2>{t('stmt.inventory')}</h2>
      <p className="muted small">
        {r === null ? t('stmt.inventoryMissing') : t(r.isFinal ? 'stmt.inventoryFinal' : 'stmt.inventoryDraft', { lines: r.lines.length })}
      </p>
      <div className="row-between">
        <button
          type="button"
          className="btn"
          onClick={() => void act(async () => unwrap(await api.POST('/api/finance/inventory-register/{year}', path)), 'stmt.inventoryGenerated')}
        >
          {t('stmt.inventoryGenerate')}
        </button>
        {r !== null && (
          <button
            type="button"
            className="btn"
            onClick={() =>
              void read(async () => {
                const f = unwrap(await api.GET('/api/finance/inventory-register/{year}/pdf', path));
                downloadFile({ fileName: f.fileName, contentType: f.contentType, contentBase64: f.content });
              }, 'stmt.downloaded')
            }
          >
            {t('stmt.inventoryPdf')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
    </section>
  );
}

/** Rapoarte › Balanta de grup (02.02, C5 3.7, 4.3; macheta c5-04): planul alternativ si luna, coloanele pe firme, eliminarile, consolidatul si diferentele. */
type IntercompanyDifference = components['schemas']['IntercompanyDifferenceDto'];

/** Documentele care explica o diferenta intra-grup (C5.4b): cele fara pereche pe cealalta parte intai. */
function DifferenceDocuments({
  chartId,
  year,
  month,
  difference,
}: {
  readonly chartId: number;
  readonly year: number;
  readonly month: number;
  readonly difference: IntercompanyDifference;
}) {
  const documents = useQuery({
    queryKey: ['finance', 'intercompany-documents', chartId, year, month, difference.pairId, difference.firstCompanyId, difference.secondCompanyId],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/intercompany-differences/documents', {
          params: {
            query: { chartId, year, month, pairId: difference.pairId, firstCompanyId: difference.firstCompanyId, secondCompanyId: difference.secondCompanyId },
          },
        }),
      ),
  });
  if (documents.isError) return <LoadError message={documents.error.message} onRetry={() => void documents.refetch()} />;
  const rows = documents.data ?? [];
  return (
    <div aria-label={t('group.documents')}>
      <h3>
        {t('group.documentsOf')} {difference.pairName} · {difference.firstCompanyCode} → {difference.secondCompanyCode}
      </h3>
      {documents.data !== undefined && rows.length === 0 && <p className="muted">{t('group.noDocuments')}</p>}
      {rows.length > 0 && (
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th>{t('group.companies')}</th>
              <th>{t('group.document')}</th>
              <th>{t('group.date')}</th>
              <th>{t('group.description')}</th>
              <th className="num">{t('group.amount')}</th>
              <th>{t('group.matched')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((d) => (
              <tr key={`${String(d.side)}|${String(d.entryId)}`}>
                <td>{d.companyCode}</td>
                <td>
                  {d.sourceDocumentNumber ?? '—'}
                  {d.number === null || d.number === undefined ? '' : ` (${t('group.entry')} ${String(d.number)})`}
                </td>
                <td>{isoToRo(d.accountingDate)}</td>
                <td>{d.description ?? ''}</td>
                <td className="num">{amount(d.amount)}</td>
                <td className={d.matched ? '' : 'check-bad'}>{t(d.matched ? 'group.isMatched' : 'group.notMatched')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

export function GroupBalancePage() {
  const { act, error } = useAct();
  const charts = useQuery({ queryKey: ['finance', 'charts'], queryFn: async () => unwrap(await api.GET('/api/finance/charts')) });
  const alternative = (charts.data ?? []).filter((c) => c.kind === 2);
  const [chartId, setChartId] = useState<number | undefined>();
  const chart = chartId ?? alternative[0]?.id;
  const [month, setMonth] = useState(previousMonth(today()));
  const [runId, setRunId] = useState<number | undefined>();
  const year = Number(month.slice(0, 4));
  const m = Number(month.slice(5, 7));
  const run = useQuery({
    queryKey: ['finance', 'group-balance', runId ?? 0],
    enabled: runId !== undefined,
    queryFn: async () => unwrap(await api.GET('/api/finance/group-balance/{runId}', { params: { path: { runId: runId ?? 0 } } })),
  });
  const differences = useQuery({
    queryKey: ['finance', 'intercompany', chart ?? 0, month],
    enabled: chart !== undefined && runId !== undefined,
    queryFn: async () => unwrap(await api.GET('/api/finance/intercompany-differences', { params: { query: { chartId: chart ?? 0, year, month: m } } })),
  });
  const start = (final: boolean) =>
    void act(async () => {
      setRunId(unwrap(await api.POST('/api/finance/group-balance', { body: { chartId: chart ?? 0, year, month: m, final } })));
      setSelected(undefined);
    }, 'group.ran');
  const [selected, setSelected] = useState<IntercompanyDifference | undefined>();
  const r = run.data;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.reports')} › {t('menu.groupBalance')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.groupBalance')}</h1>
          <div className="sub2">{t('group.subtitle')}</div>
        </div>
      </div>
      <ErrorBanner message={error} />
      <section className="card" aria-label={t('menu.groupBalance')}>
        <div className="chips-row">
          <select className="cell-input" aria-label={t('group.chart')} value={chart ?? ''} onChange={(e) => setChartId(Number(e.target.value))}>
            {alternative.map((c) => (
              <option key={c.id} value={c.id}>
                {c.code} · {c.name}
              </option>
            ))}
          </select>
          <input
            type="month"
            className="cell-input"
            aria-label={t('tax.month')}
            value={month}
            onChange={(e) => {
              if (e.target.value !== '') setMonth(e.target.value);
            }}
          />
          <button type="button" className="btn" disabled={chart === undefined} onClick={() => start(false)}>
            {t('group.preview')}
          </button>
          <button type="button" className="btn primary" disabled={chart === undefined} onClick={() => start(true)}>
            {t('group.final')}
          </button>
          {r !== undefined && (
            <ReportExport path={`/api/finance/group-balance/${String(r.runId)}/export`} query={{}} fileName={`Balanta_grup_${r.chartCode}_${month}`} />
          )}
        </div>
        {charts.isError && <LoadError message={charts.error.message} onRetry={() => void charts.refetch()} />}
        {charts.data !== undefined && alternative.length === 0 && <p className="muted">{t('group.noCharts')}</p>}
        {run.isError && <LoadError message={run.error.message} onRetry={() => void run.refetch()} />}
        {differences.isError && <LoadError message={differences.error.message} onRetry={() => void differences.refetch()} />}
        {r !== undefined && (
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th>{t('group.account')}</th>
                {r.companies.map((c) => (
                  <th key={c.id} className="num">
                    {c.code}
                  </th>
                ))}
                <th className="num">{t('group.eliminations')}</th>
                <th className="num">{t('group.consolidated')}</th>
              </tr>
            </thead>
            <tbody>
              {r.rows.map((row) => (
                <tr key={row.accountCode}>
                  <td>
                    <span className="strong">{row.accountCode}</span> {row.accountName}
                  </td>
                  {r.companies.map((c) => (
                    <td key={c.id} className="num">
                      {amount(row.byCompany[String(c.id)])}
                    </td>
                  ))}
                  <td className="num">{amount(row.eliminations)}</td>
                  <td className="num strong">{amount(row.consolidated)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {r !== undefined && <p className="muted small">{t(r.isFinal ? 'group.isFinal' : 'group.isPreview')}</p>}
      </section>
      {(differences.data ?? []).length > 0 && (
        <section className="card" aria-label={t('group.differences')}>
          <h2>{t('group.differences')}</h2>
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th>{t('group.pair')}</th>
                <th>{t('group.companies')}</th>
                <th className="num">{t('group.first')}</th>
                <th className="num">{t('group.second')}</th>
                <th className="num">{t('tax.difference')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {(differences.data ?? []).map((d) => (
                <tr key={`${String(d.pairId)}|${String(d.firstCompanyId)}|${String(d.secondCompanyId)}`}>
                  <td>{d.pairName}</td>
                  <td>
                    {d.firstCompanyCode} → {d.secondCompanyCode}
                  </td>
                  <td className="num">{amount(d.firstAmount)}</td>
                  <td className="num">{amount(d.secondAmount)}</td>
                  <td className={d.difference === '0.00' ? 'num' : 'num check-bad'}>{amount(d.difference)}</td>
                  <td>
                    <button type="button" className="btn small" onClick={() => setSelected(d)}>
                      {t('group.documents')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {selected !== undefined && chart !== undefined && <DifferenceDocuments chartId={chart} year={year} month={m} difference={selected} />}
        </section>
      )}
    </div>
  );
}

const emptyRow = (n: number): ReportRow => ({ rowCode: String(n), label: '', formula: '', isTotal: false, indent: 0 });

/** Rapoarte › Rapoarte definite (02.02, C5 3.5, decizia 4; macheta c5-05): cele livrate si ale firmei, randurile cu formule si previzualizarea pe luna. */
export function DefinedReportsPage() {
  const can = useCan();
  const { act, error } = useAct();
  const list = useQuery({ queryKey: ['finance', 'report-definitions'], queryFn: async () => unwrap(await api.GET('/api/finance/report-definitions')) });
  const items = list.data ?? [];
  const selection = useGuardedSelection(
    items.map((i) => i.id),
    NEW_MODE,
  );
  const current = selection.current;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.reports')} › {t('menu.definedReports')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.definedReports')}</h1>
          <div className="sub2">{t('rep.subtitle')}</div>
        </div>
        {can('Fin.Report.Define') && (
          <button type="button" className="btn primary" onClick={() => void selection.select('new')}>
            {t('rep.new')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('menu.definedReports')}>
          {[1, 2].map((kind) => (
            <div key={kind}>
              <h3>{t(kind === 1 ? 'rep.delivered' : 'rep.own')}</h3>
              <table className="partner-list cash-list">
                <tbody>
                  {items
                    .filter((i) => i.kind === kind)
                    .map((i) => (
                      <tr key={i.id} className={i.id === current ? 'picked' : undefined} onClick={() => void selection.select(i.id)}>
                        <td>
                          <span className="strong">{i.name}</span>
                          <div className="muted small">
                            {i.code} · {t('rep.rows', { count: i.rows })}
                          </div>
                        </td>
                      </tr>
                    ))}
                </tbody>
              </table>
            </div>
          ))}
        </section>
        {selection.selected === 'new' ? (
          <ReportEditor key="new" act={act} onSaved={selection.set} />
        ) : (
          current !== undefined && <ReportDetail key={current} id={current} act={act} canDefine={can('Fin.Report.Define')} />
        )}
      </div>
    </div>
  );
}

type Act = (action: () => Promise<unknown>, message: TextKey) => Promise<void>;

function ReportDetail({ id, act, canDefine }: { readonly id: number; readonly act: Act; readonly canDefine: boolean }) {
  const def = useQuery({
    queryKey: ['finance', 'report-definition', id],
    queryFn: async () => unwrap(await api.GET('/api/finance/report-definitions/{id}', { params: { path: { id } } })),
  });
  const [month, setMonth] = useState(previousMonth(today()));
  const [edit, setEdit] = useState(false);
  const [cell, setCell] = useState<{ row: string; column: string | null } | undefined>();
  const { from, to } = monthRange(month);
  const result = useQuery({
    queryKey: ['finance', 'report-run', id, month],
    queryFn: async () => unwrap(await api.GET('/api/finance/report-definitions/{id}/run', { params: { path: { id }, query: { from, to } } })),
  });
  const d = def.data;
  const loadError = def.isError && <LoadError message={def.error.message} onRetry={() => void def.refetch()} />;
  if (d === undefined) {
    return <section className="card">{loadError}</section>;
  }
  if (edit) {
    return (
      <div>
        {loadError}
        <ReportEditor initial={d} act={act} onSaved={() => setEdit(false)} />
      </div>
    );
  }
  const columns = result.data?.columns ?? [];
  const values = new Map((result.data?.rows ?? []).map((r) => [r.rowCode, r.values ?? [r.current]]));
  return (
    <section className="card" aria-label={d.name}>
      {loadError}
      <h2>
        {d.name} <span className="pill">{t(d.kind === 1 ? 'rep.readOnly' : 'rep.ownShort')}</span>
      </h2>
      <div className="chips-row">
        <input
          type="month"
          className="cell-input"
          aria-label={t('tax.month')}
          value={month}
          onChange={(e) => {
            if (e.target.value !== '') setMonth(e.target.value);
          }}
        />
        {d.kind === 2 && canDefine && (
          <button type="button" className="btn" onClick={() => setEdit(true)}>
            {t('rep.edit')}
          </button>
        )}
        <ReportExport path={`/api/finance/report-definitions/${String(id)}/export`} query={{ from, to }} fileName={`${d.code}_${month}`} />
      </div>
      {result.isError && <LoadError message={result.error.message} onRetry={() => void result.refetch()} />}
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th>{t('rep.row')}</th>
            <th>{t('rep.formula')}</th>
            {columns.length === 0 ? (
              <th className="num">{t('rep.value')}</th>
            ) : (
              columns.map((c) => (
                <th key={c.columnCode} className="num">
                  {c.label}
                </th>
              ))
            )}
          </tr>
        </thead>
        <tbody>
          {d.rows.map((r) => (
            <tr key={r.rowCode} className={r.isTotal ? 'strong' : undefined}>
              <td>
                {r.label}
                <div className="muted small">{r.rowCode}</div>
              </td>
              <td className="mono small">{r.formula ?? ''}</td>
              {(values.get(r.rowCode) ?? [undefined]).map((v, i) => (
                <td key={columns[i]?.columnCode ?? i} className="num">
                  {r.formula != null && v != null ? (
                    <button
                      type="button"
                      className="link"
                      aria-label={t('rep.cellDetail', { row: r.rowCode, column: columns[i]?.label ?? '' })}
                      onClick={() => setCell({ row: r.rowCode, column: columns[i]?.columnCode ?? null })}
                    >
                      {amount(v)}
                    </button>
                  ) : (
                    amount(v)
                  )}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      {cell !== undefined && <CellAccounts id={id} from={from} to={to} rowCode={cell.row} columnCode={cell.column} onClose={() => setCell(undefined)} />}
    </section>
  );
}

function ReportEditor({
  initial,
  act,
  onSaved,
}: {
  readonly initial?: components['schemas']['ReportDefinitionDto'];
  readonly act: Act;
  readonly onSaved: (id: number) => void;
}) {
  const [code, setCode] = useState(initial?.code ?? '');
  const [name, setName] = useState(initial?.name ?? '');
  const [rows, setRows] = useState<ReportRow[]>(initial?.rows.map((r) => ({ ...r })) ?? [emptyRow(1)]);
  const [columns, setColumns] = useState<ReportColumnDef[]>(initial?.columns?.map((c) => ({ ...c })) ?? []);
  const guard = useDraftGuard([code, name, rows, columns]);
  const companies = useOutletContext<CurrentUser>().companies;
  const update = (i: number, patch: Partial<ReportRow>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...patch } : r)));
  const updateColumn = (i: number, patch: Partial<ReportColumnDef>) => setColumns(columns.map((c, j) => (j === i ? { ...c, ...patch } : c)));
  const setKind = (i: number, kind: number) =>
    updateColumn(i, {
      kind,
      monthNumber: kind === 3 ? 1 : null,
      dimensionKind: kind === 4 ? 'CC' : null,
      dimensionCode: kind === 4 ? '' : null,
      companyId: kind === 5 ? (companies[0]?.id ?? null) : null,
    });
  const save = () =>
    void act(async () => {
      const body = {
        id: initial?.id ?? null,
        rowVersion: initial?.rowVersion ?? null,
        code: code.trim(),
        name: name.trim(),
        chartId: initial?.chartId ?? null,
        rows: rows.map((r) => ({ ...r, formula: r.formula?.trim() === '' ? null : r.formula })),
        columns: columns.map((c) => ({ ...c, dimensionCode: c.dimensionCode?.trim() ?? null })),
      };
      const id =
        initial === undefined
          ? unwrap(await api.POST('/api/finance/report-definitions', { body }))
          : unwrap(await api.PUT('/api/finance/report-definitions/{id}', { params: { path: { id: initial.id } }, body }));
      guard.markClean();
      onSaved(id);
    }, 'rep.saved');
  return (
    <section className="card" aria-label={t('rep.editor')}>
      <div className="row-between">
        <label>
          {t('rep.code')}
          <input className="cell-input" maxLength={30} value={code} onChange={(e) => setCode(e.target.value)} />
        </label>
        <label>
          {t('rep.name')}
          <input className="cell-input wide-input" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        </label>
      </div>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th>{t('rep.row')}</th>
            <th>{t('rep.label')}</th>
            <th>{t('rep.formula')}</th>
            <th>{t('rep.total')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={i}>
              <td>
                <input
                  className="cell-input"
                  aria-label={t('rep.row')}
                  maxLength={30}
                  value={r.rowCode}
                  onChange={(e) => update(i, { rowCode: e.target.value })}
                />
              </td>
              <td>
                <input
                  className="cell-input"
                  aria-label={t('rep.label')}
                  maxLength={300}
                  value={r.label}
                  onChange={(e) => update(i, { label: e.target.value })}
                />
              </td>
              <td>
                <input
                  className="cell-input wide-input mono"
                  aria-label={t('rep.formula')}
                  maxLength={1000}
                  value={r.formula ?? ''}
                  onChange={(e) => update(i, { formula: e.target.value })}
                />
              </td>
              <td>
                <input type="checkbox" aria-label={t('rep.total')} checked={r.isTotal} onChange={(e) => update(i, { isTotal: e.target.checked })} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small">{t('rep.grammar')}</p>
      <h3>{t('rep.columns')}</h3>
      {columns.length === 0 && <p className="muted small">{t('rep.columnsDefault')}</p>}
      <table className="partner-list cash-list">
        <tbody>
          {columns.map((c, i) => (
            <tr key={i}>
              <td>
                <input
                  className="cell-input"
                  aria-label={t('rep.columnCode')}
                  maxLength={30}
                  value={c.columnCode}
                  onChange={(e) => updateColumn(i, { columnCode: e.target.value })}
                />
              </td>
              <td>
                <input
                  className="cell-input"
                  aria-label={t('rep.columnLabel')}
                  maxLength={100}
                  value={c.label}
                  onChange={(e) => updateColumn(i, { label: e.target.value })}
                />
              </td>
              <td>
                <select className="cell-input" aria-label={t('rep.columnKind')} value={c.kind} onChange={(e) => setKind(i, Number(e.target.value))}>
                  {[1, 2, 3, 4, 5].map((k) => (
                    <option key={k} value={k}>
                      {t(`rep.columnKind.${String(k)}` as TextKey)}
                    </option>
                  ))}
                </select>
              </td>
              <td>
                {c.kind === 3 && (
                  <select
                    className="cell-input"
                    aria-label={t('rep.columnMonth')}
                    value={c.monthNumber ?? 1}
                    onChange={(e) => updateColumn(i, { monthNumber: Number(e.target.value) })}
                  >
                    {Array.from({ length: 12 }, (_, m) => m + 1).map((m) => (
                      <option key={m} value={m}>
                        {m}
                      </option>
                    ))}
                  </select>
                )}
                {c.kind === 4 && (
                  <>
                    <select
                      className="cell-input"
                      aria-label={t('rep.columnDimension')}
                      value={c.dimensionKind ?? 'CC'}
                      onChange={(e) => updateColumn(i, { dimensionKind: e.target.value })}
                    >
                      <option value="CC">{t('rep.dimensionCC')}</option>
                      <option value="PR">{t('rep.dimensionPR')}</option>
                    </select>
                    <input
                      className="cell-input"
                      aria-label={t('rep.columnDimensionCode')}
                      maxLength={30}
                      value={c.dimensionCode ?? ''}
                      onChange={(e) => updateColumn(i, { dimensionCode: e.target.value })}
                    />
                  </>
                )}
                {c.kind === 5 && (
                  <select
                    className="cell-input"
                    aria-label={t('rep.columnCompany')}
                    value={c.companyId ?? ''}
                    onChange={(e) => updateColumn(i, { companyId: Number(e.target.value) })}
                  >
                    {companies.map((x) => (
                      <option key={x.id} value={x.id}>
                        {x.name}
                      </option>
                    ))}
                  </select>
                )}
              </td>
              <td>
                <button type="button" className="link" onClick={() => setColumns(columns.filter((_, j) => j !== i))}>
                  {t('rep.removeColumn')}
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="row-between">
        <button
          type="button"
          className="btn"
          onClick={() =>
            setColumns([
              ...columns,
              {
                columnCode: `C${String(columns.length + 1)}`,
                label: '',
                kind: 1,
                monthNumber: null,
                dimensionKind: null,
                dimensionCode: null,
                companyId: null,
              },
            ])
          }
        >
          {t('rep.addColumn')}
        </button>
        <button type="button" className="btn" onClick={() => setRows([...rows, emptyRow(rows.length + 1)])}>
          {t('rep.addRow')}
        </button>
        <button type="button" className="btn primary" disabled={code.trim() === '' || name.trim() === ''} onClick={save}>
          {t('rep.save')}
        </button>
      </div>
    </section>
  );
}

/** Detalierea unei celule pana la conturile care au contribuit (C5.1b), cu legatura spre fisa contului in ultima luna a coloanei. */
function CellAccounts({
  id,
  from,
  to,
  rowCode,
  columnCode,
  onClose,
}: {
  readonly id: number;
  readonly from: string;
  readonly to: string;
  readonly rowCode: string;
  readonly columnCode: string | null;
  readonly onClose: () => void;
}) {
  const accounts = useQuery({
    queryKey: ['finance', 'report-cell', id, from, rowCode, columnCode],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/report-definitions/{id}/cell', {
          params: { path: { id }, query: { rowCode, ...(columnCode === null ? {} : { columnCode }), from, to } },
        }),
      ),
  });
  return (
    <section className="card" aria-label={t('rep.cellTitle', { row: rowCode })}>
      <div className="row-between">
        <h3>{t('rep.cellTitle', { row: rowCode })}</h3>
        <button type="button" className="link" onClick={onClose}>
          {t('rep.close')}
        </button>
      </div>
      {accounts.isError && <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />}
      {accounts.data !== undefined &&
        (accounts.data.length === 0 ? (
          <p className="muted small">{t('rep.cellEmpty')}</p>
        ) : (
          <table className="partner-list small">
            <tbody>
              {accounts.data.map((a) => (
                <tr key={`${a.accountCode}|${a.measure}`}>
                  <td>
                    <Link className="mono" to={`/finante/rapoarte/fisa-contului?cont=${encodeURIComponent(a.accountCode)}&luna=${a.to.slice(0, 7)}`}>
                      {a.accountCode}
                    </Link>{' '}
                    {a.accountName}
                  </td>
                  <td className="mono small">{a.measure}</td>
                  <td className="num">{formatAmount(a.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
    </section>
  );
}

type Statement = components['schemas']['FinancialStatementDto'];
type StatementLine = components['schemas']['StatementLineDto'];
type ManualValue = components['schemas']['StatementManualValueDto'];

/** Confirmarea categoriei entitatii (C5.2b): propunerea sau alta categorie; formularele se recalculeaza pe ea. */
function ConfirmCategory({ year, kind, statement }: { readonly year: number; readonly kind: number; readonly statement: Statement }) {
  const { act, error } = useAct();
  const [category, setCategory] = useState(statement.entityCategory);
  const guard = useDraftGuard([category]);
  return (
    <div className="row-between">
      <label>
        {t('stmt.categoryLabel')}
        <select className="cell-input" value={category} onChange={(e) => setCategory(Number(e.target.value))}>
          {[1, 2, 3, 4].map((c) => (
            <option key={c} value={c}>
              {t(`stmt.category.${String(c)}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <button
        type="button"
        className="btn"
        disabled={statement.categoryConfirmed && category === statement.entityCategory}
        onClick={() =>
          void act(async () => {
            unwrap(
              await api.POST('/api/finance/financial-statements/{year}/category', {
                params: { path: { year } },
                body: { year, kind, category, rowVersion: statement.rowVersion },
              }),
            );
            guard.markClean();
          }, 'stmt.categorySaved')
        }
      >
        {t('stmt.confirmCategory')}
      </button>
      <ErrorBanner message={error} />
    </div>
  );
}

const fixedAssetColumns = ['1', '2', '3', '4', '5'] as const;

/** F40, situatia activelor imobilizate: randul cu coloanele lui (sold initial, cresteri, reduceri, din care casari, sold final), anul curent. */
function FixedAssetsForm({ lines }: { readonly lines: readonly StatementLine[] }) {
  const rows = new Map<string, Map<string, StatementLine>>();
  for (const l of lines) {
    const [form = '', row = '', column = ''] = l.rowCode.split('.');
    const key = `${form}.${row}`;
    const cells = rows.get(key) ?? new Map<string, StatementLine>();
    cells.set(column, l);
    rows.set(key, cells);
  }
  return (
    <table className="partner-list cash-list">
      <thead>
        <tr>
          <th>{t('stmt.row')}</th>
          {fixedAssetColumns.map((c) => (
            <th key={c} className="num">
              {t(`stmt.f40.${c}` as TextKey)}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {[...rows].map(([key, cells]) => {
          const first = cells.values().next().value;
          return (
            <tr key={key} className={first?.isTotal === true ? 'strong' : undefined}>
              <td>
                {first?.label.split(' – ')[0]}
                <div className="muted small">{key}</div>
              </td>
              {fixedAssetColumns.map((c) => (
                <td key={c} className="num">
                  {cells.has(c) ? amount(cells.get(c)?.currentYear) : ''}
                </td>
              ))}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

/** F30: datele informative fara sursa contabila, pe elementul formularului ANAF, cu motiv (decizia 2); rezultatul se completeaza automat. */
function ManualValues({
  year,
  kind,
  values,
  readOnly,
}: {
  readonly year: number;
  readonly kind: number;
  readonly values: readonly ManualValue[];
  readonly readOnly: boolean;
}) {
  const { act, error } = useAct();
  const [element, setElement] = useState('');
  const [value, setValue] = useState('');
  const [reason, setReason] = useState('');
  const guard = useUnsavedChanges(!readOnly && (element !== '' || value !== '' || reason !== ''));
  const save = (elementCode: string, amountValue: string | null, why: string | null) =>
    void act(
      async () => {
        unwrap(
          await api.PUT('/api/finance/financial-statements/{year}/manual-values', {
            params: { path: { year } },
            body: { year, kind, elementCode, amount: amountValue, reason: why },
          }),
        );
        // Scoaterea unui element (fara suma) nu salveaza randul care se completeaza.
        if (amountValue !== null) {
          guard.markClean();
          setElement('');
          setValue('');
          setReason('');
        }
      },
      amountValue === null ? 'stmt.manualRemoved' : 'stmt.manualSaved',
    );
  return (
    <div>
      <p className="muted small">{t('stmt.f30Hint')}</p>
      <ErrorBanner message={error} />
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th>{t('stmt.element')}</th>
            <th className="num">{t('stmt.amount')}</th>
            <th>{t('stmt.reason')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {values.map((v) => (
            <tr key={v.elementCode}>
              <td className="mono">{v.elementCode}</td>
              <td className="num">{amount(v.amount)}</td>
              <td>{v.reason}</td>
              <td>
                {!readOnly && (
                  <button type="button" className="link" onClick={() => save(v.elementCode, null, null)}>
                    {t('stmt.remove')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {!readOnly && (
        <div className="chips-row">
          <input
            className="cell-input mono"
            aria-label={t('stmt.element')}
            placeholder="F30_0171"
            maxLength={8}
            value={element}
            onChange={(e) => setElement(e.target.value.toUpperCase())}
          />
          <input className="cell-input num" aria-label={t('stmt.amount')} inputMode="decimal" value={value} onChange={(e) => setValue(e.target.value)} />
          <input className="cell-input" aria-label={t('stmt.reason')} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          <button
            type="button"
            className="btn"
            disabled={element === '' || value.trim() === '' || reason.trim() === ''}
            onClick={() => save(element, decimalForApi(value), reason.trim())}
          >
            {t('stmt.addManual')}
          </button>
        </div>
      )}
    </div>
  );
}
