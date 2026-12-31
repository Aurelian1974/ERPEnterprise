import { decimalOrNull } from '../format/money';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { VariantPicker } from '../inventory/LotPickers';
import { useTradeNomenclatures } from './importApi';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { usePaymentMethods } from '../sales/salesApi';
import { useOrderSupplierTerms } from './ordersApi';
import { problemText, parseDecimal } from './purchasingApi';

type Terms = components['schemas']['SupplierTermsDetail'];
type SaveTerms = components['schemas']['SaveSupplierTerms'];

const has = (user: CurrentUser, permission: string) => user.permissions.includes(permission);

/** Valorile formularului: numerele ca text (se valideaza la salvare), listele ca cod sau id. */
interface Draft {
  currencyCode: string;
  paymentTermDays: string;
  paymentMethodId: string;
  leadTimeDays: string;
  minOrderAmount: string;
  orderChannel: number;
  orderEmail: string;
  confirmationRequired: '' | 'yes' | 'no';
  autoEmailSupplier: boolean;
  defaultWarehouseId: string;
  incoterm: string;
  incotermPlace: string;
  transportModeCode: string;
  transactionNatureCode: string;
  requiresOrder: string;
  receiptTolerancePct: string;
  receiptMinShelfLifePct: string;
  isCritical: boolean;
  rating: string;
  notes: string;
  defaultItem: { id: number; label: string } | undefined;
  isBlocked: boolean;
  blockReason: string;
}

type NumberField = 'paymentTermDays' | 'leadTimeDays' | 'minOrderAmount' | 'receiptTolerancePct' | 'receiptMinShelfLifePct';

const text = (value: number | string | null | undefined) => (value === null || value === undefined ? '' : String(value).replace('.', ','));

function draftOf(terms: Terms): Draft {
  return {
    currencyCode: terms.currencyCode,
    paymentTermDays: String(terms.paymentTermDays),
    paymentMethodId: terms.paymentMethodId === null ? '' : String(terms.paymentMethodId),
    leadTimeDays: String(terms.leadTimeDays),
    minOrderAmount: text(terms.minOrderAmount),
    orderChannel: terms.orderChannel,
    orderEmail: terms.orderEmail ?? '',
    confirmationRequired: terms.confirmationRequired === true ? 'yes' : terms.confirmationRequired === false ? 'no' : '',
    autoEmailSupplier: terms.autoEmailSupplier,
    defaultWarehouseId: terms.defaultWarehouseId === null ? '' : String(terms.defaultWarehouseId),
    incoterm: terms.incoterm ?? '',
    incotermPlace: terms.incotermPlace ?? '',
    transportModeCode: terms.transportModeCode ?? '',
    transactionNatureCode: terms.transactionNatureCode ?? '',
    requiresOrder: terms.requiresOrder === null ? '' : String(terms.requiresOrder),
    receiptTolerancePct: text(terms.receiptTolerancePct),
    receiptMinShelfLifePct: text(terms.receiptMinShelfLifePct),
    isCritical: terms.isCritical,
    rating: terms.rating === null ? '' : String(terms.rating),
    notes: terms.notes ?? '',
    defaultItem: terms.defaultItemVariantId == null ? undefined : { id: terms.defaultItemVariantId, label: terms.defaultItemLabel ?? '' },
    isBlocked: terms.isBlocked,
    blockReason: terms.blockReason ?? '',
  };
}

/** Erorile de forma ale campurilor numerice (zile intregi, sume si procente nenegative, procente cel mult 100). */
function validate(d: Draft): Partial<Record<NumberField | 'blockReason', TextKey>> {
  const errors: Partial<Record<NumberField | 'blockReason', TextKey>> = {};
  const days = (key: 'paymentTermDays' | 'leadTimeDays') => {
    if (!/^\d{1,4}$/.test(d[key].trim())) errors[key] = 'purch.st.err.days';
  };
  const optional = (key: 'minOrderAmount' | 'receiptTolerancePct' | 'receiptMinShelfLifePct', max?: number) => {
    const value = d[key].trim();
    if (value === '') return;
    const n = parseDecimal(value);
    if (Number.isNaN(n) || (max !== undefined && n > max)) {
      errors[key] = max === undefined ? 'purch.st.err.amount' : 'purch.st.err.pct';
    }
  };
  days('paymentTermDays');
  days('leadTimeDays');
  optional('minOrderAmount');
  optional('receiptTolerancePct', 100);
  optional('receiptMinShelfLifePct', 100);
  if (d.isBlocked && d.blockReason.trim() === '') errors.blockReason = 'purch.st.err.blockReason';
  return errors;
}

