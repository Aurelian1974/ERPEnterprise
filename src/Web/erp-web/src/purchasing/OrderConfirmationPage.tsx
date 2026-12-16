import { useMemo, useState, useRef } from 'react';
import { Link, useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { absDecimal, compareDecimals, decimalOf } from '../format/money';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { OrderScreen } from './OrderPage';
import {
  isAfterSend,
  orderApi,
  orderKeys,
  orderLabel,
  priceState,
  scheduleDiff,
  useConfirmedPriceChecks,
  type ConfirmLineInput,
  type OrderDetail,
  type ScheduleDiff,
} from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { decimalText, parseDecimal, problemText } from './purchasingApi';

type Pick12 = 1 | 2 | null;

const isLess = (diff: ScheduleDiff) => diff.qtyDelta !== null && compareDecimals(diff.qtyDelta) < 0;

interface ScheduleState {
  qty: string;
  date: string;
  qtyDecision: Pick12;
  backlogDate: string;
  dateDecision: Pick12;
}

interface LineState {
  price: string;
  priceDecision: Pick12;
}

/**
 * Achizitii › Comenzi › Confirmare (02.04, A3 4.4; macheta a3-04): ce a confirmat furnizorul fata de ce s-a cerut, pe livrari, cu decizia pe fiecare diferenta
 * (cantitate mai mica: inchide restul sau restanta; data mai tarzie si pret peste toleranta: accepta sau contesta). Salvarea fara decizie e refuzata (53211).
 */
export function OrderConfirmationPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.confirm.heading', { number: orderLabel(o.header.number, o.header.id) })} crumb="purch.order.confirm.crumb">
      {(order) => (isAfterSend(order.header.status) ? <ConfirmBody order={order} /> : <p className="banner warn">{t('purch.order.confirm.notSent')}</p>)}
    </OrderScreen>
  );
}

function ConfirmBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [supplierRef, setSupplierRef] = useState(h.supplierConfirmationRef ?? '');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const [schedules, setSchedules] = useState<Record<number, ScheduleState>>(() =>
    Object.fromEntries(
      order.lines.flatMap((l) =>
        l.schedules.map((s) => [
          s.id,
          {
            qty: decimalText(s.confirmedQty ?? s.qty),
            date: s.confirmedDate ?? s.requestedDate,
            qtyDecision: null,
            backlogDate: '',
            dateDecision: null,
          } satisfies ScheduleState,
        ]),
      ),
    ),
  );
  const [lines, setLines] = useState<Record<number, LineState>>(() =>
    Object.fromEntries(
      order.lines.map((l) => [
        l.id,
        {
          price: decimalText(l.confirmedUnitPrice ?? l.unitPrice),
          priceDecision: null,
        } satisfies LineState,
      ]),
    ),
  );

  const open = order.lines.filter((l) => !l.isClosed);
  const confirmedPrice = (id: number) => {
    const price = parseDecimal(lines[id]?.price ?? '');
    return Number.isNaN(price) ? null : decimalOf(price);
  };
  const checks = useConfirmedPriceChecks(
    h.id,
    open.flatMap((l) => {
      const price = confirmedPrice(l.id);
      return price === null || compareDecimals(price, l.unitPrice) === 0 ? [] : [{ lineId: l.id, confirmedUnitPrice: price }];
    }),
  );

  const analysis = useMemo(
    () =>
      order.lines
        .filter((l) => !l.isClosed)
        .map((line) => {
          const price = parseDecimal(lines[line.id]?.price ?? '');
          const { over: priceDiff, checking } = priceState(line.unitPrice, Number.isNaN(price) ? null : decimalOf(price), line.id, checks);
          const rows = line.schedules.map((s) => {
            const st = schedules[s.id];
            const qty = parseDecimal(st?.qty ?? '');
            const diff = scheduleDiff(
              { qty: s.qty, requestedDate: s.requestedDate },
              { qty: Number.isNaN(qty) ? null : decimalOf(qty), date: st?.date === '' ? null : (st?.date ?? null) },
            );
            return { schedule: s, qty, diff, invalid: Number.isNaN(qty) || qty < 0 || qty > Number(s.qty) };
          });
          return { line, price, priceDiff, checking, rows };
        }),
    [order.lines, lines, schedules, checks],
  );

  const checking = analysis.some((a) => a.checking);
  const needsDecision = analysis.some(
    (a) =>
      Number.isNaN(a.price) ||
      (a.priceDiff && lines[a.line.id]?.priceDecision === null) ||
      a.rows.some(
        (r) =>
          r.invalid ||
          (isLess(r.diff) && schedules[r.schedule.id]?.qtyDecision === null) ||
          (r.diff.daysDelta !== null && r.diff.daysDelta > 0 && schedules[r.schedule.id]?.dateDecision === null),
      ),
  );

  const setSchedule = (id: number, patch: Partial<ScheduleState>) => setSchedules((all) => ({ ...all, [id]: { ...all[id], ...patch } as ScheduleState }));
  const setLine = (id: number, patch: Partial<LineState>) => setLines((all) => ({ ...all, [id]: { ...all[id], ...patch } as LineState }));

  const save = async () => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      const body: ConfirmLineInput[] = analysis.map(({ line, price, priceDiff, rows }) => ({
        lineId: line.id,
        confirmedUnitPrice: decimalOf(price),
        priceDecision: priceDiff ? (lines[line.id]?.priceDecision ?? null) : null,
        schedules: rows.map(({ schedule, qty, diff }) => {
          const st = schedules[schedule.id] as ScheduleState;
          const less = isLess(diff);
          const later = diff.daysDelta !== null && diff.daysDelta > 0;
          return {
            scheduleId: schedule.id,
            confirmedQty: decimalOf(qty),
            confirmedDate: st.date === '' ? null : st.date,
            qtyDecision: less ? st.qtyDecision : null,
            backlogDate: less && st.qtyDecision === 2 && st.backlogDate !== '' ? st.backlogDate : null,
            dateDecision: later ? st.dateDecision : null,
          };
        }),
      }));
      await orderApi.confirm(h.id, supplierRef, body);
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
      notify(t('purch.order.confirm.saved'));
      void navigate(`/achizitii/comenzi/${h.id}`);
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  return (
    <>
      <p className="sub2">{t('purch.order.confirm.subtitle')}</p>
      <section className="card">
        <h2>{t('purch.order.confirm.table')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" rowSpan={2}>
                {t('purch.order.col.item')}
              </th>
              <th scope="col" colSpan={3}>
                {t('purch.order.confirm.asked')}
              </th>
              <th scope="col" colSpan={3}>
                {t('purch.order.confirm.confirmed')}
              </th>
              <th scope="col" rowSpan={2}>
                {t('purch.order.confirm.difference')}
              </th>
              <th scope="col" rowSpan={2}>
                {t('purch.order.confirm.decision')}
              </th>
            </tr>
            <tr>
              <th scope="col" className="num">
                {t('purch.order.col.qty')}
              </th>
              <th scope="col">{t('purch.order.confirm.date')}</th>
              <th scope="col" className="num">
                {t('purch.order.col.price')}
              </th>
              <th scope="col" className="num">
                {t('purch.order.col.qty')}
              </th>
              <th scope="col">{t('purch.order.confirm.date')}</th>
              <th scope="col" className="num">
                {t('purch.order.col.price')}
              </th>
            </tr>
          </thead>
          <tbody>
            {analysis.flatMap(({ line, priceDiff, rows }) =>
              rows.map((r, index) => {
                const st = schedules[r.schedule.id] as ScheduleState;
                const ls = lines[line.id] as LineState;
                const less = isLess(r.diff);
                const later = r.diff.daysDelta !== null && r.diff.daysDelta > 0;
                const first = index === 0;
                return (
                  <tr key={r.schedule.id}>
                    <td>
                      <strong>{line.variantCode}</strong>
                      {rows.length > 1 && <span className="muted small"> · {t('purch.order.confirm.delivery', { seq: r.schedule.seq })}</span>}
                    </td>
                    <td className="num">{qtyText(r.schedule.qty)}</td>
                    <td>{isoToRo(r.schedule.requestedDate)}</td>
                    <td className="num">{first ? priceText(line.unitPrice) : ''}</td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={st.qty}
                        aria-label={t('purch.order.confirm.confirmedQty')}
                        aria-invalid={r.invalid}
                        onChange={(e) => setSchedule(r.schedule.id, { qty: e.target.value, qtyDecision: null })}
                      />
                    </td>
                    <td>
                      <DateInput
                        value={st.date}
                        onChange={(v) => setSchedule(r.schedule.id, { date: v, dateDecision: null })}
                        aria-label={t('purch.order.confirm.confirmedDate')}
                      />
                    </td>
                    <td className="num">
                      {first && (
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={ls.price}
                          aria-label={t('purch.order.confirm.confirmedPrice')}
                          onChange={(e) => setLine(line.id, { price: e.target.value, priceDecision: null })}
                        />
                      )}
                    </td>
                    <td className="small">
                      {r.diff.qtyDelta !== null && (
                        <div>
                          {less ? '−' : '+'}
                          {qtyText(absDecimal(r.diff.qtyDelta))}
                        </div>
                      )}
                      {r.diff.daysDelta !== null && (
                        <div>
                          {r.diff.daysDelta > 0 ? '+' : '−'}
                          {t('purch.order.confirm.days', { count: Math.abs(r.diff.daysDelta) })}
                        </div>
                      )}
                      {first && priceDiff && <div>{t('purch.order.confirm.priceOver')}</div>}
                    </td>
                    <td className="small">
                      {less && (
                        <DecisionPick
                          label={t('purch.order.confirm.qtyDecision')}
                          value={st.qtyDecision}
                          options={[
                            [1, t('purch.order.confirm.closeRest')],
                            [2, t('purch.order.confirm.backlog')],
                          ]}
                          onChange={(v) => setSchedule(r.schedule.id, { qtyDecision: v })}
                        />
                      )}
                      {less && st.qtyDecision === 2 && (
                        <label className="inline-field">
                          {t('purch.order.confirm.backlogDate')}
                          <DateInput
                            value={st.backlogDate}
                            onChange={(v) => setSchedule(r.schedule.id, { backlogDate: v })}
                            aria-label={t('purch.order.confirm.backlogDate')}
                          />
                        </label>
                      )}
                      {later && (
                        <DecisionPick
                          label={t('purch.order.confirm.dateDecision')}
                          value={st.dateDecision}
                          options={[
                            [1, t('purch.order.confirm.accept')],
                            [2, t('purch.order.confirm.contest')],
                          ]}
                          onChange={(v) => setSchedule(r.schedule.id, { dateDecision: v })}
                        />
                      )}
                      {first && priceDiff && (
                        <DecisionPick
                          label={t('purch.order.confirm.priceDecision')}
                          value={ls.priceDecision}
                          options={[
                            [1, t('purch.order.confirm.accept')],
                            [2, t('purch.order.confirm.contest')],
                          ]}
                          onChange={(v) => setLine(line.id, { priceDecision: v })}
                        />
                      )}
                    </td>
                  </tr>
                );
              }),
            )}
          </tbody>
        </table>
        <p className="muted small">{t('purch.order.confirm.rules')}</p>
      </section>
      <section className="card">
        <h2>{t('purch.order.confirm.received')}</h2>
        <label className="stacked">
          {t('purch.order.confirm.supplierRef')}
          <input className="cell-input" value={supplierRef} maxLength={100} onChange={(e) => setSupplierRef(e.target.value)} />
        </label>
        <p className="muted small">{t('purch.order.confirm.journal')}</p>
        {needsDecision && <p className="banner warn">{t('purch.order.confirm.needsDecision')}</p>}
        <ErrorBanner message={error} />
        <div className="actions">
          <Link className="btn" to={`/achizitii/comenzi/${h.id}`}>
            {t('purch.order.confirm.cancel')}
          </Link>
          <button type="button" className="btn primary" disabled={busy || checking || needsDecision} onClick={() => void save()}>
            {t('purch.order.confirm.save')}
          </button>
        </div>
      </section>
    </>
  );
}

function DecisionPick({
  label,
  value,
  options,
  onChange,
}: {
  readonly label: string;
  readonly value: Pick12;
  readonly options: readonly (readonly [1 | 2, string])[];
  readonly onChange: (value: Pick12) => void;
}) {
  return (
    <select
      className="cell-input"
      aria-label={label}
      value={value ?? ''}
      aria-invalid={value === null}
      onChange={(e) => onChange(e.target.value === '' ? null : (Number(e.target.value) as 1 | 2))}
    >
      <option value="">{label}…</option>
      {options.map(([v, text]) => (
        <option key={v} value={v}>
          {text}
        </option>
      ))}
    </select>
  );
}
