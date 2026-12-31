import { useState } from 'react';
import { useNavigate } from 'react-router';
import { positionIn, withShownRows } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { PartnerPicker, WarehouseSelect } from '../inventory/LotPickers';
import { t } from '../i18n';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import { LinesEditor, useRunner } from './DocumentParts';
import { QuoteKind, docsApi, draftHasErrors, toSaveOrder, toSaveQuote, validateDraft, type DocDraft } from './documentsApi';
import { usePriceLists } from './pricingApi';
import { useDeliveryPoints } from './salesApi';

/** Starea formularului fara campurile de ajutor (articolul completat de selector), ca sa nu conteze ca modificare. */
const signature = (d: DocDraft) => JSON.stringify({ ...d, lines: d.lines.map((l) => ({ ...l, key: 0, itemId: null })) });

/**
 * Formularul ofertei (v3-02) sau al comenzii (v3-05): antetul cu conditiile propuse din conditiile clientului (campurile goale se completeaza pe server),
 * liniile si livrarile. In modul revizie (document trimis sau confirmat) cere motivul; oferta poate recalcula preturile.
 */
export function DocumentForm({
  mode,
  initial,
  revise,
  partnerLocked,
}: {
  readonly mode: 'quote' | 'order';
  readonly initial: DocDraft;
  readonly revise?: boolean;
  readonly partnerLocked?: boolean;
}) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const leave = useLeave();
  const currencies = useCurrencies();
  const lists = usePriceLists();
  const [draft, setDraft] = useState<DocDraft>(initial);
  const points = useDeliveryPoints(draft.partnerId ?? undefined);
  const [showErrors, setShowErrors] = useState(false);
  const [reason, setReason] = useState('');
  const [recalculate, setRecalculate] = useState(false);
  const { busy, error, run } = useRunner();
  const isNew = draft.id === null;
  const dirty = signature(draft) !== signature(initial);
  const { markClean } = useDraftGuard([signature(draft), reason, recalculate]);
  const errors = validateDraft(draft);
  const set = (patch: Partial<DocDraft>) => setDraft({ ...draft, ...patch });
  const quote = mode === 'quote';
  const base = quote ? '/vanzari/oferte' : '/vanzari/comenzi';
  const reasonMissing = revise === true && reason.trim() === '';

  const save = async () => {
    setShowErrors(true);
    if (stopped(draftHasErrors(errors) || reasonMissing)) return;
    await run(
      () =>
        // Numarul liniei ca in tabel: o linie salvata il pastreaza pe al ei si dupa stergerea alteia.
        withShownRows(
          async () => {
            if (revise === true && draft.id !== null) {
              if (quote) await docsApi.reviseQuote(draft.id, reason.trim(), recalculate, toSaveQuote(draft));
              else await docsApi.reviseOrder(draft.id, reason.trim(), toSaveOrder(draft));
              return draft.id;
            }
            const saved = quote ? await docsApi.saveQuote(toSaveQuote(draft)) : await docsApi.saveOrder(toSaveOrder(draft));
            return saved.id;
          },
          draft.lines,
          (l) => l.lineNo ?? positionIn(draft.lines)(l),
        ),
      t(revise === true ? 'sales.doc.revised' : 'common.saved'),
      (id) => {
        markClean();
        void navigate(`${base}/${id}`);
      },
    );
  };

  const err = (flag: true | undefined) =>
    showErrors && flag === true ? (
      <span className="field-error" role="alert">
        {t('sales.doc.err.invalid')}
      </span>
    ) : null;

  return (
    <>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('sales.doc.customer')} *
            {isNew && partnerLocked !== true ? (
              <PartnerPicker
                value={draft.partnerId === null ? undefined : { id: draft.partnerId, name: draft.partnerName }}
                placeholder={t('sales.doc.customer')}
                onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '', deliveryPointId: null })}
              />
            ) : (
              <input className="cell-input" value={draft.partnerName} disabled readOnly />
            )}
            {showErrors && errors.partner === true && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.doc.deliveryPoint')}
            <select
              className="cell-input"
              value={draft.deliveryPointId ?? ''}
              disabled={draft.partnerId === null}
              onChange={(e) => set({ deliveryPointId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('sales.doc.noDeliveryPoint')}</option>
              {(points.data ?? [])
                .filter((p) => p.isActive || p.id === draft.deliveryPointId)
                .map((p) => (
                  <option key={p.id ?? 0} value={p.id ?? 0}>
                    {[p.code, p.addressName, p.city].filter((x) => x != null && x !== '').join(' · ')}
                  </option>
                ))}
            </select>
          </label>
          <label>
            {t('sales.doc.docDate')}
            <DateInput value={draft.docDate} required disabled={revise === true} onChange={(v) => set({ docDate: v })} aria-label={t('sales.doc.docDate')} />
          </label>
          <label>
            {t(quote ? 'sales.quote.rfqRef' : 'sales.order.customerRef')}
            <input className="cell-input" value={draft.reference} maxLength={60} onChange={(e) => set({ reference: e.target.value })} />
          </label>
          <label>
            {t(quote ? 'sales.quote.rfqDate' : 'sales.order.customerRefDate')}
            <DateInput
              value={draft.referenceDate}
              onChange={(v) => set({ referenceDate: v === '' ? null : v })}
              aria-label={t(quote ? 'sales.quote.rfqDate' : 'sales.order.customerRefDate')}
            />
          </label>
          <label>
            {t('sales.doc.warehouse')}
            {revise === true && !quote ? (
              <input className="cell-input" value={t('sales.doc.warehouseLocked')} disabled readOnly />
            ) : (
              <WarehouseSelect allowAll={false} value={draft.warehouseId ?? undefined} onChange={(id) => set({ warehouseId: id ?? null })} />
            )}
          </label>
          <label>
            {t('sales.doc.currency')}
            <select
              className="cell-input"
              value={draft.currencyCode}
              disabled={revise === true && !quote}
              onChange={(e) => set({ currencyCode: e.target.value })}
            >
              <option value="">{t('sales.doc.fromTerms')}</option>
              {draft.currencyCode === ''
                ? currencyOptions(currencies.data, 'RON').map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.text}
                    </option>
                  ))
                : currencyOptions(currencies.data, draft.currencyCode).map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.text}
                    </option>
                  ))}
            </select>
          </label>
          <label>
            {t('sales.doc.priceList')}
            <select
              className="cell-input"
              value={draft.priceListId ?? ''}
              onChange={(e) => set({ priceListId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('sales.doc.fromTerms')}</option>
              {(lists.data ?? [])
                .filter((l) => l.isActive || l.id === draft.priceListId)
                .map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.code} · {l.name}
                  </option>
                ))}
            </select>
          </label>
          <label>
            {t('sales.doc.paymentTerm')}
            <input
              className="cell-input num"
              inputMode="numeric"
              value={draft.paymentTermDays}
              placeholder={t('sales.doc.fromTerms')}
              onChange={(e) => set({ paymentTermDays: e.target.value })}
            />
            {err(errors.paymentTermDays)}
          </label>
          <label>
            {t('sales.doc.requestedDate')}
            <DateInput value={draft.requestedDate} onChange={(v) => set({ requestedDate: v === '' ? null : v })} aria-label={t('sales.doc.requestedDate')} />
          </label>
          {quote ? (
            <>
              <label>
                {t('sales.quote.validUntil')}
                <DateInput value={draft.validUntil} onChange={(v) => set({ validUntil: v === '' ? null : v })} aria-label={t('sales.quote.validUntil')} />
              </label>
              <label>
                {t('sales.quote.kind')}
                <select className="cell-input" value={draft.quoteKind} disabled={!isNew} onChange={(e) => set({ quoteKind: Number(e.target.value) })}>
                  <option value={QuoteKind.standard}>{t('sales.quote.kind.1')}</option>
                  <option value={QuoteKind.framework}>{t('sales.quote.kind.2')}</option>
                </select>
              </label>
              <label>
                {t('sales.quote.email')}
                <input
                  className="cell-input"
                  type="email"
                  value={draft.quoteEmail}
                  placeholder={t('sales.doc.fromPartner')}
                  onChange={(e) => set({ quoteEmail: e.target.value })}
                />
              </label>
              <label className="check inline">
                <input type="checkbox" checked={draft.tentativeReserve} onChange={(e) => set({ tentativeReserve: e.target.checked })} />
                {t('sales.quote.tentativeReserve')}
              </label>
            </>
          ) : (
            <>
              <label>
                {t('sales.order.advancePct')}
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  value={draft.advancePct}
                  placeholder={t('sales.doc.fromTerms')}
                  onChange={(e) => set({ advancePct: e.target.value })}
                />
                {err(errors.advancePct)}
              </label>
              <label>
                {t('sales.order.priority')}
                <select className="cell-input" value={draft.reservationPriority} onChange={(e) => set({ reservationPriority: e.target.value })}>
                  <option value="">{t('sales.doc.fromTerms')}</option>
                  {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((p) => (
                    <option key={p} value={String(p)}>
                      {p}
                    </option>
                  ))}
                </select>
              </label>
            </>
          )}
        </div>
        <div className="form-grid notes-grid">
          <label className="half">
            {t('sales.doc.noteToCustomer')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.noteToCustomer} onChange={(e) => set({ noteToCustomer: e.target.value })} />
          </label>
          {!quote && (
            <label className="half">
              {t('sales.order.noteToWarehouse')}
              <textarea
                className="cell-input"
                rows={2}
                maxLength={1000}
                value={draft.noteToWarehouse}
                onChange={(e) => set({ noteToWarehouse: e.target.value })}
              />
            </label>
          )}
          <label className="half">
            {t('sales.doc.internalNote')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={draft.internalNote} onChange={(e) => set({ internalNote: e.target.value })} />
          </label>
        </div>
        <p className="muted small">{t('sales.doc.termsHelp')}</p>
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({draft.lines.length})
        </h2>
        <LinesEditor mode={mode} lines={draft.lines} errors={errors} showErrors={showErrors} onChange={(lines) => set({ lines })} />
        {revise === true && (
          <div className="banner warn reason-form">
            <label className="stacked">
              {t('sales.doc.reviseReason')} *
              <textarea
                className="cell-input"
                rows={2}
                maxLength={500}
                value={reason}
                aria-invalid={showErrors && reasonMissing}
                onChange={(e) => setReason(e.target.value)}
              />
            </label>
            {quote && (
              <label className="check inline">
                <input type="checkbox" checked={recalculate} onChange={(e) => setRecalculate(e.target.checked)} />
                {t('sales.quote.recalculate')}
              </label>
            )}
            <p className="muted small">{t(quote ? 'sales.quote.reviseHelp' : 'sales.order.reviseHelp')}</p>
          </div>
        )}
        <ErrorBanner message={error} />
        {showErrors && draftHasErrors(errors) && (
          <p className="field-error" role="alert">
            {t('sales.doc.err.fix')}
          </p>
        )}
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => leave(isNew ? base : `${base}/${draft.id ?? 0}`)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || (!dirty && revise !== true)} onClick={() => void save()}>
            {t(revise === true ? 'sales.doc.saveRevision' : 'common.save')}
          </button>
        </div>
      </section>
    </>
  );
}
