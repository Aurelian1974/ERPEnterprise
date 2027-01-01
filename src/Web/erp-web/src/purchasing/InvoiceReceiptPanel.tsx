import { useState } from 'react';
import { ApiError } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { useDraftGuard } from '../components/useDraftGuard';
import { ambiguousNumberMessage } from '../format/typedNumber';
import { t } from '../i18n';
import { quantityForEdit, useWarehouses } from '../inventory/inventoryApi';
import { InvoiceStatus, makesReceipt, receivedLines, type InvoiceDetail, type InvoiceLine, type InvoiceReceiptInput } from './invoicesApi';
import { qtyText } from './pricesApi';
import { invalidOptional } from './purchasingApi';
import { TrackingRows, trackingInput, type TrackingDraft } from './TrackingRows';

interface ReceiptDraft {
  readonly date: string;
  readonly confirmMarkup: boolean;
  readonly tracking: Readonly<Record<number, readonly TrackingDraft[]>>;
}
const EMPTY: ReceiptDraft = { date: '', confirmMarkup: false, tracking: {} };

/** Ce pleacă la validare: cererea, cu liniile facturii în ordinea ei, ca refuzul să numească linia de pe ecran, sau mesajul câmpului care nu se poate citi. */
type ReceiptRequest = { readonly input: InvoiceReceiptInput; readonly sent: readonly InvoiceLine[] } | { readonly unreadable: string };

/**
 * Recepția scrisă pe factura care o face și pe ea (FF-REC, A5 4.3): data, loturile și confirmarea adaosului negativ pleacă odată cu validarea, deci
 * validarea nu întreabă de ele (raza `page`), dar plecarea de pe pagină da. Pe factura care nu mai așteaptă validarea nu e nimic de păzit.
 */
export function useInvoiceReceipt(invoice: InvoiceDetail) {
  const { behavior, status } = invoice.header;
  const isOpen = makesReceipt(behavior) && (status === InvoiceStatus.draft || status === InvoiceStatus.inApproval);
  const [draft, setDraft] = useState(EMPTY);
  const [askMarkup, setAskMarkup] = useState(false);
  const guard = useDraftGuard(isOpen ? draft : EMPTY, 'page');
  const request = (): ReceiptRequest => {
    const sent = receivedLines(invoice).filter((l) => (draft.tracking[l.id] ?? []).length > 0);
    for (const l of sent) {
      const text = (draft.tracking[l.id] ?? []).map((x) => x.qty).find(invalidOptional);
      if (text !== undefined) {
        return { unreadable: t('purch.receipt.unreadable', { line: l.lineNumber, problem: ambiguousNumberMessage(text) ?? t('validation.number') }) };
      }
    }
    const lines = sent.map((l) => ({ lineId: l.id, tracking: trackingInput(draft.tracking[l.id] ?? []) }));
    return { sent, input: { receiptDate: draft.date === '' ? null : draft.date, lines, confirmNegativeMarkup: draft.confirmMarkup } };
  };
  /** Refuzul adaosului negativ (A4 4.8) aduce bifa de confirmare: bifată din capul locului, ar trece și un adaos pe care nu l-a văzut nimeni. */
  const sending = async <T,>(sent: Promise<T>): Promise<T> => {
    try {
      return await sent;
    } catch (e) {
      if (e instanceof ApiError && e.code === 'PURCH_RECEIPT_NEGATIVE_MARKUP') setAskMarkup(true);
      throw e;
    }
  };
  return {
    isOpen,
    draft,
    askMarkup,
    request,
    sending,
    set: (patch: Partial<ReceiptDraft>) => setDraft((now) => ({ ...now, ...patch })),
    done: () => {
      guard.markClean();
      setDraft(EMPTY);
      setAskMarkup(false);
    },
  };
}

/** Secțiunea „Recepția” a facturii: gestiunea, data NIR-ului și urmărirea fiecărei linii de marfă, folosite la „Validează factura”. */
export function InvoiceReceiptPanel({ invoice, receipt }: { readonly invoice: InvoiceDetail; readonly receipt: ReturnType<typeof useInvoiceReceipt> }) {
  const { draft, askMarkup, set } = receipt;
  const { warehouseId } = invoice.header;
  const warehouse = useWarehouses('').data?.warehouses.find((w) => w.id === warehouseId);
  const name = warehouse !== undefined ? `${warehouse.code} · ${warehouse.name}` : warehouseId === null ? '—' : `#${warehouseId}`;
  return (
    <section className="card" aria-labelledby="invoice-receipt-title">
      <h2 id="invoice-receipt-title">{t('purch.invoice.receipt.title')}</h2>
      <p className="muted small">{t('purch.invoice.receipt.hint', { warehouse: name })}</p>
      <label className="stacked">
        {t('purch.invoice.receipt.date')}
        <DateInput value={draft.date} aria-label={t('purch.invoice.receipt.date')} onChange={(date) => set({ date })} />
        <span className="muted small">{t('purch.invoice.receipt.dateHint')}</span>
      </label>
      <table className="simple receipt-lines">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col" className="c-item">
              {t('purch.receipt.col.item')}
            </th>
            <th scope="col" className="num c-q">
              {t('purch.invoice.col.qty')}
            </th>
          </tr>
        </thead>
        {receivedLines(invoice).map((l) => (
          <tbody key={l.id}>
            <tr>
              <td>{l.lineNumber}</td>
              <td>
                <strong>{l.variantCode}</strong> {l.variantName}
              </td>
              <td className="num">
                {qtyText(l.qty)} {l.uomCode}
              </td>
            </tr>
            <tr className="tracking-row">
              <td colSpan={3}>
                <TrackingRows
                  rows={draft.tracking[l.id] ?? []}
                  editable
                  qty={quantityForEdit(l.qty)}
                  onChange={(rows) => set({ tracking: { ...draft.tracking, [l.id]: rows } })}
                />
              </td>
            </tr>
          </tbody>
        ))}
      </table>
      {askMarkup && (
        <label className="check banner warn">
          <input type="checkbox" checked={draft.confirmMarkup} onChange={(e) => set({ confirmMarkup: e.target.checked })} /> {t('purch.receipt.retail.confirm')}
        </label>
      )}
    </section>
  );
}
