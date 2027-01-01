import { useEffect, useMemo, useState } from 'react';
import { useForm, useWatch, type FieldErrors, type FieldPath } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { Link, useNavigate } from 'react-router';
import { Plus, Trash2 } from 'lucide-react';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useFormSave } from '../components/recordForms';
import { savedOption } from '../components/savedOption';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useErrorStop } from '../components/useErrorStop';
import { useLeave } from '../components/useLeave';
import { usePreview } from '../components/usePreview';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { useItemLookups } from '../items/itemApi';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { CostTargetSelect } from './CostTargetFields';
import {
  controlDiffers,
  draftOfInvoice,
  emptyInvoiceLine,
  hasShownErrors,
  INVOICE_FIELDS,
  invoiceSchema,
  isEditableInvoice,
  isFromEInvoice,
  keepsRate,
  newInvoiceDraft,
  previewOf,
  remapInvoiceErrors,
  savedLineOf,
  takesWarehouse,
  toSaveInvoice,
  vatKey,
  vatRateOf,
  withItem,
  withoutHiddenVat,
  withVat,
  type InvoiceDraft,
  type InvoiceLineDraft,
  type InvoiceValues,
} from './invoiceForm';
import { InvoiceScreen } from './InvoicePages';
import { invoiceApi, invoiceKeys, invoiceLabel, type InvoiceDetail, type InvoicePreview } from './invoicesApi';
import { moneyText, useOrderSupplierTerms } from './ordersApi';
import { qtyText } from './pricesApi';
import { usePurchaseSettings } from './purchasingApi';
import { SUPPLIER_DOC_NO_MAX } from './receiptsApi';
import { trailKeys } from './trailApi';
import { UomReadError, UomSelect } from './UomSelect';

/** Achiziții › Facturi de furnizor › Factură nouă (FF-MAN; A5 4.2): factura furnizorului care nu vine prin e-Factura, scrisă de mână, în ciornă. */
export function NewInvoicePage() {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/facturi">{t('menu.invoices.purch')}</Link> › {t('purch.invoice.edit.new')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.invoice.edit.new')}</h1>
          <div className="sub2">{t('purch.invoice.edit.subtitle')}</div>
        </div>
      </div>
      <InvoiceForm invoice={null} />
    </div>
  );
}

/** Modificarea ciornei fără linii din alte documente: factura scrisă de mână sau cea din e-Factura fără NIR și comandă (`isEditableInvoice`). */
export function EditInvoicePage() {
  return (
    <InvoiceScreen>
      {(invoice) => {
        const h = invoice.header;
        return (
          <div className="page wide purchasing-page">
            <div className="crumb">
              {t('module.Purchasing')} › <Link to="/achizitii/facturi">{t('menu.invoices.purch')}</Link> ›{' '}
              <Link to={`/achizitii/facturi/${h.id}`}>{invoiceLabel(h.number, h.supplierDocNo)}</Link> › {t('purch.invoice.edit.crumb')}
            </div>
            <div className="head">
              <div>
                <h1>{t('purch.invoice.edit.heading', { number: h.supplierDocNo })}</h1>
                <div className="sub2">{h.partnerName}</div>
              </div>
            </div>
            <InvoiceForm key={h.id} invoice={invoice} />
          </div>
        );
      }}
    </InvoiceScreen>
  );
}

