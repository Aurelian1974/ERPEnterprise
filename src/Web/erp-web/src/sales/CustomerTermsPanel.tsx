import { decimalOf, decimalOrNull } from '../format/money';
import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';
import { PartnerPicker } from '../inventory/LotPickers';
import { usePartner } from '../partners/partnerApi';
import { useWarehouses } from '../inventory/inventoryApi';
import { t, type TextKey } from '../i18n';
import {
  INVOICE_GROUPINGS,
  NomenclatureKind,
  REASON_CREDIT_RELEASE,
  ReleaseState,
  dateText,
  errorText,
  moneyText,
  numberText,
  optionalNumber,
  releaseState,
  salesApi,
  salesKeys,
  useCreditReleases,
  useCustomerTerms,
  useExposure,
  usePaymentMethods,
  useSalesAgents,
  useSalesNomenclature,
  useSalesZones,
  type CreditRelease,
  type CustomerTermsDetail,
  type SaveCustomerTerms,
} from './salesApi';
import { splitDays, useScheduleTemplates } from './invoicesApi';
import { pricingApi, pricingKeys, usePriceLists } from './pricingApi';

const has = (user: CurrentUser, permission: string) => user.permissions.includes(permission);

/**
 * Fișa clientului › Vânzări (02.03, V1 3.1, 4.3, 5.1; macheta v1-03): condițiile clientului în firma curentă, expunerea de credit și deblocările unice.
 * Folosit în fișa partenerului și în Vânzări › Clienți.
 */
