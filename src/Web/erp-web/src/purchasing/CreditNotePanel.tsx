import { useState } from 'react';
import { useNavigate } from 'react-router';
import { DateInput } from '../components/DateInput';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { transactionApi } from '../transactions/transactionsApi';
import { qtyText } from './pricesApi';
import {
  CREDIT_REASON_LABEL,
  CreditReason,
  creditChosen,
  creditNeedsReason,
  creditTransactionOf,
  creditsWholeLine,
  creditPicks,
  creditQtyOf,
  creditQuantitiesOnReason,
  invoiceApi,
  invoicedBase,
  type InvoiceDetail,
} from './invoicesApi';

interface Props {
  invoice: InvoiceDetail;
  busy: boolean;
  /** Rulează acțiunea cu banner de eroare și notificare (`useRunner` al fișei). */
  run: <T>(work: () => Promise<T>, done: string, after?: (result: T) => void) => Promise<void>;
  onClose: () => void;
}

/**
 * Asistentul notei de credit din factura furnizorului (FS-FF, A5 4.11): numărul și data documentului furnizorului, liniile cu cantitatea de creditat
 * (în UM de bază) și, dacă e aleasă o linie venită din NIR, motivul: „facturat în plus” sau „se refacturează” (linia întreagă, cantitatea nu se modifică).
 * Limitele și refuzurile le dă serverul; nota se creează ciornă și se deschide fișa ei.
 */
export function CreditNotePanel({ invoice, busy, run, onClose }: Props) {
  const navigate = useNavigate();
  const [docNo, setDocNo] = useState('');
  const [docDate, setDocDate] = useState(todayIso());
  const [reason, setReason] = useState<number | null>(null);
  const [quantities, setQuantities] = useState<Record<number, string>>({});
  const h = invoice.header;
  const lines = invoice.lines;
  const picks = creditPicks(h.id, lines, reason, quantities);
  const needsReason = creditNeedsReason(lines, picks);

  const create = async () => {
    const transactions = await transactionApi.forDocument('Purchasing.SupplierCreditNote', new AbortController().signal);
    const transaction = creditTransactionOf(transactions);
    if (transaction === undefined) throw new Error(t('purch.invoice.credit.noTransaction'));
    return invoiceApi.generateCreditNote(transaction.id, picks, docNo, docDate, needsReason ? reason : null);
  };

  return (
    <div className="banner warn reason-form">
      <div className="cols3">
        <label className="stacked">
          {t('purch.invoice.credit.docNo')}
          <input className="cell-input" value={docNo} maxLength={50} onChange={(e) => setDocNo(e.target.value)} />
        </label>
        <label className="stacked">
          {t('purch.invoice.credit.docDate')}
          <DateInput value={docDate} required onChange={setDocDate} aria-label={t('purch.invoice.credit.docDate')} />
        </label>
        <label className="stacked">
          {t('purch.invoice.credit.reason')}
          <select
            className="cell-input"
            value={reason ?? ''}
            onChange={(e) => {
              const next = e.target.value === '' ? null : Number(e.target.value);
              setQuantities(creditQuantitiesOnReason(lines, quantities, reason, next));
              setReason(next);
            }}
          >
            <option value="">{t('purch.invoice.credit.reason.none')}</option>
            {[CreditReason.overInvoiced, CreditReason.toBeReinvoiced].map((r) => (
              <option key={r} value={r}>
                {t(CREDIT_REASON_LABEL[r] ?? 'purch.invoice.credit.reason.1')}
              </option>
            ))}
          </select>
        </label>
      </div>
      <p className="small">{t(reason === CreditReason.toBeReinvoiced ? 'purch.invoice.credit.hint.2' : 'purch.invoice.credit.hint.1')}</p>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('purch.receipt.col.item')}</th>
            <th scope="col">{t('purch.invoice.col.source')}</th>
            <th scope="col" className="num">
              {t('purch.invoice.credit.col.invoiced')}
            </th>
            <th scope="col" className="num">
              {t('purch.invoice.credit.col.qty')}
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => {
            const whole = creditsWholeLine(l, reason);
            const chosen = creditChosen(l, quantities);
            return (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  <strong>{l.variantCode}</strong> {l.variantName}
                </td>
                <td>{l.sourceNumber ?? '—'}</td>
                <td className="num">{qtyText(invoicedBase(l))}</td>
                <td className="num">
                  {whole ? (
                    <label className="check">
                      <input
                        type="checkbox"
                        checked={chosen}
                        aria-label={t('purch.invoice.credit.wholeOf', { item: l.variantCode })}
                        onChange={(e) => setQuantities({ ...quantities, [l.id]: e.target.checked ? '1' : '' })}
                      />{' '}
                      {chosen ? qtyText(creditQtyOf(l, reason, quantities)) : t('purch.invoice.credit.wholeLine')}
                    </label>
                  ) : (
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      aria-label={t('purch.invoice.credit.qtyOf', { item: l.variantCode })}
                      value={quantities[l.id] ?? ''}
                      onChange={(e) => setQuantities({ ...quantities, [l.id]: e.target.value })}
                    />
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || picks.length === 0 || docNo.trim() === '' || docDate === '' || (needsReason && reason === null)}
          onClick={() =>
            void run(create, t('purch.invoice.credit.created'), (saved) => {
              onClose();
              void navigate(`/achizitii/facturi/${saved.id}`);
            })
          }
        >
          {t('purch.invoice.credit.act.create')}
        </button>
      </div>
    </div>
  );
}
