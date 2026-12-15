import { decimalOf } from '../format/money';
import { useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { discountKeys, discountsApi, usePriceSettings, type PriceSettings } from './discountsApi';
import { useRunner } from './DocumentParts';
import { errorText, numberText, parseNumber } from './salesApi';

const loading = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

/** Procentul unei setări: între minim (0 pentru discount, -100 pentru marjă) și 100. */
export const pctInvalid = (text: string, min = 0) => {
  const value = parseNumber(text);
  return text.trim() === '' || Number.isNaN(value) || value < min || value > 100;
};

/** Configurare › Vânzări › Prețuri și discounturi (v2-09): setările V2 §3.14 și nivelurile de aprobare ale excepțiilor de preț (§3.10). */
export function PriceSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = usePriceSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  return (
    <>
      {settings.data === undefined ? loading(settings) : <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={canSave} />}
      <LevelsCard />
    </>
  );
}

type Choice = 'priceDateBasis' | 'lineDiscountCombination' | 'defaultDiscountPresentation' | 'belowMarginAction' | 'belowCostAction';
type Flag = 'promotionsExclusive' | 'requireOverrideReason' | 'rebateAccrualEnabled';
const choices: Record<Choice, readonly number[]> = {
  priceDateBasis: [1, 2],
  lineDiscountCombination: [1, 2],
  defaultDiscountPresentation: [1, 2, 3],
  belowMarginAction: [1, 2, 3],
  belowCostAction: [2, 3],
};

function SettingsForm({ initial, canSave }: { readonly initial: PriceSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const baseline = useMemo(() => ({ ...initial }), [initial]);
  const baseTexts = useMemo(() => ({ maxTotal: numberText(initial.maxTotalDiscountPct), minMargin: numberText(initial.minMarginPct) }), [initial]);
  const [draft, setDraft] = useState(baseline);
  const [texts, setTexts] = useState(baseTexts);
  const { busy, error, run } = useRunner();
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline) || JSON.stringify(texts) !== JSON.stringify(baseTexts);
  const { markClean } = useUnsavedChanges(dirty);
  const errors = { maxTotal: pctInvalid(texts.maxTotal), minMargin: pctInvalid(texts.minMargin, -100) };
  const head = (key: string) => (
    <span>
      <strong>{t(`sales.pcfg.${key}` as TextKey)}</strong>
      <span className="muted small block">{t(`sales.pcfg.${key}Help` as TextKey)}</span>
    </span>
  );
  const choice = (key: Choice) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => setDraft({ ...draft, [key]: Number(e.target.value) })}>
        {choices[key].map((v) => (
          <option key={v} value={v}>
            {t(`sales.pcfg.${key}.${v}` as TextKey)}
          </option>
        ))}
      </select>
    </label>
  );
  const flag = (key: Flag) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key] ? '1' : '0'} disabled={!canSave} onChange={(e) => setDraft({ ...draft, [key]: e.target.value === '1' })}>
        <option value="1">{t('common.yes')}</option>
        <option value="0">{t('common.no')}</option>
      </select>
    </label>
  );
  const pct = (key: 'maxTotal' | 'minMargin', label: string) => (
    <label className="setting-row">
      {head(label)}
      <span>
        <input
          className="cell-input num"
          inputMode="decimal"
          value={texts[key]}
          disabled={!canSave}
          aria-invalid={errors[key]}
          onChange={(e) => setTexts({ ...texts, [key]: e.target.value })}
        />
        {errors[key] && (
          <span className="field-error" role="alert">
            {t('sales.pcfg.err.pct')}
          </span>
        )}
      </span>
    </label>
  );
  return (
    <section className="card">
      <h2>{t('sales.pcfg.title')}</h2>
      <p className="muted small">{t('sales.pcfg.subtitle')}</p>
      {choice('priceDateBasis')}
      {choice('lineDiscountCombination')}
      {flag('promotionsExclusive')}
      {choice('defaultDiscountPresentation')}
      {pct('maxTotal', 'maxTotalDiscountPct')}
      {pct('minMargin', 'minMarginPct')}
      {choice('belowMarginAction')}
      {choice('belowCostAction')}
      {flag('requireOverrideReason')}
      {flag('rebateAccrualEnabled')}
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button
            type="button"
            className="btn"
            disabled={busy || !dirty}
            onClick={() => {
              setDraft(baseline);
              setTexts(baseTexts);
            }}
          >
            {t('common.cancel')}
          </button>
          <button
            type="button"
            className="btn primary"
            disabled={busy || !dirty || errors.maxTotal || errors.minMargin}
            onClick={() =>
              void run(
                async () => {
                  const saved = await discountsApi.saveSettings({
                    ...draft,
                    maxTotalDiscountPct: decimalOf(parseNumber(texts.maxTotal)),
                    minMarginPct: decimalOf(parseNumber(texts.minMargin)),
                  });
                  await queryClient.invalidateQueries({ queryKey: discountKeys.all });
                  return saved;
                },
                t('common.saved'),
                markClean,
              )
            }
          >
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

function LevelsCard() {
  const rules = useQuery({
    queryKey: [...discountKeys.all, 'price-levels'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/approval-rules', { params: { query: { kind: 1 } }, signal })),
  });
  const rows = [...(rules.data ?? [])].filter((r) => r.isActive).sort((a, b) => a.level - b.level || a.roleName.localeCompare(b.roleName, 'ro'));
  const pctOf = (v: number | string | null) => (v == null ? '—' : `${numberText(v)} %`);
  return (
    <section className="card">
      <h2>{t('sales.pcfg.levels')}</h2>
      {rules.data === undefined ? (
        loading(rules)
      ) : rows.length === 0 ? (
        <p className="muted">{t('sales.pcfg.levelsNone')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" className="num">
                {t('sales.rcfg.approval.level')}
              </th>
              <th scope="col">{t('sales.rcfg.approval.role')}</th>
              <th scope="col" className="num">
                {t('sales.pcfg.level.manual')}
              </th>
              <th scope="col" className="num">
                {t('sales.pcfg.level.total')}
              </th>
              <th scope="col" className="num">
                {t('sales.pcfg.level.margin')}
              </th>
              <th scope="col">{t('sales.pcfg.level.belowCost')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="num">{r.level}</td>
                <td>{r.roleName}</td>
                <td className="num">{pctOf(r.maxManualDiscountPct)}</td>
                <td className="num">{pctOf(r.maxTotalDiscountPct)}</td>
                <td className="num">{pctOf(r.minMarginPct)}</td>
                <td>{r.allowBelowCost === true ? t('common.yes') : t('common.no')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.pcfg.levelsHelp')}</p>
    </section>
  );
}
