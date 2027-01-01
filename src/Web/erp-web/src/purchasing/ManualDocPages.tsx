import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { currencyOptions, useCurrencies } from '../rates/ratesApi';
import {
  DocKind,
  emptyManualLine,
  manualHasErrors,
  newManualHeader,
  toSaveManualNote,
  toSaveManualReceipt,
  validateManual,
  type ManualHeader,
  type ManualLine,
} from './manualDocs';
import { useOrderSupplierTerms } from './ordersApi';
import { SUPPLIER_DOC_NO_MAX, receiptApi, receiptKeys } from './receiptsApi';
import { UomReadError, UomSelect } from './UomSelect';
import { todayIso } from '../format/date';

const today = () => todayIso();

/** Achizitii › Receptii › NIR manual (NIR-MAN; A4 3.2, 4.2): NIR fara comanda sau aviz, in ciorna; lotul, termenul si seria se completeaza pe fisa NIR-ului. */
export function NewManualReceiptPage() {
  return <ManualDocForm kind="receipt" />;
}

/** Achizitii › Receptii › Aviz manual (AV-MAN; A4 3.1, 4.1): avizul inregistrat la sosire fara comanda. */
export function NewManualNotePage() {
  return <ManualDocForm kind="note" />;
}

const signature = (h: ManualHeader, lines: readonly ManualLine[]) => JSON.stringify({ h, lines: lines.map((l) => ({ ...l, key: 0, itemId: null })) });

