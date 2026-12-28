import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { counterCount, countText } from '../components/ListCounters';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { WarehouseSelect } from '../inventory/LotPickers';
import { isoToRo } from '../partners/partnerModel';
import { GenerationWizard, type GenerationPickInput } from '../transactions/GenerationWizard';
import { OrderView, moneyText, pctText, useOrderCounters, useOrdersDueByToday } from './ordersApi';
import { problemText } from './purchasingApi';
import {
  STATUS_LABEL,
  STATUS_PILL,
  SUPPLIER_DOC_NO_MAX,
  receiptKeys,
  receiptApi,
  receiptLabel,
  todayRows,
  useDeliveryNotes,
  useReceiptsToday,
  validatedTotals,
  workingOverflow,
  type TodayRow,
} from './receiptsApi';
import { todayIso } from '../format/date';

type Filter = 'all' | 'overdue' | 'notes' | 'working';
type Wizard = 'receipt' | 'note';

const FILTERS: readonly Filter[] = ['all', 'overdue', 'notes', 'working'];
const today = () => todayIso();

const matches = (row: TodayRow, filter: Filter) => {
  switch (filter) {
    case 'overdue':
      return row.state === 'overdue';
    case 'notes':
      return row.state === 'noteArrived';
    case 'working':
      return row.state === 'counting' || row.state === 'draft';
    default:
      return true;
  }
};

const STATE_PILL: Record<TodayRow['state'], string> = {
  overdue: 'pill bad',
  expected: 'pill info',
  noteArrived: 'pill warn',
  counting: 'pill info',
  draft: 'pill warn',
};

/**
 * Achizitii › Receptii (02.04, A4 4.1; macheta a4-01): ce e asteptat azi si intarziat (din comenzi), avizele sosite si NIR-urile in lucru.
 * Din orice rand: „Inregistreaza avizul”, „NIR nou” sau „Deschide NIR”. Caranina loturilor e o stare din Stocuri (S4), deci se vede acolo.
 */
