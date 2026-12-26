import { useState, type ReactNode } from 'react';
import { Link, useParams } from 'react-router';
import { openPdf } from '../api/download';
import { Printer } from 'lucide-react';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { PageHelp } from '../components/PageHelp';
import { unsavedChanges } from '../components/UnsavedChanges';
import { ACTION_FORM, useActionForm } from '../components/useActionForm';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { timeZone } from '../format/date';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import {
  OrderStatus,
  PRICE_SOURCE_LABEL,
  STATUS_LABEL,
  STATUS_PILL,
  canWithdraw,
  isAfterSend,
  isTerminal,
  hasOpenQty,
  moneyText,
  orderApi,
  orderKeys,
  orderLabel,
  useApprovalPlan,
  useOrder,
  useOrderAward,
  usePendingApprovals,
  type OrderDetail,
  type OrderLine,
} from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { trailKeys } from './trailApi';
import { LoadError } from '../components/LoadError';

export const dateTimeText = (iso: string) => new Date(iso).toLocaleString('ro-RO', { timeZone, dateStyle: 'short', timeStyle: 'short' });

/** Identificatorul comenzii din adresa (/achizitii/comenzi/:id); numai numar intreg pozitiv. */
export function useOrderId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

/** Citeste comanda din adresa si o da functiei de randare; aceeasi incarcare pentru fisa si pentru ecranele ei (trimitere, confirmare, revizii). */
export function OrderScreen({
  title,
  crumb,
  children,
}: {
  readonly title: (order: OrderDetail) => string;
  readonly crumb?: TextKey;
  readonly children: (order: OrderDetail) => ReactNode;
}) {
  const id = useOrderId();
  const order = useOrder(id);
  if (id === undefined)
    return (
      <div className="page">
        <p className="muted">{t('purch.order.notFound')}</p>
      </div>
    );
  if (order.data === undefined) {
    return (
      <div className="page">
        {order.isError ? (
          <LoadError message={problemText(order.error)} onRetry={() => void order.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  }
  const h = order.data.header;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/comenzi">{t('menu.purchaseOrders')}</Link> ›{' '}
        {crumb === undefined ? (
          orderLabel(h.number, h.id)
        ) : (
          <>
            <Link to={`/achizitii/comenzi/${h.id}`}>{orderLabel(h.number, h.id)}</Link> › {t(crumb)}
          </>
        )}
      </div>
      <div className="head">
        <div>
          <h1>{title(order.data)}</h1>
          <div className="sub2">
            {h.partnerName} <span className={STATUS_PILL[h.status] ?? 'pill'}>{t(STATUS_LABEL[h.status] ?? 'purch.order.status.1')}</span>
          </div>
        </div>
        <PageHelp chapter="comenzi-furnizor" />
      </div>
      {children(order.data)}
    </div>
  );
}

/** Formularul unui motiv (retragere, inchidere, anulare, respingere): motivul e obligatoriu cand actiunea il cere. */
function ReasonForm({
  label,
  action,
  required,
  danger,
  busy,
  askFault,
  onSubmit,
  onCancel,
}: {
  readonly label: string;
  readonly action: string;
  readonly required: boolean;
  readonly danger?: boolean;
  readonly busy: boolean;
  /** Inchiderea restului: vina furnizorului (implicit) sau inchidere la cererea noastra, fara efect pe indicatori (A7 2.1). */
  readonly askFault?: boolean;
  readonly onSubmit: (reason: string, supplierFault: boolean) => void;
  readonly onCancel: () => void;
}) {
  const [reason, setReason] = useState('');
  const [supplierFault, setSupplierFault] = useState(true);
  // Motivul singur ramane fara confirmare; cu bifa vinei formularul are doua campuri, deci e pazit (UI-18).
  useDraftGuard(askFault === true ? [reason, supplierFault] : null, ACTION_FORM);
  const missing = required && reason.trim() === '';
  return (
    <div className="banner warn reason-form">
      <label className="stacked">
        {label}
        <textarea className="cell-input" rows={2} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      {askFault === true && (
        <label className="check" title={t('purch.order.closeFault.hint')}>
          <input type="checkbox" checked={supplierFault} onChange={(e) => setSupplierFault(e.target.checked)} /> {t('purch.order.closeFault')}
        </label>
      )}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className={danger === true ? 'btn danger' : 'btn primary'}
          disabled={busy || missing}
          onClick={() => onSubmit(reason, supplierFault)}
        >
          {action}
        </button>
      </div>
    </div>
  );
}

const APPROVER_LABEL: Record<number, TextKey> = { 1: 'purch.order.approver.1', 2: 'purch.order.approver.2', 3: 'purch.order.approver.3' };
const DECISION_LABEL: Record<number, TextKey> = { 1: 'purch.order.decision.1', 2: 'purch.order.decision.2', 3: 'purch.order.decision.3' };

/** Formularul de actiune deschis; inchiderea restului e pe toata comanda (`close:all`) sau pe linia cu acest id. */
type Action = 'withdraw' | 'cancel' | 'close:all' | `close:${number}`;
type Tab = 'lines' | 'deliveries' | 'trail';

/**
 * Fisa comenzii (02.04, A3 3–4; macheta a3-02): antetul, liniile cu sursa pretului, livrarile, aprobarea pe nivelurile din reguli, drumul documentului si
 * actiunile starii curente. Trimiterea, confirmarea si reviziile au ecrane proprii (a3-03…a3-05).
 */
export function OrderPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.heading', { number: orderLabel(o.header.number, o.header.id) })}>
      {(order) => <OrderBody key={order.header.id} order={order} />}
    </OrderScreen>
  );
}

function OrderBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const leave = useLeave();
  const user = useCurrentUser();
  const pending = usePendingApprovals();
  const plan = useApprovalPlan(h.id, h.status === OrderStatus.pendingApproval || h.status === OrderStatus.approved);
  const [tab, setTab] = useState<Tab>('lines');
  const { form: action, open, close } = useActionForm<Action>();
  const [comment, setComment] = useState('');
  const { busy, error, setError, run } = useServerAction(orderKeys.all, orderKeys.pending, trailKeys.all);
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const canManage = can('Purch.Order.Manage');
  const mine = (pending.data ?? []).some((p) => p.documentType === 'PurchaseOrder' && p.documentId === h.id);

  const isOpen = (l: OrderLine) => !l.isClosed && hasOpenQty(l);
  const rest = order.lines.some(isOpen);
  const pendingApproval = h.status === OrderStatus.pendingApproval;
  const canClose = isAfterSend(h.status) && canManage;
  const allowed: Record<'withdraw' | 'cancel' | 'closeRest', boolean> = {
    withdraw: canWithdraw(h.status) && canManage,
    cancel: !isTerminal(h.status) && h.number !== null && can('Purch.Order.Cancel'),
    closeRest: canClose && rest,
  };
  const closing = action?.startsWith('close:') === true;
  const lineToClose = !closing || action === 'close:all' ? null : Number(action?.slice('close:'.length));
  const isStillAllowed =
    action === undefined ||
    (action === 'withdraw' || action === 'cancel'
      ? allowed[action]
      : allowed.closeRest && (lineToClose === null || order.lines.some((l) => l.id === lineToClose && isOpen(l))));
  // Ajustari la randare (UI-19): cand altcineva schimba starea comenzii, formularul si comentariul actiunii care nu se mai poate face dispar.
  if (!isStillAllowed) close();
  if (!pendingApproval && comment !== '') setComment('');

  /** Actiunile fara formular pleaca de la comanda salvata: inchiderea inceputa a restului se pierde numai cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      if (closing) close();
      work();
    }, 'form');
  const decide = (decision: 1 | 2 | 3) =>
    actOnSaved(
      () =>
        void run(
          () => orderApi.decide(h.id, decision, comment),
          `purch.order.decided.${decision}`,
          () => setComment(''),
        ),
    );
  const remove = async () => {
    if (await run(() => orderApi.remove(h.id), 'purch.order.deleted')) leave('/achizitii/comenzi');
  };

  return (
    <>
      <section className="card order-head">
        <div className="kpi-row">
          <div className="kpi">
            <span className="kpi-label">{t('purch.order.net')}</span>
            <span className="kpi-value">
              {moneyText(h.netAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.order.vat')}</span>
            <span className="kpi-value">{moneyText(h.vatAmount)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.order.total')}</span>
            <span className="kpi-value">{moneyText(h.totalAmount)}</span>
          </div>
          {h.requiredLevel > 0 && (
            <div className="kpi">
              <span className="kpi-label">{t('purch.order.requiredLevel')}</span>
              <span className="kpi-value">
                {h.currentLevel} / {h.requiredLevel}
              </span>
            </div>
          )}
        </div>
        <p className="muted small">
          {t('purch.order.meta', {
            transaction: h.transactionCode,
            buyer: h.buyerName,
            date: isoToRo(h.requestedDate),
            delivery: isoToRo(h.deliveryDate),
            term: h.paymentTermDays,
          })}
          {h.confirmationRequired && <> · {t('purch.order.confirmationRequired')}</>}
          {h.revision > 0 && <> · {t('purch.order.revisionShort', { revision: h.revision })}</>}
        </p>
        {h.cancelReason !== null && <p className="banner error">{t('purch.order.cancelledBecause', { reason: h.cancelReason })}</p>}
        {h.noteToSupplier !== null && (
          <p className="muted small">
            {t('purch.order.noteToSupplier')}: {h.noteToSupplier}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button
            type="button"
            className="btn"
            onClick={() => {
              setError(undefined);
              openPdf(`/api/purchasing/orders/${h.id}/pdf`).catch((e: unknown) => setError(problemText(e)));
            }}
          >
            <Printer size={16} aria-hidden="true" /> {t('purch.order.act.print')}
          </button>
          {(h.status === OrderStatus.draft || h.status === OrderStatus.approved) && canManage && (
            <Link className="btn" to={`/achizitii/comenzi/${h.id}/editeaza`}>
              {t('purch.order.act.edit')}
            </Link>
          )}
          {h.status === OrderStatus.draft && canManage && (
            <>
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() => actOnSaved(() => void run(() => orderApi.submit(h.id), 'purch.order.submitted'))}
              >
                {t('purch.order.act.submit')}
              </button>
              {h.number === null && (
                <button type="button" className="btn" disabled={busy} onClick={() => actOnSaved(() => void remove())}>
                  {t('purch.order.act.delete')}
                </button>
              )}
            </>
          )}
          {allowed.withdraw && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('withdraw')}>
              {t('purch.order.act.withdraw')}
            </button>
          )}
          {h.status === OrderStatus.approved && can('Purch.Order.Send') && (
            <Link className="btn primary" to={`/achizitii/comenzi/${h.id}/trimite`}>
              {t('purch.order.act.send')}
            </Link>
          )}
          {canClose && (
            <Link className="btn" to={`/achizitii/comenzi/${h.id}/confirmare`}>
              {t('purch.order.act.confirmation')}
            </Link>
          )}
          {(h.revision > 0 || isAfterSend(h.status) || h.status === OrderStatus.pendingApproval) && h.number !== null && (
            <Link className="btn" to={`/achizitii/comenzi/${h.id}/revizii`}>
              {t('purch.order.act.revisions')}
            </Link>
          )}
          {allowed.closeRest && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('close:all')}>
              {t('purch.order.act.closeRest')}
            </button>
          )}
          {allowed.cancel && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => open('cancel')}>
              {t('purch.order.act.cancel')}
            </button>
          )}
        </div>
        {action === 'withdraw' && (
          <ReasonForm
            label={t('purch.order.reason.optional')}
            action={t('purch.order.act.withdraw')}
            required={false}
            busy={busy}
            onCancel={close}
            onSubmit={(reason) => void run(() => orderApi.withdraw(h.id, reason), 'purch.order.withdrawn', close)}
          />
        )}
        {action === 'cancel' && (
          <ReasonForm
            label={t('purch.order.reason.cancel')}
            action={t('purch.order.act.cancel')}
            required
            danger
            busy={busy}
            onCancel={close}
            onSubmit={(reason) => void run(() => orderApi.cancel(h.id, reason), 'purch.order.cancelled', close)}
          />
        )}
        {closing && (
          <ReasonForm
            key={action}
            label={t(lineToClose === null ? 'purch.order.reason.closeAll' : 'purch.order.reason.closeLine')}
            action={t('purch.order.act.closeRest')}
            required
            busy={busy}
            askFault
            onCancel={close}
            onSubmit={(reason, fault) => void run(() => orderApi.closeRest(h.id, lineToClose, reason, fault), 'purch.order.closedRest', close)}
          />
        )}
      </section>

      {pendingApproval && (
        <section className="card" aria-labelledby="appr-title">
          <h2 id="appr-title">{t('purch.order.approval')}</h2>
          {plan.data !== undefined && (
            <ol className="approval-steps">
              {plan.data.steps.map((s) => {
                const done = order.approvals.some((a) => a.level === s.level && a.decision === 1) || s.level < h.currentLevel;
                return (
                  <li key={s.level} aria-current={s.level === h.currentLevel}>
                    <strong>{t('purch.order.level', { level: s.level })}</strong>
                    {' · '}
                    {t(APPROVER_LABEL[s.kind] ?? 'purch.order.approver.1')}
                    {s.minApprovers > 1 && <> · {t('purch.order.minApprovers', { count: s.minApprovers })}</>}{' '}
                    <span className={done ? 'pill ok' : s.level === h.currentLevel ? 'pill warn' : 'pill off'}>
                      {t(done ? 'purch.order.stepDone' : s.level === h.currentLevel ? 'purch.order.stepWaiting' : 'purch.order.stepNext')}
                    </span>
                  </li>
                );
              })}
            </ol>
          )}
          {plan.isError && <LoadError message={problemText(plan.error)} onRetry={() => void plan.refetch()} />}
          <p className="muted small">{t('purch.order.approverNote')}</p>
          {mine && (
            <>
              <label className="stacked">
                {t('purch.order.comment')}
                <textarea className="cell-input" rows={2} value={comment} maxLength={1000} onChange={(e) => setComment(e.target.value)} />
              </label>
              <div className="actions">
                <button type="button" className="btn danger" disabled={busy || comment.trim() === ''} onClick={() => decide(3)}>
                  {t('purch.order.act.reject')}
                </button>
                <button type="button" className="btn" disabled={busy || comment.trim() === ''} onClick={() => decide(2)}>
                  {t('purch.order.act.return')}
                </button>
                <button type="button" className="btn primary" disabled={busy} onClick={() => decide(1)}>
                  {t('purch.order.act.approve')}
                </button>
              </div>
              <p className="muted small">{t('purch.order.commentNeeded')}</p>
            </>
          )}
        </section>
      )}

      <AwardSnapshot orderId={h.id} />

      <section className="card">
        <div className="tabs" role="tablist">
          {(['lines', 'deliveries', 'trail'] as const).map((id) => (
            <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
              {t(`purch.order.tab.${id}`)}
              {id === 'lines' && <> ({order.lines.length})</>}
            </button>
          ))}
        </div>
        <div className="tab-body">
          {tab === 'lines' && (
            <LinesTable
              order={order}
              canClose={canClose}
              onClose={(lineId) => open(`close:${lineId}`)}
              onReopen={(lineId) => actOnSaved(() => void run(() => orderApi.reopenLine(h.id, lineId), 'purch.order.reopened'))}
            />
          )}
          {tab === 'deliveries' && <DeliveriesTable order={order} />}
          {tab === 'trail' && <DocumentTrailPanel document={{ module: 'purch', documentType: 'Purchasing.PurchaseOrder', documentId: h.id }} />}
        </div>
      </section>

      {order.approvals.length > 0 && (
        <section className="card" aria-labelledby="log-title">
          <h2 id="log-title">{t('purch.order.approvalLog')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.order.col.level')}</th>
                <th scope="col">{t('purch.order.col.user')}</th>
                <th scope="col">{t('purch.order.col.decision')}</th>
                <th scope="col">{t('purch.order.col.when')}</th>
                <th scope="col">{t('purch.order.comment')}</th>
              </tr>
            </thead>
            <tbody>
              {order.approvals.map((a) => (
                <tr key={a.id}>
                  <td>{a.level}</td>
                  <td>{a.userName}</td>
                  <td>
                    <span className={a.decision === 1 ? 'pill ok' : a.decision === 2 ? 'pill warn' : 'pill bad'}>
                      {t(DECISION_LABEL[a.decision] ?? 'purch.order.decision.1')}
                    </span>
                  </td>
                  <td className="small">{dateTimeText(a.decidedAt)}</td>
                  <td className="small">{a.comment ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </>
  );
}

function LinesTable({
  order,
  canClose,
  onClose,
  onReopen,
}: {
  readonly order: OrderDetail;
  readonly canClose: boolean;
  readonly onClose: (lineId: number) => void;
  readonly onReopen: (lineId: number) => void;
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">#</th>
          <th scope="col">{t('purch.order.col.item')}</th>
          <th scope="col">{t('purch.order.col.supplierCode')}</th>
          <th scope="col">{t('purch.order.col.uom')}</th>
          <th scope="col" className="num">
            {t('purch.order.col.qty')}
          </th>
          <th scope="col" className="num">
            {t('purch.order.col.price')}
          </th>
          <th scope="col">{t('purch.order.col.priceSource')}</th>
          <th scope="col" className="num">
            {t('purch.order.col.value')}
          </th>
          <th scope="col" className="num">
            {t('purch.order.col.receivedQty')}
          </th>
          {canClose && <th scope="col" />}
        </tr>
      </thead>
      <tbody>
        {order.lines.map((l) => (
          <LineRow key={l.id} line={l} canClose={canClose} onClose={onClose} onReopen={onReopen} />
        ))}
      </tbody>
      <tfoot>
        <tr>
          <td colSpan={7}>{t('purch.order.netTotal', { currency: order.header.currencyCode })}</td>
          <td className="num">{moneyText(order.header.netAmount)}</td>
          <td colSpan={canClose ? 2 : 1} />
        </tr>
      </tfoot>
    </table>
  );
}

function LineRow({
  line,
  canClose,
  onClose,
  onReopen,
}: {
  readonly line: OrderLine;
  readonly canClose: boolean;
  readonly onClose: (lineId: number) => void;
  readonly onReopen: (lineId: number) => void;
}) {
  return (
    <tr className={line.isClosed ? 'muted' : ''}>
      <td>{line.lineNumber}</td>
      <td>
        <strong>{line.variantCode}</strong> {line.variantName}
        {line.isClosed && <span className="pill off">{t('purch.order.lineClosed')}</span>}
      </td>
      <td>{line.supplierItemCode ?? '—'}</td>
      <td>{line.uomCode}</td>
      <td className="num">{qtyText(line.qty)}</td>
      <td className="num">
        {priceText(line.unitPrice)}
        {Number(line.discountPct) > 0 && <span className="muted small"> −{qtyText(line.discountPct)}%</span>}
      </td>
      <td className="small">
        {t(PRICE_SOURCE_LABEL[line.priceSource] ?? 'purch.order.priceSource.5')}
        {line.priceReason !== null && <div className="muted">{line.priceReason}</div>}
        {line.confirmedUnitPrice !== null && Number(line.confirmedUnitPrice) !== Number(line.unitPrice) && (
          <div className="muted">{t('purch.order.confirmedPrice', { price: priceText(line.confirmedUnitPrice) })}</div>
        )}
      </td>
      <td className="num">{moneyText(line.netAmount)}</td>
      <td className="num small">
        {qtyText(line.receivedQty)}
        {Number(line.closedQty) > 0 && <span className="muted"> · {t('purch.order.closedQty', { qty: qtyText(line.closedQty) })}</span>}
      </td>
      {canClose && (
        <td>
          {line.isClosed ? (
            <button type="button" className="link-button" onClick={() => onReopen(line.id)}>
              {t('purch.order.act.reopen')}
            </button>
          ) : (
            hasOpenQty(line) && (
              <button type="button" className="link-button" onClick={() => onClose(line.id)}>
                {t('purch.order.act.closeLine')}
              </button>
            )
          )}
        </td>
      )}
    </tr>
  );
}

function DeliveriesTable({ order }: { readonly order: OrderDetail }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('purch.order.col.item')}</th>
          <th scope="col" className="num">
            {t('purch.order.col.qty')}
          </th>
          <th scope="col">{t('purch.order.col.requested')}</th>
          <th scope="col" className="num">
            {t('purch.order.col.confirmedQty')}
          </th>
          <th scope="col">{t('purch.order.col.confirmedDate')}</th>
          <th scope="col" className="num">
            {t('purch.order.col.receivedQty')}
          </th>
        </tr>
      </thead>
      <tbody>
        {order.lines.flatMap((l) =>
          l.schedules.map((s) => (
            <tr key={s.id}>
              <td>{l.variantCode}</td>
              <td className="num">{qtyText(s.qty)}</td>
              <td>{isoToRo(s.requestedDate)}</td>
              <td className="num">{s.confirmedQty === null ? '—' : qtyText(s.confirmedQty)}</td>
              <td>{s.confirmedDate === null ? '—' : isoToRo(s.confirmedDate)}</td>
              <td className="num">{qtyText(s.receivedQty)}</td>
            </tr>
          )),
        )}
      </tbody>
    </table>
  );
}

/** Instantaneul atribuirii pe comanda din ofertă (A2 decizia 12): ofertele primite, prețul comparabil ales și cel mai bun, motivul. */
function AwardSnapshot({ orderId }: { readonly orderId: number }) {
  const award = useOrderAward(orderId);
  if (award.isError) return <LoadError message={problemText(award.error)} onRetry={() => void award.refetch()} />;
  const rows = award.data ?? [];
  if (rows.length === 0) return null;
  return (
    <section className="card" aria-labelledby="award-title">
      <h2 id="award-title">{t('purch.order.award', { rfq: rows[0]?.rfqNumber ?? '' })}</h2>
      <table className="simple">
        <thead>
          <tr>
            <th>#</th>
            <th>{t('purch.order.award.item')}</th>
            <th className="num">{t('purch.order.award.qty')}</th>
            <th>{t('purch.order.award.supplier')}</th>
            <th className="num">{t('purch.order.award.price')}</th>
            <th className="num">{t('purch.order.award.best')}</th>
            <th className="num">{t('purch.order.award.quotes')}</th>
            <th>{t('purch.order.award.reason')}</th>
            <th>{t('purch.order.award.decided')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={`${String(r.rfqLineNumber)}-${r.quotationNumber ?? ''}`}>
              <td>{r.rfqLineNumber}</td>
              <td>{r.item}</td>
              <td className="num">{qtyText(r.awardedQty)}</td>
              <td>
                {r.supplierName}
                {r.quotationNumber !== null && r.quotationNumber !== undefined && <span className="muted small"> · {r.quotationNumber}</span>}
              </td>
              <td className="num">{priceText(r.comparablePriceRon)}</td>
              <td className="num">
                {r.isBest ? <span className="pill ok">{t('purch.order.award.isBest')}</span> : `${priceText(r.bestComparablePriceRon)} · ${r.bestSupplierName}`}
              </td>
              <td className="num">{r.quotesReceived}</td>
              <td>{r.reason ?? '—'}</td>
              <td>
                {r.decidedByName} · {new Date(r.decidedAt).toLocaleDateString('ro-RO', { timeZone })}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}
