import { compareDecimals, negateDecimal, subtractDecimals } from '../format/money';
import { useCallback, useMemo, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { downloadFile } from '../api/download';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useMergedDraft } from '../components/useMergedDraft';
import { useDownload, useServerAction } from '../components/useServerAction';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { moneyText } from './ordersApi';
import { qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import {
  ALERT_LABEL,
  CLASS_LABEL,
  CLASS_PILL,
  DECISION_LABEL,
  EVAL_STATUS_LABEL,
  PENDING_LABEL,
  docTypeShort,
  documentRoute,
  useManualScore,
  reportsApi,
  reportsKeys,
  useDashboard,
  useExceptionsByApprover,
  usePaymentTerms,
  usePriceHistory,
  priceHistorySeries,
  useRepeatedExceptions,
  useSpendComparison,
  useDependency,
  useEvaluation,
  useEvaluations,
  useExceptions,
  useRanking,
  useReports,
  useSpend,
  useSupplierPerformance,
  useTrace,
  type Evaluation,
  type EvaluationDraft,
} from './reportsApi';
import { trailKeys } from './trailApi';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { ExportButtons } from '../reports/ExportButtons';
import { SavedViews } from '../reports/SavedViews';
import { LineChart } from '../components/LineChart';
import { VariantPicker } from '../inventory/LotPickers';

/** O scriere din rapoarte: ajutorul comun, cu recitirea datelor de performanță și evaluare. */
const useReportsAction = () => useServerAction(reportsKeys.all);

const pct = (v: number | string | null | undefined) =>
  v === null || v === undefined ? '—' : `${Number(v).toLocaleString('ro-RO', { maximumFractionDigits: 1 })}%`;
const num = (v: number | string | null | undefined) => (v === null || v === undefined ? '—' : Number(v).toLocaleString('ro-RO', { maximumFractionDigits: 1 }));
const ClassPill = ({ value }: { readonly value: number }) => <span className={CLASS_PILL[value] ?? 'pill'}>{CLASS_LABEL[value] ?? '—'}</span>;
const Loading = ({ error }: { readonly error: unknown }) => (
  <div className="page">
    <p className="muted" role="status">
      {error === null || error === undefined ? t('app.loading') : problemText(error)}
    </p>
  </div>
);
const validId = (id: string | undefined) => {
  const n = Number(id);
  return Number.isInteger(n) && n > 0 ? n : undefined;
};

function Page({ title, children, actions }: { readonly title: string; readonly children: React.ReactNode; readonly actions?: React.ReactNode }) {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('purch.menu.reports')} › {title}
      </div>
      <div className="head">
        <h1>{title}</h1>
        {actions !== undefined && <div className="actions">{actions}</div>}
      </div>
      {children}
    </div>
  );
}

