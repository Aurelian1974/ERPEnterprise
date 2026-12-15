import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useWarehouses } from '../inventory/inventoryApi';
import { VariantPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import {
  draftOfSettings,
  purchasingKeys,
  savePurchaseSettings,
  settingsErrors,
  toSaveSettings,
  usePurchaseSettings,
  type PurchaseSettings,
  type SettingsDraft,
} from './purchasingApi';

type ToggleKey =
  | 'allowInvoiceWithReceipt'
  | 'orderConfirmationRequired'
  | 'blindReceipt'
  | 'receiveServicesOnReceipt'
  | 'eInvoiceAutoMatch'
  | 'eInvoiceAutoLearn'
  | 'eInvoiceAutoDraft';
type NumberKey =
  | 'receiptTolerancePct'
  | 'underDeliveryAutoClosePct'
  | 'priceVarianceTolerancePct'
  | 'priceVarianceToleranceAmount'
  | 'qtyVarianceTolerancePct'
  | 'requiresOrderAboveAmount'
  | 'orderReapprovalTolerancePct'
  | 'orderConfirmationReminderDays'
  | 'overdueReminderDays'
  | 'needReviewDays'
  | 'rfqRequiredAboveRon'
  | 'minQuotesAboveRon'
  | 'minQuotesCount'
  | 'rfqResponseDays'
  | 'approvalReminderHours'
  | 'quoteWeightPrice'
  | 'quoteWeightLeadTime'
  | 'quoteWeightPaymentTerm'
  | 'quoteWeightRating';

/** Configurare › Achizitii › Generale (02.04, A1 3.7; macheta a1-06): fluxul recepției, toleranțe, comenzi și facturi, e-Factura primite. */
export function PurchaseSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = usePurchaseSettings();
  if (settings.data === undefined) {
    return settings.isError ? (
      <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={user.permissions.includes('Purch.Settings.Manage')} />;
}

function SettingsForm({ initial, canSave }: { readonly initial: PurchaseSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const warehouses = useWarehouses('');
  const baseline = useMemo(() => draftOfSettings(initial), [initial]);
  const [draft, setDraft] = useState<SettingsDraft>(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = settingsErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty);
  const set = (patch: Partial<SettingsDraft>) => setDraft({ ...draft, ...patch });
  const invalid = Object.keys(errors).length > 0;

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      const body = toSaveSettings(draft);
      const saved = await savePurchaseSettings(body);
      // Versiunea noua inlocuieste citirea; formularul se reinitializeaza din ea, fara reincarcare vizibila (UI-12).
      queryClient.setQueryData(purchasingKeys.settings, {
        ...body,
        rowVersion: saved.rowVersion,
        freightItemVariantId: draft.freightItem?.id ?? null,
        freightItemLabel: draft.freightItem?.label ?? null,
      });
      notify(t('purch.cfg.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  const toggle = (label: TextKey, help: TextKey, key: ToggleKey) => (
    <label className="check setting-row">
      <input type="checkbox" checked={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: e.target.checked })} />
      <span>
        <strong>{t(label)}</strong>
        <span className="muted small block">{t(help)}</span>
      </span>
    </label>
  );
  const number = (label: TextKey, help: TextKey, key: NumberKey, unit: string) => (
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
          {t(errors[key] === 'range' ? 'purch.cfg.percentRange' : errors[key] === 'weights' ? 'purch.cfg.weightsSum' : 'purch.cfg.invalidNumber')}
        </span>
      )}
    </label>
  );
  const choice = (
    label: TextKey,
    help: TextKey,
    key: 'requiresOrder' | 'receiptDateRule' | 'orderSendMode' | 'quoteComparisonBasis',
    options: readonly (readonly [number, TextKey])[],
  ) => (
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

  return (
    <section className="card purchase-settings">
      <h2>{t('purch.cfg.title')}</h2>
      <p className="muted small">{t('purch.cfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('purch.cfg.receiptFlow')}</legend>
          {toggle('purch.cfg.invoiceWithReceipt', 'purch.cfg.invoiceWithReceiptHelp', 'allowInvoiceWithReceipt')}
          {choice('purch.cfg.receiptDate', 'purch.cfg.receiptDateHelp', 'receiptDateRule', [
            [1, 'purch.cfg.receiptDate.1'],
            [2, 'purch.cfg.receiptDate.2'],
          ])}
          {toggle('purch.cfg.blindReceipt', 'purch.cfg.blindReceiptHelp', 'blindReceipt')}
          {toggle('purch.cfg.receiveServices', 'purch.cfg.receiveServicesHelp', 'receiveServicesOnReceipt')}
          <label className="setting-row">
            <span>
              <strong>{t('purch.cfg.warehouse')}</strong>
              <span className="muted small block">{t('purch.cfg.warehouseHelp')}</span>
            </span>
            <select
              className="cell-input"
              value={draft.defaultReceiptWarehouseId ?? ''}
              disabled={!canSave}
              onChange={(e) => set({ defaultReceiptWarehouseId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('purch.cfg.noWarehouse')}</option>
              {(warehouses.data?.warehouses ?? [])
                .filter((w) => w.isActive || w.id === draft.defaultReceiptWarehouseId)
                .map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.code} · {w.name}
                  </option>
                ))}
            </select>
          </label>
          <h3 className="sec-h">{t('purch.cfg.tolerances')}</h3>
          {number('purch.cfg.receiptTolerance', 'purch.cfg.receiptToleranceHelp', 'receiptTolerancePct', '%')}
          {number('purch.cfg.underDelivery', 'purch.cfg.underDeliveryHelp', 'underDeliveryAutoClosePct', '%')}
        </fieldset>
        <fieldset>
          <legend>{t('purch.cfg.ordersInvoices')}</legend>
          {choice('purch.cfg.requiresOrder', 'purch.cfg.requiresOrderHelp', 'requiresOrder', [
            [0, 'purch.cfg.requiresOrder.0'],
            [1, 'purch.cfg.requiresOrder.1'],
            [2, 'purch.cfg.requiresOrder.2'],
          ])}
          {number('purch.cfg.orderAbove', 'purch.cfg.orderAboveHelp', 'requiresOrderAboveAmount', t('purch.cfg.ron'))}
          {number('purch.cfg.priceVariancePct', 'purch.cfg.priceVarianceHelp', 'priceVarianceTolerancePct', '%')}
          {number('purch.cfg.priceVarianceAmount', 'purch.cfg.priceVarianceAmountHelp', 'priceVarianceToleranceAmount', t('purch.cfg.ron'))}
          {number('purch.cfg.qtyVariance', 'purch.cfg.qtyVarianceHelp', 'qtyVarianceTolerancePct', '%')}
          <h3 className="sec-h">{t('purch.cfg.orders')}</h3>
          {choice('purch.cfg.sendMode', 'purch.cfg.sendModeHelp', 'orderSendMode', [
            [1, 'purch.cfg.sendMode.1'],
            [2, 'purch.cfg.sendMode.2'],
          ])}
          {toggle('purch.cfg.confirmationRequired', 'purch.cfg.confirmationRequiredHelp', 'orderConfirmationRequired')}
          {number('purch.cfg.confirmationReminder', 'purch.cfg.confirmationReminderHelp', 'orderConfirmationReminderDays', t('purch.cfg.days'))}
          {number('purch.cfg.overdueReminder', 'purch.cfg.overdueReminderHelp', 'overdueReminderDays', t('purch.cfg.days'))}
          {number('purch.cfg.reapprovalTolerance', 'purch.cfg.reapprovalToleranceHelp', 'orderReapprovalTolerancePct', '%')}
          <div className="setting-row">
            <span>
              <strong>{t('purch.cfg.freightItem')}</strong>
              <span className="muted small block">{t('purch.cfg.freightItemHelp')}</span>
            </span>
            {canSave ? (
              <VariantPicker value={draft.freightItem} onChange={(v) => set({ freightItem: v === undefined ? undefined : { id: v.id, label: v.label } })} />
            ) : (
              <span>{draft.freightItem?.label ?? '—'}</span>
            )}
          </div>
          <h3 className="sec-h">{t('purch.cfg.eInvoice')}</h3>
          {toggle('purch.cfg.autoMatch', 'purch.cfg.autoMatchHelp', 'eInvoiceAutoMatch')}
          {toggle('purch.cfg.autoLearn', 'purch.cfg.autoLearnHelp', 'eInvoiceAutoLearn')}
          {toggle('purch.cfg.autoDraft', 'purch.cfg.autoDraftHelp', 'eInvoiceAutoDraft')}
        </fieldset>
      </div>
      <fieldset>
        <legend>{t('purch.cfg.needs')}</legend>
        <div className="cols2">
          <div>
            {number('purch.cfg.needReview', 'purch.cfg.needReviewHelp', 'needReviewDays', t('purch.cfg.days'))}
            {number('purch.cfg.rfqRequired', 'purch.cfg.rfqRequiredHelp', 'rfqRequiredAboveRon', t('purch.cfg.ron'))}
            {number('purch.cfg.minQuotesAbove', 'purch.cfg.minQuotesAboveHelp', 'minQuotesAboveRon', t('purch.cfg.ron'))}
            {number('purch.cfg.minQuotesCount', 'purch.cfg.minQuotesCountHelp', 'minQuotesCount', t('purch.cfg.quotes'))}
            {number('purch.cfg.rfqResponse', 'purch.cfg.rfqResponseHelp', 'rfqResponseDays', t('purch.cfg.workingDays'))}
            {number('purch.cfg.approvalReminder', 'purch.cfg.approvalReminderHelp', 'approvalReminderHours', t('purch.cfg.hours'))}
          </div>
          <div>
            {choice('purch.cfg.quoteBasis', 'purch.cfg.quoteBasisHelp', 'quoteComparisonBasis', [
              [1, 'purch.cfg.quoteBasis.1'],
              [2, 'purch.cfg.quoteBasis.2'],
            ])}
            <h3 className="sec-h">{t('purch.cfg.quoteWeights')}</h3>
            {number('purch.cfg.weightPrice', 'purch.cfg.weightHelp', 'quoteWeightPrice', '%')}
            {number('purch.cfg.weightLeadTime', 'purch.cfg.weightHelp', 'quoteWeightLeadTime', '%')}
            {number('purch.cfg.weightPaymentTerm', 'purch.cfg.weightHelp', 'quoteWeightPaymentTerm', '%')}
            {number('purch.cfg.weightRating', 'purch.cfg.weightHelp', 'quoteWeightRating', '%')}
          </div>
        </div>
      </fieldset>
      <p className="muted small">{t('purch.cfg.precedence')}</p>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || saving} onClick={() => setDraft(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || invalid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
