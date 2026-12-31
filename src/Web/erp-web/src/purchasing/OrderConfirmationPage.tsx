import { useNavigate } from 'react-router';
import { withShownRows } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useLeave } from '../components/useLeave';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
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
  type OrderLine,
  type OrderSchedule,
  type ScheduleDiff,
} from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { decimalText, parseDecimal } from './purchasingApi';
import { trailKeys } from './trailApi';

type Pick12 = 1 | 2 | null;

const isLess = (diff: ScheduleDiff) => diff.qtyDelta !== null && compareDecimals(diff.qtyDelta) < 0;

/** Livrarile se sterg si se rescriu la revizie, deci randurile se tin pe numarul liniei si al livrarii, nu pe `id`. */
type ScheduleField = 'qty' | 'date' | 'qtyDecision' | 'backlogDate' | 'dateDecision';
const scheduleKey = (field: ScheduleField, line: OrderLine, s: OrderSchedule) => `${field}:${line.lineNumber}:${s.seq}`;
const lineKey = (field: 'price' | 'priceDecision', line: OrderLine) => `${field}:${line.lineNumber}`;

type ConfirmDraft = Readonly<Record<string, string>>;

/** Valorile formularului: ce a confirmat furnizorul data trecuta, altfel ce i s-a cerut, fara decizii. */
const confirmValues = (order: OrderDetail): ConfirmDraft =>
  Object.fromEntries([
    ['supplierRef', order.header.supplierConfirmationRef ?? ''],
    ...order.lines.flatMap((l) => [
      [lineKey('price', l), decimalText(l.confirmedUnitPrice ?? l.unitPrice)],
      [lineKey('priceDecision', l), ''],
      ...l.schedules.flatMap((s) => [
        [scheduleKey('qty', l, s), decimalText(s.confirmedQty ?? s.qty)],
        [scheduleKey('date', l, s), s.confirmedDate ?? s.requestedDate],
        [scheduleKey('qtyDecision', l, s), ''],
        [scheduleKey('backlogDate', l, s), ''],
        [scheduleKey('dateDecision', l, s), ''],
      ]),
    ]),
  ]) as ConfirmDraft;

/** Decizia se tine cu diferenta pe care s-a luat: daca altcineva schimba intre timp ce s-a cerut sau ce s-a confirmat, se cere din nou. */
const decisionText = (value: Pick12, asked: string, confirmed: string) => (value === null ? '' : `${value}|${asked}|${confirmed}`);
const decisionOf = (text: string | undefined, asked: string, confirmed: string): Pick12 =>
  text === decisionText(1, asked, confirmed) ? 1 : text === decisionText(2, asked, confirmed) ? 2 : null;

/**
 * Achizitii › Comenzi › Confirmare (02.04, A3 4.4; macheta a3-04): ce a confirmat furnizorul fata de ce s-a cerut, pe livrari, cu decizia pe fiecare diferenta
 * (cantitate mai mica: inchide restul sau restanta; data mai tarzie si pret peste toleranta: accepta sau contesta). Salvarea fara decizie e refuzata (53211).
 */
export function OrderConfirmationPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.confirm.heading', { number: orderLabel(o.header.number, o.header.id) })} crumb="purch.order.confirm.crumb">
      {(order) =>
        isAfterSend(order.header.status) ? (
          <ConfirmBody key={order.header.id} order={order} />
        ) : (
          <p className="banner warn">{t('purch.order.confirm.notSent')}</p>
        )
      }
    </OrderScreen>
  );
}

