import { compareDecimals, positiveDecimal, subtractDecimals, sumAmounts } from '../format/money';
import { useMemo, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { downloadFile } from '../api/download';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useDocumentForms } from '../components/useActionForm';
import { useDocumentVersion, type DocumentVersion } from '../components/useDocumentVersion';
import { useKeptTabs } from '../components/useKeptTabs';
import { useLeave } from '../components/useLeave';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { useProjected } from '../inventory/reservationsApi';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { ApprovalPanel, ReasonForm, RevisionsPanel, SendForm, TextForm, TotalsRow, useRunner } from './DocumentParts';
import { deliveryApi, orderPicks, transactionFor } from './deliveryApi';
import { DocumentForm } from './DocumentForm';
import { OrderPricingPanel } from './OrderPricingPanel';
import {
  DocType,
  LineKind,
  ORDER_PILL,
  ORDER_VIEWS,
  OrderStatus,
  PROFORMA_PILL,
  ReasonKind,
  docLabel,
  docsApi,
  draftOfOrder,
  newDraft,
  orderSigns,
  orderStatusKey,
  orderViewFilter,
  proformaStatusKey,
  snapshotOfOrder,
  toSaveOrder,
  totalsByCurrency,
  useLinePromise,
  useOrderSends,
  useProformas,
  useSalesOrder,
  useSalesOrders,
  withSplit,
  type OrderSign,
  type OrderViewKey,
  type SalesOrderConfirmation,
  type SalesOrderDetail,
  type SalesOrderLine,
} from './documentsApi';
import { dateText, errorText, moneyText, numberText, useExposure } from './salesApi';

const label = (number: string | null | undefined, id: number) => docLabel('CV', number, id);
const SIGN_PILL: Record<OrderSign, string> = {
  credit: 'pill bad',
  advance: 'pill warn',
  approval: 'pill warn',
  late: 'pill bad',
  risk: 'pill warn',
  reserved: 'pill ok',
  pending: 'pill info',
};

/**
 * Vânzări › Comenzi (02.03, V3 3.4–3.9; macheta v3-04): comenzile cu starea, data promisă, acoperirea din orizontul de rezervare și semnele care
 * opresc livrarea (credit, avans, aprobare); vederile pe stări și căutarea după număr, client sau referința clientului.
 */
