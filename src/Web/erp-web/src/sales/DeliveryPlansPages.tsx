import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useLeave } from '../components/useLeave';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { useRunner } from './DocumentParts';
import {
  DO_PILL,
  DoStatus,
  ET_PILL,
  EtStatus,
  NOTE_PILL,
  NoteStatus,
  PLAN_PILL,
  PLAN_STATUSES,
  PlanStatus,
  deliveryApi,
  doStatusKey,
  etStatusKey,
  noteLabel,
  noteStatusKey,
  planStatusKey,
  useDeliveryNotes,
  useDeliveryOrders,
  useDeliveryPlan,
  useDeliveryPlans,
  useVehicles,
  type PlanDetail,
  type SavePlan,
} from './deliveryApi';
import { dateText, errorText, moneyText, numberText } from './salesApi';

function useId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

function Shell({
  title,
  sub,
  crumb,
  children,
}: {
  readonly title: string;
  readonly sub?: ReactNode;
  readonly crumb?: ReactNode;
  readonly children: ReactNode;
}) {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/livrari">{t('menu.salesDeliveryPlans')}</Link>
        {crumb !== undefined && <> › {crumb}</>}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          {sub !== undefined && <div className="sub2">{sub}</div>}
        </div>
      </div>
      {children}
    </div>
  );
}

function LoadBar({ plan }: { readonly plan: { totalGrossWeightKg: string; capacityKg: string | null; loadPct?: string | null } }) {
  const { totalGrossWeightKg: kg, capacityKg: capacity } = plan;
  const pct = plan.loadPct == null ? null : Number(plan.loadPct);
  if (pct === null) return <span>{numberText(kg)} kg</span>;
  return (
    <span className={pct > 100 ? 'field-error' : ''}>
      {numberText(kg)} / {numberText(capacity ?? 0)} kg <span className={pct > 100 ? 'pill bad' : pct >= 90 ? 'pill warn' : 'pill ok'}>{pct}%</span>
    </span>
  );
}

