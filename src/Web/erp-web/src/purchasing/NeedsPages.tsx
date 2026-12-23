import { useState, useRef } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { downloadFile, fileToBase64 } from '../api/download';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { decimalOrNull, subtractDecimals } from '../format/money';
import { t, type TextKey } from '../i18n';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { isoToRo } from '../partners/partnerModel';
import { moneyText, orderKeys } from './ordersApi';
import { priceKeys, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import {
  NEED_ACTION_LABEL,
  NEED_ORIGIN_LABEL,
  NEED_STATUS_LABEL,
  QUOTE_STATUS_LABEL,
  REQUEST_STATUS_LABEL,
  RFQ_STATUS_LABEL,
  RFQ_SUPPLIER_LABEL,
  RequestStatus,
  RfqStatus,
  STATUS_PILL,
  currentSelection,
  needsApi,
  needsKeys,
  pick,
  useRequestValue,
  useApprovalRules,
  useApproverOptions,
  useComparison,
  useNeed,
  useNeeds,
  useQuotation,
  useQuotations,
  useRequest,
  useRequests,
  useRfq,
  useRfqs,
  type AwardInput,
  type ApprovalRuleInput,
  type NeedLine,
} from './needsApi';
import { APPROVER_KINDS, newRule, ruleProblems } from './needsForms';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';

/** Rulează o acțiune cu starea comună: ocupat, eroare, notificare și reîmprospătarea datelor A2 și ale comenzilor. */
function useAction() {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const run = async <T,>(work: () => Promise<T>, done: string, after?: (result: T) => void) => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      const result = await work();
      await queryClient.invalidateQueries({ queryKey: needsKeys.all });
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
      notify(done);
      after?.(result);
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };
  return { error, busy, run };
}

const Pill = ({ status, labels }: { readonly status: number; readonly labels: Record<number, Parameters<typeof t>[0]> }) => (
  <span className={STATUS_PILL[status] ?? 'pill'}>{labels[status] === undefined ? String(status) : t(labels[status])}</span>
);

function Loading({ error }: { readonly error: unknown }) {
  return (
    <div className="page">
      <p className="muted" role="status">
        {error === null || error === undefined ? t('app.loading') : problemText(error)}
      </p>
    </div>
  );
}

const validId = (id: string | undefined) => {
  const n = Number(id);
  return Number.isInteger(n) && n > 0 ? n : undefined;
};

// ---------- Referate (a2-01) ----------

