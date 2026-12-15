import { decimalOf } from '../format/money';
import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useWarehouses } from '../inventory/inventoryApi';
import { t, type TextKey } from '../i18n';
import {
  CheckPoint,
  INVOICE_GROUPINGS,
  errorText,
  numberText,
  parseNumber,
  salesApi,
  salesKeys,
  usePaymentMethods,
  useSalesSettings,
  type SalesSettings,
  type SaveSalesSettings,
} from './salesApi';

type NumberKey =
  | 'deliveryTolerancePct'
  | 'underDeliveryAutoClosePct'
  | 'reservationExpiryDays'
  | 'overdueBlockDays'
  | 'creditReleaseValidHours'
  | 'quoteValidityDays'
  | 'uninvoicedDeliveryAlertDays'
  | 'maxPaymentTermDays'
  | 'eInvoiceSendDeadlineDays';
type ToggleKey = 'allowInvoiceWithDelivery' | 'allowAdvanceInvoices' | 'reserveOnConfirm' | 'creditExposureIncludesOrders' | 'requiresCustomerOrderRef';
type ChoiceKey = 'defaultInvoiceGrouping' | 'creditCheckMode' | 'eInvoiceDeadlineKind' | 'eInvoiceCreditNoteFormat';

const NUMBER_KEYS: readonly NumberKey[] = [
  'deliveryTolerancePct',
  'underDeliveryAutoClosePct',
  'reservationExpiryDays',
  'overdueBlockDays',
  'creditReleaseValidHours',
  'quoteValidityDays',
  'uninvoicedDeliveryAlertDays',
  'maxPaymentTermDays',
  'eInvoiceSendDeadlineDays',
];
const INTEGER_KEYS = new Set<NumberKey>(NUMBER_KEYS.filter((k) => !k.endsWith('Pct')));

/** Formularul: numerele raman text (format romanesc) pana la trimitere; restul ca pe server. */
export type SalesSettingsDraft = Omit<SaveSalesSettings, NumberKey> & Record<NumberKey, string>;

export function draftOfSalesSettings(s: SalesSettings): SalesSettingsDraft {
  const numbers = Object.fromEntries(NUMBER_KEYS.map((k) => [k, numberText(s[k])])) as Record<NumberKey, string>;
  return { ...s, ...numbers };
}

/** Campurile numerice care nu sunt numere (intregi unde serverul cere zile/ore); intervalele le verifica serverul, cu mesajul lui pe camp. */
export function salesSettingsErrors(d: SalesSettingsDraft): Partial<Record<NumberKey, true>> {
  const errors: Partial<Record<NumberKey, true>> = {};
  for (const key of NUMBER_KEYS) {
    const value = parseNumber(d[key]);
    if (Number.isNaN(value) || value < 0 || (INTEGER_KEYS.has(key) && !Number.isInteger(value))) errors[key] = true;
  }
  return errors;
}

export function toSaveSalesSettings(d: SalesSettingsDraft): SaveSalesSettings {
  const numbers = Object.fromEntries(NUMBER_KEYS.map((k) => [k, INTEGER_KEYS.has(k) ? parseNumber(d[k]) : decimalOf(parseNumber(d[k]))])) as Pick<
    SaveSalesSettings,
    NumberKey
  >;
  return { ...d, ...numbers };
}

