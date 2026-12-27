import { useState } from 'react';
import { useOutletContext } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { isoToday } from '../users/userModel';
import { formatAmount } from './cashApi';
import {
  cashFlowKeys,
  defaultRecurrenceDay,
  FlowDirection,
  needsRecurrenceDay,
  recurrenceLabels,
  RecurrenceValue,
  signedAmount,
  type CashFlowPlanItem,
  type SaveCashFlowPlanItem,
} from './cashFlowApi';
import { useTreasuryAccounts } from './treasuryApi';
import { decimalForApi, typedDecimal } from '../format/typedNumber';
import { decimalText } from '../format/money';

type Filter = 'active' | 'recurring' | 'once' | 'inactive';

const filters: readonly { readonly value: Filter; readonly label: 'cfp.filter.active' | 'cfp.filter.recurring' | 'cfp.filter.once' | 'cfp.filter.inactive' }[] =
  [
    { value: 'active', label: 'cfp.filter.active' },
    { value: 'recurring', label: 'cfp.filter.recurring' },
    { value: 'once', label: 'cfp.filter.once' },
    { value: 'inactive', label: 'cfp.filter.inactive' },
  ];

const matches = (item: CashFlowPlanItem, filter: Filter) => {
  if (filter === 'inactive') return !item.isActive;
  if (!item.isActive) return false;
  return filter === 'active' || (filter === 'once' ? item.recurrence === RecurrenceValue.once : item.recurrence !== RecurrenceValue.once);
};

const emptyDraft = (): SaveCashFlowPlanItem => ({
  id: null,
  categoryId: 0,
  description: '',
  currencyCode: 'RON',
  amount: '',
  treasuryAccountId: null,
  firstDate: isoToday(),
  recurrence: RecurrenceValue.monthly,
  recurrenceDay: null,
  endDate: null,
  isActive: true,
  probability: 100,
  rowVersion: null,
});

const toDraft = (i: CashFlowPlanItem): SaveCashFlowPlanItem => ({
  id: i.id,
  categoryId: i.categoryId,
  description: i.description,
  currencyCode: i.currencyCode,
  amount: decimalText(i.amount),
  treasuryAccountId: i.treasuryAccountId,
  firstDate: i.firstDate,
  recurrence: i.recurrence,
  recurrenceDay: i.recurrenceDay,
  endDate: i.endDate,
  isActive: i.isActive,
  probability: i.probability,
  rowVersion: i.rowVersion,
});