function toSave(partnerId: number, terms: Terms, d: Draft, rowVersion: string | null): SaveTerms {
  const optionalText = (value: string) => (value.trim() === '' ? null : value.trim());
  const optionalNumber = (value: string) => (value.trim() === '' ? null : parseDecimal(value));
  return {
    partnerId,
    currencyCode: d.currencyCode,
    paymentTermDays: Number(d.paymentTermDays.trim()),
    paymentMethodId: d.paymentMethodId === '' ? null : Number(d.paymentMethodId),
    leadTimeDays: Number(d.leadTimeDays.trim()),
    minOrderAmount: decimalOrNull(optionalNumber(d.minOrderAmount)),
    incoterm: optionalText(d.incoterm),
    incotermPlace: optionalText(d.incotermPlace),
    transportModeCode: optionalText(d.transportModeCode),
    transactionNatureCode: optionalText(d.transactionNatureCode),
    defaultWarehouseId: d.defaultWarehouseId === '' ? null : Number(d.defaultWarehouseId),
    // Achizitorul si tranzactiile implicite cer drepturi de administrare pentru liste; tab-ul le pastreaza neschimbate.
    buyerUserId: terms.buyerUserId,
    defaultOrderTransactionTypeId: terms.defaultOrderTransactionTypeId,
    defaultReceiptTransactionTypeId: terms.defaultReceiptTransactionTypeId,
    defaultInvoiceTransactionTypeId: terms.defaultInvoiceTransactionTypeId,
    orderChannel: d.orderChannel,
    orderEmail: optionalText(d.orderEmail),
    requiresOrder: d.requiresOrder === '' ? null : Number(d.requiresOrder),
    receiptTolerancePct: decimalOrNull(optionalNumber(d.receiptTolerancePct)),
    receiptMinShelfLifePct: decimalOrNull(optionalNumber(d.receiptMinShelfLifePct)),
    isBlocked: d.isBlocked,
    blockReason: d.isBlocked ? optionalText(d.blockReason) : null,
    isCritical: d.isCritical,
    rating: d.rating === '' ? null : Number(d.rating),
    notes: optionalText(d.notes),
    rowVersion,
    confirmationRequired: d.confirmationRequired === '' ? null : d.confirmationRequired === 'yes',
    autoEmailSupplier: d.autoEmailSupplier,
    defaultItemVariantId: d.defaultItem?.id ?? null,
  };
}

/**
 * Fișa partenerului › Achiziții (02.04, A1 3.4): condițiile furnizorului în firma curentă — moneda și termenul de plată implicite, livrarea, comanda,
 * importul, recepția, evaluarea și blocarea. Fără rând salvat, serverul întoarce valorile implicite ale firmei; prima salvare creează rândul.
 */
