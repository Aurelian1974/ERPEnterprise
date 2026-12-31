import { addDecimals, compareDecimals, decimalOf } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useLeave } from '../components/useLeave';
import { useMergedDraft } from '../components/useMergedDraft';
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
      <OrderBody key={h.id} order={order.data} />
    </Shell>
  );
}

/** Numai ce s-a schimbat fata de datele citite: cantitatea scrisa pe alegere (`id`-ul ei) si motivul ales pe linie (undefined = sters). */
interface PickDraft {
  readonly qty: Record<number, string>;
  readonly reason: Record<number, number | undefined>;
}

const reasonOf = (line: OrderLine, draft: PickDraft) => (line.id in draft.reason ? draft.reason[line.id] : (line.differenceReasonId ?? undefined));

const reasonKey = (line: Pick<OrderLine, 'id'>) => `reason:${line.id}`;
/**
 * Cheia unei alegeri in schita: linia, lotul si seria, nu `id`-ul. Serverul rescrie alegerile la fiecare salvare a pregatirii, deci dupa
 * recitire au alte `id`-uri, iar cantitatea scrisa intre timp s-ar pierde. Doua alegeri cu acelasi lot pe linie se deosebesc prin ordine.
 */
function pickKeys(picks: readonly OrderPick[]): ReadonlyMap<number, string> {
  const seen = new Map<string, number>();
  return new Map(
    picks.map((p) => {
      const same = JSON.stringify([p.lineId, p.lotId, p.serialId, p.lotCode, p.expiryDate]);
      const order = (seen.get(same) ?? 0) + 1;
      seen.set(same, order);
      return [p.id, `pick:${order}:${same}`];
    }),
  );
}

const shownQty = (p: OrderPick) => numberText(p.qtyPicked ?? p.qtyProposed);
const shownReason = (line: OrderLine) => (line.differenceReasonId == null ? '' : String(line.differenceReasonId));

/** Valorile din casetele pregatirii, asa cum le da serverul. */
const pickValues = (order: OrderDetail, keys: ReadonlyMap<number, string>): Readonly<Record<string, string>> =>
  Object.fromEntries<string>([
    ...order.picks.map((p) => [keys.get(p.id) ?? '', shownQty(p)] as const),
    ...order.lines.map((l) => [reasonKey(l), shownReason(l)] as const),
  ]);

