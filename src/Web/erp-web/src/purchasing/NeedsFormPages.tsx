import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import {
  ITEM_KINDS,
  PRIORITIES,
  addSupplier,
  emptyFormLine,
  hasErrors,
  toSaveQuotation,
  toSaveRequest,
  toSaveRfq,
  validateQuotation,
  validateRequest,
  validateRfq,
  wrongContact,
  type FormErrors,
  type FormLine,
  type LineError,
  type QuotationHeader,
  type RequestHeader,
  type RfqHeader,
  type RfqSupplier,
} from './needsForms';
import { RequestStatus, needsApi, needsKeys, useRequest, type RequestDetail } from './needsApi';
import { SUPPLIER_EMAIL_MAX, problemText } from './purchasingApi';
import { UomSelect } from './UomSelect';

// Formularele A2 (02.04 A2 3.1, 3.4, 3.5; machetele a2-01, a2-03, a2-04): referatul (nou sau ciorna proprie), cererea de ofertă manuală CO-MAN și
// oferta manuală OF-MAN. Serverul rămâne autoritatea pentru UM-ul din set, prețul estimat propus, serie și aprobare.

type Mode = 'request' | 'rfq' | 'quotation';

const signature = (value: unknown) => JSON.stringify(value, (k, v: unknown) => (k === 'key' || k === 'itemId' ? undefined : v));

function Required({ show }: { readonly show: boolean }) {
  return show ? (
    <span className="field-error" role="alert">
      {t('common.required')}
    </span>
  ) : null;
}

