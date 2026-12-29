import { useState } from 'react';
import { useNavigate } from 'react-router';
import { DateInput } from '../components/DateInput';
import { ACTION_FORM } from '../components/useActionForm';
import { useDraftGuard } from '../components/useDraftGuard';
import { useErrorStop } from '../components/useErrorStop';
import type { useServerAction } from '../components/useServerAction';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { transactionApi } from '../transactions/transactionsApi';
import { qtyText } from './pricesApi';
import { invalidOptional } from './purchasingApi';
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
  isCreditable,
  type InvoiceDetail,
} from './invoicesApi';

interface Props {
  readonly invoice: InvoiceDetail;
  readonly busy: boolean;
  /** Acțiunea fișei: blocarea ecranului, eroarea în pagină, recitirea și notificarea. */
  readonly run: ReturnType<typeof useServerAction>['run'];
  /** Eroarea spusă de panou înaintea cererii, în același loc cu refuzurile serverului. */
  readonly fail: (text: string) => void;
  readonly onClose: () => void;
}

/**
 * Asistentul notei de credit din factura furnizorului (FS-FF, A5 4.11): numărul și data documentului furnizorului, liniile cu cantitatea de creditat
 * (în UM de bază) și, dacă e aleasă o linie venită din NIR, motivul: „facturat în plus” sau „se refacturează” (linia întreagă, cantitatea nu se modifică).
 * Limitele și refuzurile le dă serverul; o cantitate scrisă greșit oprește crearea, nu scoate linia de pe notă. Nota se creează ciornă și se deschide fișa ei. „Anulează” închide formularul fără întrebare (UI-18).
 */
export function CreditNotePanel({ invoice, busy, run, fail, onClose }: Props) {
  const navigate = useNavigate();
  const stopped = useErrorStop();
  const [docNo, setDocNo] = useState('');
  const [docDate, setDocDate] = useState(todayIso());
  const [reason, setReason] = useState<number | null>(null);
  const [quantities, setQuantities] = useState<Record<number, string>>({});
  const h = invoice.header;
  const lines = invoice.lines;
  const picks = creditPicks(h.id, lines, reason, quantities);
  const needsReason = creditNeedsReason(lines, picks);
  const isWrong = (l: (typeof lines)[number]) => !creditsWholeLine(l, reason) && invalidOptional(quantities[l.id] ?? '');
  const hasWrong = lines.some(isWrong);
  const typed = Object.entries(quantities).filter(([, qty]) => qty !== '');
  const guard = useDraftGuard([docNo, docDate, reason, typed], ACTION_FORM);

  const create = async () => {
    const transactions = await transactionApi.forDocument('Purchasing.SupplierCreditNote', new AbortController().signal);
    const transaction = creditTransactionOf(transactions);
    if (transaction === undefined) {
      fail(t('purch.invoice.credit.noTransaction'));
      return false;
    }
    return invoiceApi.generateCreditNote(transaction.id, picks, docNo, docDate, needsReason ? reason : null);
  };
  const submit = async () => {
    if (stopped(hasWrong)) {
      fail(t('purch.invoice.credit.qtyInvalid'));
      return;
    }
    let noteId = 0;
    const done = await run(create, 'purch.invoice.credit.created', (saved) => {
      noteId = saved.id;
      guard.markClean();
    });
    if (!done) return;
    onClose();
    void navigate(`/achizitii/facturi/${noteId}`);
  };

  return (
    <div className="banner warn reason-form">
      <div className="cols3">
        <label className="stacked">
          {t('purch.invoice.credit.docNo')}
          {/* Butonul care a deschis formularul dispare din pagină, deci focusul trece pe primul câmp (UI-09). */}
          <input className="cell-input" value={docNo} maxLength={40} autoFocus onChange={(e) => setDocNo(e.target.value)} />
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
                <td className="num">{qtyText(l.qtyBase)}</td>
                <td className="num">
                  {!isCreditable(l) ? (
                    t('purch.invoice.credit.notCreditable')
                  ) : whole ? (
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
                      aria-invalid={isWrong(l)}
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
          disabled={busy || (picks.length === 0 && !hasWrong) || docNo.trim() === '' || docDate === '' || (needsReason && reason === null)}
          onClick={() => void submit()}
        >
          {t('purch.invoice.credit.act.create')}
        </button>
      </div>
    </div>
  );
}
