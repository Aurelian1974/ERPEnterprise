import { useState } from 'react';
import { Link } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useMergedDraft } from '../components/useMergedDraft';
import { useDocumentAction, useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { OrderScreen, dateTimeText } from './OrderPage';
import {
  OrderStatus,
  compareVersions,
  isAfterSend,
  moneyText,
  orderApi,
  orderKeys,
  orderLabel,
  reviseLineInput,
  useOrderRevisions,
  useRevisionSnapshot,
  versionOfOrder,
  versionOfSnapshot,
  type OrderDetail,
  type OrderLine,
  type OrderRevisionRow,
} from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { decimalText, parseDecimal, problemText } from './purchasingApi';
import { trailKeys } from './trailApi';
import { LoadError } from '../components/LoadError';

const FORMAT = { qty: qtyText, price: priceText, money: moneyText, date: isoToRo };

/**
 * Achizitii › Comenzi › Revizii (02.04, A3 4.6; macheta a3-05): istoricul reviziilor unei comenzi, comparatia intre doua versiuni camp cu camp si
 * revizia noua. O crestere de valoare peste toleranta cere reaprobare si nu se retrimite pana la aprobare (53213).
 */
export function OrderRevisionsPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.rev.heading', { number: orderLabel(o.header.number, o.header.id) })} crumb="purch.order.rev.crumb">
      {(order) => <RevisionsBody key={order.header.id} order={order} />}
    </OrderScreen>
  );
}

function RevisionsBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const { busy, error, run } = useDocumentAction(orderKeys.all, trailKeys.all);
  const user = useCurrentUser();
  const revisions = useOrderRevisions(h.id);
  const rows = revisions.data ?? [];
  const waiting = rows.find((r) => r.requiredReapproval && r.sentAt === null);
  const current = h.revision;
  const [from, setFrom] = useState(Math.max(0, current - 1));
  const [to, setTo] = useState(current);
  const [revising, setRevising] = useState(false);
  const canManage = user.data?.permissions.includes('Purch.Order.Manage') ?? false;
  const canRevise = isAfterSend(h.status) && canManage;
  // Ajustare la randare (UI-19): cand comanda nu mai e trimisa (anulata, inchisa sau in reaprobare), revizia inceputa nu se mai poate salva.
  if (revising && !canRevise) setRevising(false);
  const versions = Array.from({ length: current + 1 }, (_, i) => i);

  const snapshotFrom = useRevisionSnapshot(h.id, from < current ? from : undefined);
  const snapshotTo = useRevisionSnapshot(h.id, to < current ? to : undefined);
  const viewOf = (version: number, snapshot: typeof snapshotFrom) =>
    version >= current ? versionOfOrder(order) : snapshot.data === undefined ? undefined : versionOfSnapshot(snapshot.data);
  const a = viewOf(from, snapshotFrom);
  const b = viewOf(to, snapshotTo);
  const diff = a !== undefined && b !== undefined ? compareVersions(a, b, FORMAT) : undefined;
  const wasApproved = h.approvedNetAmountRon;

  const withdraw = () => run(() => orderApi.withdraw(h.id, ''), 'purch.order.rev.withdrawn');

  return (
    <>
      <p className="sub2">{t('purch.order.rev.subtitle')}</p>
      <ErrorBanner message={error} />
      <div className="split">
        <section className="card" aria-labelledby="rev-list">
          <h2 id="rev-list">{t('purch.order.rev.list')}</h2>
          {revisions.isError && <LoadError message={problemText(revisions.error)} onRetry={() => void revisions.refetch()} />}
          <ol className="rev-list">
            {versions
              .slice()
              .reverse()
              .map((version) => {
                const isCurrent = version === current;
                return (
                  <li key={version} aria-current={isCurrent}>
                    <strong>{t('purch.order.rev.version', { revision: version })}</strong>{' '}
                    {isCurrent && waiting !== undefined && <span className="pill warn">{t('purch.order.rev.awaiting')}</span>}
                    {isCurrent && waiting === undefined && <span className="pill info">{t('purch.order.rev.currentVersion')}</span>}
                    <VersionNote order={order} row={rows.find((r) => r.revision === version - 1)} version={version} />
                  </li>
                );
              })}
          </ol>
          <p className="muted small">{t('purch.order.rev.note')}</p>
        </section>
        <section className="card" aria-labelledby="rev-compare">
          <h2 id="rev-compare">{t('purch.order.rev.compare')}</h2>
          <div className="toolbar-row">
            <label className="inline-field">
              {t('purch.order.rev.from')}
              <select className="cell-input" value={from} onChange={(e) => setFrom(Number(e.target.value))}>
                {versions.map((v) => (
                  <option key={v} value={v}>
                    {v}
                  </option>
                ))}
              </select>
            </label>
            <label className="inline-field">
              {t('purch.order.rev.to')}
              <select className="cell-input" value={to} onChange={(e) => setTo(Number(e.target.value))}>
                {versions.map((v) => (
                  <option key={v} value={v}>
                    {v}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {(snapshotFrom.isError || snapshotTo.isError) && (
            <LoadError
              message={problemText(snapshotFrom.error ?? snapshotTo.error)}
              onRetry={() => {
                void snapshotFrom.refetch();
                void snapshotTo.refetch();
              }}
            />
          )}
          {diff === undefined && current > 0 && !(snapshotFrom.isError || snapshotTo.isError) && (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )}
          {current === 0 && <p className="muted">{t('purch.order.rev.none')}</p>}
          {diff !== undefined &&
            current > 0 &&
            (diff.length === 0 ? (
              <p className="muted">{t('purch.order.rev.noDifference')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('purch.order.rev.field')}</th>
                    <th scope="col">{t('purch.order.rev.version', { revision: from })}</th>
                    <th scope="col">{t('purch.order.rev.version', { revision: to })}</th>
                  </tr>
                </thead>
                <tbody>
                  {diff.map((d, i) => (
                    <tr key={`${d.field}-${d.lineNumber ?? 0}-${i}`}>
                      <td>
                        {d.lineNumber === null
                          ? t(`purch.order.rev.field.${d.field}`)
                          : t('purch.order.rev.lineField', { line: d.lineNumber, field: t(`purch.order.rev.field.${d.field}`) })}
                      </td>
                      <td>{d.before}</td>
                      <td>{d.after}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))}
          {waiting !== undefined && (
            <p className="banner warn">
              {t('purch.order.rev.reapproval', {
                before: moneyText(waiting.netAmountRonBefore),
                after: moneyText(waiting.netAmountRonAfter),
                approved: wasApproved === null ? '—' : moneyText(wasApproved),
              })}
            </p>
          )}
          <div className="actions">
            <Link className="btn" to={`/achizitii/comenzi/${h.id}`}>
              {t('purch.order.rev.back')}
            </Link>
            {waiting !== undefined && h.status === OrderStatus.pendingApproval && canManage && (
              <button type="button" className="btn" disabled={busy} onClick={() => void withdraw()}>
                {t('purch.order.rev.withdraw')}
              </button>
            )}
            {canRevise && !revising && (
              <button type="button" className="btn primary" onClick={() => setRevising(true)}>
                {t('purch.order.rev.new')}
              </button>
            )}
          </div>
        </section>
      </div>
      {revising && <ReviseForm order={order} onDone={() => setRevising(false)} />}
    </>
  );
}

/** Randul unei versiuni din lista: de cand si de ce s-a schimbat fata de cea dinainte (revizia N-1 a inlocuit versiunea N-1 cu aceasta). */
function VersionNote({ order, row, version }: { readonly order: OrderDetail; readonly row: OrderRevisionRow | undefined; readonly version: number }) {
  if (version === 0) {
    return (
      <div className="muted small">
        {order.header.sentAt === null ? t('purch.order.rev.notSent') : t('purch.order.rev.sentAt', { when: dateTimeText(order.header.sentAt) })}
      </div>
    );
  }
  if (row === undefined) return null;
  return (
    <div className="muted small">
      {dateTimeText(row.changedAt)} · {row.reason}
      <div>
        {moneyText(row.netAmountRonBefore)} → {moneyText(row.netAmountRonAfter)} ·{' '}
        {t(row.requiredReapproval ? 'purch.order.rev.withReapproval' : 'purch.order.rev.noReapproval')}
        {row.sentAt === null && row.requiredReapproval && <> · {t('purch.order.rev.notSentYet')}</>}
      </div>
    </div>
  );
}

const qtyKey = (l: Pick<OrderLine, 'lineNumber'>) => `qty:${l.lineNumber}`;
const priceKey = (l: Pick<OrderLine, 'lineNumber'>) => `price:${l.lineNumber}`;

function ReviseForm({ order, onDone }: { readonly order: OrderDetail; readonly onDone: () => void }) {
  const h = order.header;
  const { busy, error, run } = useServerAction(orderKeys.all, trailKeys.all);
  const lines = order.lines.filter((l) => !l.isClosed);
  // Randurile pe numarul liniei, cel dupa care revizia potriveste liniile pe server; o linie schimbata si de altcineva pleaca cu versiunea veche, deci e refuzata.
  const { draft, set, version, saved } = useMergedDraft<Readonly<Record<string, string>>>(
    {
      reason: '',
      date: h.requestedDate,
      ...Object.fromEntries(
        lines.flatMap((l) => [
          [qtyKey(l), decimalText(l.qty)],
          [priceKey(l), decimalText(l.unitPrice)],
        ]),
      ),
    },
    h.rowVersion,
  );
  const { reason = '', date = '' } = draft;

  const parsed = lines.map((l) => ({ line: l, qty: parseDecimal(draft[qtyKey(l)] ?? ''), price: parseDecimal(draft[priceKey(l)] ?? '') }));
  const invalid = reason.trim() === '' || date === '' || parsed.some((p) => Number.isNaN(p.qty) || p.qty <= 0 || Number.isNaN(p.price));
  const changed = date !== h.requestedDate || parsed.some((p) => p.qty !== Number(p.line.qty) || p.price !== Number(p.line.unitPrice));

  const submit = () =>
    run(
      () =>
        withShownRows(
          orderApi.revise({
            id: h.id,
            reason: reason.trim(),
            requestedDate: date === h.requestedDate ? null : date,
            paymentTermDays: null,
            advancePct: null,
            incoterm: null,
            incotermPlace: null,
            transportModeCode: null,
            supplierEmail: null,
            noteToSupplier: null,
            internalNote: null,
            rowVersion: version ?? h.rowVersion,
            // Liniile inchise raman in comanda cu valorile lor; cele deschise iau cantitatea si pretul din formular. O linie cu mai multe livrari isi pastreaza livrarile.
            lines: order.lines.map((l) => {
              const p = parsed.find((x) => x.line.id === l.id);
              return reviseLineInput(l, p?.qty ?? Number(l.qty), p?.price ?? Number(l.unitPrice), date === h.requestedDate ? null : date);
            }),
          }),
          // Formularul arata numai liniile deschise, fara numar: refuzul numeste articolul.
          order.lines,
          (l) => l.variantCode,
        ),
      (result) => t(result.needsApproval ? 'purch.order.rev.savedApproval' : 'purch.order.rev.saved'),
      (result) => {
        saved(draft, result.rowVersion);
        onDone();
      },
    );

  return (
    <section className="card" aria-labelledby="revise-title">
      <h2 id="revise-title">{t('purch.order.rev.new')}</h2>
      <p className="muted small">{t('purch.order.rev.formNote')}</p>
      <label className="stacked">
        {t('purch.order.rev.reason')}
        <textarea className="cell-input" rows={2} maxLength={500} value={reason} onChange={(e) => set({ reason: e.target.value })} />
      </label>
      <label className="stacked">
        {t('purch.order.rev.requestedDate')}
        <DateInput value={date} required onChange={(value) => set({ date: value })} aria-label={t('purch.order.rev.requestedDate')} />
      </label>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.order.col.item')}</th>
            <th scope="col">{t('purch.order.col.uom')}</th>
            <th scope="col" className="num">
              {t('purch.order.col.qty')}
            </th>
            <th scope="col" className="num">
              {t('purch.order.col.price')}
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.id}>
              <td>
                <strong>{l.variantCode}</strong> {l.variantName}
              </td>
              <td>{l.uomCode}</td>
              <td className="num">
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  value={draft[qtyKey(l)] ?? ''}
                  disabled={l.schedules.length > 1}
                  aria-label={t('purch.order.col.qty')}
                  title={l.schedules.length > 1 ? t('purch.order.rev.multiDelivery') : undefined}
                  onChange={(e) => set({ [qtyKey(l)]: e.target.value })}
                />
              </td>
              <td className="num">
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  value={draft[priceKey(l)] ?? ''}
                  aria-label={t('purch.order.col.price')}
                  onChange={(e) => set({ [priceKey(l)]: e.target.value })}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy || invalid || !changed} onClick={() => void submit()}>
          {t('purch.order.rev.save')}
        </button>
      </div>
    </section>
  );
}