function pickDraft(order: OrderDetail, keys: ReadonlyMap<number, string>, values: Readonly<Record<string, string>>): PickDraft {
  const qty = order.picks.flatMap((p) => {
    const text = values[keys.get(p.id) ?? ''];
    return text === undefined || text === shownQty(p) ? [] : [[p.id, text] as const];
  });
  const reason = order.lines.flatMap((l) => {
    const value = values[reasonKey(l)];
    return value === undefined || value === shownReason(l) ? [] : [[l.id, value === '' ? undefined : Number(value)] as const];
  });
  return { qty: Object.fromEntries(qty), reason: Object.fromEntries(reason) };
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
    const reason = reasonOf(line, draft);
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
  const stopped = useErrorStop();
  const h = order.header;
  const navigate = useNavigate();
  const leave = useLeave();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run } = useRunner(h.rowVersion);
  const reasons = useReasons(DeliveryReason.difference);
  const notes = useDeliveryNotes({ deliveryOrderId: h.id });
  const keys = pickKeys(order.picks);
  const s = h.status;
  const picking = s === DoStatus.released || s === DoStatus.picking;
  const canPick = picking && can('Sales.DeliveryOrder.Pick');
  const canPlan = s === DoStatus.draft && can('Sales.DeliveryOrder.Edit');
  const picked = useMergedDraft(pickValues(order, keys), h.rowVersion, undefined, canPick);
  const draft = pickDraft(order, keys, picked.draft);
  const [show, setShow] = useState(false);
  const date = useMergedDraft({ planned: h.plannedDate }, h.rowVersion, undefined, canPlan);
  const { planned } = date.draft;
  // Ajustare la randare (UI-19): cand alt utilizator schimba starea, erorile cantitatilor golite nu mai au rost.
  if (!canPick && show) setShow(false);
  const payload = pickPayload(order, draft);
  const pickErrors = payload.invalid.length > 0 || payload.over.length > 0;
  /** Actiunile pe dispozitia salvata: data si cantitatile nesalvate se pierd numai cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      picked.reset();
      date.reset();
      setShow(false);
      work();
    }, 'form');
  const act = (action: 'release' | 'withdraw' | 'cancel' | 'reopen', done: string) =>
    actOnSaved(
      () =>
        void run(
          tracked(() => deliveryApi.orderAction(action, h.id, version)),
          done,
        ),
    );
  const hideErrors = () => setShow(false);
  // Schita se socoteste salvata inaintea recitirii: daca aceasta esueaza, pe ecran ramane ce s-a trimis, iar la reusita intra datele noi.
  const recordPicks = tracked(async () => {
    const saved = await withShownRows(
      deliveryApi.recordPick(h.id, payload.lines, picked.version ?? h.rowVersion),
      payload.lines,
      (x) => order.lines.find((l) => l.id === x.lineId)?.lineNo,
    );
    picked.saved(picked.draft, saved.rowVersion);
    return saved;
  });
  const saveDate = tracked(async () => {
    const saved = await deliveryApi.saveOrder(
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
      date.version ?? h.rowVersion,
    );
    date.saved({ planned }, saved.rowVersion);
    return saved;
  });
  const savePicks = () => {
    setShow(true);
    if (stopped(pickErrors)) return;
    void run(recordPicks, t('sales.do.picksSaved'), hideErrors);
  };
  const complete = () => {
    setShow(true);
    if (stopped(pickErrors || payload.missingReason.length > 0)) return;
    void run(
      tracked(async () => {
        const saved = await recordPicks();
        return deliveryApi.orderAction('complete', h.id, saved.rowVersion);
      }),
      t('sales.do.completed'),
      hideErrors,
    );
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
          {canPlan && (
            <label className="inline">
              {t('sales.do.plannedDate')}
              <DateInput value={planned} onChange={(value) => date.set({ planned: value })} aria-label={t('sales.do.plannedDate')} />
            </label>
          )}
          {canPlan && date.isDirty && planned !== '' && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(saveDate, t('common.saved'))}>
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
                actOnSaved(
                  () =>
                    void run(
                      () => deliveryApi.deleteOrder(h.id, version),
                      t('sales.doc.deleted'),
                      () => leave('/vanzari/dispozitii'),
                    ),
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
                  keys={keys}
                  values={picked.draft}
                  reason={reasonOf(l, draft)}
                  onChange={picked.set}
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
          notes.isError ? (
            <LoadError message={errorText(notes.error)} onRetry={() => void notes.refetch()} />
          ) : (
            <p className="muted">{t('app.loading')}</p>
          )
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
  keys,
  values,
  reason,
  onChange,
  reasons,
  invalid,
}: {
  readonly line: OrderLine;
  readonly picks: readonly OrderPick[];
  readonly editable: boolean;
  readonly keys: ReadonlyMap<number, string>;
  readonly values: Readonly<Record<string, string>>;
  readonly reason: number | undefined;
  readonly onChange: (patch: Readonly<Record<string, string>>) => void;
  readonly reasons: readonly { id: number; code: string; name: string }[];
  readonly invalid: boolean;
}) {
  const shortage = pickShortage(l);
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
                    value={values[keys.get(p.id) ?? ''] ?? shownQty(p)}
                    aria-label={t('sales.do.col.picked')}
                    onChange={(e) => onChange({ [keys.get(p.id) ?? '']: e.target.value })}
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
            onChange={(e) => onChange({ [reasonKey(l)]: e.target.value })}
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
