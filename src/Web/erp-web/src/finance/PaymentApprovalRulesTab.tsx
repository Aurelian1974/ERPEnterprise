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

type Rules = components['schemas']['ApprovalRulesDto'];
type RuleInput = components['schemas']['ApprovalRuleInput'];

const MAX_LEVELS = 3;
const queryKey = ['finance', 'payment-approval-rules'] as const;

/** Regulile ca date de editat; nivelurile se numerotesc 1..n in ordinea randurilor. */
export function toInputs(rules: Rules['rules']): RuleInput[] {
  return rules.map((r) => ({ level: r.level, thresholdRon: r.thresholdRon, basis: r.basis, approverRoleId: r.approverRoleId }));
}

/** Renumeroteaza nivelurile dupa stergerea sau adaugarea unui rand (1..n). */
export function renumber(rules: readonly RuleInput[]): RuleInput[] {
  return rules.map((r, index) => ({ ...r, level: index + 1 }));
}

/** Pragurile trebuie sa creasca de la un nivel la urmatorul (altfel un nivel superior ar fi atins fara cel inferior). */
export function thresholdsAscend(rules: readonly RuleInput[]): boolean {
  return rules.every((r, index) => index === 0 || Number(r.thresholdRon) >= Number(rules[index - 1]?.thresholdRon ?? 0));
}

/**
 * Configurare › Finanțe › Planificare › Reguli de aprobare (02.02, F5 3.2, 2 regula 4; macheta cf-09): până la trei niveluri, fiecare cu prag în lei,
 * baza de comparare (totalul propunerii sau cea mai mare linie) și rolul aprobator. Salvarea cere Fin.PaymentApprovalRule.Manage.
 */
export function PaymentApprovalRulesTab({ canSave }: { readonly canSave: boolean }) {
  const rules = useQuery({ queryKey, queryFn: async () => unwrap(await api.GET('/api/finance/payment-approval-rules')) });
  if (rules.data === undefined)
    return rules.isError ? <LoadError message={rules.error.message} onRetry={() => void rules.refetch()} /> : <p className="muted">{t('app.loading')}</p>;
  return <Form initial={rules.data} canSave={canSave} />;
}

function Form({ initial, canSave }: { readonly initial: Rules; readonly canSave: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const original = toInputs(initial.rules);
  const [draft, setDraft] = useState<RuleInput[]>(original);
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(JSON.stringify(draft) !== JSON.stringify(original));
  const patch = (index: number, change: Partial<RuleInput>) => setDraft((current) => current.map((r, i) => (i === index ? { ...r, ...change } : r)));
  const invalid =
    draft.length === 0 || draft.some((r) => r.approverRoleId <= 0 || !/^\d+(\.\d{1,2})?$/.test(r.thresholdRon.trim())) || !thresholdsAscend(draft);

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/payment-approval-rules', { body: { rules: draft.map((r) => ({ ...r, thresholdRon: r.thresholdRon.trim() })) } }),
      );
      guard.markClean();
      setDraft(toInputs(saved.rules));
      queryClient.setQueryData(queryKey, saved);
      notify(t('par.saved'));
    } catch (e) {
      setError(problemMessage(e));
    }
  });

  return (
    <section className="card settings-form" aria-labelledby="par-title">
      <h2 id="par-title">{t('par.title')}</h2>
      <p className="muted small">{t('par.help')}</p>
      <ErrorBanner message={error} />
      <fieldset disabled={!canSave}>
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('par.col.level')}</th>
              <th scope="col" className="num">
                {t('par.col.from')}
              </th>
              <th scope="col">{t('par.col.basis')}</th>
              <th scope="col">{t('par.col.role')}</th>
              <th scope="col">
                <span className="sr-only">{t('par.remove')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {draft.map((r, index) => (
              <tr key={r.level}>
                <td className="strong">{t('par.level', { level: r.level })}</td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    aria-label={t('par.col.from')}
                    value={r.thresholdRon}
                    onChange={(e) => patch(index, { thresholdRon: e.target.value })}
                  />
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('par.col.basis')}
                    value={r.basis}
                    onChange={(e) => patch(index, { basis: Number(e.target.value) })}
                  >
                    <option value={1}>{t('par.basis.total')}</option>
                    <option value={2}>{t('par.basis.line')}</option>
                  </select>
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('par.col.role')}
                    value={r.approverRoleId}
                    onChange={(e) => patch(index, { approverRoleId: Number(e.target.value) })}
                  >
                    {r.approverRoleId <= 0 && <option value={0}>—</option>}
                    {initial.roles.map((role) => (
                      <option key={role.id} value={role.id}>
                        {role.name}
                      </option>
                    ))}
                  </select>
                </td>
                <td>
                  {index === draft.length - 1 && draft.length > 1 && (
                    <button type="button" className="btn ghost small" onClick={() => setDraft((current) => renumber(current.slice(0, -1)))}>
                      {t('par.remove')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {!thresholdsAscend(draft) && <div className="banner warn">{t('par.ascend')}</div>}
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            disabled={draft.length >= MAX_LEVELS}
            onClick={() =>
              setDraft((current) => renumber([...current, { level: 0, thresholdRon: current.at(-1)?.thresholdRon ?? '0', basis: 1, approverRoleId: 0 }]))
            }
          >
            {t('par.add')}
          </button>
          <button type="button" className="btn primary" disabled={invalid || !canSave} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      </fieldset>
      <p className="muted small">{t('par.footer')}</p>
    </section>
  );
}