/** Lista referatelor: ale mele sau toate (cu Purch.Request.ViewAll). */
export function PurchaseRequestsPage() {
  const permissions = useCurrentUser().data?.permissions ?? [];
  const [onlyMine, setOnlyMine] = useState(true);
  const list = useRequests(onlyMine);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.purchaseRequests')}
      </div>
      <div className="head">
        <h1>{t('menu.purchaseRequests')}</h1>
        {permissions.includes('Purch.Request.Create') && (
          <Link className="btn primary" to="/achizitii/referate/nou">
            {t('purch.form.newRequest')}
          </Link>
        )}
        {permissions.includes('Purch.Request.ViewAll') && (
          <label className="chip">
            <input type="checkbox" checked={!onlyMine} onChange={(e) => setOnlyMine(!e.target.checked)} /> {t('purch.req.all')}
          </label>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.req.number')}</th>
              <th>{t('purch.req.date')}</th>
              <th>{t('purch.req.requester')}</th>
              <th>{t('purch.req.neededBy')}</th>
              <th className="num">{t('purch.req.value')}</th>
              <th>{t('purch.req.level')}</th>
              <th>{t('purch.req.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/referate/${r.id}`}>{r.number ?? t('purch.req.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{r.requesterName}</td>
                <td>{isoToRo(r.neededBy)}</td>
                <td className="num">{moneyText(r.estimatedValueRon)}</td>
                <td>{r.requiredLevel === 0 ? '—' : `${String(r.currentLevel)} / ${String(r.requiredLevel)}`}</td>
                <td>
                  <Pill status={r.status} labels={REQUEST_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={7} className="muted">
                  {t('purch.req.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a2-01: fișa referatului cu panoul de aprobare (micșorarea sau respingerea liniilor, returnarea, respingerea). */
export function PurchaseRequestPage() {
  const requestId = validId(useParams().id);
  const detail = useRequest(requestId);
  const user = useCurrentUser().data;
  const { error, busy, run } = useAction();
  const [comment, setComment] = useState('');
  const [changes, setChanges] = useState<Record<number, { approvedQty?: number; reject?: boolean }>>({});
  const changed = (detail.data?.lines ?? []).map((l) => ({
    ...l,
    approvedQty: decimalOrNull(changes[l.id]?.approvedQty) ?? l.approvedQty,
    lineStatus: changes[l.id]?.reject === true ? 2 : l.lineStatus,
  }));
  const isChanged = Object.keys(changes).length > 0;
  const valueAfter = useRequestValue(isChanged ? changed : null);
  if (detail.data === undefined) return <Loading error={detail.error} />;
  const { header: h, approvals } = detail.data;
  const mine = user?.userId === h.requesterUserId;
  const canClose = h.status === RequestStatus.approved && (user?.permissions.includes('Purch.Need.Manage') ?? false);
  const closeLine = (lineId: number) => {
    const reason = window.prompt(t('purch.req.closeReason'));
    if (reason !== null && reason.trim() !== '') void run(() => needsApi.closeRequestLine(h.id, lineId, reason.trim()), t('purch.req.lineClosed'));
  };
  const lineChanges = Object.entries(changes).map(([id, c]) => ({
    lineId: Number(id),
    approvedQty: decimalOrNull(c.approvedQty),
    reject: c.reject === true,
    reason: c.reject === true ? (comment === '' ? t('purch.req.rejectedLine') : comment) : null,
  }));
  const decide = (decision: number, done: string) =>
    run(
      () => needsApi.decideRequest(h.id, decision, comment === '' ? null : comment, decision === 1 && lineChanges.length > 0 ? lineChanges : null),
      done,
      () => setChanges({}),
    );
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/referate">{t('menu.purchaseRequests')}</Link> › {h.number ?? t('purch.req.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.req.heading', { number: h.number ?? t('purch.req.draft') })}</h1>
          <div className="sub2">
            {h.requesterName} · {t('purch.req.neededBy')} {isoToRo(h.neededBy)} <Pill status={h.status} labels={REQUEST_STATUS_LABEL} />
          </div>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.value')}</span>
            <span className="kpi-value">{moneyText(h.estimatedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.valueAfter')}</span>
            <span className="kpi-value">{valueAfter === null ? '—' : moneyText(valueAfter ?? h.estimatedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.level')}</span>
            <span className="kpi-value">{h.requiredLevel === 0 ? '—' : `${String(h.currentLevel)} / ${String(h.requiredLevel)}`}</span>
          </div>
        </div>
        {h.justification !== null && h.justification !== undefined && <p className="muted small">{h.justification}</p>}
        <div className="actions">
          {h.status === RequestStatus.draft && mine && (
            <Link className="btn" to={`/achizitii/referate/${String(h.id)}/modifica`}>
              {t('purch.form.edit')}
            </Link>
          )}
          {h.status === RequestStatus.draft && mine && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => needsApi.submitRequest(h.id), t('purch.req.submitted'))}
            >
              {t('purch.req.act.submit')}
            </button>
          )}
          {h.status === RequestStatus.pending && mine && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(() => needsApi.withdrawRequest(h.id), t('purch.req.withdrawn'))}>
              {t('purch.req.act.withdraw')}
            </button>
          )}
          {h.status === RequestStatus.draft && mine && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() => void run(() => needsApi.cancelRequest(h.id, comment === '' ? t('purch.req.cancelled') : comment), t('purch.req.cancelled'))}
            >
              {t('purch.req.act.cancel')}
            </button>
          )}
        </div>
      </section>
      <section className="card">
        <h2>{t('purch.req.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.req.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.req.qty')}</th>
              <th className="num">{t('purch.req.approved')}</th>
              <th className="num">{t('purch.req.price')}</th>
              <th>{t('purch.req.priceSource')}</th>
              <th>{t('purch.req.lineStatus')}</th>
              {canClose && <th />}
            </tr>
          </thead>
          <tbody>
            {changed.map((l) => (
              <tr key={l.id} className={l.lineStatus === 2 ? 'muted' : undefined}>
                <td>{l.lineNumber}</td>
                <td>{l.variantCode === null || l.variantCode === undefined ? l.description : `${l.variantCode} · ${l.variantName ?? ''}`}</td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td className="num">
                  {h.status === RequestStatus.pending && !mine ? (
                    <input
                      type="number"
                      className="num"
                      min={0}
                      max={l.qty}
                      step="any"
                      aria-label={t('purch.req.approved')}
                      value={l.approvedQty ?? l.qty}
                      onChange={(e) => setChanges({ ...changes, [l.id]: { ...changes[l.id], approvedQty: Number(e.target.value) } })}
                    />
                  ) : (
                    qtyText(l.approvedQty ?? l.qty)
                  )}
                </td>
                <td className="num">{moneyText(l.estimatedUnitPrice)}</td>
                <td>{t(`purch.req.source.${String(l.estimatedPriceSource)}` as Parameters<typeof t>[0])}</td>
                <td>
                  {h.status === RequestStatus.pending && !mine ? (
                    <label>
                      <input
                        type="checkbox"
                        checked={changes[l.id]?.reject === true}
                        onChange={(e) => setChanges({ ...changes, [l.id]: { ...changes[l.id], reject: e.target.checked } })}
                      />{' '}
                      {t('purch.req.reject')}
                    </label>
                  ) : l.lineStatus === 2 ? (
                    `${t('purch.req.rejectedLine')}: ${l.rejectReason ?? ''}`
                  ) : (
                    t('purch.req.activeLine')
                  )}
                </td>
                {canClose && (
                  <td>
                    {l.lineStatus === 1 && (
                      <button type="button" className="btn small" disabled={busy} onClick={() => closeLine(l.id)}>
                        {t('purch.req.act.closeLine')}
                      </button>
                    )}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {h.status === RequestStatus.pending && !mine && (
        <section className="card">
          <h2>{t('purch.req.decision')}</h2>
          <label className="field">
            <span>{t('purch.req.comment')}</span>
            <textarea value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy} onClick={() => void decide(1, t('purch.req.approvedDone'))}>
              {t('purch.req.act.approve')}
            </button>
            <button type="button" className="btn" disabled={busy || comment === ''} onClick={() => void decide(2, t('purch.req.returnedDone'))}>
              {t('purch.req.act.return')}
            </button>
            <button type="button" className="btn danger" disabled={busy || comment === ''} onClick={() => void decide(3, t('purch.req.rejectedDone'))}>
              {t('purch.req.act.reject')}
            </button>
          </div>
        </section>
      )}
      <section className="card">
        <h2>{t('purch.req.history')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.req.level')}</th>
              <th>{t('purch.req.approver')}</th>
              <th>{t('purch.req.decision')}</th>
              <th>{t('purch.req.when')}</th>
              <th>{t('purch.req.comment')}</th>
            </tr>
          </thead>
          <tbody>
            {approvals.map((a) => (
              <tr key={a.id}>
                <td>{a.level}</td>
                <td>{a.userName}</td>
                <td>{t(`purch.req.decision.${String(a.decision)}` as Parameters<typeof t>[0])}</td>
                <td>{new Date(a.decidedAt).toLocaleString('ro-RO')}</td>
                <td>{a.comment}</td>
              </tr>
            ))}
            {approvals.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.req.noHistory')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

// ---------- Necesar (a2-02) ----------

/** Lista necesarelor și calculul unui necesar nou pe o gestiune. */
export function PurchaseNeedsPage() {
  const list = useNeeds();
  const navigate = useNavigate();
  const { error, busy, run } = useAction();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.purchaseNeeds')}
      </div>
      <div className="head">
        <h1>{t('menu.purchaseNeeds')}</h1>
        <div className="actions">
          <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
          <button
            type="button"
            className="btn primary"
            disabled={busy || warehouse === undefined}
            onClick={() =>
              void run(
                () => needsApi.calculateNeed([warehouse ?? 0]),
                t('purch.need.calculated'),
                (id) => void navigate(`/achizitii/necesar/${String(id)}`),
              )
            }
          >
            {t('purch.need.act.calculate')}
          </button>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.need.number')}</th>
              <th>{t('purch.need.date')}</th>
              <th>{t('purch.need.horizon')}</th>
              <th className="num">{t('purch.need.lines')}</th>
              <th className="num">{t('purch.need.value')}</th>
              <th>{t('purch.need.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/necesar/${r.id}`}>{r.number ?? t('purch.need.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{isoToRo(r.horizonDate)}</td>
                <td className="num">{r.lineCount}</td>
                <td className="num">{moneyText(r.estimatedValue)}</td>
                <td>
                  <Pill status={r.status} labels={NEED_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={6} className="muted">
                  {t('purch.need.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a2-02: necesarul cu liniile pe origini, instantaneul calculului și acțiunea fiecărei linii; validarea, comenzile CF-NC și cererile CO-NC. */
export function PurchaseNeedPage() {
  const needId = validId(useParams().id);
  const detail = useNeed(needId);
  const { error, busy, run } = useAction();
  const [selected, setSelected] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  if (detail.data === undefined) return <Loading error={detail.error} />;
  const { header: h, lines } = detail.data;
  const draft = h.status === 1;
  const line = lines.find((l) => l.id === selected);
  const save = (l: NeedLine, changes: Parameters<typeof needsApi.saveNeedLine>[1]) =>
    void run(() => needsApi.saveNeedLine(l, changes), t('purch.need.lineSaved'));
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/necesar">{t('menu.purchaseNeeds')}</Link> › {h.number ?? t('purch.need.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.need.heading', { number: h.number ?? t('purch.need.draft') })}</h1>
          <div className="sub2">
            {isoToRo(h.docDate)} · {t('purch.need.horizon')} {isoToRo(h.horizonDate)} <Pill status={h.status} labels={NEED_STATUS_LABEL} />
          </div>
        </div>
        <div className="actions">
          {draft && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => needsApi.validateNeed(h.id), t('purch.need.validated'))}
            >
              {t('purch.need.act.validate')}
            </button>
          )}
          {h.status === 3 && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(() => needsApi.ordersFromNeed(h.id), t('purch.need.ordersDone'))}>
              {t('purch.need.act.orders')}
            </button>
          )}
          {h.status === 3 && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(() => needsApi.rfqsFromNeed(h.id), t('purch.need.rfqsDone'))}>
              {t('purch.need.act.rfqs')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.need.origin')}</th>
              <th>{t('purch.need.item')}</th>
              <th className="num">{t('purch.need.qty')}</th>
              <th>{t('purch.need.supplier')}</th>
              <th className="num">{t('purch.need.price')}</th>
              <th>{t('purch.need.neededBy')}</th>
              <th>{t('purch.need.action')}</th>
              <th>{t('purch.need.open')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr
                key={l.id}
                className={l.id === selected ? 'selected' : undefined}
                onClick={() => {
                  setSelected(l.id);
                  setVariant(undefined);
                }}
              >
                <td>{l.lineNumber}</td>
                <td>{t(NEED_ORIGIN_LABEL[l.origin] ?? 'purch.need.origin.1')}</td>
                <td>
                  {l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}
                  {l.variantInactive && (
                    <span className="pill warn" title={t('purch.need.variantInactiveHint')}>
                      {' '}
                      {t('purch.need.variantInactive')}
                    </span>
                  )}
                </td>
                <td className="num">
                  {draft ? (
                    <input
                      type="number"
                      className="num"
                      min={0}
                      step="any"
                      aria-label={t('purch.need.qty')}
                      defaultValue={l.qtyBase}
                      onBlur={(e) => {
                        if (Number(e.target.value) !== Number(l.qtyBase)) save(l, { qtyBase: Number(e.target.value) });
                      }}
                    />
                  ) : (
                    qtyText(l.qtyBase)
                  )}
                </td>
                <td>{l.partnerName ?? '—'}</td>
                <td className="num">{l.unitPrice === null || l.unitPrice === undefined ? '—' : `${moneyText(l.unitPrice)} ${l.currencyCode ?? ''}`}</td>
                <td>{isoToRo(l.neededBy)}</td>
                <td>
                  {draft ? (
                    <select aria-label={t('purch.need.action')} value={l.action} onChange={(e) => save(l, { action: Number(e.target.value) })}>
                      {[1, 2, 3].map((a) => (
                        <option key={a} value={a}>
                          {t(NEED_ACTION_LABEL[a] ?? 'purch.need.action.1')}
                        </option>
                      ))}
                    </select>
                  ) : (
                    t(NEED_ACTION_LABEL[l.action] ?? 'purch.need.action.1')
                  )}
                </td>
                <td>{l.isOpen ? t('purch.need.openYes') : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {line !== undefined && (
        <section className="card">
          <h2>{t('purch.need.why', { line: String(line.lineNumber) })}</h2>
          {line.origin === 2 ? (
            <p>
              {t('purch.need.whyMin', {
                min: qtyText(line.projectedMinQty ?? 0),
                horizon: qtyText(line.projectedAtHorizonQty ?? 0),
                onOrder: qtyText(line.onOrderQty ?? 0),
                threshold: qtyText(line.minQty ?? 0),
                max: line.maxQty === null || line.maxQty === undefined ? '—' : qtyText(line.maxQty),
              })}
            </p>
          ) : (
            <p>{t(line.origin === 3 ? 'purch.need.whyMrp' : 'purch.need.whyRequest')}</p>
          )}
          {draft && (
            <div className="actions">
              <PartnerPicker
                value={line.partnerId === null || line.partnerId === undefined ? undefined : { id: line.partnerId, name: line.partnerName ?? '' }}
                placeholder={t('purch.need.supplier')}
                onChange={(p) => save(line, { partnerId: p?.id ?? null, unitPrice: null })}
              />
            </div>
          )}
          {(line.itemVariantId === null || line.itemVariantId === undefined) && line.isOpen && (h.status === 1 || h.status === 3) && (
            <div className="actions">
              <span className="muted small">{t('purch.need.codeHint')}</span>
              <VariantPicker value={variant} onChange={setVariant} />
              <button
                type="button"
                className="btn primary"
                disabled={busy || variant === undefined}
                onClick={() =>
                  void run(
                    () => needsApi.codeNeedLine(line.id, variant?.id ?? 0),
                    t('purch.need.coded'),
                    () => setVariant(undefined),
                  )
                }
              >
                {t('purch.need.act.code')}
              </button>
            </div>
          )}
          {line.notes !== null && line.notes !== undefined && <p className="muted small">{line.notes}</p>}
        </section>
      )}
    </div>
  );
}

// ---------- Cereri de ofertă (a2-03) ----------

export function RfqsPage() {
  const list = useRfqs();
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Rfq.Manage') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.rfqs')}
      </div>
      <div className="head">
        <h1>{t('menu.rfqs')}</h1>
        {canManage && (
          <Link className="btn primary" to="/achizitii/cereri-oferta/noua">
            {t('purch.form.newRfq')}
          </Link>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rfq.number')}</th>
              <th>{t('purch.rfq.date')}</th>
              <th>{t('purch.rfq.buyer')}</th>
              <th>{t('purch.rfq.due')}</th>
              <th className="num">{t('purch.rfq.lines')}</th>
              <th className="num">{t('purch.rfq.suppliers')}</th>
              <th className="num">{t('purch.rfq.quotes')}</th>
              <th className="num">{t('purch.rfq.value')}</th>
              <th>{t('purch.rfq.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/cereri-oferta/${r.id}`}>{r.number ?? t('purch.rfq.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{r.buyerName}</td>
                <td>{isoToRo(r.responseDueAt)}</td>
                <td className="num">{r.lineCount}</td>
                <td className="num">{r.supplierCount}</td>
                <td className="num">{r.quotationCount}</td>
                <td className="num">{moneyText(r.estimatedValueRon)}</td>
                <td>
                  <Pill status={r.status} labels={RFQ_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={9} className="muted">
                  {t('purch.rfq.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a2-03: cererea cu liniile, furnizorii invitați și starea fiecăruia, Excelul de răspuns, trimiterea și refuzurile. */
export function RfqPage() {
  const rfqId = validId(useParams().id);
  const detail = useRfq(rfqId);
  const quotes = useQuotations(rfqId);
  const { error, busy, run } = useAction();
  const [invite, setInvite] = useState<{ id: number; name: string } | undefined>();
  if (detail.data === undefined) return <Loading error={detail.error} />;
  const { header: h, lines, suppliers } = detail.data;
  const open = h.status === RfqStatus.draft || h.status === RfqStatus.sent;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/cereri-oferta">{t('menu.rfqs')}</Link> › {h.number ?? t('purch.rfq.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.rfq.heading', { number: h.number ?? t('purch.rfq.draft') })}</h1>
          <div className="sub2">
            {h.buyerName} · {t('purch.rfq.due')} {isoToRo(h.responseDueAt)} · {h.transactionCode} <Pill status={h.status} labels={RFQ_STATUS_LABEL} />
          </div>
        </div>
        <div className="actions">
          {open && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => void run(() => needsApi.sendRfq(h.id), t('purch.rfq.sent'))}>
              {t('purch.rfq.act.send')}
            </button>
          )}
          {h.status !== RfqStatus.draft && (
            <Link className="btn" to={`/achizitii/cereri-oferta/${String(h.id)}/comparare`}>
              {t('purch.rfq.act.compare')}
            </Link>
          )}
          {open && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() => {
                const reason = window.prompt(t('purch.rfq.cancelReason'));
                if (reason !== null && reason.trim() !== '') {
                  const notify = h.status !== RfqStatus.draft && window.confirm(t('purch.rfq.notifySuppliers'));
                  void run(() => needsApi.cancelRfq(h.id, reason, notify), t('purch.rfq.cancelled'));
                }
              }}
            >
              {t('purch.rfq.act.cancel')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <h2>{t('purch.rfq.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.rfq.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.rfq.qty')}</th>
              <th>{t('purch.rfq.neededBy')}</th>
              <th>{t('purch.rfq.spec')}</th>
              <th className="num">{t('purch.rfq.estimate')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>{l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}</td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td>{l.neededBy === null || l.neededBy === undefined ? '—' : isoToRo(l.neededBy)}</td>
                <td>{l.specification}</td>
                <td className="num">{l.estimatedUnitPriceRon === null || l.estimatedUnitPriceRon === undefined ? '—' : moneyText(l.estimatedUnitPriceRon)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.rfq.suppliers')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rfq.supplier')}</th>
              <th>{t('purch.rfq.email')}</th>
              <th>{t('purch.rfq.status')}</th>
              <th>{t('purch.rfq.sentAt')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {suppliers.map((s) => (
              <tr key={s.id}>
                <td>
                  {s.partnerName}
                  {s.isBlocked && <span className="pill bad"> {t('purch.rfq.blocked')}</span>}
                </td>
                <td>{s.contactEmail ?? '—'}</td>
                <td>
                  <span className={s.status === 3 ? 'pill ok' : s.status >= 4 ? 'pill bad' : 'pill warn'}>
                    {t(RFQ_SUPPLIER_LABEL[s.status] ?? 'purch.rfq.supplier.1')}
                  </span>
                  {s.declineReason !== null && s.declineReason !== undefined && <span className="muted small"> {s.declineReason}</span>}
                </td>
                <td>{s.sentAt === null || s.sentAt === undefined ? '—' : new Date(s.sentAt).toLocaleString('ro-RO')}</td>
                <td className="actions">
                  <button
                    type="button"
                    className="btn small"
                    disabled={busy}
                    onClick={() =>
                      void run(() => downloadFile(`/api/purchasing/rfqs/${String(h.id)}/response-file/${String(s.partnerId)}`), t('purch.rfq.downloaded'))
                    }
                  >
                    {t('purch.rfq.act.excel')}
                  </button>
                  <button
                    type="button"
                    className="btn small"
                    disabled={busy}
                    onClick={() => void run(() => downloadFile(`/api/purchasing/rfqs/${String(h.id)}/pdf/${String(s.partnerId)}`), t('purch.rfq.downloaded'))}
                  >
                    {t('purch.rfq.act.pdf')}
                  </button>
                  {h.status === RfqStatus.sent && (s.status === 2 || s.status === 5) && (
                    <button
                      type="button"
                      className="btn small"
                      disabled={busy}
                      onClick={() => {
                        const reason = window.prompt(t('purch.rfq.declineReason'));
                        if (reason !== null && reason.trim() !== '') void run(() => needsApi.declineRfq(h.id, s.partnerId, reason), t('purch.rfq.declined'));
                      }}
                    >
                      {t('purch.rfq.act.decline')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {open && (
          <div className="actions">
            <PartnerPicker value={invite} placeholder={t('purch.rfq.invite')} onChange={setInvite} />
            <button
              type="button"
              className="btn"
              disabled={busy || invite === undefined}
              onClick={() =>
                void run(
                  () => needsApi.inviteSupplier(h.id, invite?.id ?? 0, null),
                  t('purch.rfq.invited'),
                  () => setInvite(undefined),
                )
              }
            >
              {t('purch.rfq.act.invite')}
            </button>
          </div>
        )}
      </section>
      <section className="card">
        <h2>{t('purch.rfq.quotations')}</h2>
        <QuotationTable rows={quotes.data ?? []} />
        {h.status === RfqStatus.sent && <ImportQuotation />}
      </section>
    </div>
  );
}

function QuotationTable({
  rows,
}: {
  readonly rows: readonly {
    id: number;
    number?: string | null;
    partnerName: string;
    version: number;
    quoteDate: string;
    validUntil: string;
    currencyCode: string;
    status: number;
    netAmount: string;
    rfqNumber?: string | null;
  }[];
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th>{t('purch.quote.number')}</th>
          <th>{t('purch.quote.supplier')}</th>
          <th>{t('purch.quote.rfq')}</th>
          <th>{t('purch.quote.version')}</th>
          <th>{t('purch.quote.date')}</th>
          <th>{t('purch.quote.validUntil')}</th>
          <th className="num">{t('purch.quote.net')}</th>
          <th>{t('purch.quote.status')}</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((q) => (
          <tr key={q.id}>
            <td>
              <Link to={`/achizitii/oferte/${String(q.id)}`}>{q.number ?? t('purch.quote.draft')}</Link>
            </td>
            <td>{q.partnerName}</td>
            <td>{q.rfqNumber ?? '—'}</td>
            <td>{q.version}</td>
            <td>{isoToRo(q.quoteDate)}</td>
            <td>{isoToRo(q.validUntil)}</td>
            <td className="num">
              {moneyText(q.netAmount)} {q.currencyCode}
            </td>
            <td>
              <Pill status={q.status} labels={QUOTE_STATUS_LABEL} />
            </td>
          </tr>
        ))}
        {rows.length === 0 && (
          <tr>
            <td colSpan={8} className="muted">
              {t('purch.quote.empty')}
            </td>
          </tr>
        )}
      </tbody>
    </table>
  );
}

/** Importul Excelului de răspuns (A2 4.4 pasul 4): foaia semnată identifică cererea și furnizorul. */
function ImportQuotation() {
  const { error, busy, run } = useAction();
  const navigate = useNavigate();
  const [replace, setReplace] = useState(false);
  return (
    <div className="actions">
      {error !== undefined && <ErrorBanner message={error} />}
      <label className="btn">
        {t('purch.quote.act.import')}
        <input
          type="file"
          accept=".xlsx"
          hidden
          disabled={busy}
          onChange={(e) => {
            const file = e.target.files?.[0];
            if (file !== undefined)
              void run(
                async () => needsApi.importQuotation(await fileToBase64(file), replace),
                t('purch.quote.imported'),
                (saved) => void navigate(`/achizitii/oferte/${String(saved.id)}`),
              );
          }}
        />
      </label>
      <label className="chip">
        <input type="checkbox" checked={replace} onChange={(e) => setReplace(e.target.checked)} /> {t('purch.quote.replace')}
      </label>
    </div>
  );
}

// ---------- Oferte (a2-04) ----------

export function QuotationsPage() {
  const list = useQuotations(undefined);
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Rfq.Manage') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.quotations')}
      </div>
      <div className="head">
        <h1>{t('menu.quotations')}</h1>
        {canManage && (
          <Link className="btn primary" to="/achizitii/oferte/noua">
            {t('purch.form.newQuotation')}
          </Link>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <QuotationTable rows={list.data ?? []} />
        <ImportQuotation />
      </section>
    </div>
  );
}

/** a2-04: oferta furnizorului cu antetul (valabilitate, Incoterm, minim de comandă), liniile legate de cerere și prelungirea valabilității. */
export function QuotationPage() {
  const quotationId = validId(useParams().id);
  const detail = useQuotation(quotationId);
  const { error, busy, run } = useAction();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const canPriceList = useCurrentUser().data?.permissions.includes('Purch.PriceList.Manage') ?? false;
  if (detail.data === undefined) return <Loading error={detail.error} />;
  const { header: h, lines } = detail.data;
  const expired = h.validUntil < todayIso();
  const createPriceList = () => {
    const code = window.prompt(t('purch.quote.priceListCode'));
    if (code === null || code.trim() === '') return;
    const name = t('purch.quote.priceListName', { number: h.number ?? String(h.id), supplier: h.partnerName });
    void run(
      () => needsApi.priceListFromQuotation(h.id, code.trim(), name.slice(0, 200)),
      t('purch.quote.priceListCreated'),
      (saved) => {
        void queryClient.invalidateQueries({ queryKey: priceKeys.all });
        void navigate(`/achizitii/furnizori/preturi?lista=${String(saved.id)}`);
      },
    );
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/oferte">{t('menu.quotations')}</Link> › {h.number ?? t('purch.quote.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.quote.heading', { number: h.number ?? t('purch.quote.draft'), supplier: h.partnerName })}</h1>
          <div className="sub2">
            {h.rfqId === null || h.rfqId === undefined ? (
              t('purch.quote.manual')
            ) : (
              <Link to={`/achizitii/cereri-oferta/${String(h.rfqId)}`}>{h.rfqNumber}</Link>
            )}
            {' · '}
            {t('purch.quote.version')} {h.version} · {h.supplierReference ?? '—'} <Pill status={h.status} labels={QUOTE_STATUS_LABEL} />
            {expired && <span className="pill bad"> {t('purch.quote.expired')}</span>}
          </div>
        </div>
        <div className="actions">
          {(h.status === 3 || h.status === 5 || h.status === 6) && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() => {
                const until = window.prompt(t('purch.quote.extendUntil'), h.validUntil);
                const reason = until === null ? null : window.prompt(t('purch.quote.extendReason'));
                if (until !== null && reason !== null && reason.trim() !== '')
                  void run(() => needsApi.extendQuotation(h.id, until, reason), t('purch.quote.extended'));
              }}
            >
              {t('purch.quote.act.extend')}
            </button>
          )}
          {canPriceList && (h.status === 4 || h.status === 5) && (
            <button type="button" className="btn" disabled={busy} onClick={createPriceList}>
              {t('purch.quote.act.priceList')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.date')}</span>
            <span className="kpi-value">{isoToRo(h.quoteDate)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.validUntil')}</span>
            <span className="kpi-value">{isoToRo(h.validUntil)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.terms')}</span>
            <span className="kpi-value">
              {h.leadTimeDays ?? '—'} / {h.paymentTermDays ?? '—'} {t('purch.quote.days')}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.freight')}</span>
            <span className="kpi-value">
              {moneyText(h.freightAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.minOrder')}</span>
            <span className="kpi-value">
              {h.minOrderAmount === null || h.minOrderAmount === undefined ? '—' : `${moneyText(h.minOrderAmount)} ${h.currencyCode}`}
            </span>
          </div>
        </div>
        <p className="muted small">
          {[h.incoterm, h.incotermPlace].filter((x) => x !== null && x !== undefined).join(' ')} {h.notes}
        </p>
      </section>
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.quote.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.quote.qty')}</th>
              <th className="num">{t('purch.quote.minQty')}</th>
              <th className="num">{t('purch.quote.price')}</th>
              <th className="num">{t('purch.quote.discount')}</th>
              <th>{t('purch.quote.lead')}</th>
              <th>{t('purch.quote.decision')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  {l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}
                  {l.isAlternative && <span className="pill warn"> {t('purch.quote.alternative')}</span>}
                </td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td className="num">{qtyText(l.minQty)}</td>
                <td className="num">
                  {moneyText(l.unitPrice)} {h.currencyCode}
                </td>
                <td className="num">{l.discountPct}%</td>
                <td>{l.leadTimeDays ?? '—'}</td>
                <td>{t(`purch.quote.decision.${String(l.decision)}` as Parameters<typeof t>[0])}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}

// ---------- Comparare și atribuire (a2-05) ----------

/** a2-05: un rând pe linia cererii, o coloană pe ofertă, prețul comparabil în lei; bifarea recalculează transportul, salvarea atribuie, apoi CF-OF. */
export function QuotationComparisonPage() {
  const rfqId = validId(useParams().id);
  const [selection, setSelection] = useState<AwardInput[] | undefined>();
  const [thank, setThank] = useState(false);
  const comparison = useComparison(rfqId, selection);
  const rfq = useRfq(rfqId);
  const { error, busy, run } = useAction();
  if (comparison.data === undefined) return <Loading error={comparison.error} />;
  const data = comparison.data;
  const chosen = selection ?? currentSelection(data);
  const awarded = rfq.data?.header.status === RfqStatus.awarded;
  const savings =
    data.incumbentValueRon === null || data.incumbentValueRon === undefined ? null : subtractDecimals(data.incumbentValueRon, data.awardedValueRon);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/cereri-oferta">{t('menu.rfqs')}</Link> ›{' '}
        <Link to={`/achizitii/cereri-oferta/${String(data.rfqId)}`}>{data.number}</Link> › {t('purch.cmp.title')}
      </div>
      <div className="head">
        <h1>{t('purch.cmp.heading', { number: data.number ?? '' })}</h1>
        <div className="actions">
          {!awarded && (
            <label className="check">
              <input type="checkbox" checked={thank} onChange={(e) => setThank(e.target.checked)} /> {t('purch.cmp.thankRejected')}
            </label>
          )}
          <button
            type="button"
            className="btn primary"
            disabled={busy || chosen.length === 0}
            onClick={() =>
              void run(
                () => needsApi.saveAward(data.rfqId, chosen, thank && !awarded),
                t('purch.cmp.saved'),
                () => setSelection(undefined),
              )
            }
          >
            {t('purch.cmp.act.save')}
          </button>
          {awarded && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() => void run(() => needsApi.ordersFromAward(data.rfqId), t('purch.cmp.ordersDone'))}
            >
              {t('purch.cmp.act.orders')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.total')}</span>
            <span className="kpi-value">{moneyText(data.awardedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.incumbent')}</span>
            <span className="kpi-value">
              {data.incumbentValueRon === null || data.incumbentValueRon === undefined ? '—' : moneyText(data.incumbentValueRon)}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.savings')}</span>
            <span className="kpi-value">{savings === null ? '—' : moneyText(savings)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.basis')}</span>
            <span className="kpi-value">{t(data.basis === 2 ? 'purch.cmp.basis.2' : 'purch.cmp.basis.1')}</span>
          </div>
        </div>
        <table className="simple compare">
          <thead>
            <tr>
              <th>{t('purch.cmp.line')}</th>
              {data.suppliers.map((s) => (
                <th key={s.quotationId} className={s.isExpired ? 'muted' : undefined}>
                  {s.partnerName}
                  <div className="muted small">
                    {s.number} · {s.currencyCode}
                    {Number(s.rate) === 1 ? '' : ` × ${s.rate}`} · {s.leadTimeDays ?? '—'}/{s.paymentTermDays ?? '—'} {t('purch.quote.days')} ·{' '}
                    {t('purch.cmp.rating')} {s.ratingScore}
                  </div>
                </th>
              ))}
              <th>{t('purch.cmp.reason')}</th>
            </tr>
          </thead>
          <tbody>
            {data.lines.map((l) => {
              const pickRow = chosen.find((c) => c.rfqLineId === l.rfqLineId);
              return (
                <tr key={l.rfqLineId}>
                  <td>
                    {l.lineNumber}. {l.label}
                    <div className="muted small">
                      {qtyText(l.qty)} · {t('purch.cmp.quotes', { count: String(l.quotesReceived) })}
                    </div>
                  </td>
                  {data.suppliers.map((s) => {
                    const c = l.candidates.filter((x) => x.quotationId === s.quotationId);
                    return (
                      <td key={s.quotationId} className="num">
                        {c.map((x) => (
                          <label key={x.quotationLineId} className={x.isBest ? 'best' : x.isExpired ? 'muted' : undefined}>
                            <input
                              type="radio"
                              name={`line-${String(l.rfqLineId)}`}
                              disabled={x.isExpired}
                              checked={pickRow?.quotationLineId === x.quotationLineId}
                              onChange={() => setSelection(pick(chosen, l, x.quotationLineId))}
                            />{' '}
                            {moneyText(x.comparablePriceRon)}
                            {x.isAlternative && ` (${t('purch.quote.alternative')})`}
                            {x.score !== null && x.score !== undefined && <span className="muted small"> · {x.score}</span>}
                          </label>
                        ))}
                        {c.length === 0 && '—'}
                      </td>
                    );
                  })}
                  <td>
                    <input
                      type="text"
                      aria-label={t('purch.cmp.reason')}
                      value={pickRow?.reason ?? ''}
                      disabled={pickRow === undefined}
                      onChange={(e) =>
                        setSelection(chosen.map((s) => (s.rfqLineId === l.rfqLineId ? { ...s, reason: e.target.value === '' ? null : e.target.value } : s)))
                      }
                    />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        <p className="muted small">{t('purch.cmp.hint')}</p>
      </section>
    </div>
  );
}

// ---------- Reguli de aprobare (a2-06) ----------

const DOCUMENT_TYPES = [
  { code: 'PurchaseRequest', label: 'purch.rules.requests' },
  { code: 'PurchaseOrder', label: 'purch.rules.orders' },
] as const;

/** a2-06: regulile de aprobare pe niveluri, pentru referate și comenzi (pragul, baza, aprobatorul, minimul de aprobatori). */
export function ApprovalRulesPage() {
  const [documentType, setDocumentType] = useState<string>('PurchaseRequest');
  const rules = useApprovalRules(documentType);
  const options = useApproverOptions();
  const { error, busy, run } = useAction();
  const [draft, setDraft] = useState<ApprovalRuleInput[] | undefined>();
  const rows: ApprovalRuleInput[] =
    draft ??
    (rules.data ?? []).map((r) => ({
      level: r.level,
      thresholdRon: r.thresholdRon,
      basis: r.basis,
      costCenterId: r.costCenterId ?? null,
      approverKind: r.approverKind,
      approverRoleId: r.approverRoleId ?? null,
      minApprovers: r.minApprovers,
      userIds: r.users.map((u) => u.userId),
    }));
  const problems = ruleProblems(rows);
  const update = (i: number, change: Partial<ApprovalRuleInput>) => setDraft(rows.map((r, k) => (k === i ? { ...r, ...change } : r)));
  const userName = (id: number) =>
    options.data?.users.find((u) => u.userId === id)?.userName ??
    rules.data?.flatMap((r) => r.users).find((u) => u.userId === id)?.userName ??
    `#${String(id)}`;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.approvalRules')}
      </div>
      <div className="head">
        <h1>{t('menu.approvalRules')}</h1>
        <div className="actions">
          {DOCUMENT_TYPES.map((d) => (
            <button
              key={d.code}
              type="button"
              className={d.code === documentType ? 'btn primary' : 'btn'}
              onClick={() => {
                setDocumentType(d.code);
                setDraft(undefined);
              }}
            >
              {t(d.label)}
            </button>
          ))}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {options.isError && <LoadError message={problemText(options.error)} onRetry={() => void options.refetch()} />}
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rules.level')}</th>
              <th className="num">{t('purch.rules.threshold')}</th>
              <th>{t('purch.rules.kind')}</th>
              <th>{t('purch.rules.approver')}</th>
              <th className="num">{t('purch.rules.min')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => {
              const p = problems.get(i);
              const users = r.userIds ?? [];
              return (
                <tr key={`${String(i)}-${String(r.costCenterId ?? 0)}`} className={p === undefined ? '' : 'invalid'}>
                  <td>
                    <input
                      type="number"
                      className="num"
                      min={1}
                      max={3}
                      aria-label={t('purch.rules.level')}
                      aria-invalid={p?.has('level') === true}
                      value={r.level}
                      onChange={(e) => update(i, { level: Number(e.target.value) })}
                    />
                    {r.costCenterId !== null && r.costCenterId !== undefined && <span className="muted small"> · {t('purch.rules.costCenter')}</span>}
                  </td>
                  <td className="num">
                    <input
                      type="number"
                      className="num"
                      min={0}
                      step="any"
                      aria-label={t('purch.rules.threshold')}
                      aria-invalid={p?.has('threshold') === true}
                      value={r.thresholdRon}
                      onChange={(e) => update(i, { thresholdRon: e.target.value.trim().replace(',', '.') })}
                    />
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      aria-label={t('purch.rules.kind')}
                      value={r.approverKind}
                      onChange={(e) => update(i, { approverKind: Number(e.target.value), approverRoleId: null, userIds: [] })}
                    >
                      {APPROVER_KINDS.map((k) => (
                        <option key={k} value={k}>
                          {t(`purch.rules.kind.${String(k)}` as TextKey)}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td>
                    {r.approverKind === 1 && (
                      <select
                        className="cell-input"
                        aria-label={t('purch.rules.role')}
                        aria-invalid={p?.has('role') === true}
                        value={r.approverRoleId ?? ''}
                        onChange={(e) => update(i, { approverRoleId: e.target.value === '' ? null : Number(e.target.value) })}
                      >
                        <option value="">—</option>
                        {(options.data?.roles ?? []).map((o) => (
                          <option key={o.id} value={o.id}>
                            {o.name}
                          </option>
                        ))}
                      </select>
                    )}
                    {r.approverKind === 2 && (
                      <div className="chips">
                        {users.map((id) => (
                          <span key={id} className="chip">
                            {userName(id)}{' '}
                            <button
                              type="button"
                              className="icon-btn"
                              aria-label={t('purch.rules.removeUser', { name: userName(id) })}
                              onClick={() => update(i, { userIds: users.filter((x) => x !== id) })}
                            >
                              ×
                            </button>
                          </span>
                        ))}
                        <select
                          className="cell-input"
                          aria-label={t('purch.rules.addUser')}
                          aria-invalid={p?.has('users') === true}
                          value=""
                          onChange={(e) => {
                            if (e.target.value !== '') update(i, { userIds: [...users, Number(e.target.value)] });
                          }}
                        >
                          <option value="">{t('purch.rules.addUser')}</option>
                          {(options.data?.users ?? [])
                            .filter((u) => !users.includes(u.userId))
                            .map((u) => (
                              <option key={u.userId} value={u.userId}>
                                {u.userName}
                              </option>
                            ))}
                        </select>
                      </div>
                    )}
                    {r.approverKind === 3 && <span className="muted small">{t('purch.rules.costCenterHint')}</span>}
                  </td>
                  <td className="num">
                    <input
                      type="number"
                      className="num"
                      min={1}
                      aria-label={t('purch.rules.min')}
                      aria-invalid={p?.has('min') === true || p?.has('users') === true}
                      value={r.minApprovers}
                      onChange={(e) => update(i, { minApprovers: Number(e.target.value) })}
                    />
                  </td>
                  <td>
                    <button type="button" className="btn small" onClick={() => setDraft(rows.filter((_, k) => k !== i))}>
                      {t('purch.rules.remove')}
                    </button>
                  </td>
                </tr>
              );
            })}
            {rows.length === 0 && (
              <tr>
                <td colSpan={6} className="muted">
                  {t('purch.rules.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
        {problems.size > 0 && (
          <p className="field-error" role="alert">
            {t('purch.rules.invalid')}
          </p>
        )}
        <div className="actions">
          <button type="button" className="btn" onClick={() => setDraft([...rows, newRule(rows)])}>
            {t('purch.rules.add')}
          </button>
          <button
            type="button"
            className="btn primary"
            disabled={busy || draft === undefined || problems.size > 0}
            onClick={() =>
              void run(
                () => needsApi.saveRules(documentType, rows),
                t('purch.rules.saved'),
                () => setDraft(undefined),
              )
            }
          >
            {t('purch.rules.save')}
          </button>
        </div>
        <p className="muted small">{t('purch.rules.hint')}</p>
      </section>
    </div>
  );
}
