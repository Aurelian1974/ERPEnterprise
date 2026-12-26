import { useState } from 'react';
import { Link } from 'react-router';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { VariantPicker } from './LotPickers';
import { qtyToRo } from './lotsApi';
import {
  availabilityTotals,
  reservationStatusLabel,
  reservationStatusTone,
  sourceLabel,
  useAvailability,
  useReservations,
  ReservationKind,
} from './reservationsApi';
import { LoadError } from '../components/LoadError';

/**
 * Stocuri › Stoc › Disponibil (02.05, S5 3.1; macheta s5-01): un SKU pe toate gestiunile, cu stocul, nedisponibilul, rezervatul, disponibilul si
 * marfa in drum; alegerea unei gestiuni arata rezervarile ei pentru SKU.
 */
export function AvailabilityPage() {
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const availability = useAvailability(variant?.id);
  const rows = variant === undefined ? [] : (availability.data ?? []);
  const totals = availabilityTotals(rows);
  const reservations = useReservations(warehouse, variant?.id, true, false, warehouse !== undefined && variant !== undefined);
  const selected = rows.find((r) => r.warehouseId === warehouse);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.availability')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.availability')}</h1>
          <div className="sub2">{t('inv.avail.subtitle')}</div>
        </div>
        <div className="actions">
          <Link className="btn ghost" to="/stocuri/disponibil/proiectat">
            {t('menu.projected')}
          </Link>
        </div>
      </div>
      <section className="card">
        <div className="chips-row">
          <VariantPicker
            value={variant}
            onChange={(v) => {
              setVariant(v);
              setWarehouse(undefined);
            }}
          />
          <span className="muted small">{t('inv.avail.formula')}</span>
        </div>
        {availability.isError && <LoadError message={availability.error.message} onRetry={() => void availability.refetch()} />}
        {variant === undefined && <p className="muted">{t('inv.avail.chooseVariant')}</p>}
        {variant !== undefined && (
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('inv.avail.onHand')}</div>
              <div className="kpi-value">{qtyToRo(totals.onHand)}</div>
              <div className="muted small">{t('inv.avail.inWarehouses', { count: rows.length })}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.avail.unavailable')}</div>
              <div className="kpi-value">{qtyToRo(totals.unavailable)}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.avail.reserved')}</div>
              <div className="kpi-value">{qtyToRo(totals.reserved)}</div>
              <div className="muted small">{t('inv.avail.waitingCount', { qty: qtyToRo(totals.waiting) })}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('inv.avail.available')}</div>
              <div className="kpi-value">{qtyToRo(totals.available)}</div>
              <div className="muted small">{t('inv.avail.plusTransit', { qty: qtyToRo(totals.inTransit) })}</div>
            </div>
          </div>
        )}
        {variant !== undefined && rows.length === 0 && !availability.isFetching && !availability.isError && <p className="muted">{t('inv.avail.empty')}</p>}
        {rows.length > 0 && (
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.col.warehouse')}</th>
                <th scope="col" className="num">
                  {t('inv.avail.onHand')}
                </th>
                <th scope="col" className="num">
                  {t('inv.avail.unavailable')}
                </th>
                <th scope="col" className="num">
                  {t('inv.avail.reserved')}
                </th>
                <th scope="col" className="num">
                  {t('inv.avail.available')}
                </th>
                <th scope="col" className="num">
                  {t('inv.avail.inTransit')}
                </th>
                <th scope="col">{t('inv.avail.notes')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr
                  key={`${r.warehouseId}-${r.depotId ?? 0}`}
                  className={warehouse === r.warehouseId ? 'selected' : undefined}
                  onClick={() => setWarehouse(r.warehouseId)}
                >
                  <td>
                    <strong>{r.warehouseCode}</strong>
                    <div className="muted small">{r.warehouseName}</div>
                  </td>
                  <td className="num">{qtyToRo(r.onHand)}</td>
                  <td className="num">{qtyToRo(r.unavailable)}</td>
                  <td className="num">{qtyToRo(r.reserved)}</td>
                  <td className="num">
                    <strong>{qtyToRo(r.available)}</strong>
                  </td>
                  <td className="num">{qtyToRo(r.inTransitIn)}</td>
                  <td>
                    {r.isBlocked && <span className="pill bad">{t('inv.avail.blocked')}</span>}{' '}
                    {Number(r.waiting) > 0 && <span className="pill warn">{t('inv.avail.waitingCount', { qty: qtyToRo(r.waiting) })}</span>}
                  </td>
                </tr>
              ))}
              <tr>
                <td>
                  <strong>{t('inv.avail.total')}</strong>
                </td>
                <td className="num">
                  <strong>{qtyToRo(totals.onHand)}</strong>
                </td>
                <td className="num">
                  <strong>{qtyToRo(totals.unavailable)}</strong>
                </td>
                <td className="num">
                  <strong>{qtyToRo(totals.reserved)}</strong>
                </td>
                <td className="num">
                  <strong>{qtyToRo(totals.available)}</strong>
                </td>
                <td className="num">
                  <strong>{qtyToRo(totals.inTransit)}</strong>
                </td>
                <td />
              </tr>
            </tbody>
          </table>
        )}
      </section>
      {selected !== undefined && (
        <section className="card">
          <h2 className="form-title">{t('inv.avail.reservationsOf', { warehouse: selected.warehouseCode })}</h2>
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.res.reservation')}</th>
                <th scope="col">{t('inv.res.customer')}</th>
                <th scope="col">{t('inv.res.kind')}</th>
                <th scope="col" className="num">
                  {t('inv.res.reserved')}
                </th>
                <th scope="col" className="num">
                  {t('inv.res.waiting')}
                </th>
                <th scope="col">{t('inv.res.required')}</th>
                <th scope="col">{t('inv.res.statusCol')}</th>
              </tr>
            </thead>
            <tbody>
              {(reservations.data ?? []).map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/stocuri/rezervari?id=${r.id}`}>{sourceLabel(r, t('inv.res.manual'))}</Link>
                  </td>
                  <td>{r.partnerName ?? '—'}</td>
                  <td>{t(r.kind === ReservationKind.Firm ? 'inv.res.firm' : 'inv.res.tentative')}</td>
                  <td className="num">{qtyToRo(r.qtyReserved)}</td>
                  <td className="num">{qtyToRo(r.qtyWaiting)}</td>
                  <td>{isoToRo(r.requiredDate)}</td>
                  <td>
                    <span className={`pill ${reservationStatusTone(r.status)}`}>{t(reservationStatusLabel(r.status))}</span>
                  </td>
                </tr>
              ))}
              {(reservations.data ?? []).length === 0 && !reservations.isFetching && (
                <tr>
                  <td colSpan={7} className="muted">
                    {t('inv.res.empty')}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </section>
      )}
    </div>
  );
}