/** Liniile unui formular A2: varianta din catalog sau (la referat și la cerere) descrierea liberă cu UM-ul; coloanele depind de document. */
function LinesEditor({
  mode,
  lines,
  onChange,
  errors,
  showErrors,
}: {
  readonly mode: Mode;
  readonly lines: readonly FormLine[];
  readonly onChange: (lines: readonly FormLine[]) => void;
  readonly errors: ReadonlyMap<number, LineError>;
  readonly showErrors: boolean;
}) {
  const freeText = mode !== 'quotation';
  const setLine = (key: number, patch: Partial<FormLine>) => onChange(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  // Selectorul își declanșează onChange și la montare: aceeași variantă doar completează articolul, fără să golească UM-ul.
  const pickVariant = (l: FormLine, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (l.itemId !== (v.itemId ?? null)) setLine(l.key, { itemId: v.itemId ?? null });
      return;
    }
    setLine(l.key, { itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', uomId: null });
  };
  const priceLabel: TextKey = mode === 'request' ? 'purch.form.col.estimated' : mode === 'rfq' ? 'purch.form.col.estimatedRon' : 'purch.quote.price';
  const notesLabel: TextKey = mode === 'rfq' ? 'purch.form.col.specification' : 'purch.form.col.notes';
  return (
    <>
      <table className="simple inline-table order-lines">
        <thead>
          <tr>
            <th scope="col">{t('purch.quote.item')}</th>
            <th scope="col">{t('purch.receipt.col.uom')}</th>
            <th scope="col" className="num">
              {t('purch.quote.qty')}
            </th>
            <th scope="col" className="num">
              {t(priceLabel)}
            </th>
            {mode === 'quotation' && (
              <>
                <th scope="col" className="num">
                  {t('purch.quote.discount')}
                </th>
                <th scope="col" className="num">
                  {t('purch.quote.lead')}
                </th>
              </>
            )}
            <th scope="col">{t(notesLabel)}</th>
            <th scope="col">
              <span className="sr-only">{t('purch.price.removeLine')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => {
            const e = showErrors ? errors.get(l.key) : undefined;
            const free = l.itemVariantId === null;
            return (
              <tr key={l.key} className={e === undefined ? '' : 'invalid'}>
                <td>
                  <VariantPicker value={free ? undefined : { id: l.itemVariantId ?? 0, label: l.variantLabel }} onChange={(v) => pickVariant(l, v)} />
                  {freeText && free && (
                    <div className="inline-fields">
                      <input
                        className="cell-input"
                        value={l.description}
                        maxLength={300}
                        placeholder={t('purch.form.freeText')}
                        aria-label={t('purch.form.freeText')}
                        aria-invalid={e?.variant === true}
                        onChange={(ev) => setLine(l.key, { description: ev.target.value })}
                      />
                      {mode === 'request' && (
                        <select
                          className="cell-input"
                          value={l.itemKind}
                          aria-label={t('purch.form.itemKind')}
                          onChange={(ev) => setLine(l.key, { itemKind: Number(ev.target.value) })}
                        >
                          {ITEM_KINDS.map((k) => (
                            <option key={k} value={k}>
                              {t(`purch.form.itemKind.${k}` as TextKey)}
                            </option>
                          ))}
                        </select>
                      )}
                    </div>
                  )}
                  {!freeText && e?.variant === true && (
                    <span className="field-error" role="alert">
                      {t('purch.form.err.variant')}
                    </span>
                  )}
                </td>
                <td>
                  <UomSelect
                    itemId={l.itemId}
                    value={l.uomId}
                    invalid={e?.uom === true}
                    label={t('purch.receipt.col.uom')}
                    onChange={(id) => setLine(l.key, { uomId: id })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.qty}
                    aria-label={t('purch.quote.qty')}
                    aria-invalid={e?.qty === true}
                    onChange={(ev) => setLine(l.key, { qty: ev.target.value })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.price}
                    aria-label={t(priceLabel)}
                    aria-invalid={e?.price === true}
                    placeholder={mode === 'request' && !free ? t('purch.order.edit.proposed') : undefined}
                    onChange={(ev) => setLine(l.key, { price: ev.target.value })}
                  />
                </td>
                {mode === 'quotation' && (
                  <>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.discountPct}
                        aria-label={t('purch.quote.discount')}
                        aria-invalid={e?.discount === true}
                        onChange={(ev) => setLine(l.key, { discountPct: ev.target.value })}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="cell-input num"
                        inputMode="numeric"
                        value={l.leadTimeDays}
                        aria-label={t('purch.quote.lead')}
                        aria-invalid={e?.lead === true}
                        onChange={(ev) => setLine(l.key, { leadTimeDays: ev.target.value })}
                      />
                    </td>
                  </>
                )}
                <td>
                  <input
                    className="cell-input"
                    value={l.notes}
                    maxLength={mode === 'rfq' ? 1000 : 500}
                    aria-label={t(notesLabel)}
                    onChange={(ev) => setLine(l.key, { notes: ev.target.value })}
                  />
                </td>
                <td>
                  <button
                    type="button"
                    className="icon-btn"
                    aria-label={t('purch.price.removeLine')}
                    onClick={() => onChange(lines.filter((x) => x.key !== l.key))}
                  >
                    <Trash2 size={16} aria-hidden="true" />
                  </button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <button type="button" className="btn ghost add-line" onClick={() => onChange([...lines, emptyFormLine()])}>
        <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
      </button>
    </>
  );
}

function FormFooter<F extends string>({
  errors,
  showErrors,
  error,
  busy,
  cancelTo,
  onSave,
}: {
  readonly errors: FormErrors<F>;
  readonly showErrors: boolean;
  readonly error: string | undefined;
  readonly busy: boolean;
  readonly cancelTo: string;
  readonly onSave: () => void;
}) {
  const leave = useLeave();
  return (
    <>
      {showErrors && errors.header.lines === true && (
        <p className="field-error" role="alert">
          {t('purch.order.edit.err.noLines')}
        </p>
      )}
      <ErrorBanner message={error} />
      {showErrors && hasErrors(errors) && (
        <p className="field-error" role="alert">
          {t('purch.price.err.fix')}
        </p>
      )}
      <div className="actions">
        <button type="button" className="btn ghost" onClick={() => leave(cancelTo)}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={onSave}>
          {t('common.save')}
        </button>
      </div>
    </>
  );
}

// ── Referatul ────────────────────────────────────────────────────────────────

const requestLines = (d: RequestDetail): FormLine[] =>
  d.lines.map((l) => ({
    ...emptyFormLine(),
    itemVariantId: l.itemVariantId ?? null,
    variantLabel: l.itemVariantId == null ? '' : `${l.variantCode ?? ''} · ${l.variantName ?? ''}`,
    description: l.description ?? '',
    itemKind: l.itemKind,
    uomId: l.uomId,
    qty: l.qty.replace('.', ','),
    price: l.estimatedPriceSource === 4 ? l.estimatedUnitPrice.replace('.', ',') : '',
    notes: l.notes ?? '',
  }));

/** Achiziții › Referate › Referat nou (a2-01): ciorna solicitantului; se trimite la aprobare din fișă. */
export function NewPurchaseRequestPage() {
  const [initial] = useState<RequestHeader>(() => ({ neededBy: todayIso(), priority: 1, warehouseId: null, justification: '' }));
  return <RequestForm id={null} rowVersion={null} initialHeader={initial} initialLines={[emptyFormLine()]} />;
}

/** Achiziții › Referate › editarea ciornei proprii (a2-01). */
export function EditPurchaseRequestPage() {
  const id = Number(useParams().id);
  const detail = useRequest(Number.isInteger(id) && id > 0 ? id : undefined);
  if (detail.data === undefined)
    return (
      <div className="page">
        {detail.isError ? <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} /> : <p className="muted">{t('app.loading')}</p>}
      </div>
    );
  const h = detail.data.header;
  if (h.status !== RequestStatus.draft)
    return (
      <div className="page">
        <p className="banner warn">{t('purch.form.notDraft')}</p>
      </div>
    );
  return (
    <RequestForm
      key={h.id}
      id={h.id}
      rowVersion={h.rowVersion}
      initialHeader={{ neededBy: h.neededBy, priority: h.priority, warehouseId: h.warehouseId ?? null, justification: h.justification ?? '' }}
      initialLines={requestLines(detail.data)}
    />
  );
}

function RequestForm({
  id,
  rowVersion,
  initialHeader,
  initialLines,
}: {
  readonly id: number | null;
  readonly rowVersion: string | null;
  readonly initialHeader: RequestHeader;
  readonly initialLines: readonly FormLine[];
}) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const [header, setHeader] = useState(initialHeader);
  const [lines, setLines] = useState(initialLines);
  // Versiunea de la care pornește ce e pe ecran: dacă altcineva schimbă ciorna cât se scrie aici, serverul refuză salvarea.
  const [opened, setOpened] = useState(() => ({ rowVersion, text: signature({ initialHeader, initialLines }) }));
  const [showErrors, setShowErrors] = useState(false);
  const { busy, error, run } = useServerAction(needsKeys.all);
  const isDirty = signature({ initialHeader: header, initialLines: lines }) !== opened.text;
  const { markClean } = useUnsavedChanges(isDirty);
  if (rowVersion !== opened.rowVersion && !isDirty) {
    // Ajustare la randare (UI-19): formularul neatins ia ciorna recitită, cu tot cu versiunea ei.
    setOpened({ rowVersion, text: signature({ initialHeader, initialLines }) });
    setHeader(initialHeader);
    setLines(initialLines);
  }
  const errors = validateRequest(header, lines);
  const set = (patch: Partial<RequestHeader>) => setHeader({ ...header, ...patch });
  const save = async () => {
    setShowErrors(true);
    if (stopped(hasErrors(errors))) return;
    let savedId = 0;
    const done = await run(
      () => needsApi.saveRequest(toSaveRequest(id, header, lines, opened.rowVersion)),
      'purch.form.requestSaved',
      (saved) => {
        savedId = saved.id;
        markClean();
      },
    );
    if (done === true) void navigate(`/achizitii/referate/${String(savedId)}`);
  };
  const title = id === null ? t('purch.form.newRequest') : t('purch.form.editRequest');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/referate">{t('menu.purchaseRequests')}</Link> › {title}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          <div className="sub2">{t('purch.form.requestSubtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('purch.req.neededBy')}
            <DateInput value={header.neededBy} required onChange={(v) => set({ neededBy: v })} aria-label={t('purch.req.neededBy')} />
            <Required show={showErrors && errors.header.neededBy === true} />
          </label>
          <label>
            {t('purch.form.priority')}
            <select className="cell-input" value={header.priority} onChange={(e) => set({ priority: Number(e.target.value) })}>
              {PRIORITIES.map((p) => (
                <option key={p} value={p}>
                  {t(`purch.form.priority.${p}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('purch.order.edit.warehouse')}
            <WarehouseSelect
              allowAll
              value={header.warehouseId ?? undefined}
              onChange={(w) => set({ warehouseId: w ?? null })}
              label={t('purch.order.edit.warehouse')}
            />
          </label>
          <label className="half">
            {t('purch.form.justification')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={header.justification} onChange={(e) => set({ justification: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('purch.receipt.tab.lines')} ({lines.length})
        </h2>
        <LinesEditor mode="request" lines={lines} onChange={setLines} errors={errors.lines} showErrors={showErrors} />
        <p className="muted small">{t('purch.form.requestHint')}</p>
        <FormFooter
          errors={errors}
          showErrors={showErrors}
          error={error}
          busy={busy}
          cancelTo={id === null ? '/achizitii/referate' : `/achizitii/referate/${String(id)}`}
          onSave={() => void save()}
        />
      </section>
    </div>
  );
}

// ── Cererea de ofertă manuală ────────────────────────────────────────────────

/** Achiziții › Cereri de ofertă › Cerere nouă (CO-MAN, a2-03): liniile și furnizorii invitați; se trimite din fișă. */
export function NewRfqPage() {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const currencies = useCurrencies();
  const [initialHeader] = useState<RfqHeader>(() => ({
    responseDueAt: '',
    deliveryWarehouseId: null,
    deliveryDate: '',
    currencyCode: 'RON',
    incoterm: '',
    message: '',
  }));
  const [header, setHeader] = useState(initialHeader);
  const [lines, setLines] = useState<readonly FormLine[]>(() => [emptyFormLine()]);
  const [suppliers, setSuppliers] = useState<readonly RfqSupplier[]>([]);
  const [showErrors, setShowErrors] = useState(false);
  const { busy, error, run } = useServerAction(needsKeys.rfqs);
  const { markClean } = useUnsavedChanges(
    suppliers.length > 0 || signature({ header, lines }) !== signature({ header: initialHeader, lines: [emptyFormLine()] }),
  );
  const errors = validateRfq(header, lines, suppliers);
  const set = (patch: Partial<RfqHeader>) => setHeader({ ...header, ...patch });
  const save = async () => {
    setShowErrors(true);
    if (stopped(hasErrors(errors))) return;
    let savedId = 0;
    const done = await run(
      () => needsApi.saveRfq(toSaveRfq(header, lines, suppliers)),
      'purch.form.rfqSaved',
      (id) => {
        savedId = id;
        markClean();
      },
    );
    if (done === true) void navigate(`/achizitii/cereri-oferta/${String(savedId)}`);
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/cereri-oferta">{t('menu.rfqs')}</Link> › {t('purch.form.newRfq')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.form.newRfq')}</h1>
          <div className="sub2">{t('purch.form.rfqSubtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('purch.rfq.due')}
            <DateInput value={header.responseDueAt} onChange={(v) => set({ responseDueAt: v })} aria-label={t('purch.rfq.due')} />
            {showErrors && errors.header.responseDueAt === true && (
              <span className="field-error" role="alert">
                {t('purch.form.err.due')}
              </span>
            )}
          </label>
          <label>
            {t('purch.form.deliveryDate')}
            <DateInput value={header.deliveryDate} onChange={(v) => set({ deliveryDate: v })} aria-label={t('purch.form.deliveryDate')} />
          </label>
          <label>
            {t('purch.order.edit.warehouse')}
            <WarehouseSelect
              allowAll
              value={header.deliveryWarehouseId ?? undefined}
              onChange={(w) => set({ deliveryWarehouseId: w ?? null })}
              label={t('purch.order.edit.warehouse')}
            />
          </label>
          <label>
            {t('purch.order.edit.currency')}
            <select className="cell-input" value={header.currencyCode} onChange={(e) => set({ currencyCode: e.target.value })}>
              {currencyOptions(currencies.data, header.currencyCode).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
          </label>
          <label>
            Incoterm
            <input className="cell-input" value={header.incoterm} maxLength={3} onChange={(e) => set({ incoterm: e.target.value.toUpperCase() })} />
          </label>
          <label className="half">
            {t('purch.form.message')}
            <textarea className="cell-input" rows={2} maxLength={2000} value={header.message} onChange={(e) => set({ message: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('purch.rfq.suppliers')} ({suppliers.length})
        </h2>
        <div className="toolbar">
          <PartnerPicker
            value={undefined}
            placeholder={t('purch.form.addSupplier')}
            onChange={(p) => {
              if (p !== undefined) setSuppliers(addSupplier(suppliers, { partnerId: p.id, partnerName: p.name, contactEmail: '' }));
            }}
          />
        </div>
        {suppliers.length > 0 && (
          <table className="simple inline-table">
            <thead>
              <tr>
                <th scope="col">{t('purch.quote.supplier')}</th>
                <th scope="col">{t('purch.form.contactEmail')}</th>
                <th scope="col">
                  <span className="sr-only">{t('purch.form.removeSupplier')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {suppliers.map((s) => (
                <tr key={s.partnerId}>
                  <td>{s.partnerName}</td>
                  <td>
                    <input
                      className="cell-input"
                      type="email"
                      value={s.contactEmail}
                      maxLength={SUPPLIER_EMAIL_MAX}
                      placeholder={t('purch.form.contactDefault')}
                      aria-label={t('purch.form.contactEmail')}
                      aria-invalid={showErrors && wrongContact(s)}
                      onChange={(e) => setSuppliers(suppliers.map((x) => (x.partnerId === s.partnerId ? { ...x, contactEmail: e.target.value } : x)))}
                    />
                    {showErrors && wrongContact(s) && (
                      <span className="field-error" role="alert">
                        {t('validation.email')}
                      </span>
                    )}
                  </td>
                  <td>
                    <button
                      type="button"
                      className="icon-btn"
                      aria-label={t('purch.form.removeSupplier')}
                      onClick={() => setSuppliers(suppliers.filter((x) => x.partnerId !== s.partnerId))}
                    >
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {showErrors && errors.header.suppliers === true && (
          <p className="field-error" role="alert">
            {t('purch.form.err.suppliers')}
          </p>
        )}
      </section>
      <section className="card">
        <h2>
          {t('purch.receipt.tab.lines')} ({lines.length})
        </h2>
        <LinesEditor mode="rfq" lines={lines} onChange={setLines} errors={errors.lines} showErrors={showErrors} />
        <p className="muted small">{t('purch.form.rfqHint')}</p>
        <FormFooter errors={errors} showErrors={showErrors} error={error} busy={busy} cancelTo="/achizitii/cereri-oferta" onSave={() => void save()} />
      </section>
    </div>
  );
}

// ── Oferta manuală ───────────────────────────────────────────────────────────

/** Achiziții › Oferte › Ofertă manuală (OF-MAN, a2-04): oferta primită fără cerere, înregistrată direct (cu numărul OF). */
export function NewQuotationPage() {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const currencies = useCurrencies();
  const [initialHeader] = useState<QuotationHeader>(() => ({
    partnerId: null,
    partnerName: '',
    supplierReference: '',
    quoteDate: todayIso(),
    validUntil: '',
    currencyCode: 'RON',
    paymentTermDays: '',
    leadTimeDays: '',
    incoterm: '',
    incotermPlace: '',
    freight: '',
    minOrder: '',
    notes: '',
  }));
  const [header, setHeader] = useState(initialHeader);
  const [lines, setLines] = useState<readonly FormLine[]>(() => [emptyFormLine()]);
  const [showErrors, setShowErrors] = useState(false);
  const { busy, error, run } = useServerAction(needsKeys.all);
  const { markClean } = useUnsavedChanges(signature({ header, lines }) !== signature({ header: initialHeader, lines: [emptyFormLine()] }));
  const errors = validateQuotation(header, lines);
  const set = (patch: Partial<QuotationHeader>) => setHeader({ ...header, ...patch });
  const bad = (key: keyof typeof errors.header) => showErrors && errors.header[key] === true;
  const save = async () => {
    setShowErrors(true);
    if (stopped(hasErrors(errors))) return;
    let savedId = 0;
    const done = await run(
      () => needsApi.saveQuotation(toSaveQuotation(header, lines)),
      (saved) => t('purch.form.quotationSaved', { number: saved.number ?? '' }),
      (saved) => {
        savedId = saved.id;
        markClean();
      },
    );
    if (done === true) void navigate(`/achizitii/oferte/${String(savedId)}`);
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/oferte">{t('menu.quotations')}</Link> › {t('purch.form.newQuotation')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.form.newQuotation')}</h1>
          <div className="sub2">{t('purch.form.quotationSubtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('purch.quote.supplier')}
            <PartnerPicker
              value={header.partnerId === null ? undefined : { id: header.partnerId, name: header.partnerName }}
              placeholder={t('purch.quote.supplier')}
              onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
            />
            <Required show={bad('partnerId')} />
          </label>
          <label>
            {t('purch.form.supplierReference')}
            <input className="cell-input" value={header.supplierReference} maxLength={50} onChange={(e) => set({ supplierReference: e.target.value })} />
          </label>
          <label>
            {t('purch.quote.date')}
            <DateInput value={header.quoteDate} required onChange={(v) => set({ quoteDate: v })} aria-label={t('purch.quote.date')} />
            <Required show={bad('quoteDate')} />
          </label>
          <label>
            {t('purch.form.validUntil')}
            <DateInput value={header.validUntil} required onChange={(v) => set({ validUntil: v })} aria-label={t('purch.form.validUntil')} />
            {bad('validUntil') && (
              <span className="field-error" role="alert">
                {t('purch.form.err.validUntil')}
              </span>
            )}
          </label>
          <label>
            {t('purch.order.edit.currency')}
            <select className="cell-input" value={header.currencyCode} onChange={(e) => set({ currencyCode: e.target.value })}>
              {currencyOptions(currencies.data, header.currencyCode).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
            <Required show={bad('currencyCode')} />
          </label>
          <label>
            {t('purch.form.paymentDays')}
            <input
              className="cell-input num"
              inputMode="numeric"
              value={header.paymentTermDays}
              aria-invalid={bad('paymentTermDays')}
              onChange={(e) => set({ paymentTermDays: e.target.value })}
            />
          </label>
          <label>
            {t('purch.quote.lead')}
            <input
              className="cell-input num"
              inputMode="numeric"
              value={header.leadTimeDays}
              aria-invalid={bad('leadTimeDays')}
              onChange={(e) => set({ leadTimeDays: e.target.value })}
            />
          </label>
          <label>
            Incoterm
            <input className="cell-input" value={header.incoterm} maxLength={3} onChange={(e) => set({ incoterm: e.target.value.toUpperCase() })} />
          </label>
          <label>
            {t('purch.form.incotermPlace')}
            <input className="cell-input" value={header.incotermPlace} maxLength={100} onChange={(e) => set({ incotermPlace: e.target.value })} />
          </label>
          <label>
            {t('purch.quote.freight')}
            <input
              className="cell-input num"
              inputMode="decimal"
              value={header.freight}
              aria-invalid={bad('freight')}
              onChange={(e) => set({ freight: e.target.value })}
            />
          </label>
          <label>
            {t('purch.form.minOrder')}
            <input
              className="cell-input num"
              inputMode="decimal"
              value={header.minOrder}
              aria-invalid={bad('minOrder')}
              onChange={(e) => set({ minOrder: e.target.value })}
            />
          </label>
          <label className="half">
            {t('purch.form.col.notes')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={header.notes} onChange={(e) => set({ notes: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('purch.receipt.tab.lines')} ({lines.length})
        </h2>
        <LinesEditor mode="quotation" lines={lines} onChange={setLines} errors={errors.lines} showErrors={showErrors} />
        <p className="muted small">{t('purch.form.quotationHint')}</p>
        <FormFooter errors={errors} showErrors={showErrors} error={error} busy={busy} cancelTo="/achizitii/oferte" onSave={() => void save()} />
      </section>
    </div>
  );
}
