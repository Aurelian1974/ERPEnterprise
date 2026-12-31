import { useMemo, useState } from 'react';
import { Download } from 'lucide-react';
import { Link, useOutletContext } from 'react-router';
import { Controller, useForm, useWatch } from 'react-hook-form';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap, withShownRows } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner, type Option } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { SearchSelectField } from '../components/SearchSelectField';
import { InvoicePicker } from './InvoicePicker';
import { Role } from './settlementApi';
import { t } from '../i18n';
import { isoToRo, roToIso } from '../partners/partnerModel';
import { useBankAccounts, useBankReconciliation } from './bankApi';
import { formatAmount } from './cashApi';
import {
  BatchStatus,
  confirmationLabel,
  documentLabel,
  downloadFile,
  OrderStatus,
  orderApi,
  orderKeys,
  Origin,
  purposeLabel,
  purposes,
  usePaymentBatches,
  usePaymentOrder,
  usePaymentOrderCounters,
  usePaymentOrders,
  OrderView,
  type OrderFilter,
  type PaymentOrderDetail,
} from './paymentOrderApi';
import { parseAmount } from './TreasurySettingsTab';
import { todayIso } from '../format/date';
import { orderConfirmations, orderWarnings } from './paymentWarnings';
import { confirmingWarnings } from '../components/confirmingWarnings';
import { counterTotals } from '../components/ListCounters';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';

const filters: readonly { readonly value: OrderFilter; readonly label: Parameters<typeof t>[0] }[] = [
  { value: 'all', label: 'order.filter.all' },
  { value: 'drafts', label: 'order.filter.drafts' },
  { value: 'toApprove', label: 'order.filter.toApprove' },
  { value: 'unconfirmed', label: 'order.filter.unconfirmed' },
  { value: 'rejected', label: 'order.filter.rejected' },
];

async function searchPartners(text: string): Promise<Option[]> {
  const page = unwrap(await api.GET('/api/core/partners', { params: { query: { ...(text === '' ? {} : { Search: text }), IsActive: true, PageSize: 30 } } }));
  return page.items.map((p) => ({ value: String(p.id), text: p.fiscalCode == null ? p.name : `${p.name} · ${p.fiscalCode}` }));
}

/**
 * Bancă › Ordine de plată (02.02, F2 3.6 și 4.2; macheta f2-03): lista OP-urilor contului cu filtrele Ciorne / De aprobat / Neconfirmate /
 * Respinse, fișa OP-ului (beneficiar, IBAN din fișă, linii, aprobare, lot) cu acțiunile Validează, Aprobă (patru ochi), Adaugă în lot /
 * Scoate din lot, Stornează; OP nou și exportul lotului deschis al contului (pain.001 sau CSV, după profilul băncii).
 */