export function PurchaseReceiptsPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const orders = useOrdersDueByToday();
  const counters = useOrderCounters();
  const notes = useDeliveryNotes(true);
  const receipts = useReceiptsToday();
  const warehouses = useWarehouses('');
  const [filter, setFilter] = useState<Filter>('all');
  const [search, setSearch] = useState('');
  const [wizard, setWizard] = useState<Wizard | undefined>();
  // Celălalt document pornește de la capăt: tranzacția și documentele alese sunt ale felului din asistentul deschis (UI-18).
  const openWizard = (next: Wizard) => {
    if (next === wizard) return;
    unsavedChanges.whenDiscarded(() => setWizard(next));
  };
  const day = today();

  const all = useMemo(
    () => todayRows(orders.data?.rows ?? [], notes.data ?? [], receipts.data?.working ?? [], day),
    [orders.data, notes.data, receipts.data, day],
  );
  const rows = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return all.filter((r) => matches(r, filter) && (needle === '' || r.search.includes(needle)));
  }, [all, filter, search]);

  const warehouseName = (id: number | null) => (id === null ? '—' : (warehouses.data?.warehouses.find((w) => w.id === id)?.code ?? `#${id}`));
  // NIR-urile validate azi (ziua României, de pe server) și ultimele 10 vin numărate și alese de server, numai din gestiunile utilizatorului.
  const validatedCount = receipts.data?.validatedCount ?? 0;
  const validated = receipts.data === undefined ? [] : validatedTotals(receipts.data);
  // Câte NIR-uri sunt în lucru și câte din ele în numărare spune serverul, pe toate, nu numai pe cele cel mult 500 aduse.
  const workingTotal = receipts.data?.workingTotal ?? 0;
  const countingTotal = receipts.data?.countingTotal ?? 0;
  const overflow = receipts.data === undefined ? null : workingOverflow(receipts.data);
  const recent = receipts.data?.recent ?? [];
  // Câte comenzi sunt așteptate până azi și câte din ele au întârziat spune serverul, pe toate, nu numai pe cele aduse.
  const expected = counterCount(counters.data, OrderView.dueByToday);
  const overdue = counterCount(counters.data, OrderView.overdue);
  const ordersShown = orders.data?.rows.length ?? 0;
  const ordersMore = (orders.data?.total ?? 0) > ordersShown;
  const notesRows = all.filter((r) => r.state === 'noteArrived');
  const loading = orders.data === undefined || notes.data === undefined || receipts.data === undefined;
  const failure = orders.error ?? notes.error ?? receipts.error;

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.receipts.purch')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.receipt.today.title')}</h1>
          <div className="sub2">{t('purch.receipt.today.subtitle')}</div>
        </div>
        <div className="actions">
          {can('Purch.DeliveryNote.Manage') && (
            <button type="button" className="btn" onClick={() => openWizard('note')}>
              {t('purch.receipt.today.newNote')}
            </button>
          )}
          {can('Purch.Receipt.Edit') && (
            <button type="button" className="btn primary" onClick={() => openWizard('receipt')}>
              {t('purch.receipt.today.newReceipt')}
            </button>
          )}
        </div>
      </div>
      {counters.isError && <LoadError message={problemText(counters.error)} onRetry={() => void counters.refetch()} />}
      <div className="kpi-row compact">
        <button type="button" className={`kpi link-card ${(overdue ?? 0) > 0 ? 'bad' : ''}`} onClick={() => setFilter('overdue')}>
          <span className="kpi-label">{t('purch.receipt.today.kpi.expected')}</span>
          <span className="kpi-value">{countText(expected)}</span>
          <span className="muted small">{t('purch.receipt.today.kpi.overdue', { count: countText(overdue) })}</span>
        </button>
        <button type="button" className="kpi link-card" onClick={() => setFilter('notes')}>
          <span className="kpi-label">{t('purch.receipt.today.kpi.notes')}</span>
          <span className="kpi-value">{notesRows.length}</span>
          <span className="muted small">
            {notesRows
              .slice(0, 2)
              .map((r) => r.noteNumber)
              .join(' · ') || t('purch.receipt.today.kpi.none')}
          </span>
        </button>
        <button type="button" className="kpi link-card" onClick={() => setFilter('working')}>
          <span className="kpi-label">{t('purch.receipt.today.kpi.working')}</span>
          <span className="kpi-value">{workingTotal.toLocaleString('ro-RO')}</span>
          <span className="muted small">{t('purch.receipt.today.kpi.workingDetail', { counting: countingTotal.toLocaleString('ro-RO') })}</span>
        </button>
        <div className="kpi">
          <span className="kpi-label">{t('purch.receipt.today.kpi.validated')}</span>
          <span className="kpi-value">{validatedCount.toLocaleString('ro-RO')}</span>
          <span className="muted small">
            {validatedCount === 0 ? t('purch.receipt.today.kpi.none') : validated.map((x) => `${moneyText(x.amount)} ${x.currency}`).join(' + ')}
          </span>
        </div>
      </div>

      {wizard !== undefined && <ReceiptWizard key={wizard} kind={wizard} onClose={() => setWizard(undefined)} />}

      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('purch.receipt.today.search')}
            aria-label={t('purch.receipt.today.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('purch.receipt.today.filters')}>
            {FILTERS.map((key) => (
              <button key={key} type="button" className={filter === key ? 'chip on' : 'chip'} aria-pressed={filter === key} onClick={() => setFilter(key)}>
                {t(`purch.receipt.today.filter.${key}`)}
              </button>
            ))}
          </div>
        </div>
        {loading && (
          <p className="muted" role="status">
            {failure !== null && failure !== undefined ? problemText(failure) : t('app.loading')}
          </p>
        )}
        {!loading && rows.length === 0 && (
          <div className="empty-state">
            <p>{t(all.length === 0 ? 'purch.receipt.today.empty' : 'purch.receipt.today.none')}</p>
            {all.length === 0 && (
              <div className="actions">
                {can('Purch.DeliveryNote.Manage') && (
                  <button type="button" className="btn" onClick={() => openWizard('note')}>
                    {t('purch.receipt.today.newNote')}
                  </button>
                )}
                {can('Purch.Receipt.Edit') && (
                  <button type="button" className="btn primary" onClick={() => openWizard('receipt')}>
                    {t('purch.receipt.today.newReceipt')}
                  </button>
                )}
              </div>
            )}
          </div>
        )}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.receipt.today.col.order')}</th>
                <th scope="col">{t('purch.receipt.today.col.supplier')}</th>
                <th scope="col">{t('purch.receipt.today.col.warehouse')}</th>
                <th scope="col">{t('purch.receipt.today.col.note')}</th>
                <th scope="col">{t('purch.receipt.today.col.receipt')}</th>
                <th scope="col">{t('purch.receipt.today.col.state')}</th>
                <th scope="col">{t('purch.receipt.today.col.remark')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.key} className="clickable" onClick={() => void navigate(rowLink(r))}>
                  <td>
                    <strong>{r.orderNumber ?? '—'}</strong>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>{warehouseName(r.warehouseId)}</td>
                  <td>{r.noteNumber ?? '—'}</td>
                  <td>{r.kind === 'receipt' ? receiptLabel(r.receiptNumber, r.id) : '—'}</td>
                  <td>
                    <span className={STATE_PILL[r.state]}>{t(`purch.receipt.today.state.${r.state}`)}</span>
                  </td>
                  <td className="small">
                    {r.state === 'overdue' && t('purch.receipt.today.lateDays', { count: r.daysLate })}
                    {r.state === 'expected' && r.expectedDate !== null && t('purch.receipt.today.dueOn', { date: isoToRo(r.expectedDate) })}
                    {r.kind !== 'order' && (
                      <Link to={rowLink(r)} onClick={(e) => e.stopPropagation()}>
                        {t('purch.receipt.today.open')}
                      </Link>
                    )}
                    {r.kind === 'order' && (
                      <Link to={rowLink(r)} onClick={(e) => e.stopPropagation()}>
                        {t('purch.receipt.today.openOrder')}
                      </Link>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">
          {t('purch.receipt.today.count', { rows: countText(rows.length), notes: countText(notesRows.length), orders: countText(expected) })}
        </p>
        {ordersMore && (
          <p className="muted small" role="status">
            {t('purch.receipt.today.ordersMore', { total: countText(orders.data?.total), shown: countText(ordersShown) })}{' '}
            <Link to="/achizitii/comenzi">{t('purch.receipt.today.ordersAll')}</Link>
          </p>
        )}
        {overflow !== null && (
          <p className="muted small" role="status">
            {t('purch.receipt.today.workingMore', { total: overflow.total.toLocaleString('ro-RO'), shown: overflow.shown.toLocaleString('ro-RO') })}
          </p>
        )}
        <p className="muted small">
          {t('purch.receipt.today.note')} <Link to="/stocuri/loturi">{t('purch.receipt.today.lots')}</Link>
        </p>
      </section>

      <section className="card" aria-labelledby="recent-title">
        <h2 id="recent-title">{t('purch.receipt.today.recent')}</h2>
        {recent.length === 0 ? (
          <p className="muted">{t('purch.receipt.today.recentNone')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.receipt.today.col.receipt')}</th>
                <th scope="col">{t('purch.receipt.today.col.supplier')}</th>
                <th scope="col">{t('purch.receipt.today.col.warehouse')}</th>
                <th scope="col">{t('purch.receipt.today.col.note')}</th>
                <th scope="col">{t('purch.receipt.today.col.date')}</th>
                <th scope="col" className="num">
                  {t('purch.receipt.col.value')}
                </th>
                <th scope="col" className="num">
                  {t('purch.receipt.today.col.invoiced')}
                </th>
                <th scope="col">{t('purch.receipt.today.col.state')}</th>
              </tr>
            </thead>
            <tbody>
              {recent.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/achizitii/receptii/${r.id}`)}>
                  <td>
                    <Link to={`/achizitii/receptii/${r.id}`} onClick={(e) => e.stopPropagation()}>
                      <strong>{receiptLabel(r.number, r.id)}</strong>
                    </Link>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>{warehouseName(r.warehouseId)}</td>
                  <td>{r.supplierDocNo ?? '—'}</td>
                  <td className="small">{isoToRo(r.receiptDate)}</td>
                  <td className="num">
                    {moneyText(r.netAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                  <td className="num">{pctText(r.invoicedPct)}</td>
                  <td>
                    <span className={STATUS_PILL[r.status] ?? 'pill'}>{t(STATUS_LABEL[r.status] ?? 'purch.receipt.status.3')}</span>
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

function rowLink(r: TodayRow): string {
  if (r.kind === 'receipt') return `/achizitii/receptii/${r.id}`;
  if (r.kind === 'note') return `/achizitii/receptii/avize/${r.id}`;
  return `/achizitii/comenzi/${r.id}`;
}

/** NIR nou sau aviz nou prin asistentul de generare din Nucleu; tranzactiile manuale n-au inca formular (A4.4 se opreste la tranzactiile cu sursa). */
function ReceiptWizard({ kind, onClose }: { readonly kind: Wizard; readonly onClose: () => void }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [docNo, setDocNo] = useState('');
  const [docDate, setDocDate] = useState(today());
  // Gestiunea in care intra marfa; goala = cea a comenzii sau a avizului. O comanda poate intra, pe NIR-uri diferite, in gestiuni diferite.
  const [warehouseId, setWarehouseId] = useState<number | undefined>();
  const guard = useDraftGuard([docNo, docDate, warehouseId], 'page');
  const isNote = kind === 'note';
  const missingDoc = isNote && (docNo.trim() === '' || docDate === '');

  const generate = async (transaction: { id: number }, picks: readonly GenerationPickInput[]) => {
    if (missingDoc) {
      throw new Error(t('purch.receipt.wizard.docRequired'));
    }
    const body = picks.map((p) => ({
      sourceDocumentType: p.sourceDocumentType,
      sourceDocumentId: p.sourceDocumentId,
      sourceLineId: p.sourceLineId,
      qty: p.qty,
      amount: p.amount,
      amountRon: p.amountRon,
    }));
    if (isNote) {
      const created = await receiptApi.generateNote(transaction.id, body, docNo.trim(), docDate, warehouseId ?? null);
      return { text: 'purch.receipt.wizard.noteCreated', queryKey: receiptKeys.notes, path: `/achizitii/receptii/avize/${created.id}` } as const;
    }
    const created = await receiptApi.generate(transaction.id, body, null, warehouseId ?? null);
    const path = created[0] === undefined ? '/achizitii/receptii' : `/achizitii/receptii/${created[0].id}`;
    return { text: 'purch.receipt.wizard.receiptCreated', queryKey: receiptKeys.all, path } as const;
  };

  return (
    <section className="card">
      <div className="form-row">
        <label className="stacked">
          {t('purch.receipt.wizard.warehouse')}
          <WarehouseSelect allowAll={false} value={warehouseId} onChange={setWarehouseId} />
          <span className="muted small">{t('purch.receipt.wizard.warehouseHint')}</span>
        </label>
        {isNote && (
          <>
            <label className="stacked">
              {t('purch.receipt.wizard.docNo')}
              <input className="cell-input" value={docNo} maxLength={SUPPLIER_DOC_NO_MAX} onChange={(e) => setDocNo(e.target.value)} />
            </label>
            <label className="stacked">
              {t('purch.receipt.wizard.docDate')}
              <DateInput value={docDate} onChange={setDocDate} />
            </label>
          </>
        )}
      </div>
      <GenerationWizard
        documentType={isNote ? 'Purchasing.SupplierDeliveryNote' : 'Purchasing.GoodsReceipt'}
        onManual={(transaction) => void navigate(`/achizitii/receptii/${isNote ? 'avize/' : ''}nou?tx=${transaction.id}`)}
        onGenerate={generate}
        onGenerated={async (created) => {
          guard.markClean();
          notify(t(created.text));
          await queryClient.invalidateQueries({ queryKey: created.queryKey });
          void navigate(created.path);
        }}
        onClose={onClose}
      />
    </section>
  );
}