/** Configurare › Vânzări (02.03, V1 3.9; macheta v1-06): livrare și facturare, comenzi și rezervări, credit, termene și e-Factura. */
export function SalesSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useSalesSettings();
  if (settings.data === undefined) {
    return settings.isError ? (
      <LoadError message={errorText(settings.error)} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={user.permissions.includes('Sales.Settings.Manage')} />;
}

function SettingsForm({ initial, canSave }: { readonly initial: SalesSettings; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const warehouses = useWarehouses('');
  const methods = usePaymentMethods();
  const baseline = useMemo(() => draftOfSalesSettings(initial), [initial]);
  const [draft, setDraft] = useState<SalesSettingsDraft>(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = salesSettingsErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty);
  const set = (patch: Partial<SalesSettingsDraft>) => setDraft({ ...draft, ...patch });
  const invalid = Object.keys(errors).length > 0;

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    try {
      const body = toSaveSalesSettings(draft);
      const saved = await salesApi.saveSettings(body);
      // Versiunea noua inlocuieste citirea; formularul se reinitializeaza din ea, fara reincarcare vizibila (UI-12).
      queryClient.setQueryData(salesKeys.settings, { ...body, rowVersion: saved.rowVersion });
      notify(t('common.saved'));
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    } finally {
      setSaving(false);
    }
  });

  const head = (label: TextKey, help: TextKey) => (
    <span>
      <strong>{t(label)}</strong>
      <span className="muted small block">{t(help)}</span>
    </span>
  );
  const toggle = (label: TextKey, help: TextKey, key: ToggleKey) => (
    <label className="check setting-row">
      <input type="checkbox" checked={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: e.target.checked })} />
      {head(label, help)}
    </label>
  );
  const number = (label: TextKey, help: TextKey, key: NumberKey, unit: string) => (
    <label className="setting-row">
      {head(label, help)}
      <span className="with-unit">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={draft[key]}
          disabled={!canSave}
          aria-invalid={errors[key] === true}
          onChange={(e) => set({ [key]: e.target.value })}
        />
        <span className="muted">{unit}</span>
      </span>
      {errors[key] === true && (
        <span className="field-error" role="alert">
          {t('sales.cfg.invalidNumber')}
        </span>
      )}
    </label>
  );
  const choice = (label: TextKey, help: TextKey, key: ChoiceKey, options: readonly (readonly [number, TextKey])[]) => (
    <label className="setting-row">
      {head(label, help)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {options.map(([v, text]) => (
          <option key={v} value={v}>
            {t(text)}
          </option>
        ))}
      </select>
    </label>
  );
  const point = (bit: number, label: TextKey) => (
    <label className="check inline">
      <input
        type="checkbox"
        checked={(draft.creditCheckPoints & bit) !== 0}
        disabled={!canSave}
        onChange={(e) => set({ creditCheckPoints: e.target.checked ? draft.creditCheckPoints | bit : draft.creditCheckPoints & ~bit })}
      />
      {t(label)}
    </label>
  );

  return (
    <section className="card purchase-settings sales-panel">
      <h2>{t('sales.cfg.title')}</h2>
      <p className="muted small">{t('sales.cfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('sales.cfg.delivery')}</legend>
          {toggle('sales.cfg.invoiceWithDelivery', 'sales.cfg.invoiceWithDeliveryHelp', 'allowInvoiceWithDelivery')}
          {toggle('sales.cfg.advanceInvoices', 'sales.cfg.advanceInvoicesHelp', 'allowAdvanceInvoices')}
          {number('sales.cfg.deliveryTolerance', 'sales.cfg.deliveryToleranceHelp', 'deliveryTolerancePct', '%')}
          {number('sales.cfg.underDelivery', 'sales.cfg.underDeliveryHelp', 'underDeliveryAutoClosePct', '%')}
          {choice(
            'sales.cfg.grouping',
            'sales.cfg.groupingHelp',
            'defaultInvoiceGrouping',
            INVOICE_GROUPINGS.map((g) => [g, `sales.grouping.${g}` as TextKey] as const),
          )}
          {number('sales.cfg.uninvoicedAlert', 'sales.cfg.uninvoicedAlertHelp', 'uninvoicedDeliveryAlertDays', t('sales.unit.days'))}
          <label className="setting-row">
            {head('sales.cfg.warehouse', 'sales.cfg.warehouseHelp')}
            <select
              className="cell-input"
              value={draft.defaultDeliveryWarehouseId ?? ''}
              disabled={!canSave}
              onChange={(e) => set({ defaultDeliveryWarehouseId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('common.none')}</option>
              {(warehouses.data?.warehouses ?? [])
                .filter((w) => w.isActive || w.id === draft.defaultDeliveryWarehouseId)
                .map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.code} · {w.name}
                  </option>
                ))}
            </select>
          </label>
          <label className="setting-row">
            {head('sales.cfg.paymentMethod', 'sales.cfg.paymentMethodHelp')}
            <select
              className="cell-input"
              value={draft.defaultPaymentMethodId ?? ''}
              disabled={!canSave}
              onChange={(e) => set({ defaultPaymentMethodId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('common.none')}</option>
              {(methods.data?.methods ?? [])
                .filter((m) => m.isActive || m.id === draft.defaultPaymentMethodId)
                .map((m) => (
                  <option key={m.id} value={m.id}>
                    {m.code} · {m.name}
                  </option>
                ))}
            </select>
          </label>
          <h3 className="sec-h">{t('sales.cfg.orders')}</h3>
          {toggle('sales.cfg.reserve', 'sales.cfg.reserveHelp', 'reserveOnConfirm')}
          {number('sales.cfg.reservationDays', 'sales.cfg.reservationDaysHelp', 'reservationExpiryDays', t('sales.unit.days'))}
          {number('sales.cfg.quoteValidity', 'sales.cfg.quoteValidityHelp', 'quoteValidityDays', t('sales.unit.days'))}
          {toggle('sales.cfg.orderRef', 'sales.cfg.orderRefHelp', 'requiresCustomerOrderRef')}
          <label className="setting-row">
            {head('sales.cfg.priceDate', 'sales.cfg.priceDateHelp')}
            <select
              className="cell-input"
              value={draft.priceDateBasis ?? 1}
              disabled={!canSave}
              onChange={(e) => set({ priceDateBasis: Number(e.target.value) })}
            >
              <option value={1}>{t('sales.cfg.priceDate.1')}</option>
              <option value={2}>{t('sales.cfg.priceDate.2')}</option>
            </select>
          </label>
        </fieldset>
        <fieldset>
          <legend>{t('sales.cfg.credit')}</legend>
          {choice('sales.cfg.creditMode', 'sales.cfg.creditModeHelp', 'creditCheckMode', [
            [0, 'sales.mode.0'],
            [1, 'sales.mode.1'],
            [2, 'sales.mode.2'],
          ])}
          <div className="setting-row">
            {head('sales.cfg.points', 'sales.cfg.pointsHelp')}
            <span className="chips-row">
              {point(CheckPoint.orderConfirm, 'sales.point.1')}
              {point(CheckPoint.deliveryOrder, 'sales.point.2')}
              {point(CheckPoint.delivery, 'sales.point.4')}
            </span>
          </div>
          {toggle('sales.cfg.includeOrders', 'sales.cfg.includeOrdersHelp', 'creditExposureIncludesOrders')}
          {number('sales.cfg.overdueDays', 'sales.cfg.overdueDaysHelp', 'overdueBlockDays', t('sales.unit.days'))}
          {number('sales.cfg.releaseHours', 'sales.cfg.releaseHoursHelp', 'creditReleaseValidHours', t('sales.unit.hours'))}
          <h3 className="sec-h">{t('sales.cfg.terms')}</h3>
          {number('sales.cfg.maxTerm', 'sales.cfg.maxTermHelp', 'maxPaymentTermDays', t('sales.unit.days'))}
          {number('sales.cfg.eInvoiceDeadline', 'sales.cfg.eInvoiceDeadlineHelp', 'eInvoiceSendDeadlineDays', t('sales.unit.days'))}
          {choice('sales.cfg.deadlineKind', 'sales.cfg.deadlineKindHelp', 'eInvoiceDeadlineKind', [
            [1, 'sales.cfg.deadlineKind.1'],
            [2, 'sales.cfg.deadlineKind.2'],
          ])}
          {choice('sales.cfg.creditNote', 'sales.cfg.creditNoteHelp', 'eInvoiceCreditNoteFormat', [
            [381, 'sales.cfg.creditNote.381'],
            [380, 'sales.cfg.creditNote.380'],
          ])}
        </fieldset>
      </div>
      <p className="muted small">{t('sales.cfg.precedence')}</p>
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
