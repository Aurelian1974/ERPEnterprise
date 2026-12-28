import { amountSign, negateAmount, sumAmounts } from '../format/money';
import { useState } from 'react';
import { Link, useNavigate, useOutletContext } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { isoToday } from '../users/userModel';
import { useBankAccounts } from './bankApi';
import { formatAmount } from './cashApi';
import { eInvoiceLabel, Role, settlementKeys, type DueItem } from './settlementApi';
import { LoadError } from '../components/LoadError';
import { downloadFile } from '../api/download';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { useRereadOnRefusal } from '../components/useRereadOnRefusal';

type Range = 14 | 28;
type View = 'list' | 'calendar';
/** Ziua selectata: data ISO sau „overdue” (restantele). */
type Selected = string;

const weekdays: readonly TextKey[] = ['due.wd.sun', 'due.wd.mon', 'due.wd.tue', 'due.wd.wed', 'due.wd.thu', 'due.wd.fri', 'due.wd.sat'];

/** Ziua scurta din scadentar: „Lu 16.11”. */
export function dayLabel(iso: string): string {
  const [y = 0, m = 1, d = 1] = iso.split('-').map(Number);
  const weekday = weekdays[new Date(Date.UTC(y, m - 1, d)).getUTCDay()] ?? 'due.wd.mon';
  return `${t(weekday)} ${String(d).padStart(2, '0')}.${String(m).padStart(2, '0')}`;
}

