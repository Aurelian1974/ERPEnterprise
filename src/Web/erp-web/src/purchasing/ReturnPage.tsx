import { useState, useRef } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { isoToRo } from '../partners/partnerModel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { receiptKeys, receiptLabel } from './receiptsApi';
import { RETURN_STATUS_LABEL, RETURN_STATUS_PILL, ReturnStatus, returnApi, returnKeys, returnLabel, toSaveReturn, useReturn, useReturns } from './returnsApi';
import { LoadError } from '../components/LoadError';

/**
 * Returul la furnizor (02.04, A4 3.5, 4.11): liniile cu lotul, prețul cerut furnizorului și costul ieșirii (costul NIR-ului), NIR-ul sursă al fiecărei linii.
 * În ciornă cantitățile se pot micșora (cel mult cât a rămas nereturnat din lot); validarea scoate marfa din stoc și dă numărul din seria RT.
 */
export function ReturnPage() {
  const { id } = useParams();
  const returnId = Number(id);
  const valid = Number.isInteger(returnId) && returnId > 0;
  const detail = useReturn(valid ? returnId : undefined);
  const warehouses = useWarehouses('');
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const [quantities, setQuantities] = useState<Record<number, string>>({});
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  if (!valid)
    return (
      <div className="page">
        <p className="muted">{t('purch.return.notFound')}</p>
      </div>
    );
  if (detail.data === undefined)
    return (
      <div className="page">
        {detail.isError ? (
          <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  const ret = detail.data;
  const h = ret.header;
  const draft = h.status === ReturnStatus.draft;
  const dirty = Object.keys(quantities).length > 0;
  const warehouse = warehouses.data?.warehouses.find((w) => w.id === h.warehouseId);

  const run = async (work: () => Promise<unknown>, done: string, after?: () => void) => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      await work();
      await queryClient.invalidateQueries({ queryKey: returnKeys.all });
      await queryClient.invalidateQueries({ queryKey: receiptKeys.all });
      setQuantities({});
      notify(done);
      after?.();
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };
  const save = () => returnApi.save(toSaveReturn(ret, quantities));

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/retururi">{t('menu.returns.purch')}</Link> › {returnLabel(h.number, h.id)}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.return.heading', { number: returnLabel(h.number, h.id) })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={RETURN_STATUS_PILL[h.status] ?? 'pill'}>{t(RETURN_STATUS_LABEL[h.status] ?? 'purch.return.status.1')}</span>
          </div>
        </div>
      </div>
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.net')}</span>
            <span className="kpi-value">
              {moneyText(h.netAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.vat')}</span>
            <span className="kpi-value">{moneyText(h.vatAmountRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.cost')}</span>
            <span className="kpi-value">{moneyText(h.costAmountRon)}</span>
          </div>
        </div>
        <p className="muted small">
          {t('purch.return.meta', { warehouse: warehouse?.code ?? `#${h.warehouseId}`, date: isoToRo(h.returnDate), transaction: h.transactionCode })}
          {h.reason !== null && <> · {t('purch.return.reason', { reason: h.reason })}</>}
          {h.expectCreditNote && <> · {t('purch.return.expectCreditNote')}</>}
        </p>
        <ErrorBanner message={error} />
        <div className="actions">
          {draft && permissions.includes('Purch.Return.Edit') && (
            <button type="button" className="btn" disabled={busy || !dirty} onClick={() => void run(save, t('purch.return.saved'))}>
              {t('purch.return.act.save')}
            </button>
          )}
          {draft && permissions.includes('Purch.Return.Validate') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(async () => {
                  if (dirty) await save();
                  await returnApi.validate(h.id);
                }, t('purch.return.validated'))
              }
            >
              {t('purch.return.act.validate')}
            </button>
          )}
          {draft && permissions.includes('Purch.Return.Edit') && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() =>
                void run(
                  () => returnApi.cancel(h.id),
                  t('purch.return.cancelled'),
                  () => void navigate('/achizitii/retururi'),
                )
              }
            >
              {t('purch.return.act.cancel')}
            </button>
          )}
        </div>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col">{t('purch.return.col.lot')}</th>
              <th scope="col">{t('purch.receipt.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.return.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.price')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.net')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.cost')}
              </th>
              <th scope="col">{t('purch.return.col.receipt')}</th>
            </tr>
          </thead>
          <tbody>
            {ret.lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  <strong>{l.variantCode}</strong> {l.variantName}
                </td>
                <td className="small">{[l.lotCode, l.serialNo].filter(Boolean).join(' · ') || '—'}</td>
                <td>{l.uomCode}</td>
                <td className="num">
                  {draft && permissions.includes('Purch.Return.Edit') ? (
                    <input
                      className="cell-input num"
                      aria-label={t('purch.return.qtyOf', { item: l.variantCode })}
                      inputMode="decimal"
                      value={quantities[l.id] ?? qtyText(l.qty)}
                      onChange={(e) => setQuantities({ ...quantities, [l.id]: e.target.value })}
                    />
                  ) : (
                    qtyText(l.qty)
                  )}
                </td>
                <td className="num">{priceText(l.unitPrice)}</td>
                <td className="num">{moneyText(l.netAmountRon)}</td>
                <td className="num">{l.costAmountRon === null ? '—' : moneyText(l.costAmountRon)}</td>
                <td>
                  {l.sourceReceiptId === null ? (
                    '—'
                  ) : (
                    <Link to={`/achizitii/receptii/${l.sourceReceiptId}`}>{receiptLabel(l.sourceReceiptNumber, l.sourceReceiptId)}</Link>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {!draft && (
        <section className="card">
          <DocumentTrailPanel document={{ module: 'purch', documentType: 'Purchasing.SupplierReturn', documentId: h.id }} />
        </section>
      )}
    </div>
  );
}

/** Retururile la furnizor ale gestiunilor permise (A4 3.5), cele mai noi întâi. */
export function ReturnsPage() {
  const returns = useReturns();
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.returns.purch')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.return.list.title')}</h1>
          <div className="sub2">{t('purch.return.list.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        {returns.data === undefined ? (
          returns.isError ? (
            <LoadError message={problemText(returns.error)} onRetry={() => void returns.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : returns.data.length === 0 ? (
          <p className="muted">{t('purch.return.list.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.return.col.number')}</th>
                <th scope="col">{t('purch.return.col.date')}</th>
                <th scope="col">{t('purch.return.col.partner')}</th>
                <th scope="col">{t('purch.return.col.status')}</th>
                <th scope="col" className="num">
                  {t('purch.return.col.net')}
                </th>
              </tr>
            </thead>
            <tbody>
              {returns.data.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/achizitii/retururi/${r.id}`}>{returnLabel(r.number, r.id)}</Link>
                  </td>
                  <td>{isoToRo(r.returnDate)}</td>
                  <td>{r.partnerName}</td>
                  <td>
                    <span className={RETURN_STATUS_PILL[r.status] ?? 'pill'}>{t(RETURN_STATUS_LABEL[r.status] ?? 'purch.return.status.1')}</span>
                  </td>
                  <td className="num">{moneyText(r.netAmountRon)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}
