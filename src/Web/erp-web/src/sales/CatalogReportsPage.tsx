import { useState } from 'react';
import { Link } from 'react-router';
import { DateInput } from '../components/DateInput';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import {
  AGE_BUCKETS,
  CATALOG_REPORTS,
  NO_FILTERS,
  SALES_REPORT_CODE,
  ignoreFilters,
  isNoFilters,
  monthRange,
  useCustomerAbc,
  useCustomerActivity,
  useCustomerPriceHistory,
  useDeliveredNotInvoiced,
  useOrderBook,
  usePromotionsReport,
  type CatalogReport,
} from './analysisApi';
import { SAVED_VIEWS, SavedViews } from '../reports/SavedViews';
import { dateText, errorText, moneyText, numberText } from './salesApi';

// Vânzări › Rapoarte › Alte rapoarte (02.03, V7 10): comenzile deschise, livrat nefacturat, clienții ABC, clienții inactivi și în scădere, istoricul
// prețurilor pe client, promoțiile și discounturile. Fiecare filă își cere datele doar când e deschisă.

const pct = (value: number | string | null | undefined) => (value == null ? '—' : `${numberText(value)} %`);
const state = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

function Period({ from, to, onChange }: { readonly from: string; readonly to: string; readonly onChange: (from: string, to: string) => void }) {
  return (
    <>
      <label className="inline-field">
        {t('sales.an.from')} <DateInput value={from} onChange={(v) => onChange(v ?? '', to)} aria-label={t('sales.an.from')} />
      </label>
      <label className="inline-field">
        {t('sales.an.to')} <DateInput value={to} onChange={(v) => onChange(from, v ?? '')} aria-label={t('sales.an.to')} />
      </label>
    </>
  );
}