/** Adauga zile la o data ISO (fara fus orar). */
export function addDays(iso: string, days: number): string {
  const [y = 0, m = 1, d = 1] = iso.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

/** Saptamanile (luni–duminica) care acopera zilele scadentarului: fiecare zi are datele ei din program sau null; zilele din afara intervalului raman goale. */
export function calendarWeeks<T extends { readonly day: string | null }>(
  from: string,
  to: string,
  days: readonly T[],
): { readonly date: string; readonly inRange: boolean; readonly data: T | null }[][] {
  const byDay = new Map(days.filter((d) => d.day !== null).map((d) => [d.day as string, d]));
  const [y = 0, m = 1, d = 1] = from.split('-').map(Number);
  const weekday = (new Date(Date.UTC(y, m - 1, d)).getUTCDay() + 6) % 7;
  const start = addDays(from, -weekday);
  const weeks: { date: string; inRange: boolean; data: T | null }[][] = [];
  for (let cursor = start; cursor <= to; cursor = addDays(cursor, 7)) {
    weeks.push(
      Array.from({ length: 7 }, (_, i) => {
        const date = addDays(cursor, i);
        return { date, inRange: date >= from && date <= to, data: byDay.get(date) ?? null };
      }),
    );
  }

  return weeks;
}

/**
 * Decontări › Scadențar (02.02, F3 10; macheta f3-04): încasările și plățile scadente pe zile, cu restantele și netul; detaliul zilei pe
 * încasări sau plăți, cu observațiile (litigiu, blocare, e-Factura, ANAF); din plățile alese se creează ordine de plată ciornă (F2 „Din
 * facturi scadente”), câte unul pe furnizor.
 */
export function DueSchedulePage() {
  const user = useOutletContext<CurrentUser>();
  const { notify } = useNotifier();
  const [view, setView] = useState<View>('list');
  const [exportError, setExportError] = useState<string | undefined>();
  const [range, setRange] = useState<Range>(14);
  const from = isoToday();
  const to = addDays(from, range - 1);
  const schedule = useQuery({
    queryKey: settlementKeys.dueDays(from, to),
    queryFn: async () => unwrap(await api.GET('/api/finance/due-schedule', { params: { query: { from, to } } })),
    placeholderData: keepPreviousData,
  });
  const [selected, setSelected] = useState<Selected | undefined>();
  const days = schedule.data?.days ?? [];
  const open = (next: Selected) => {
    if (next !== selected) {
      unsavedChanges.whenDiscarded(() => setSelected(next), 'form');
    }
  };
  const exportExcel = async () => {
    setExportError(undefined);
    try {
      await downloadFile('/api/finance/due-schedule/export', { from, to }, 'Scadențar.xlsx');
      notify(t('due.exported'));
    } catch (e) {
      setExportError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.settlements')} › {t('menu.dueSchedule')}
      </div>
      <div className="head">
        <div>
          <h1>{t('due.title')}</h1>
          <div className="sub2">{t('due.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => void exportExcel()}>
            {t('due.export')}
          </button>
        </div>
      </div>
      <ErrorBanner message={exportError} />
      <div className="split cash-document">
        <section className="card" aria-label={t('due.title')}>
          <div className="chips-row" role="group" aria-label={t('due.range')}>
            {([14, 28] as const).map((r) => (
              <button key={r} type="button" className={range === r ? 'chip on' : 'chip'} aria-pressed={range === r} onClick={() => setRange(r)}>
                {t(r === 14 ? 'due.range2' : 'due.range4')}
              </button>
            ))}
          </div>
          <div className="chips-row" role="group" aria-label={t('due.view')}>
            {(['list', 'calendar'] as const).map((v) => (
              <button key={v} type="button" className={view === v ? 'chip on' : 'chip'} aria-pressed={view === v} onClick={() => setView(v)}>
                {t(v === 'list' ? 'due.view.list' : 'due.view.calendar')}
              </button>
            ))}
          </div>
          {schedule.isError && <LoadError message={schedule.error.message} onRetry={() => void schedule.refetch()} />}
          {schedule.data !== undefined && days.length === 0 ? (
            <p className="muted">{t('due.empty')}</p>
          ) : view === 'calendar' ? (
            <table className="partner-list due-calendar" aria-busy={schedule.isFetching}>
              <thead>
                <tr>
                  {(['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'] as const).map((d) => (
                    <th key={d} scope="col">
                      {t(`due.wd.${d}` as TextKey)}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {calendarWeeks(from, to, days).map((week) => (
                  <tr key={week[0]?.date}>
                    {week.map((cell) => {
                      const net = cell.data === null ? '0.00' : sumAmounts([cell.data.receivableRon, negateAmount(cell.data.payableRon)]);
                      return (
                        <td key={cell.date} className={cell.inRange ? (selected === cell.date ? 'clickable picked' : 'clickable') : 'muted'}>
                          <button
                            type="button"
                            className="row-link"
                            disabled={!cell.inRange || cell.data === null}
                            onClick={() => open(cell.date)}
                            aria-label={dayLabel(cell.date)}
                          >
                            <div className="strong">
                              {cell.date.slice(8, 10)}.{cell.date.slice(5, 7)}
                            </div>
                            {cell.data !== null && (
                              <div className={amountSign(net) < 0 ? 'small neg' : 'small pos'}>
                                {amountSign(net) > 0 ? '+' : ''}
                                {formatAmount(net)}
                              </div>
                            )}
                            {cell.data !== null && (
                              <div className="muted small">
                                {cell.data.receivableCount} / {cell.data.payableCount}
                              </div>
                            )}
                          </button>
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          ) : (
            <table className="partner-list cash-list" aria-busy={schedule.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('due.col.day')}</th>
                  <th scope="col" className="num">
                    {t('due.col.receivable')}
                  </th>
                  <th scope="col" className="num">
                    {t('due.col.payable')}
                  </th>
                  <th scope="col" className="num">
                    {t('due.col.net')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {days.map((d) => {
                  const key: Selected = d.day ?? 'overdue';
                  const net = sumAmounts([d.receivableRon, negateAmount(d.payableRon)]);
                  return (
                    <tr
                      key={key}
                      className={selected === key ? 'clickable picked' : 'clickable'}
                      tabIndex={0}
                      onClick={() => open(key)}
                      onKeyDown={(e) => e.key === 'Enter' && open(key)}
                    >
                      <td className={d.day == null ? 'strong neg' : 'strong'}>{d.day == null ? t('due.overdue') : dayLabel(d.day)}</td>
                      <td className="num">
                        {d.receivableCount} · {formatAmount(d.receivableRon)}
                      </td>
                      <td className="num">
                        {d.payableCount} · {formatAmount(d.payableRon)}
                      </td>
                      <td className={amountSign(net) < 0 ? 'num neg' : 'num pos'}>
                        {amountSign(net) > 0 ? '+' : ''}
                        {formatAmount(net)}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('due.hint')}</p>
        </section>
        <aside className="card cash-side">
          {selected === undefined ? (
            <p className="muted">{t('due.pick')}</p>
          ) : (
            <DayDetail
              key={selected}
              selected={selected}
              from={from}
              canCreate={user.permissions.includes('Fin.PaymentOrder.Create')}
              canPropose={user.permissions.includes('Fin.PaymentProposal.Create')}
            />
          )}
        </aside>
      </div>
    </div>
  );
}

function DayDetail({
  selected,
  from,
  canCreate,
  canPropose,
}: {
  readonly selected: Selected;
  readonly from: string;
  readonly canCreate: boolean;
  readonly canPropose: boolean;
}) {
  const navigate = useNavigate();
  const [role, setRole] = useState<number>(Role.Supplier);
  const overdue = selected === 'overdue';
  const day = overdue ? from : selected;
  const items = useQuery({
    queryKey: settlementKeys.dueItems(role, day, overdue),
    queryFn: async () => unwrap(await api.GET('/api/finance/due-schedule/items', { params: { query: { role, day, overdue } } })),
  });
  const accounts = useBankAccounts();
  const [picked, setPicked] = useState<ReadonlySet<string>>(new Set());
  const showRole = (next: number) => {
    if (next !== role) {
      unsavedChanges.whenDiscarded(() => {
        setRole(next);
        setPicked(new Set());
        setError(undefined);
      }, 'form');
    }
  };
  const [account, setAccount] = useState<number | undefined>();
  const [error, setError] = useState<string | undefined>();
  const [created, setCreated] = useState<number | undefined>();
  const list = items.data ?? [];
  const isPicked = (i: DueItem) => picked.has(rowKey(i)) && payable(i);
  const chosen = list.filter(isPicked);
  // Doua rate ale aceleiasi facturi sunt doua randuri, dar o singura factura.
  const invoices = [...new Set(chosen.map((i) => i.openItemId))];
  const scheduleIds = chosen.flatMap((i) => (i.scheduleId == null ? [] : [i.scheduleId]));
  // Contul singur nu inseamna nimic: conteaza facturile bifate pentru ordine sau pentru propunere. Cea platita sau pusa pe un ordin intre timp nu
  // mai pleaca, deci nici nu se pazeste.
  const { markClean } = useDraftGuard(chosen.map(rowKey));
  const toggle = (key: string) => {
    const next = new Set(picked);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    setPicked(next);
    setError(undefined);
  };

  const queryClient = useQueryClient();
  const rereadOnRefusal = useRereadOnRefusal(settlementKeys.due);
  const exclusive = useExclusive();
  const create = exclusive(async () => {
    setError(undefined);
    setCreated(undefined);
    const target = account ?? accounts.data?.[0]?.id;
    if (target === undefined) return;
    try {
      const ids = await rereadOnRefusal(async () =>
        unwrap(await api.POST('/api/finance/payment-orders/from-invoices', { body: { treasuryAccountId: target, openItemIds: invoices, scheduleIds } })),
      );
      setCreated(ids.length);
      setPicked(new Set());
      markClean();
      // Facturile de pe ordinele create nu se mai pot bifa.
      await queryClient.invalidateQueries({ queryKey: settlementKeys.due });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  const propose = exclusive(async () => {
    setError(undefined);
    const target = account ?? accounts.data?.[0]?.id;
    if (target === undefined) return;
    try {
      const built = await rereadOnRefusal(async () =>
        unwrap(
          await api.POST('/api/finance/payment-proposals', {
            body: {
              name: null,
              plannedPaymentDate: isoToday(),
              dueDateUntil: chosen.reduce((max, i) => (i.dueDate > max ? i.dueDate : max), from),
              defaultTreasuryAccountId: target,
              limitToAvailableFunds: false,
              openItemIds: invoices,
              scheduleIds,
            },
          }),
        ),
      );
      markClean();
      void navigate(`/finante/planificare/propuneri/${String(built.id)}`);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div>
      <h2>{overdue ? t('due.overdue') : dayLabel(selected)}</h2>
      <div className="chips-row" role="group" aria-label={t('settle.col.role')}>
        <button
          type="button"
          className={role === Role.Customer ? 'chip on' : 'chip'}
          aria-pressed={role === Role.Customer}
          onClick={() => showRole(Role.Customer)}
        >
          {t('due.receipts')}
        </button>
        <button
          type="button"
          className={role === Role.Supplier ? 'chip on' : 'chip'}
          aria-pressed={role === Role.Supplier}
          onClick={() => showRole(Role.Supplier)}
        >
          {t('due.payments')}
        </button>
      </div>
      {items.isError && <LoadError message={items.error.message} onRetry={() => void items.refetch()} />}
      {items.data !== undefined && list.length === 0 ? (
        <p className="muted">{t('due.noItems')}</p>
      ) : (
        <table className="partner-list cash-list">
          <thead>
            <tr>
              {role === Role.Supplier && canCreate && (
                <th scope="col">
                  <span className="sr-only">{t('settle.alloc.pickColumn')}</span>
                </th>
              )}
              <th scope="col">{t('due.col.invoice')}</th>
              <th scope="col" className="num">
                {t('settle.col.open')}
              </th>
              <th scope="col">{t('due.col.notes')}</th>
            </tr>
          </thead>
          <tbody>
            {list.map((i) => (
              <tr key={rowKey(i)}>
                {role === Role.Supplier && canCreate && (
                  <td>
                    <input
                      type="checkbox"
                      checked={isPicked(i)}
                      disabled={!payable(i)}
                      aria-label={
                        i.scheduleId == null
                          ? t('settle.alloc.pickItem', { document: i.documentNo })
                          : t('due.pickInstalment', { document: i.documentNo, due: isoToRo(i.dueDate) })
                      }
                      onChange={() => toggle(rowKey(i))}
                    />
                  </td>
                )}
                <td>
                  <div className="strong">{i.documentNo}</div>
                  <div className="muted small">
                    {i.partnerName}
                    {overdue ? ` · ${isoToRo(i.dueDate)}` : ''}
                    {i.scheduleId == null ? '' : ` · ${t('due.instalment')}`}
                  </div>
                </td>
                <td className="num">
                  {formatAmount(i.openAmount)}
                  {i.currencyCode === 'RON' ? '' : ` ${i.currencyCode}`}
                </td>
                <td className="small due-notes">
                  {notes(i).map((n) => (
                    <span key={n} className="pill warn">
                      {t(n)}
                    </span>
                  ))}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {created !== undefined && (
        <div className="banner info" role="status">
          {t('due.created', { count: created })} <Link to="/finante/banca/ordine-de-plata">{t('menu.paymentOrders')}</Link>
        </div>
      )}
      {/* Refuzul se vede si cand factura refuzata era singura bifata: dupa recitire nu mai ramane nimic ales. */}
      <ErrorBanner message={error} />
      {role === Role.Supplier && canCreate && chosen.length > 0 && (
        <div className="order-from-invoices">
          <label>
            {t('bank.account')}
            <select className="cell-input" value={account ?? accounts.data?.[0]?.id ?? ''} onChange={(e) => setAccount(Number(e.target.value))}>
              {(accounts.data ?? []).map((a) => (
                <option key={a.id} value={a.id}>{`${a.code} · ${a.currencyCode}`}</option>
              ))}
            </select>
          </label>
          {chosen.some((i) => i.anafInactive || (i.eInvoiceStatus === 5 && !i.spvExempt)) && <div className="banner warn">{t('due.warnings')}</div>}
          <button type="button" className="btn primary" onClick={() => void create()}>
            {t('due.createOrders', { count: invoices.length })}
          </button>
          {canPropose && (
            <button type="button" className="btn ghost" onClick={() => void propose()}>
              {t('due.propose', { count: invoices.length })}
            </button>
          )}
        </div>
      )}
    </div>
  );
}

/** Randul unei scadente: rata, la o factura in rate, altfel factura (R251). */
const rowKey = (i: Pick<DueItem, 'openItemId' | 'scheduleId'>) => (i.scheduleId == null ? `f${String(i.openItemId)}` : `r${String(i.scheduleId)}`);

/** O factura poate intra intr-un OP: nu e in litigiu, nu e blocata (ea sau furnizorul) si nu e deja pe un OP in ciorna. */
export const payable = (i: Pick<DueItem, 'isDisputed' | 'isBlockedForPayment' | 'partnerBlocked' | 'isOnDraftOrder'>) =>
  !i.isDisputed && !i.isBlockedForPayment && !i.partnerBlocked && !i.isOnDraftOrder;

/** Observatiile unei facturi scadente (macheta f3-04). */
export function notes(
  i: Pick<
    DueItem,
    'anafInactive' | 'eInvoiceStatus' | 'spvExempt' | 'isDisputed' | 'isBlockedForPayment' | 'partnerBlocked' | 'partnerBankAccountId' | 'isOnDraftOrder'
  >,
): TextKey[] {
  const result: TextKey[] = [];
  if (i.anafInactive) result.push('due.note.anaf');
  if (i.eInvoiceStatus === 5 && !i.spvExempt) result.push(eInvoiceLabel(5) ?? 'settle.einv.missing');
  if (i.isDisputed) result.push('settle.disputed');
  if (i.isBlockedForPayment || i.partnerBlocked) result.push('settle.blocked');
  if (i.partnerBankAccountId == null) result.push('due.note.noAccount');
  if (i.isOnDraftOrder) result.push('due.note.onDraftOrder');
  return result;
}
