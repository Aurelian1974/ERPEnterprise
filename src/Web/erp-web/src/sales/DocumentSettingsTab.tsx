import { decimalOf, decimalOrNull } from '../format/money';
import { useState } from 'react';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { t, type TextKey } from '../i18n';
import { useRoleMatrix } from '../roles/roleApi';
import { useRunner } from './DocumentParts';
import {
  docsApi,
  useApprovalRules,
  useDocumentSettings,
  type ApprovalRule,
  type DocumentSettings,
  type SaveApprovalRule,
  type SaveDocumentSettings,
} from './documentsApi';
import { errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

type NumberKey =
  | 'quoteMaxValidityDays'
  | 'quoteFollowUpDays'
  | 'quoteExpiryReminderDays'
  | 'reservationHorizonDays'
  | 'promiseHorizonDays'
  | 'pickLeadDays'
  | 'reapprovalTolerancePct'
  | 'newCustomerAdvancePct'
  | 'proformaDueDays'
  | 'importPriceTolerancePct';
type ToggleKey = 'quoteSendOnApproval' | 'orderValueApproval' | 'autoProformaOnAdvance' | 'importAutoConfirm';
type ChoiceKey = 'promiseMode' | 'duplicateCustomerRefAction' | 'orderConfirmationSendMode';
type Draft = Record<NumberKey, string> & Record<ToggleKey, boolean> & Record<ChoiceKey, number>;

const NUMBERS: readonly NumberKey[] = [
  'quoteMaxValidityDays',
  'quoteFollowUpDays',
  'quoteExpiryReminderDays',
  'reservationHorizonDays',
  'promiseHorizonDays',
  'pickLeadDays',
  'reapprovalTolerancePct',
  'newCustomerAdvancePct',
  'proformaDueDays',
  'importPriceTolerancePct',
];
const PERCENTS = new Set<NumberKey>(['reapprovalTolerancePct', 'newCustomerAdvancePct', 'importPriceTolerancePct']);

export const draftOfDocumentSettings = (s: DocumentSettings): Draft => ({
  ...(Object.fromEntries(NUMBERS.map((k) => [k, numberText(s[k])])) as Record<NumberKey, string>),
  quoteSendOnApproval: s.quoteSendOnApproval,
  orderValueApproval: s.orderValueApproval,
  autoProformaOnAdvance: s.autoProformaOnAdvance,
  importAutoConfirm: s.importAutoConfirm,
  promiseMode: s.promiseMode,
  duplicateCustomerRefAction: s.duplicateCustomerRefAction,
  orderConfirmationSendMode: s.orderConfirmationSendMode,
});

/** Zilele sunt intregi nenegative (valabilitatea maxima cel putin 1); procentele intre 0 si 100. */
export function documentSettingsErrors(d: Draft): Partial<Record<NumberKey, true>> {
  const errors: Partial<Record<NumberKey, true>> = {};
  for (const k of NUMBERS) {
    const v = parseNumber(d[k]);
    const ok = PERCENTS.has(k) ? !Number.isNaN(v) && v >= 0 && v <= 100 : Number.isInteger(v) && v >= (k === 'quoteMaxValidityDays' ? 1 : 0) && v <= 3650;
    if (!ok) errors[k] = true;
  }
  return errors;
}

const toSave = (d: Draft, s: DocumentSettings, rowVersion: string): SaveDocumentSettings => ({
  ...s,
  ...d,
  ...(Object.fromEntries(NUMBERS.map((k) => [k, PERCENTS.has(k) ? decimalOf(parseNumber(d[k])) : parseNumber(d[k])])) as Pick<SaveDocumentSettings, NumberKey>),
  rowVersion,
});

/** Configurare › Vanzari › Oferte si comenzi (v3-12): setarile V3 §3.12 si regulile de aprobare pe valoare. */
export function DocumentSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useDocumentSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  if (settings.data === undefined) {
    return settings.isError ? (
      <LoadError message={errorText(settings.error)} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <>
      <SettingsForm initial={settings.data} canSave={canSave} />
      <RulesCard canSave={canSave} />
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: DocumentSettings; readonly canSave: boolean }) {
  // Cardul ramane pe ecran cand se salveaza sau se deschide o regula de sub el, deci numai plecarea de pe ecran intreaba de el.
  const { draft, isDirty, set, version, saved, reset } = useMergedDraft(draftOfDocumentSettings(initial), initial.rowVersion, 'page');
  const { busy, error, run } = useRunner();
  const errors = documentSettingsErrors(draft);
  const save = () =>
    run(async () => {
      const answer = await docsApi.saveSettings(toSave(draft, initial, version ?? initial.rowVersion));
      saved(draft, answer.rowVersion);
      return answer;
    }, t('common.saved'));

  const head = (key: string) => (
    <span>
      <strong>{t(`sales.dcfg.${key}` as TextKey)}</strong>
      <span className="muted small block">{t(`sales.dcfg.${key}Help` as TextKey)}</span>
    </span>
  );
  const number = (key: NumberKey) => (
    <label className="setting-row">
      {head(key)}
      <span className="with-unit">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={draft[key]}
          disabled={!canSave}
          aria-invalid={errors[key] === true}
          onChange={(e) => set({ [key]: e.target.value })}
        />
        <span className="muted">{PERCENTS.has(key) ? '%' : t('sales.unit.days')}</span>
      </span>
      {errors[key] === true && (
        <span className="field-error" role="alert">
          {t('sales.cfg.invalidNumber')}
        </span>
      )}
    </label>
  );
  const toggle = (key: ToggleKey) => (
    <label className="check setting-row">
      <input type="checkbox" checked={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: e.target.checked })} />
      {head(key)}
    </label>
  );
  const choice = (key: ChoiceKey) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {[1, 2].map((v) => (
          <option key={v} value={v}>
            {t(`sales.dcfg.${key}.${v}` as TextKey)}
          </option>
        ))}
      </select>
    </label>
  );

  return (
    <section className="card purchase-settings sales-panel">
      <h2>{t('sales.dcfg.title')}</h2>
      <p className="muted small">{t('sales.dcfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('sales.dcfg.quotes')}</legend>
          {number('quoteMaxValidityDays')}
          {toggle('quoteSendOnApproval')}
          {number('quoteFollowUpDays')}
          {number('quoteExpiryReminderDays')}
          <h3 className="sec-h">{t('sales.dcfg.promise')}</h3>
          {number('reservationHorizonDays')}
          {number('promiseHorizonDays')}
          {number('pickLeadDays')}
          {choice('promiseMode')}
          {choice('duplicateCustomerRefAction')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.dcfg.approval')}</legend>
          {toggle('orderValueApproval')}
          {number('reapprovalTolerancePct')}
          {choice('orderConfirmationSendMode')}
          <h3 className="sec-h">{t('sales.dcfg.advance')}</h3>
          {toggle('autoProformaOnAdvance')}
          {number('newCustomerAdvancePct')}
          {number('proformaDueDays')}
          <h3 className="sec-h">{t('sales.dcfg.import')}</h3>
          {toggle('importAutoConfirm')}
          {number('importPriceTolerancePct')}
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={busy || !isDirty} onClick={reset}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || !isDirty || Object.keys(errors).length > 0} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

interface RuleDraft {
  readonly value: SaveApprovalRule;
  readonly amount: string;
  readonly days: string;
}
const ruleDraft = (r: ApprovalRule | undefined): RuleDraft => ({
  value:
    r === undefined
      ? {
          id: null,
          kind: 2,
          appliesTo: 3,
          level: 1,
          roleId: 0,
          maxNetAmountRon: null,
          maxExtraPaymentDays: null,
          maxManualDiscountPct: null,
          maxTotalDiscountPct: null,
          minMarginPct: null,
          allowBelowCost: null,
          isActive: true,
          rowVersion: null,
        }
      : {
          id: r.id,
          kind: r.kind,
          appliesTo: r.appliesTo,
          level: r.level,
          roleId: r.roleId,
          maxNetAmountRon: r.maxNetAmountRon,
          maxExtraPaymentDays: r.maxExtraPaymentDays,
          maxManualDiscountPct: r.maxManualDiscountPct,
          maxTotalDiscountPct: r.maxTotalDiscountPct,
          minMarginPct: r.minMarginPct,
          allowBelowCost: r.allowBelowCost,
          isActive: r.isActive,
          rowVersion: r.rowVersion,
        },
  amount: numberText(r?.maxNetAmountRon ?? null),
  days: numberText(r?.maxExtraPaymentDays ?? null),
});

/** Regulile de aprobare pe valoare (V3 3.8): pe nivel si rol, valoarea neta maxima in lei si zilele de plata peste conditii; nivelul 0 nu cere aprobare. */
function RulesCard({ canSave }: { readonly canSave: boolean }) {
  const rules = useApprovalRules();
  const matrix = useRoleMatrix(null);
  const [edit, setEdit] = useState<RuleDraft | undefined>();
  const { busy, error, run } = useRunner();
  const guard = useDraftGuard(edit);
  /** Regula deschisa (sau inchiderea formularului) devine punctul de pornire al modificarilor. */
  const load = (next: RuleDraft | undefined) => {
    setEdit(next);
    guard.markClean();
  };
  const roles = matrix.data?.roles ?? [];
  const knownRoles =
    roles.length > 0
      ? roles.map((r) => ({ id: r.id, text: `${r.code} · ${r.name}` }))
      : [...new Map((rules.data ?? []).map((r) => [r.roleId, { id: r.roleId, text: `${r.roleCode} · ${r.roleName}` }])).values()];
  const v = edit?.value;
  const amountBad = edit !== undefined && edit.amount.trim() !== '' && !(parseNumber(edit.amount) >= 0);
  const daysBad = edit !== undefined && edit.days.trim() !== '' && !Number.isInteger(parseNumber(edit.days));
  const set = (patch: Partial<SaveApprovalRule>) => {
    if (edit !== undefined) setEdit({ ...edit, value: { ...edit.value, ...patch } });
  };
  return (
    <section className="card">
      <h2>{t('sales.dcfg.rules')}</h2>
      <p className="muted small">{t('sales.dcfg.rulesHelp')}</p>
      {rules.data === undefined ? (
        rules.isError ? (
          <LoadError message={errorText(rules.error)} onRetry={() => void rules.refetch()} />
        ) : (
          <p className="muted">{t('app.loading')}</p>
        )
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.appr.col.level')}</th>
              <th scope="col">{t('sales.dcfg.role')}</th>
              <th scope="col">{t('sales.dcfg.appliesTo')}</th>
              <th scope="col" className="num">
                {t('sales.dcfg.maxAmount')}
              </th>
              <th scope="col" className="num">
                {t('sales.dcfg.maxDays')}
              </th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rules.data.map((r) => (
              <tr key={r.id} className={r.isActive ? '' : 'muted'}>
                <td>{r.level}</td>
                <td>
                  {r.roleCode} · {r.roleName}
                </td>
                <td>{t(`sales.dcfg.appliesTo.${r.appliesTo}` as TextKey)}</td>
                <td className="num">{r.maxNetAmountRon == null ? t('sales.dcfg.unlimited') : moneyText(r.maxNetAmountRon)}</td>
                <td className="num">{r.maxExtraPaymentDays ?? '—'}</td>
                <td>
                  {canSave && (
                    <button
                      type="button"
                      className="btn ghost small"
                      onClick={() =>
                        openRecord(edit && { id: edit.value.id, rowVersion: edit.value.rowVersion }, { id: r.id, rowVersion: r.rowVersion }, () =>
                          load(ruleDraft(r)),
                        )
                      }
                    >
                      {t('sales.doc.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && v === undefined && (
        <button type="button" className="btn" onClick={() => load(ruleDraft(undefined))}>
          {t('sales.dcfg.newRule')}
        </button>
      )}
      {edit !== undefined && v !== undefined && (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('sales.appr.col.level')}
              <select className="cell-input" value={v.level} onChange={(e) => set({ level: Number(e.target.value) })}>
                {[0, 1, 2, 3].map((l) => (
                  <option key={l} value={l}>
                    {l}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.dcfg.role')} *
              <select
                className="cell-input"
                value={v.roleId === 0 ? '' : v.roleId}
                disabled={v.id !== null}
                onChange={(e) => set({ roleId: Number(e.target.value) })}
              >
                <option value="">{t('sales.dcfg.chooseRole')}</option>
                {knownRoles.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.text}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.dcfg.appliesTo')}
              <select className="cell-input" value={v.appliesTo} onChange={(e) => set({ appliesTo: Number(e.target.value) })}>
                {[1, 2, 3].map((a) => (
                  <option key={a} value={a}>
                    {t(`sales.dcfg.appliesTo.${a}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.dcfg.maxAmount')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={edit.amount}
                placeholder={t('sales.dcfg.unlimited')}
                aria-invalid={amountBad}
                onChange={(e) => setEdit({ ...edit, amount: e.target.value })}
              />
            </label>
            <label>
              {t('sales.dcfg.maxDays')}
              <input
                className="cell-input num"
                inputMode="numeric"
                value={edit.days}
                placeholder="—"
                aria-invalid={daysBad}
                onChange={(e) => setEdit({ ...edit, days: e.target.value })}
              />
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
              {t('sales.imp.active')}
            </label>
          </div>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => load(undefined)}>
              {t('common.cancel')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy || v.roleId === 0 || amountBad || daysBad}
              onClick={() =>
                void run(
                  () => docsApi.saveRule({ ...v, maxNetAmountRon: decimalOrNull(optionalNumber(edit.amount)), maxExtraPaymentDays: optionalNumber(edit.days) }),
                  t('common.saved'),
                  () => load(undefined),
                )
              }
            >
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
