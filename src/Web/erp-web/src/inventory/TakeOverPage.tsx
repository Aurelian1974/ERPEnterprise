import { addDecimals, compareDecimals, decimalText, isDecimalText, subtractDecimals } from '../format/money';
import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { quantityForApi } from './inventoryApi';
import { qtyToRo } from './lotsApi';
import { reservationKeys, reservationsApi, sourceLabel, takeOverCandidates, useReservation, useReservations } from './reservationsApi';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

/**
 * Stocuri › Stoc › Rezervari › Preluare (02.05, S5 3.5; decizia 5; macheta s5-05): marfa rezervata pentru o comanda trece la o comanda urgenta, doar cu
 * dreptul Inv.Reservation.Override si cu motiv; rezervarea sursa trece in asteptare pentru cantitatea pierduta, iar agentul ei e notificat.
 */
export function TakeOverPage() {
  const [params] = useSearchParams();
  const targetId = params.get('target') === null ? undefined : Number(params.get('target'));
  const target = useReservation(targetId);
  const r = target.data?.reservation;
  const list = useReservations(r?.warehouseId, r?.itemVariantId, true, false, r !== undefined);
  const candidates = r === undefined ? [] : takeOverCandidates(r, list.data ?? []);
  const [sourceId, setSourceId] = useState<number | undefined>();
  /** Cantitatea scrisă de mână; până atunci se propune cât se poate prelua de la rezervarea aleasă. */
  const [typedQty, setQty] = useState<string | undefined>();
  const [reason, setReason] = useState('');
  const { run } = useToastAction(reservationKeys.all);
  const navigate = useNavigate();
  const canTakeOver = useStockRights()('Reservation.Override');
  const source = candidates.find((c) => c.id === sourceId);
  // O rezervare care nu mai e în listă nu se mai poate prelua, deci alegerea ei nu e o modificare.
  const guard = useDraftGuard([source?.id, typedQty, reason]);
  const proposedQty =
    source === undefined || r === undefined
      ? ''
      : decimalText(addDecimals(compareDecimals(source.qtyReserved, r.qtyWaiting) <= 0 ? source.qtyReserved : r.qtyWaiting));
  const qty = typedQty ?? proposedQty;
  const qtyApi = quantityForApi(qty);
  const valid = isDecimalText(qtyApi);
  const ready = r !== undefined && source !== undefined && valid && compareDecimals(qtyApi) > 0 && reason.trim() !== '';

  if (targetId === undefined) {
    return (
      <div className="page">
        <p className="muted">
          {t('inv.take.noTarget')} <Link to="/stocuri/rezervari">{t('menu.reservations')}</Link>
        </p>
      </div>
    );
  }

  const submit = async () => {
    if (!ready) {
      return;
    }
    const done = await run(
      () => reservationsApi.takeOver(r.id, source.id, qtyApi, reason.trim()),
      () => t('inv.take.done', { qty: qtyToRo(qtyApi), from: sourceLabel(source, t('inv.res.manual')) }),
      guard.markClean,
    );
    if (done === true) {
      void navigate(`/stocuri/rezervari?id=${r.id}`);
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.reservations')} › {t('inv.take.crumb')}
      </div>
      <div className="head">
        <div>
          <h1>{t('inv.take.title')}</h1>
          <div className="sub2">{t('inv.take.subtitle')}</div>
        </div>
      </div>
      {target.isError && <LoadError message={target.error.message} onRetry={() => void target.refetch()} />}
      {r !== undefined && (
        <>
          <section className="card">
            <h2 className="form-title">
              {t('inv.take.forOrder')} {sourceLabel(r, t('inv.res.manual'))}
            </h2>
            <p className="muted">
              {[
                r.partnerName,
                `${qtyToRo(r.qtyRequested)} ${r.variantCode}`,
                r.warehouseCode,
                `${t('inv.res.required')} ${isoToRo(r.requiredDate)}`,
                t('inv.avail.waitingCount', { qty: qtyToRo(r.qtyWaiting) }),
              ]
                .filter(Boolean)
                .join(' · ')}
            </p>
          </section>
          <section className="card">
            <h2 className="form-title">{t('inv.take.candidates')}</h2>
            {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
            <table className="inline-table">
              <thead>
                <tr>
                  <th scope="col" />
                  <th scope="col">{t('inv.res.reservation')}</th>
                  <th scope="col">{t('inv.res.customer')}</th>
                  <th scope="col" className="num">
                    {t('inv.res.reserved')}
                  </th>
                  <th scope="col">{t('inv.res.required')}</th>
                  <th scope="col" className="num">
                    {t('inv.wait.priority')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {candidates.map((c) => (
                  <tr key={c.id} className={sourceId === c.id ? 'selected' : undefined} onClick={() => setSourceId(c.id)}>
                    <td>
                      <input
                        type="radio"
                        name="source"
                        aria-label={sourceLabel(c, t('inv.res.manual'))}
                        checked={sourceId === c.id}
                        onChange={() => setSourceId(c.id)}
                      />
                    </td>
                    <td>{sourceLabel(c, t('inv.res.manual'))}</td>
                    <td>{c.partnerName ?? '—'}</td>
                    <td className="num">{qtyToRo(c.qtyReserved)}</td>
                    <td>{isoToRo(c.requiredDate)}</td>
                    <td className="num">{c.priority}</td>
                  </tr>
                ))}
                {list.data !== undefined && candidates.length === 0 && !list.isFetching && (
                  <tr>
                    <td colSpan={6} className="muted">
                      {t('inv.take.none')}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
            <div className="form-grid">
              <label className="picker">
                <span className="muted small">{t('inv.take.qty')}</span>
                <input className="cell-input num" value={qty} onChange={(e) => setQty(e.target.value)} aria-label={t('inv.take.qty')} />
              </label>
              <label className="picker">
                <span className="muted small">{t('inv.take.reason')}</span>
                <input className="cell-input" value={reason} onChange={(e) => setReason(e.target.value)} aria-label={t('inv.take.reason')} />
              </label>
            </div>
            <p className="muted small">{t('inv.take.order')}</p>
          </section>
          {source !== undefined && qtyApi !== null && (
            <section className="card">
              <h2 className="form-title">{t('inv.take.effect')}</h2>
              <ul>
                <li>{t('inv.take.effectTarget', { order: sourceLabel(r, t('inv.res.manual')), qty: qtyToRo(qtyApi) })}</li>
                <li>
                  {t('inv.take.effectSource', {
                    order: sourceLabel(source, t('inv.res.manual')),
                    reserved: valid ? qtyToRo(subtractDecimals(source.qtyReserved, qtyApi)) : '—',
                    waiting: valid ? qtyToRo(addDecimals(source.qtyWaiting, qtyApi)) : '—',
                  })}
                </li>
                <li>{t('inv.take.effectNotify', { order: sourceLabel(source, t('inv.res.manual')) })}</li>
              </ul>
              <div className="chips-row">
                {canTakeOver && (
                  <button type="button" className="btn" disabled={!ready} onClick={() => void submit()}>
                    {t('inv.take.submit')}
                  </button>
                )}
                <button
                  type="button"
                  className="btn ghost"
                  onClick={() => {
                    guard.markClean();
                    void navigate(`/stocuri/rezervari?id=${r.id}`);
                  }}
                >
                  {t('common.cancel')}
                </button>
              </div>
            </section>
          )}
        </>
      )}
    </div>
  );
}
