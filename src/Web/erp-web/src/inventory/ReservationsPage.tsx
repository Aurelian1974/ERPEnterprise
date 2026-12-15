import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useNotifier } from '../components/Notifier';
import { DateInput } from '../components/DateInput';
import { formatDate, todayIso } from '../format/date';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { PartnerPicker, VariantPicker, WarehouseSelect } from './LotPickers';
import { quantityForApi } from './inventoryApi';
import { qtyToRo } from './lotsApi';
import {
  expiryFromDate,
  isOpen,
  reservationActionLabel,
  ReservationKind,
  reservationKeys,
  reservationsApi,
  ReservationStatus,
  reservationStatusLabel,
  reservationStatusTone,
  sourceLabel,
  useReservation,
  useReservations,
  type ReservationDetail,
} from './reservationsApi';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';

/**
 * Stocuri › Stoc › Rezervari (02.05, S5 3.2; macheta s5-02): rezervarile unei gestiuni si ale unui SKU, fisa cu cantitatile, expirarea si jurnalul,
 * prelungirea, prioritatea, anularea, alocarea, preluarea si rezervarea manuala. Serverul verifica drepturile fiecarei actiuni.
 */
export function ReservationsPage() {
  const [params, setParams] = useSearchParams();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [openOnly, setOpenOnly] = useState(true);
  const [search, setSearch] = useState('');
  const [creating, setCreating] = useState(false);
  const list = useReservations(warehouse, variant?.id, openOnly);
  const needle = search.trim().toLocaleLowerCase('ro');
  const rows = (list.data ?? []).filter(
    (r) => needle === '' || `${sourceLabel(r, t('inv.res.manual'))} ${r.partnerName ?? ''} ${r.variantCode}`.toLocaleLowerCase('ro').includes(needle),
  );
  const selected = params.get('id') === null ? undefined : Number(params.get('id'));
  const select = (id: number | undefined) => setParams(id === undefined ? {} : { id: String(id) }, { replace: true });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.reservations')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.reservations')}</h1>
          <div className="sub2">{t('inv.res.subtitle')}</div>
        </div>
        <div className="actions">
          <button
            type="button"
            className="btn"
            onClick={() => {
              setCreating(true);
              select(undefined);
            }}
          >
            {t('inv.res.newManual')}
          </button>
        </div>
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.reservations')}>
          <input
            className="cell-input"
            placeholder={t('inv.res.search')}
            aria-label={t('inv.res.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row">
            <VariantPicker value={variant} onChange={setVariant} />
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
            <button type="button" className={`chip${openOnly ? ' on' : ''}`} aria-pressed={openOnly} onClick={() => setOpenOnly(!openOnly)}>
              {t('inv.res.openOnly')}
            </button>
          </div>
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {rows.length === 0 && !list.isFetching && <p className="muted">{t('inv.res.empty')}</p>}
          <table className="partner-list">
            <tbody>
              {rows.map((r) => (
                <tr
                  key={r.id}
                  className={selected === r.id ? 'selected' : undefined}
                  onClick={() => {
                    setCreating(false);
                    select(r.id);
                  }}
                >
                  <td>
                    <strong>{sourceLabel(r, t('inv.res.manual'))}</strong>{' '}
                    <span className={`pill ${r.kind === ReservationKind.Tentative ? 'violet' : reservationStatusTone(r.status)}`}>
                      {t(r.kind === ReservationKind.Tentative && isOpen(r.status) ? 'inv.res.tentative' : reservationStatusLabel(r.status))}
                    </span>
                    <div className="muted small">
                      {[
                        r.partnerName,
                        r.variantCode,
                        r.warehouseCode,
                        r.lotCode == null ? null : `${t('inv.lot.lot')} ${r.lotCode}`,
                        Number(r.qtyWaiting) > 0 ? t('inv.avail.waitingCount', { qty: qtyToRo(r.qtyWaiting) }) : null,
                      ]
                        .filter(Boolean)
                        .join(' · ')}
                    </div>
                  </td>
                  <td className="num">{qtyToRo(r.qtyRequested)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="card detail-card">
          {creating ? (
            <ManualReservationForm
              onCreated={(id) => {
                setCreating(false);
                select(id);
              }}
            />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('inv.res.select')}</p>
          ) : (
            <ReservationPanel key={selected} id={selected} />
          )}
        </section>
      </div>
    </div>
  );
}

function ReservationPanel({ id }: { readonly id: number }) {
  const reservation = useReservation(id);
  if (reservation.data === undefined) {
    return reservation.isError ? (
      <LoadError message={reservation.error.message} onRetry={() => void reservation.refetch()} />
    ) : (
      <p role="status">{t('app.loading')}</p>
    );
  }
  return <ReservationCard detail={reservation.data} />;
}

function ReservationCard({ detail }: { readonly detail: ReservationDetail }) {
  const exclusive = useExclusive();
  const r = detail.reservation;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [expires, setExpires] = useState(r.expiresAt?.slice(0, 10) ?? '');
  const [priority, setPriority] = useState(String(r.priority));
  const [reason, setReason] = useState('');
  const open = isOpen(r.status);
  const run = exclusive(async (action: () => Promise<unknown>, done: Parameters<typeof t>[0]) => {
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: reservationKeys.all });
      setReason('');
      notify(t(done));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  });

  return (
    <div className="node-form">
      <h2 className="form-title">
        {sourceLabel(r, t('inv.res.manual'))} <span className={`pill ${reservationStatusTone(r.status)}`}>{t(reservationStatusLabel(r.status))}</span>
      </h2>
      <p className="muted small">
        {[
          r.partnerName,
          `${r.variantCode} · ${r.variantName}`,
          r.warehouseCode,
          t(r.kind === ReservationKind.Firm ? 'inv.res.firm' : 'inv.res.tentative'),
          r.lotCode == null ? t('inv.res.generic') : `${t('inv.lot.lot')} ${r.lotCode}`,
          r.serialNo,
        ]
          .filter(Boolean)
          .join(' · ')}
      </p>
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('inv.res.requested')}</div>
          <div className="kpi-value">{qtyToRo(r.qtyRequested)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('inv.res.reserved')}</div>
          <div className="kpi-value">{qtyToRo(r.qtyReserved)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('inv.res.waiting')}</div>
          <div className="kpi-value">{qtyToRo(r.qtyWaiting)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('inv.res.delivered')}</div>
          <div className="kpi-value">{qtyToRo(r.qtyConsumed)}</div>
        </div>
      </div>
      <dl className="facts">
        <dt>{t('inv.res.required')}</dt>
        <dd>{isoToRo(r.requiredDate)}</dd>
        <dt>{t('inv.res.expires')}</dt>
        <dd>{r.expiresAt == null ? '—' : formatDate(new Date(r.expiresAt))}</dd>
        <dt>{t('inv.res.priority')}</dt>
        <dd>{r.priority}</dd>
        {r.reason != null && (
          <>
            <dt>{t('inv.res.reason')}</dt>
            <dd>{r.reason}</dd>
          </>
        )}
      </dl>
      {open && (
        <div className="form-grid">
          <label className="picker">
            <span className="muted small">{t('inv.res.extendUntil')}</span>
            <DateInput value={expires} onChange={setExpires} />
            <button
              type="button"
              className="btn ghost"
              disabled={expires === ''}
              onClick={() => void run(() => reservationsApi.extend(r.id, expiryFromDate(expires), r.rowVersion), 'inv.res.extended')}
            >
              {t('inv.res.extend')}
            </button>
          </label>
          <label className="picker">
            <span className="muted small">{t('inv.res.priority')}</span>
            <select className="chip" value={priority} onChange={(e) => setPriority(e.target.value)}>
              {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((p) => (
                <option key={p} value={p}>
                  {p}
                </option>
              ))}
            </select>
            <button
              type="button"
              className="btn ghost"
              disabled={Number(priority) === r.priority}
              onClick={() => void run(() => reservationsApi.priority(r.id, Number(priority), r.rowVersion), 'inv.res.prioritySaved')}
            >
              {t('common.save')}
            </button>
          </label>
          <div className="chips-row">
            {Number(r.qtyWaiting) > 0 && r.kind === ReservationKind.Firm && (
              <>
                <button type="button" className="btn" onClick={() => void run(() => reservationsApi.allocate(r.id), 'inv.res.allocated')}>
                  {t('inv.res.allocate')}
                </button>
                <Link className="btn ghost" to={`/stocuri/rezervari/preluare?target=${r.id}`}>
                  {t('inv.res.takeOver')}
                </Link>
              </>
            )}
          </div>
          <label className="picker">
            <input
              className="cell-input"
              placeholder={t('inv.res.cancelReason')}
              aria-label={t('inv.res.cancelReason')}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
            />
            <button
              type="button"
              className="btn danger"
              disabled={reason.trim() === ''}
              onClick={() => void run(() => reservationsApi.cancel(r.id, reason.trim(), r.rowVersion), 'inv.res.cancelled')}
            >
              {t('inv.res.cancel')}
            </button>
          </label>
        </div>
      )}
      <h3>{t('inv.res.log')}</h3>
      <table className="inline-table">
        <thead>
          <tr>
            <th scope="col">{t('inv.res.when')}</th>
            <th scope="col">{t('inv.res.what')}</th>
            <th scope="col" className="num">
              {t('inv.res.delta')}
            </th>
            <th scope="col" className="num">
              {t('inv.res.reserved')}
            </th>
            <th scope="col" className="num">
              {t('inv.res.waiting')}
            </th>
            <th scope="col">{t('inv.res.who')}</th>
          </tr>
        </thead>
        <tbody>
          {detail.log.map((l) => (
            <tr key={l.id}>
              <td>{formatDate(new Date(l.createdAt))}</td>
              <td>
                {t(reservationActionLabel(l.action))}
                {l.relatedReservationId != null && (
                  <>
                    {' '}
                    · <Link to={`/stocuri/rezervari?id=${l.relatedReservationId}`}>#{l.relatedReservationId}</Link>
                  </>
                )}
                {l.reason != null && <div className="muted small">{l.reason}</div>}
              </td>
              <td className="num">{qtyToRo(l.qtyDelta)}</td>
              <td className="num">{qtyToRo(l.qtyReserved)}</td>
              <td className="num">{qtyToRo(l.qtyWaiting)}</td>
              <td>{l.userName ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {r.status === ReservationStatus.Uncovered && <div className="banner">{t('inv.res.uncoveredHint')}</div>}
    </div>
  );
}

function ManualReservationForm({ onCreated }: { readonly onCreated: (id: number) => void }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [qty, setQty] = useState('');
  const [kind, setKind] = useState<number>(ReservationKind.Firm);
  const [customer, setCustomer] = useState<{ id: number; name: string } | undefined>();
  const [required, setRequired] = useState(todayIso());
  const [reason, setReason] = useState('');
  const qtyApi = quantityForApi(qty);
  const ready = warehouse !== undefined && variant !== undefined && qtyApi !== null && reason.trim() !== '';

  const save = exclusive(async () => {
    if (!ready) {
      return;
    }
    try {
      const created = await reservationsApi.create({
        warehouseId: warehouse,
        depotId: null,
        itemVariantId: variant.id,
        lotId: null,
        serialId: null,
        qty: qtyApi,
        kind,
        partnerId: customer?.id ?? null,
        requiredDate: required,
        priority: null,
        expiresAt: null,
        reason: reason.trim(),
      });
      await queryClient.invalidateQueries({ queryKey: reservationKeys.all });
      notify(t('inv.res.created', { reserved: qtyToRo(created.reservation.qtyReserved), waiting: qtyToRo(created.reservation.qtyWaiting) }));
      onCreated(created.reservation.id);
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  });

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.res.newManual')}</h2>
      <div className="form-grid">
        <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
        <VariantPicker value={variant} onChange={setVariant} />
        <input className="cell-input num" placeholder={t('inv.prop.qty')} aria-label={t('inv.prop.qty')} value={qty} onChange={(e) => setQty(e.target.value)} />
        <select className="chip" aria-label={t('inv.res.kind')} value={kind} onChange={(e) => setKind(Number(e.target.value))}>
          <option value={ReservationKind.Firm}>{t('inv.res.firm')}</option>
          <option value={ReservationKind.Tentative}>{t('inv.res.tentative')}</option>
        </select>
        <PartnerPicker value={customer} onChange={setCustomer} placeholder={t('inv.res.customer')} />
        <label className="picker">
          <span className="muted small">{t('inv.res.required')}</span>
          <DateInput value={required} onChange={setRequired} />
        </label>
        <input
          className="cell-input"
          placeholder={t('inv.res.reasonRequired')}
          aria-label={t('inv.res.reasonRequired')}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
        />
      </div>
      <div className="chips-row">
        <button type="button" className="btn" disabled={!ready} onClick={() => void save()}>
          {t('inv.res.reserve')}
        </button>
      </div>
      <div className="banner dashed">{t('inv.res.manualHint')}</div>
    </div>
  );
}
