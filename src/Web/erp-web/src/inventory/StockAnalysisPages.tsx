import { useState } from 'react';
import { useOutletContext } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, problemMessage, unwrap, withShownRows } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { formatDate } from '../format/date';
import { t, type TextKey } from '../i18n';
import { WarehouseSelect } from './LotPickers';
import { DateField, monthStartOf, ReportHead, today } from './StockBalancePages';
import {
  downloadCsv,
  num,
  reportKeys,
  toCsv,
  useBelowMin,
  useDepreciationProposals,
  useReconciliation,
  useRotation,
  useStockAging,
  type DepreciationProposal,
  type StockReconciliationLine,
} from './stockReportsApi';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { useDocumentAction, useServerAction } from '../components/useServerAction';

const reconciliationKey = ['inventory', 'reports', 'reconciliation'] as const;

const runKindLabel = (kind: number): TextKey =>
  (({ 1: 'inv.sr.run.1', 2: 'inv.sr.run.2', 3: 'inv.sr.run.3' }) as Record<number, TextKey>)[kind] ?? 'inv.sr.run.3';

/** Concordanta stoc–contabilitate (S7 3.3): ultima rulare, diferentele cu cauzele, explicarea si rularea la cerere. */
export function StockReconciliationPage() {
  const user = useOutletContext<CurrentUser>();
  const canExplain = user.permissions.includes('Inv.Reconciliation.Explain');
  const [atDate, setAtDate] = useState<string | undefined>();
  const [runDate, setRunDate] = useState(today());
  const [explaining, setExplaining] = useState<StockReconciliationLine | undefined>();
  const [reason, setReason] = useState('');
  const [document, setDocument] = useState('');
  const explanation = useServerAction(reconciliationKey);
  // Rularea noua aduce alte randuri, deci explicatia inceputa se pierde: intreaba intai.
  const rerun = useDocumentAction(reconciliationKey);
  const report = useReconciliation(atDate);
  const r = report.data ?? undefined;
  // Randul poate iesi din raport la o recitire (jobul zilnic a rulat din nou): explicatia lui nu mai e pe ecran, deci nu mai e pazita.
  const isExplaining = r?.lines.some((l) => l.id === explaining?.id) === true;
  const guard = useDraftGuard(isExplaining ? [reason, document] : ['', '']);

  /** Explicatia randului `line` incepe goala; fara el, formularul se inchide si nu lasa nimic scris in urma. */
  const startExplaining = (line?: StockReconciliationLine) => {
    setExplaining(line);
    setReason('');
    setDocument('');
  };
  const run = () => {
    explanation.setError(undefined);
    return rerun.run(
      async () => unwrap(await api.POST('/api/inventory/reconciliation/run', { body: { atDate: runDate, runKind: 3 } })),
      'inv.sr.recRan',
      () => {
        startExplaining();
        guard.markClean();
        setAtDate(runDate);
      },
    );
  };
  const explain = (line: StockReconciliationLine) => {
    rerun.setError(undefined);
    return explanation.run(
      async () =>
        unwrap(
          await api.POST('/api/inventory/reconciliation/lines/{id}/explain', {
            params: { path: { id: line.id } },
            body: { lineId: line.id, reason, document: document.trim() === '' ? null : document, rowVersion: line.rowVersion },
          }),
        ),
      'inv.sr.recExplained',
      () => {
        startExplaining();
        guard.markClean();
      },
    );
  };
  const exportCsv =
    r == null
      ? undefined
      : () =>
          downloadCsv(
            `concordanta-${r.atDate}.csv`,
            toCsv(
              [
                t('inv.col.warehouse'),
                t('inv.sr.accounts'),
                t('inv.sr.stockValue'),
                t('inv.sr.ledgerValue'),
                t('inv.sr.difference'),
                t('inv.sr.causes'),
                t('inv.sr.explanation'),
              ],
              r.lines.map((l) => [l.warehouseCode, l.accounts, l.stockValue, l.ledgerValue, l.difference, l.causes.join(' | '), l.explanationReason]),
            ),
          );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockReconciliation" subtitle="inv.sr.recSubtitle" onExport={exportCsv}>
        {canExplain && (
          <>
            <DateField label="inv.sr.atDate" value={runDate} onChange={setRunDate} />
            <button type="button" className="btn primary" onClick={() => void run()}>
              {t('inv.sr.recRun')}
            </button>
          </>
        )}
      </ReportHead>
      <ErrorBanner message={rerun.error ?? explanation.error} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <DateField
              label="inv.sr.recDate"
              value={atDate ?? ''}
              onChange={(v) =>
                unsavedChanges.whenDiscarded(() => {
                  startExplaining();
                  setAtDate(v === '' ? undefined : v);
                }, 'form')
              }
            />
            {r != null && (
              <>
                <span className="pill">{`${formatDate(new Date(r.atDate))} · ${t(runKindLabel(r.runKind))}`}</span>
                <span className={r.isBalanced ? 'pill ok' : 'pill warn'}>{t(r.isBalanced ? 'inv.sr.balanced' : 'inv.sr.unbalanced')}</span>
                <span className="muted small">{`${t('inv.sr.stockValue')}: ${num(r.stockTotal, 2)} · ${t('inv.sr.ledgerValue')}: ${num(r.ledgerTotal, 2)}`}</span>
              </>
            )}
          </div>
          {report.isError && <LoadError message={report.error.message} onRetry={() => void report.refetch()} />}
          {r === null && !report.isFetching && <p className="muted">{t('inv.sr.recNone')}</p>}
          {r != null && (
            <table className="inline-table report-table">
              <thead>
                <tr>
                  <th scope="col">{t('inv.col.warehouse')}</th>
                  <th scope="col">{t('inv.sr.accounts')}</th>
                  <th scope="col" className="num">
                    {t('inv.sr.stockValue')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.ledgerValue')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.difference')}
                  </th>
                  <th scope="col">{t('inv.sr.causes')}</th>
                  <th scope="col">{t('inv.sr.explanation')}</th>
                </tr>
              </thead>
              <tbody>
                {r.lines.map((l) => (
                  <tr key={l.id}>
                    <td>{`${l.warehouseCode} · ${l.warehouseName}`}</td>
                    <td>{l.accounts ?? '—'}</td>
                    <td className="num">{num(l.stockValue, 2)}</td>
                    <td className="num">{num(l.ledgerValue, 2)}</td>
                    <td className="num">
                      {Number(l.difference) === 0 ? (
                        <span className="pill ok">0</span>
                      ) : (
                        <span className={l.isExplained ? 'pill' : 'pill warn'}>{num(l.difference, 2)}</span>
                      )}
                    </td>
                    <td>
                      {l.causes.length === 0 ? (
                        '—'
                      ) : (
                        <ul className="plain">
                          {l.causes.map((c) => (
                            <li key={c} className="small">
                              {c}
                            </li>
                          ))}
                        </ul>
                      )}
                    </td>
                    <td>
                      {l.isExplained ? (
                        <span className="small">{`${l.explanationReason ?? ''}${l.explanationDocument == null ? '' : ` · ${l.explanationDocument}`} · ${l.explainedByName ?? ''}`}</span>
                      ) : Number(l.difference) !== 0 && canExplain && explaining?.id !== l.id ? (
                        <button
                          type="button"
                          className="btn ghost"
                          disabled={report.isPlaceholderData}
                          onClick={() => unsavedChanges.whenDiscarded(() => startExplaining(l), 'form')}
                        >
                          {t('inv.sr.recExplain')}
                        </button>
                      ) : null}
                      {explaining?.id === l.id && (
                        <span className="picker">
                          <input
                            className="cell-input"
                            aria-label={t('inv.sr.reason')}
                            placeholder={t('inv.sr.reason')}
                            value={reason}
                            onChange={(e) => setReason(e.target.value)}
                          />
                          <input
                            className="cell-input"
                            aria-label={t('inv.sr.document')}
                            placeholder={t('inv.sr.document')}
                            value={document}
                            onChange={(e) => setDocument(e.target.value)}
                          />
                          <button type="button" className="btn primary" disabled={reason.trim() === ''} onClick={() => void explain(explaining)}>
                            {t('common.save')}
                          </button>
                          <button type="button" className="btn ghost" onClick={() => startExplaining()}>
                            {t('inv.sr.cancel')}
                          </button>
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('inv.sr.recHint')}</p>
        </div>
      </section>
    </div>
  );
}

const proposalStatus = (s: number): TextKey =>
  (({ 1: 'inv.sr.prop.1', 2: 'inv.sr.prop.2', 3: 'inv.sr.prop.3' }) as Record<number, TextKey>)[s] ?? 'inv.sr.prop.1';

/** Vechimea stocului (S7 3.4; macheta s7-02): intervalele, articolele fara miscare, propunerea de depreciere si aprobarea ei. */
export function StockAgingPage() {
  const exclusive = useExclusive();
  const user = useOutletContext<CurrentUser>();
  const canValue = user.permissions.includes('Inv.Report.ViewValue');
  const canApprove = user.permissions.includes('Inv.Depreciation.Approve');
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [idleOnly, setIdleOnly] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const [open, setOpen] = useState<DepreciationProposal | undefined>();
  const aging = useStockAging(warehouse, idleOnly);
  const proposals = useDepreciationProposals(canValue);
  const a = aging.data;
  const hasValues = (a?.rows ?? []).some((r) => r.value != null);

  const act = exclusive(async (call: () => Promise<DepreciationProposal>, message: TextKey) => {
    setError(undefined);
    try {
      const result = await call();
      await queryClient.invalidateQueries({ queryKey: reportKeys.proposals });
      setOpen(result);
      notify(t(message));
    } catch (e) {
      setError(problemMessage(e));
    }
  });
  const propose = (warehouseId: number) =>
    act(async () => unwrap(await api.POST('/api/inventory/depreciation-proposals', { body: { warehouseId } })), 'inv.sr.propCreated');
  const decide = (p: DepreciationProposal, approve: boolean) =>
    act(
      async () =>
        unwrap(
          approve
            ? await api.POST('/api/inventory/depreciation-proposals/{id}/approve', {
                params: { path: { id: p.id } },
                body: { id: p.id, rowVersion: p.rowVersion },
              })
            : await api.POST('/api/inventory/depreciation-proposals/{id}/cancel', {
                params: { path: { id: p.id } },
                body: { id: p.id, rowVersion: p.rowVersion },
              }),
        ),
      approve ? 'inv.sr.propApproved' : 'inv.sr.propCancelled',
    );
  const show = async (id: number) => {
    try {
      setOpen(unwrap(await api.GET('/api/inventory/depreciation-proposals/{id}', { params: { path: { id } } })));
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e));
    }
  };
  const exportCsv =
    a === undefined
      ? undefined
      : () =>
          downloadCsv(
            'vechimea-stocului.csv',
            toCsv(
              [
                t('inv.col.warehouse'),
                t('inv.sr.sku'),
                t('inv.sr.lot'),
                t('inv.sr.qty'),
                t('inv.sr.value'),
                ...a.buckets.map((b) => bucketLabel(b.fromDays, b.toDays)),
                t('inv.sr.lastIssue'),
                t('inv.sr.noMovement'),
                t('inv.sr.proposed'),
              ],
              a.rows.map((r) => [
                r.warehouseCode,
                r.variantCode,
                r.lotCode,
                r.qty,
                r.value,
                ...a.buckets.map((b) => {
                  const x = r.buckets.find((y) => y.fromDays === b.fromDays);
                  return x === undefined ? '' : (x.value ?? x.qty);
                }),
                r.lastIssueDate,
                r.isNoMovement ? t('common.yes') : '',
                r.proposedDepreciation,
              ]),
            ),
          );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockAging" subtitle="inv.sr.agingSubtitle" onExport={exportCsv}>
        {canValue && (
          <button
            type="button"
            className="btn primary"
            disabled={warehouse === undefined}
            title={warehouse === undefined ? t('inv.sr.propChoose') : undefined}
            onClick={() => {
              if (warehouse !== undefined) void propose(warehouse);
            }}
          >
            {t('inv.sr.propCreate')}
          </button>
        )}
      </ReportHead>
      <ErrorBanner message={error} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
            <label className="check">
              <input type="checkbox" checked={idleOnly} onChange={(e) => setIdleOnly(e.target.checked)} />
              {t('inv.sr.idleOnly')}
            </label>
            {a !== undefined && <span className="muted small">{t('inv.sr.agingAt', { date: formatDate(new Date(a.atDate)), days: a.noMovementDays })}</span>}
          </div>
          {aging.isError && <LoadError message={aging.error.message} onRetry={() => void aging.refetch()} />}
          {a !== undefined && a.rows.length === 0 && !aging.isFetching && <p className="muted">{t('inv.sr.empty')}</p>}
          {a !== undefined && a.rows.length > 0 && (
            <table className="inline-table report-table">
              <thead>
                <tr>
                  <th scope="col">{t('inv.col.warehouse')}</th>
                  <th scope="col">{t('inv.sr.sku')}</th>
                  <th scope="col" className="num">
                    {t('inv.sr.qty')}
                  </th>
                  {hasValues && (
                    <th scope="col" className="num">
                      {t('inv.sr.value')}
                    </th>
                  )}
                  {a.buckets.map((b) => (
                    <th key={b.fromDays} scope="col" className="num">
                      {bucketLabel(b.fromDays, b.toDays)}
                    </th>
                  ))}
                  <th scope="col">{t('inv.sr.lastIssue')}</th>
                  {hasValues && (
                    <th scope="col" className="num">
                      {t('inv.sr.proposed')}
                    </th>
                  )}
                </tr>
              </thead>
              <tbody>
                {a.rows.map((r) => (
                  <tr key={`${r.warehouseId}-${r.itemVariantId}-${r.lotId ?? 0}`}>
                    <td>{r.warehouseCode}</td>
                    <td>
                      {`${r.variantCode} · ${r.variantName}`}
                      {r.lotCode == null ? '' : ` · ${r.lotCode}`}
                      {r.isNoMovement && (
                        <>
                          {' '}
                          <span className="pill warn">{t('inv.sr.noMovement')}</span>
                        </>
                      )}
                    </td>
                    <td className="num">{`${num(r.qty)} ${r.baseUomCode ?? ''}`}</td>
                    {hasValues && <td className="num">{num(r.value, 2)}</td>}
                    {a.buckets.map((b) => {
                      const x = r.buckets.find((y) => y.fromDays === b.fromDays);
                      return (
                        <td key={b.fromDays} className="num">
                          {x === undefined ? '' : hasValues ? num(x.value, 2) : num(x.qty)}
                        </td>
                      );
                    })}
                    <td>{r.lastIssueDate == null ? '—' : formatDate(new Date(r.lastIssueDate))}</td>
                    {hasValues && <td className="num">{Number(r.proposedDepreciation ?? 0) === 0 ? '' : num(r.proposedDepreciation, 2)}</td>}
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </section>
      {canValue && (
        <section className="card">
          <div className="node-form">
            <h2 className="form-title">{t('inv.sr.proposals')}</h2>
            {proposals.isError && proposals.data === undefined && <LoadError message={proposals.error.message} onRetry={() => void proposals.refetch()} />}
            {proposals.data?.length === 0 && <p className="muted">{t('inv.sr.propNone')}</p>}
            <table className="inline-table">
              <tbody>
                {(proposals.data ?? []).map((p) => (
                  <tr key={p.id}>
                    <td>
                      <button type="button" className="btn ghost" onClick={() => void show(p.id)}>
                        {p.number}
                      </button>
                    </td>
                    <td>{`${p.warehouseCode} · ${p.warehouseName}`}</td>
                    <td>{formatDate(new Date(p.atDate))}</td>
                    <td className="num">{num(p.totalDepreciation, 2)}</td>
                    <td>
                      <span className={p.status === 2 ? 'pill ok' : p.status === 3 ? 'pill' : 'pill warn'}>{t(proposalStatus(p.status))}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {open !== undefined && (
              <div className="card">
                <h3>{`${open.number} · ${open.warehouseCode} · ${t(proposalStatus(open.status))}`}</h3>
                <table className="inline-table">
                  <thead>
                    <tr>
                      <th scope="col">{t('inv.sr.sku')}</th>
                      <th scope="col">{t('inv.sr.reason')}</th>
                      <th scope="col" className="num">
                        {t('inv.sr.qty')}
                      </th>
                      <th scope="col" className="num">
                        {t('inv.sr.value')}
                      </th>
                      <th scope="col" className="num">
                        %
                      </th>
                      <th scope="col" className="num">
                        {t('inv.sr.proposed')}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {open.lines.map((l) => (
                      <tr key={l.id}>
                        <td>
                          {`${l.variantCode} · ${l.variantName}`}
                          {l.lotCode == null ? '' : ` · ${l.lotCode}`}
                        </td>
                        <td>{l.reason}</td>
                        <td className="num">{num(l.qty)}</td>
                        <td className="num">{num(l.value, 2)}</td>
                        <td className="num">{num(l.percent)}</td>
                        <td className="num">{num(l.amount, 2)}</td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot>
                    <tr>
                      <th scope="row" colSpan={5}>
                        {t('inv.sr.total')}
                      </th>
                      <td className="num strong">{num(open.totalDepreciation, 2)}</td>
                    </tr>
                  </tfoot>
                </table>
                {open.status === 1 && canApprove && (
                  <div className="actions">
                    <button type="button" className="btn ghost" onClick={() => void decide(open, false)}>
                      {t('inv.sr.propCancel')}
                    </button>
                    <button type="button" className="btn primary" onClick={() => void decide(open, true)}>
                      {t('inv.sr.propApprove')}
                    </button>
                  </div>
                )}
                {open.status === 1 && !canApprove && <p className="muted small">{t('inv.sr.propNeedsApproval')}</p>}
              </div>
            )}
          </div>
        </section>
      )}
    </div>
  );
}

export const bucketLabel = (from: number, to: number | null | undefined) =>
  to == null ? `> ${from - 1} ${t('inv.sr.days')}` : `${from}–${to} ${t('inv.sr.days')}`;

/** Stocul sub minim (S7 3.5): disponibilul proiectat pe orizont, cantitatea propusa pana la maxim, trimiterea la Achizitii. */
export function StockBelowMinPage() {
  const { error, run } = useServerAction();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [days, setDays] = useState('14');
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  const rows = useBelowMin(warehouse, Number(days));
  const data = rows.data ?? [];
  const key = (r: (typeof data)[number]) => `${r.warehouseId}-${r.itemVariantId}`;
  // Un rand iesit din raport la o recitire nu mai e bifat: nici numarul de pe buton, nici garda nu il mai socotesc.
  const chosen = data.filter((r) => selected.has(key(r)));
  const guard = useDraftGuard(new Set(chosen.map(key)));
  const lines = chosen.map((r) => ({ warehouseId: r.warehouseId, itemVariantId: r.itemVariantId, qty: r.proposedQty, neededDate: r.neededDate }));

  const send = () =>
    run(
      () =>
        withShownRows(
          async () => unwrap(await api.POST('/api/inventory/replenishment-proposals', { body: { lines } })),
          chosen,
          (r) => `${r.variantCode}, ${r.warehouseCode}`,
        ),
      (count) => t('inv.sr.replenishSent', { count }),
      () => {
        setSelected(new Set());
        guard.markClean();
      },
    );
  /** Alt filtru aduce alte randuri, deci bifele se pierd: intreaba intai. */
  const filter = (apply: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      setSelected(new Set());
      apply();
    }, 'form');
  const exportCsv = () =>
    downloadCsv(
      'stoc-sub-minim.csv',
      toCsv(
        [
          t('inv.col.warehouse'),
          t('inv.sr.sku'),
          t('inv.sr.onHand'),
          t('inv.sr.available'),
          t('inv.sr.lowest'),
          t('inv.sr.min'),
          t('inv.sr.max'),
          t('inv.sr.proposedQty'),
          t('inv.sr.needed'),
        ],
        data.map((r) => [r.warehouseCode, r.variantCode, r.onHand, r.available, r.lowestProjected, r.minQty, r.maxQty, r.proposedQty, r.neededDate]),
      ),
    );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockBelowMin" subtitle="inv.sr.belowMinSubtitle" onExport={exportCsv}>
        <button type="button" className="btn primary" disabled={chosen.length === 0} onClick={() => void send()}>
          {t('inv.sr.replenishSend', { count: chosen.length })}
        </button>
      </ReportHead>
      <ErrorBanner message={error} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <WarehouseSelect value={warehouse} onChange={(id) => filter(() => setWarehouse(id))} />
            <label className="picker">
              <span className="muted small">{t('inv.sr.horizon')}</span>
              <input
                className="cell-input num"
                inputMode="numeric"
                value={days}
                onChange={(e) => {
                  const next = e.target.value;
                  filter(() => setDays(next));
                }}
              />
            </label>
          </div>
          {rows.isError && <LoadError message={rows.error.message} onRetry={() => void rows.refetch()} />}
          {data.length === 0 && !rows.isFetching && !rows.isError && <p className="muted">{t('inv.sr.belowMinNone')}</p>}
          {data.length > 0 && (
            <table className="inline-table report-table">
              <thead>
                <tr>
                  <th scope="col">
                    <input
                      type="checkbox"
                      aria-label={t('inv.sr.selectAll')}
                      checked={chosen.length === data.length}
                      disabled={rows.isPlaceholderData}
                      onChange={(e) => setSelected(e.target.checked ? new Set(data.map(key)) : new Set())}
                    />
                  </th>
                  <th scope="col">{t('inv.col.warehouse')}</th>
                  <th scope="col">{t('inv.sr.sku')}</th>
                  <th scope="col" className="num">
                    {t('inv.sr.onHand')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.available')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.lowest')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.min')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.max')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.proposedQty')}
                  </th>
                  <th scope="col">{t('inv.sr.needed')}</th>
                </tr>
              </thead>
              <tbody>
                {data.map((r) => (
                  <tr key={key(r)}>
                    <td>
                      <input
                        type="checkbox"
                        aria-label={r.variantCode}
                        checked={selected.has(key(r))}
                        disabled={rows.isPlaceholderData}
                        onChange={(e) => {
                          const next = new Set(selected);
                          if (e.target.checked) next.add(key(r));
                          else next.delete(key(r));
                          setSelected(next);
                        }}
                      />
                    </td>
                    <td>{r.warehouseCode}</td>
                    <td>{`${r.variantCode} · ${r.variantName}`}</td>
                    <td className="num">{num(r.onHand)}</td>
                    <td className="num">{num(r.available)}</td>
                    <td className="num">
                      <span className="pill warn">{num(r.lowestProjected)}</span>
                    </td>
                    <td className="num">{num(r.minQty)}</td>
                    <td className="num">{num(r.maxQty)}</td>
                    <td className="num strong">{`${num(r.proposedQty)} ${r.baseUomCode ?? ''}`}</td>
                    <td>{formatDate(new Date(r.neededDate))}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('inv.sr.belowMinHint')}</p>
        </div>
      </section>
    </div>
  );
}

/** Rotatia stocului (S7 3.1): pe SKU, grupa sau gestiune, stocul mediu, consumul, rotatiile si zilele de stoc. */
export function StockRotationPage() {
  const [from, setFrom] = useState(monthStartOf(today()));
  const [to, setTo] = useState(today());
  const [groupBy, setGroupBy] = useState(1);
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const rows = useRotation(from, to, groupBy, warehouse);
  const data = rows.data ?? [];
  const exportCsv = () =>
    downloadCsv(
      `rotatia-stocului-${from}-${to}.csv`,
      toCsv(
        [
          t('inv.sr.code'),
          t('inv.sr.name'),
          t('inv.sr.avgQty'),
          t('inv.sr.consumedQty'),
          t('inv.sr.openingValue'),
          t('inv.sr.closingValue'),
          t('inv.sr.avgValue'),
          t('inv.sr.consumedValue'),
          t('inv.sr.rotations'),
          t('inv.sr.daysOfStock'),
        ],
        data.map((r) => [
          r.code,
          r.name,
          r.averageQty,
          r.consumedQty,
          r.openingValue,
          r.closingValue,
          r.averageValue,
          r.consumedValue,
          r.rotations,
          r.daysOfStock,
        ]),
      ),
    );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockRotation" subtitle="inv.sr.rotationSubtitle" onExport={exportCsv} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <DateField label="inv.rep.from" value={from} onChange={setFrom} />
            <DateField label="inv.rep.to" value={to} onChange={setTo} />
            <select className="chip" aria-label={t('inv.sr.groupBy')} value={groupBy} onChange={(e) => setGroupBy(Number(e.target.value))}>
              <option value={1}>{t('inv.sr.group.1')}</option>
              <option value={2}>{t('inv.sr.group.2')}</option>
              <option value={3}>{t('inv.sr.group.3')}</option>
            </select>
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
          </div>
          {from > to && <p role="alert">{t('inv.sr.badInterval')}</p>}
          {rows.isError && <LoadError message={rows.error.message} onRetry={() => void rows.refetch()} />}
          {data.length === 0 && !rows.isFetching && !rows.isError && <p className="muted">{t('inv.sr.empty')}</p>}
          {data.length > 0 && (
            <table className="inline-table report-table">
              <thead>
                <tr>
                  <th scope="col">{t(groupBy === 3 ? 'inv.col.warehouse' : groupBy === 2 ? 'inv.sr.group.2' : 'inv.sr.sku')}</th>
                  {groupBy === 1 && (
                    <th scope="col" className="num">
                      {t('inv.sr.avgQty')}
                    </th>
                  )}
                  {groupBy === 1 && (
                    <th scope="col" className="num">
                      {t('inv.sr.consumedQty')}
                    </th>
                  )}
                  <th scope="col" className="num">
                    {t('inv.sr.avgValue')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.consumedValue')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.rotations')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.sr.daysOfStock')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.map((r) => (
                  <tr key={`${r.id ?? 0}-${r.code}`}>
                    <td>{`${r.code} · ${r.name}`}</td>
                    {groupBy === 1 && <td className="num">{`${num(r.averageQty)} ${r.baseUomCode ?? ''}`}</td>}
                    {groupBy === 1 && <td className="num">{num(r.consumedQty)}</td>}
                    <td className="num">{num(r.averageValue, 2)}</td>
                    <td className="num">{num(r.consumedValue, 2)}</td>
                    <td className="num">{num(r.rotations)}</td>
                    <td className="num">{r.daysOfStock == null ? <span className="pill warn">{t('inv.sr.noConsumption')}</span> : num(r.daysOfStock)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('inv.sr.rotationHint')}</p>
        </div>
      </section>
    </div>
  );
}
