import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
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
      <SettingsForm initial={settings.data} canSave={canSave} />
      <CriteriaForm
        initial={criteria.data}
        readAt={criteria.dataUpdatedAt}
        canSave={canSave}
        onReread={async () => {
          const answer = await criteria.refetch();
          return answer.isError ? undefined : answer.data;
        }}
      />
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: PerformanceSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { rowVersion, ...server } = performanceDraft(initial);
  const { draft: values, isDirty, set, version, saved, reset } = useMergedDraft(server, rowVersion, undefined, canSave);
  const draft: PerformanceDraft = { ...values, rowVersion: version ?? rowVersion };
  const { busy, error, setError, run } = useServerAction();
  const errors = performanceErrors(draft);

  const save = () =>
    void run(async () => {
      const body = performancePayload(draft);
      const answer = await performanceSettingsApi.save(body);
      saved(values, answer);
      // Versiunea nouă înlocuiește citirea, fără reîncărcare vizibilă (UI-12).
      queryClient.setQueryData(performanceSettingsKeys.settings, { ...body, rowVersion: answer });
    }, 'purch.perfcfg.saved');
  const cancel = () => {
    reset();
    setError(undefined);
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
          onChange={(e) => set({ [key]: e.target.value })}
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
            <select className="cell-input" value={draft.buyerDataScope} disabled={!canSave} onChange={(e) => set({ buyerDataScope: Number(e.target.value) })}>
              <option value={0}>{t('purch.perfcfg.scope.0')}</option>
              <option value={1}>{t('purch.perfcfg.scope.1')}</option>
            </select>
          </label>
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn" disabled={!isDirty || busy} onClick={cancel}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!isDirty || busy || Object.keys(errors).length > 0} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

/** Câmpurile care se modifică; identificatorul și folosirile vin din lista citită. */
type CriterionFields = Omit<CriterionDraft, 'key' | 'id' | 'usedCount'>;
/** Lista în modificare, pe cheia rândului; rândul scos nu are valoare. */
type CriteriaDraft = Readonly<Record<string, CriterionFields | undefined>>;

const fieldsOf = ({ code, name, isRequired, hasExpiry, sortOrder, isActive }: CriterionDraft): CriterionFields => ({
  code,
  name,
  isRequired,
  hasExpiry,
  sortOrder,
  isActive,
});
/** Cheia unui criteriu salvat e codul lui, care nu se schimbă: cel nou o are deja la recitire, deși nu avea identificator la salvare. */
const SAVED_KEY = 'cod:';
const byCode = (rows: readonly EvaluationCriterion[]): CriteriaDraft =>
  Object.fromEntries(criterionDrafts(rows).map((r) => [`${SAVED_KEY}${r.code}`, fieldsOf(r)]));

/** Criteriile ca text, indiferent de ordinea lor: arată dacă recitirea a adus și altceva decât propria salvare. */
const criteriaText = (rows: CriteriaDraft) =>
  JSON.stringify(
    Object.keys(rows)
      .sort()
      .map((key) => rows[key]),
  );

function CriteriaForm({
  initial,
  readAt,
  canSave,
  onReread,
}: {
  readonly initial: readonly EvaluationCriterion[];
  readonly readAt: number;
  readonly canSave: boolean;
  /** Lista citită din nou; lipsește când citirea eșuează. */
  readonly onReread: () => Promise<readonly EvaluationCriterion[] | undefined>;
}) {
  const { draft, base, isDirty, isChanged, set, saved, reset } = useMergedDraft(byCode(initial), null, undefined, canSave, readAt);
  const [seq, setSeq] = useState(1);
  const { busy, error, setError, run } = useServerAction(performanceSettingsKeys.criteria);
  const readRows = new Map(initial.map((c) => [`${SAVED_KEY}${c.code}`, c]));
  const rows: CriterionDraft[] = [...new Set([...readRows.keys(), ...Object.keys(draft)])].flatMap((key) => {
    const fields = draft[key];
    const row = readRows.get(key);
    return fields === undefined ? [] : [{ ...fields, key, id: row?.id ?? null, usedCount: row?.usedCount ?? 0 }];
  });
  const errors = criteriaErrors(rows);
  const patch = (row: CriterionDraft, change: Partial<CriterionFields>) => set({ [row.key]: { ...fieldsOf(row), ...change } });

  /**
   * Criteriile salvate cărora recitirea eșuată nu le-a adus identificatorul: fără el, serverul le-ar lua drept noi și ar refuza lista. Se
   * recitesc întâi; dacă au venit și modificările altcuiva, ele se văd înainte de salvare.
   */
  const identified = async (): Promise<readonly CriterionDraft[] | undefined> => {
    if (rows.every((r) => r.id !== null || !r.key.startsWith(SAVED_KEY))) return rows;
    const fresh = await onReread();
    if (fresh === undefined) {
      setError(t('app.reloadError'));
      return undefined;
    }
    if (criteriaText(byCode(fresh)) !== criteriaText(base)) {
      setError(t('purch.perfcfg.criteriaReread'));
      return undefined;
    }
    const ids = new Map(fresh.map((c) => [`${SAVED_KEY}${c.code}`, c.id]));
    return rows.map((r) => ({ ...r, id: ids.get(r.key) ?? r.id }));
  };
  const save = () => {
    if (isChanged) {
      setError(t('purch.perfcfg.criteriaChanged'));
      return;
    }
    void run(async () => {
      const known = await identified();
      if (known === undefined) return false;
      const sent = criteriaPayload(known);
      await performanceSettingsApi.saveCriteria(sent);
      // Rândurile noi trec pe codul lor înaintea recitirii, care le aduce identificatorul; altfel ar apărea de două ori.
      const kept = byCode(sent);
      set({ ...Object.fromEntries(Object.keys(draft).map((key) => [key, undefined])), ...kept });
      saved(kept);
      return true;
    }, 'purch.perfcfg.criteriaSaved');
  };
  const cancel = () => {
    reset();
    setError(undefined);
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
                {!r.key.startsWith(SAVED_KEY) && canSave ? (
                  <input
                    className="cell-input mono"
                    value={r.code}
                    aria-label={t('purch.perfcfg.col.code')}
                    aria-invalid={errors[`${r.key}.code`] !== undefined}
                    onChange={(e) => patch(r, { code: e.target.value.toUpperCase() })}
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
                  onChange={(e) => patch(r, { name: e.target.value })}
                />
                {problem(`${r.key}.name`)}
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.isRequired}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.required')}
                  onChange={(e) => patch(r, { isRequired: e.target.checked })}
                />
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.hasExpiry}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.expiry')}
                  onChange={(e) => patch(r, { hasExpiry: e.target.checked })}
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
                  onChange={(e) => patch(r, { sortOrder: e.target.value })}
                />
                {problem(`${r.key}.sortOrder`)}
              </td>
              <td>
                <input
                  type="checkbox"
                  checked={r.isActive}
                  disabled={!canSave}
                  aria-label={t('purch.perfcfg.col.active')}
                  onChange={(e) => patch(r, { isActive: e.target.checked })}
                />
              </td>
              <td className="num">{r.usedCount}</td>
              <td>
                {canSave && !r.key.startsWith(SAVED_KEY) && (
                  <button type="button" className="btn small" onClick={() => set({ [r.key]: undefined })}>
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
              const added = newCriterion(rows, seq);
              set({ [added.key]: fieldsOf(added) });
              setSeq(seq + 1);
            }}
          >
            {t('purch.perfcfg.addCriterion')}
          </button>
          <span className="spacer" />
          <button type="button" className="btn" disabled={!isDirty || busy} onClick={cancel}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!isDirty || busy || Object.keys(errors).length > 0} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
