import { addDecimals, compareDecimals, decimalOf } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { WarehouseSelect } from '../inventory/LotPickers';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { useReasons, useRunner } from './DocumentParts';
import {
  DO_PILL,
  DO_STATUSES,
  DeliveryReason,
  DoStatus,
  NOTE_PILL,
  deliveryApi,
  doStatusKey,
  noteLabel,
  noteStatusKey,
  pickShortage,
  useDeliveryNotes,
  useDeliveryOrder,
  useDeliveryOrders,
  type OrderDetail,
  type OrderLine,
  type OrderPick,
  type PickLineInput,
} from './deliveryApi';
import { docLabel } from './documentsApi';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';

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
        {t('module.Sales')} › <Link to="/vanzari/dispozitii">{t('menu.salesDeliveryOrders')}</Link>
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

function useWarehouseNames() {
  const warehouses = useWarehouses('');
  const map = new Map((warehouses.data?.warehouses ?? []).map((w) => [w.id, `${w.code} · ${w.name}`]));
  return (id: number) => map.get(id) ?? `#${id}`;
}

/** Vanzari › Dispozitii de livrare: data planificata, gestiunea, liniile si clientii, cerut fata de pregatit, starea si semnul „de refacut”. */
export function DeliveryOrdersPage() {
  const navigate = useNavigate();
  const warehouseName = useWarehouseNames();
  const [status, setStatus] = useState<number | undefined>();
  const [warehouseId, setWarehouseId] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const list = useDeliveryOrders({
    ...(status === undefined ? {} : { status }),
    ...(warehouseId === undefined ? {} : { warehouseId }),
    ...(search.trim() === '' ? {} : { search: search.trim() }),
  });
  const rows = list.data ?? [];
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesDeliveryOrders')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.do.title')}</h1>
          <div className="sub2">{t('sales.do.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.do.search')}
            aria-label={t('sales.do.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <WarehouseSelect value={warehouseId} onChange={setWarehouseId} />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined ? 'chip on' : 'chip'}
              aria-pressed={status === undefined}
              onClick={() => setStatus(undefined)}
            >
              {t('sales.pf.all')}
            </button>
            {DO_STATUSES.map((s) => (
              <button key={s} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(doStatusKey(s))}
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
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.do.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.do.col.order')}</th>
                <th scope="col">{t('sales.do.plannedDate')}</th>
                <th scope="col">{t('sales.doc.warehouse')}</th>
                <th scope="col" className="num">
                  {t('sales.do.col.lines')}
                </th>
                <th scope="col" className="num">
                  {t('sales.do.col.requested')}
                </th>
                <th scope="col" className="num">
                  {t('sales.do.col.picked')}
                </th>
                <th scope="col" className="num">
                  {t('sales.et.grossKg')}
                </th>
                <th scope="col">{t('sales.doc.col.status')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((o) => (
                <tr key={o.id} className="clickable" onClick={() => void navigate(`/vanzari/dispozitii/${o.id}`)}>
                  <td>
                    <Link to={`/vanzari/dispozitii/${o.id}`} onClick={(e) => e.stopPropagation()}>
                      {o.number}
                    </Link>
                    <div className="muted small">{o.assignedToName ?? ''}</div>
                  </td>
                  <td>{dateText(o.plannedDate)}</td>
                  <td>{warehouseName(o.warehouseId)}</td>
                  <td className="num">
                    {o.lineCount} <span className="muted small">{t('sales.do.customers', { count: o.customerCount })}</span>
                  </td>
                  <td className="num">{numberText(o.qtyRequested)}</td>
                  <td className="num">{numberText(o.qtyPicked)}</td>
                  <td className="num">{numberText(o.grossWeightKg)}</td>
                  <td>
                    <span className={DO_PILL[o.status] ?? 'pill'}>{t(doStatusKey(o.status))}</span>
                    {o.needsRework && (
                      <>
                        {' '}
                        <span className="pill bad">{t('sales.do.rework')}</span>
                      </>
                    )}
                    {o.orderChanged && (
                      <>
                        {' '}
                        <span className="pill warn">{t('sales.do.orderChanged')}</span>
                      </>
                    )}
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

/** Fisa dispozitiei (v4-02, v4-04): liniile pe clienti, loturile propuse si pregatite, diferentele cu motiv, lansarea, retragerea, avizele generate. */
export function DeliveryOrderPage() {
  const id = useId();
  const order = useDeliveryOrder(id);
  const warehouseName = useWarehouseNames();
  if (order.data === undefined) {
    return (
      <Shell title={t('menu.salesDeliveryOrders')}>
        {order.isError ? (
          <LoadError message={errorText(order.error)} onRetry={() => void order.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </Shell>
    );
  }
  const h = order.data.header;
  return (
    <Shell
      title={t('sales.do.heading', { number: h.number })}
      crumb={h.number}
      sub={
        <>
          {warehouseName(h.warehouseId)} <span className={DO_PILL[h.status] ?? 'pill'}>{t(doStatusKey(h.status))}</span>{' '}
          <span className="pill">{h.transactionCode}</span>
        </>
      }
    >
      <OrderBody key={h.rowVersion} order={order.data} />
    </Shell>
  );
}

interface PickDraft {
  readonly qty: Record<number, string>;
  readonly reason: Record<number, number | undefined>;
}

/** Cantitatile pregatite pe alegeri (implicit cele propuse) si motivul diferentei pe linie; erorile: valori invalide, peste cerut, diferenta fara motiv. */
export function pickPayload(order: OrderDetail, draft: PickDraft) {
  const value = (p: OrderPick) => {
    const text = draft.qty[p.id];
    return text === undefined || text.trim() === '' ? Number(p.qtyPicked ?? p.qtyProposed) : parseNumber(text);
  };
  const lines: PickLineInput[] = [];
  const invalid: number[] = [];
  const over: number[] = [];
  const missingReason: number[] = [];
  for (const line of order.lines) {
    const picks = order.picks.filter((p) => p.lineId === line.id);
    const values = picks.map((p) => ({ p, v: value(p) }));
    if (values.some((x) => Number.isNaN(x.v) || x.v < 0)) invalid.push(line.id);
    const total = addDecimals(...values.map((x) => (Number.isNaN(x.v) ? '0' : decimalOf(x.v))));
    const difference = compareDecimals(total, line.qtyRequested);
    if (difference > 0) over.push(line.id);
    const reason = draft.reason[line.id] ?? line.differenceReasonId ?? undefined;
    if (difference < 0 && reason === undefined) missingReason.push(line.id);
    lines.push({
      lineId: line.id,
      differenceReasonId: difference < 0 ? (reason ?? null) : null,
      picks: values.map(({ p, v }) => ({
        lotId: p.lotId,
        serialId: p.serialId,
        lotCode: p.lotCode,
        expiryDate: p.expiryDate,
        qtyPicked: decimalOf(Number.isNaN(v) ? 0 : v),
        lotOverrideReason: null,
      })),
    });
  }
  return { lines, invalid, over, missingReason };
}

function OrderBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { busy, error, run } = useRunner();
  const reasons = useReasons(DeliveryReason.difference);
  const notes = useDeliveryNotes({ deliveryOrderId: h.id });
  const [draft, setDraft] = useState<PickDraft>({ qty: {}, reason: {} });
  const [show, setShow] = useState(false);
  const [planned, setPlanned] = useState(h.plannedDate);
  const s = h.status;
  const picking = s === DoStatus.released || s === DoStatus.picking;
  const canPick = picking && can('Sales.DeliveryOrder.Pick');
  const payload = pickPayload(order, draft);
  const pickErrors = payload.invalid.length > 0 || payload.over.length > 0;
  const act = (action: 'release' | 'withdraw' | 'cancel' | 'reopen', done: string) => void run(() => deliveryApi.orderAction(action, h.id, h.rowVersion), done);
  const savePicks = () => {
    setShow(true);
    if (pickErrors) return;
    void run(() => deliveryApi.recordPick(h.id, payload.lines), t('sales.do.picksSaved'));
  };
  const complete = () => {
    setShow(true);
    if (pickErrors || payload.missingReason.length > 0) return;
    void run(async () => {
      const saved = await deliveryApi.recordPick(h.id, payload.lines);
      return deliveryApi.orderAction('complete', h.id, saved.rowVersion);
    }, t('sales.do.completed'));
  };
  const byCustomer = [...new Set(order.lines.map((l) => l.partnerId))].map((partnerId) => order.lines.filter((l) => l.partnerId === partnerId));
  return (
    <>
      <section className="card">
        <dl className="facts">
          <dt>{t('sales.do.plannedDate')}</dt>
          <dd>{dateText(h.plannedDate)}</dd>
          <dt>{t('sales.do.assignedTo')}</dt>
          <dd>{h.assignedToName ?? '—'}</dd>
          <dt>{t('sales.et.grossKg')}</dt>
          <dd>{numberText(h.grossWeightKg)}</dd>
          <dt>{t('sales.do.packages')}</dt>
          <dd>
            {h.packagesCount ?? '—'} / {h.palletsCount ?? '—'}
          </dd>
          <dt>{t('sales.do.plan')}</dt>
          <dd>{h.deliveryPlanId == null ? '—' : <Link to={`/vanzari/livrari/${h.deliveryPlanId}`}>{h.deliveryPlanNumber ?? `#${h.deliveryPlanId}`}</Link>}</dd>
          <dt>{t('sales.do.releasedAt')}</dt>
          <dd>{dateText(h.releasedAt, true) || '—'}</dd>
        </dl>
        {h.noteToWarehouse != null && (
          <p className="muted small">
            {t('sales.order.noteToWarehouse')}: {h.noteToWarehouse}
          </p>
        )}
        {h.needsRework && <p className="banner error">{t('sales.do.reworkHelp')}</p>}
        {h.orderChanged && <p className="banner warn">{t('sales.do.orderChangedHelp')}</p>}
        <ErrorBanner message={error} />
        <div className="actions">
          {s === DoStatus.draft && can('Sales.DeliveryOrder.Edit') && (
            <label className="inline">
              {t('sales.do.plannedDate')}
              <DateInput value={planned} onChange={setPlanned} aria-label={t('sales.do.plannedDate')} />
            </label>
          )}
          {s === DoStatus.draft && can('Sales.DeliveryOrder.Edit') && planned !== h.plannedDate && planned !== '' && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                void run(
                  () =>
                    deliveryApi.saveOrder(
                      h.id,
                      {
                        plannedDate: planned,
                        priority: h.priority,
                        packagesCount: h.packagesCount,
                        palletsCount: h.palletsCount,
                        grossWeightKg: null,
                        noteToWarehouse: h.noteToWarehouse,
                        lines: null,
                      },
                      h.rowVersion,
                    ),
                  t('common.saved'),
                )
              }
            >
              {t('common.save')}
            </button>
          )}
          {s === DoStatus.draft && can('Sales.DeliveryOrder.Release') && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => act('release', t('sales.do.released'))}>
              {t('sales.do.release')}
            </button>
          )}
          {s === DoStatus.draft && can('Sales.DeliveryOrder.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                void run(
                  () => deliveryApi.deleteOrder(h.id, h.rowVersion),
                  t('sales.doc.deleted'),
                  () => void navigate('/vanzari/dispozitii'),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          )}
          {picking && can('Sales.DeliveryOrder.Release') && (
            <button type="button" className="btn" disabled={busy} onClick={() => act('withdraw', t('sales.do.withdrawn'))}>
              {t('sales.do.withdraw')}
            </button>
          )}
          {s === DoStatus.picked && can('Sales.DeliveryNote.Edit') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => deliveryApi.notesFromOrder(h.id),
                  (ids) => t('sales.do.notesGenerated', { count: ids.length }),
                  (ids) => {
                    if (ids.length === 1 && ids[0] !== undefined) void navigate(`/vanzari/avize/${ids[0]}`);
                  },
                )
              }
            >
              {t('sales.do.generateNotes')}
            </button>
          )}
          {s === DoStatus.picked && can('Sales.DeliveryOrder.Pick') && (
            <button type="button" className="btn" disabled={busy} onClick={() => act('reopen', t('sales.do.reopened'))}>
              {t('sales.do.reopen')}
            </button>
          )}
          {(s === DoStatus.released || s === DoStatus.picking || s === DoStatus.picked) && can('Sales.DeliveryOrder.Release') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => act('cancel', t('sales.doc.cancelledDone'))}>
              {t('sales.doc.cancel')}
            </button>
          )}
        </div>
      </section>
      {byCustomer.map((lines) => (
        <section key={lines[0]?.partnerId} className="card">
          <h2>{lines[0]?.partnerName}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">{t('sales.doc.col.item')}</th>
                <th scope="col">{t('sales.dn.col.order')}</th>
                <th scope="col" className="num">
                  {t('sales.do.col.requested')}
                </th>
                <th scope="col">{t('sales.do.col.lots')}</th>
                <th scope="col" className="num">
                  {t('sales.do.col.picked')}
                </th>
                <th scope="col">{t('sales.dn.col.reason')}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => (
                <LineRow
                  key={l.id}
                  line={l}
                  picks={order.picks.filter((p) => p.lineId === l.id)}
                  editable={canPick}
                  draft={draft}
                  setDraft={setDraft}
                  reasons={reasons}
                  invalid={show && (payload.invalid.includes(l.id) || payload.over.includes(l.id) || payload.missingReason.includes(l.id))}
                />
              ))}
            </tbody>
          </table>
        </section>
      ))}
      {canPick && (
        <section className="card">
          {show && payload.over.length > 0 && (
            <p className="field-error" role="alert">
              {t('sales.do.err.over')}
            </p>
          )}
          {show && payload.missingReason.length > 0 && (
            <p className="field-error" role="alert">
              {t('sales.do.err.reason')}
            </p>
          )}
          <div className="actions">
            <button type="button" className="btn" disabled={busy} onClick={savePicks}>
              {t('sales.do.savePicks')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={complete}>
              {t('sales.do.complete')}
            </button>
          </div>
          <p className="muted small">{t('sales.do.pickHelp')}</p>
        </section>
      )}
      <section className="card">
        <h2>{t('menu.salesDeliveryNotes')}</h2>
        {notes.data === undefined ? (
          <p className="muted">{t('app.loading')}</p>
        ) : notes.data.length === 0 ? (
          <p className="muted">{t('sales.do.noNotes')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.dn.col.note')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {notes.data.map((n) => (
                <tr key={n.id} className="clickable" onClick={() => void navigate(`/vanzari/avize/${n.id}`)}>
                  <td>
                    <Link to={`/vanzari/avize/${n.id}`}>{noteLabel(n.number, n.id)}</Link>
                  </td>
                  <td>{n.partnerName}</td>
                  <td>
                    <span className={NOTE_PILL[n.status] ?? 'pill'}>{t(noteStatusKey(n.status))}</span>
                  </td>
                  <td className="num">
                    {moneyText(n.totalAmount)} <span className="muted small">{n.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      <section className="card">
        <h2>{t('sales.doc.tab.trail')}</h2>
        <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.DeliveryOrder', documentId: h.id }} />
      </section>
    </>
  );
}

function LineRow({
  line: l,
  picks,
  editable,
  draft,
  setDraft,
  reasons,
  invalid,
}: {
  readonly line: OrderLine;
  readonly picks: readonly OrderPick[];
  readonly editable: boolean;
  readonly draft: PickDraft;
  readonly setDraft: (d: PickDraft) => void;
  readonly reasons: readonly { id: number; code: string; name: string }[];
  readonly invalid: boolean;
}) {
  const shortage = pickShortage(l);
  const reason = draft.reason[l.id] ?? l.differenceReasonId ?? undefined;
  return (
    <tr className={invalid ? 'invalid' : ''}>
      <td>{l.lineNo}</td>
      <td>
        {l.variantCode} · {l.variantName}
        {l.minShelfLifeDays != null && <div className="muted small">{t('sales.do.minShelfLife', { days: l.minShelfLifeDays })}</div>}
      </td>
      <td>
        <Link to={`/vanzari/comenzi/${l.salesOrderId}`}>{docLabel('CV', l.salesOrderNumber, l.salesOrderId)}</Link>
      </td>
      <td className="num">
        {numberText(l.qtyRequested)} {l.uomCode}
      </td>
      <td>
        {picks.length === 0
          ? '—'
          : picks.map((p) => (
              <div key={p.id} className="pick-row">
                <span>
                  {p.lotCode ?? t('sales.do.noLot')}
                  {p.expiryDate != null && <span className="muted small"> ({dateText(p.expiryDate)})</span>}
                </span>
                <span className="muted small">
                  {' '}
                  {t('sales.do.proposed')} {numberText(p.qtyProposed)}
                </span>
                {editable ? (
                  <input
                    className="cell-input num small"
                    inputMode="decimal"
                    value={draft.qty[p.id] ?? numberText(p.qtyPicked ?? p.qtyProposed)}
                    aria-label={t('sales.do.col.picked')}
                    onChange={(e) => setDraft({ ...draft, qty: { ...draft.qty, [p.id]: e.target.value } })}
                  />
                ) : (
                  <span> · {numberText(p.qtyPicked ?? 0)}</span>
                )}
              </div>
            ))}
      </td>
      <td className="num">
        {numberText(l.qtyPicked)}
        {compareDecimals(shortage) > 0 && Number(l.qtyPicked) > 0 && <div className="field-error small">−{numberText(shortage)}</div>}
      </td>
      <td>
        {editable ? (
          <select
            className="cell-input"
            value={reason ?? ''}
            aria-label={t('sales.dn.col.reason')}
            onChange={(e) => setDraft({ ...draft, reason: { ...draft.reason, [l.id]: e.target.value === '' ? undefined : Number(e.target.value) } })}
          >
            <option value="">{t('sales.do.noDifference')}</option>
            {reasons.map((r) => (
              <option key={r.id} value={r.id}>
                {r.code} · {r.name}
              </option>
            ))}
          </select>
        ) : (
          (reasons.find((r) => r.id === l.differenceReasonId)?.name ?? '—')
        )}
      </td>
    </tr>
  );
}
