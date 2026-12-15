import { useState, useRef } from 'react';
import { Link, useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { OrderScreen } from './OrderPage';
import { OrderStatus, moneyText, orderApi, orderKeys, orderLabel, sendRoute, useOrderSupplierTerms, type OrderDetail } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';

/**
 * Achizitii › Comenzi › Trimite (02.04, A3 4.3; macheta a3-03): ce pleaca la furnizor — PDF-ul comenzii cu codurile furnizorului si emailul din outbox.
 * Starea devine „Trimisa” in aceeasi tranzactie cu emailul; fara adresa de email comanda se marcheaza doar trimisa (transmisa telefonic).
 */
export function OrderSendPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.send.heading', { number: orderLabel(o.header.number, o.header.id) })} crumb="purch.order.send.crumb">
      {(order) => <SendBody order={order} />}
    </OrderScreen>
  );
}

function SendBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const [error, setError] = useState<string | undefined>();
  const terms = useOrderSupplierTerms(h.partnerId);
  const { route, recipient } = sendRoute(h.supplierEmail, terms.data);
  const sendable = h.status === OrderStatus.approved;
  const number = orderLabel(h.number, h.id);

  const send = async () => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      await orderApi.send(h.id);
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
      notify(t('purch.order.send.done', { number }));
      void navigate(`/achizitii/comenzi/${h.id}`);
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  return (
    <>
      <p className="sub2">{t('purch.order.send.subtitle')}</p>
      {!sendable && <p className="banner warn">{t('purch.order.send.notApproved')}</p>}
      <div className="split">
        <section className="card" aria-labelledby="pdf-title">
          <h2 id="pdf-title">{t('purch.order.send.pdf')}</h2>
          <p className="muted small">{t('purch.order.send.pdfNote', { language: h.language === 'en' ? 'English' : 'română' })}</p>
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
                <th scope="col">{t('purch.order.col.requested')}</th>
                <th scope="col" className="num">
                  {t('purch.order.col.price')}
                </th>
                <th scope="col" className="num">
                  {t('purch.order.col.value')}
                </th>
              </tr>
            </thead>
            <tbody>
              {order.lines.map((l) => (
                <tr key={l.id}>
                  <td>{l.lineNumber}</td>
                  <td>
                    <strong>{l.variantCode}</strong> {l.variantName}
                  </td>
                  <td>{l.supplierItemCode ?? '—'}</td>
                  <td>{l.uomCode}</td>
                  <td className="num">{qtyText(l.qty)}</td>
                  <td className="small">{l.schedules.map((s) => isoToRo(s.requestedDate)).join(', ')}</td>
                  <td className="num">{priceText(l.unitPrice)}</td>
                  <td className="num">{moneyText(l.netAmount)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <td colSpan={7}>{t('purch.order.netTotal', { currency: h.currencyCode })}</td>
                <td className="num">{moneyText(h.netAmount)}</td>
              </tr>
              <tr>
                <td colSpan={7}>{t('purch.order.vat')}</td>
                <td className="num">{moneyText(h.vatAmount)}</td>
              </tr>
              <tr>
                <td colSpan={7}>
                  <strong>{t('purch.order.total')}</strong>
                </td>
                <td className="num">
                  <strong>{moneyText(h.totalAmount)}</strong>
                </td>
              </tr>
            </tfoot>
          </table>
          <p className="muted small">{t('purch.order.send.terms', { term: h.paymentTermDays, incoterm: h.incoterm ?? '—' })}</p>
        </section>
        <section className="card" aria-labelledby="mail-title">
          <h2 id="mail-title">{t('purch.order.send.email')}</h2>
          <p className="muted small">{t('purch.order.send.emailNote')}</p>
          <dl className="order-kv">
            <dt>{t('purch.order.send.to')}</dt>
            <dd>
              {route === 'email' ? (
                recipient
              ) : (
                <span className="pill info">{t(route === 'offline' ? 'purch.order.send.offline' : 'purch.order.send.noEmail')}</span>
              )}
            </dd>
            <dt>{t('purch.order.send.subject')}</dt>
            <dd>{t('purch.order.send.subjectText', { number })}</dd>
            <dt>{t('purch.order.send.attachments')}</dt>
            <dd>{route === 'offline' ? t('purch.order.send.noAttachment') : `${number.replace(/\s+/g, '')}_rev${h.revision}.pdf`}</dd>
            <dt>{t('purch.order.send.confirmation')}</dt>
            <dd>{h.confirmationRequired ? t('purch.order.send.confirmationRequired') : t('purch.order.send.confirmationOptional')}</dd>
          </dl>
          {route === 'offline' && (
            <p className="banner info">
              {t('purch.order.send.offlineNote')} <Link to={`/achizitii/comenzi/${h.id}/editeaza`}>{t('purch.order.act.edit')}</Link>
            </p>
          )}
          <ErrorBanner message={error} />
          <div className="actions">
            <Link className="btn" to={`/achizitii/comenzi/${h.id}`}>
              {t('common.cancel')}
            </Link>
            <button type="button" className="btn primary" disabled={busy || !sendable} onClick={() => void send()}>
              {t(route === 'offline' ? 'purch.order.send.markSent' : 'purch.order.act.send')}
            </button>
          </div>
        </section>
      </div>
    </>
  );
}
