import { useState, useRef } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { dateTimeText } from './OrderPage';
import { qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { NOTE_LABEL, NoteStatus, STATUS_LABEL, STATUS_PILL, receiptApi, receiptKeys, receiptLabel, useDeliveryNote } from './receiptsApi';
import { LoadError } from '../components/LoadError';

/**
 * Avizul furnizorului (02.04, A4 3.1, 4.1): documentul furnizorului inregistrat la sosire, cu liniile (restul din comanda corectat la cantitatile de pe aviz), cantitatea
 * primita si cea din NIR-uri in ciorna, comenzile si NIR-urile legate. Avizul nu misca stocul; se anuleaza doar daca n-are NIR.
 */
export function DeliveryNotePage() {
  const { id } = useParams();
  const noteId = Number(id);
  const valid = Number.isInteger(noteId) && noteId > 0;
  const note = useDeliveryNote(valid ? noteId : undefined);
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const can = useCurrentUser().data?.permissions.includes('Purch.DeliveryNote.Manage') ?? false;
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  if (!valid)
    return (
      <div className="page">
        <p className="muted">{t('purch.note.notFound')}</p>
      </div>
    );
  if (note.data === undefined)
    return (
      <div className="page">
        {note.isError ? (
          <LoadError message={problemText(note.error)} onRetry={() => void note.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  const { header: h, lines, orders, receipts } = note.data;
  const cancel = async () => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      await receiptApi.cancelNote(h.id);
      await queryClient.invalidateQueries({ queryKey: receiptKeys.notes });
      notify(t('purch.note.cancelled'));
      void navigate('/achizitii/receptii');
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/receptii">{t('menu.receipts.purch')}</Link> › {h.number}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.note.heading', { number: h.supplierDocNo })}</h1>
          <div className="sub2">
            {h.partnerName}{' '}
            <span className={h.status === NoteStatus.arrived ? 'pill warn' : h.status === NoteStatus.received ? 'pill ok' : 'pill info'}>
              {t(NOTE_LABEL[h.status] ?? 'purch.note.status.1')}
            </span>
          </div>
        </div>
      </div>
      <section className="card">
        <p className="muted small">
          {t('purch.note.meta', { number: h.number, date: isoToRo(h.supplierDocDate), arrived: dateTimeText(h.arrivedAt) })}
          {h.vehicleNo !== null && <> · {t('purch.note.vehicle', { vehicle: h.vehicleNo })}</>}
          {h.driverName !== null && <> · {t('purch.note.driver', { driver: h.driverName })}</>}
          {h.transportUit !== null && <> · UIT {h.transportUit}</>}
        </p>
        <ErrorBanner message={error} />
        <div className="actions">
          {h.status === NoteStatus.arrived && can && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => void cancel()}>
              {t('purch.note.act.cancel')}
            </button>
          )}
        </div>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col">{t('purch.receipt.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.note.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('purch.note.col.received')}
              </th>
              <th scope="col" className="num">
                {t('purch.note.col.draft')}
              </th>
              <th scope="col">{t('purch.note.col.lot')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  <strong>{l.variantCode}</strong> {l.variantName}
                </td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td className="num">{qtyText(l.receivedBase)}</td>
                <td className="num">{qtyText(l.draftBase)}</td>
                <td className="small">
                  {[l.declaredLotCode, l.declaredExpiryDate === null ? null : isoToRo(l.declaredExpiryDate)].filter(Boolean).join(' · ')}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {orders.length > 0 && (
          <p className="small">
            {t('purch.note.orders')}:{' '}
            {orders.map((o, i) => (
              <span key={o.orderId}>
                {i > 0 && ', '}
                <Link to={`/achizitii/comenzi/${o.orderId}`}>{o.number}</Link>
              </span>
            ))}
          </p>
        )}
        {receipts.length > 0 && (
          <p className="small">
            {t('purch.note.receipts')}:{' '}
            {receipts.map((r, i) => (
              <span key={r.receiptId}>
                {i > 0 && ', '}
                <Link to={`/achizitii/receptii/${r.receiptId}`}>{receiptLabel(r.number, r.receiptId)}</Link>{' '}
                <span className={STATUS_PILL[r.status] ?? 'pill'}>{t(STATUS_LABEL[r.status] ?? 'purch.receipt.status.1')}</span>
              </span>
            ))}
          </p>
        )}
      </section>
    </div>
  );
}
