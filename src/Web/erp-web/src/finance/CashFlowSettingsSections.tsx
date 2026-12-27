import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { cashFlowKeys, FlowDirection } from './cashFlowApi';
import { useTreasuryAccounts } from './treasuryApi';
import { decimalForApi, isMoney } from '../format/typedNumber';
import { decimalText } from '../format/money';

type ForecastSettings = components['schemas']['ForecastSettingsDto'];
type DelayBucket = components['schemas']['DelayBucketDto'];
type AlertRuleInput = components['schemas']['CashFlowAlertRuleInput'];

const MAX_BUCKETS = 20;

const loading = <p className="muted">{t('app.loading')}</p>;

/** Setările Fin.Forecast.* (F5 3.4, 3.6): modul de încasare, eșantionul minim, istoricul și instantaneul automat. */
export function ForecastSettingsSection({ canSave }: { readonly canSave: boolean }) {
  const settings = useQuery({ queryKey: [...cashFlowKeys.all, 'settings'], queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/settings')) });
  if (settings.data === undefined) return settings.isError ? <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} /> : loading;
  return <SettingsForm initial={settings.data} canSave={canSave} />;
}

function SettingsForm({ initial, canSave }: { readonly initial: ForecastSettings; readonly canSave: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(JSON.stringify(draft) !== JSON.stringify(initial));
  const invalid =
    !Number.isInteger(draft.minSampleInvoices) ||
    draft.minSampleInvoices < 0 ||
    draft.minSampleInvoices > 1000 ||
    !Number.isInteger(draft.historyMonths) ||
    draft.historyMonths < 1 ||
    draft.historyMonths > 60;

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = unwrap(await api.PUT('/api/finance/cash-flow/settings', { body: draft }));
      guard.markClean();
      setDraft(saved);
      queryClient.setQueryData([...cashFlowKeys.all, 'settings'], saved);
      notify(t('cfg.settings.saved'));
    } catch (e) {
      setError(problemMessage(e));
    }
  });

  return (
    <section className="card settings-form" aria-labelledby="cfg-settings-title">
      <h2 id="cfg-settings-title">{t('cfg.settings.title')}</h2>
      <ErrorBanner message={error} />
      <fieldset disabled={!canSave}>
        <legend className="strong">{t('cfg.settings.mode')}</legend>
        <p className="muted small">{t('cfg.settings.modeHelp')}</p>
        {[1, 2].map((mode) => (
          <label key={mode} className="check">
            <input type="radio" name="collection-mode" checked={draft.collectionMode === mode} onChange={() => setDraft({ ...draft, collectionMode: mode })} />
            {t(mode === 1 ? 'cfg.settings.mode.buckets' : 'cfg.settings.mode.due')}
          </label>
        ))}
        <div className="form-grid">
          <label className="inline-field">
            {t('cfg.settings.minSample')}
            <input
              className="cell-input num"
              type="number"
              min={0}
              max={1000}
              value={draft.minSampleInvoices}
              onChange={(e) => setDraft({ ...draft, minSampleInvoices: Number(e.target.value) })}
            />
          </label>
          <label className="inline-field">
            {t('cfg.settings.history')}
            <input
              className="cell-input num"
              type="number"
              min={1}
              max={60}
              value={draft.historyMonths}
              onChange={(e) => setDraft({ ...draft, historyMonths: Number(e.target.value) })}
            />
          </label>
        </div>
        <label className="check">
          <input type="checkbox" checked={draft.autoSnapshot} onChange={(e) => setDraft({ ...draft, autoSnapshot: e.target.checked })} />
          {t('cfg.settings.autoSnapshot')}
        </label>
        <p className="muted small">{t('cfg.settings.autoSnapshotHelp')}</p>
        <div className="actions">
          <button type="button" className="btn primary" disabled={invalid || !canSave} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      </fieldset>
    </section>
  );
}

