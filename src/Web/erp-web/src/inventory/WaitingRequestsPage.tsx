import { useState } from 'react';
import { Link } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { VariantPicker, WarehouseSelect } from './LotPickers';
import { qtyToRo } from './lotsApi';
import { reservationKeys, reservationsApi, reservationStatusLabel, reservationStatusTone, sourceLabel, useReservations } from './reservationsApi';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';

/**
 * Stocuri › Stoc › Cereri in asteptare (02.05, S5 3.3; macheta s5-03): partea cererilor ferme care nu a putut fi rezervata, in ordinea alocarii
 * (prioritate, data ceruta); alocarea automata le acopera la intrari, iar de aici se aloca manual (si cand alocarea automata e oprita).
 */
export function WaitingRequestsPage() {
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const list = useReservations(warehouse, variant?.id, true, true);
  const rows = list.data ?? [];
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const today = todayIso();

  const allocate = async (id: number) => {
    try {
      const result = await reservationsApi.allocate(id);
      await queryClient.invalidateQueries({ queryKey: reservationKeys.all });
      notify(Number(result.reservation.qtyWaiting) === 0 ? t('inv.wait.covered') : t('inv.wait.partly', { qty: qtyToRo(result.reservation.qtyWaiting) }));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.waitingRequests')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.waitingRequests')}</h1>
          <div className="sub2">{t('inv.wait.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="chips-row">
          <VariantPicker value={variant} onChange={setVariant} />
          <WarehouseSelect value={warehouse} onChange={setWarehouse} />
          <span className="muted small">{t('inv.wait.hint')}</span>
        </div>
        {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col">{t('inv.wait.request')}</th>
              <th scope="col">{t('inv.res.customer')}</th>
              <th scope="col">{t('inv.wait.sku')}</th>
              <th scope="col">{t('inv.col.warehouse')}</th>
              <th scope="col" className="num">
                {t('inv.wait.missing')}
              </th>
              <th scope="col" className="num">
                {t('inv.wait.priority')}
              </th>
              <th scope="col">{t('inv.res.required')}</th>
              <th scope="col">{t('inv.res.statusCol')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/stocuri/rezervari?id=${r.id}`}>{sourceLabel(r, t('inv.res.manual'))}</Link>
                </td>
                <td>{r.partnerName ?? '—'}</td>
                <td>
                  <code>{r.variantCode}</code>
                  {r.lotCode != null && (
                    <div className="muted small">
                      {t('inv.lot.lot')} {r.lotCode}
                    </div>
                  )}
                </td>
                <td>{r.warehouseCode}</td>
                <td className="num">
                  <strong>{qtyToRo(r.qtyWaiting)}</strong>
                </td>
                <td className="num">{r.priority}</td>
                <td>
                  {isoToRo(r.requiredDate)} {r.requiredDate < today && <span className="pill bad">{t('inv.wait.late')}</span>}
                </td>
                <td>
                  <span className={`pill ${reservationStatusTone(r.status)}`}>{t(reservationStatusLabel(r.status))}</span>
                </td>
                <td>
                  <button type="button" className="btn ghost" onClick={() => void allocate(r.id)}>
                    {t('inv.res.allocate')}
                  </button>{' '}
                  <Link
                    className="btn ghost"
                    to={`/stocuri/disponibil/proiectat?warehouse=${r.warehouseId}&variant=${r.itemVariantId}&code=${encodeURIComponent(r.variantCode)}`}
                  >
                    {t('menu.projected')}
                  </Link>
                </td>
              </tr>
            ))}
            {rows.length === 0 && !list.isFetching && (
              <tr>
                <td colSpan={9} className="muted">
                  {t('inv.wait.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}