export function SalesOrdersPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const [view, setView] = useState<OrderViewKey>('open');
  const [search, setSearch] = useState('');
  const orders = useSalesOrders({ ...orderViewFilter(view), ...(search.trim() === '' ? {} : { search: search.trim() }) });
  const open = useSalesOrders({ status: OrderStatus.confirmed });
  const pending = useSalesOrders({ status: OrderStatus.pending });
  const holds = useSalesOrders({ onlyHolds: true });
  const atRisk = useSalesOrders(orderViewFilter('atRisk'));
  const late = useSalesOrders(orderViewFilter('late'));
  const drafts = useSalesOrders({ status: OrderStatus.draft });
  const rows = orders.data ?? [];

  const kpi = (key: OrderViewKey, list: readonly { currencyCode: string; netAmount: string }[] | undefined, tone?: string) => (
    <button type="button" className={`kpi link-card ${tone ?? ''}`} aria-pressed={view === key} onClick={() => setView(key)}>
      <span className="kpi-label">{t(`sales.order.view.${key}` as TextKey)}</span>
      <span className="kpi-value">{list?.length ?? '…'}</span>
      <span className="muted small">
        {list === undefined || list.length === 0
          ? '—'
          : totalsByCurrency(list)
              .map((x) => `${moneyText(x.amount)} ${x.currency}`)
              .join(' + ')}
      </span>
    </button>
  );

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesOrders')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.order.title')}</h1>
          <div className="sub2">{t('sales.order.subtitle')}</div>
        </div>
        <div className="actions">
          {can('Sales.Order.Import') && (
            <Link className="btn" to="/vanzari/import-comenzi">
              {t('menu.salesOrderImport')}
            </Link>
          )}
          {can('Sales.Order.Edit') && (
            <Link className="btn primary" to="/vanzari/comenzi/nou">
              {t('sales.order.new')}
            </Link>
          )}
        </div>
      </div>
      <div className="kpi-row">
        {kpi('open', open.data)}
        {kpi('drafts', drafts.data)}
        {kpi('toApprove', pending.data, (pending.data?.length ?? 0) > 0 ? 'warn' : undefined)}
        {kpi('atRisk', atRisk.data, (atRisk.data?.length ?? 0) > 0 ? 'warn' : undefined)}
        {kpi('late', late.data, (late.data?.length ?? 0) > 0 ? 'bad' : undefined)}
        {kpi('holds', holds.data, (holds.data?.length ?? 0) > 0 ? 'bad' : undefined)}
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.order.search')}
            aria-label={t('sales.order.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            {ORDER_VIEWS.map((key) => (
              <button key={key} type="button" className={view === key ? 'chip on' : 'chip'} aria-pressed={view === key} onClick={() => setView(key)}>
                {t(`sales.order.view.${key}` as TextKey)}
              </button>
            ))}
          </div>
        </div>
        {orders.data === undefined &&
          (orders.isError ? (
            <LoadError message={errorText(orders.error)} onRetry={() => void orders.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ))}
        {orders.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.order.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.order.col.order')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.agent')}</th>
                <th scope="col">{t('sales.order.col.promised')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.doc.col.signs')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.col.value')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/comenzi/${r.id}`)}>
                  <td>
                    <button
                      type="button"
                      className="link-button"
                      onClick={(e) => {
                        e.stopPropagation();
                        void navigate(`/vanzari/comenzi/${r.id}`);
                      }}
                    >
                      {label(r.number, r.id)}
                    </button>
                    {r.revision > 0 && <span className="muted small"> · rev. {r.revision}</span>}
                    <div className="muted small">
                      {dateText(r.docDate)} · {r.transactionCode}
                      {r.customerOrderRef == null ? '' : ` · ${r.customerOrderRef}`}
                    </div>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>{r.salesAgentName ?? '—'}</td>
                  <td>{dateText(r.firstPromisedDate)}</td>
                  <td>
                    <span className={ORDER_PILL[r.status] ?? 'pill'}>{t(orderStatusKey(r.status))}</span>
                  </td>
                  <td className="small">
                    {orderSigns(r).map((s) => (
                      <span key={s} className={SIGN_PILL[s]}>
                        {t(`sales.order.sign.${s}` as TextKey)}
                      </span>
                    ))}
                  </td>
                  <td className="num">
                    {moneyText(r.netAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.order.listNote')}</p>
      </section>
    </div>
  );
}

function useOrderId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

function OrderScreen({ crumb, children }: { readonly crumb?: TextKey; readonly children: (o: SalesOrderDetail) => ReactNode }) {
  const id = useOrderId();
  const order = useSalesOrder(id);
  if (id === undefined)
    return (
      <div className="page">
        <p className="muted">{t('sales.doc.notFound')}</p>
      </div>
    );
  if (order.data === undefined) {
    return (
      <div className="page">
        {order.isError ? (
          <LoadError message={errorText(order.error)} onRetry={() => void order.refetch()} />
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
        {t('module.Sales')} › <Link to="/vanzari/comenzi">{t('menu.salesOrders')}</Link> ›{' '}
        {crumb === undefined ? (
          label(h.number, h.id)
        ) : (
          <>
            <Link to={`/vanzari/comenzi/${h.id}`}>{label(h.number, h.id)}</Link> › {t(crumb)}
          </>
        )}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.order.heading', { number: label(h.number, h.id) })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={ORDER_PILL[h.status] ?? 'pill'}>{t(orderStatusKey(h.status))}</span>
            {h.creditHold && <span className="pill bad">{t(`sales.order.creditHold.${h.creditHoldReason ?? 1}` as TextKey)}</span>}
            {h.advanceHold && <span className="pill warn">{t('sales.order.sign.advance')}</span>}
            {h.approvalHold && <span className="pill warn">{t('sales.order.approvalHold')}</span>}
          </div>
        </div>
      </div>
      {children(order.data)}
    </div>
  );
}

export function NewSalesOrderPage() {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/comenzi">{t('menu.salesOrders')}</Link> › {t('sales.order.new')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.order.new')}</h1>
          <div className="sub2">{t('sales.order.editSubtitle')}</div>
        </div>
      </div>
      <DocumentForm mode="order" initial={newDraft(todayIso())} />
    </div>
  );
}

export function EditSalesOrderPage() {
  return (
    <OrderScreen crumb="sales.doc.edit">
      {(o) =>
        o.header.status === OrderStatus.draft ? (
          <DocumentForm
            key={o.header.rowVersion}
            mode="order"
            initial={draftOfOrder(o)}
            partnerLocked={o.header.importMessageId != null || o.header.sourceQuoteId != null}
          />
        ) : (
          <p className="banner warn">{t('sales.order.editLocked')}</p>
        )
      }
    </OrderScreen>
  );
}

export function ReviseSalesOrderPage() {
  return (
    <OrderScreen crumb="sales.doc.revise">
      {(o) =>
        o.header.status === OrderStatus.confirmed ? (
          <DocumentForm key={o.header.rowVersion} mode="order" initial={draftOfOrder(o)} revise />
        ) : (
          <p className="banner warn">{t('sales.order.reviseLocked')}</p>
        )
      }
    </OrderScreen>
  );
}

type Tab = 'lines' | 'pricing' | 'promise' | 'proformas' | 'sends' | 'revisions' | 'trail';
type Action = 'send' | 'close' | 'cancel' | 'release';

/** Fisa comenzii (v3-05): valorile, liniile cu restul deschis, livrarile cu data promisa, semnele, aprobarea, proformele, trimiterile, reviziile. */
export function SalesOrderPage() {
  return <OrderScreen>{(o) => <OrderBody key={o.header.id} order={o} />}</OrderScreen>;
}

const openQty = (l: SalesOrderLine) => positiveDecimal(subtractDecimals(l.qtyBase, l.closedQtyBase));

function OrderBody({ order }: { readonly order: SalesOrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const leave = useLeave();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run, download } = useRunner(h.rowVersion);
  const [tab, setTab] = useState<Tab>('lines');
  const keeps = useKeptTabs(tab, ['pricing']);
  const { form: action, round, show: setAction, leaveForms } = useDocumentForms<Action>();
  const [closeLine, setCloseLine] = useState<number | null>(null);
  const sends = useOrderSends(h.id);
  const proformas = useProformas({ salesOrderId: h.id }, can('Sales.Proforma.View'));
  const current = useMemo(() => snapshotOfOrder(order), [order]);
  const s = h.status;
  const confirmed = s === OrderStatus.confirmed;
  const done = () => setAction(undefined);
  const open = (next: Action, lineId: number | null = null) => {
    if (next === action && lineId === closeLine) return;
    leaveForms(next, () => setCloseLine(lineId));
  };
  const rest = order.lines.some((l) => l.kind === LineKind.item && compareDecimals(openQty(l)) > 0);

  return (
    <>
      <section className="card order-head">
        <TotalsRow
          items={[
            { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
            { label: t('sales.doc.vat'), value: h.vatAmount },
            { label: t('sales.doc.total'), value: h.totalAmount },
            ...(Number(h.advanceAmount) > 0 ? [{ label: t('sales.order.advance', { pct: numberText(h.advancePct) }), value: h.advanceAmount }] : []),
            ...(h.approvedNetAmountRon == null ? [] : [{ label: t('sales.order.approvedValue'), value: h.approvedNetAmountRon, currency: 'RON' }]),
          ]}
        />
        <p className="muted small">
          {t('sales.order.meta', {
            transaction: h.transactionCode,
            date: dateText(h.docDate),
            term: h.paymentTermDays,
            priority: h.reservationPriority,
            list: h.priceListCode ?? '—',
          })}
          {h.customerOrderRef != null &&
            ` · ${t('sales.order.customerRef')}: ${h.customerOrderRef}${h.customerOrderDate == null ? '' : ` (${dateText(h.customerOrderDate)})`}`}
          {h.sourceQuoteNumber != null && (
            <>
              {' '}
              · <Link to={`/vanzari/oferte/${h.sourceQuoteId ?? 0}`}>OV {h.sourceQuoteNumber}</Link>
            </>
          )}
          {h.importMessageId != null && ` · ${t('sales.order.imported')}`}
          {h.revision > 0 && ` · rev. ${h.revision}`}
        </p>
        {h.confirmedAt != null && <p className="muted small">{t('sales.order.confirmedAt', { at: dateText(h.confirmedAt, true) })}</p>}
        {h.creditHold && <p className="banner error">{t('sales.order.creditHoldHelp')}</p>}
        {h.advanceHold && <p className="banner warn">{t('sales.order.advanceHoldHelp', { amount: moneyText(h.advanceAmount), currency: h.currencyCode })}</p>}
        {h.advanceReleasedAt != null && <p className="muted small">{t('sales.order.advanceReleased', { at: dateText(h.advanceReleasedAt, true) })}</p>}
        {h.cancelledAt != null && (
          <p className="banner error">{t('sales.order.cancelledAt', { at: dateText(h.cancelledAt, true), note: h.cancelNote ?? '' })}</p>
        )}
        {h.noteToWarehouse != null && (
          <p className="muted small">
            {t('sales.order.noteToWarehouse')}: {h.noteToWarehouse}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          {s === OrderStatus.draft && can('Sales.Order.Edit') && (
            <Link className="btn" to={`/vanzari/comenzi/${h.id}/editeaza`}>
              {t('sales.doc.edit')}
            </Link>
          )}
          {s === OrderStatus.draft && can('Sales.Order.Confirm') && (
            <Link className="btn primary" to={`/vanzari/comenzi/${h.id}/confirmare`}>
              {t('sales.order.confirm')}
            </Link>
          )}
          {s === OrderStatus.draft && h.number == null && can('Sales.Order.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      () => docsApi.deleteOrder(h.id, version),
                      t('sales.doc.deleted'),
                      () => leave('/vanzari/comenzi'),
                    ),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          )}
          {confirmed && can('Sales.Order.Edit') && (
            <Link className="btn" to={`/vanzari/comenzi/${h.id}/revizie`}>
              {t('sales.doc.revise')}
            </Link>
          )}
          {confirmed && can('Sales.Order.Confirm') && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('send')}>
              {t((sends.data?.length ?? 0) > 0 ? 'sales.order.resendConfirmation' : 'sales.order.sendConfirmation')}
            </button>
          )}
          {confirmed && Number(h.advanceAmount) > 0 && can('Sales.Proforma.Edit') && (
            <Link className="btn" to={`/vanzari/proforme/nou?comanda=${h.id}`}>
              {t('sales.order.newProforma')}
            </Link>
          )}
          {confirmed && h.advanceHold && can('Sales.Order.ReleaseAdvanceHold') && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('release')}>
              {t('sales.order.releaseAdvance')}
            </button>
          )}
          {confirmed && !h.advanceHold && !h.creditHold && orderPicks(h.id, order.lines).length > 0 && can('Sales.DeliveryNote.Generate') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      async () => deliveryApi.generateNote(await transactionFor('Sales.DeliveryNote', 'AV-CV'), orderPicks(h.id, order.lines)),
                      t('sales.order.noteCreated'),
                      (r) => leave(`/vanzari/avize/${r.id}`),
                    ),
                )
              }
            >
              {t('sales.order.newNote')}
            </button>
          )}
          {confirmed && !h.advanceHold && !h.creditHold && orderPicks(h.id, order.lines).length > 0 && can('Sales.DeliveryOrder.Generate') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      async () => deliveryApi.generateOrder(await transactionFor('Sales.DeliveryOrder', 'DL-CV'), orderPicks(h.id, order.lines), null, null),
                      t('sales.order.deliveryOrderCreated'),
                      (r) => leave(`/vanzari/dispozitii/${r.id}`),
                    ),
                )
              }
            >
              {t('sales.order.newDeliveryOrder')}
            </button>
          )}
          {confirmed && rest && can('Sales.Order.CloseLine') && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('close')}>
              {t('sales.order.closeRest')}
            </button>
          )}
          {h.number != null && (s === OrderStatus.confirmed || s === OrderStatus.pending || s === OrderStatus.draft) && can('Sales.Order.Cancel') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => open('cancel')}>
              {t('sales.doc.cancel')}
            </button>
          )}
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => void download(() => downloadFile(`/api/sales/orders/${h.id}/pdf`, {}, `Comanda ${h.number ?? h.id}.pdf`), t('sales.doc.pdfDone'))}
          >
            {t('sales.doc.pdf')}
          </button>
        </div>
        {action === 'send' && (
          <SendForm
            defaultRecipient={sends.data?.find((x) => x.recipient != null)?.recipient ?? null}
            busy={busy}
            onCancel={done}
            onSend={(channel, recipient) =>
              void run(
                tracked(() => docsApi.sendOrder(h.id, channel, recipient)),
                t('sales.doc.sent'),
                done,
              )
            }
          />
        )}
        {action === 'release' && (
          <TextForm
            label={t('sales.order.releaseReason')}
            action={t('sales.order.releaseAdvance')}
            required
            busy={busy}
            onCancel={done}
            onSubmit={(reason) =>
              void run(
                tracked(() => docsApi.releaseAdvance(h.id, reason, version)),
                t('sales.order.advanceReleasedDone'),
                done,
              )
            }
          />
        )}
        {action === 'close' && (
          <ReasonForm
            key={closeLine ?? 'all'}
            kind={ReasonKind.lineClose}
            title={t(closeLine === null ? 'sales.order.closeAllReason' : 'sales.order.closeLineReason')}
            action={t('sales.order.closeRest')}
            busy={busy}
            // Inchiderea restului nu are nota pe server: fara camp, ca sa nu se piarda ce s-ar scrie in el.
            extra={() => null}
            onCancel={done}
            onSubmit={(reasonId) =>
              void run(
                tracked(() => docsApi.closeLines(h.id, closeLine === null ? null : [closeLine], reasonId, version)),
                t('sales.order.closed'),
                done,
              )
            }
          />
        )}
        {action === 'cancel' && (
          <ReasonForm
            kind={ReasonKind.cancel}
            title={t('sales.doc.cancelReason')}
            action={t('sales.doc.cancel')}
            danger
            busy={busy}
            onCancel={done}
            onSubmit={(reasonId, note) =>
              void run(
                tracked(() => docsApi.cancelOrder(h.id, reasonId, note.trim() === '' ? null : note.trim(), version)),
                t('sales.doc.cancelledDone'),
                done,
              )
            }
          />
        )}
      </section>

      <ApprovalPanel
        documentType={DocType.order}
        id={h.id}
        partnerId={h.partnerId}
        rowVersion={version}
        tracked={tracked}
        leaveForms={(work) => leaveForms(undefined, work)}
        pending={s === OrderStatus.pending || h.approvalHold}
        requiredLevel={h.requiredApprovalLevel}
        canDecide={can('Sales.Approval.Value')}
      />

      <section className="card">
        <div className="tabs" role="tablist">
          {(['lines', 'pricing', 'promise', 'proformas', 'sends', 'revisions', 'trail'] as const).map((id) => (
            <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
              {t(`sales.doc.tab.${id}` as TextKey)}
              {id === 'lines' && ` (${order.lines.length})`}
              {id === 'proformas' && proformas.data !== undefined && ` (${proformas.data.length})`}
            </button>
          ))}
        </div>
        <div className="tab-body">
          {tab === 'lines' && (
            <OrderLinesTable
              order={order}
              canClose={confirmed && can('Sales.Order.CloseLine')}
              busy={busy}
              onClose={(lineId) => open('close', lineId)}
              onReopen={(lineId) =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      tracked(() => docsApi.reopenLine(h.id, lineId, version)),
                      t('sales.order.reopened'),
                    ),
                )
              }
            />
          )}
          {keeps('pricing') && (
            <div hidden={tab !== 'pricing'}>
              <OrderPricingPanel
                key={round}
                orderId={h.id}
                version={version}
                tracked={tracked}
                canJustify={(h.status === 1 || h.status === 3) && can('Sales.Order.Edit')}
              />
            </div>
          )}
          {tab === 'promise' && (
            <PromisePanel order={order} canEdit={can('Sales.Order.Edit')} tracked={tracked} leaveForms={(work) => leaveForms(undefined, work)} />
          )}
          {tab === 'proformas' &&
            (proformas.data === undefined ? (
              <p className="muted">{t('app.loading')}</p>
            ) : proformas.data.length === 0 ? (
              <p className="muted">{t('sales.pf.none')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.pf.col.proforma')}</th>
                    <th scope="col">{t('sales.pf.kind')}</th>
                    <th scope="col">{t('sales.doc.col.status')}</th>
                    <th scope="col" className="num">
                      {t('sales.doc.total')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.pf.paid')}
                    </th>
                    <th scope="col">{t('sales.pf.dueDate')}</th>
                  </tr>
                </thead>
                <tbody>
                  {proformas.data.map((p) => (
                    <tr key={p.id} className="clickable" onClick={() => void navigate(`/vanzari/proforme/${p.id}`)}>
                      <td>
                        <Link to={`/vanzari/proforme/${p.id}`}>{docLabel('PF', p.number, p.id)}</Link>
                      </td>
                      <td>{t(`sales.pf.kind.${p.kind}` as TextKey)}</td>
                      <td>
                        <span className={PROFORMA_PILL[p.status] ?? 'pill'}>{t(proformaStatusKey(p.status))}</span>
                      </td>
                      <td className="num">
                        {moneyText(p.totalAmount)} {p.currencyCode}
                      </td>
                      <td className="num">{moneyText(p.paidAmount)}</td>
                      <td>{dateText(p.dueDate)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))}
          {tab === 'sends' &&
            (sends.data === undefined ? (
              <p className="muted">{t('app.loading')}</p>
            ) : sends.data.length === 0 ? (
              <p className="muted">{t('sales.doc.noSends')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.doc.sentAt')}</th>
                    <th scope="col">{t('sales.doc.channel')}</th>
                    <th scope="col">{t('sales.doc.recipient')}</th>
                    <th scope="col">{t('sales.doc.sentBy')}</th>
                    <th scope="col" className="num">
                      rev.
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {sends.data.map((x) => (
                    <tr key={x.id}>
                      <td>{dateText(x.sentAt, true)}</td>
                      <td>{t(`sales.doc.channel.${x.channel}` as TextKey)}</td>
                      <td>{x.recipient ?? '—'}</td>
                      <td>{x.sentByName}</td>
                      <td className="num">{x.revision}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))}
          {tab === 'revisions' && <RevisionsPanel documentType={DocType.order} id={h.id} current={current} />}
          {tab === 'trail' && <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.Order', documentId: h.id }} />}
        </div>
      </section>
    </>
  );
}

function OrderLinesTable({
  order,
  canClose,
  busy,
  onClose,
  onReopen,
}: {
  readonly order: SalesOrderDetail;
  readonly canClose: boolean;
  readonly busy: boolean;
  readonly onClose: (lineId: number) => void;
  readonly onReopen: (lineId: number) => void;
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">#</th>
          <th scope="col">{t('sales.doc.col.item')}</th>
          <th scope="col" className="num">
            {t('sales.doc.col.qty')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.price')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.value')}
          </th>
          <th scope="col" className="num">
            {t('sales.order.col.open')}
          </th>
          <th scope="col">{t('sales.order.col.promisedDeliveries')}</th>
          <th scope="col" />
        </tr>
      </thead>
      <tbody>
        {order.lines.map((l) =>
          l.kind === LineKind.text ? (
            <tr key={l.id}>
              <td>{l.lineNo}</td>
              <td colSpan={7} className="muted">
                {l.description}
              </td>
            </tr>
          ) : (
            <tr key={l.id}>
              <td>{l.lineNo}</td>
              <td>
                {l.variantCode} · {l.variantName}
                {l.customerItemCode != null && <div className="muted small">{t('sales.doc.customerCode', { code: l.customerItemCode })}</div>}
              </td>
              <td className="num">
                {numberText(l.qty)} {l.uomCode}
              </td>
              <td className="num">
                {moneyText(l.unitPrice)}
                {l.isPriceOverridden && <span className="pill warn">{t('sales.doc.manualPrice')}</span>}
                {l.quoteLineId != null && <span className="pill info">{t('sales.order.quotePrice')}</span>}
              </td>
              <td className="num">{moneyText(l.netAmount)}</td>
              <td className="num">
                {numberText(openQty(l))}
                {Number(l.closedQtyBase) > 0 && <div className="muted small">{t('sales.order.closedQty', { qty: numberText(l.closedQtyBase) })}</div>}
              </td>
              <td className="small">
                {l.schedules.map((s) => (
                  <div key={s.id}>
                    {dateText(s.requestedDate)} × {numberText(s.qty)} →{' '}
                    <strong>{s.promisedDate == null ? t('sales.order.noPromise') : dateText(s.promisedDate)}</strong>
                    {s.isPromiseManual && <span className="pill">{t('sales.order.manual')}</span>}
                    {s.isInReservationHorizon ? (
                      <span className="pill ok">{t('sales.order.reserved')}</span>
                    ) : (
                      <span className="pill off">{t('sales.order.outsideHorizon')}</span>
                    )}
                    {s.promiseRiskDate != null && <span className="pill bad">{t('sales.order.atRisk', { date: dateText(s.promiseRiskDate) })}</span>}
                  </div>
                ))}
              </td>
              <td>
                {canClose && compareDecimals(openQty(l)) > 0 && (
                  <button type="button" className="btn ghost small" disabled={busy} onClick={() => onClose(l.id)}>
                    {t('sales.order.closeLine')}
                  </button>
                )}
                {canClose && Number(l.closedQtyBase) > 0 && (
                  <button type="button" className="btn ghost small" disabled={busy} onClick={() => onReopen(l.id)}>
                    {t('sales.order.reopenLine')}
                  </button>
                )}
              </td>
            </tr>
          ),
        )}
      </tbody>
    </table>
  );
}

/** Data promisa a unei linii (v3-06): disponibilul proiectat pe zile al gestiunii (S5) si livrarile liniei, cu data ceruta si cea promisa. */
function PromisePanel({
  order,
  canEdit,
  tracked,
  leaveForms,
}: {
  readonly order: SalesOrderDetail;
  readonly canEdit: boolean;
  readonly tracked: DocumentVersion['tracked'];
  readonly leaveForms: (work: () => void) => void;
}) {
  const stockable = order.lines.filter((l) => l.kind === LineKind.item && l.isStockable && l.itemVariantId != null);
  const [lineId, setLineId] = useState<number | undefined>(stockable[0]?.id);
  const line = stockable.find((l) => l.id === lineId);
  const projected = useProjected(line === undefined ? undefined : (line.warehouseId ?? order.header.warehouseId), line?.itemVariantId ?? undefined, 60);
  if (stockable.length === 0) return <p className="muted">{t('sales.order.promise.none')}</p>;
  const requested = new Set(line?.schedules.map((s) => s.requestedDate) ?? []);
  const promised = new Set(line?.schedules.map((s) => s.promisedDate).filter((d) => d != null) ?? []);
  return (
    <>
      <label className="stacked">
        {t('sales.order.promise.line')}
        <select className="cell-input" value={lineId ?? ''} onChange={(e) => setLineId(Number(e.target.value))}>
          {stockable.map((l) => (
            <option key={l.id} value={l.id}>
              {l.lineNo} · {l.variantCode} · {l.variantName}
            </option>
          ))}
        </select>
      </label>
      {line !== undefined && <PromiseAnalysis order={order} line={line} canEdit={canEdit} tracked={tracked} leaveForms={leaveForms} />}
      {projected.isError && <LoadError message={errorText(projected.error)} onRetry={() => void projected.refetch()} />}
      {projected.data !== undefined && (
        <>
          <p className="muted small">
            {t('sales.order.promise.today', { qty: projected.data.availableToday })}
            {projected.data.firstNegativeDay != null && ` · ${t('sales.order.promise.negative', { date: dateText(projected.data.firstNegativeDay) })}`}
          </p>
          <table className="simple compact">
            <thead>
              <tr>
                <th scope="col">{t('sales.order.promise.day')}</th>
                <th scope="col" className="num">
                  {t('sales.order.promise.in')}
                </th>
                <th scope="col" className="num">
                  {t('sales.order.promise.out')}
                </th>
                <th scope="col" className="num">
                  {t('sales.order.promise.projected')}
                </th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {projected.data.days
                .filter((d) => d.incoming !== '0' || d.outgoing !== '0' || requested.has(d.day) || promised.has(d.day))
                .map((d) => (
                  <tr key={d.day} className={d.isNegative ? 'invalid' : ''}>
                    <td>{dateText(d.day)}</td>
                    <td className="num">{d.incoming}</td>
                    <td className="num">{d.outgoing}</td>
                    <td className="num">{d.projected}</td>
                    <td className="small">
                      {requested.has(d.day) && <span className="pill">{t('sales.order.promise.requested')}</span>}
                      {promised.has(d.day) && <span className="pill ok">{t('sales.order.promise.promised')}</span>}
                    </td>
                  </tr>
                ))}
            </tbody>
          </table>
          {projected.data.flows.length > 0 && (
            <>
              <h3>{t('sales.order.promise.flows')}</h3>
              <ul className="plain small">
                {projected.data.flows.map((f, i) => (
                  <li key={i}>
                    {dateText(f.day)} · {f.reference ?? '—'} · {f.incoming !== '0' ? `+${f.incoming}` : `−${f.outgoing}`}
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
      <p className="muted small">{t('sales.order.promise.help')}</p>
    </>
  );
}

/**
 * Analiza livrarilor liniei (v3-06), calculata pe server din proiectatul S5: disponibilul la data ceruta, lipsa, ziua acoperirii, data de risc
 * si propunerea de impartire (partea disponibila la data ceruta, restul la acoperire). Aplicarea salveaza ciorna sau revizuieste comanda confirmata.
 */
function PromiseAnalysis({
  order,
  line,
  canEdit,
  tracked,
  leaveForms,
}: {
  readonly order: SalesOrderDetail;
  readonly line: SalesOrderLine;
  readonly canEdit: boolean;
  readonly tracked: DocumentVersion['tracked'];
  /** Impartirea pleaca de la comanda salvata: ce e inceput in formularele ei se pierde numai cu acordul utilizatorului. */
  readonly leaveForms: (work: () => void) => void;
}) {
  const h = order.header;
  const analysis = useLinePromise(h.id, line.id);
  const { busy, error, run } = useRunner(h.rowVersion);
  const editable = canEdit && (h.status === OrderStatus.draft || h.status === OrderStatus.confirmed);
  if (analysis.isLoadingError) return <LoadError message={errorText(analysis.error)} onRetry={() => void analysis.refetch()} />;
  const a = analysis.data;
  if (a === undefined)
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  if (!a.hasStockData) return <p className="muted small">{t('sales.order.promise.noData')}</p>;
  const apply = (scheduleId: number, parts: readonly { date: string; qty: number | string }[]) => {
    const index = line.schedules.findIndex((s) => s.id === scheduleId);
    const body = toSaveOrder(withSplit(draftOfOrder(order), line.lineNo, index, parts));
    leaveForms(
      () =>
        void run(
          // Corpul e comanda citita, cu versiunea ei: dupa o recitire esuata, a doua impartire e refuzata, nu o strica pe prima.
          tracked<{ readonly rowVersion: string }>(() =>
            h.status === OrderStatus.confirmed ? docsApi.reviseOrder(h.id, t('sales.order.promise.splitReason'), body) : docsApi.saveOrder(body),
          ),
          t('sales.order.promise.splitDone'),
        ),
    );
  };
  return (
    <>
      <ErrorBanner message={error} />
      <table className="simple compact" aria-label={t('sales.order.promise.analysis')}>
        <thead>
          <tr>
            <th scope="col">{t('sales.order.promise.requested')}</th>
            <th scope="col" className="num">
              {t('sales.order.promise.qty')}
            </th>
            <th scope="col" className="num">
              {t('sales.order.promise.available')}
            </th>
            <th scope="col" className="num">
              {t('sales.order.promise.short')}
            </th>
            <th scope="col">{t('sales.order.promise.covered')}</th>
            <th scope="col">{t('sales.order.promise.promised')}</th>
            <th scope="col">{t('sales.order.promise.split')}</th>
          </tr>
        </thead>
        <tbody>
          {a.schedules.map((s) => (
            <tr key={s.scheduleId} className={Number(s.shortQty) > 0 ? 'invalid' : ''}>
              <td>{dateText(s.requestedDate)}</td>
              <td className="num">{numberText(s.qty)}</td>
              <td className="num">{numberText(s.availableQty)}</td>
              <td className="num">{Number(s.shortQty) > 0 ? numberText(s.shortQty) : '—'}</td>
              <td>{s.coveredOn == null ? t('sales.order.promise.beyond', { days: a.promiseHorizonDays }) : dateText(s.coveredOn)}</td>
              <td>
                {dateText(s.promisedDate)}
                {s.promiseRiskDate != null && (
                  <>
                    {' '}
                    <span className="pill warn">{t('sales.order.atRisk', { date: dateText(s.promiseRiskDate) })}</span>
                  </>
                )}
              </td>
              <td className="small">
                {s.split.length === 0 ? (
                  '—'
                ) : (
                  <>
                    {s.split.map((p) => `${numberText(p.qty)} · ${dateText(p.date)}`).join(' + ')}
                    {editable && (
                      <>
                        {' '}
                        <button type="button" className="btn small" disabled={busy} onClick={() => apply(s.scheduleId, s.split)}>
                          {t('sales.order.promise.applySplit')}
                        </button>
                      </>
                    )}
                  </>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small">{t('sales.order.promise.analysisHelp', { days: a.pickLeadDays })}</p>
    </>
  );
}

type Check = { readonly key: string; readonly state: 'ok' | 'warn' | 'bad'; readonly text: string };

/** Verificarile dinaintea confirmarii (v3-07), din datele comenzii si expunerea clientului; serverul le reface la scriere. */
export function confirmationChecks(
  order: SalesOrderDetail,
  today: string,
  exposure?: { totalRon: string; creditLimitAmount: string | null; overdueRon: string; maxOverdueDays: number },
): Check[] {
  const h = order.header;
  const items = order.lines.filter((l) => l.kind === LineKind.item);
  const unpriced = items.filter((l) => l.unitPrice == null);
  const past = items.flatMap((l) => l.schedules).some((s) => s.requestedDate < today);
  const checks: Check[] = [
    { key: 'import', state: 'ok', text: t(h.importMessageId == null ? 'sales.order.check.notImported' : 'sales.order.check.imported') },
    { key: 'reference', state: h.customerOrderRef == null ? 'warn' : 'ok', text: h.customerOrderRef ?? t('sales.order.check.noReference') },
    { key: 'warehouse', state: past ? 'warn' : 'ok', text: t(past ? 'sales.order.check.pastDates' : 'sales.order.check.datesOk') },
    {
      key: 'prices',
      state: unpriced.length > 0 ? 'bad' : 'ok',
      text: unpriced.length > 0 ? t('sales.order.check.unpriced', { lines: unpriced.map((l) => l.lineNo).join(', ') }) : t('sales.order.check.priced'),
    },
  ];
  if (exposure !== undefined) {
    const after = sumAmounts([exposure.totalRon, h.totalAmountRon]);
    const over = exposure.creditLimitAmount != null && Number(after) > Number(exposure.creditLimitAmount);
    checks.push({
      key: 'credit',
      state: over || Number(exposure.overdueRon) > 0 ? 'warn' : 'ok',
      text: t('sales.order.check.credit', {
        exposure: moneyText(after),
        limit: exposure.creditLimitAmount == null ? '—' : moneyText(exposure.creditLimitAmount),
        overdue: moneyText(exposure.overdueRon),
        days: exposure.maxOverdueDays,
      }),
    });
  }
  checks.push({
    key: 'advance',
    state: Number(h.advancePct) > 0 ? 'warn' : 'ok',
    text: Number(h.advancePct) > 0 ? t('sales.order.check.advance', { pct: numberText(h.advancePct) }) : t('sales.order.check.noAdvance'),
  });
  return checks;
}

const CHECK_PILL = { ok: 'pill ok', warn: 'pill warn', bad: 'pill bad' } as const;

/** Confirmarea comenzii (v3-07): verificarile in ordine, expunerea clientului si confirmarea; rezultatul arata semnele si avertizarile serverului. */
export function ConfirmSalesOrderPage() {
  return <OrderScreen crumb="sales.order.confirm">{(o) => <ConfirmBody order={o} />}</OrderScreen>;
}

function ConfirmBody({ order }: { readonly order: SalesOrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const exposure = useExposure(h.partnerId, true);
  const { busy, error, run } = useRunner();
  const [result, setResult] = useState<SalesOrderConfirmation | undefined>();
  const checks = confirmationChecks(order, todayIso(), exposure.data);
  const blocked = checks.some((c) => c.state === 'bad');
  if (h.status !== OrderStatus.draft && result === undefined) return <p className="banner warn">{t('sales.order.alreadyConfirmed')}</p>;
  return (
    <section className="card">
      <h2>{t('sales.order.confirmTitle', { number: label(h.number, h.id) })}</h2>
      <p className="muted">
        {t('sales.order.confirmSummary', { partner: h.partnerName, net: moneyText(h.netAmount), total: moneyText(h.totalAmount), currency: h.currencyCode })}
      </p>
      <ol className="check-list">
        {checks.map((c) => (
          <li key={c.key}>
            <strong>{t(`sales.order.check.${c.key}.title` as TextKey)}</strong> · {c.text}{' '}
            <span className={CHECK_PILL[c.state]}>{t(`sales.order.check.state.${c.state}` as TextKey)}</span>
          </li>
        ))}
      </ol>
      <p className="muted small">{t('sales.order.confirmHelp')}</p>
      {result !== undefined && (
        <div className={result.creditHold || result.advanceHold || result.status === OrderStatus.pending ? 'banner warn' : 'banner ok'}>
          <p>{result.status === OrderStatus.pending ? t('sales.order.pendingApproval') : t('sales.order.confirmedAs', { number: result.number ?? '' })}</p>
          {result.creditHold && <p>{t('sales.order.creditHoldHelp')}</p>}
          {result.advanceHold && <p>{t('sales.order.sign.advance')}</p>}
          {result.warnings.map((w) => (
            <p key={w} className="small">
              {w}
            </p>
          ))}
        </div>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <Link className="btn ghost" to={`/vanzari/comenzi/${h.id}`}>
          {t(result === undefined ? 'sales.order.backToDraft' : 'sales.order.backToOrder')}
        </Link>
        {result === undefined && (
          <button
            type="button"
            className="btn primary"
            disabled={busy || blocked}
            onClick={() =>
              void run(
                () => docsApi.confirmOrder(h.id, h.rowVersion),
                (r) => t(r.status === OrderStatus.pending ? 'sales.order.pendingApproval' : 'sales.order.confirmedAs', { number: r.number ?? '' }),
                (r) => {
                  setResult(r);
                  if (!r.creditHold && !r.advanceHold && r.warnings.length === 0) void navigate(`/vanzari/comenzi/${h.id}`);
                },
              )
            }
          >
            {t('sales.order.confirm')}
          </button>
        )}
      </div>
    </section>
  );
}