function InvoiceForm({ invoice }: { readonly invoice: InvoiceDetail | null }) {
  const navigate = useNavigate();
  const leave = useLeave();
  const stopped = useErrorStop();
  const allowReceipt = usePurchaseSettings().data?.allowInvoiceWithReceipt === true;
  const user = useCurrentUser();
  const can = (permission: string) => user.data?.permissions.includes(permission) === true;
  const initial = useMemo(() => (invoice === null ? newInvoiceDraft(todayIso()) : draftOfInvoice(invoice)), [invoice]);
  const form = useForm<InvoiceDraft, unknown, InvoiceValues>({ resolver: zodResolver(invoiceSchema), defaultValues: initial });
  const draft = useWatch({ control: form.control }) as InvoiceDraft;
  const { isDirty: dirty, isSubmitted, isSubmitting, errors } = form.formState;
  const { error, setError, send } = useFormSave(form, INVOICE_FIELDS, [invoiceKeys.all, trailKeys.all], remapInvoiceErrors);
  const { markClean } = useUnsavedChanges(dirty);
  // Formularul neatins urmează ciorna recitită. Cel început rămâne pe ecran, cu versiunea lui: serverul refuză dacă altcineva a schimbat între timp factura (UI-18).
  useEffect(() => {
    if (!dirty && form.getValues('rowVersion') !== initial.rowVersion) {
      form.reset(initial);
      setError(undefined);
    }
  }, [dirty, form, initial, setError]);
  const shown = previewOf(draft);
  const preview = usePreview(invoiceKeys.preview, shown, async ({ keys, request }, signal) => {
    const result = await invoiceApi.preview(request, signal);
    return { ...result, byLine: Object.fromEntries(keys.map((key, n) => [key, result.lines[n]?.netAmount])) };
  });
  // Ultimele cote calculate: cât previzualizarea nu reușește sau așteaptă o linie completă, câmpurile lor de TVA rămân pe ecran, cu focusul în ele (UI-12), dar fără sumele
  // vechi.
  const [lastRates, setLastRates] = useState(preview?.vat);
  if (preview != null && preview.vat !== lastRates) setLastRates(preview.vat);
  const rates = preview?.vat ?? lastRates;
  const shownVat = rates?.map(vatKey) ?? [];
  const wrong = isSubmitted && hasShownErrors(errors, shownVat);
  const set = (patch: Partial<InvoiceDraft>) => {
    const names = Object.keys(patch) as FieldPath<InvoiceDraft>[];
    for (const name of names) form.setValue(name, patch[name as keyof InvoiceDraft], { shouldDirty: true });
    // După prima încercare de salvare greșeala se stinge pe loc; datele contabilă și a scadenței țin și de data facturii.
    if (isSubmitted) void form.trigger('documentDate' in patch ? [...names, 'accountingDate', 'dueDate'] : names);
  };
  // Din valorile curente, nu din cele desenate: mai multe linii își completează singure articolul și UM-ul în aceeași randare.
  const setLines = (change: (lines: InvoiceLineDraft[]) => InvoiceLineDraft[]) => set({ lines: change(form.getValues('lines')) });
  const setLine = (key: number, patch: Partial<InvoiceLineDraft>) => setLines((lines) => lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  // Moneda nealeasă e cea pusă de server: a furnizorului, altfel RON. Cine nu vede condițiile furnizorului o află din previzualizare.
  const terms = useOrderSupplierTerms(draft.currencyCode === '' && draft.partnerId !== null ? draft.partnerId : undefined);
  const supplierCurrency = terms.data === undefined ? (preview?.currencyCode ?? '') : (terms.data.currencyCode ?? 'RON');
  /** Ciorna validată, anulată sau legată între timp de alt document nu se mai modifică aici; ce s-a scris rămâne pe ecran până la plecare. */
  const locked = invoice !== null && !isEditableInvoice(invoice);

  const submit = form.handleSubmit(
    async (values) => {
      if (stopped(false)) return;
      const saved = await send(
        () => invoiceApi.save(toSaveInvoice(values)),
        () => markClean(),
        ({ warnings }) => [t('purch.invoice.edit.saved'), ...warnings].join(' '),
      );
      if (saved !== undefined) void navigate(`/achizitii/facturi/${saved.id}`);
    },
    () => void stopped(true),
  );
  const save = () => {
    form.setValue('vat', withoutHiddenVat(form.getValues('vat'), shownVat), { shouldDirty: true });
    return submit();
  };

  const lockedBanner = locked && <p className="banner warn">{t('purch.invoice.edit.locked')}</p>;
  if (locked && !dirty) return lockedBanner;
  return (
    <>
      {lockedBanner}
      {!locked && invoice?.header.approvalStatus === 2 && <p className="banner warn">{t('purch.invoice.edit.approved')}</p>}
      {isFromEInvoice(draft) && <p className="banner info">{t('purch.invoice.edit.fromSpv')}</p>}
      <InvoiceHeaderFields
        draft={draft}
        currency={draft.currencyCode === '' ? supplierCurrency : draft.currencyCode}
        withWarehouse={can('Inv.Warehouse.View') && takesWarehouse(invoice, allowReceipt)}
        savedWarehouseId={invoice?.header.warehouseId ?? null}
        errors={errors}
        onChange={set}
      />
      <section className="card">
        <h2>
          {t('purch.order.tab.lines')} ({draft.lines.length})
        </h2>
        <table className="simple inline-table order-lines invoice-lines">
          <thead>
            <tr>
              <th scope="col" className="num c-no">
                {t('purch.order.col.no')}
              </th>
              <th scope="col" className="c-item">
                {t('purch.receipt.col.item')}
              </th>
              <th scope="col" className="c-uom">
                {t('purch.receipt.col.uom')}
              </th>
              <th scope="col" className="num c-qty">
                {t('purch.invoice.col.qty')}
              </th>
              <th scope="col" className="num c-price">
                {t('purch.invoice.edit.price')}
              </th>
              <th scope="col" className="num c-disc">
                {t('purch.order.edit.discount')}
              </th>
              <th scope="col" className="c-vat">
                {t('purch.invoice.edit.vatRate')}
              </th>
              <th scope="col" className="num c-value">
                {t('purch.invoice.col.net')}
              </th>
              <th scope="col" className="c-cost">
                {t('purch.invoice.edit.costTarget')}
              </th>
              <th scope="col" className="c-del">
                <span className="sr-only">{t('purch.price.removeLine')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((l, index) => (
              <InvoiceLineRow
                key={l.key}
                number={index + 1}
                line={l}
                value={preview?.byLine[l.key]}
                keepRate={keepsRate(isFromEInvoice(draft), l)}
                errors={errors.lines?.[index]}
                onChange={(patch) => setLine(l.key, patch)}
                onRemove={() => setLines((lines) => lines.filter((x) => x.key !== l.key))}
              />
            ))}
          </tbody>
        </table>
        {draft.lines.length === 0 && errors.lines?.message !== undefined && (
          <p className="field-error" role="alert">
            {errors.lines.message}
          </p>
        )}
        <UomReadError itemIds={draft.lines.map((l) => l.itemId)} />
        <AddLines
          onGrid={(added) =>
            setLines((lines) =>
              withGridLines(
                lines,
                added.map((g) => ({ ...emptyInvoiceLine(), ...g })),
                emptyInvoiceLine(),
              ),
            )
          }
        >
          <button type="button" className="btn ghost add-line" onClick={() => setLines((lines) => [...lines, emptyInvoiceLine()])}>
            <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
          </button>
        </AddLines>
      </section>
      <InvoiceTotals
        draft={draft}
        preview={preview}
        rates={rates}
        waiting={shown === null}
        errors={errors.vat}
        onVat={(v, text) => set({ vat: withVat(form.getValues('vat'), v, text) })}
      />
      <section className="card">
        <ErrorBanner message={error} />
        {wrong && (
          <p className="field-error" role="alert">
            {t('purch.price.err.fix')}
          </p>
        )}
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            disabled={isSubmitting}
            onClick={() => leave(draft.id === null ? '/achizitii/facturi' : `/achizitii/facturi/${draft.id}`)}
          >
            {t('common.cancel')}
          </button>
          {can('Purch.Invoice.Edit') && (
            <button type="button" className="btn primary" disabled={isSubmitting || !dirty || locked} onClick={() => void save()}>
              {t('common.save')}
            </button>
          )}
        </div>
      </section>
    </>
  );
}

/** Antetul: furnizorul cu numărul facturii, datele, moneda cu totalul de control, gestiunea cu observațiile. Cele venite din e-Factura sunt numai citite. */
function InvoiceHeaderFields({
  draft,
  currency,
  withWarehouse,
  savedWarehouseId,
  errors,
  onChange,
}: {
  readonly draft: InvoiceDraft;
  /** Cea aleasă sau a furnizorului; goală cât nu se știe. */
  readonly currency: string;
  readonly withWarehouse: boolean;
  /** Gestiunea de pe ciornă: rămâne în listă și după alegerea alteia, și pentru cine nu are drept pe ea. */
  readonly savedWarehouseId: number | null;
  readonly errors: FieldErrors<InvoiceDraft>;
  readonly onChange: (patch: Partial<InvoiceDraft>) => void;
}) {
  const currencies = useCurrencies();
  const fixed = isFromEInvoice(draft);
  const errorOf = (field: (typeof INVOICE_FIELDS)[number]) =>
    errors[field] === undefined ? null : (
      <span className="field-error" role="alert">
        {errors[field].message}
      </span>
    );
  // Serverul citește gestiunea lipsă de pe o ciornă ca „neschimbată”, deci ciorna care face recepția o poate schimba, nu scoate.
  const receives = draft.id !== null;
  return (
    <section className="card">
      <div className="order-header">
        <div className="form-grid order-group">
          <label>
            {t('purch.order.edit.supplier')}
            {fixed ? (
              <input className="cell-input" value={draft.partnerName} disabled readOnly />
            ) : (
              <PartnerPicker
                value={draft.partnerId === null ? undefined : { id: draft.partnerId, name: draft.partnerName }}
                placeholder={t('purch.order.edit.supplier')}
                onChange={(p) => onChange({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
              />
            )}
            {errorOf('partnerId')}
          </label>
          <label>
            {t('purch.invoice.edit.docNo')}
            <input
              className="cell-input"
              value={draft.supplierDocNo}
              maxLength={SUPPLIER_DOC_NO_MAX}
              disabled={fixed}
              onChange={(e) => onChange({ supplierDocNo: e.target.value })}
            />
            {errorOf('supplierDocNo')}
          </label>
        </div>
        <div className="form-grid order-group">
          <label>
            {t('purch.invoice.edit.documentDate')}
            <DateInput
              value={draft.documentDate}
              required
              disabled={fixed}
              onChange={(v) => onChange({ documentDate: v })}
              aria-label={t('purch.invoice.edit.documentDate')}
            />
            {errorOf('documentDate')}
          </label>
          <label>
            {t('purch.invoice.edit.receivedDate')}
            <DateInput value={draft.receivedDate} onChange={(v) => onChange({ receivedDate: v })} aria-label={t('purch.invoice.edit.receivedDate')} />
          </label>
        </div>
        <div className="form-grid order-group">
          <label>
            {t('purch.invoice.edit.accountingDate')}
            <DateInput value={draft.accountingDate} onChange={(v) => onChange({ accountingDate: v })} aria-label={t('purch.invoice.edit.accountingDate')} />
            <span className="muted small">{t('purch.invoice.edit.accountingDateHint')}</span>
            {errorOf('accountingDate')}
          </label>
          <label>
            {t('purch.invoice.edit.dueDate')}
            <DateInput value={draft.dueDate} onChange={(v) => onChange({ dueDate: v })} aria-label={t('purch.invoice.edit.dueDate')} />
            <span className="muted small">{t('purch.invoice.edit.dueDateHint')}</span>
            {errorOf('dueDate')}
          </label>
        </div>
        <div className="form-grid order-group">
          <label>
            {t('purch.order.edit.currency')}
            <select className="cell-input" value={currency} disabled={fixed} onChange={(e) => onChange({ currencyCode: e.target.value })}>
              {currency === '' && <option value="">{t('purch.invoice.edit.supplierCurrency')}</option>}
              {currencyOptions(currencies.data, currency).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('purch.invoice.edit.controlTotal')}
            <input
              className="cell-input num"
              inputMode="decimal"
              aria-label={t('purch.invoice.edit.controlTotal')}
              aria-invalid={errors.controlTotal !== undefined}
              value={draft.controlTotal}
              disabled={fixed}
              onChange={(e) => onChange({ controlTotal: e.target.value })}
            />
            <span className="muted small">{t('purch.invoice.edit.controlTotalHint')}</span>
            {errorOf('controlTotal')}
          </label>
        </div>
      </div>
      <div className="form-grid order-notes">
        {withWarehouse && (
          <label>
            {t('purch.inbox.receive')}
            <WarehouseSelect
              allowAll={false}
              canClear={!receives}
              value={draft.warehouseId ?? undefined}
              saved={savedWarehouseId === null ? null : { id: savedWarehouseId, label: `#${savedWarehouseId}` }}
              onChange={(id) => onChange({ warehouseId: id ?? null })}
              label={t('purch.inbox.receive')}
            />
            <span className="muted small">{t(receives ? 'purch.invoice.edit.warehouseKept' : 'purch.inbox.receive.hint')}</span>
          </label>
        )}
        <label>
          {t('purch.receipt.manual.notes')}
          <textarea className="cell-input" rows={2} maxLength={500} value={draft.notes} onChange={(e) => onChange({ notes: e.target.value })} />
        </label>
      </div>
    </section>
  );
}

function InvoiceLineRow({
  number,
  line: l,
  value,
  keepRate,
  errors,
  onChange,
  onRemove,
}: {
  readonly number: number;
  readonly line: InvoiceLineDraft;
  readonly value: string | undefined;
  /** Cota rămâne și cu alt articol (`keepsRate`). */
  readonly keepRate: boolean;
  readonly errors: NonNullable<FieldErrors<InvoiceDraft>['lines']>[number] | undefined;
  readonly onChange: (patch: Partial<InvoiceLineDraft>) => void;
  readonly onRemove: () => void;
}) {
  const rates = useItemLookups().data?.vatRates ?? [];
  // Selectorul își declanșează onChange și la montare: aceeași variantă doar completează articolul, fără să golească UM-ul.
  const pick = (v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (v.itemId !== undefined && v.itemId !== l.itemId) onChange({ itemId: v.itemId });
      return;
    }
    onChange(withItem(l, v, keepRate));
  };
  return (
    <tr>
      <td className="num line-no">{number}</td>
      <td>
        <VariantPicker kind="all" value={l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }} onChange={pick} />
        {errors?.itemVariantId !== undefined && (
          <span className="field-error" role="alert">
            {errors.itemVariantId.message}
          </span>
        )}
      </td>
      <td>
        <UomSelect
          itemId={l.itemId}
          value={l.uomId}
          invalid={errors?.uomId !== undefined}
          label={t('purch.receipt.col.uom')}
          onChange={(id) => onChange({ uomId: id })}
        />
      </td>
      <td className="num">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={l.qty}
          aria-label={t('purch.invoice.col.qty')}
          aria-invalid={errors?.qty !== undefined}
          onChange={(e) => onChange({ qty: e.target.value })}
        />
      </td>
      <td className="num">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={l.unitPrice}
          aria-label={t('purch.invoice.edit.price')}
          aria-invalid={errors?.unitPrice !== undefined}
          onChange={(e) => onChange({ unitPrice: e.target.value })}
        />
      </td>
      <td className="num">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={l.discountPct}
          aria-label={t('purch.order.edit.discount')}
          aria-invalid={errors?.discountPct !== undefined}
          onChange={(e) => onChange({ discountPct: e.target.value })}
        />
      </td>
      <td>
        <select
          className="cell-input"
          aria-label={t('purch.invoice.edit.vatRate')}
          value={vatRateOf(l) ?? ''}
          onChange={(e) => onChange({ vatRateId: e.target.value === '' ? null : Number(e.target.value) })}
        >
          {/* Linia salvată are mereu cota ei; cota lăsată serverului e numai a liniei noi. Cotele vechi rămân în listă, pentru facturile din vremea lor. */}
          {savedLineOf(l) === null && <option value="">{t('purch.invoice.edit.itemRate')}</option>}
          {rates.map((r) => (
            <option key={r.id} value={r.id} title={r.name}>
              {r.code} · {qtyText(r.percent)}%
            </option>
          ))}
        </select>
      </td>
      <td className="num line-value">{value === undefined ? '—' : moneyText(value)}</td>
      <td>
        <div className="cost-targets">
          <CostTargetSelect
            kind="COST_CENTER"
            label={t('purch.cat.rule.costCenter')}
            value={l.costCenterId}
            saved={savedOption(l.saved?.costCenterId ?? l.costCenterId, l.saved?.costCenterCode)}
            onChange={(costCenterId) => onChange({ costCenterId })}
          />
          <CostTargetSelect
            kind="PROJECT"
            label={t('purch.cat.rule.project')}
            value={l.projectId}
            saved={savedOption(l.saved?.projectId ?? l.projectId, l.saved?.projectCode)}
            onChange={(projectId) => onChange({ projectId })}
          />
        </div>
      </td>
      <td>
        <button type="button" className="icon-btn" aria-label={t('purch.price.removeLine')} onClick={onRemove}>
          <Trash2 size={16} aria-hidden="true" />
        </button>
      </td>
    </tr>
  );
}

/** Totalurile calculate de server din ce e scris, cu TVA-ul fiecărei cote de corectat după factura furnizorului, și diferența față de totalul de control. */
function InvoiceTotals({
  draft,
  preview,
  rates,
  waiting,
  errors,
  onVat,
}: {
  readonly draft: InvoiceDraft;
  readonly preview: InvoicePreview | null | undefined;
  /** Cotele afișate: ale previzualizării sau, cât ea lipsește, ultimele calculate. */
  readonly rates: InvoicePreview['vat'] | undefined;
  /** Nu e încă nimic de calculat: lipsește furnizorul, data sau orice linie completă. */
  readonly waiting: boolean;
  readonly errors: FieldErrors<InvoiceDraft>['vat'];
  readonly onVat: (v: InvoicePreview['vat'][number], text: string) => void;
}) {
  const status = preview == null && (
    <p className="muted" role="status">
      {t(waiting ? 'purch.invoice.edit.previewWaits' : preview === null ? 'purch.invoice.edit.previewFailed' : 'app.loading')}
    </p>
  );
  if (rates === undefined) return status;
  const amount = (value: string) => (preview == null ? '—' : moneyText(value));
  return (
    <section className="card">
      <h2>{t('purch.invoice.vatTitle')}</h2>
      <table className="simple inline-table invoice-vat">
        <thead>
          <tr>
            <th scope="col">{t('purch.invoice.edit.vatRate')}</th>
            <th scope="col" className="num">
              {t('purch.invoice.col.base')}
            </th>
            <th scope="col" className="num">
              {t('purch.invoice.edit.vatCalculated')}
            </th>
            <th scope="col" className="num">
              {t('purch.invoice.edit.vatDocument')}
            </th>
          </tr>
        </thead>
        <tbody>
          {rates.map((v) => {
            const pct = qtyText(v.vatPercent);
            return (
              <tr key={vatKey(v)}>
                <td>
                  {pct}% <span className="muted small">{v.vatOperationType}</span>
                </td>
                <td className="num">{amount(v.baseAmount)}</td>
                <td className="num">{amount(v.vatCalculated)}</td>
                <td className="num">
                  {v.isReverseCharge ? (
                    <span className="muted small">{t('purch.invoice.edit.reverseCharge')}</span>
                  ) : (
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      aria-label={t('purch.invoice.edit.vatDocumentOf', { pct })}
                      aria-invalid={errors?.[vatKey(v)] !== undefined}
                      placeholder={amount(v.vatCalculated)}
                      value={draft.vat[vatKey(v)]?.text ?? ''}
                      onChange={(e) => onVat(v, e.target.value)}
                    />
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {status}
      {preview != null && <PreviewedTotals draft={draft} preview={preview} />}
    </section>
  );
}

/** Totalurile din previzualizare, în moneda ei. */
function PreviewedTotals({ draft, preview }: { readonly draft: InvoiceDraft; readonly preview: InvoicePreview }) {
  const { currencyCode: currency, lines } = preview;
  const total = moneyText(preview.totalAmount);
  return (
    <>
      <p className="order-total">{t('purch.invoice.edit.totals', { net: moneyText(preview.netAmount), vat: moneyText(preview.vatAmount), total, currency })}</p>
      {lines.length < draft.lines.length && (
        <p className="muted small">{t('purch.invoice.edit.partial', { count: lines.length, lines: draft.lines.length })}</p>
      )}
      {controlDiffers(draft, preview) && (
        <p className="banner warn" role="status">
          {t('purch.invoice.controlDiffers', { control: draft.controlTotal.trim(), total, currency })}
        </p>
      )}
    </>
  );
}
