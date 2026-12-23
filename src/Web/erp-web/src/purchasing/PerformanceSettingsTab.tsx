import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  criteriaErrors,
  criteriaPayload,
  criterionDrafts,
  newCriterion,
  performanceDraft,
  performanceErrors,
  performancePayload,
  performanceSettingsApi,
  performanceSettingsKeys,
  useEvaluationCriteria,
  usePerformanceSettings,
  type CriterionDraft,
  type EvaluationCriterion,
  type PerformanceDraft,
  type PerformanceNumberKey,
  type PerformanceProblem,
  type PerformanceSettings,
} from './performanceSettingsApi';

const PROBLEM_TEXT: Record<PerformanceProblem, TextKey> = {
  invalid: 'purch.cfg.invalidNumber',
  range: 'purch.perfcfg.err.range',
  weights: 'purch.perfcfg.err.weights',
  classes: 'purch.perfcfg.err.classes',
};
const CRITERION_TEXT = {
  code: 'purch.perfcfg.err.code',
  name: 'purch.perfcfg.err.name',
  sort: 'purch.perfcfg.err.sort',
  duplicate: 'purch.perfcfg.err.duplicate',
  noActive: 'purch.perfcfg.err.noActive',
} as const satisfies Record<string, TextKey>;

/** Configurare › Achiziții › Performanță (02.04, A7 3.3, 3.6): setările scorului și ale evaluării, apoi criteriile manuale. */
export function PerformanceSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = usePerformanceSettings();
  const criteria = useEvaluationCriteria();
  const canSave = user.permissions.includes('Purch.Performance.Settings');
  if (settings.data === undefined || criteria.data === undefined) {
    const failed = settings.error ?? criteria.error;
    return failed !== null ? (
      <LoadError
        message={failed.message}
        onRetry={() => {
          void settings.refetch();
          void criteria.refetch();
        }}
      />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <>
      <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={canSave} />
      <CriteriaForm key={criteria.dataUpdatedAt} initial={criteria.data} canSave={canSave} />
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: PerformanceSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo(() => performanceDraft(initial), [initial]);
  const [draft, setDraft] = useState<PerformanceDraft>(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = performanceErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty);

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      const body = performancePayload(draft);
      const saved = await performanceSettingsApi.save(body);
      // Versiunea nouă înlocuiește citirea, fără reîncărcare vizibilă (UI-12).
      queryClient.setQueryData(performanceSettingsKeys.settings, { ...body, rowVersion: saved });
      notify(t('purch.perfcfg.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  const number = (label: TextKey, help: TextKey, key: PerformanceNumberKey, unit: string) => (
    <label className="setting-row">
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
      <span className="with-unit">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={draft[key]}
          disabled={!canSave}
          aria-invalid={errors[key] !== undefined}
          onChange={(e) => setDraft({ ...draft, [key]: e.target.value })}
        />
        <span className="muted">{unit}</span>
      </span>
      {errors[key] !== undefined && (
        <span className="field-error" role="alert">
          {t(PROBLEM_TEXT[errors[key]])}
        </span>
      )}
    </label>
  );

  return (
    <section className="card purchase-settings">
      <h2>{t('purch.perfcfg.title')}</h2>
      <p className="muted small">{t('purch.perfcfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('purch.perfcfg.score')}</legend>
          {number('purch.perfcfg.weightDelivery', 'purch.perfcfg.weightHelp', 'scoreWeightDelivery', '%')}
          {number('purch.perfcfg.weightQuality', 'purch.perfcfg.weightHelp', 'scoreWeightQuality', '%')}
          {number('purch.perfcfg.weightPrice', 'purch.perfcfg.weightHelp', 'scoreWeightPrice', '%')}
          {number('purch.perfcfg.weightInvoicing', 'purch.perfcfg.weightHelp', 'scoreWeightInvoicing', '%')}
          {number('purch.perfcfg.weightResponsiveness', 'purch.perfcfg.weightHelp', 'scoreWeightResponsiveness', '%')}
          <h3 className="sec-h">{t('purch.perfcfg.classes')}</h3>
          {number('purch.perfcfg.classA', 'purch.perfcfg.classAHelp', 'classAMin', t('purch.perfcfg.points'))}
          {number('purch.perfcfg.classB', 'purch.perfcfg.classBHelp', 'classBMin', t('purch.perfcfg.points'))}
          {number('purch.perfcfg.minDeliveries', 'purch.perfcfg.minDeliveriesHelp', 'minDeliveriesForScore', t('purch.perfcfg.deliveries'))}
        </fieldset>
        <fieldset>
          <legend>{t('purch.perfcfg.deliveryWindow')}</legend>
          {number('purch.perfcfg.otdEarly', 'purch.perfcfg.otdEarlyHelp', 'otdEarlyDays', t('purch.cfg.days'))}
          {number('purch.perfcfg.otdLate', 'purch.perfcfg.otdLateHelp', 'otdLateDays', t('purch.cfg.days'))}
          {number('purch.perfcfg.complete', 'purch.perfcfg.completeHelp', 'completeTolerancePct', '%')}
          {number('purch.perfcfg.leadTime', 'purch.perfcfg.leadTimeHelp', 'leadTimeProposalDays', t('purch.cfg.days'))}
          <h3 className="sec-h">{t('purch.perfcfg.evaluation')}</h3>
          {number('purch.perfcfg.frequency', 'purch.perfcfg.frequencyHelp', 'evaluationFrequencyMonths', t('purch.perfcfg.months'))}
          {number('purch.perfcfg.minSpend', 'purch.perfcfg.minSpendHelp', 'evaluationMinSpendRon', t('purch.cfg.ron'))}
          {number('purch.perfcfg.autoWeight', 'purch.perfcfg.autoWeightHelp', 'autoWeightPct', '%')}
          {number('purch.perfcfg.singleSource', 'purch.perfcfg.singleSourceHelp', 'singleSourceSharePct', '%')}
          <label className="setting-row">
            <span>
              <strong>{t('purch.perfcfg.scope')}</strong>
              <span className="muted small block">{t('purch.perfcfg.scopeHelp')}</span>
            </span>
            <select
              className="cell-input"
              value={draft.buyerDataScope}
              disabled={!canSave}
              onChange={(e) => setDraft({ ...draft, buyerDataScope: Number(e.target.value) })}
            >
              <option value={0}>{t('purch.perfcfg.scope.0')}</option>
              <option value={1}>{t('purch.perfcfg.scope.1')}</option>
            </select>
          </label>
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || saving} onClick={() => setDraft(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || Object.keys(errors).length > 0} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

function CriteriaForm({ initial, canSave }: { readonly initial: readonly EvaluationCriterion[]; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo(() => criterionDrafts(initial), [initial]);
  const [rows, setRows] = useState<CriterionDraft[]>(baseline);
  const [seq, setSeq] = useState(1);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = criteriaErrors(rows);
  const dirty = JSON.stringify(rows) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty);
  const patch = (key: string, change: Partial<CriterionDraft>) => setRows(rows.map((r) => (r.key === key ? { ...r, ...change } : r)));

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      await performanceSettingsApi.saveCriteria(criteriaPayload(rows));
      // Criteriile noi primesc Id pe server: lista se recitește, păstrând rândurile pe ecran până sosește (UI-12).
      await queryClient.invalidateQueries({ queryKey: performanceSettingsKeys.criteria });
      notify(t('purch.perfcfg.criteriaSaved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  const problem = (key: string) => {
    const p = errors[key];
    return p === undefined ? null : (
      <span className="field-error" role="alert">
        {t(CRITERION_TEXT[p])}
      </span>
    );
  };

  return (
    <section className="card purchase-settings">
      <h2>{t('purch.perfcfg.criteria')}</h2>
      <p className="muted small">{t('purch.perfcfg.criteriaHelp')}</p>
      <table className="simple compact">
        <thead>
          <tr>
            <th>{t('purch.perfcfg.col.code')}</th>
            <th>{t('purch.perfcfg.col.name')}</th>
            <th>{t('purch.perfcfg.col.required')}</th>
            <th>{t('purch.perfcfg.col.expiry')}</th>
            <th className="num">{t('purch.perfcfg.col.sort')}</th>
            <th>{t('purch.perfcfg.col.active')}</th>
            <th className="num">{t('purch.perfcfg.col.used')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.key}>
              <td>
                {r.id === null && canSave ? (
                  <input
                    className="cell-input mono"
                    value={r.code}
                    aria-label={t('purch.perfcfg.col.code')}
                    aria-invalid={errors[`${r.key}.code`] !== undefined}
                    onChange={(e) => patch(r.key, { code: e.target.value.toUpperCase() })}
                  />
                ) : (
                  <span className="mono">{r.code}</span>
                )}
                {problem(`${r.key}.code`)}
              </td>
              <td>
                <input
                  className="cell-input"
                  value={r.name}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.name')}
                  aria-invalid={errors[`${r.key}.name`] !== undefined}
                  onChange={(e) => patch(r.key, { name: e.target.value })}
                />
                {problem(`${r.key}.name`)}
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.isRequired}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.required')}
                  onChange={(e) => patch(r.key, { isRequired: e.target.checked })}
                />
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.hasExpiry}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.expiry')}
                  onChange={(e) => patch(r.key, { hasExpiry: e.target.checked })}
                />
              </td>
              <td className="num">
                <input
                  className="cell-input num"
                  inputMode="numeric"
                  value={r.sortOrder}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.sort')}
                  aria-invalid={errors[`${r.key}.sortOrder`] !== undefined}
                  onChange={(e) => patch(r.key, { sortOrder: e.target.value })}
                />
                {problem(`${r.key}.sortOrder`)}
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.isActive}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.active')}
                  onChange={(e) => patch(r.key, { isActive: e.target.checked })}
                />
              </td>
              <td className="num">{r.usedCount}</td>
              <td>
                {canSave && r.id === null && (
                  <button type="button" className="btn small" onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>
                    {t('purch.perfcfg.removeNew')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {problem('list')}
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button
            type="button"
            className="btn"
            onClick={() => {
              setRows([...rows, newCriterion(rows, seq)]);
              setSeq(seq + 1);
            }}
          >
            {t('purch.perfcfg.addCriterion')}
          </button>
          <span className="spacer" />
          <button type="button" className="btn" disabled={!dirty || saving} onClick={() => setRows(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || Object.keys(errors).length > 0} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
