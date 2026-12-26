import { Link, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { dateTimeText } from './OrderPage';
import { qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { NOTE_LABEL, NoteStatus, STATUS_LABEL, STATUS_PILL, receiptApi, receiptKeys, receiptLabel, useDeliveryNote } from './receiptsApi';
import { trailKeys } from './trailApi';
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
  return <NoteBody key={note.data.header.id} note={note.data} />;
}

function NoteBody({ note }: { readonly note: NonNullable<ReturnType<typeof useDeliveryNote>['data']> }) {
  const { header: h, lines, orders, receipts } = note;
  const leave = useLeave();
  const can = useCurrentUser().data?.permissions.includes('Purch.DeliveryNote.Manage') ?? false;
  const { error, busy, run } = useServerAction(receiptKeys.notes, trailKeys.all);
  const cancel = async () => {
    if (await run(() => receiptApi.cancelNote(h.id), 'purch.note.cancelled')) leave('/achizitii/receptii');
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
