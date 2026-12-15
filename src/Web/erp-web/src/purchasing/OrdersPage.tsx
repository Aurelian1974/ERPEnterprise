import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { useCurrentUser } from '../api/session';
import { sumAmounts } from '../format/money';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import {
  ORDER_VIEWS,
  OrderStatus,
  OrderView,
  STATUS_LABEL,
  STATUS_PILL,
  moneyText,
  orderAlert,
  orderLabel,
  pctText,
  useOrders,
  type OrderRow,
  type OrderViewKey,
} from './ordersApi';
import { problemText } from './purchasingApi';
import { LoadError } from '../components/LoadError';
import { PageHelp } from '../components/PageHelp';

/** Comenzile care mai au de trecut printr-un pas (nu ciorne, nu inchise, nu anulate). */
const isOpen = (r: OrderRow) => r.status !== OrderStatus.draft && r.status !== OrderStatus.closed && r.status !== OrderStatus.cancelled;

/** Valorile fara TVA ale comenzilor, pe monede (o suma intre monede diferite nu are sens). */
export function totalsByCurrency(rows: readonly OrderRow[]): { currency: string; amount: string }[] {
  const totals = new Map<string, string>();
  for (const r of rows) totals.set(r.currencyCode, sumAmounts([totals.get(r.currencyCode), r.netAmount]));
  return [...totals].map(([currency, amount]) => ({ currency, amount })).sort((a, b) => a.currency.localeCompare(b.currency));
}

const totalsText = (rows: readonly OrderRow[]) =>
  totalsByCurrency(rows)
    .map((x) => `${moneyText(x.amount)} ${x.currency}`)
    .join(' + ');

/**
 * Achizitii › Comenzi (02.04, A3 4.5; macheta a3-01): comenzile la furnizori cu vederile „De aprobat”, „De trimis”, „Neconfirmate”, „Intarziate”,
 * procentul primit si facturat si alertele. „Primit” si „Facturat” vin din legaturile documentelor, separat.
 */
export function OrdersPage() {
  const navigate = useNavigate();
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Order.Manage') ?? false;
  const [view, setView] = useState<OrderViewKey>('all');
  const [search, setSearch] = useState('');
  const all = useOrders(OrderView.all);
  const current = useOrders(OrderView[view]);
  const rows = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return (current.data ?? []).filter((r) => needle === '' || (r.number ?? '').toLowerCase().includes(needle) || r.partnerName.toLowerCase().includes(needle));
  }, [current.data, search]);

  const open = (all.data ?? []).filter(isOpen);
  const toApprove = open.filter((r) => r.status === OrderStatus.pendingApproval);
  const toSend = open.filter((r) => r.status === OrderStatus.approved);
  const unconfirmed = open.filter((r) => r.status === OrderStatus.sent && r.confirmationRequired);
  const overdue = open.filter((r) => r.isOverdue);

  const kpi = (key: OrderViewKey, label: string, list: readonly OrderRow[], tone?: 'warn' | 'bad') => (
    <button type="button" className={`kpi link-card ${tone ?? ''}`} aria-pressed={view === key} onClick={() => setView(key)}>
      <span className="kpi-label">{label}</span>
      <span className="kpi-value">{list.length}</span>
      <span className="muted small">{list.length === 0 ? t('purch.order.kpi.none') : totalsText(list)}</span>
    </button>
  );

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.purchaseOrders')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.order.title')}</h1>
          <div className="sub2">{t('purch.order.subtitle')}</div>
        </div>
        <div className="actions">
          {canManage && (
            <Link className="btn primary" to="/achizitii/comenzi/nou">
              {t('purch.order.new')}
            </Link>
          )}
          <PageHelp chapter="comenzi-furnizor" />
        </div>
      </div>
      <div className="kpi-row">
        {kpi('toApprove', t('purch.order.view.toApprove'), toApprove, toApprove.length > 0 ? 'warn' : undefined)}
        {kpi('toSend', t('purch.order.view.toSend'), toSend)}
        {kpi('unconfirmed', t('purch.order.view.unconfirmed'), unconfirmed, unconfirmed.length > 0 ? 'warn' : undefined)}
        {kpi('overdue', t('purch.order.view.overdue'), overdue, overdue.length > 0 ? 'bad' : undefined)}
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('purch.order.search')}
            aria-label={t('purch.order.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('purch.order.views')}>
            {ORDER_VIEWS.map((key) => (
              <button key={key} type="button" className={view === key ? 'chip on' : 'chip'} aria-pressed={view === key} onClick={() => setView(key)}>
                {t(`purch.order.view.${key}`)}
              </button>
            ))}
          </div>
        </div>
        {current.data === undefined &&
          (current.isError ? (
            <LoadError message={problemText(current.error)} onRetry={() => void current.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ))}
        {current.data !== undefined && rows.length === 0 && <p className="muted">{t('purch.order.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.order.col.order')}</th>
                <th scope="col">{t('purch.order.col.supplier')}</th>
                <th scope="col">{t('purch.order.col.status')}</th>
                <th scope="col" className="num">
                  {t('purch.order.col.net')}
                </th>
                <th scope="col">{t('purch.order.col.next')}</th>
                <th scope="col" className="num">
                  {t('purch.order.col.received')}
                </th>
                <th scope="col" className="num">
                  {t('purch.order.col.invoiced')}
                </th>
                <th scope="col">{t('purch.order.col.alert')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <OrderListRow key={r.id} row={r} onOpen={() => void navigate(`/achizitii/comenzi/${r.id}`)} />
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">
          {open.length === 0
            ? t('purch.order.count.zero')
            : t(open.length === 1 ? 'purch.order.count.one' : 'purch.order.count', { count: open.length, total: totalsText(open) })}
        </p>
        <p className="muted small">{t('purch.order.note')}</p>
      </section>
    </div>
  );
}

function OrderListRow({ row, onOpen }: { readonly row: OrderRow; readonly onOpen: () => void }) {
  const alert = orderAlert(row);
  return (
    <tr className="clickable" onClick={onOpen}>
      <td>
        <button
          type="button"
          className="link-button"
          onClick={(e) => {
            e.stopPropagation();
            onOpen();
          }}
        >
          {orderLabel(row.number, row.id)}
        </button>
        {row.revision > 0 && <span className="muted small"> · {t('purch.order.revisionShort', { revision: row.revision })}</span>}
      </td>
      <td>{row.partnerName}</td>
      <td>
        <span className={STATUS_PILL[row.status] ?? 'pill'}>{t(STATUS_LABEL[row.status] ?? 'purch.order.status.1')}</span>
      </td>
      <td className="num">
        {moneyText(row.netAmount)} <span className="muted small">{row.currencyCode}</span>
      </td>
      <td className="small">{row.nextExpectedDate === null ? '—' : isoToRo(row.nextExpectedDate)}</td>
      <td className="num">{pctText(row.receivedPct)}</td>
      <td className="num">{pctText(row.invoicedPct)}</td>
      <td className="small">{alert !== undefined && <span className={`pill ${alert.tone}`}>{t(alert.key, alert.params)}</span>}</td>
    </tr>
  );
}