export function CustomerTermsPanel({ partnerId, user }: { readonly partnerId: number; readonly user: CurrentUser }) {
  const terms = useCustomerTerms(partnerId);
  const canExposure = has(user, 'Sales.Credit.ViewExposure');
  const exposure = useExposure(partnerId, canExposure && terms.data?.rowVersion != null);
  const releases = useCreditReleases(partnerId, terms.data?.rowVersion != null);

  if (terms.data === undefined) {
    return terms.isError ? (
      <LoadError message={errorText(terms.error)} onRetry={() => void terms.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  if (!terms.data.isCustomer) {
    return <p className="muted">{t('sales.terms.notCustomer')}</p>;
  }
  const e = exposure.data;
  const pct = e?.exposurePct == null ? null : Number(e.exposurePct);
  return (
    <div className="tab-body sales-panel">
      {terms.data.isBlocked && (
        <div className="banner error" role="alert">
          {t('sales.terms.blockedBanner', { reason: terms.data.blockReason ?? '—' })}
        </div>
      )}
      {canExposure && e !== undefined && (
        <div className="kpi-row">
          <Kpi
            label="sales.exp.limit"
            value={e.creditLimitAmount == null ? t('sales.exp.noLimit') : moneyText(e.creditLimitAmount)}
            note={t(`sales.mode.${e.mode}` as TextKey)}
          />
          <Kpi label="sales.exp.balance" value={moneyText(e.balanceRon)} note={t('sales.exp.overdue', { amount: moneyText(e.overdueRon) })} />
          <Kpi
            label="sales.exp.uninvoiced"
            value={moneyText(e.uninvoicedDeliveriesRon)}
            note={t('sales.exp.openOrders', { amount: moneyText(e.openOrdersRon) })}
          />
          <Kpi label="sales.exp.total" value={moneyText(e.totalRon)} note={pct === null ? '—' : t('sales.exp.pct', { pct })} bad={pct !== null && pct > 100} />
          <Kpi
            label="sales.exp.oldest"
            value={t('sales.exp.days', { days: e.maxOverdueDays })}
            bad={e.overdueBlockDays > 0 && e.maxOverdueDays > e.overdueBlockDays}
            note={e.overdueBlockDays > 0 ? t('sales.exp.threshold', { days: e.overdueBlockDays }) : t('sales.exp.noThreshold')}
          />
        </div>
      )}
      {canExposure && exposure.isError && <LoadError message={errorText(exposure.error)} onRetry={() => void exposure.refetch()} />}
      <TermsForm key={partnerId} terms={terms.data} canManage={has(user, 'Sales.CustomerTerms.Manage')} canBlock={has(user, 'Sales.Customer.Block')} />
      {terms.data.rowVersion != null && has(user, 'Sales.PriceList.View') && (
        <PriceListSection
          partnerId={partnerId}
          currentId={terms.data.priceListId}
          currency={terms.data.currencyCode}
          canAssign={has(user, 'Sales.PriceList.Manage')}
        />
      )}
      {terms.data.rowVersion != null && (
        <ReleasesSection
          partnerId={partnerId}
          releases={releases.data ?? []}
          loadError={releases.isError ? errorText(releases.error) : undefined}
          onRetry={() => void releases.refetch()}
          canRelease={has(user, 'Sales.Credit.Release')}
        />
      )}
    </div>
  );
}

function Kpi({ label, value, note, bad = false }: { readonly label: TextKey; readonly value: string; readonly note: string; readonly bad?: boolean }) {
  return (
    <div className={bad ? 'kpi bad' : 'kpi'}>
      <div className="kpi-label">{t(label)}</div>
      <div className="kpi-value">{value}</div>
      <div className="muted small">{note}</div>
    </div>
  );
}

/** Formularul: numerele raman text pana la trimitere; campurile fara control pe ecran se pastreaza neschimbate. */
interface TermsDraft {
  customerGroupId: number | null;
  salesChannelId: number | null;
  currencyCode: string;
  paymentTermDays: string;
  paymentMethodId: number | null;
  creditLimitAmount: string;
  creditCheckMode: number | null;
  overdueBlockDays: string;
  cashOnly: boolean;
  payerPartnerId: number | null;
  payerName: string;
  salesAgentId: number | null;
  salesZoneId: number | null;
  shippingMethodId: number | null;
  defaultWarehouseId: number | null;
  invoiceGrouping: number;
  invoiceSplitDays: string;
  paymentScheduleTemplateId: number | null;
  requiresCustomerOrderRef: boolean;
  requiresCustomerItemCodes: boolean;
  printCustomerNames: boolean;
  printValuesOnDeliveryNote: boolean;
  allowPartialDelivery: boolean;
  reservationPriority: string;
  requiredAdvancePct: string;
  emailOnValidation: boolean;
  invoiceEmail: string;
  isBlocked: boolean;
  blockReason: string;
  notes: string;
}

export function draftOfTerms(d: CustomerTermsDetail): TermsDraft {
  return {
    customerGroupId: d.customerGroupId ?? null,
    salesChannelId: d.salesChannelId ?? null,
    currencyCode: d.currencyCode,
    paymentTermDays: numberText(d.paymentTermDays),
    paymentMethodId: d.paymentMethodId ?? null,
    creditLimitAmount: numberText(d.creditLimitAmount),
    creditCheckMode: d.creditCheckMode ?? null,
    overdueBlockDays: numberText(d.overdueBlockDays),
    cashOnly: d.cashOnly,
    payerPartnerId: d.payerPartnerId ?? null,
    payerName: '',
    salesAgentId: d.salesAgentId ?? null,
    salesZoneId: d.salesZoneId ?? null,
    shippingMethodId: d.shippingMethodId ?? null,
    defaultWarehouseId: d.defaultWarehouseId ?? null,
    invoiceGrouping: d.invoiceGrouping,
    invoiceSplitDays: d.invoiceSplitDays ?? '',
    paymentScheduleTemplateId: d.paymentScheduleTemplateId ?? null,
    requiresCustomerOrderRef: d.requiresCustomerOrderRef,
    requiresCustomerItemCodes: d.requiresCustomerItemCodes,
    printCustomerNames: d.printCustomerNames,
    printValuesOnDeliveryNote: d.printValuesOnDeliveryNote,
    allowPartialDelivery: d.allowPartialDelivery,
    reservationPriority: numberText(d.reservationPriority),
    requiredAdvancePct: numberText(d.requiredAdvancePct),
    emailOnValidation: d.emailOnValidation ?? false,
    invoiceEmail: d.invoiceEmail ?? '',
    isBlocked: d.isBlocked,
    blockReason: d.blockReason ?? '',
    notes: d.notes ?? '',
  };
}

type NumberField = 'paymentTermDays' | 'creditLimitAmount' | 'overdueBlockDays' | 'reservationPriority' | 'requiredAdvancePct';

export function termsErrors(d: TermsDraft): Partial<Record<NumberField | 'customerGroupId' | 'blockReason' | 'invoiceSplitDays', TextKey>> {
  const errors: Partial<Record<NumberField | 'customerGroupId' | 'blockReason' | 'invoiceSplitDays', TextKey>> = {};
  if (d.customerGroupId === null) errors.customerGroupId = 'common.required';
  for (const key of ['paymentTermDays', 'creditLimitAmount', 'overdueBlockDays', 'reservationPriority', 'requiredAdvancePct'] as const) {
    const value = optionalNumber(d[key]);
    if (value !== null && (Number.isNaN(value) || value < 0)) errors[key] = 'sales.cfg.invalidNumber';
  }
  if (optionalNumber(d.reservationPriority) === null) errors.reservationPriority = 'common.required';
  if (d.isBlocked && d.blockReason.trim() === '') errors.blockReason = 'sales.terms.blockReasonRequired';
  if (splitDays(d.invoiceSplitDays) === false) errors.invoiceSplitDays = 'sales.terms.splitDaysInvalid';
  return errors;
}

export function toSaveTerms(source: CustomerTermsDetail, d: TermsDraft): SaveCustomerTerms {
  const text = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    partnerId: source.partnerId,
    customerGroupId: d.customerGroupId ?? 0,
    salesChannelId: d.salesChannelId,
    currencyCode: d.currencyCode,
    paymentTermDays: optionalNumber(d.paymentTermDays),
    paymentMethodId: d.paymentMethodId,
    creditLimitAmount: decimalOrNull(optionalNumber(d.creditLimitAmount)),
    creditCheckMode: d.creditCheckMode,
    overdueBlockDays: optionalNumber(d.overdueBlockDays),
    cashOnly: d.cashOnly,
    payerPartnerId: d.payerPartnerId,
    salesAgentId: d.salesAgentId,
    salesZoneId: d.salesZoneId,
    shippingMethodId: d.shippingMethodId,
    defaultWarehouseId: d.defaultWarehouseId,
    invoiceGrouping: d.invoiceGrouping,
    requiresCustomerOrderRef: d.requiresCustomerOrderRef,
    requiresCustomerItemCodes: d.requiresCustomerItemCodes,
    printCustomerNames: d.printCustomerNames,
    printValuesOnDeliveryNote: d.printValuesOnDeliveryNote,
    allowPartialDelivery: d.allowPartialDelivery,
    reservationPriority: optionalNumber(d.reservationPriority) ?? 5,
    requiredAdvancePct: decimalOrNull(optionalNumber(d.requiredAdvancePct)),
    // Campurile V3–V5 (consignatie, Incoterms, tranzactiile implicite) nu au inca control pe ecran: se pastreaza.
    consignmentReportFrequency: source.consignmentReportFrequency ?? null,
    incoterm: source.incoterm ?? null,
    incotermPlace: source.incotermPlace ?? null,
    transportModeCode: source.transportModeCode ?? null,
    transactionNatureCode: source.transactionNatureCode ?? null,
    defaultQuoteTransactionTypeId: source.defaultQuoteTransactionTypeId ?? null,
    defaultOrderTransactionTypeId: source.defaultOrderTransactionTypeId ?? null,
    defaultDeliveryTransactionTypeId: source.defaultDeliveryTransactionTypeId ?? null,
    defaultInvoiceTransactionTypeId: source.defaultInvoiceTransactionTypeId ?? null,
    emailOnValidation: d.emailOnValidation,
    invoiceEmail: text(d.invoiceEmail),
    isBlocked: d.isBlocked,
    blockReason: d.isBlocked ? text(d.blockReason) : null,
    notes: text(d.notes),
    rowVersion: source.rowVersion ?? null,
    invoiceSplitDays: splitDays(d.invoiceSplitDays) || null,
    paymentScheduleTemplateId: d.paymentScheduleTemplateId,
  };
}

function TermsForm({ terms, canManage, canBlock }: { readonly terms: CustomerTermsDetail; readonly canManage: boolean; readonly canBlock: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const groups = useSalesNomenclature(NomenclatureKind.customerGroup);
  const channels = useSalesNomenclature(NomenclatureKind.salesChannel);
  const shipping = useSalesNomenclature(NomenclatureKind.shippingMethod);
  const methods = usePaymentMethods();
  const agents = useSalesAgents();
  const zones = useSalesZones();
  const warehouses = useWarehouses('');
  const templates = useScheduleTemplates();
  const baseline = useMemo(() => draftOfTerms(terms), [terms]);
  // Atribuirea listei de preturi, de sub formular, schimba versiunea conditiilor: ce s-a scris aici ramane peste recitire (UI-18).
  const { draft: d, isDirty: dirty, set, version, saved: keepSaved, reset } = useMergedDraft(baseline, terms.rowVersion ?? null);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = termsErrors(d);
  const ro = !canManage;

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    try {
      const saved = await salesApi.saveTerms({ ...toSaveTerms(terms, d), rowVersion: version });
      keepSaved(d, saved.rowVersion);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.terms(terms.partnerId) }),
        queryClient.invalidateQueries({ queryKey: salesKeys.exposure(terms.partnerId) }),
        queryClient.invalidateQueries({ queryKey: salesKeys.customersAll }),
        queryClient.invalidateQueries({ queryKey: salesKeys.portfolioAll }),
      ]);
      // Avertizarile serverului (termenul peste pragul Legii 72/2013) insotesc salvarea reusita.
      notify(saved.warnings.length > 0 ? `${t('common.saved')} ${saved.warnings.join(' ')}` : t('common.saved'));
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    } finally {
      setSaving(false);
    }
  });

  const select = (
    label: string,
    value: number | null,
    onChange: (v: number | null) => void,
    options: readonly { id: number; text: string; active: boolean }[],
    empty: string,
    invalid?: TextKey,
  ) => (
    <label className="stacked">
      {label}
      <select
        className="cell-input"
        value={value ?? ''}
        disabled={ro}
        aria-invalid={invalid !== undefined}
        onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
      >
        <option value="">{empty}</option>
        {options
          .filter((o) => o.active || o.id === value)
          .map((o) => (
            <option key={o.id} value={o.id}>
              {o.text}
            </option>
          ))}
      </select>
      {invalid !== undefined && (
        <span className="field-error" role="alert">
          {t(invalid)}
        </span>
      )}
    </label>
  );
  const input = (label: string, key: NumberField | 'invoiceEmail' | 'currencyCode', hint?: string) => (
    <label className="stacked">
      {label}
      <input
        className={key === 'invoiceEmail' || key === 'currencyCode' ? 'cell-input' : 'cell-input num'}
        value={d[key]}
        disabled={ro}
        maxLength={key === 'currencyCode' ? 3 : undefined}
        aria-invalid={key in errors}
        onChange={(e) => set({ [key]: key === 'currencyCode' ? e.target.value.toUpperCase() : e.target.value })}
      />
      {hint !== undefined && <span className="muted small">{hint}</span>}
      {key in errors && (
        <span className="field-error" role="alert">
          {t(errors[key as NumberField] ?? 'sales.cfg.invalidNumber')}
        </span>
      )}
    </label>
  );
  const check = (
    label: TextKey,
    key:
      | 'cashOnly'
      | 'requiresCustomerOrderRef'
      | 'requiresCustomerItemCodes'
      | 'printCustomerNames'
      | 'printValuesOnDeliveryNote'
      | 'allowPartialDelivery'
      | 'emailOnValidation',
  ) => (
    <label className="check">
      <input type="checkbox" checked={d[key]} disabled={ro} onChange={(e) => set({ [key]: e.target.checked })} />
      {t(label)}
    </label>
  );
  const nom = (rows: { id: number; code: string; name: string; isActive: boolean }[] | undefined) =>
    (rows ?? []).map((r) => ({ id: r.id, text: `${r.code} · ${r.name}`, active: r.isActive }));
  const effectiveMethod = methods.data?.methods.find((m) => m.id === terms.effectivePaymentMethodId);
  const payer = usePartner(d.payerPartnerId ?? undefined);
  const payerName = d.payerName || payer.data?.name || (d.payerPartnerId === null ? '' : `#${d.payerPartnerId}`);

  return (
    <section className="card">
      <h3>{t('sales.terms.title')}</h3>
      {terms.rowVersion == null && <p className="muted small">{t('sales.terms.firstSave')}</p>}
      <div className="grid g3">
        {select(
          `${t('sales.terms.group')} *`,
          d.customerGroupId,
          (v) => set({ customerGroupId: v }),
          nom(groups.data),
          t('common.choose'),
          errors.customerGroupId,
        )}
        {select(t('sales.terms.channel'), d.salesChannelId, (v) => set({ salesChannelId: v }), nom(channels.data), t('common.none'))}
        {input(t('sales.terms.currency'), 'currencyCode')}
        {input(
          t('sales.terms.paymentTerm'),
          'paymentTermDays',
          t('sales.terms.effective', { value: t('sales.exp.days', { days: terms.effectivePaymentTermDays }) }),
        )}
        {select(
          t('sales.terms.paymentMethod'),
          d.paymentMethodId,
          (v) => set({ paymentMethodId: v }),
          (methods.data?.methods ?? []).map((m) => ({ id: m.id, text: `${m.code} · ${m.name} (${m.paymentMeansCode})`, active: m.isActive })),
          t('sales.terms.inherited', { value: effectiveMethod?.code ?? '—' }),
        )}
        {select(
          t('sales.terms.agent'),
          d.salesAgentId,
          (v) => set({ salesAgentId: v }),
          (agents.data ?? []).map((a) => ({ id: a.id, text: `${a.name} (${a.code})`, active: a.isActive })),
          t('common.none'),
        )}
        {select(
          t('sales.terms.zone'),
          d.salesZoneId,
          (v) => set({ salesZoneId: v }),
          (zones.data ?? []).map((z) => ({ id: z.id, text: `${z.code} · ${z.name}`, active: z.isActive })),
          t('common.none'),
        )}
        {select(t('sales.terms.shipping'), d.shippingMethodId, (v) => set({ shippingMethodId: v }), nom(shipping.data), t('common.none'))}
        {select(
          t('sales.terms.warehouse'),
          d.defaultWarehouseId,
          (v) => set({ defaultWarehouseId: v }),
          (warehouses.data?.warehouses ?? []).map((w) => ({ id: w.id, text: `${w.code} · ${w.name}`, active: w.isActive })),
          t('common.none'),
        )}
        <label className="stacked">
          {t('sales.terms.grouping')}
          <select className="cell-input" value={d.invoiceGrouping} disabled={ro} onChange={(e) => set({ invoiceGrouping: Number(e.target.value) })}>
            {INVOICE_GROUPINGS.map((g) => (
              <option key={g} value={g}>
                {t(`sales.grouping.${g}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.terms.splitDays')}
          <input
            className="cell-input"
            value={d.invoiceSplitDays}
            disabled={ro}
            maxLength={50}
            placeholder="10,20"
            aria-invalid={'invoiceSplitDays' in errors}
            onChange={(e) => set({ invoiceSplitDays: e.target.value })}
          />
          <span className="muted small">{t('sales.terms.splitDaysHelp')}</span>
          {errors.invoiceSplitDays !== undefined && (
            <span className="field-error" role="alert">
              {t(errors.invoiceSplitDays)}
            </span>
          )}
        </label>
        {select(
          t('sales.tpl.field'),
          d.paymentScheduleTemplateId,
          (v) => set({ paymentScheduleTemplateId: v }),
          (templates.data ?? []).map((x) => ({ id: x.id, text: `${x.code} · ${x.name}`, active: x.isActive })),
          t('sales.tpl.none'),
        )}
        <label className="stacked">
          {t('sales.terms.payer')}
          {ro ? (
            <input className="cell-input" disabled value={d.payerPartnerId === null ? '—' : payerName} />
          ) : (
            <PartnerPicker
              value={d.payerPartnerId === null ? undefined : { id: d.payerPartnerId, name: payerName }}
              placeholder={t('sales.terms.payerPlaceholder')}
              onChange={(p) => set({ payerPartnerId: p?.id ?? null, payerName: p?.name ?? '' })}
            />
          )}
        </label>
        {input(t('sales.terms.reservationPriority'), 'reservationPriority')}
      </div>
      <h4 className="sec-h">{t('sales.cfg.credit')}</h4>
      <div className="grid g3">
        {input(t('sales.terms.creditLimit'), 'creditLimitAmount', t('sales.terms.noLimitHint'))}
        <label className="stacked">
          {t('sales.terms.creditMode')}
          <select
            className="cell-input"
            value={d.creditCheckMode ?? ''}
            disabled={ro}
            onChange={(e) => set({ creditCheckMode: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.terms.inherited', { value: t(`sales.mode.${terms.effectiveCreditCheckMode}` as TextKey) })}</option>
            {[0, 1, 2].map((m) => (
              <option key={m} value={m}>
                {t(`sales.mode.${m}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        {input(
          t('sales.terms.overdueDays'),
          'overdueBlockDays',
          t('sales.terms.effective', { value: t('sales.exp.days', { days: terms.effectiveOverdueBlockDays }) }),
        )}
        {input(t('sales.terms.advancePct'), 'requiredAdvancePct')}
      </div>
      <div className="cols2">
        <div>
          {check('sales.terms.cashOnly', 'cashOnly')}
          {check('sales.terms.orderRef', 'requiresCustomerOrderRef')}
          {check('sales.terms.itemCodes', 'requiresCustomerItemCodes')}
          {check('sales.terms.printNames', 'printCustomerNames')}
        </div>
        <div>
          {check('sales.terms.printValues', 'printValuesOnDeliveryNote')}
          {check('sales.terms.partial', 'allowPartialDelivery')}
          {check('sales.terms.emailOnValidation', 'emailOnValidation')}
          {input(t('sales.terms.invoiceEmail'), 'invoiceEmail')}
        </div>
      </div>
      <label className="stacked">
        {t('sales.terms.notes')}
        <textarea className="cell-input" rows={2} value={d.notes} disabled={ro} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} />
      </label>
      {(canBlock || d.isBlocked) && (
        <fieldset className="danger-zone">
          <legend>{t('sales.terms.block')}</legend>
          <label className="check">
            <input type="checkbox" checked={d.isBlocked} disabled={!canBlock || ro} onChange={(e) => set({ isBlocked: e.target.checked })} />
            {t('sales.terms.blockHelp')}
          </label>
          {d.isBlocked && (
            <label className="stacked">
              {t('sales.terms.blockReason')}
              <input
                className="cell-input"
                value={d.blockReason}
                disabled={!canBlock || ro}
                maxLength={500}
                aria-invalid={errors.blockReason !== undefined}
                onChange={(e) => set({ blockReason: e.target.value })}
              />
              {errors.blockReason !== undefined && (
                <span className="field-error" role="alert">
                  {t(errors.blockReason)}
                </span>
              )}
            </label>
          )}
        </fieldset>
      )}
      <p className="muted small">{t('sales.terms.precedence', { max: terms.maxPaymentTermDays })}</p>
      <ErrorBanner message={error} />
      {canManage && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || saving} onClick={reset}>
            {t('common.cancel')}
          </button>
          <button
            type="button"
            className="btn primary"
            disabled={(!dirty && terms.rowVersion != null) || saving || Object.keys(errors).length > 0}
            onClick={() => void save()}
          >
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

const STATE_PILL: Record<number, string> = {
  [ReleaseState.open]: 'pill warn',
  [ReleaseState.consumed]: 'pill ok',
  [ReleaseState.revoked]: 'pill off',
  [ReleaseState.expired]: 'pill off',
};

function ReleasesSection({
  partnerId,
  releases,
  loadError,
  onRetry,
  canRelease,
}: {
  readonly partnerId: number;
  readonly releases: readonly CreditRelease[];
  readonly loadError: string | undefined;
  readonly onRetry: () => void;
  readonly canRelease: boolean;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const [granting, setGranting] = useState(false);
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: salesKeys.releasesAll }),
      queryClient.invalidateQueries({ queryKey: salesKeys.exposure(partnerId) }),
    ]);
  const revoke = exclusive(async (release: CreditRelease) => {
    try {
      await salesApi.revokeRelease(release.id, null);
      await refresh();
      notify(t('sales.rel.revoked'));
    } catch (e) {
      notify(errorText(e), 'error');
    }
  });
  return (
    <section className="card">
      <div className="card-head">
        <h3>{t('sales.rel.title')}</h3>
        {canRelease && !granting && (
          <button type="button" className="btn ghost" onClick={() => setGranting(true)}>
            {t('sales.rel.grant')}
          </button>
        )}
      </div>
      {granting && <GrantForm partnerId={partnerId} onDone={() => setGranting(false)} onSaved={refresh} />}
      {loadError !== undefined && <LoadError message={loadError} onRetry={onRetry} />}
      {releases.length === 0 ? (
        <p className="muted">{t('sales.rel.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.rel.document')}</th>
              <th scope="col" className="num">
                {t('sales.rel.amount')}
              </th>
              <th scope="col">{t('sales.rel.reason')}</th>
              <th scope="col">{t('sales.rel.grantedBy')}</th>
              <th scope="col">{t('sales.rel.validUntil')}</th>
              <th scope="col">{t('sales.rel.state')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {releases.map((r) => {
              const state = releaseState(r);
              return (
                <tr key={r.id}>
                  <td>{r.documentRef ?? t('sales.rel.anyDocument')}</td>
                  <td className="num">{moneyText(r.amount)}</td>
                  <td>
                    <code>{r.reasonCode}</code>
                    {r.note != null && <div className="muted small">{r.note}</div>}
                  </td>
                  <td>
                    {r.grantedByName}
                    <div className="muted small">{dateText(r.grantedAt, true)}</div>
                  </td>
                  <td>{dateText(r.validUntil, true)}</td>
                  <td>
                    <span className={STATE_PILL[state] ?? 'pill'}>{t(`sales.rel.state.${state}` as TextKey)}</span>
                    {r.consumedAt != null && <div className="muted small">{dateText(r.consumedAt, true)}</div>}
                  </td>
                  <td>
                    {canRelease && state === ReleaseState.open && (
                      <button type="button" className="btn ghost small" onClick={() => void revoke(r)}>
                        {t('sales.rel.revoke')}
                      </button>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.rel.note')}</p>
    </section>
  );
}

export function GrantForm({
  partnerId,
  onDone,
  onSaved,
}: {
  readonly partnerId: number;
  readonly onDone: () => void;
  readonly onSaved: () => Promise<unknown>;
}) {
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const reasons = useSalesNomenclature(NomenclatureKind.reasonCode);
  const options = (reasons.data ?? []).filter((r) => r.reasonKind === REASON_CREDIT_RELEASE && r.isActive);
  const [amount, setAmount] = useState('');
  const [reasonId, setReasonId] = useState<number | null>(null);
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | undefined>();
  const value = optionalNumber(amount);
  const invalid = value === null || Number.isNaN(value) || value <= 0 || reasonId === null;
  // Deblocarea în curs de completare e o modificare nesalvată (UI-18); la închiderea formularului garda o uită singură.
  useUnsavedChanges(amount.trim() !== '' || reasonId !== null || note.trim() !== '');
  const reason = options.find((r) => r.id === reasonId);

  const save = exclusive(async () => {
    if (invalid) return;
    setError(undefined);
    try {
      await salesApi.grantRelease({
        partnerId,
        amount: decimalOf(value),
        reasonCodeId: reasonId,
        note: note.trim() === '' ? null : note.trim(),
        documentType: null,
        documentId: null,
        documentRef: null,
      });
      await onSaved();
      notify(t('sales.rel.granted'));
      onDone();
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.rel.amount')} *
          <input className="cell-input num" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="stacked">
          {t('sales.rel.reason')} *
          <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('common.choose')}</option>
            {options.map((r) => (
              <option key={r.id} value={r.id}>
                {r.code} · {r.name}
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="stacked">
        {reason?.requiresNote === true ? `${t('sales.rel.noteField')} *` : t('sales.rel.noteField')}
        <input className="cell-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </label>
      <p className="muted small">{t('sales.rel.grantHelp')}</p>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={invalid || (reason?.requiresNote === true && note.trim() === '')}>
          {t('sales.rel.grantSave')}
        </button>
      </div>
    </form>
  );
}

/** Lista de prețuri a clientului (V2 3.1, precedența 3.5): lista atribuită în condiții și listele proprii ale clientului. */
export function PriceListSection({
  partnerId,
  currentId,
  currency,
  canAssign,
}: {
  readonly partnerId: number;
  readonly currentId: number | null;
  readonly currency: string;
  readonly canAssign: boolean;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const lists = usePriceLists();
  const own = usePriceLists(partnerId);
  // Alegerea ține de lista curentă de la momentul ei: dacă lista se atribuie pe altă cale (alt utilizator, alt tab), selectorul
  // o arată pe cea nouă, în loc ca diferența să pară o modificare nesalvată.
  const [choice, setChoice] = useState<{ readonly base: number | null; readonly listId: number | null } | undefined>();
  const listId = choice !== undefined && choice.base === currentId ? choice.listId : currentId;
  // Lista aleasă și încă neatribuită e o modificare nesalvată (UI-18); după atribuire condițiile recitite o fac egală cu cea curentă.
  useUnsavedChanges(listId !== currentId);
  const choices = (lists.data ?? []).filter((l) => (l.isActive && l.partnerId == null && l.currencyCode === currency) || l.id === currentId);
  const ownLists = (own.data ?? []).filter((l) => l.partnerId === partnerId);
  const save = exclusive(async () => {
    try {
      await pricingApi.assign(partnerId, null, listId);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.terms(partnerId) }),
        queryClient.invalidateQueries({ queryKey: pricingKeys.all }),
      ]);
      notify(t('common.saved'));
    } catch (e) {
      notify(errorText(e), 'error');
    }
  });
  return (
    <fieldset>
      <legend>{t('sales.terms.priceList')}</legend>
      <label className="setting-row">
        <span>
          {t('sales.terms.priceListAssigned')}
          <span className="muted small"> · {t('sales.terms.priceListHelp')}</span>
        </span>
        <span className="actions">
          <select
            className="cell-input"
            value={listId ?? ''}
            disabled={!canAssign}
            onChange={(e) => setChoice({ base: currentId, listId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.terms.priceListDefault')}</option>
            {choices.map((l) => (
              <option key={l.id} value={l.id}>
                {l.code} · {l.name}
              </option>
            ))}
          </select>
          {canAssign && (
            <button type="button" className="btn" disabled={listId === currentId} onClick={() => void save()}>
              {t('sales.pl.assign')}
            </button>
          )}
        </span>
      </label>
      {ownLists.length > 0 && (
        <p className="muted small">
          {t('sales.terms.ownLists')}: {ownLists.map((l) => `${l.code} (${l.currencyCode}${l.isActive ? '' : ` · ${t('common.inactive')}`})`).join(', ')}
        </p>
      )}
    </fieldset>
  );
}
