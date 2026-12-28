import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { useCurrentUser } from '../api/session';
import { CounterCards, counterCount, counterTotals, countText } from '../components/ListCounters';
import { useDebounced } from '../components/useDebounced';
import { settleList, useListPage } from '../components/useListPage';
import { t } from '../i18n';
import { PAGE_SIZE } from '../partners/partnerApi';
import { isoToRo } from '../partners/partnerModel';
import { Pager } from '../partners/PartnersPage';
import {
  ORDER_VIEWS,
  OrderView,
  STATUS_LABEL,
  STATUS_PILL,
  moneyText,
  orderAlert,
  orderLabel,
  pctText,
  useOrderCounters,
  useOrders,
  type OrderRow,
  type OrderViewKey,
} from './ordersApi';
import { problemText } from './purchasingApi';
import { LoadError } from '../components/LoadError';
import { PageHelp } from '../components/PageHelp';

/**
 * Achizitii › Comenzi (02.04, A3 4.5; macheta a3-01): comenzile la furnizori cu vederile „De aprobat”, „De trimis”, „Neconfirmate”, „Intarziate”,
 * procentul primit si facturat si alertele. „Primit” si „Facturat” vin din legaturile documentelor, separat.
 */
export function OrdersPage() {
  const navigate = useNavigate();
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Order.Manage') ?? false;
  const [view, setView] = useState<OrderViewKey>('all');
  const [search, setSearch] = useState('');
  const debounced = useDebounced(search);
  const paging = useListPage(JSON.stringify([view, debounced]));
  const current = useOrders({ view: OrderView[view], search: debounced, page: paging.page });
  const empty = settleList(current, paging, PAGE_SIZE);
  const rows = current.data?.rows ?? [];
  const counters = useOrderCounters();
  const open = counterCount(counters.data, OrderView.open);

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
      <CounterCards
        cards={[
          { key: 'toApprove', view: OrderView.toApprove, label: t('purch.order.view.toApprove'), tone: 'warn' },
          { key: 'toSend', view: OrderView.toSend, label: t('purch.order.view.toSend') },
          { key: 'unconfirmed', view: OrderView.unconfirmed, label: t('purch.order.view.unconfirmed'), tone: 'warn' },
          { key: 'overdue', view: OrderView.overdue, label: t('purch.order.view.overdue'), tone: 'bad' },
        ]}
        counters={counters}
        active={view}
        onPick={setView}
        noneText={t('purch.order.kpi.none')}
      />
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            maxLength={100}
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
        {empty && <p className="muted">{t('purch.order.none')}</p>}
        {current.data !== undefined && !empty && (
          <table className="simple" aria-busy={current.isFetching}>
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
        {current.data !== undefined && current.data.total > 0 && <Pager page={paging.page} total={current.data.total} onPage={paging.setPage} />}
        {open !== undefined && (
          <p className="muted small">
            {open === 0
              ? t('purch.order.count.zero')
              : t(open === 1 ? 'purch.order.count.one' : 'purch.order.count', { count: countText(open), total: counterTotals(counters.data, OrderView.open) })}
          </p>
        )}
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
