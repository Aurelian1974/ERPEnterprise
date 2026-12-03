import { useState, useRef } from 'react';
import { Link, useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { t } from '../i18n';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { OrderScreen } from './OrderPage';
import {
  OrderStatus, draftOfOrder, emptyOrderLine, estimateOrder, lineEstimate, moneyText, newOrderDraft, orderHasErrors, orderKeys, orderSaveApi, toSaveOrder, validateOrder,
  type OrderDraft, type OrderLineDraft,
} from './ordersApi';
import { UomSelect } from './UomSelect';
import { problemText } from './purchasingApi';
import { todayIso } from '../format/date';

const today = () => todayIso();

/** Starea formularului fara campurile de ajutor, ca sa nu conteze ca modificare completarea lor automata (articolul din selector). */
const signature = (d: OrderDraft) => JSON.stringify({ ...d, lines: d.lines.map((l) => ({ ...l, key: 0, itemId: null })) });

/** Achizitii › Comenzi › Comanda noua: comanda manuala (CF-MAN) in ciorna; la fel se modifica o ciorna sau o comanda aprobata si netrimisa (revine in ciorna). */
export function NewOrderPage() {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">{t('module.Purchasing')} › <Link to="/achizitii/comenzi">{t('menu.purchaseOrders')}</Link> › {t('purch.order.new')}</div>
      <div className="head"><div><h1>{t('purch.order.new')}</h1><div className="sub2">{t('purch.order.edit.subtitle')}</div></div></div>
      <OrderForm initial={newOrderDraft(today())} />
    </div>
  );
}

export function EditOrderPage() {
  return (
    <OrderScreen title={(o) => t('purch.order.edit.heading', { number: o.header.number ?? `#${o.header.id}` })} crumb="purch.order.edit.crumb">
      {(order) => (order.header.status === OrderStatus.draft || order.header.status === OrderStatus.approved
        ? <OrderForm key={order.header.rowVersion} initial={draftOfOrder(order)} currencyLocked={order.header.status !== OrderStatus.draft} />
        : <p className="banner warn">{t('purch.order.edit.locked')}</p>)}
    </OrderScreen>
  );
}