function OrderBook() {
  const q = useOrderBook(true);
  const r = q.data;
  if (r === undefined) return state(q);
  return (
    <>
      <p className="muted small">
        {t('sales.cr.orderBook.summary', { orders: r.rows.length, amount: moneyText(r.openAmountRon), late: r.lateOrders, blocked: r.blockedOrders })}
      </p>
      {r.rows.length === 0 ? (
        <p className="muted">{t('sales.cr.orderBook.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.cr.col.order')}</th>
              <th scope="col">{t('sales.cr.col.date')}</th>
              <th scope="col">{t('sales.an.col.customer')}</th>
              <th scope="col">{t('sales.cr.col.agent')}</th>
              <th scope="col" className="num">
                {t('sales.cr.col.openLines')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.openAmount')}
              </th>
              <th scope="col">{t('sales.cr.col.promised')}</th>
              <th scope="col">{t('sales.cr.col.blocks')}</th>
            </tr>
          </thead>
          <tbody>
            {r.rows.map((o) => (
              <tr key={o.orderId}>
                <td>
                  <Link to={`/vanzari/comenzi/${o.orderId}`}>{o.number ?? `#${o.orderId}`}</Link>
                </td>
                <td>{dateText(o.docDate)}</td>
                <td>{o.partnerName}</td>
                <td>{o.agentName ?? '—'}</td>
                <td className="num">{o.openLines}</td>
                <td className="num">{moneyText(o.openAmountRon)}</td>
                <td>
                  {o.nextDate === null ? '—' : dateText(o.nextDate)}
                  {o.isLate && (
                    <>
                      {' '}
                      <span className="pill bad">{t('sales.cr.late')}</span>
                    </>
                  )}
                </td>
                <td>
                  {o.creditHold && <span className="pill warn">{t('sales.cr.creditHold')}</span>}{' '}
                  {o.advanceHold && <span className="pill warn">{t('sales.cr.advanceHold')}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

function Uninvoiced() {
  const q = useDeliveredNotInvoiced(true);
  const r = q.data;
  if (r === undefined) return state(q);
  return (
    <>
      <div className="kpi-row">
        {AGE_BUCKETS.map((b) => {
          const bucket = r.buckets.find((x) => x.bucket === b);
          return (
            <div key={b} className="kpi">
              <div className="kpi-label">{t(`sales.cr.age.${b}` as TextKey)}</div>
              <div className="kpi-value">{moneyText(bucket?.netAmountRon ?? 0)}</div>
              <div className="muted small">{t('sales.cr.notes', { count: bucket?.notes ?? 0 })}</div>
            </div>
          );
        })}
      </div>
      {r.pastMonthNotes > 0 && <p className="pill bad">{t('sales.cr.uninvoiced.pastMonth', { count: r.pastMonthNotes })}</p>}
      {r.rows.length === 0 ? (
        <p className="muted">{t('sales.cr.uninvoiced.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.cr.col.note')}</th>
              <th scope="col">{t('sales.cr.col.date')}</th>
              <th scope="col">{t('sales.an.col.customer')}</th>
              <th scope="col" className="num">
                {t('sales.cr.col.age')}
              </th>
              <th scope="col" className="num">
                {t('sales.an.col.net')}
              </th>
              <th scope="col">{t('sales.cr.col.deadline')}</th>
            </tr>
          </thead>
          <tbody>
            {r.rows.map((n) => (
              <tr key={n.deliveryNoteId}>
                <td>
                  <Link to={`/vanzari/avize/${n.deliveryNoteId}`}>{n.number}</Link>
                </td>
                <td>{dateText(n.docDate)}</td>
                <td>{n.partnerName}</td>
                <td className="num">{n.ageDays}</td>
                <td className="num">{moneyText(n.netAmountRon)}</td>
                <td>
                  <span className={n.alertKind === 2 ? 'pill bad' : n.alertKind === 1 ? 'pill warn' : undefined}>{dateText(n.legalDeadline)}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

function Abc({ from, to }: { readonly from: string; readonly to: string }) {
  const q = useCustomerAbc(from, to, true);
  const r = q.data;
  if (r === undefined) return state(q);
  return (
    <>
      <p className="muted small">
        {t('sales.cr.abc.summary', { a: r.classA, b: r.classB, c: r.classC, pa: numberText(r.classAPct), pb: numberText(r.classBPct) })}
      </p>
      {r.rows.length === 0 ? (
        <p className="muted">{t('sales.an.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.an.col.customer')}</th>
              <th scope="col" className="num">
                {t('sales.an.col.net')}
              </th>
              {r.showsMargin && (
                <th scope="col" className="num">
                  {t('sales.an.col.margin')}
                </th>
              )}
              <th scope="col" className="num">
                {t('sales.cr.col.share')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.cumulative')}
              </th>
              <th scope="col">{t('sales.cr.col.class')}</th>
            </tr>
          </thead>
          <tbody>
            {r.rows.map((c) => (
              <tr key={c.partnerId}>
                <td>{c.partnerName}</td>
                <td className="num">{moneyText(c.netAmountRon)}</td>
                {r.showsMargin && <td className="num">{moneyText(c.marginRon)}</td>}
                <td className="num">{pct(c.sharePct)}</td>
                <td className="num">{pct(c.cumulativePct)}</td>
                <td>
                  <span className={c.class === 'A' ? 'pill ok' : c.class === 'B' ? 'pill warn' : 'pill'}>{c.class}</span>
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">{t('sales.an.total')}</th>
              <td className="num">{moneyText(r.netAmountRon)}</td>
              <td colSpan={r.showsMargin ? 4 : 3} />
            </tr>
          </tfoot>
        </table>
      )}
    </>
  );
}

function Activity({ from, to }: { readonly from: string; readonly to: string }) {
  const q = useCustomerActivity(from, to, true);
  const r = q.data;
  if (r === undefined) return state(q);
  return (
    <>
      <p className="muted small">{t('sales.cr.activity.summary', { days: r.inactiveCustomerDays, pct: numberText(r.decliningCustomerPct) })}</p>
      {r.rows.length === 0 ? (
        <p className="muted">{t('sales.cr.activity.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.an.col.customer')}</th>
              <th scope="col">{t('sales.cr.col.lastOrder')}</th>
              <th scope="col">{t('sales.cr.col.lastInvoice')}</th>
              <th scope="col" className="num">
                {t('sales.cr.col.daysInactive')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.period')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.lastYear')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.change')}
              </th>
              <th scope="col">{t('sales.cr.col.signal')}</th>
            </tr>
          </thead>
          <tbody>
            {r.rows.map((c) => (
              <tr key={c.partnerId}>
                <td>{c.partnerName}</td>
                <td>{c.lastOrderDate === null ? '—' : dateText(c.lastOrderDate)}</td>
                <td>{c.lastInvoiceDate === null ? '—' : dateText(c.lastInvoiceDate)}</td>
                <td className="num">{c.daysInactive ?? '—'}</td>
                <td className="num">{moneyText(c.netAmountRon)}</td>
                <td className="num">{moneyText(c.prevNetAmountRon)}</td>
                <td className="num">{pct(c.changePct)}</td>
                <td>
                  {c.isInactive && <span className="pill bad">{t('sales.cr.inactive')}</span>}{' '}
                  {c.isDeclining && <span className="pill warn">{t('sales.cr.declining')}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

function Prices({ from, to }: { readonly from: string; readonly to: string }) {
  const [partner, setPartner] = useState<{ id: number; name: string }>();
  const q = useCustomerPriceHistory(partner?.id, from, to, true);
  const r = q.data;
  return (
    <>
      <div className="toolbar">
        <PartnerPicker value={partner} onChange={setPartner} placeholder={t('sales.cr.prices.choose')} />
      </div>
      {partner === undefined ? (
        <p className="muted">{t('sales.cr.prices.hint')}</p>
      ) : r === undefined ? (
        state(q)
      ) : r.rows.length === 0 ? (
        <p className="muted">{t('sales.cr.prices.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.an.col.item')}</th>
              <th scope="col">{t('sales.cr.col.date')}</th>
              <th scope="col">{t('sales.cr.col.invoice')}</th>
              <th scope="col" className="num">
                {t('sales.an.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.invoicedPrice')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.netPriceRon')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.listNow')}
              </th>
              <th scope="col" className="num">
                {t('sales.cr.col.diff')}
              </th>
            </tr>
          </thead>
          <tbody>
            {r.rows.map((p, i) => (
              <tr key={`${p.invoiceId}-${p.itemVariantId}-${i}`}>
                <td>
                  {p.variantCode} · {p.variantName}
                </td>
                <td>{dateText(p.docDate)}</td>
                <td>
                  <Link to={`/vanzari/facturi/${p.invoiceId}`}>{p.number ?? `#${p.invoiceId}`}</Link>
                </td>
                <td className="num">{numberText(p.qtyBase)}</td>
                <td className="num">
                  {numberText(p.unitPrice)} {p.currencyCode}
                </td>
                <td className="num">{numberText(p.netPriceRon)}</td>
                <td className="num">{p.listPriceNow === null ? '—' : numberText(p.listPriceNow)}</td>
                <td className="num">{pct(p.diffPct)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

function Promotions({ from, to }: { readonly from: string; readonly to: string }) {
  const q = usePromotionsReport(from, to, true);
  const r = q.data;
  if (r === undefined) return state(q);
  return r.rows.length === 0 ? (
    <p className="muted">{t('sales.cr.promotions.empty')}</p>
  ) : (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('sales.cr.col.rule')}</th>
          <th scope="col" className="num">
            {t('sales.cr.col.documents')}
          </th>
          <th scope="col" className="num">
            {t('sales.cr.col.discount')}
          </th>
          <th scope="col" className="num">
            {t('sales.an.col.net')}
          </th>
          {r.showsMargin && (
            <>
              <th scope="col" className="num">
                {t('sales.an.col.margin')}
              </th>
              <th scope="col" className="num">
                {t('sales.an.col.marginPct')}
              </th>
            </>
          )}
        </tr>
      </thead>
      <tbody>
        {r.rows.map((p) => (
          <tr key={p.discountRuleId}>
            <td>
              {p.code} · {p.name}
              {p.isPromotion && (
                <>
                  {' '}
                  <span className="pill ok">{t('sales.cr.promotion')}</span>
                </>
              )}
            </td>
            <td className="num">{p.documents}</td>
            <td className="num">{moneyText(p.discountAmountRon)}</td>
            <td className="num">{moneyText(p.netAmountRon)}</td>
            {r.showsMargin && (
              <>
                <td className="num">{moneyText(p.marginRon)}</td>
                <td className="num">{pct(p.marginPct)}</td>
              </>
            )}
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr>
          <th scope="row">{t('sales.an.total')}</th>
          <td />
          <td className="num">{moneyText(r.discountAmountRon)}</td>
          <td className="num">{moneyText(r.netAmountRon)}</td>
          {r.showsMargin && <td colSpan={2} />}
        </tr>
      </tfoot>
    </table>
  );
}

/** Vânzări › Rapoarte › Alte rapoarte (02.03, V7 10). */
/** Rapoartele din catalog care se pot programa pe e-mail (vizualizare salvată, fără filtre proprii). */
const SCHEDULED: Partial<Record<CatalogReport, string>> = {
  orderBook: SALES_REPORT_CODE.orderBook,
  uninvoiced: SALES_REPORT_CODE.uninvoiced,
  abc: SALES_REPORT_CODE.abc,
  activity: SALES_REPORT_CODE.activity,
};

export function SalesCatalogReportsPage() {
  const month = monthRange(todayIso());
  const [tab, setTab] = useState<CatalogReport>('orderBook');
  const [range, setRange] = useState({ from: `${month.year}-01-01`, to: todayIso() });
  const dated = tab === 'abc' || tab === 'activity' || tab === 'prices' || tab === 'promotions';
  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('sales.an.reports')} › {t('menu.salesCatalogReports')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesCatalogReports')}</h1>
          <div className="sub2">{t('sales.cr.subtitle')}</div>
        </div>
      </div>
      <div className="tabs" role="tablist" aria-label={t('menu.salesCatalogReports')}>
        {CATALOG_REPORTS.map((key) => (
          <button
            key={key}
            type="button"
            role="tab"
            aria-selected={tab === key}
            className={tab === key ? 'tab on' : 'tab'}
            onClick={() => unsavedChanges.whenDiscarded(() => setTab(key), SAVED_VIEWS)}
          >
            {t(`sales.cr.tab.${key}` as TextKey)}
          </button>
        ))}
      </div>
      {SCHEDULED[tab] !== undefined && <SavedViews key={tab} reportCode={SCHEDULED[tab]} state={NO_FILTERS} onApply={ignoreFilters} isState={isNoFilters} />}
      <section className="card">
        {dated && (
          <div className="toolbar">
            <Period from={range.from} to={range.to} onChange={(from, to) => setRange({ from, to })} />
          </div>
        )}
        {tab === 'orderBook' && <OrderBook />}
        {tab === 'uninvoiced' && <Uninvoiced />}
        {tab === 'abc' && <Abc from={range.from} to={range.to} />}
        {tab === 'activity' && <Activity from={range.from} to={range.to} />}
        {tab === 'prices' && <Prices from={range.from} to={range.to} />}
        {tab === 'promotions' && <Promotions from={range.from} to={range.to} />}
        <p className="muted small">{t(`sales.cr.help.${tab}` as TextKey)}</p>
      </section>
    </div>
  );
}