export function SupplierTermsPanel({ partnerId, user }: { readonly partnerId: number; readonly user: CurrentUser }) {
  const terms = useOrderSupplierTerms(partnerId);
  if (terms.data === undefined) {
    return terms.isError ? (
      <LoadError message={problemText(terms.error)} onRetry={() => void terms.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body sales-panel">
      {terms.data.isBlocked && (
        <div className="banner error" role="alert">
          {t('purch.st.blockedBanner', { reason: terms.data.blockReason ?? '—' })}
        </div>
      )}
      <TermsForm
        key={partnerId}
        partnerId={partnerId}
        terms={terms.data}
        canManage={has(user, 'Purch.SupplierTerms.Manage')}
        canBlock={has(user, 'Purch.Supplier.Block')}
      />
    </div>
  );
}

function TermsForm({
  partnerId,
  terms,
  canManage,
  canBlock,
}: {
  readonly partnerId: number;
  readonly terms: Terms;
  readonly canManage: boolean;
  readonly canBlock: boolean;
}) {
  const currencies = useCurrencies();
  const methods = usePaymentMethods();
  const warehouses = useWarehouses('');
  const trade = useTradeNomenclatures();
  const { draft: d, isDirty, set, version, saved, reset } = useMergedDraft(draftOf(terms), terms.rowVersion, undefined, canManage);
  const { busy, error, setError, run } = useServerAction(['purchasing', 'supplier-terms']);
  const errors = validate(d);
  const ro = !canManage;

  const save = () =>
    void run(async () => {
      const body = toSave(partnerId, terms, d, version);
      const answer = unwrap(await api.PUT('/api/purchasing/supplier-terms/{partnerId}', { params: { path: { partnerId } }, body }));
      saved(d, answer.rowVersion);
    }, 'purch.st.saved');
  const cancel = () => {
    reset();
    setError(undefined);
  };

  const fieldError = (key: keyof ReturnType<typeof validate>) => {
    const message = errors[key];
    return message === undefined ? null : (
      <span className="field-error" role="alert">
        {t(message)}
      </span>
    );
  };
  const numberInput = (label: TextKey, key: NumberField, hint?: TextKey) => (
    <label className="stacked">
      {t(label)}
      <input
        className="cell-input num"
        inputMode="decimal"
        value={d[key]}
        disabled={ro}
        aria-invalid={errors[key] !== undefined}
        onChange={(e) => set({ [key]: e.target.value })}
      />
      {hint !== undefined && <span className="muted small">{t(hint)}</span>}
      {fieldError(key)}
    </label>
  );
  const select = (
    label: TextKey,
    value: string,
    onChange: (value: string) => void,
    options: readonly { value: string; text: string }[],
    empty?: TextKey,
    disabled = ro,
  ) => (
    <label className="stacked">
      {t(label)}
      <select className="cell-input" value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
        {empty !== undefined && <option value="">{t(empty)}</option>}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.text}
          </option>
        ))}
      </select>
    </label>
  );

  const methodOptions = (methods.data?.methods ?? [])
    .filter((m) => m.isActive || String(m.id) === d.paymentMethodId)
    .map((m) => ({ value: String(m.id), text: m.name }));
  const warehouseOptions = (warehouses.data?.warehouses ?? [])
    .filter((w) => w.isActive || String(w.id) === d.defaultWarehouseId)
    .map((w) => ({ value: String(w.id), text: `${w.code} · ${w.name}` }));
  const trades = trade.data;
  const termOptions = (trades?.deliveryTerms ?? [])
    .filter((x) => x.isActive || x.code === d.incoterm)
    .map((x) => ({ value: x.code, text: `${x.code} · ${x.nameRo}` }));
  const modeOptions = (trades?.transportModes ?? [])
    .filter((x) => x.isActive || x.code === d.transportModeCode)
    .map((x) => ({ value: x.code, text: `${x.code} · ${x.nameRo}` }));
  const natureOptions = (trades?.transactionNatures ?? [])
    .filter((x) => x.isActive || x.code === d.transactionNatureCode)
    .map((x) => ({ value: x.code, text: `${x.code} · ${x.nameRo}` }));

  return (
    <section className="card">
      <h3>{t('purch.st.title')}</h3>
      <ErrorBanner message={error} />
      {version === null && <p className="muted small">{t('purch.st.firstSave')}</p>}
      <div className="grid g3">
        {select('purch.st.currency', d.currencyCode, (v) => set({ currencyCode: v }), currencyOptions(currencies.data, d.currencyCode))}
        {numberInput('purch.st.paymentTerm', 'paymentTermDays', 'purch.st.paymentTermHint')}
        {select('purch.st.paymentMethod', d.paymentMethodId, (v) => set({ paymentMethodId: v }), methodOptions, 'purch.st.companyDefault')}
        {numberInput('purch.st.leadTime', 'leadTimeDays')}
        {numberInput('purch.st.minOrder', 'minOrderAmount', 'purch.st.minOrderHint')}
        {select('purch.st.warehouse', d.defaultWarehouseId, (v) => set({ defaultWarehouseId: v }), warehouseOptions, 'purch.st.companyDefault')}
      </div>

      <h4 className="sec-h">{t('purch.st.orders')}</h4>
      <div className="grid g3">
        {select(
          'purch.st.channel',
          String(d.orderChannel),
          (v) => set({ orderChannel: Number(v) }),
          [1, 2, 3].map((c) => ({ value: String(c), text: t(`purch.st.channel.${c}` as TextKey) })),
        )}
        <label className="stacked">
          {t('purch.st.orderEmail')}
          <input
            className="cell-input"
            type="email"
            value={d.orderEmail}
            disabled={ro}
            maxLength={200}
            placeholder={terms.partnerEmail ?? ''}
            onChange={(e) => set({ orderEmail: e.target.value })}
          />
          <span className="muted small">{t('purch.st.orderEmailHint')}</span>
        </label>
        {select(
          'purch.st.confirmation',
          d.confirmationRequired,
          (v) => set({ confirmationRequired: v as Draft['confirmationRequired'] }),
          [
            { value: 'yes', text: t('common.yes') },
            { value: 'no', text: t('common.no') },
          ],
          'purch.st.companyDefault',
        )}
      </div>
      <label className="check">
        <input type="checkbox" checked={d.autoEmailSupplier} disabled={ro} onChange={(e) => set({ autoEmailSupplier: e.target.checked })} />
        {t('purch.st.autoEmail')}
      </label>

      <h4 className="sec-h">{t('purch.st.import')}</h4>
      <div className="grid g3">
        {select('purch.st.incoterm', d.incoterm, (v) => set({ incoterm: v }), termOptions, 'common.none')}
        <label className="stacked">
          {t('purch.st.incotermPlace')}
          <input className="cell-input" value={d.incotermPlace} disabled={ro} maxLength={100} onChange={(e) => set({ incotermPlace: e.target.value })} />
        </label>
        {select('purch.st.transportMode', d.transportModeCode, (v) => set({ transportModeCode: v }), modeOptions, 'common.none')}
        {select('purch.st.nature', d.transactionNatureCode, (v) => set({ transactionNatureCode: v }), natureOptions, 'common.none')}
      </div>

      <h4 className="sec-h">{t('purch.st.receipt')}</h4>
      <div className="grid g3">
        {select(
          'purch.st.requiresOrder',
          d.requiresOrder,
          (v) => set({ requiresOrder: v }),
          [0, 1, 2].map((c) => ({ value: String(c), text: t(`purch.st.requiresOrder.${c}` as TextKey) })),
          'purch.st.companyDefault',
        )}
        {numberInput('purch.st.tolerance', 'receiptTolerancePct', 'purch.st.companyDefaultHint')}
        {numberInput('purch.st.shelfLife', 'receiptMinShelfLifePct', 'purch.st.companyDefaultHint')}
      </div>

      <h4 className="sec-h">{t('purch.st.invoices')}</h4>
      <label className="stacked">
        {t('purch.st.defaultItem')}
        <VariantPicker
          kind="expense"
          value={d.defaultItem}
          disabled={ro}
          onChange={(v) => set({ defaultItem: v === undefined ? undefined : { id: v.id, label: v.label } })}
        />
        <span className="muted small">{t('purch.st.defaultItemHint')}</span>
      </label>

      <h4 className="sec-h">{t('purch.st.evaluation')}</h4>
      <div className="grid g3">
        {select(
          'purch.st.rating',
          d.rating,
          (v) => set({ rating: v }),
          [1, 2, 3, 4, 5].map((r) => ({ value: String(r), text: String(r) })),
          'common.none',
        )}
      </div>
      <label className="check">
        <input type="checkbox" checked={d.isCritical} disabled={ro} onChange={(e) => set({ isCritical: e.target.checked })} />
        {t('purch.st.critical')}
      </label>
      <label className="stacked">
        {t('purch.st.notes')}
        <textarea className="cell-input" rows={2} value={d.notes} disabled={ro} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} />
      </label>

      <fieldset className="danger-zone">
        <legend>{t('purch.st.block')}</legend>
        <label className="check">
          <input type="checkbox" checked={d.isBlocked} disabled={ro || !canBlock} onChange={(e) => set({ isBlocked: e.target.checked })} />
          {t('purch.st.blocked')}
        </label>
        {d.isBlocked && (
          <label className="stacked">
            {t('purch.st.blockReason')}
            <input
              className="cell-input"
              value={d.blockReason}
              disabled={ro || !canBlock}
              maxLength={300}
              aria-invalid={errors.blockReason !== undefined}
              onChange={(e) => set({ blockReason: e.target.value })}
            />
            {fieldError('blockReason')}
          </label>
        )}
        {!canBlock && <p className="muted small">{t('purch.st.blockRight')}</p>}
      </fieldset>

      {canManage && (
        <div className="actions">
          <button type="button" className="btn" disabled={!isDirty || busy} onClick={cancel}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={(!isDirty && version !== null) || busy || Object.keys(errors).length > 0} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