function OrderForm({ initial, currencyLocked = false }: { readonly initial: OrderDraft; readonly currencyLocked?: boolean }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const currencies = useCurrencies();
  const [draft, setDraft] = useState<OrderDraft>(initial);
  const [showErrors, setShowErrors] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const isNew = draft.id === null;
  const dirty = signature(draft) !== signature(initial);
  const { markClean } = useUnsavedChanges(dirty);
  const errors = validateOrder(draft);
  const estimate = estimateOrder(draft.lines);
  const set = (patch: Partial<OrderDraft>) => setDraft({ ...draft, ...patch });
  const setLine = (key: number, patch: Partial<OrderLineDraft>) => setDraft({ ...draft, lines: draft.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const headerError = (key: keyof typeof errors.header) => (showErrors && errors.header[key] !== undefined
    ? <span className="field-error" role="alert">{t(errors.header[key] === 'order' ? 'purch.order.edit.err.order' : errors.header[key] === 'required' ? 'common.required' : 'purch.order.edit.err.invalid')}</span> : null);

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
    if (orderHasErrors(errors)) return;
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      const saved = await orderSaveApi.save(toSaveOrder(draft));
      await queryClient.invalidateQueries({ queryKey: orderKeys.all });
      markClean();
      notify(saved.warnings.length > 0 ? `${t('purch.order.edit.saved')} ${saved.warnings.join(' · ')}` : t('purch.order.edit.saved'));
      void navigate(`/achizitii/comenzi/${saved.id}`);
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  return (
    <>
      <section className="card">
        <div className="form-grid">
          <label>{t('purch.order.edit.supplier')}
            {isNew
              ? <PartnerPicker value={draft.partnerId === null ? undefined : { id: draft.partnerId, name: draft.partnerName }} placeholder={t('purch.order.edit.supplier')}
                  onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })} />
              : <input className="cell-input" value={draft.partnerName} disabled readOnly />}
            {headerError('partnerId')}
          </label>
          <label>{t('purch.order.edit.warehouse')}
            {isNew
              ? <WarehouseSelect allowAll={false} value={draft.deliveryWarehouseId ?? undefined} onChange={(id) => set({ deliveryWarehouseId: id ?? null })} />
              : <WarehouseSelect allowAll={false} value={draft.deliveryWarehouseId ?? undefined} onChange={() => undefined} />}
            {headerError('deliveryWarehouseId')}
          </label>
          <label>{t('purch.order.edit.docDate')}
            <DateInput value={draft.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('purch.order.edit.docDate')} />
            {headerError('docDate')}
          </label>
          <label>{t('purch.order.edit.requestedDate')}
            <DateInput value={draft.requestedDate} required onChange={(v) => set({ requestedDate: v })} aria-label={t('purch.order.edit.requestedDate')} />
            {headerError('requestedDate')}
          </label>
          <label>{t('purch.order.edit.currency')}
            <select className="cell-input" value={draft.currencyCode} disabled={currencyLocked} title={currencyLocked ? t('purch.order.edit.currencyLocked') : undefined} onChange={(e) => set({ currencyCode: e.target.value })}>
              {isNew && <option value="">{t('purch.order.edit.currencyDefault')}</option>}
              {currencyOptions(currencies.data, draft.currencyCode).map((o) => <option key={o.value} value={o.value}>{o.text}</option>)}
            </select>
            {!isNew && !currencyLocked && draft.currencyCode !== initial.currencyCode && <span className="muted small">{t('purch.order.edit.currencyChanged')}</span>}
          </label>
          <label>{t('purch.order.edit.paymentTerm')}
            <input className="cell-input num" inputMode="numeric" value={draft.paymentTermDays} placeholder={t('purch.order.edit.fromSupplier')} onChange={(e) => set({ paymentTermDays: e.target.value })} />
            {headerError('paymentTermDays')}
          </label>
          <label>{t('purch.order.edit.advance')}
            <input className="cell-input num" inputMode="decimal" value={draft.advancePct} placeholder="0" onChange={(e) => set({ advancePct: e.target.value })} />
            {headerError('advancePct')}
          </label>
          <label>{t('purch.order.edit.language')}
            <select className="cell-input" value={draft.language} onChange={(e) => set({ language: e.target.value === 'en' ? 'en' : 'ro' })}>
              <option value="ro">Română</option>
              <option value="en">English</option>
            </select>
          </label>
          <label>{t('purch.order.edit.supplierEmail')}
            <input className="cell-input" type="email" value={draft.supplierEmail} placeholder={t('purch.order.edit.fromSupplier')} onChange={(e) => set({ supplierEmail: e.target.value })} />
            {headerError('supplierEmail')}
          </label>
        </div>
        <div className="form-grid notes-grid">
          <label className="half">{t('purch.order.noteToSupplier')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.noteToSupplier} onChange={(e) => set({ noteToSupplier: e.target.value })} />
          </label>
          <label className="half">{t('purch.order.edit.internalNote')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.internalNote} onChange={(e) => set({ internalNote: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>{t('purch.order.tab.lines')} ({draft.lines.length})</h2>
        <table className="simple inline-table order-lines">
          <thead>
            <tr>
              <th scope="col" className="c-item">{t('purch.order.col.item')}</th><th scope="col" className="c-uom">{t('purch.order.col.uom')}</th>
              <th scope="col" className="num c-qty">{t('purch.order.col.qty')}</th><th scope="col" className="num c-price">{t('purch.order.edit.unitPrice')}</th>
              <th scope="col" className="num c-disc">{t('purch.order.edit.discount')}</th><th scope="col" className="num c-value">{t('purch.order.col.value')}</th>
              <th scope="col">{t('purch.order.edit.priceReason')}</th>
              <th scope="col" className="c-del"><span className="sr-only">{t('purch.price.removeLine')}</span></th>
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((l) => {
              const e = showErrors ? errors.lines.get(l.key) : undefined;
              return (
                <tr key={l.key} className={e === undefined ? '' : 'invalid'}>
                  <td>
                    <VariantPicker value={l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }} onChange={(v) => pickVariant(l, v)} />
                  </td>
                  <td>
                    <UomSelect itemId={l.itemId} value={l.uomId} label={t('purch.order.col.uom')} onChange={(id) => setLine(l.key, { uomId: id })} />
                  </td>
                  <td className="num">
                    <input className="cell-input num" inputMode="decimal" value={l.qty} aria-label={t('purch.order.col.qty')} aria-invalid={e?.qty === true}
                      disabled={l.schedules.length > 1} title={l.schedules.length > 1 ? t('purch.order.rev.multiDelivery') : undefined} onChange={(ev) => setLine(l.key, { qty: ev.target.value })} />
                  </td>
                  <td className="num">
                    <input className="cell-input num" inputMode="decimal" value={l.unitPrice} placeholder={t('purch.order.edit.proposed')} aria-label={t('purch.order.edit.unitPrice')}
                      aria-invalid={e?.unitPrice === true} onChange={(ev) => setLine(l.key, { unitPrice: ev.target.value })} />
                  </td>
                  <td className="num">
                    <input className="cell-input num" inputMode="decimal" value={l.discountPct} aria-label={t('purch.order.edit.discount')} aria-invalid={e?.discountPct === true}
                      onChange={(ev) => setLine(l.key, { discountPct: ev.target.value })} />
                  </td>
                  <td className="num line-value">{lineEstimate(l) === null ? '—' : moneyText(lineEstimate(l) ?? 0)}</td>
                  <td><input className="cell-input" value={l.priceReason} maxLength={500} aria-label={t('purch.order.edit.priceReason')} onChange={(ev) => setLine(l.key, { priceReason: ev.target.value })} /></td>
                  <td>
                    <button type="button" className="icon-btn" aria-label={t('purch.price.removeLine')} onClick={() => setDraft({ ...draft, lines: draft.lines.filter((x) => x.key !== l.key) })}>
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {showErrors && errors.header.lines !== undefined && <p className="field-error" role="alert">{t('purch.order.edit.err.noLines')}</p>}
        <button type="button" className="btn ghost add-line" onClick={() => setDraft({ ...draft, lines: [...draft.lines, emptyOrderLine()] })}>
          <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
        </button>
        {estimate.count > 0 && (
          <p className="order-total">{t('purch.order.edit.estimate', { amount: moneyText(estimate.total), count: estimate.count, lines: draft.lines.length })}</p>
        )}
        <p className="muted small">{t('purch.order.edit.priceNote')}</p>
        <ErrorBanner message={error} />
        {showErrors && orderHasErrors(errors) && <p className="field-error" role="alert">{t('purch.price.err.fix')}</p>}
        <div className="actions">
          <Link className="btn ghost" to={isNew ? '/achizitii/comenzi' : `/achizitii/comenzi/${draft.id ?? 0}`}>{t('common.cancel')}</Link>
          <button type="button" className="btn primary" disabled={busy || !dirty} onClick={() => void save()}>{t('common.save')}</button>
        </div>
      </section>
    </>
  );
}