/** a7-01: tabloul de bord al achizițiilor: indicatorii, alertele și clasamentul furnizorilor. */
export function PurchasingDashboardPage() {
  const data = useDashboard();
  if (data.data === undefined) return <Loading error={data.error} />;
  const { kpis: k, alerts, ranking } = data.data;
  return (
    <Page title={t('menu.purchDashboard')}>
      <section className="card">
        <div className="kpi-row">
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.ordered')}</span>
            <span className="kpi-value">{moneyText(k.orderedThisMonthRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.otif')}</span>
            <span className="kpi-value">{pct(k.otif3MonthsPct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.late')}</span>
            <span className="kpi-value">{k.lateDeliveries}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.blocked')}</span>
            <span className="kpi-value">{k.blockedInvoices}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.unbilled')}</span>
            <span className="kpi-value">{moneyText(k.unbilledReceiptsRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.imports')}</span>
            <span className="kpi-value">{k.openImports}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.dash.savings')}</span>
            <span className="kpi-value">{moneyText(k.awardSavingsYtdRon)}</span>
          </div>
        </div>
      </section>
      <section className="card">
        <h2>{t('purch.dash.alerts')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.dash.alert')}</th>
              <th>{t('purch.perf.supplier')}</th>
              <th>{t('purch.trace.document')}</th>
              <th>{t('purch.trace.date')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {alerts.map((a, i) => {
              const route =
                a.docType === null || a.docType === undefined || a.docId === null || a.docId === undefined ? null : documentRoute(a.docType, a.docId);
              return (
                <tr key={`${String(a.kind)}-${String(i)}`}>
                  <td>{t(ALERT_LABEL[a.kind] ?? 'purch.dash.alert.1')}</td>
                  <td>
                    <Link to={`/achizitii/rapoarte/performanta/${String(a.partnerId)}`}>{a.partnerName}</Link>
                  </td>
                  <td>{route === null ? (a.number ?? '—') : <Link to={route}>{a.number ?? docTypeShort(a.docType ?? '')}</Link>}</td>
                  <td>{a.date === null || a.date === undefined ? '—' : isoToRo(a.date)}</td>
                  <td className="muted">{a.detail}</td>
                </tr>
              );
            })}
            {alerts.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.dash.noAlerts')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.dash.ranking')}</h2>
        <RankingTable rows={ranking} />
      </section>
    </Page>
  );
}

function RankingTable({
  rows,
}: {
  readonly rows: readonly {
    partnerId: number;
    partnerName: string;
    invoicedNetRon: string;
    previousScore?: string | null;
    score: { deliveries: number; otifPct?: string | null; qualityIssuePct?: string | null; score?: string | null; class: number };
  }[];
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th>{t('purch.perf.supplier')}</th>
          <th className="num">{t('purch.perf.spend')}</th>
          <th className="num">{t('purch.perf.deliveries')}</th>
          <th className="num">OTIF</th>
          <th className="num">{t('purch.perf.quality')}</th>
          <th className="num">{t('purch.perf.score')}</th>
          <th>{t('purch.perf.class')}</th>
          <th>{t('purch.perf.trend')}</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((r) => {
          const trend =
            r.score.score === null || r.score.score === undefined || r.previousScore === null || r.previousScore === undefined
              ? null
              : subtractDecimals(r.score.score, r.previousScore);
          return (
            <tr key={r.partnerId}>
              <td>
                <Link to={`/achizitii/rapoarte/performanta/${String(r.partnerId)}`}>{r.partnerName}</Link>
              </td>
              <td className="num">{moneyText(r.invoicedNetRon)}</td>
              <td className="num">{r.score.deliveries}</td>
              <td className="num">{pct(r.score.otifPct)}</td>
              <td className="num">{pct(r.score.qualityIssuePct)}</td>
              <td className="num">{num(r.score.score)}</td>
              <td>
                <ClassPill value={r.score.class} />
              </td>
              <td>
                {trend === null ? '—' : compareDecimals(trend) > 0 ? `▲ ${num(trend)}` : compareDecimals(trend) < 0 ? `▼ ${num(negateDecimal(trend))}` : '='}
              </td>
            </tr>
          );
        })}
        {rows.length === 0 && (
          <tr>
            <td colSpan={8} className="muted">
              {t('purch.perf.empty')}
            </td>
          </tr>
        )}
      </tbody>
    </table>
  );
}

/** Performanța furnizorilor: clasamentul pe 12 luni și recalcularea. */
export function SupplierRankingPage() {
  const rows = useRanking();
  const { error, busy, run } = useReportsAction();
  return (
    <Page
      title={t('menu.supplierPerformance')}
      actions={
        <button type="button" className="btn" disabled={busy} onClick={() => void run(() => reportsApi.buildPerformance(), 'purch.perf.built')}>
          {t('purch.perf.act.build')}
        </button>
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        {rows.isError ? <LoadError message={problemText(rows.error)} onRetry={() => void rows.refetch()} /> : <RankingTable rows={rows.data ?? []} />}
      </section>
    </Page>
  );
}

/** a7-02: fișa de performanță a furnizorului: notele, scorul pe 12 luni, evoluția lunară, propunerea de termen. */
export function SupplierPerformancePage() {
  const partnerId = validId(useParams().id);
  const data = useSupplierPerformance(partnerId);
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, busy, run } = useReportsAction();
  const navigate = useNavigate();
  if (data.data === undefined) return <Loading error={data.error} />;
  const { total: s, months, openProposal, variantProposals } = data.data;
  const evaluate = async (supplierId: number) => {
    let createdId = 0;
    const done = await run(
      () => reportsApi.createEvaluation(supplierId),
      'purch.eval.created',
      (id) => {
        createdId = id;
      },
    );
    if (done === true) void navigate(`/achizitii/rapoarte/evaluari/${String(createdId)}`);
  };
  const proposals = [...(openProposal === null || openProposal === undefined ? [] : [openProposal]), ...variantProposals];
  return (
    <Page
      title={data.data.partnerName === '' ? t('menu.supplierPerformance') : data.data.partnerName}
      actions={
        permissions.includes('Purch.SupplierEvaluation.Edit') && partnerId !== undefined ? (
          <button type="button" className="btn" disabled={busy} onClick={() => void evaluate(partnerId)}>
            {t('purch.eval.act.create')}
          </button>
        ) : undefined
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row">
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.score')}</span>
            <span className="kpi-value">
              {num(s.score)} <ClassPill value={s.class} />
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.deliveries')}</span>
            <span className="kpi-value">{s.deliveries}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">OTD / IF / OTIF</span>
            <span className="kpi-value">
              {pct(s.otdPct)} · {pct(s.inFullPct)} · {pct(s.otifPct)}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.quality')}</span>
            <span className="kpi-value">{pct(s.qualityIssuePct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.price')}</span>
            <span className="kpi-value">{pct(s.priceDeviationPct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.invoicing')}</span>
            <span className="kpi-value">{pct(s.invoiceMatchPct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.rfq')}</span>
            <span className="kpi-value">{pct(s.rfqResponsePct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.leadTime')}</span>
            <span className="kpi-value">{num(s.actualLeadTimeDays)}</span>
          </div>
        </div>
        {s.class === 9 && <p className="muted small">{t('purch.perf.insufficient')}</p>}
        {proposals.map((p) => (
          <div key={p.id} className="banner warn" role="status">
            {p.itemVariantId !== null && p.itemVariantId !== undefined && <strong>{p.variantLabel ?? String(p.itemVariantId)}: </strong>}
            {t('purch.perf.proposal', { declared: String(p.declaredDays), actual: num(p.actualDays), proposed: String(p.proposedDays) })}
            {permissions.includes('Purch.LeadTime.Accept') && (
              <span className="actions">
                <button
                  type="button"
                  className="btn small primary"
                  disabled={busy}
                  onClick={() => void run(() => reportsApi.decideProposal(p.id, true), 'purch.perf.accepted')}
                >
                  {t('purch.perf.act.accept')}
                </button>
                <button
                  type="button"
                  className="btn small"
                  disabled={busy}
                  onClick={() => void run(() => reportsApi.decideProposal(p.id, false), 'purch.perf.rejected')}
                >
                  {t('purch.perf.act.reject')}
                </button>
              </span>
            )}
          </div>
        ))}
      </section>
      <section className="card">
        <h2>{t('purch.perf.months')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.perf.month')}</th>
              <th className="num">{t('purch.perf.deliveries')}</th>
              <th className="num">OTIF</th>
              <th className="num">{t('purch.perf.received')}</th>
              <th className="num">{t('purch.perf.issues')}</th>
              <th className="num">{t('purch.perf.invoiced')}</th>
              <th className="num">{t('purch.perf.score')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {months.map((m) => (
              <tr key={m.month}>
                <td>{m.month.slice(0, 7)}</td>
                <td className="num">{m.sums.deliveries}</td>
                <td className="num">{m.sums.deliveries === 0 ? '—' : pct((m.sums.otifDeliveries * 100) / m.sums.deliveries)}</td>
                <td className="num">{qtyText(m.sums.receivedQtyBase)}</td>
                <td className="num">{qtyText(m.sums.issueQtyBase)}</td>
                <td className="num">{moneyText(m.sums.invoicedNetRon)}</td>
                <td className="num">
                  {num(m.score)} <ClassPill value={m.class} />
                </td>
                <td>{m.isFrozen ? t('purch.perf.frozen') : ''}</td>
              </tr>
            ))}
            {months.length === 0 && (
              <tr>
                <td colSpan={8} className="muted">
                  {t('purch.perf.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </Page>
  );
}

/** Lista evaluărilor și lansarea campaniei. */
export function SupplierEvaluationsPage() {
  const rows = useEvaluations();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, busy, run } = useReportsAction();
  return (
    <Page
      title={t('menu.supplierEvaluations')}
      actions={
        permissions.includes('Purch.SupplierEvaluation.Campaign') ? (
          <button
            type="button"
            className="btn"
            disabled={busy}
            onClick={() => {
              const name = window.prompt(t('purch.eval.campaignName'), `${t('purch.eval.campaign')} ${String(new Date().getFullYear())}`);
              if (name !== null && name.trim() !== '') void run(() => reportsApi.launchCampaign(name), 'purch.eval.launched');
            }}
          >
            {t('purch.eval.act.campaign')}
          </button>
        ) : undefined
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        {rows.isLoadingError && <LoadError message={problemText(rows.error)} onRetry={() => void rows.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.eval.number')}</th>
              <th>{t('purch.perf.supplier')}</th>
              <th>{t('purch.eval.period')}</th>
              <th className="num">{t('purch.eval.calculated')}</th>
              <th className="num">{t('purch.eval.final')}</th>
              <th>{t('purch.eval.decision')}</th>
              <th>{t('purch.eval.next')}</th>
              <th className="num">{t('purch.eval.openActions')}</th>
              <th>{t('purch.eval.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(rows.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/rapoarte/evaluari/${String(r.id)}`}>{r.number ?? t('purch.eval.draft')}</Link>
                </td>
                <td>{r.partnerName}</td>
                <td>
                  {isoToRo(r.periodFrom)} – {isoToRo(r.periodTo)}
                </td>
                <td className="num">{num(r.calculatedScore)}</td>
                <td className="num">
                  {num(r.finalScore)} <ClassPill value={r.finalClass} />
                </td>
                <td>{r.decision === null || r.decision === undefined ? '—' : t(DECISION_LABEL[r.decision] ?? 'purch.eval.decision.1')}</td>
                <td>{r.nextEvaluationDate === null || r.nextEvaluationDate === undefined ? '—' : isoToRo(r.nextEvaluationDate)}</td>
                <td className="num">{r.openActions}</td>
                <td>{t(EVAL_STATUS_LABEL[r.status] ?? 'purch.eval.status.1')}</td>
              </tr>
            ))}
            {rows.data?.length === 0 && (
              <tr>
                <td colSpan={9} className="muted">
                  {t('purch.eval.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </Page>
  );
}

const evaluationDraft = (e: Evaluation): EvaluationDraft => ({
  ratings: Object.fromEntries(e.criteria.map((c) => [c.criterionId, c.rating ?? null])),
  decision: e.header.decision ?? null,
  reason: e.header.decisionReason ?? '',
  actions: e.actions.map((a) => ({
    description: a.description,
    responsibleSide: a.responsibleSide,
    responsible: a.responsible ?? null,
    dueDate: a.dueDate,
    status: a.status,
  })),
});

/** Nota ștearsă a unui criteriu deja notat pleacă 0, pe care serverul îl refuză: o notă salvată se schimbă, nu se scoate. */
const ratingOf = (text: string, read: number | null | undefined) => (text === '' ? (read == null ? null : 0) : Number(text));

/** a7-03: fișa evaluării: indicatorii copiați, criteriile notate, scorul final, decizia, planul de acțiuni și aprobarea. */
export function SupplierEvaluationPage() {
  const data = useEvaluation(validId(useParams().id));
  if (data.data === undefined) return <Loading error={data.error} />;
  return <EvaluationBody key={data.data.header.id} evaluation={data.data} />;
}

function EvaluationBody({ evaluation: e }: { readonly evaluation: Evaluation }) {
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, busy, run } = useServerAction(reportsKeys.all, trailKeys.all);
  const h = e.header;
  const draft = h.status === 1;
  const { draft: values, set, version, saved, reset } = useMergedDraft(evaluationDraft(e), h.rowVersion, undefined, draft);
  const { ratings, decision, reason, actions: plan } = values;
  // Nota goala („—”) nu se noteaza.
  const rated = e.criteria.map((c) => ratings[c.criterionId] || null);
  const isRated = e.criteria.some((c) => (ratings[c.criterionId] ?? null) !== (c.rating ?? null));
  const estimated = useManualScore(isRated ? rated : null);
  const manual = estimated === undefined ? h.manualScore : estimated?.manualScore;
  const save = () =>
    void run(
      () => reportsApi.saveEvaluation(e, values, version ?? h.rowVersion),
      'purch.eval.saved',
      (answer) => saved(values, answer.rowVersion),
    );
  /** Trimiterea pleacă de la evaluarea salvată: ce e scris și nesalvat se pierde numai cu acordul utilizatorului (UI-18). */
  const submit = () =>
    unsavedChanges.whenDiscarded(() => {
      reset();
      void run(() => reportsApi.submitEvaluation(h.id), 'purch.eval.submitted');
    }, 'form');
  return (
    <Page
      title={t('purch.eval.heading', { number: h.number ?? t('purch.eval.draft'), supplier: h.partnerName })}
      actions={
        <>
          {draft && (
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('purch.eval.act.save')}
            </button>
          )}
          {draft && (
            <button type="button" className="btn" disabled={busy} onClick={submit}>
              {t('purch.eval.act.submit')}
            </button>
          )}
          {h.status === 2 && permissions.includes('Purch.SupplierEvaluation.Approve') && (
            <>
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() => void run(() => reportsApi.approveEvaluation(h.id), 'purch.eval.approved')}
              >
                {t('purch.eval.act.approve')}
              </button>
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => {
                  const comment = window.prompt(t('purch.eval.returnComment'));
                  if (comment !== null && comment.trim() !== '') void run(() => reportsApi.returnEvaluation(h.id, comment), 'purch.eval.returned');
                }}
              >
                {t('purch.eval.act.return')}
              </button>
            </>
          )}
          {h.status === 3 && permissions.includes('Purch.SupplierEvaluation.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              title={t('purch.eval.sendHint')}
              onClick={() => void run(() => reportsApi.sendEvaluation(h.id), 'purch.eval.sent')}
            >
              {t('purch.eval.act.send')}
            </button>
          )}
        </>
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row">
          <div className="kpi">
            <span className="kpi-label">{t('purch.eval.calculated')}</span>
            <span className="kpi-value">
              {num(h.calculatedScore)} <ClassPill value={h.calculatedClass} />
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.eval.manual')}</span>
            <span className="kpi-value">{num(draft ? manual : h.manualScore)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.eval.final')}</span>
            <span className="kpi-value">
              {num(h.finalScore)} <ClassPill value={h.finalClass} />
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">OTIF</span>
            <span className="kpi-value">{pct(h.otifPct)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.perf.spend')}</span>
            <span className="kpi-value">{moneyText(h.spendRon)}</span>
          </div>
        </div>
        <p className="muted small">
          {isoToRo(h.periodFrom)} – {isoToRo(h.periodTo)} · {t(EVAL_STATUS_LABEL[h.status] ?? 'purch.eval.status.1')}
          {h.returnComment !== null && h.returnComment !== undefined && ` · ${h.returnComment}`}
        </p>
        {h.supplierBlocked && (
          <div className="banner error" role="status">
            {t('purch.eval.supplierBlocked', { reason: h.supplierBlockReason ?? '—' })}
          </div>
        )}
      </section>
      <section className="card">
        <h2>{t('purch.eval.criteria')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.eval.criterion')}</th>
              <th>{t('purch.eval.rating')}</th>
              <th>{t('purch.eval.expires')}</th>
            </tr>
          </thead>
          <tbody>
            {e.criteria.map((c) => (
              <tr key={c.id}>
                <td>
                  {c.name}
                  {c.isRequired && ' *'}
                </td>
                <td>
                  {draft ? (
                    <select
                      aria-label={c.name}
                      value={ratings[c.criterionId] || ''}
                      onChange={(x) => set({ ratings: { ...ratings, [c.criterionId]: ratingOf(x.target.value, c.rating) } })}
                    >
                      <option value="">—</option>
                      {[1, 2, 3, 4, 5].map((r) => (
                        <option key={r} value={r}>
                          {r}
                        </option>
                      ))}
                    </select>
                  ) : (
                    (c.rating ?? '—')
                  )}
                </td>
                <td>{c.expiresOn === null || c.expiresOn === undefined ? '—' : isoToRo(c.expiresOn)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.eval.decision')}</h2>
        <p>
          {t('purch.eval.proposed')}:{' '}
          {h.proposedDecision === null || h.proposedDecision === undefined ? '—' : t(DECISION_LABEL[h.proposedDecision] ?? 'purch.eval.decision.1')}
        </p>
        {draft ? (
          <div className="actions">
            <select
              aria-label={t('purch.eval.decision')}
              value={decision ?? ''}
              onChange={(x) => set({ decision: x.target.value === '' ? null : Number(x.target.value) })}
            >
              <option value="">{t('purch.eval.asProposed')}</option>
              {[1, 2, 3].map((d) => (
                <option key={d} value={d}>
                  {t(DECISION_LABEL[d] ?? 'purch.eval.decision.1')}
                </option>
              ))}
            </select>
            <input
              type="text"
              aria-label={t('purch.eval.reason')}
              placeholder={t('purch.eval.reason')}
              value={reason}
              onChange={(x) => set({ reason: x.target.value })}
            />
          </div>
        ) : (
          <p>
            {h.decision === null || h.decision === undefined ? '—' : t(DECISION_LABEL[h.decision] ?? 'purch.eval.decision.1')} {h.decisionReason}
          </p>
        )}
        <h3>{t('purch.eval.actions')}</h3>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.eval.action')}</th>
              <th>{t('purch.eval.responsible')}</th>
              <th>{t('purch.eval.due')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {plan.map((a, i) => (
              <tr key={`${a.description}-${String(i)}`}>
                <td>{a.description}</td>
                <td>
                  {a.responsible ?? '—'} ({t(a.responsibleSide === 2 ? 'purch.eval.side.2' : 'purch.eval.side.1')})
                </td>
                <td>{isoToRo(a.dueDate)}</td>
                <td>
                  {draft && (
                    <button type="button" className="btn small" onClick={() => set({ actions: plan.filter((_, k) => k !== i) })}>
                      {t('purch.rules.remove')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {draft && (
          <button
            type="button"
            className="btn small"
            onClick={() => {
              const description = window.prompt(t('purch.eval.action'));
              const due = description === null ? null : window.prompt(t('purch.eval.due'), todayIso(new Date(Date.now() + 90 * 86400000)));
              if (description !== null && description.trim() !== '' && due !== null) {
                set({ actions: [...plan, { description, responsibleSide: 2, responsible: h.partnerName, dueDate: due, status: 1 }] });
              }
            }}
          >
            {t('purch.eval.act.addAction')}
          </button>
        )}
      </section>
    </Page>
  );
}

const TRACE_TYPES = [
  'Purchasing.PurchaseOrder',
  'Purchasing.GoodsReceipt',
  'Purchasing.SupplierInvoice',
  'Purchasing.PurchaseRequest',
  'Purchasing.RequestForQuotation',
];

/** a7-04: drumul documentului, în ambele sensuri, cu ce așteaptă fiecare ramură și plata. */
export function DocumentTracePage() {
  const [params, setParams] = useSearchParams();
  const type = params.get('tip') ?? 'Purchasing.PurchaseOrder';
  const id = validId(params.get('id') ?? undefined);
  const trace = useTrace(type, id);
  const [input, setInput] = useState(id === undefined ? '' : String(id));
  return (
    <Page title={t('menu.documentTrace')}>
      <section className="card">
        <div className="actions">
          <select aria-label={t('purch.trace.type')} value={type} onChange={(e) => setParams({ tip: e.target.value, id: input })}>
            {TRACE_TYPES.map((x) => (
              <option key={x} value={x}>
                {docTypeShort(x)}
              </option>
            ))}
          </select>
          <input type="number" aria-label={t('purch.trace.id')} placeholder={t('purch.trace.id')} value={input} onChange={(e) => setInput(e.target.value)} />
          <button type="button" className="btn primary" onClick={() => setParams({ tip: type, id: input })}>
            {t('purch.trace.act.show')}
          </button>
        </div>
      </section>
      {trace.isError && <LoadError message={problemText(trace.error)} onRetry={() => void trace.refetch()} />}
      {trace.data !== undefined && (
        <section className="card">
          <table className="simple">
            <thead>
              <tr>
                <th>{t('purch.trace.level')}</th>
                <th>{t('purch.trace.document')}</th>
                <th>{t('purch.trace.date')}</th>
                <th>{t('purch.perf.supplier')}</th>
                <th className="num">{t('purch.trace.value')}</th>
                <th>{t('purch.trace.links')}</th>
                <th>{t('purch.trace.pending')}</th>
                <th className="num">{t('purch.trace.paid')}</th>
              </tr>
            </thead>
            <tbody>
              {trace.data.nodes.map((n) => {
                const route = documentRoute(n.documentType, n.documentId);
                const label = n.number ?? `${docTypeShort(n.documentType)} ${String(n.documentId)}`;
                return (
                  <tr key={`${n.documentType}-${String(n.documentId)}`} className={n.isCancelled ? 'muted strike' : undefined}>
                    <td>{n.depth === 0 ? '●' : n.depth < 0 ? `↑ ${String(-n.depth)}` : `↓ ${String(n.depth)}`}</td>
                    <td>
                      {route === null ? label : <Link to={route}>{label}</Link>} <span className="muted small">{docTypeShort(n.documentType)}</span>
                    </td>
                    <td>{n.docDate === null || n.docDate === undefined ? '—' : isoToRo(n.docDate)}</td>
                    <td>{n.partnerName ?? '—'}</td>
                    <td className="num">{n.valueRon === null || n.valueRon === undefined ? '—' : moneyText(n.valueRon)}</td>
                    <td>{n.links.map((l) => `${l.consumptionGroup} ${qtyText(l.qty ?? 0)}`).join(' · ')}</td>
                    <td>
                      {n.pending === null || n.pending === undefined ? (
                        ''
                      ) : (
                        <span className="pill warn">{t(PENDING_LABEL[n.pending] ?? 'purch.trace.pending.NOT_RECEIVED')}</span>
                      )}
                    </td>
                    <td className="num">{n.paidRon === null || n.paidRon === undefined ? '' : moneyText(n.paidRon)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </section>
      )}
    </Page>
  );
}

/** a7-05: analiza achizițiilor: cheltuiala pe furnizori sau articole cu ABC, dependența de furnizor, exportul Excel. */
const isAnalysisState = (value: unknown): value is { readonly groupBy: 1 | 2 } =>
  typeof value === 'object' && value !== null && ((value as { groupBy?: unknown }).groupBy === 1 || (value as { groupBy?: unknown }).groupBy === 2);

export function PurchaseAnalysisPage() {
  const [groupBy, setGroupBy] = useState(1);
  const viewState = useMemo(() => ({ groupBy: groupBy as 1 | 2 }), [groupBy]);
  const applyView = useCallback((state: { readonly groupBy: 1 | 2 }) => setGroupBy(state.groupBy), []);
  const spend = useSpend(groupBy);
  const comparison = useSpendComparison(groupBy);
  const terms = usePaymentTerms();
  const dependency = useDependency();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const history = usePriceHistory(variant?.id);
  const historySeries = useMemo(() => priceHistorySeries(history.data?.points ?? []), [history.data]);
  const { error, busy, run } = useDownload();
  return (
    <Page
      title={t('menu.purchaseAnalysis')}
      actions={
        <>
          {[1, 2].map((g) => (
            <button key={g} type="button" className={g === groupBy ? 'btn primary' : 'btn'} onClick={() => setGroupBy(g)}>
              {t(g === 1 ? 'purch.analysis.bySupplier' : 'purch.analysis.byItem')}
            </button>
          ))}
          <ExportButtons
            busy={busy}
            onExport={(format) =>
              void run(
                () => downloadFile(`/api/purchasing/reports/${groupBy === 1 ? 'spend-suppliers' : 'spend-items'}/export`, { format }),
                'purch.rfq.downloaded',
              )
            }
          />
        </>
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <SavedViews reportCode="purch.Spend" state={viewState} onApply={applyView} isState={isAnalysisState} />
      <section className="card">
        {spend.isError && <LoadError message={problemText(spend.error)} onRetry={() => void spend.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t(groupBy === 1 ? 'purch.perf.supplier' : 'purch.need.item')}</th>
              <th className="num">{t('purch.perf.spend')}</th>
              <th className="num">%</th>
              <th className="num">{t('purch.analysis.cumulative')}</th>
              <th>ABC</th>
              {groupBy === 1 ? (
                <>
                  <th className="num">{t('purch.perf.score')}</th>
                  <th className="num">OTIF</th>
                </>
              ) : (
                <th className="num">{t('purch.analysis.suppliers')}</th>
              )}
            </tr>
          </thead>
          <tbody>
            {(spend.data ?? []).map((r) => (
              <tr key={r.key}>
                <td>{groupBy === 1 ? <Link to={`/achizitii/rapoarte/performanta/${String(r.key)}`}>{r.label}</Link> : r.label}</td>
                <td className="num">{moneyText(r.spendRon)}</td>
                <td className="num">{num(r.sharePct)}</td>
                <td className="num">{num(r.cumulativePct)}</td>
                <td>
                  <span className={r.abcClass === 'A' ? 'pill ok' : r.abcClass === 'B' ? 'pill warn' : 'pill off'}>{r.abcClass}</span>
                </td>
                {groupBy === 1 ? (
                  <>
                    <td className="num">{num(r.score)}</td>
                    <td className="num">{pct(r.otifPct)}</td>
                  </>
                ) : (
                  <td className="num">{r.suppliers}</td>
                )}
              </tr>
            ))}
            {spend.data?.length === 0 && (
              <tr>
                <td colSpan={7} className="muted">
                  {t('purch.analysis.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.analysis.priceHistory')}</h2>
        <p className="muted small">{t('purch.analysis.priceHistoryHint')}</p>
        <VariantPicker value={variant} onChange={(v) => setVariant(v === undefined ? undefined : { id: v.id, label: v.label })} />
        {history.isError && <LoadError message={problemText(history.error)} onRetry={() => void history.refetch()} />}
        {variant !== undefined &&
          history.data !== undefined &&
          (historySeries.length === 0 ? (
            <p className="muted">{t('purch.analysis.noPrices')}</p>
          ) : (
            <LineChart series={historySeries} yTitle={t('purch.analysis.pricePerUnit')} label={t('purch.analysis.priceHistoryChart')} />
          ))}
        {variant !== undefined && (history.data?.references.length ?? 0) > 0 && (
          <>
            <h3>{t('purch.analysis.references')}</h3>
            <table className="simple">
              <thead>
                <tr>
                  <th>{t('purch.analysis.refSource')}</th>
                  <th>{t('purch.perf.supplier')}</th>
                  <th className="num">{t('purch.analysis.refPrice')}</th>
                  <th className="num">{t('purch.analysis.minQty')}</th>
                  <th>{t('purch.analysis.refSince')}</th>
                </tr>
              </thead>
              <tbody>
                {(history.data?.references ?? []).map((r) => (
                  <tr key={`${r.source}-${String(r.partnerId)}-${r.since}`}>
                    <td>{t(r.source === 'List' ? 'purch.analysis.refList' : 'purch.analysis.refQuotation')}</td>
                    <td>{r.partnerName}</td>
                    <td className="num">
                      {qtyText(r.unitPrice)} {r.currencyCode}
                    </td>
                    <td className="num">{qtyText(r.minQty)}</td>
                    <td>{isoToRo(r.since)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}
        {variant !== undefined && (history.data?.points.length ?? 0) > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th>{t('purch.trace.date')}</th>
                <th>{t('purch.perf.supplier')}</th>
                <th>{t('purch.trace.document')}</th>
                <th className="num">{t('purch.analysis.qty')}</th>
                <th className="num">{t('purch.analysis.unitPrice')}</th>
                <th className="num">{t('purch.analysis.unitCost')}</th>
              </tr>
            </thead>
            <tbody>
              {(history.data?.points ?? []).map((p) => {
                const route = documentRoute(p.docType, p.docId);
                return (
                  <tr key={`${p.docType}-${String(p.docId)}-${String(p.factType)}-${p.date}`}>
                    <td>{isoToRo(p.date)}</td>
                    <td>{p.partnerName}</td>
                    <td>{route === null ? docTypeShort(p.docType) : <Link to={route}>{docTypeShort(p.docType)}</Link>}</td>
                    <td className="num">{qtyText(p.qtyBase)}</td>
                    <td className="num">{qtyText(p.unitPriceRon)}</td>
                    <td className="num">{p.unitCostRon === null || p.unitCostRon === undefined ? '—' : qtyText(p.unitCostRon)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </section>
      <section className="card">
        <h2>{t('purch.analysis.dependency')}</h2>
        {dependency.isLoadingError && <LoadError message={problemText(dependency.error)} onRetry={() => void dependency.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.need.item')}</th>
              <th>{t('purch.perf.supplier')}</th>
              <th className="num">%</th>
              <th className="num">{t('purch.perf.spend')}</th>
              <th className="num">{t('purch.analysis.alternatives')}</th>
            </tr>
          </thead>
          <tbody>
            {(dependency.data ?? []).map((d) => (
              <tr key={d.itemVariantId}>
                <td>{d.variantLabel}</td>
                <td>{d.partnerName}</td>
                <td className="num">{num(d.sharePct)}</td>
                <td className="num">{moneyText(d.totalSpendRon)}</td>
                <td className="num">{d.alternatives}</td>
              </tr>
            ))}
            {dependency.data?.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.analysis.noDependency')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <div className="card-head">
          <h2>{t('purch.analysis.comparison')}</h2>
          <ExportButtons
            small
            busy={busy}
            onExport={(format) => void run(() => downloadFile('/api/purchasing/reports/spend-comparison/export', { format }), 'purch.rfq.downloaded')}
          />
        </div>
        {comparison.data !== undefined && (
          <p className="muted small">
            {t('purch.analysis.comparisonPeriods', {
              current: `${isoToRo(comparison.data.from)} – ${isoToRo(comparison.data.to)}`,
              previous: `${isoToRo(comparison.data.previousFrom)} – ${isoToRo(comparison.data.previousTo)}`,
            })}
          </p>
        )}
        {comparison.isError && <LoadError message={problemText(comparison.error)} onRetry={() => void comparison.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t(groupBy === 1 ? 'purch.perf.supplier' : 'purch.need.item')}</th>
              <th className="num">{t('purch.analysis.current')}</th>
              <th className="num">{t('purch.analysis.previous')}</th>
              <th className="num">{t('purch.analysis.delta')}</th>
              <th className="num">%</th>
            </tr>
          </thead>
          <tbody>
            {(comparison.data?.rows ?? []).map((r) => (
              <tr key={r.key}>
                <td>{r.label}</td>
                <td className="num">{moneyText(r.currentRon)}</td>
                <td className="num">{moneyText(r.previousRon)}</td>
                <td className="num">{moneyText(r.deltaRon)}</td>
                <td className="num">{r.deltaPct === null || r.deltaPct === undefined ? '—' : num(r.deltaPct)}</td>
              </tr>
            ))}
            {comparison.data?.rows.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.analysis.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <div className="card-head">
          <h2>{t('purch.analysis.paymentTerms')}</h2>
          <ExportButtons
            small
            busy={busy}
            onExport={(format) => void run(() => downloadFile('/api/purchasing/reports/payment-terms/export', { format }), 'purch.rfq.downloaded')}
          />
        </div>
        <p className="muted small">{t('purch.analysis.paymentTermsHint')}</p>
        {terms.isError && <LoadError message={problemText(terms.error)} onRetry={() => void terms.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.perf.supplier')}</th>
              <th className="num">{t('purch.analysis.termsDays')}</th>
              <th className="num">{t('purch.analysis.invoices')}</th>
              <th className="num">{t('purch.analysis.invoiced')}</th>
              <th className="num">{t('purch.analysis.contractualDays')}</th>
              <th className="num">{t('purch.analysis.paidInvoices')}</th>
              <th className="num">{t('purch.analysis.actualDays')}</th>
            </tr>
          </thead>
          <tbody>
            {(terms.data ?? []).map((r) => (
              <tr key={r.partnerId}>
                <td>{r.partnerName}</td>
                <td className="num">{r.termsDays ?? '—'}</td>
                <td className="num">{r.invoices}</td>
                <td className="num">{moneyText(r.invoicedRon)}</td>
                <td className="num">{r.contractualDays === null || r.contractualDays === undefined ? '—' : num(r.contractualDays)}</td>
                <td className="num">{r.paidInvoices}</td>
                <td className="num">{r.actualDays === null || r.actualDays === undefined ? '—' : num(r.actualDays)}</td>
              </tr>
            ))}
            {terms.data?.length === 0 && (
              <tr>
                <td colSpan={7} className="muted">
                  {t('purch.analysis.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </Page>
  );
}

/** a7-06: jurnalul de excepții pe perioadă, cu documentul, valoarea, cine a cerut, cine a aprobat și motivul. */
export function ExceptionLogPage() {
  const today = todayIso();
  const [from, setFrom] = useState(`${today.slice(0, 8)}01`);
  const [to, setTo] = useState(today);
  const rows = useExceptions(from, to);
  const byApprover = useExceptionsByApprover(from, to);
  const repeated = useRepeatedExceptions(from, to);
  const { error, busy, run } = useDownload();
  return (
    <Page
      title={t('menu.exceptionLog')}
      actions={
        <>
          <input type="date" aria-label={t('purch.exc.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
          <input type="date" aria-label={t('purch.exc.to')} value={to} onChange={(e) => setTo(e.target.value)} />
          <ExportButtons
            busy={busy}
            onExport={(format) => void run(() => downloadFile('/api/purchasing/reports/exceptions/export', { from, to, format }), 'purch.rfq.downloaded')}
          />
        </>
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        {rows.isError && <LoadError message={problemText(rows.error)} onRetry={() => void rows.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.trace.date')}</th>
              <th>{t('purch.exc.code')}</th>
              <th>{t('purch.trace.document')}</th>
              <th>{t('purch.perf.supplier')}</th>
              <th className="num">{t('purch.trace.value')}</th>
              <th>{t('purch.exc.requested')}</th>
              <th>{t('purch.exc.approved')}</th>
              <th>{t('purch.exc.reason')}</th>
            </tr>
          </thead>
          <tbody>
            {(rows.data ?? []).map((r) => {
              const route = documentRoute(r.docType, r.docId);
              return (
                <tr key={r.id}>
                  <td>{new Date(r.occurredAt).toLocaleString('ro-RO')}</td>
                  <td className="mono">{r.exceptionCode}</td>
                  <td>
                    {route === null ? (r.docNumber ?? '—') : <Link to={route}>{r.docNumber ?? docTypeShort(r.docType)}</Link>}{' '}
                    <Link className="muted small" to={`/achizitii/rapoarte/drum?tip=${encodeURIComponent(r.docType)}&id=${String(r.docId)}`}>
                      {t('purch.exc.trace')}
                    </Link>
                  </td>
                  <td>{r.partnerName ?? '—'}</td>
                  <td className="num">{r.amountRon === null || r.amountRon === undefined ? '—' : moneyText(r.amountRon)}</td>
                  <td>{r.requestedByName}</td>
                  <td>{r.approvedByName}</td>
                  <td>{r.reason}</td>
                </tr>
              );
            })}
            {rows.data?.length === 0 && (
              <tr>
                <td colSpan={8} className="muted">
                  {t('purch.exc.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <div className="card-head">
          <h2>{t('purch.exc.byApprover')}</h2>
          <ExportButtons
            small
            busy={busy}
            onExport={(format) =>
              void run(() => downloadFile('/api/purchasing/reports/exceptions-by-approver/export', { from, to, format }), 'purch.rfq.downloaded')
            }
          />
        </div>
        {byApprover.isError && <LoadError message={problemText(byApprover.error)} onRetry={() => void byApprover.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.exc.approved')}</th>
              <th>{t('purch.exc.code')}</th>
              <th className="num">{t('purch.exc.count')}</th>
              <th className="num">{t('purch.trace.value')}</th>
              <th className="num">{t('purch.exc.selfApproved')}</th>
              <th className="num">{t('purch.analysis.suppliers')}</th>
            </tr>
          </thead>
          <tbody>
            {(byApprover.data ?? []).map((r) => (
              <tr key={`${String(r.approvedBy)}-${r.exceptionCode}`}>
                <td>{r.approvedByName}</td>
                <td className="mono">{r.exceptionCode}</td>
                <td className="num">{r.exceptions}</td>
                <td className="num">{r.amountRon === null || r.amountRon === undefined ? '—' : moneyText(r.amountRon)}</td>
                <td className="num">{r.selfApproved > 0 ? <span className="pill warn">{r.selfApproved}</span> : 0}</td>
                <td className="num">{r.suppliers}</td>
              </tr>
            ))}
            {byApprover.data?.length === 0 && (
              <tr>
                <td colSpan={6} className="muted">
                  {t('purch.exc.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <div className="card-head">
          <h2>{t('purch.exc.repeated')}</h2>
          <ExportButtons
            small
            busy={busy}
            onExport={(format) =>
              void run(() => downloadFile('/api/purchasing/reports/exceptions-repeated/export', { from, to, format }), 'purch.rfq.downloaded')
            }
          />
        </div>
        {repeated.isError && <LoadError message={problemText(repeated.error)} onRetry={() => void repeated.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.perf.supplier')}</th>
              <th>{t('purch.need.item')}</th>
              <th>{t('purch.exc.code')}</th>
              <th className="num">{t('purch.exc.occurrences')}</th>
              <th className="num">{t('purch.exc.months')}</th>
              <th className="num">{t('purch.trace.value')}</th>
              <th>{t('purch.exc.last')}</th>
            </tr>
          </thead>
          <tbody>
            {(repeated.data ?? []).map((r) => (
              <tr key={`${String(r.partnerId)}-${String(r.itemVariantId ?? 0)}-${r.exceptionCode}`}>
                <td>
                  <Link to={`/achizitii/rapoarte/performanta/${String(r.partnerId)}`}>{r.partnerName}</Link>
                </td>
                <td>{r.variantLabel ?? '—'}</td>
                <td className="mono">{r.exceptionCode}</td>
                <td className="num">{r.occurrences}</td>
                <td className="num">{r.months}</td>
                <td className="num">{r.amountRon === null || r.amountRon === undefined ? '—' : moneyText(r.amountRon)}</td>
                <td>{new Date(r.lastAt).toLocaleDateString('ro-RO')}</td>
              </tr>
            ))}
            {repeated.data?.length === 0 && (
              <tr>
                <td colSpan={7} className="muted">
                  {t('purch.exc.noRepeated')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </Page>
  );
}

/** Catalogul rapoartelor de achiziții (A7 10), cu ecranul și exportul Excel al fiecăruia. */
export function PurchaseReportsPage() {
  const rows = useReports();
  const { error, busy, run } = useDownload();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  return (
    <Page
      title={t('menu.purchaseReports')}
      actions={
        <>
          <input type="date" aria-label={t('purch.exc.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
          <input type="date" aria-label={t('purch.exc.to')} value={to} onChange={(e) => setTo(e.target.value)} />
        </>
      }
    >
      {error !== undefined && <ErrorBanner message={error} />}
      <p className="muted small">{t('purch.reports.periodHint')}</p>
      <section className="card">
        {rows.isLoadingError && <LoadError message={problemText(rows.error)} onRetry={() => void rows.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.reports.group')}</th>
              <th>{t('purch.reports.name')}</th>
              <th>{t('purch.reports.part')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {(rows.data ?? []).map((r) => (
              <tr key={r.code}>
                <td>{r.group}</td>
                <td>{r.route === null || r.route === undefined ? r.name : <Link to={r.route}>{r.name}</Link>}</td>
                <td>{r.part}</td>
                <td>
                  {r.exportable && (
                    <ExportButtons
                      small
                      busy={busy}
                      onExport={(format) =>
                        void run(
                          () =>
                            downloadFile(`/api/purchasing/reports/${r.code}/export`, {
                              format,
                              ...(from === '' ? {} : { from }),
                              ...(to === '' ? {} : { to }),
                            }),
                          'purch.rfq.downloaded',
                        )
                      }
                    />
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </Page>
  );
}
