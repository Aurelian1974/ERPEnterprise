import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { LoadError } from '../components/LoadError';
import { t } from '../i18n';
import { OrderStatus, QuoteStatus, docLabel, useQuotes, useSalesOrders } from './documentsApi';
import { dateText, errorText, moneyText } from './salesApi';

interface Item {
  readonly key: string;
  readonly kind: 'quote' | 'order';
  readonly id: number;
  readonly label: string;
  readonly partner: string;
  readonly agent: string | null;
  readonly date: string;
  readonly amount: number;
  readonly currency: string;
  readonly reason: string;
}

/**
 * Vanzari › Aprobari (v3-11): ofertele si comenzile care asteapta aprobarea pe valoare sau pe conditii, cu motivul;
 * decizia se ia in fisa documentului, unde se vad nivelul cerut, istoricul si comentariul.
 */
export function SalesApprovalsPage() {
  const navigate = useNavigate();
  const [kind, setKind] = useState<'all' | 'quote' | 'order'>('all');
  const quotes = useQuotes({ status: QuoteStatus.pending });
  const pending = useSalesOrders({ status: OrderStatus.pending });
  const holds = useSalesOrders({ onlyHolds: true });
  const failed = quotes.isError ? quotes : pending.isError ? pending : holds.isError ? holds : undefined;
  const loading = quotes.data === undefined || pending.data === undefined || holds.data === undefined;

  const items: Item[] = [
    ...(quotes.data ?? []).map((q) => ({
      key: `q${q.id}`,
      kind: 'quote' as const,
      id: q.id,
      label: docLabel('OV', q.number, q.id),
      partner: q.partnerName,
      agent: q.salesAgentName,
      date: q.docDate,
      amount: q.maxNetAmount,
      currency: q.currencyCode,
      reason: t('sales.appr.reason.quote'),
    })),
    ...[...(pending.data ?? []), ...(holds.data ?? []).filter((o) => o.approvalHold && o.status !== OrderStatus.pending)].map((o) => ({
      key: `o${o.id}`,
      kind: 'order' as const,
      id: o.id,
      label: docLabel('CV', o.number, o.id),
      partner: o.partnerName,
      agent: o.salesAgentName,
      date: o.docDate,
      amount: o.netAmount,
      currency: o.currencyCode,
      reason: t(o.approvalHold ? 'sales.appr.reason.revision' : 'sales.appr.reason.order'),
    })),
  ].filter((x) => kind === 'all' || x.kind === kind);
  const path = (x: Item) => (x.kind === 'quote' ? `/vanzari/oferte/${x.id}` : `/vanzari/comenzi/${x.id}`);

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesApprovals')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.appr.pageTitle')}</h1>
          <div className="sub2">{t('sales.appr.pageSubtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
          {(['all', 'quote', 'order'] as const).map((k) => (
            <button key={k} type="button" className={kind === k ? 'chip on' : 'chip'} aria-pressed={kind === k} onClick={() => setKind(k)}>
              {t(`sales.appr.filter.${k}`)}
            </button>
          ))}
        </div>
        {failed !== undefined && <LoadError message={errorText(failed.error)} onRetry={() => void failed.refetch()} />}
        {failed === undefined && loading && (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
        {!loading && items.length === 0 && <p className="muted">{t('sales.appr.nothing')}</p>}
        {items.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.appr.col.document')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.agent')}</th>
                <th scope="col">{t('sales.doc.docDate')}</th>
                <th scope="col">{t('sales.appr.col.reason')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.col.value')}
                </th>
              </tr>
            </thead>
            <tbody>
              {items.map((x) => (
                <tr key={x.key} className="clickable" onClick={() => void navigate(path(x))}>
                  <td>
                    <Link to={path(x)} onClick={(e) => e.stopPropagation()}>
                      {x.label}
                    </Link>
                  </td>
                  <td>{x.partner}</td>
                  <td>{x.agent ?? '—'}</td>
                  <td>{dateText(x.date)}</td>
                  <td>{x.reason}</td>
                  <td className="num">
                    {moneyText(x.amount)} <span className="muted small">{x.currency}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.appr.pageHelp')}</p>
      </section>
    </div>
  );
}
