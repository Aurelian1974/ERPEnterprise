import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { problemMessage } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { formatDate } from '../format/date';
import { t, type TextKey } from '../i18n';
import { amountText, fixedAssetApi, fixedAssetKeys, parseAmount, useAssetThresholds, useFixedAssetSettings, type FixedAssetSettings } from './fixedAssetsApi';
import { AnalyticAllocationSection } from './AnalyticAllocationSection';
import { handoverApi, handoverKeys, useMinimumWages } from './handoverApi';
import { money } from './DocumentParts';

/** Documentele care pot trece prin „De aprobat” (M1 3.11 RequireApprovalKinds), in ordinea ecranului. */
export const APPROVAL_KINDS = ['INTAKE', 'DISPOSAL', 'REVALUATION', 'IMPAIRMENT', 'RESTRUCTURE', 'TRANSFER', 'CONSERVATION', 'INUSE'] as const;

type ToggleKey =
  | 'ifrsBookEnabled'
  | 'autoCommissionOnIntake'
  | 'depreciationByCostCenter'
  | 'conservationSuspendsBook'
  | 'conservationSuspendsTax'
  | 'autoInUseFromStockIssue'
  | 'inUseIndividualNumbers'
  | 'countRequiresScan'
  | 'capitalizeBorrowingCostsInBook'
  | 'custodyAccountAnalytics'
  | 'inUsePersonAnalytics'
  | 'openingRequiresBalance'
  | 'contributionReserveTaxable';
type ChoiceKey =
  | 'intakeFromInvoiceMode'
  | 'depreciationPostingDetail'
  | 'revaluationMethod'
  | 'revaluationSurplusTransfer'
  | 'belowThresholdPolicy'
  | 'inUseTracking'
  | 'componentDefault'
  | 'placementAccountAnalytics';

/** Lista de aprobari („DISPOSAL,REVALUATION”) ca multime, si inapoi in ordinea fixa. */
export const approvalSet = (text: string) =>
  new Set(
    text
      .split(',')
      .map((k) => k.trim())
      .filter((k) => k !== ''),
  );
export const approvalText = (kinds: ReadonlySet<string>) => APPROVAL_KINDS.filter((k) => kinds.has(k)).join(',');

