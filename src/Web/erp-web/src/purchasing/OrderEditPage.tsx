import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { Plus, Printer, Trash2 } from 'lucide-react';
import { openPdf } from '../api/download';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { FieldHelp, PageHelp } from '../components/PageHelp';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { usePartner } from '../partners/partnerApi';
import { isoToRo } from '../partners/partnerModel';
import { t } from '../i18n';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { OrderScreen } from './OrderPage';
import {
  OrderStatus,
  deliveryDateOf,
  draftOfOrder,
  priceRequests,
  useOrderPriceProposals,
  type ProposedPrice,
  emptyOrderLine,
  amountLine,
  useOrderAmounts,
  moneyText,
  newOrderDraft,
  orderHasErrors,
  orderKeys,
  orderSaveApi,
  toSaveOrder,
  validateOrder,
  type OrderDraft,
  type OrderLineDraft,
  useOrderSupplierTerms,
} from './ordersApi';
import { UomReadError, UomSelect } from './UomSelect';
import { SUPPLIER_EMAIL_MAX, problemText } from './purchasingApi';
import { trailKeys } from './trailApi';
import { todayIso } from '../format/date';

const today = () => todayIso();

/** Starea formularului fara campurile de ajutor, ca sa nu conteze ca modificare completarea lor automata (articolul din selector). */
const signature = (d: OrderDraft) => JSON.stringify({ ...d, lines: d.lines.map((l) => ({ ...l, key: 0, itemId: null })) });

/** Achizitii › Comenzi › Comanda noua: comanda manuala (CF-MAN) in ciorna; la fel se modifica o ciorna sau o comanda aprobata si netrimisa (revine in ciorna). */
export function NewOrderPage() {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/comenzi">{t('menu.purchaseOrders')}</Link> › {t('purch.order.new')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.order.new')}</h1>
          <div className="sub2">{t('purch.order.edit.subtitle')}</div>
        </div>
        <PageHelp chapter="comenzi-furnizor" />
      </div>
      <OrderForm initial={newOrderDraft(today())} />
    </div>
  );
}

export function EditOrderPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.edit.heading', { number: o.header.number ?? `#${o.header.id}` })} crumb="purch.order.edit.crumb">
      {(order) =>
        order.header.status === OrderStatus.draft || order.header.status === OrderStatus.approved ? (
          <OrderForm key={order.header.id} initial={draftOfOrder(order)} currencyLocked={order.header.status !== OrderStatus.draft} />
        ) : (
          <p className="banner warn">{t('purch.order.edit.locked')}</p>
        )
      }
    </OrderScreen>
  );
}