/** De livrat (v4-01): planurile zilei pe vehicule, cu opririle, incarcatura fata de capacitate, avizele si starea. */
export function DeliveryPlansPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [from, setFrom] = useState(todayIso());
  const [to, setTo] = useState(todayIso());
  const [status, setStatus] = useState<number | undefined>();
  const list = useDeliveryPlans({
    ...(from === '' ? {} : { fromDate: from }),
    ...(to === '' ? {} : { toDate: to }),
    ...(status === undefined ? {} : { status }),
  });
  const rows = list.data ?? [];
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesDeliveryPlans')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.plan.title')}</h1>
          <div className="sub2">{t('sales.plan.subtitle')}</div>
        </div>
        {(user.data?.permissions.includes('Sales.DeliveryPlan.Manage') ?? false) && (
          <div className="actions">
            <Link className="btn primary" to="/vanzari/livrari/nou">
              {t('sales.plan.new')}
            </Link>
          </div>
        )}
      </div>
      <section className="card">
        <div className="toolbar-row">
          <DateInput value={from} onChange={setFrom} aria-label={t('sales.plan.from')} />
          <DateInput value={to} onChange={setTo} aria-label={t('sales.plan.to')} />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined ? 'chip on' : 'chip'}
              aria-pressed={status === undefined}
              onClick={() => setStatus(undefined)}
            >
              {t('sales.pf.all')}
            </button>
            {PLAN_STATUSES.map((s) => (
              <button key={s} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(planStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined &&
          (list.isError ? (
            <LoadError message={errorText(list.error)} onRetry={() => void list.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ))}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.plan.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.plan.col.plan')}</th>
                <th scope="col">{t('sales.plan.vehicle')}</th>
                <th scope="col">{t('sales.dn.driverName')}</th>
                <th scope="col" className="num">
                  {t('sales.plan.col.stops')}
                </th>
                <th scope="col">{t('sales.plan.col.load')}</th>
                <th scope="col" className="num">
                  {t('sales.et.valueRon')}
                </th>
                <th scope="col">{t('sales.doc.col.status')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((p) => (
                <tr key={p.id} className="clickable" onClick={() => void navigate(`/vanzari/livrari/${p.id}`)}>
                  <td>
                    <Link to={`/vanzari/livrari/${p.id}`} onClick={(e) => e.stopPropagation()}>
                      {p.number}
                    </Link>
                    <div className="muted small">{dateText(p.planDate)}</div>
                  </td>
                  <td>{p.plateNo ?? '—'}</td>
                  <td>{p.driverName ?? '—'}</td>
                  <td className="num">
                    {p.stopCount} <span className="muted small">{t('sales.plan.notesCount', { count: p.noteCount })}</span>
                  </td>
                  <td>
                    <LoadBar plan={p} />
                  </td>
                  <td className="num">{moneyText(p.totalValueRon)}</td>
                  <td>
                    <span className={PLAN_PILL[p.status] ?? 'pill'}>{t(planStatusKey(p.status))}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}

interface PlanDraft {
  readonly id: number | null;
  readonly planDate: string;
  readonly warehouseId: number | undefined;
  readonly vehicleId: number | undefined;
  readonly driverName: string;
  readonly trailerNo: string;
  readonly note: string;
  readonly noteIds: readonly number[];
  readonly orderIds: readonly number[];
  readonly rowVersion: string | null;
}

function toSave(d: PlanDraft): SavePlan {
  const text = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    id: d.id,
    planDate: d.planDate,
    warehouseId: d.warehouseId ?? 0,
    vehicleId: d.vehicleId ?? null,
    driverUserId: null,
    driverName: text(d.driverName),
    carrierPartnerId: null,
    trailerNo: text(d.trailerNo)?.toUpperCase() ?? null,
    note: text(d.note),
    noteIds: [...d.noteIds],
    deliveryOrderIds: [...d.orderIds],
    rowVersion: d.rowVersion,
  };
}

export function NewDeliveryPlanPage() {
  const initial: PlanDraft = {
    id: null,
    planDate: todayIso(),
    warehouseId: undefined,
    vehicleId: undefined,
    driverName: '',
    trailerNo: '',
    note: '',
    noteIds: [],
    orderIds: [],
    rowVersion: null,
  };
  return (
    <Shell title={t('sales.plan.new')} crumb={t('sales.plan.new')}>
      <PlanForm initial={initial} />
    </Shell>
  );
}

export function EditDeliveryPlanPage() {
  const id = useId();
  const plan = useDeliveryPlan(id);
  if (plan.data === undefined)
    return (
      <Shell title={t('sales.doc.edit')}>
        {plan.isError ? <LoadError message={errorText(plan.error)} onRetry={() => void plan.refetch()} /> : <p className="muted">{t('app.loading')}</p>}
      </Shell>
    );
  const h = plan.data.header;
  const initial: PlanDraft = {
    id: h.id,
    planDate: h.planDate,
    warehouseId: h.warehouseId,
    vehicleId: h.vehicleId ?? undefined,
    driverName: h.driverName ?? '',
    trailerNo: h.trailerNo ?? '',
    note: h.note ?? '',
    noteIds: plan.data.notes.map((n) => n.id),
    orderIds: plan.data.deliveryOrders.map((o) => o.id),
    rowVersion: h.rowVersion,
  };
  return (
    <Shell
      title={t('sales.doc.edit')}
      crumb={
        <>
          <Link to={`/vanzari/livrari/${h.id}`}>{h.number}</Link> › {t('sales.doc.edit')}
        </>
      }
    >
      {h.status === PlanStatus.planned ? <PlanForm key={h.rowVersion} initial={initial} /> : <p className="banner warn">{t('sales.plan.editLocked')}</p>}
    </Shell>
  );
}

/** Formularul planului: data, gestiunea, vehiculul si soferul; avizele validate si dispozitiile gestiunii, inca neplanificate (sau deja ale planului). */
function PlanForm({ initial }: { readonly initial: PlanDraft }) {
  const navigate = useNavigate();
  const leave = useLeave();
  const [d, setD] = useState(initial);
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const { markClean } = useUnsavedChanges(dirty);
  const vehicles = useVehicles();
  const warehouses = useWarehouses('');
  const notes = useDeliveryNotes({ status: NoteStatus.validated }, d.warehouseId !== undefined);
  const orders = useDeliveryOrders(d.warehouseId === undefined ? {} : { warehouseId: d.warehouseId }, d.warehouseId !== undefined);
  const set = (patch: Partial<PlanDraft>) => setD({ ...d, ...patch });
  const toggle = (list: readonly number[], id: number) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  const freeNotes = (notes.data ?? []).filter(
    (n) => n.warehouseId === d.warehouseId && !n.isReversal && (n.deliveryPlanId == null || n.deliveryPlanId === d.id),
  );
  const freeOrders = (orders.data ?? []).filter(
    (o) =>
      (o.status === DoStatus.released || o.status === DoStatus.picking || o.status === DoStatus.picked) &&
      (o.deliveryPlanId == null || o.deliveryPlanId === d.id),
  );
  const vehicle = (vehicles.data ?? []).find((v) => v.id === d.vehicleId);
  const save = () => {
    setShow(true);
    if (d.warehouseId === undefined || d.planDate === '') return;
    void run(
      () => deliveryApi.savePlan(toSave(d)),
      (r) => (r.warnings.length > 0 ? `${t('common.saved')} ${r.warnings.join(' ')}` : t('common.saved')),
      (r) => {
        markClean();
        void navigate(`/vanzari/livrari/${r.id}`);
      },
    );
  };
  return (
    <section className="card">
      {warehouses.isLoadingError && <LoadError message={errorText(warehouses.error)} onRetry={() => void warehouses.refetch()} />}
      {vehicles.isLoadingError && <LoadError message={errorText(vehicles.error)} onRetry={() => void vehicles.refetch()} />}
      <div className="form-grid">
        <label>
          {t('sales.plan.date')} *<DateInput value={d.planDate} required onChange={(v) => set({ planDate: v })} aria-label={t('sales.plan.date')} />
        </label>
        <label>
          {t('sales.doc.warehouse')} *
          <select
            className="cell-input"
            value={d.warehouseId ?? ''}
            disabled={d.id !== null}
            onChange={(e) => set({ warehouseId: e.target.value === '' ? undefined : Number(e.target.value), noteIds: [], orderIds: [] })}
          >
            <option value="">{t('inv.lot.chooseWarehouse')}</option>
            {(warehouses.data?.warehouses ?? [])
              .filter((w) => w.isActive && w.kind !== 5)
              .map((w) => (
                <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
              ))}
          </select>
          {show && d.warehouseId === undefined && (
            <span className="field-error" role="alert">
              {t('common.required')}
            </span>
          )}
        </label>
        <label>
          {t('sales.plan.vehicle')}
          <select
            className="cell-input"
            value={d.vehicleId ?? ''}
            onChange={(e) => {
              const v = (vehicles.data ?? []).find((x) => x.id === Number(e.target.value));
              set({ vehicleId: v?.id, trailerNo: d.trailerNo === '' ? (v?.defaultTrailerNo ?? '') : d.trailerNo });
            }}
          >
            <option value="">{t('sales.plan.noVehicle')}</option>
            {(vehicles.data ?? [])
              .filter((v) => v.isActive || v.id === d.vehicleId)
              .map((v) => (
                <option key={v.id} value={v.id}>
                  {v.plateNo}
                  {v.name == null ? '' : ` · ${v.name}`}
                  {v.capacityKg == null ? '' : ` · ${numberText(v.capacityKg)} kg`}
                </option>
              ))}
          </select>
        </label>
        <label>
          {t('sales.dn.trailerNo')}
          <input className="cell-input" value={d.trailerNo} maxLength={20} onChange={(e) => set({ trailerNo: e.target.value })} />
        </label>
        <label>
          {t('sales.dn.driverName')}
          <input className="cell-input" value={d.driverName} maxLength={100} onChange={(e) => set({ driverName: e.target.value })} />
        </label>
      </div>
      <label className="stacked">
        {t('field.notes')}
        <textarea className="cell-input" rows={2} maxLength={500} value={d.note} onChange={(e) => set({ note: e.target.value })} />
      </label>
      {d.warehouseId !== undefined && (
        <>
          <h2>{t('sales.plan.notes')}</h2>
          {notes.data === undefined ? (
            notes.isError ? (
              <LoadError message={errorText(notes.error)} onRetry={() => void notes.refetch()} />
            ) : (
              <p className="muted">{t('app.loading')}</p>
            )
          ) : freeNotes.length === 0 ? (
            <p className="muted">{t('sales.plan.noFreeNotes')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col" />
                  <th scope="col">{t('sales.dn.col.note')}</th>
                  <th scope="col">{t('sales.doc.customer')}</th>
                  <th scope="col" className="num">
                    {t('sales.doc.total')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {freeNotes.map((n) => (
                  <tr key={n.id}>
                    <td>
                      <input
                        type="checkbox"
                        checked={d.noteIds.includes(n.id)}
                        aria-label={noteLabel(n.number, n.id)}
                        onChange={() => set({ noteIds: toggle(d.noteIds, n.id) })}
                      />
                    </td>
                    <td>{noteLabel(n.number, n.id)}</td>
                    <td>{n.partnerName}</td>
                    <td className="num">{moneyText(n.totalAmountRon)} RON</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <h2>{t('menu.salesDeliveryOrders')}</h2>
          {orders.data === undefined ? (
            orders.isError ? (
              <LoadError message={errorText(orders.error)} onRetry={() => void orders.refetch()} />
            ) : (
              <p className="muted">{t('app.loading')}</p>
            )
          ) : freeOrders.length === 0 ? (
            <p className="muted">{t('sales.plan.noFreeOrders')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col" />
                  <th scope="col">{t('sales.do.col.order')}</th>
                  <th scope="col">{t('sales.doc.col.status')}</th>
                  <th scope="col" className="num">
                    {t('sales.et.grossKg')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {freeOrders.map((o) => (
                  <tr key={o.id}>
                    <td>
                      <input
                        type="checkbox"
                        checked={d.orderIds.includes(o.id)}
                        aria-label={o.number}
                        onChange={() => set({ orderIds: toggle(d.orderIds, o.id) })}
                      />
                    </td>
                    <td>{o.number}</td>
                    <td>
                      <span className={DO_PILL[o.status] ?? 'pill'}>{t(doStatusKey(o.status))}</span>
                    </td>
                    <td className="num">{numberText(o.grossWeightKg)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {vehicle?.capacityKg != null && <p className="muted small">{t('sales.plan.capacityHelp', { kg: numberText(vehicle.capacityKg) })}</p>}
        </>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" onClick={() => leave(d.id === null ? '/vanzari/livrari' : `/vanzari/livrari/${d.id}`)}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy || (!dirty && d.id !== null)} onClick={save}>
          {t('common.save')}
        </button>
      </div>
    </section>
  );
}

/** Fisa planului: incarcatura fata de capacitate, opririle, avizele cu UIT-ul, dispozitiile; incarcarea, plecarea (cu verificarea e-Transport) si incheierea. */
export function DeliveryPlanPage() {
  const id = useId();
  const plan = useDeliveryPlan(id);
  if (plan.data === undefined) {
    return (
      <Shell title={t('menu.salesDeliveryPlans')}>
        {plan.isError ? (
          <LoadError message={errorText(plan.error)} onRetry={() => void plan.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </Shell>
    );
  }
  const h = plan.data.header;
  return (
    <Shell
      title={t('sales.plan.heading', { number: h.number })}
      crumb={h.number}
      sub={
        <>
          {dateText(h.planDate)} · {h.plateNo ?? t('sales.plan.noVehicle')} <span className={PLAN_PILL[h.status] ?? 'pill'}>{t(planStatusKey(h.status))}</span>
        </>
      }
    >
      <PlanBody key={h.id} plan={plan.data} />
    </Shell>
  );
}

function PlanBody({ plan }: { readonly plan: PlanDetail }) {
  const h = plan.header;
  const user = useCurrentUser();
  const can = user.data?.permissions.includes('Sales.DeliveryPlan.Manage') ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run } = useRunner(h.rowVersion);
  const missingUit = plan.notes.filter((n) => n.eTransportStatus === EtStatus.needed || n.eTransportStatus === EtStatus.rejected);
  const act = (action: 'load' | 'dispatch' | 'complete', done: string) =>
    void run(
      tracked(() => deliveryApi.planAction(action, h.id, version)),
      (r) => (r.warnings.length > 0 ? `${done} ${r.warnings.join(' ')}` : done),
    );
  return (
    <>
      <section className="card">
        <dl className="facts">
          <dt>{t('sales.plan.col.load')}</dt>
          <dd>
            <LoadBar plan={h} />
          </dd>
          <dt>{t('sales.et.valueRon')}</dt>
          <dd>{moneyText(h.totalValueRon)}</dd>
          <dt>{t('sales.dn.driverName')}</dt>
          <dd>{h.driverName ?? '—'}</dd>
          <dt>{t('sales.dn.trailerNo')}</dt>
          <dd>{h.trailerNo ?? '—'}</dd>
          <dt>{t('sales.dn.dispatchAt')}</dt>
          <dd>{dateText(h.dispatchedAt, true) || '—'}</dd>
          <dt>{t('sales.plan.completedAt')}</dt>
          <dd>{dateText(h.completedAt, true) || '—'}</dd>
        </dl>
        {h.overCapacity === true && (
          <p className={h.strictCapacity ? 'banner error' : 'banner warn'}>{t(h.strictCapacity ? 'sales.plan.overStrict' : 'sales.plan.over')}</p>
        )}
        {missingUit.length > 0 && h.status !== PlanStatus.completed && (
          <p className="banner warn">{t('sales.plan.missingUit', { count: missingUit.length })}</p>
        )}
        {h.note != null && <p className="muted small">{h.note}</p>}
        <ErrorBanner message={error} />
        {can && (
          <div className="actions">
            {h.status === PlanStatus.planned && (
              <Link className="btn" to={`/vanzari/livrari/${h.id}/editeaza`}>
                {t('sales.doc.edit')}
              </Link>
            )}
            {h.status === PlanStatus.planned && (
              <button type="button" className="btn" disabled={busy} onClick={() => act('load', t('sales.plan.loaded'))}>
                {t('sales.plan.load')}
              </button>
            )}
            {(h.status === PlanStatus.planned || h.status === PlanStatus.loaded) && (
              <button type="button" className="btn primary" disabled={busy} onClick={() => act('dispatch', t('sales.plan.dispatched'))}>
                {t('sales.plan.dispatch')}
              </button>
            )}
            {h.status === PlanStatus.dispatched && (
              <button type="button" className="btn" disabled={busy} onClick={() => act('complete', t('sales.plan.completed'))}>
                {t('sales.plan.complete')}
              </button>
            )}
          </div>
        )}
      </section>
      <section className="card">
        <h2>
          {t('sales.plan.stops')} ({plan.stops.length})
        </h2>
        {plan.stops.length === 0 ? (
          <p className="muted">{t('sales.plan.noStops')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('menu.salesDeliveryNotes')}</th>
                <th scope="col">{t('sales.dn.deliveredAt')}</th>
              </tr>
            </thead>
            <tbody>
              {plan.stops.map((s) => (
                <tr key={s.id}>
                  <td>{s.seq}</td>
                  <td>{s.partnerName}</td>
                  <td>
                    {plan.notes
                      .filter((n) => n.deliveryPlanStopId === s.id)
                      .map((n) => (
                        <div key={n.id}>
                          <Link to={`/vanzari/avize/${n.id}`}>{noteLabel(n.number, n.id)}</Link>{' '}
                          <span className={NOTE_PILL[n.status] ?? 'pill'}>{t(noteStatusKey(n.status))}</span>
                          {n.eTransportStatus !== EtStatus.none && (
                            <>
                              {' '}
                              <span className={ET_PILL[n.eTransportStatus] ?? 'pill'}>{n.uit ?? t(etStatusKey(n.eTransportStatus))}</span>
                            </>
                          )}
                          <span className="muted small">
                            {' '}
                            · {numberText(n.grossWeightKg)} kg · {moneyText(n.totalAmountRon)} RON
                          </span>
                        </div>
                      ))}
                  </td>
                  <td>{dateText(s.deliveredAt, true) || '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {plan.deliveryOrders.length > 0 && (
        <section className="card">
          <h2>{t('menu.salesDeliveryOrders')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.do.col.order')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col" className="num">
                  {t('sales.et.grossKg')}
                </th>
              </tr>
            </thead>
            <tbody>
              {plan.deliveryOrders.map((o) => (
                <tr key={o.id}>
                  <td>
                    <Link to={`/vanzari/dispozitii/${o.id}`}>{o.number}</Link>
                  </td>
                  <td>
                    <span className={DO_PILL[o.status] ?? 'pill'}>{t(doStatusKey(o.status))}</span>
                  </td>
                  <td className="num">{numberText(o.grossWeightKg)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </>
  );
}