export function PaymentOrdersPage() {
  const user = useOutletContext<CurrentUser>();
  const accounts = useBankAccounts();
  const bankAccounts = useMemo(() => (accounts.data ?? []).filter((a) => a.kind === 1), [accounts.data]);
  const [chosen, setChosen] = useState<number | undefined>();
  const account = chosen ?? bankAccounts[0]?.id;
  const [filter, setFilter] = useState<OrderFilter>('all');
  const list = usePaymentOrders(account, filter);
  const counters = usePaymentOrderCounters(account);
  const batches = usePaymentBatches(account);
  const orders = list.data?.orders ?? [];
  const otherAccount = list.data !== undefined && list.data.accountId !== account;
  const {
    selected,
    current,
    select,
    set: setSelected,
  } = useGuardedSelection(
    // Cât se încarcă alt cont, lista lui dinainte rămâne pe ecran, dar fișa ei nu: s-ar salva pe contul nou. La altă vedere a aceluiași cont rămâne și fișa.
    otherAccount ? [] : orders.map((o) => o.id),
    NEW_MODE,
  );
  const openBatch = (batches.data ?? []).find((b) => b.status === BatchStatus.Open);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const can = (permission: string) => user.permissions.includes(permission);
  const unconfirmedTotal = counterTotals(counters.data, OrderView.unconfirmed);

  const exclusive = useExclusive();
  const exportBatch = exclusive(async () => {
    if (openBatch === undefined) return;
    try {
      downloadFile(await orderApi.exportBatch(openBatch.id, openBatch.rowVersion, null));
      notify(t('order.exported', { batch: openBatch.number ?? String(openBatch.id) }));
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
    } catch (e) {
      notify(e instanceof ApiError ? e.message : t('common.notSaved'), 'error');
    }
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.bank')} › {t('menu.paymentOrders')}
      </div>
      <div className="head">
        <div>
          <h1>{t('order.title')}</h1>
          <div className="sub2">{t('order.subtitle')}</div>
        </div>
        <div className="actions">
          {openBatch !== undefined && openBatch.orderCount > 0 && can('Fin.PaymentOrder.Export') && (
            <button type="button" className="btn ghost" onClick={() => void exportBatch()}>
              <Download size={14} aria-hidden="true" /> {t('order.exportBatch', { batch: openBatch.number ?? '' })}
            </button>
          )}
          {can('Fin.PaymentOrder.Create') && (
            <button type="button" className="btn primary" disabled={account === undefined} onClick={() => void select('new')}>
              {t('order.new')}
            </button>
          )}
        </div>
      </div>
      {/* Ordinul se emite dintr-un cont de trezorerie de tip Bancă (F2 3.1); fără el, formularul nu are din ce cont să plece. */}
      {accounts.data !== undefined && bankAccounts.length === 0 && (
        <div className="banner warn">
          {t('order.noBankAccount')} <Link to="/finante/trezorerie/conturi">{t('order.noBankAccountLink')}</Link>
        </div>
      )}
      <div className="split cash-document bank-split">
        <section className="card" aria-label={t('order.title')}>
          <div className="chips-row" role="group" aria-label={t('order.filter.label')}>
            <select
              className="cell-input"
              value={account ?? ''}
              aria-label={t('bank.account')}
              onChange={(e) => {
                const next = Number(e.target.value);
                void unsavedChanges.confirmDiscard('form').then((discard) => {
                  if (!discard) return;
                  setChosen(next);
                  setSelected(undefined);
                });
              }}
            >
              {bankAccounts.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.code}
                </option>
              ))}
            </select>
            {filters.map((f) => (
              <button
                key={f.value}
                type="button"
                className={filter === f.value ? 'chip on' : 'chip'}
                aria-pressed={filter === f.value}
                onClick={() => setFilter(f.value)}
              >
                {t(f.label)}
              </button>
            ))}
          </div>
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && !list.isPlaceholderData && orders.length === 0 ? (
            <p className="muted">{t('order.empty')}</p>
          ) : (
            <table className="partner-list cash-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('order.col.order')}</th>
                  <th scope="col" className="num">
                    {t('bank.col.amount')}
                  </th>
                  <th scope="col">{t('order.col.document')}</th>
                  <th scope="col">{t('order.col.exportStatement')}</th>
                </tr>
              </thead>
              <tbody>
                {orders.map((o) => {
                  const doc = documentLabel(o);
                  const confirmation = confirmationLabel(o.confirmationStatus);
                  return (
                    <tr
                      key={o.id}
                      className={o.id === current ? 'selected' : undefined}
                      onClick={() => !list.isPlaceholderData && void select(o.id)}
                      aria-selected={o.id === current}
                    >
                      <td>
                        <strong>{o.number ?? t('order.noNumber')}</strong>
                        <div className="muted small">
                          {o.beneficiaryName} · {isoToRo(o.documentDate)}
                        </div>
                      </td>
                      <td className="num">
                        <strong>{formatAmount(o.amount)}</strong>
                      </td>
                      <td>
                        <span className={doc.pill}>{t(doc.label)}</span>
                      </td>
                      <td>
                        {o.status === OrderStatus.Validated && o.reversalOfId == null && o.origin !== Origin.BankStatement && (
                          <div>
                            <span className={o.paymentBatchId != null ? 'pill ok' : o.isApproved ? 'pill info' : 'pill warn'}>
                              {t(o.paymentBatchId != null ? 'order.inBatch' : o.isApproved ? 'order.approved' : 'order.toApprove')}
                            </span>
                          </div>
                        )}
                        {confirmation !== undefined && <span className={confirmation.pill}>{t(confirmation.label)}</span>}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
          {counters.isError && <LoadError message={counters.error.message} onRetry={() => void counters.refetch()} />}
          <div className="muted small footer-hint">
            {t('order.unconfirmedTotal', { total: counters.data === undefined ? '…' : unconfirmedTotal === '' ? formatAmount('0') : unconfirmedTotal })}
          </div>
        </section>
        <aside className="card cash-side">
          {selected === 'new' && account !== undefined ? (
            <OrderForm accountId={account} onSaved={(id) => setSelected(id)} onCancel={() => setSelected(undefined)} />
          ) : typeof current === 'number' ? (
            <OrderPanel
              key={`${account ?? 0}-${current}`}
              id={current}
              accountId={account ?? 0}
              openBatch={openBatch}
              can={can}
              onDeleted={() => setSelected(undefined)}
            />
          ) : (
            <p className="muted">{t('order.pick')}</p>
          )}
        </aside>
      </div>
    </div>
  );
}

function OrderPanel({
  id,
  accountId,
  openBatch,
  can,
  onDeleted,
}: {
  readonly id: number;
  readonly accountId: number;
  readonly openBatch: { readonly id: number; readonly rowVersion: string } | undefined;
  readonly can: (permission: string) => boolean;
  readonly onDeleted: () => void;
}) {
  const exclusive = useExclusive();
  const query = usePaymentOrder(id);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [editing, setEditing] = useState(false);
  const order = query.data;
  if (order === undefined) {
    return query.isError ? (
      <LoadError message={query.error.message} onRetry={() => void query.refetch()} />
    ) : (
      <p role="status" className="muted">
        {t('app.loading')}
      </p>
    );
  }
  // O reîncărcare eșuată nu scoate ordinul de pe ecran (UI-18), dar se spune.
  const failed = query.isError && <LoadError message={query.error.message} onRetry={() => void query.refetch()} />;
  // Ciorna se modifica (F2 3.4); dupa validare OP-ul e doar citire si se corecteaza prin storno.
  if (editing && order.status === OrderStatus.Draft) {
    return (
      <>
        {failed}
        <OrderForm accountId={accountId} order={order} onSaved={() => setEditing(false)} onCancel={() => setEditing(false)} />
      </>
    );
  }

  const run = exclusive(async (action: () => Promise<unknown>, done: Parameters<typeof t>[0]) => {
    try {
      await action();
      notify(t(done));
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
    } catch (e) {
      notify(e instanceof ApiError ? e.message : t('common.notSaved'), 'error');
    }
  });
  const validate = () =>
    run(
      () => confirmingWarnings(orderWarnings(), (confirmed) => orderApi.validate(order.id, order.rowVersion, orderConfirmations(confirmed))),
      'order.validated',
    );
  const toggleBatch = () =>
    run(
      async () => {
        const current = openBatch === undefined ? [] : await orderApi.batchOrders(openBatch.id);
        const next = order.paymentBatchId == null ? [...current, order.id] : current.filter((o) => o !== order.id);
        await orderApi.setBatch(openBatch, accountId, next);
      },
      order.paymentBatchId == null ? 'order.addedToBatch' : 'order.removedFromBatch',
    );

  const doc = documentLabel(order);
  const confirmation = confirmationLabel(order.confirmationStatus);
  const validated = order.status === OrderStatus.Validated && order.reversalOfId == null;
  const unconfirmed = order.confirmationStatus === 1;
  return (
    <div className="bank-line">
      {failed}
      <h2>
        {order.number ?? t('order.noNumber')} · {order.beneficiaryName} <span className={doc.pill}>{t(doc.label)}</span>
        {confirmation !== undefined && (
          <>
            {' '}
            <span className={confirmation.pill}>{t(confirmation.label)}</span>
          </>
        )}
      </h2>
      <p className="muted small">
        {t('order.meta', { account: order.accountCode, date: isoToRo(order.documentDate), execution: isoToRo(order.requestedExecutionDate) })}
      </p>
      <div className="chips-row">
        <span className="chip">{`${formatAmount(order.amount)} ${order.currencyCode}`}</span>
        <span className="chip">{t(purposeLabel(order.purpose))}</span>
        {order.isUrgent && <span className="chip">{t('order.urgent')}</span>}
      </div>
      <dl className="kv order-kv">
        <dt>{t('order.beneficiary')}</dt>
        <dd>
          {order.partnerName ?? order.beneficiaryName}
          {order.partnerAnafInactive && (
            <>
              {' '}
              <span className="pill bad">{t('order.anafInactive')}</span>
            </>
          )}
        </dd>
        <dt>{t('order.iban')}</dt>
        <dd className="mono">
          {order.beneficiaryIban}{' '}
          {order.isFreeIban ? <span className="pill warn">{t('order.freeIban')}</span> : <span className="pill ok">{t('order.fromFile')}</span>}
        </dd>
        <dt>{t('order.remittance')}</dt>
        <dd className="mono">{order.remittanceInfo ?? '—'}</dd>
        {order.endToEndId != null && (
          <>
            <dt>EndToEndId</dt>
            <dd className="mono">{order.endToEndId}</dd>
          </>
        )}
      </dl>
      <table className="partner-list">
        <thead>
          <tr>
            <th scope="col">{t('bank.col.type')}</th>
            <th scope="col">{t('order.col.invoice')}</th>
            <th scope="col" className="num">
              {t('bank.col.amount')}
            </th>
          </tr>
        </thead>
        <tbody>
          {order.lines.map((l) => (
            <tr key={l.id}>
              <td>{l.operationTypeName}</td>
              <td>{l.invoiceText ?? '—'}</td>
              <td className="num">{formatAmount(l.amount)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <StatusBoxes order={order} />
      <div className="actions">
        {order.status === OrderStatus.Draft && can('Fin.PaymentOrder.Create') && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => {
              if (!window.confirm(t('order.confirmDelete'))) return;
              void run(async () => {
                await orderApi.remove(order.id, order.rowVersion);
                // Întâi lista, apoi selecția: altfel fișa ciornei șterse ar rămâne deschisă.
                await queryClient.invalidateQueries({ queryKey: orderKeys.account(accountId) });
                onDeleted();
              }, 'order.deleted');
            }}
          >
            {t('order.delete')}
          </button>
        )}
        {order.status === OrderStatus.Draft && can('Fin.PaymentOrder.Create') && (
          <button type="button" className="btn" onClick={() => setEditing(true)}>
            {t('order.edit')}
          </button>
        )}
        {validated && unconfirmed && can('Fin.PaymentOrder.Reverse') && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => {
              if (window.confirm(t('order.confirmReverse'))) void run(() => orderApi.reverse(order.id, order.rowVersion), 'order.reversed');
            }}
          >
            {t('order.reverse')}
          </button>
        )}
        {order.confirmationStatus === 3 && can('Fin.PaymentOrder.Reverse') && (
          <button type="button" className="btn ghost" onClick={() => void run(() => orderApi.reverse(order.id, order.rowVersion), 'order.reversed')}>
            {t('order.reverse')}
          </button>
        )}
        {validated && unconfirmed && order.origin !== Origin.BankStatement && can('Fin.PaymentOrder.Export') && (
          <button type="button" className="btn ghost" onClick={() => void toggleBatch()}>
            {t(order.paymentBatchId == null ? 'order.addToBatch' : 'order.removeFromBatch')}
          </button>
        )}
        {order.status === OrderStatus.Draft && can('Fin.PaymentOrder.Validate') && (
          <button type="button" className="btn primary" onClick={() => void validate()}>
            {t('order.validate')}
          </button>
        )}
        {validated && unconfirmed && order.approvedAt == null && order.origin !== Origin.BankStatement && can('Fin.PaymentOrder.Approve') && (
          <button type="button" className="btn primary" onClick={() => void run(() => orderApi.approve(order.id, order.rowVersion), 'order.approvedDone')}>
            {t('order.approve')}
          </button>
        )}
      </div>
    </div>
  );
}

function StatusBoxes({ order }: { readonly order: PaymentOrderDetail }) {
  if (order.status === OrderStatus.Draft) {
    return <div className="banner dashed">{t('order.draftHint')}</div>;
  }
  return (
    <div className="status-boxes">
      <div className="banner info">
        {t('order.validatedBy', {
          user: order.validatedByName ?? '—',
          at: order.validatedAt == null ? '' : new Date(order.validatedAt).toLocaleString('ro-RO'),
        })}
      </div>
      {order.origin === Origin.BankStatement ? (
        <div className="banner info">{t('order.fromStatement')}</div>
      ) : order.approvedAt == null ? (
        <div className="banner warn">{t('order.fourEyes')}</div>
      ) : (
        <div className="banner info">{t('order.approvedBy', { user: order.approvedByName ?? '—' })}</div>
      )}
    </div>
  );
}

interface NewOrderForm {
  partnerId: number | null;
  partnerBankAccountId: number | null;
  purpose: number;
  documentDate: string;
  requestedExecutionDate: string;
  isUrgent: boolean;
  operationTypeId: number;
  amount: string;
  settlementRef: string;
  budgetObligationRef: string;
  beneficiaryFiscalCode: string;
}

/** Valorile formularului: din ciorna modificată (prima linie) sau goale pentru un OP nou. */
function orderDefaults(order: PaymentOrderDetail | undefined): NewOrderForm {
  const today = isoToRo(todayIso());
  if (order === undefined) {
    return {
      partnerId: null,
      partnerBankAccountId: null,
      purpose: 1,
      documentDate: today,
      requestedExecutionDate: today,
      isUrgent: false,
      operationTypeId: 0,
      amount: '',
      settlementRef: '',
      budgetObligationRef: '',
      beneficiaryFiscalCode: '',
    };
  }
  const first = order.lines[0];
  return {
    partnerId: order.partnerId ?? null,
    partnerBankAccountId: order.partnerBankAccountId ?? null,
    purpose: order.purpose,
    documentDate: isoToRo(order.documentDate),
    requestedExecutionDate: isoToRo(order.requestedExecutionDate),
    isUrgent: order.isUrgent,
    operationTypeId: first?.operationTypeId ?? 0,
    amount: (first?.amount ?? '').replace('.', ','),
    settlementRef: first?.settlementRef ?? '',
    budgetObligationRef: order.budgetObligationRef ?? '',
    beneficiaryFiscalCode: order.beneficiaryFiscalCode ?? '',
  };
}

/**
 * OP nou sau ciorna modificată (F2 3.4). Formularul editează beneficiarul-partener și prima linie; la modificare, celelalte linii, beneficiarul
 * cu IBAN liber (fără partener), angajatul și informațiile de plată rămân cum erau.
 */
function OrderForm({
  accountId,
  order,
  onSaved,
  onCancel,
}: {
  readonly accountId: number;
  readonly order?: PaymentOrderDetail;
  readonly onSaved: (id: number) => void;
  readonly onCancel: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const lookups = useBankReconciliation(accountId);
  const types = (lookups.data?.operationTypes ?? []).filter((ty) => ty.direction === 2 || ty.direction === 3);
  const form = useForm<NewOrderForm>({ defaultValues: orderDefaults(order) });
  const guard = useUnsavedChanges(form.formState.isDirty);
  const partnerCurrent = useMemo<Option | undefined>(
    () => (order?.partnerId == null ? undefined : { value: String(order.partnerId), text: order.partnerName ?? order.beneficiaryName }),
    [order],
  );
  const partnerId = useWatch({ control: form.control, name: 'partnerId' });
  const partner = useQuery({
    queryKey: ['core', 'partners', 'detail', partnerId ?? 0],
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/partners/{id}', { params: { path: { id: partnerId ?? 0 } }, signal })),
    enabled: partnerId !== null,
  });
  const [error, setError] = useState<string | undefined>();
  const values = useWatch({ control: form.control });
  const bankAccounts = (partner.data?.bankAccounts ?? []).filter((b) => b.isActive);
  const firstType = types.find((ty) => ty.code === 'PLATA-FURNIZOR') ?? types[0];

  const exclusive = useExclusive();
  const submit = form.handleSubmit(
    exclusive(async (v: NewOrderForm) => {
      setError(undefined);
      const amount = parseAmount(v.amount);
      const documentDate = roToIso(v.documentDate);
      const execution = roToIso(v.requestedExecutionDate);
      const typeId = v.operationTypeId === 0 ? firstType?.id : v.operationTypeId;
      if (amount === null || documentDate === undefined || execution === undefined || typeId === undefined) {
        setError(t('order.invalidForm'));
        return;
      }
      // Contul ales trebuie să fie al partenerului curent (la schimbarea partenerului se ia contul lui implicit).
      const chosen = bankAccounts.some((b) => b.id === v.partnerBankAccountId) ? v.partnerBankAccountId : null;
      const partnerBankAccountId = v.partnerId === null ? null : (chosen ?? bankAccounts.find((b) => b.isDefault)?.id ?? bankAccounts[0]?.id ?? null);
      // Beneficiarul fără fișă (IBAN liber) se păstrează la modificare dacă nu s-a ales un partener.
      const free = v.partnerId === null && order !== undefined && order.isFreeIban;
      const first = order?.lines[0];
      const rest = (order?.lines ?? []).slice(1).map((l) => ({
        operationTypeId: l.operationTypeId,
        amount: l.amount,
        settlementRef: l.settlementRef ?? null,
        costCenterId: l.costCenterId ?? null,
        projectId: l.projectId ?? null,
      }));
      const settlementRef = v.settlementRef.trim() === '' ? null : v.settlementRef.trim();
      // Detaliile plății numesc facturile (F2 3.6): la altă factură se compun din nou pe server.
      const remittanceInfo = settlementRef === (first?.settlementRef ?? null) ? (order?.remittanceInfo ?? null) : null;
      try {
        const lines = [
          {
            operationTypeId: typeId,
            amount,
            settlementRef,
            costCenterId: first?.costCenterId ?? null,
            projectId: first?.projectId ?? null,
          },
          ...rest,
        ];
        const request = orderApi.save({
          id: order?.id ?? null,
          treasuryAccountId: accountId,
          documentDate,
          requestedExecutionDate: execution,
          isUrgent: v.isUrgent,
          purpose: v.purpose,
          partnerId: v.partnerId,
          employeeId: v.partnerId === null ? (order?.employeeId ?? null) : null,
          partnerBankAccountId,
          beneficiaryName: free ? order.beneficiaryName : null,
          beneficiaryIban: free ? order.beneficiaryIban : null,
          beneficiaryBic: free ? (order.beneficiaryBic ?? null) : null,
          beneficiaryFiscalCode: v.beneficiaryFiscalCode.trim() === '' ? null : v.beneficiaryFiscalCode.trim(),
          remittanceInfo,
          budgetObligationRef: v.budgetObligationRef.trim() === '' ? null : v.budgetObligationRef.trim(),
          lines,
          rowVersion: order?.rowVersion ?? null,
        });
        // Pe ecran e numai prima linie, fără număr; celelalte rămân cum sunt în ordin.
        const saved = await withShownRows(request, lines, (l) => (l === lines[0] ? undefined : lines.indexOf(l) + 1));
        form.reset(form.getValues());
        guard.markClean();
        notify(t('order.saved'));
        await queryClient.invalidateQueries({ queryKey: orderKeys.all });
        onSaved(saved.id);
      } catch (e) {
        setError(e instanceof ApiError ? e.message : t('common.notSaved'));
      }
    }),
  );

  return (
    <form className="bank-line settings-form" onSubmit={(e) => void submit(e)}>
      <h2>{order === undefined ? t('order.newTitle') : t('order.editTitle', { number: order.number ?? t('order.noNumber') })}</h2>
      <SearchSelectField control={form.control} name="partnerId" label={t('order.beneficiary')} current={partnerCurrent} search={searchPartners} />
      {order !== undefined && order.lines.length > 1 && <p className="muted small">{t('order.editMoreLines', { count: order.lines.length - 1 })}</p>}
      <label>
        {t('order.iban')}
        <select
          className="cell-input"
          value={values.partnerBankAccountId ?? ''}
          disabled={bankAccounts.length === 0}
          onChange={(e) => form.setValue('partnerBankAccountId', e.target.value === '' ? null : Number(e.target.value), { shouldDirty: true })}
        >
          {bankAccounts.length === 0 && <option value="">{t('order.noPartnerAccounts')}</option>}
          {bankAccounts.map((b) => (
            <option key={b.id} value={b.id}>{`${b.iban} · ${b.bankName}${b.isDefault ? ' ★' : ''}`}</option>
          ))}
        </select>
      </label>
      <label>
        {t('order.purpose')}
        <select className="cell-input" {...form.register('purpose', { valueAsNumber: true })}>
          {purposes.map((p) => (
            <option key={p} value={p}>
              {t(purposeLabel(p))}
            </option>
          ))}
        </select>
      </label>
      <label>
        {t('bank.col.type')}
        <select
          className="cell-input"
          value={values.operationTypeId === 0 ? (firstType?.id ?? '') : values.operationTypeId}
          onChange={(e) => form.setValue('operationTypeId', Number(e.target.value), { shouldDirty: true })}
        >
          {types.map((ty) => (
            <option key={ty.id} value={ty.id}>
              {ty.name}
            </option>
          ))}
        </select>
      </label>
      {partnerId != null && values.purpose === 1 ? (
        <label>
          {t('order.col.invoice')}
          <InvoicePicker
            control={form.control}
            name="settlementRef"
            partnerId={partnerId}
            role={Role.Supplier}
            label={t('order.col.invoice')}
            saved={order?.lines}
          />
        </label>
      ) : (
        <label>
          {t('order.col.invoice')}
          <input className="cell-input" {...form.register('settlementRef')} placeholder="FA-123" />
        </label>
      )}
      <label>
        {t('bank.col.amount')}
        <input className="cell-input num" {...form.register('amount')} />
      </label>
      {values.purpose === 3 && (
        <>
          <label>
            {t('order.budgetRef')}
            <input className="cell-input" {...form.register('budgetObligationRef')} />
          </label>
          <label>
            {t('order.payerFiscalCode')}
            <input className="cell-input" {...form.register('beneficiaryFiscalCode')} />
          </label>
        </>
      )}
      <label>
        {t('order.date')}
        <Controller
          control={form.control}
          name="documentDate"
          render={({ field }) => <DateInput format="ro" required value={field.value} onChange={field.onChange} onBlur={field.onBlur} />}
        />
      </label>
      <label>
        {t('order.execution')}
        <Controller
          control={form.control}
          name="requestedExecutionDate"
          render={({ field }) => <DateInput format="ro" required value={field.value} onChange={field.onChange} onBlur={field.onBlur} />}
        />
      </label>
      <label className="check">
        <input type="checkbox" {...form.register('isUrgent')} />
        {t('order.urgent')}
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" onClick={onCancel}>
          {t('order.cancel')}
        </button>
        <button type="submit" className="btn primary">
          {t('order.saveDraft')}
        </button>
      </div>
    </form>
  );
}