/** Planificare › Sume planificate (02.02, F5 3.5; macheta f5-04). */
export function CashFlowPlanItemsPage() {
  const user = useOutletContext<CurrentUser>();
  const [filter, setFilter] = useState<Filter>('active');
  const [draft, setDraft] = useState<SaveCashFlowPlanItem | undefined>();
  const canPlan = user.permissions.includes('Fin.CashFlow.Plan');
  const list = useQuery({
    queryKey: [...cashFlowKeys.all, 'plan-items'],
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/plan-items', { params: { query: { includeInactive: true } } })),
    placeholderData: keepPreviousData,
  });
  const open = (next: SaveCashFlowPlanItem) => {
    if (draft !== undefined && next.id === draft.id && next.rowVersion === draft.rowVersion) return;
    void unsavedChanges.confirmDiscard('form').then((discard) => {
      if (discard) setDraft(next);
    });
  };
  const items = (list.data ?? []).filter((i) => matches(i, filter));
  const activeCount = (list.data ?? []).filter((i) => matches(i, 'active')).length;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.planning')} › {t('menu.plannedAmounts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('cfp.title')}</h1>
          <div className="sub2">{t('cfp.subtitle')}</div>
        </div>
        {canPlan && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => open(emptyDraft())}>
              {t('cfp.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split cash-document">
        <section className="card" aria-label={t('cfp.title')}>
          <div className="chips-row" role="group" aria-label={t('cfp.filter')}>
            {filters.map((f) => (
              <button
                key={f.value}
                type="button"
                className={filter === f.value ? 'chip on' : 'chip'}
                aria-pressed={filter === f.value}
                onClick={() => setFilter(f.value)}
              >
                {t(f.label)}
                {f.value === 'active' ? ` · ${String(activeCount)}` : ''}
              </button>
            ))}
          </div>
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && items.length === 0 ? (
            <p className="muted">{t('cfp.empty')}</p>
          ) : (
            <table className="partner-list cash-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('cfp.col.item')}</th>
                  <th scope="col" className="num">
                    {t('cfp.col.amount')}
                  </th>
                  <th scope="col">{t('cfp.col.recurrence')}</th>
                </tr>
              </thead>
              <tbody>
                {items.map((i) => (
                  <tr
                    key={i.id}
                    className={i.id === draft?.id ? 'clickable picked' : 'clickable'}
                    tabIndex={0}
                    onClick={() => open(toDraft(i))}
                    onKeyDown={(e) => e.key === 'Enter' && open(toDraft(i))}
                  >
                    <td>
                      <div className="strong">{i.description}</div>
                      <div className="muted small">{i.categoryName}</div>
                    </td>
                    <td className={i.direction === FlowDirection.out ? 'num strong neg' : 'num strong'}>
                      {formatAmount(signedAmount(i.amount, i.direction))} {i.currencyCode}
                    </td>
                    <td>
                      {t(recurrenceLabels[i.recurrence] ?? 'cf.rec.once')}
                      {i.recurrenceDay === null ? '' : ` · ${String(i.recurrenceDay)}`}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="note info">{t('cfp.hint')}</p>
        </section>
        <aside className="card cash-side">
          {draft === undefined ? (
            <p className="muted">{t('cfp.pick')}</p>
          ) : (
            <PlanItemForm key={`${String(draft.id)}-${draft.rowVersion ?? ''}`} initial={draft} canPlan={canPlan} onDone={() => setDraft(undefined)} />
          )}
        </aside>
      </div>
    </div>
  );
}

function PlanItemForm({ initial, canPlan, onDone }: { readonly initial: SaveCashFlowPlanItem; readonly canPlan: boolean; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const accounts = useTreasuryAccounts('');
  const categories = useQuery({
    queryKey: [...cashFlowKeys.all, 'categories'],
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/categories')),
  });
  const [form, setForm] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const guard = useDraftGuard(canPlan ? form : null);
  const options = (categories.data ?? []).filter((c) => c.isActive && c.direction !== 0);
  const categoryId = form.categoryId > 0 ? form.categoryId : (options[0]?.id ?? 0);
  const patch = (changes: Partial<SaveCashFlowPlanItem>) => setForm((f) => ({ ...f, ...changes }));
  const currencies = [...new Set(['RON', ...(accounts.data?.accounts ?? []).map((a) => a.currencyCode)])];
  const isNew = form.id === null;

  const save = exclusive(async () => {
    setError(undefined);
    const body: SaveCashFlowPlanItem = {
      ...form,
      categoryId,
      amount: decimalForApi(form.amount),
      description: form.description.trim(),
      recurrenceDay: needsRecurrenceDay(form.recurrence) ? (form.recurrenceDay ?? defaultRecurrenceDay(form.firstDate)) : null,
    };
    try {
      if (body.id === null) unwrap(await api.POST('/api/finance/cash-flow/plan-items', { body }));
      else unwrap(await api.PUT('/api/finance/cash-flow/plan-items/{id}', { params: { path: { id: body.id } }, body }));
      guard.markClean();
      onDone();
      notify(t('cfp.saved'));
      await queryClient.invalidateQueries({ queryKey: cashFlowKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  const remove = exclusive(async () => {
    if (form.id === null) return;
    setError(undefined);
    try {
      unwrap(await api.DELETE('/api/finance/cash-flow/plan-items/{id}', { params: { path: { id: form.id } } }));
      guard.markClean();
      onDone();
      notify(t('cfp.deleted'));
      await queryClient.invalidateQueries({ queryKey: cashFlowKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  }, 'confirmed');

  const valid = form.description.trim() !== '' && typedDecimal(form.amount) !== undefined && categoryId > 0 && form.firstDate !== '';

  return (
    <div>
      <h2>{t(isNew ? 'cfp.new' : 'cfp.edit')}</h2>
      <ErrorBanner message={error} />
      {categories.isError && <LoadError message={categories.error.message} onRetry={() => void categories.refetch()} />}
      {accounts.isError && <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />}
      <fieldset className="form-grid" disabled={!canPlan}>
        <label className="inline-field">
          {t('cfp.f.description')}
          <input className="cell-input" value={form.description} maxLength={200} onChange={(e) => patch({ description: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('cfp.f.category')}
          <select className="cell-input" value={categoryId} onChange={(e) => patch({ categoryId: Number(e.target.value) })}>
            {options.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className="inline-field">
          {t('cfp.f.amount')}
          <input className="cell-input num" inputMode="decimal" value={form.amount} onChange={(e) => patch({ amount: e.target.value })} />
        </label>
        <label className="inline-field">
          {t('cfp.f.currency')}
          <select className="cell-input" value={form.currencyCode} onChange={(e) => patch({ currencyCode: e.target.value })}>
            {currencies.map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
        </label>
        <label className="inline-field">
          {t('cfp.f.account')}
          <select
            className="cell-input"
            value={form.treasuryAccountId ?? ''}
            onChange={(e) => patch({ treasuryAccountId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('cfp.f.anyAccount')}</option>
            {(accounts.data?.accounts ?? [])
              .filter((a) => a.isActive)
              .map((a) => (
                <option key={a.id} value={a.id}>
                  {a.code} · {a.currencyCode}
                </option>
              ))}
          </select>
        </label>
        <label className="inline-field">
          {t('cfp.f.probability')}
          <input
            className="cell-input num"
            type="number"
            min={0}
            max={100}
            value={form.probability}
            onChange={(e) => patch({ probability: Number(e.target.value) })}
          />
        </label>
        <label className="inline-field">
          {t('cfp.f.recurrence')}
          <select className="cell-input" value={form.recurrence} onChange={(e) => patch({ recurrence: Number(e.target.value) })}>
            {Object.entries(recurrenceLabels).map(([value, label]) => (
              <option key={value} value={value}>
                {t(label)}
              </option>
            ))}
          </select>
        </label>
        {needsRecurrenceDay(form.recurrence) && (
          <label className="inline-field">
            {t('cfp.f.day')}
            <input
              className="cell-input num"
              type="number"
              min={1}
              max={31}
              value={form.recurrenceDay ?? defaultRecurrenceDay(form.firstDate)}
              onChange={(e) => patch({ recurrenceDay: Number(e.target.value) })}
            />
          </label>
        )}
        <label className="inline-field">
          {t('cfp.f.firstDate')}
          <input className="cell-input" type="date" value={form.firstDate} onChange={(e) => patch({ firstDate: e.target.value })} />
        </label>
        {form.recurrence !== RecurrenceValue.once && (
          <label className="inline-field">
            {t('cfp.f.endDate')}
            <input
              className="cell-input"
              type="date"
              value={form.endDate ?? ''}
              onChange={(e) => patch({ endDate: e.target.value === '' ? null : e.target.value })}
            />
          </label>
        )}
        <label className="inline-field">
          <input type="checkbox" checked={form.isActive} onChange={(e) => patch({ isActive: e.target.checked })} /> {t('cfp.f.active')}
        </label>
      </fieldset>
      {!isNew && form.firstDate !== '' && <p className="muted small">{t('cfp.firstOn', { date: isoToRo(form.firstDate) })}</p>}
      <div className="actions">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        {canPlan && !isNew && (
          <button type="button" className="btn ghost" onClick={() => void remove()}>
            {t('cfp.delete')}
          </button>
        )}
        {canPlan && (
          <button type="button" className="btn primary" disabled={!valid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        )}
      </div>
    </div>
  );
}