/** Intervalele de întârziere ale încasărilor (F5 3.4; macheta cf-10): toată axa, fără goluri sau suprapuneri; validarea completă e pe server. */
export function DelayBucketsSection({ canSave }: { readonly canSave: boolean }) {
  const buckets = useQuery({
    queryKey: [...cashFlowKeys.all, 'delay-buckets'],
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/delay-buckets')),
  });
  if (buckets.data === undefined) return buckets.isError ? <LoadError message={buckets.error.message} onRetry={() => void buckets.refetch()} /> : loading;
  return <BucketsForm initial={buckets.data} canSave={canSave} />;
}

/** Numărul de zile din câmp: gol = fără limită (null), altfel întreg. */
export function parseDays(value: string): number | null {
  const text = value.trim();
  return text === '' || !/^-?\d+$/.test(text) ? null : Number(text);
}

function BucketsForm({ initial, canSave }: { readonly initial: readonly DelayBucket[]; readonly canSave: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState<DelayBucket[]>([...initial]);
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(JSON.stringify(draft) !== JSON.stringify(initial));
  const patch = (index: number, change: Partial<DelayBucket>) => setDraft((current) => current.map((b, i) => (i === index ? { ...b, ...change } : b)));
  const invalid = draft.length === 0 || draft.some((b) => b.code.trim() === '' || b.name.trim() === '');

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/cash-flow/delay-buckets', { body: { buckets: draft.map((b) => ({ ...b, code: b.code.trim(), name: b.name.trim() })) } }),
      );
      guard.markClean();
      setDraft([...saved]);
      queryClient.setQueryData([...cashFlowKeys.all, 'delay-buckets'], saved);
      await queryClient.invalidateQueries({ queryKey: [...cashFlowKeys.all, 'forecast'] });
      notify(t('cfg.buckets.saved'));
    } catch (e) {
      setError(problemMessage(e));
    }
  });

  return (
    <section className="card settings-form" aria-labelledby="cfg-buckets-title">
      <h2 id="cfg-buckets-title">{t('cfg.buckets.title')}</h2>
      <p className="muted small">{t('cfg.buckets.help')}</p>
      <ErrorBanner message={error} />
      <fieldset disabled={!canSave}>
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('cfg.buckets.code')}</th>
              <th scope="col">{t('cfg.buckets.name')}</th>
              <th scope="col" className="num">
                {t('cfg.buckets.from')}
              </th>
              <th scope="col" className="num">
                {t('cfg.buckets.to')}
              </th>
              <th scope="col">{t('cfg.buckets.uncollectible')}</th>
              <th scope="col">
                <span className="sr-only">{t('cfg.remove')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {draft.map((b, index) => (
              <tr key={index}>
                <td>
                  <input
                    className="cell-input"
                    aria-label={t('cfg.buckets.code')}
                    value={b.code}
                    maxLength={10}
                    onChange={(e) => patch(index, { code: e.target.value })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input"
                    aria-label={t('cfg.buckets.name')}
                    value={b.name}
                    maxLength={100}
                    onChange={(e) => patch(index, { name: e.target.value })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="numeric"
                    aria-label={t('cfg.buckets.from')}
                    placeholder="—"
                    value={b.daysFrom ?? ''}
                    onChange={(e) => patch(index, { daysFrom: parseDays(e.target.value) })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="numeric"
                    aria-label={t('cfg.buckets.to')}
                    placeholder="—"
                    value={b.daysTo ?? ''}
                    onChange={(e) => patch(index, { daysTo: parseDays(e.target.value) })}
                  />
                </td>
                <td>
                  <input
                    type="checkbox"
                    aria-label={t('cfg.buckets.uncollectible')}
                    checked={b.isUncollectible}
                    onChange={(e) => patch(index, { isUncollectible: e.target.checked })}
                  />
                </td>
                <td>
                  {index === draft.length - 1 && draft.length > 1 && (
                    <button type="button" className="btn ghost small" onClick={() => setDraft((current) => current.slice(0, -1))}>
                      {t('cfg.remove')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            disabled={draft.length >= MAX_BUCKETS}
            onClick={() =>
              setDraft((current) => [...current, { code: '', name: '', daysFrom: (current.at(-1)?.daysTo ?? 0) + 1, daysTo: null, isUncollectible: false }])
            }
          >
            {t('cfg.add')}
          </button>
          <button type="button" className="btn primary" disabled={invalid || !canSave} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      </fieldset>
    </section>
  );
}

/** Categoriile de cash-flow (F5 3.5; macheta cf-10), numai citire: nomenclatorul livrat, folosit de sumele planificate și de raportul prognoză–realizat. */
export function CashFlowCategoriesSection() {
  const categories = useQuery({
    queryKey: [...cashFlowKeys.all, 'categories'],
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/categories')),
  });
  if (categories.data === undefined)
    return categories.isError ? <LoadError message={categories.error.message} onRetry={() => void categories.refetch()} /> : loading;
  const directionLabel = (d: number) => t(d === FlowDirection.in ? 'cfg.cat.in' : d === FlowDirection.out ? 'cfg.cat.out' : 'cfg.cat.both');
  return (
    <section className="card settings-form" aria-labelledby="cfg-cat-title">
      <h2 id="cfg-cat-title">{t('cfg.cat.title')}</h2>
      <p className="muted small">{t('cfg.cat.help')}</p>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th scope="col">{t('cfg.buckets.code')}</th>
            <th scope="col">{t('cfg.buckets.name')}</th>
            <th scope="col">{t('cfg.cat.direction')}</th>
            <th scope="col">{t('cfg.cat.status')}</th>
          </tr>
        </thead>
        <tbody>
          {categories.data.map((c) => (
            <tr key={c.id}>
              <td className="strong">{c.code}</td>
              <td>{c.name}</td>
              <td>{directionLabel(c.direction)}</td>
              <td>
                <span className={c.isActive ? 'pill ok' : 'pill'}>{t(c.isActive ? 'cfg.cat.active' : 'cfg.cat.inactive')}</span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

/** Regulile de alertă de cash-flow (F5 3.7; macheta cf-11): sold minim, orizont și rolul notificat; fără cont = toată firma. */
export function AlertRulesSection({ canSave }: { readonly canSave: boolean }) {
  const rules = useQuery({ queryKey: [...cashFlowKeys.all, 'alert-rules'], queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/alert-rules')) });
  const roles = useQuery({
    queryKey: ['finance', 'payment-approval-rules'],
    queryFn: async () => unwrap(await api.GET('/api/finance/payment-approval-rules')),
  });
  if (rules.data === undefined) return rules.isError ? <LoadError message={rules.error.message} onRetry={() => void rules.refetch()} /> : loading;
  const fromRules = rules.data.flatMap((r) => (r.notifyRoleId === null ? [] : [{ id: r.notifyRoleId, name: r.notifyRoleName ?? String(r.notifyRoleId) }]));
  const options = new Map([...fromRules, ...(roles.data?.roles ?? []).map((r) => ({ id: r.id, name: r.name }))].map((r) => [r.id, r.name]));
  return <AlertRulesForm initial={rules.data.map(toInput)} canSave={canSave} roles={[...options].map(([id, name]) => ({ id, name }))} />;
}

const toInput = (r: components['schemas']['CashFlowAlertRuleDto']): AlertRuleInput => ({
  id: r.id,
  treasuryAccountId: r.treasuryAccountId,
  minBalanceRon: decimalText(r.minBalanceRon),
  horizonDays: r.horizonDays,
  notifyRoleId: r.notifyRoleId,
  isActive: r.isActive,
});

function AlertRulesForm({
  initial,
  canSave,
  roles,
}: {
  readonly initial: readonly AlertRuleInput[];
  readonly canSave: boolean;
  readonly roles: readonly { readonly id: number; readonly name: string }[];
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const accounts = useTreasuryAccounts('');
  const [draft, setDraft] = useState<AlertRuleInput[]>([...initial]);
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(JSON.stringify(draft) !== JSON.stringify(initial));
  const patch = (index: number, change: Partial<AlertRuleInput>) => setDraft((current) => current.map((r, i) => (i === index ? { ...r, ...change } : r)));
  const invalid = draft.some((r) => !isMoney(r.minBalanceRon) || !Number.isInteger(r.horizonDays) || r.horizonDays < 1 || r.horizonDays > 365);

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/cash-flow/alert-rules', { body: { rules: draft.map((r) => ({ ...r, minBalanceRon: decimalForApi(r.minBalanceRon) })) } }),
      );
      guard.markClean();
      setDraft(saved.map(toInput));
      queryClient.setQueryData([...cashFlowKeys.all, 'alert-rules'], saved);
      notify(t('cfg.alerts.saved'));
    } catch (e) {
      setError(problemMessage(e));
    }
  });

  return (
    <section className="card settings-form" aria-labelledby="cfg-alerts-title">
      <h2 id="cfg-alerts-title">{t('cfg.alerts.title')}</h2>
      <p className="muted small">{t('cfg.alerts.help')}</p>
      <ErrorBanner message={error} />
      <fieldset disabled={!canSave}>
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('cfg.alerts.account')}</th>
              <th scope="col" className="num">
                {t('cfg.alerts.min')}
              </th>
              <th scope="col" className="num">
                {t('cfg.alerts.horizon')}
              </th>
              <th scope="col">{t('cfg.alerts.role')}</th>
              <th scope="col">{t('cfg.alerts.active')}</th>
              <th scope="col">
                <span className="sr-only">{t('cfg.remove')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {draft.map((r, index) => (
              <tr key={r.id ?? `new-${String(index)}`}>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('cfg.alerts.account')}
                    value={r.treasuryAccountId ?? ''}
                    onChange={(e) => patch(index, { treasuryAccountId: e.target.value === '' ? null : Number(e.target.value) })}
                  >
                    <option value="">{t('cfg.alerts.company')}</option>
                    {(accounts.data?.accounts ?? [])
                      .filter((a) => a.isActive || a.id === r.treasuryAccountId)
                      .map((a) => (
                        <option key={a.id} value={a.id}>
                          {a.code} · {a.currencyCode}
                        </option>
                      ))}
                  </select>
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    aria-label={t('cfg.alerts.min')}
                    value={r.minBalanceRon}
                    onChange={(e) => patch(index, { minBalanceRon: e.target.value })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    type="number"
                    min={1}
                    max={365}
                    aria-label={t('cfg.alerts.horizon')}
                    value={r.horizonDays}
                    onChange={(e) => patch(index, { horizonDays: Number(e.target.value) })}
                  />
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('cfg.alerts.role')}
                    value={r.notifyRoleId ?? ''}
                    onChange={(e) => patch(index, { notifyRoleId: e.target.value === '' ? null : Number(e.target.value) })}
                  >
                    <option value="">{t('cfg.alerts.noRole')}</option>
                    {roles.map((role) => (
                      <option key={role.id} value={role.id}>
                        {role.name}
                      </option>
                    ))}
                  </select>
                </td>
                <td>
                  <input
                    type="checkbox"
                    aria-label={t('cfg.alerts.active')}
                    checked={r.isActive}
                    onChange={(e) => patch(index, { isActive: e.target.checked })}
                  />
                </td>
                <td>
                  <button type="button" className="btn ghost small" onClick={() => setDraft((current) => current.filter((_, i) => i !== index))}>
                    {t('cfg.remove')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {draft.length === 0 && <p className="muted">{t('cfg.alerts.empty')}</p>}
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            onClick={() =>
              setDraft((current) => [
                ...current,
                { id: null, treasuryAccountId: null, minBalanceRon: '0,00', horizonDays: 30, notifyRoleId: null, isActive: true },
              ])
            }
          >
            {t('cfg.add')}
          </button>
          <button type="button" className="btn primary" disabled={invalid || !canSave} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      </fieldset>
    </section>
  );
}
