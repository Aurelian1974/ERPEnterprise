import { useMemo, useState } from 'react';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { useRunner } from './DocumentParts';
import { invoicesApi, useInvoicingSettings, validSendTimes, validTime, type InvoicingSettings, type SaveInvoicingSettings } from './invoicesApi';
import { errorText, numberText, parseNumber } from './salesApi';

type Toggle = 'massInvoicingAutoValidate' | 'emailOnValidation' | 'eInvoiceForeignPartners' | 'eInvoiceAttachPdf' | 'cashPaymentLimitCheck';
type Choice = 'massInvoicingMode' | 'eInvoiceSendMode' | 'uninvoicedVatAtMonthEnd';
const CHOICES: Record<Choice, readonly number[]> = { massInvoicingMode: [0, 1], eInvoiceSendMode: [1, 2], uninvoicedVatAtMonthEnd: [1, 2] };

/** Configurare › Vanzari › Facturare (v5-09): setarile V5 §3.10. */
export function InvoicingSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useInvoicingSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  if (settings.data === undefined) {
    return settings.isError ? <LoadError message={errorText(settings.error)} onRetry={() => void settings.refetch()} /> : <p className="muted" role="status">{t('app.loading')}</p>;
  }
  return <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={canSave} />;
}

interface Texts { readonly deadline: string; readonly publicTerm: string; readonly cashLimit: string }

/** Erorile formularului: ora „HH:mm”, orele de trimitere la modul cu ore fixe, termenul 1–30 zile, termenul autoritatilor 0–365, plafonul nenegativ. */
export function settingsErrors(d: SaveInvoicingSettings, x: Texts) {
  const deadline = Number(x.deadline);
  const term = Number(x.publicTerm);
  const cash = parseNumber(x.cashLimit);
  return {
    time: !validTime(d.massInvoicingTime),
    sendTimes: d.eInvoiceSendMode === 2 && !validSendTimes(d.eInvoiceSendTimes ?? ''),
    deadline: !Number.isInteger(deadline) || deadline < 1 || deadline > 30,
    publicTerm: !Number.isInteger(term) || term < 0 || term > 365,
    cashLimit: Number.isNaN(cash) || cash < 0,
  };
}

function SettingsForm({ initial, canSave }: { readonly initial: InvoicingSettings; readonly canSave: boolean }) {
  const baseline = useMemo<SaveInvoicingSettings>(() => ({ ...initial }), [initial]);
  const baseTexts = useMemo<Texts>(() => ({ deadline: String(initial.eInvoiceSendDeadlineDays), publicTerm: String(initial.publicAuthorityMaxTermDays),
    cashLimit: numberText(initial.cashPaymentLimitAmount) }), [initial]);
  const [draft, setDraft] = useState(baseline);
  const [texts, setTexts] = useState(baseTexts);
  const { busy, error, run } = useRunner();
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline) || JSON.stringify(texts) !== JSON.stringify(baseTexts);
  const { markClean } = useUnsavedChanges(dirty);
  const errors = settingsErrors(draft, texts);
  const invalid = Object.values(errors).some(Boolean);
  const set = (patch: Partial<SaveInvoicingSettings>) => setDraft({ ...draft, ...patch });

  const head = (key: string) => <span><strong>{t(`sales.icfg.${key}` as TextKey)}</strong><span className="muted small block">{t(`sales.icfg.${key}Help` as TextKey)}</span></span>;
  const choice = (key: Choice) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {CHOICES[key].map((v) => <option key={v} value={v}>{t(`sales.icfg.${key}.${v}` as TextKey)}</option>)}
      </select>
    </label>
  );
  const toggle = (key: Toggle) => (
    <label className="check setting-row"><input type="checkbox" checked={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: e.target.checked })} />{head(key)}</label>
  );
  const text = (key: keyof Texts, label: string, bad: boolean) => (
    <label className="setting-row">
      {head(label)}
      <input className="cell-input num" inputMode="decimal" value={texts[key]} disabled={!canSave} aria-label={t(`sales.icfg.${label}` as TextKey)}
        onChange={(e) => setTexts({ ...texts, [key]: e.target.value })} />
      {bad && <span className="field-error" role="alert">{t('sales.cfg.invalidNumber')}</span>}
    </label>
  );

  return (
    <section className="card purchase-settings sales-panel">
      <h2>{t('sales.icfg.title')}</h2>
      <p className="muted small">{t('sales.icfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('sales.icfg.mass')}</legend>
          {choice('massInvoicingMode')}
          <label className="setting-row">
            {head('massInvoicingTime')}
            <input className="cell-input" value={draft.massInvoicingTime} maxLength={5} disabled={!canSave} aria-label={t('sales.icfg.massInvoicingTime')}
              onChange={(e) => set({ massInvoicingTime: e.target.value })} />
            {errors.time && <span className="field-error" role="alert">{t('sales.icfg.err.time')}</span>}
          </label>
          {toggle('massInvoicingAutoValidate')}
          {toggle('emailOnValidation')}
          {choice('uninvoicedVatAtMonthEnd')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.icfg.einvoice')}</legend>
          {choice('eInvoiceSendMode')}
          {draft.eInvoiceSendMode === 2 && (
            <label className="setting-row">
              {head('eInvoiceSendTimes')}
              <input className="cell-input" value={draft.eInvoiceSendTimes ?? ''} maxLength={50} disabled={!canSave} aria-label={t('sales.icfg.eInvoiceSendTimes')}
                onChange={(e) => set({ eInvoiceSendTimes: e.target.value.trim() === '' ? null : e.target.value })} />
              {errors.sendTimes && <span className="field-error" role="alert">{t('sales.icfg.err.sendTimes')}</span>}
            </label>
          )}
          {text('deadline', 'eInvoiceSendDeadlineDays', errors.deadline)}
          {toggle('eInvoiceForeignPartners')}
          {toggle('eInvoiceAttachPdf')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.icfg.limits')}</legend>
          {text('publicTerm', 'publicAuthorityMaxTermDays', errors.publicTerm)}
          {toggle('cashPaymentLimitCheck')}
          {text('cashLimit', 'cashPaymentLimitAmount', errors.cashLimit)}
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={busy || !dirty} onClick={() => { setDraft(baseline); setTexts(baseTexts); }}>{t('common.cancel')}</button>
          <button type="button" className="btn primary" disabled={busy || !dirty || invalid}
            onClick={() => void run(() => invoicesApi.saveSettings({
              ...draft, massInvoicingTime: draft.massInvoicingTime.trim(), eInvoiceSendDeadlineDays: Number(texts.deadline),
              publicAuthorityMaxTermDays: Number(texts.publicTerm), cashPaymentLimitAmount: parseNumber(texts.cashLimit),
            }), t('common.saved'), markClean)}>{t('common.save')}</button>
        </div>
      )}
    </section>
  );
}