function OrderForm({ initial, currencyLocked = false }: { readonly initial: OrderDraft; readonly currencyLocked?: boolean }) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const leave = useLeave();
  const currencies = useCurrencies();
  const [draft, setDraft] = useState<OrderDraft>(initial);
  const [showErrors, setShowErrors] = useState(false);
  const { busy, error, setError, run } = useServerAction(orderKeys.all, trailKeys.all);
  /** Comanda de la care pornesc modificarile, cu versiunea ei: ce s-a scris pleaca cu ea, iar serverul refuza daca altcineva a schimbat comanda. */
  const [opened, setOpened] = useState(initial);
  const isNew = draft.id === null;
  const dirty = signature(draft) !== signature(opened);
  const { markClean } = useUnsavedChanges(dirty);
  const errors = validateOrder(draft);
  const set = (patch: Partial<OrderDraft>) => setDraft({ ...draft, ...patch });
  // Moneda si termenul de plata ale unei comenzi noi urmeaza furnizorul cat timp nu sunt alese de mana: cele din conditiile lui, altfel RON si
  // termenul firmei (ca regula serverului). Schimbarea furnizorului le recalculeaza.
  // Data de livrare = data comenzii + termenul de livrare al furnizorului (tab-ul Achizitii al partenerului); serverul o fixeaza la salvare.
  const terms = useOrderSupplierTerms(draft.partnerId ?? undefined);
  const [termTouched, setTermTouched] = useState(false);
  if (!dirty && initial.rowVersion !== opened.rowVersion) {
    // Ajustare la randare (UI-19): formularul neatins urmeaza comanda recitita; cel inceput ramane pe ecran, cu versiunea lui (UI-18).
    setOpened(initial);
    setDraft(initial);
    setShowErrors(false);
    setTermTouched(false);
    setError(undefined);
  }
  const currency = draft.currencyCode !== '' ? draft.currencyCode : (terms.data?.currencyCode ?? 'RON');
  const paymentTerm = !isNew || termTouched || terms.data === undefined ? draft.paymentTermDays : String(terms.data.paymentTermDays);
  const deliveryDate = terms.data === undefined ? draft.deliveryDate : deliveryDateOf(draft.docDate, terms.data.leadTimeDays);
  // Pretul propus de server (lista cu praguri, apoi ultimul pret) pe liniile cu articol, UM si cantitate; apare in campurile goale de pret si reducere.
  const proposals = useOrderPriceProposals(draft.partnerId, draft.docDate, currency, priceRequests(draft.lines)).data;
  const estimate = useOrderAmounts(draft.lines, proposals);
  const partner = usePartner(draft.partnerId ?? undefined);
  const supplierAddress =
    partner.data === undefined
      ? ''
      : [partner.data.address, partner.data.city, partner.data.countyCode, partner.data.countryCode].filter((x) => x !== null && x.trim() !== '').join(', ');
  const proposalOf = (l: OrderLineDraft) => proposals?.get(l.key);
  const lineValue = (l: OrderLineDraft) => {
    const value = amountLine(l, proposalOf(l)) === null ? null : estimate?.byLine[l.key];
    return value == null ? '—' : moneyText(value);
  };
  const setLine = (key: number, patch: Partial<OrderLineDraft>) =>
    setDraft({ ...draft, lines: draft.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const headerError = (key: keyof typeof errors.header) =>
    showErrors && errors.header[key] !== undefined ? (
      <span className="field-error" role="alert">
        {t(
          errors.header[key] === 'order'
            ? 'purch.order.edit.err.order'
            : errors.header[key] === 'required'
              ? 'common.required'
              : 'purch.order.edit.err.invalid',
        )}
      </span>
    ) : null;

  // Selectorul isi declanseaza onChange si la montare: aceeasi varianta doar completeaza articolul (pentru setul de UM), fara sa goleasca UM-ul.
  const pickVariant = (l: OrderLineDraft, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (l.itemId !== (v.itemId ?? null)) setLine(l.key, { itemId: v.itemId ?? null });
      return;
    }
    setLine(l.key, { itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', uomId: null });
  };

  const save = async () => {
    setShowErrors(true);
    if (stopped(orderHasErrors(errors))) return;
    let savedId = 0;
    const done = await run(
      () => orderSaveApi.save(toSaveOrder({ ...draft, currencyCode: currency, paymentTermDays: paymentTerm })),
      ({ warnings }) => (warnings.length > 0 ? `${t('purch.order.edit.saved')} ${warnings.join(' · ')}` : t('purch.order.edit.saved')),
      (saved) => {
        savedId = saved.id;
        markClean();
      },
    );
    if (done) void navigate(`/achizitii/comenzi/${savedId}`);
  };

  return (
    <>
      <section className="card">
        {/* Antetul in patru grupuri: furnizorul, datele, conditiile comerciale, transmiterea; dedesubt notele. */}
        <div className="order-header">
          <div className="form-grid order-group">
            <label>
              {t('purch.order.edit.supplier')}
              {isNew ? (
                <PartnerPicker
                  value={draft.partnerId === null ? undefined : { id: draft.partnerId, name: draft.partnerName }}
                  placeholder={t('purch.order.edit.supplier')}
                  onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
                />
              ) : (
                <input className="cell-input" value={draft.partnerName} disabled readOnly />
              )}
              {headerError('partnerId')}
            </label>
            <div className="field-label">
              {t('purch.order.edit.supplierAddress')}
              <div className="cell-input read-box" role="textbox" aria-readonly="true" aria-label={t('purch.order.edit.supplierAddress')}>
                {supplierAddress}
              </div>
            </div>
          </div>
          <div className="form-grid order-group">
            <label>
              {t('purch.order.edit.docDate')}
              <DateInput value={draft.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('purch.order.edit.docDate')} />
              {headerError('docDate')}
            </label>
            <label>
              <span className="label-line">
                {t('purch.order.edit.requestedDate')}
                <FieldHelp text="help.po.field.requestedDate" />
              </span>
              <DateInput value={draft.requestedDate} required onChange={(v) => set({ requestedDate: v })} aria-label={t('purch.order.edit.requestedDate')} />
              {headerError('requestedDate')}
            </label>
            <label>
              <span className="label-line">
                {t('purch.order.edit.deliveryDate')}
                <FieldHelp text="help.po.field.deliveryDate" />
              </span>
              <input
                className="cell-input"
                value={deliveryDate === '' ? '' : isoToRo(deliveryDate)}
                readOnly
                disabled
                aria-label={t('purch.order.edit.deliveryDate')}
                title={t('purch.order.edit.deliveryDateHint', { days: terms.data?.leadTimeDays ?? 0 })}
              />
            </label>
          </div>
          <div className="form-grid order-group">
            <label>
              {t('purch.order.edit.currency')}
              <select
                className="cell-input"
                value={currency}
                disabled={currencyLocked}
                title={currencyLocked ? t('purch.order.edit.currencyLocked') : undefined}
                onChange={(e) => set({ currencyCode: e.target.value })}
              >
                {currencyOptions(currencies.data, currency).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.text}
                  </option>
                ))}
              </select>
              {!isNew && !currencyLocked && draft.currencyCode !== opened.currencyCode && (
                <span className="muted small">{t('purch.order.edit.currencyChanged')}</span>
              )}
            </label>
            <label>
              <span className="label-line">
                {t('purch.order.edit.paymentTerm')}
                <FieldHelp text="help.po.field.paymentTerm" />
              </span>
              <input
                className="cell-input num"
                inputMode="numeric"
                aria-label={t('purch.order.edit.paymentTerm')}
                value={paymentTerm}
                placeholder={t('purch.order.edit.fromSupplier')}
                onChange={(e) => {
                  setTermTouched(true);
                  set({ paymentTermDays: e.target.value });
                }}
              />
              {headerError('paymentTermDays')}
            </label>
            <label>
              <span className="label-line">
                {t('purch.order.edit.advance')}
                <FieldHelp text="help.po.field.advance" />
              </span>
              <input
                className="cell-input num"
                inputMode="decimal"
                aria-label={t('purch.order.edit.advance')}
                value={draft.advancePct}
                placeholder="0"
                onChange={(e) => set({ advancePct: e.target.value })}
              />
              {headerError('advancePct')}
            </label>
          </div>
          <div className="form-grid order-group">
            <label>
              {t('purch.order.edit.language')}
              <select className="cell-input" value={draft.language} onChange={(e) => set({ language: e.target.value === 'en' ? 'en' : 'ro' })}>
                <option value="ro">Română</option>
                <option value="en">English</option>
              </select>
            </label>
            <label>
              {t('purch.order.edit.supplierEmail')}
              <input
                className="cell-input"
                type="email"
                value={draft.supplierEmail}
                maxLength={SUPPLIER_EMAIL_MAX}
                placeholder={terms.data?.orderEmail ?? terms.data?.partnerEmail ?? t('purch.order.edit.fromSupplier')}
                onChange={(e) => set({ supplierEmail: e.target.value })}
              />
              {headerError('supplierEmail')}
            </label>
          </div>
        </div>
        <div className="form-grid order-notes">
          <label>
            {t('purch.order.noteToSupplier')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.noteToSupplier} onChange={(e) => set({ noteToSupplier: e.target.value })} />
          </label>
          <label>
            {t('purch.order.edit.internalNote')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.internalNote} onChange={(e) => set({ internalNote: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('purch.order.tab.lines')} ({draft.lines.length})
        </h2>
        <table className="simple inline-table order-lines">
          <thead>
            <tr>
              <th scope="col" className="num c-no">
                {t('purch.order.col.no')}
              </th>
              <th scope="col" className="c-item">
                {t('purch.order.col.item')}
              </th>
              <th scope="col" className="c-uom">
                {t('purch.order.col.uom')}
              </th>
              <th scope="col" className="num c-qty">
                {t('purch.order.col.qty')}
              </th>
              <th scope="col" className="num c-price">
                <span className="label-line">
                  {t('purch.order.edit.unitPrice')}
                  <FieldHelp text="help.po.field.price" />
                </span>
              </th>
              <th scope="col" className="num c-disc">
                <span className="label-line">
                  {t('purch.order.edit.discount')}
                  <FieldHelp text="help.po.field.discount" />
                </span>
              </th>
              <th scope="col" className="num c-value">
                {t('purch.order.col.value')}
              </th>
              <th scope="col" className="c-reason">
                {t('purch.order.edit.priceReason')}
              </th>
              <th scope="col" className="c-del">
                <span className="sr-only">{t('purch.price.removeLine')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((l, index) => {
              const e = showErrors ? errors.lines.get(l.key) : undefined;
              return (
                <tr key={l.key} className={e === undefined ? '' : 'invalid'}>
                  <td className="num line-no">{index + 1}</td>
                  <td>
                    <VariantPicker
                      value={l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }}
                      onChange={(v) => pickVariant(l, v)}
                    />
                  </td>
                  <td>
                    <UomSelect itemId={l.itemId} value={l.uomId} label={t('purch.order.col.uom')} onChange={(id) => setLine(l.key, { uomId: id })} />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.qty}
                      aria-label={t('purch.order.col.qty')}
                      aria-invalid={e?.qty === true}
                      disabled={l.schedules.length > 1}
                      title={l.schedules.length > 1 ? t('purch.order.rev.multiDelivery') : undefined}
                      onChange={(ev) => setLine(l.key, { qty: ev.target.value })}
                    />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.unitPrice}
                      aria-label={t('purch.order.edit.unitPrice')}
                      placeholder={proposalOf(l) == null ? t('purch.order.edit.proposed') : proposedPriceText(proposalOf(l)?.unitPrice ?? 0)}
                      title={proposalSource(proposalOf(l))}
                      aria-invalid={e?.unitPrice === true}
                      onChange={(ev) => setLine(l.key, { unitPrice: ev.target.value })}
                    />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.discountPct}
                      aria-label={t('purch.order.edit.discount')}
                      aria-invalid={e?.discountPct === true}
                      placeholder={proposedPriceText(proposalOf(l)?.discountPct ?? 0)}
                      onChange={(ev) => setLine(l.key, { discountPct: ev.target.value })}
                    />
                  </td>
                  <td className="num line-value">{lineValue(l)}</td>
                  <td>
                    <input
                      className="cell-input"
                      value={l.priceReason}
                      maxLength={500}
                      aria-label={t('purch.order.edit.priceReason')}
                      onChange={(ev) => setLine(l.key, { priceReason: ev.target.value })}
                    />
                  </td>
                  <td>
                    <button
                      type="button"
                      className="icon-btn"
                      aria-label={t('purch.price.removeLine')}
                      onClick={() => setDraft({ ...draft, lines: draft.lines.filter((x) => x.key !== l.key) })}
                    >
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
          {estimate != null && (
            <tfoot>
              <tr className="order-total-row">
                <th scope="row" colSpan={6} className="num">
                  {t('purch.order.edit.estimateLabel')}
                </th>
                <td className="num line-total">
                  {moneyText(estimate.total)} {currency}
                </td>
                <td colSpan={2} className="muted small">
                  {t('purch.order.edit.estimateNote', { count: estimate.count, lines: draft.lines.length })}
                </td>
              </tr>
            </tfoot>
          )}
        </table>
        {showErrors && errors.header.lines !== undefined && (
          <p className="field-error" role="alert">
            {t('purch.order.edit.err.noLines')}
          </p>
        )}
        <UomReadError itemIds={draft.lines.map((l) => l.itemId)} />
        <AddLines
          onGrid={(added) =>
            set({
              lines: withGridLines(
                draft.lines,
                added.map((g) => ({ ...emptyOrderLine(), ...g })),
                emptyOrderLine(),
              ),
            })
          }
        >
          <button type="button" className="btn ghost add-line" onClick={() => set({ lines: [...draft.lines, emptyOrderLine()] })}>
            <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
          </button>
        </AddLines>
        <p className="muted small">{t('purch.order.edit.priceNote')}</p>
        <ErrorBanner message={error} />
        {showErrors && orderHasErrors(errors) && (
          <p className="field-error" role="alert">
            {t('purch.price.err.fix')}
          </p>
        )}
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => leave(isNew ? '/achizitii/comenzi' : `/achizitii/comenzi/${draft.id ?? 0}`)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || !dirty} onClick={() => void save()}>
            {t('common.save')}
          </button>
          {!isNew && (
            <button
              type="button"
              className="btn"
              title={dirty ? t('purch.order.printSaved') : undefined}
              onClick={() => {
                setError(undefined);
                openPdf(`/api/purchasing/orders/${draft.id ?? 0}/pdf`).catch((e: unknown) => setError(problemText(e)));
              }}
            >
              <Printer size={16} aria-hidden="true" /> {t('purch.order.act.print')}
            </button>
          )}
        </div>
      </section>
    </>
  );
}

/** Pretul si reducerea propuse, cu 2–4 zecimale, in formatul romanesc. */
const proposedPriceText = (value: number | string) =>
  new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 4 }).format(Number(value));

/** De unde vine pretul propus (tooltip-ul campului de pret). */
function proposalSource(p: ProposedPrice | null | undefined): string | undefined {
  if (p == null) return undefined;
  const converted = p.isConverted ? ` ${t('purch.order.price.converted')}` : '';
  if (p.source === 2) return `${t('purch.order.price.fromList')}${converted}`;
  if (p.source === 3) return `${t('purch.order.price.fromLast', { date: p.priceDate === null ? '—' : isoToRo(p.priceDate) })}${converted}`;
  return `${t('purch.order.price.proposed')}${converted}`;
}