/** Configurare › Mijloace fixe (02.15 M1 3.11, 3.4; macheta m1-05): setarile firmei pe sectiuni si pragul de capitalizare cu istoricul. */
export function FixedAssetSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useFixedAssetSettings();
  const canSave = user.permissions.includes('FixedAssets.Configuration.Manage');
  if (settings.data === undefined) {
    return settings.isError ? (
      <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <>
      <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={canSave} />
      <ThresholdsSection canSave={canSave} />
      <MinimumWagesSection canSave={canSave} />
      {(settings.data.placementAccountAnalytics > 0 || settings.data.custodyAccountAnalytics) && <AnalyticAllocationSection canSave={canSave} />}
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: FixedAssetSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState<FixedAssetSettings>(initial);
  const [runDay, setRunDay] = useState(String(initial.depreciationRunDay));
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const approvals = useMemo(() => approvalSet(draft.requireApprovalKinds), [draft.requireApprovalKinds]);
  const day = /^\d{1,2}$/.test(runDay) ? Number(runDay) : Number.NaN;
  const dayInvalid = !(day >= 0 && day <= 28);
  const dirty = JSON.stringify(draft) !== JSON.stringify(initial) || runDay !== String(initial.depreciationRunDay);
  useUnsavedChanges(dirty);
  const set = (patch: Partial<FixedAssetSettings>) => setDraft({ ...draft, ...patch });

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      // Textul gol se trimite gol (sters pe server); null ar insemna „neschimbat”.
      await fixedAssetApi.saveSettings({
        ...draft,
        depreciationRunDay: day,
        revaluationPolicyText: draft.revaluationPolicyText ?? '',
        labelLinkBaseUrl: draft.labelLinkBaseUrl ?? '',
      });
      // Activarea IFRS se fixeaza pe server (IfrsEnabledAt): citirea noua aduce data si versiunea; datele vechi raman pe ecran pana atunci (UI-12).
      await queryClient.invalidateQueries({ queryKey: fixedAssetKeys.settings });
      notify(t('fa.cfg.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  const toggle = (label: TextKey, help: TextKey, key: ToggleKey, disabled = false) => (
    <label className="check setting-row">
      <input type="checkbox" checked={draft[key]} disabled={!canSave || disabled} onChange={(e) => set({ [key]: e.target.checked })} />
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
    </label>
  );
  const choice = (label: TextKey, help: TextKey, key: ChoiceKey, options: readonly (readonly [number, TextKey])[]) => (
    <label className="setting-row">
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {options.map(([v, text]) => (
          <option key={v} value={v}>
            {t(text)}
          </option>
        ))}
      </select>
    </label>
  );
  const flipApproval = (kind: string, on: boolean) => {
    const next = new Set(approvals);
    if (on) {
      next.add(kind);
    } else {
      next.delete(kind);
    }
    set({ requireApprovalKinds: approvalText(next) });
  };

  return (
    <section className="card fa-settings">
      <h2>{t('fa.cfg.title')}</h2>
      <p className="muted small">{t('fa.cfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('fa.cfg.books')}</legend>
          {/* IFRS se activeaza o singura data: dupa activare ramane bifat (decizia 6, M1 3.11). */}
          {toggle('fa.cfg.ifrs', 'fa.cfg.ifrsHelp', 'ifrsBookEnabled', initial.ifrsEnabledAt != null)}
          {initial.ifrsEnabledAt == null && draft.ifrsBookEnabled && <p className="banner warn small">{t('fa.cfg.ifrsCopyWarn')}</p>}
          {initial.ifrsEnabledAt != null && (
            <p className="muted small">{t('fa.cfg.ifrsSince', { date: formatDate(new Date(`${initial.ifrsEnabledAt}T12:00:00`)) })}</p>
          )}
          {toggle('fa.cfg.interestInBook', 'fa.cfg.interestInBookHelp', 'capitalizeBorrowingCostsInBook')}
          <h3 className="sec-h">{t('fa.cfg.intake')}</h3>
          {choice('fa.cfg.intakeMode', 'fa.cfg.intakeModeHelp', 'intakeFromInvoiceMode', [
            [1, 'fa.cfg.intakeMode.1'],
            [2, 'fa.cfg.intakeMode.2'],
            [3, 'fa.cfg.intakeMode.3'],
          ])}
          {toggle('fa.cfg.autoCommission', 'fa.cfg.autoCommissionHelp', 'autoCommissionOnIntake')}
          {toggle('fa.cfg.openingBalance', 'fa.cfg.openingBalanceHelp', 'openingRequiresBalance')}
          {choice('fa.cfg.componentDefault', 'fa.cfg.componentDefaultHelp', 'componentDefault', [
            [0, 'fa.component.0'],
            [1, 'fa.component.1'],
            [2, 'fa.component.2'],
          ])}
          <h3 className="sec-h">{t('fa.cfg.depreciation')}</h3>
          <label className="setting-row">
            <span>
              <strong>{t('fa.cfg.runDay')}</strong>
              <span className="muted small block">{t('fa.cfg.runDayHelp')}</span>
            </span>
            <input
              className="cell-input num"
              inputMode="numeric"
              value={runDay}
              disabled={!canSave}
              aria-invalid={dayInvalid}
              onChange={(e) => setRunDay(e.target.value)}
            />
            {dayInvalid && (
              <span className="field-error" role="alert">
                {t('fa.cfg.runDayInvalid')}
              </span>
            )}
          </label>
          {toggle('fa.cfg.byCostCenter', 'fa.cfg.byCostCenterHelp', 'depreciationByCostCenter')}
          {choice('fa.cfg.postingDetail', 'fa.cfg.postingDetailHelp', 'depreciationPostingDetail', [
            [1, 'fa.cfg.postingDetail.1'],
            [2, 'fa.cfg.postingDetail.2'],
          ])}
          <h3 className="sec-h">{t('fa.cfg.analytics')}</h3>
          {choice('fa.cfg.placementAnalytics', 'fa.cfg.placementAnalyticsHelp', 'placementAccountAnalytics', [
            [0, 'fa.cfg.placementAnalytics.0'],
            [1, 'fa.cfg.placementAnalytics.1'],
            [2, 'fa.cfg.placementAnalytics.2'],
          ])}
          {toggle('fa.cfg.custodyAnalytics', 'fa.cfg.custodyAnalyticsHelp', 'custodyAccountAnalytics')}
        </fieldset>
        <fieldset>
          <legend>{t('fa.cfg.conservation')}</legend>
          {toggle('fa.cfg.suspendsTax', 'fa.cfg.suspendsTaxHelp', 'conservationSuspendsTax')}
          {toggle('fa.cfg.suspendsBook', 'fa.cfg.suspendsBookHelp', 'conservationSuspendsBook')}
          {choice('fa.cfg.revaluationMethod', 'fa.cfg.revaluationMethodHelp', 'revaluationMethod', [
            [1, 'fa.cfg.revaluationMethod.1'],
            [2, 'fa.cfg.revaluationMethod.2'],
          ])}
          {choice('fa.cfg.surplus', 'fa.cfg.surplusHelp', 'revaluationSurplusTransfer', [
            [1, 'fa.cfg.surplus.1'],
            [2, 'fa.cfg.surplus.2'],
          ])}
          {toggle('fa.cfg.contributionReserve', 'fa.cfg.contributionReserveHelp', 'contributionReserveTaxable')}
          <label className="setting-row block">
            <span>
              <strong>{t('fa.cfg.policyText')}</strong>
              <span className="muted small block">{t('fa.cfg.policyTextHelp')}</span>
            </span>
            <textarea
              className="cell-input"
              rows={3}
              maxLength={2000}
              value={draft.revaluationPolicyText ?? ''}
              disabled={!canSave}
              onChange={(e) => set({ revaluationPolicyText: e.target.value === '' ? null : e.target.value })}
            />
          </label>
          <label className="setting-row block">
            <span>
              <strong>{t('fa.cfg.labelLink')}</strong>
              <span className="muted small block">{t('fa.cfg.labelLinkHelp')}</span>
            </span>
            <input
              className="cell-input"
              type="url"
              maxLength={300}
              value={draft.labelLinkBaseUrl ?? ''}
              disabled={!canSave}
              placeholder="https://"
              onChange={(e) => set({ labelLinkBaseUrl: e.target.value === '' ? null : e.target.value })}
            />
          </label>
          <h3 className="sec-h">{t('fa.cfg.inventoryObjects')}</h3>
          {choice('fa.cfg.belowThreshold', 'fa.cfg.belowThresholdHelp', 'belowThresholdPolicy', [
            [1, 'fa.cfg.belowThreshold.1'],
            [2, 'fa.cfg.belowThreshold.2'],
            [3, 'fa.cfg.belowThreshold.3'],
          ])}
          {choice('fa.cfg.inUseTracking', 'fa.cfg.inUseTrackingHelp', 'inUseTracking', [
            [1, 'fa.cfg.inUseTracking.1'],
            [0, 'fa.cfg.inUseTracking.0'],
          ])}
          {draft.inUseTracking === 0 && (
            <div className="banner warn" role="alert">
              {t('fa.cfg.inUseTrackingWarning')}
            </div>
          )}
          {toggle('fa.cfg.autoInUse', 'fa.cfg.autoInUseHelp', 'autoInUseFromStockIssue')}
          {toggle('fa.cfg.individualNumbers', 'fa.cfg.individualNumbersHelp', 'inUseIndividualNumbers')}
          {toggle('fa.cfg.inUsePersonAnalytics', 'fa.cfg.inUsePersonAnalyticsHelp', 'inUsePersonAnalytics')}
          {toggle('fa.cfg.countScan', 'fa.cfg.countScanHelp', 'countRequiresScan')}
        </fieldset>
      </div>
      <fieldset>
        <legend>{t('fa.cfg.approvals')}</legend>
        <p className="muted small">{t('fa.cfg.approvalsHelp')}</p>
        <div className="check-grid">
          {APPROVAL_KINDS.map((kind) => (
            <label key={kind} className="check inline">
              <input type="checkbox" checked={approvals.has(kind)} disabled={!canSave} onChange={(e) => flipApproval(kind, e.target.checked)} />
              {t(`fa.approval.${kind}` as TextKey)}
            </label>
          ))}
        </div>
      </fieldset>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button
            type="button"
            className="btn"
            disabled={!dirty || saving}
            onClick={() => {
              setDraft(initial);
              setRunDay(String(initial.depreciationRunDay));
            }}
          >
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || dayInvalid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

/** Pragul de capitalizare (M1 3.4): istoric pe date, un rand nou la schimbarea legii; randurile existente nu se modifica. */
/** Salariul minim brut pe tara, versionat (plan 5.3, punctul 1, D1): plafonul retinerii din salariu cu acordul angajatului la predarea la plecare. */
function MinimumWagesSection({ canSave }: { readonly canSave: boolean }) {
  const wages = useMinimumWages();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [validFrom, setValidFrom] = useState('');
  const [amount, setAmount] = useState('');
  const [reference, setReference] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const value = parseAmount(amount);
  const invalid = validFrom === '' || value === undefined || value <= 0 || reference.trim() === '';
  const add = async () => {
    setError(undefined);
    setSaving(true);
    try {
      await handoverApi.addWage(validFrom, value ?? 0, reference);
      await queryClient.invalidateQueries({ queryKey: handoverKeys.wages });
      setValidFrom('');
      setAmount('');
      setReference('');
      notify(t('fa.cfg.wageAdded'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };
  return (
    <section className="card">
      <h2>{t('fa.cfg.wages')}</h2>
      <p className="muted small">{t('fa.cfg.wagesHelp')}</p>
      {wages.isError && <LoadError message={wages.error.message} onRetry={() => void wages.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.threshold.validFrom')}</th>
            <th scope="col" className="num">
              {t('fa.threshold.amount')}
            </th>
            <th scope="col">{t('fa.threshold.reference')}</th>
          </tr>
        </thead>
        <tbody>
          {(wages.data ?? []).map((r) => (
            <tr key={r.id}>
              <td>{formatDate(new Date(`${r.validFrom}T12:00:00`))}</td>
              <td className="num">{money(r.amount)}</td>
              <td>{r.legalReference}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {canSave && (
        <div className="form-grid">
          <label>
            {t('fa.threshold.validFrom')}
            <DateInput value={validFrom} onChange={setValidFrom} aria-label={t('fa.threshold.validFrom')} />
          </label>
          <label>
            {t('fa.threshold.amount')}
            <input className="cell-input num" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
          </label>
          <label>
            {t('fa.threshold.reference')}
            <input className="cell-input" maxLength={200} value={reference} onChange={(e) => setReference(e.target.value)} />
          </label>
          <button type="button" className="btn" disabled={saving || invalid} onClick={() => void add()}>
            {t('fa.cfg.wageAdd')}
          </button>
        </div>
      )}
      <ErrorBanner message={error} />
    </section>
  );
}

function ThresholdsSection({ canSave }: { readonly canSave: boolean }) {
  const thresholds = useAssetThresholds();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [validFrom, setValidFrom] = useState('');
  const [amount, setAmount] = useState('');
  const [reference, setReference] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const value = parseAmount(amount);
  const errors = {
    validFrom: validFrom === '' ? t('fa.threshold.dateRequired') : undefined,
    amount: value === undefined || value <= 0 ? t('fa.threshold.amountInvalid') : undefined,
    reference: reference.trim() === '' ? t('fa.threshold.referenceRequired') : undefined,
  };
  const invalid = Object.values(errors).some((e) => e !== undefined);
  const touched = validFrom !== '' || amount !== '' || reference !== '';

  const add = async () => {
    setError(undefined);
    setSaving(true);
    try {
      await fixedAssetApi.addThreshold({ validFrom, amount: value ?? 0, legalReference: reference.trim() });
      await queryClient.invalidateQueries({ queryKey: fixedAssetKeys.thresholds });
      setValidFrom('');
      setAmount('');
      setReference('');
      notify(t('fa.threshold.added'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  const rows = thresholds.data ?? [];
  return (
    <section className="card">
      <h2>{t('fa.threshold.title')}</h2>
      <p className="muted small">{t('fa.threshold.subtitle')}</p>
      {thresholds.isError && <LoadError message={thresholds.error.message} onRetry={() => void thresholds.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.threshold.validFrom')}</th>
            <th scope="col" className="num">
              {t('fa.threshold.amount')}
            </th>
            <th scope="col">{t('fa.threshold.reference')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={r.id}>
              <td>
                {formatDate(new Date(`${r.validFrom}T12:00:00`))}
                {i === 0 && <span className="pill ok">{t('fa.threshold.current')}</span>}
              </td>
              <td className="num">{amountText(r.amount)}</td>
              <td>{r.legalReference}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {canSave && (
        <div className="toolbar wrap">
          <label className="stacked">
            {t('fa.threshold.validFrom')}
            <DateInput value={validFrom} onChange={setValidFrom} invalid={touched && errors.validFrom !== undefined} aria-label={t('fa.threshold.validFrom')} />
          </label>
          <label className="stacked">
            {t('fa.threshold.amount')}
            <input
              className="cell-input num"
              inputMode="decimal"
              value={amount}
              aria-invalid={touched && errors.amount !== undefined}
              onChange={(e) => setAmount(e.target.value)}
            />
          </label>
          <label className="stacked grow">
            {t('fa.threshold.reference')}
            <input
              className="cell-input"
              value={reference}
              maxLength={200}
              aria-invalid={touched && errors.reference !== undefined}
              onChange={(e) => setReference(e.target.value)}
            />
          </label>
          <button type="button" className="btn primary" disabled={!touched || invalid || saving} onClick={() => void add()}>
            {t('fa.threshold.add')}
          </button>
        </div>
      )}
      {touched && invalid && (
        <p className="field-error" role="alert">
          {Object.values(errors).find((e) => e !== undefined)}
        </p>
      )}
      <ErrorBanner message={error} />
    </section>
  );
}