function ManualDocForm({ kind }: { readonly kind: 'receipt' | 'note' }) {
  const stopped = useErrorStop();
  const isNote = kind === 'note';
  const [params] = useSearchParams();
  const txParam = Number(params.get('tx'));
  const navigate = useNavigate();
  const leave = useLeave();
  const currencies = useCurrencies();
  const [initial] = useState(() => newManualHeader(today(), Number.isInteger(txParam) && txParam > 0 ? txParam : null));
  const [header, setHeader] = useState<ManualHeader>(initial);
  const [lines, setLines] = useState<readonly ManualLine[]>(() => [emptyManualLine()]);
  const [showErrors, setShowErrors] = useState(false);
  const { error, busy, run } = useServerAction(isNote ? receiptKeys.notes : receiptKeys.all);
  const { markClean } = useUnsavedChanges(signature(header, lines) !== signature(initial, [emptyManualLine()]));
  const errors = validateManual(header, lines, kind);
  const set = (patch: Partial<ManualHeader>) => setHeader({ ...header, ...patch });
  // Moneda recepției urmează furnizorul cât timp nu e aleasă de mână: cea din condițiile lui, altfel RON (ca la comandă).
  const terms = useOrderSupplierTerms(!isNote && header.currencyCode === '' && header.partnerId !== null ? header.partnerId : undefined);
  const currency = header.currencyCode !== '' ? header.currencyCode : (terms.data?.currencyCode ?? 'RON');
  const setLine = (key: number, patch: Partial<ManualLine>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const fieldError = (key: keyof typeof errors.header) =>
    showErrors && errors.header[key] !== undefined ? (
      <span className="field-error" role="alert">
        {t('common.required')}
      </span>
    ) : null;
  const needsDoc = isNote || header.docKind !== DocKind.none;

  // Selectorul isi declanseaza onChange si la montare: aceeasi varianta doar completeaza articolul, fara sa goleasca UM-ul.
  const pickVariant = (l: ManualLine, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (l.itemId !== (v.itemId ?? null)) setLine(l.key, { itemId: v.itemId ?? null });
      return;
    }
    setLine(l.key, { itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', uomId: null });
  };

  const save = async () => {
    setShowErrors(true);
    if (stopped(manualHasErrors(errors))) return;
    let id = 0;
    const onSaved = (saved: { readonly id: number }) => {
      id = saved.id;
      markClean();
    };
    if (isNote) {
      const done = await run(() => receiptApi.saveNote(toSaveManualNote(header, lines)), 'purch.receipt.manual.noteSaved', onSaved);
      if (done) void navigate(`/achizitii/receptii/avize/${id}`);
      return;
    }
    const done = await run(
      () => receiptApi.save(toSaveManualReceipt({ ...header, currencyCode: currency }, lines)),
      ({ warnings }) => [t('purch.receipt.manual.receiptSaved'), warnings.join(' · ')].filter((x) => x !== '').join(' '),
      onSaved,
    );
    if (done) void navigate(`/achizitii/receptii/${id}`);
  };

  const title = t(isNote ? 'purch.receipt.manual.noteTitle' : 'purch.receipt.manual.receiptTitle');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/receptii">{t('menu.receipts.purch')}</Link> › {title}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          <div className="sub2">{t(isNote ? 'purch.receipt.manual.noteSubtitle' : 'purch.receipt.manual.receiptSubtitle')}</div>
        </div>
      </div>
      {header.transactionTypeId === null && (
        <p className="banner warn">
          {t('purch.receipt.manual.noTransaction')} <Link to="/achizitii/receptii">{t('purch.receipt.manual.chooseTransaction')}</Link>
        </p>
      )}
      <section className="card">
        <div className="form-grid">
          <label>
            {t('purch.order.edit.supplier')}
            <PartnerPicker
              value={header.partnerId === null ? undefined : { id: header.partnerId, name: header.partnerName }}
              placeholder={t('purch.order.edit.supplier')}
              onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
            />
            {fieldError('partnerId')}
          </label>
          <label>
            {t('purch.order.edit.warehouse')}
            <WarehouseSelect
              allowAll={false}
              value={header.warehouseId ?? undefined}
              onChange={(id) => set({ warehouseId: id ?? null })}
              label={t('purch.order.edit.warehouse')}
            />
            {fieldError('warehouseId')}
          </label>
          <label>
            {t(isNote ? 'purch.receipt.manual.arrivalDate' : 'purch.receipt.manual.receiptDate')}
            <DateInput value={header.date} required onChange={(v) => set({ date: v })} aria-label={t('purch.receipt.manual.receiptDate')} />
            {fieldError('date')}
          </label>
          {!isNote && (
            <label>
              {t('purch.receipt.manual.docKind')}
              <select className="cell-input" value={header.docKind} onChange={(e) => set({ docKind: Number(e.target.value) })}>
                <option value={DocKind.deliveryNote}>{t('purch.receipt.manual.docKind.1')}</option>
                <option value={DocKind.invoice}>{t('purch.receipt.manual.docKind.2')}</option>
                <option value={DocKind.none}>{t('purch.receipt.manual.docKind.3')}</option>
              </select>
            </label>
          )}
          {needsDoc && (
            <>
              <label>
                {t('purch.receipt.wizard.docNo')}
                <input className="cell-input" value={header.docNo} maxLength={SUPPLIER_DOC_NO_MAX} onChange={(e) => set({ docNo: e.target.value })} />
                {fieldError('docNo')}
              </label>
              <label>
                {t('purch.receipt.wizard.docDate')}
                <DateInput value={header.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('purch.receipt.wizard.docDate')} />
                {fieldError('docDate')}
              </label>
            </>
          )}
          {!isNote && (
            <label>
              {t('purch.order.edit.currency')}
              <select className="cell-input" value={currency} onChange={(e) => set({ currencyCode: e.target.value })}>
                {currencyOptions(currencies.data, currency).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.text}
                  </option>
                ))}
              </select>
            </label>
          )}
          {isNote && (
            <>
              <label>
                {t('purch.receipt.manual.vehicle')}
                <input className="cell-input" value={header.vehicleNo} maxLength={30} onChange={(e) => set({ vehicleNo: e.target.value })} />
              </label>
              <label>
                {t('purch.receipt.manual.driver')}
                <input className="cell-input" value={header.driverName} maxLength={100} onChange={(e) => set({ driverName: e.target.value })} />
              </label>
              <label>
                UIT
                <input className="cell-input" value={header.transportUit} maxLength={30} onChange={(e) => set({ transportUit: e.target.value })} />
              </label>
            </>
          )}
          <label className="half">
            {t('purch.receipt.manual.notes')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={header.notes} onChange={(e) => set({ notes: e.target.value })} />
          </label>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('purch.receipt.tab.lines')} ({lines.length})
        </h2>
        <table className="simple inline-table order-lines">
          <thead>
            <tr>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col">{t('purch.receipt.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.receipt.manual.qty')}
              </th>
              <th scope="col" className="num">
                {t('purch.receipt.col.price')}
              </th>
              {isNote && <th scope="col">{t('purch.receipt.tr.lot')}</th>}
              {isNote && <th scope="col">{t('purch.receipt.tr.expiry')}</th>}
              <th scope="col">
                <span className="sr-only">{t('purch.price.removeLine')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => {
              const e = showErrors ? errors.lines.get(l.key) : undefined;
              return (
                <tr key={l.key} className={e === undefined ? '' : 'invalid'}>
                  <td>
                    <VariantPicker
                      value={l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }}
                      onChange={(v) => pickVariant(l, v)}
                    />
                  </td>
                  <td>
                    <UomSelect itemId={l.itemId} value={l.uomId} label={t('purch.receipt.col.uom')} onChange={(id) => setLine(l.key, { uomId: id })} />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.qty}
                      aria-label={t('purch.receipt.manual.qty')}
                      aria-invalid={e?.qty === true}
                      onChange={(ev) => setLine(l.key, { qty: ev.target.value })}
                    />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.unitPrice}
                      placeholder={t('purch.order.edit.proposed')}
                      aria-label={t('purch.receipt.col.price')}
                      aria-invalid={e?.price === true}
                      onChange={(ev) => setLine(l.key, { unitPrice: ev.target.value })}
                    />
                  </td>
                  {isNote && (
                    <td>
                      <input
                        className="cell-input"
                        value={l.lot}
                        maxLength={60}
                        aria-label={t('purch.receipt.tr.lot')}
                        onChange={(ev) => setLine(l.key, { lot: ev.target.value })}
                      />
                    </td>
                  )}
                  {isNote && (
                    <td>
                      <DateInput value={l.expiry} onChange={(v) => setLine(l.key, { expiry: v })} aria-label={t('purch.receipt.tr.expiry')} />
                    </td>
                  )}
                  <td>
                    <button
                      type="button"
                      className="icon-btn"
                      aria-label={t('purch.price.removeLine')}
                      onClick={() => setLines(lines.filter((x) => x.key !== l.key))}
                    >
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {showErrors && errors.header.lines !== undefined && (
          <p className="field-error" role="alert">
            {t('purch.order.edit.err.noLines')}
          </p>
        )}
        <UomReadError itemIds={lines.map((l) => l.itemId)} />
        <AddLines
          onGrid={(added) =>
            setLines(
              withGridLines(
                lines,
                added.map((g) => ({ ...emptyManualLine(), ...g })),
                emptyManualLine(),
              ),
            )
          }
        >
          <button type="button" className="btn ghost add-line" onClick={() => setLines([...lines, emptyManualLine()])}>
            <Plus size={16} aria-hidden="true" /> {t('purch.price.addLine')}
          </button>
        </AddLines>
        <p className="muted small">{t(isNote ? 'purch.receipt.manual.noteHint' : 'purch.receipt.manual.receiptHint')}</p>
        <ErrorBanner message={error} />
        {showErrors && manualHasErrors(errors) && (
          <p className="field-error" role="alert">
            {t('purch.price.err.fix')}
          </p>
        )}
        <div className="actions">
          <button type="button" className="btn ghost" disabled={busy} onClick={() => leave('/achizitii/receptii')}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      </section>
    </div>
  );
}