function ConfirmBody({ order }: { readonly order: OrderDetail }) {
  const h = order.header;
  const navigate = useNavigate();
  const leave = useLeave();
  const { busy, error, run } = useServerAction(orderKeys.all, trailKeys.all);
  const { draft, set, version, saved } = useMergedDraft(confirmValues(order), h.rowVersion);
  // Serverul nu primeste versiunea comenzii la confirmare: o valoare scrisa aici si schimbata intre timp de altcineva ar fi suprascrisa pe tacute.
  const isChangedElsewhere = version !== h.rowVersion;
  const text = (key: string) => draft[key] ?? '';

  const open = order.lines.filter((l) => !l.isClosed);
  const confirmedPrice = (line: OrderLine) => {
    const price = parseDecimal(text(lineKey('price', line)));
    return Number.isNaN(price) ? null : decimalOf(price);
  };
  const checks = useConfirmedPriceChecks(
    h.id,
    open.flatMap((l) => {
      const price = confirmedPrice(l);
      return price === null || compareDecimals(price, l.unitPrice) === 0 ? [] : [{ lineId: l.id, confirmedUnitPrice: price }];
    }),
  );

  const analysis = open.map((line) => {
    const priceInput = text(lineKey('price', line));
    const price = parseDecimal(priceInput);
    const { over: priceDiff, checking } = priceState(line.unitPrice, Number.isNaN(price) ? null : decimalOf(price), line.id, checks);
    const rows = line.schedules.map((s) => {
      const qtyInput = text(scheduleKey('qty', line, s));
      const date = text(scheduleKey('date', line, s));
      const qty = parseDecimal(qtyInput);
      const diff = scheduleDiff(
        { qty: s.qty, requestedDate: s.requestedDate },
        { qty: Number.isNaN(qty) ? null : decimalOf(qty), date: date === '' ? null : date },
      );
      return {
        schedule: s,
        qty,
        qtyInput,
        date,
        diff,
        invalid: Number.isNaN(qty) || qty < 0 || qty > Number(s.qty),
        qtyDecision: decisionOf(draft[scheduleKey('qtyDecision', line, s)], s.qty, qtyInput),
        backlogDate: text(scheduleKey('backlogDate', line, s)),
        dateDecision: decisionOf(draft[scheduleKey('dateDecision', line, s)], s.requestedDate, date),
      };
    });
    return { line, price, priceInput, priceDecision: decisionOf(draft[lineKey('priceDecision', line)], line.unitPrice, priceInput), priceDiff, checking, rows };
  });

  const checking = analysis.some((a) => a.checking);
  const needsDecision = analysis.some(
    (a) =>
      Number.isNaN(a.price) ||
      (a.priceDiff && a.priceDecision === null) ||
      a.rows.some(
        (r) => r.invalid || (isLess(r.diff) && r.qtyDecision === null) || (r.diff.daysDelta !== null && r.diff.daysDelta > 0 && r.dateDecision === null),
      ),
  );

  const setSchedule = (line: OrderLine, s: OrderSchedule, patch: Partial<Record<ScheduleField, string>>) =>
    set(Object.fromEntries(Object.entries(patch).map(([field, value]) => [scheduleKey(field as ScheduleField, line, s), value])));

  const save = async () => {
    const body: ConfirmLineInput[] = analysis.map(({ line, price, priceDiff, priceDecision, rows }) => ({
      lineId: line.id,
      confirmedUnitPrice: decimalOf(price),
      priceDecision: priceDiff ? priceDecision : null,
      schedules: rows.map(({ schedule, qty, date, diff, qtyDecision, backlogDate, dateDecision }) => {
        const less = isLess(diff);
        const later = diff.daysDelta !== null && diff.daysDelta > 0;
        return {
          scheduleId: schedule.id,
          confirmedQty: decimalOf(qty),
          confirmedDate: date === '' ? null : date,
          qtyDecision: less ? qtyDecision : null,
          backlogDate: less && qtyDecision === 2 && backlogDate !== '' ? backlogDate : null,
          dateDecision: later ? dateDecision : null,
        };
      }),
    }));
    const done = await run(
      () => withShownRows(orderApi.confirm(h.id, text('supplierRef'), body), analysis, (a) => a.line.variantCode),
      'purch.order.confirm.saved',
      () => saved(draft),
    );
    if (done) void navigate(`/achizitii/comenzi/${h.id}`);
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
            {analysis.flatMap(({ line, priceInput, priceDecision, priceDiff, rows }) =>
              rows.map((r, index) => {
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
                        value={r.qtyInput}
                        aria-label={t('purch.order.confirm.confirmedQty')}
                        aria-invalid={r.invalid}
                        onChange={(e) => setSchedule(line, r.schedule, { qty: e.target.value, qtyDecision: '' })}
                      />
                    </td>
                    <td>
                      <DateInput
                        value={r.date}
                        onChange={(v) => setSchedule(line, r.schedule, { date: v, dateDecision: '' })}
                        aria-label={t('purch.order.confirm.confirmedDate')}
                      />
                    </td>
                    <td className="num">
                      {first && (
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={priceInput}
                          aria-label={t('purch.order.confirm.confirmedPrice')}
                          onChange={(e) => set({ [lineKey('price', line)]: e.target.value, [lineKey('priceDecision', line)]: '' })}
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
                          value={r.qtyDecision}
                          options={[
                            [1, t('purch.order.confirm.closeRest')],
                            [2, t('purch.order.confirm.backlog')],
                          ]}
                          onChange={(v) => setSchedule(line, r.schedule, { qtyDecision: decisionText(v, r.schedule.qty, r.qtyInput) })}
                        />
                      )}
                      {less && r.qtyDecision === 2 && (
                        <label className="inline-field">
                          {t('purch.order.confirm.backlogDate')}
                          <DateInput
                            value={r.backlogDate}
                            onChange={(v) => setSchedule(line, r.schedule, { backlogDate: v })}
                            aria-label={t('purch.order.confirm.backlogDate')}
                          />
                        </label>
                      )}
                      {later && (
                        <DecisionPick
                          label={t('purch.order.confirm.dateDecision')}
                          value={r.dateDecision}
                          options={[
                            [1, t('purch.order.confirm.accept')],
                            [2, t('purch.order.confirm.contest')],
                          ]}
                          onChange={(v) => setSchedule(line, r.schedule, { dateDecision: decisionText(v, r.schedule.requestedDate, r.date) })}
                        />
                      )}
                      {first && priceDiff && (
                        <DecisionPick
                          label={t('purch.order.confirm.priceDecision')}
                          value={priceDecision}
                          options={[
                            [1, t('purch.order.confirm.accept')],
                            [2, t('purch.order.confirm.contest')],
                          ]}
                          onChange={(v) => set({ [lineKey('priceDecision', line)]: decisionText(v, line.unitPrice, priceInput) })}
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
          <input className="cell-input" value={text('supplierRef')} maxLength={100} onChange={(e) => set({ supplierRef: e.target.value })} />
        </label>
        <p className="muted small">{t('purch.order.confirm.journal')}</p>
        {isChangedElsewhere ? (
          <p className="banner warn">{t('purch.order.confirm.changed')}</p>
        ) : (
          needsDecision && <p className="banner warn">{t('purch.order.confirm.needsDecision')}</p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn" onClick={() => leave(`/achizitii/comenzi/${h.id}`)}>
            {t('purch.order.confirm.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || checking || needsDecision || isChangedElsewhere} onClick={() => void save()}>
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
