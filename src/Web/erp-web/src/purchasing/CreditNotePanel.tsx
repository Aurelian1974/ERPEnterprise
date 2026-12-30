import { useState } from 'react';
import { useNavigate } from 'react-router';
import { DateInput } from '../components/DateInput';
import { ACTION_FORM } from '../components/useActionForm';
import { useDraftGuard } from '../components/useDraftGuard';
import { useErrorStop } from '../components/useErrorStop';
import type { useServerAction } from '../components/useServerAction';
import { todayIso } from '../format/date';
import { isMoney } from '../format/typedNumber';
import { t, type TextKey } from '../i18n';
import { transactionApi } from '../transactions/transactionsApi';
import { moneyText } from './ordersApi';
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
  isRebatable,
  rebatePicks,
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

const HINT: Record<number, TextKey> = { 1: 'purch.invoice.credit.hint.1', 2: 'purch.invoice.credit.hint.2', 3: 'purch.invoice.credit.hint.3' };

/**
 * Asistentul notei de credit din factura furnizorului (FS-FF, A5 4.11): numărul și data documentului furnizorului, liniile cu cantitatea de creditat
 * (în UM de bază) și, dacă e aleasă o linie venită din NIR, motivul: „facturat în plus” sau „se refacturează” (linia întreagă, cantitatea nu se modifică).
 * Pe linia facturată înaintea mărfii, din care s-a făcut un NIR, „se refacturează” se poate alege, dar motivul nu e cerut (R218).
 * La „reducere de preț” (FS-MAN, R212) liniile de marfă și de imobilizare primesc, în locul cantității, valoarea redusă, fără TVA.
 * Limitele și refuzurile le dă serverul; o cantitate sau o valoare scrisă greșit oprește crearea, nu scoate linia de pe notă. Nota se creează ciornă și se deschide fișa ei. „Anulează” închide formularul fără întrebare (UI-18).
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
  const rebate = reason === CreditReason.priceRebate;
  const picks = rebate ? [] : creditPicks(h.id, lines, reason, quantities);
  const rebates = rebate ? rebatePicks(h.id, lines, quantities) : [];
  const needsReason = creditNeedsReason(lines, picks);
  const isWrong = (l: (typeof lines)[number]) => {
    const text = quantities[l.id] ?? '';
    return rebate ? text.trim() !== '' && !isMoney(text, 13) : !creditsWholeLine(l, reason) && invalidOptional(text);
  };
  const hasWrong = lines.some(isWrong);
  const typed = Object.entries(quantities).filter(([, qty]) => qty !== '');
  const guard = useDraftGuard([docNo, docDate, reason, typed], ACTION_FORM);

  const create = async () => {
    if (rebate) return invoiceApi.generateRebateNote(rebates, docNo, docDate);
    const transactions = await transactionApi.forDocument('Purchasing.SupplierCreditNote', new AbortController().signal);
    const transaction = creditTransactionOf(transactions);
    if (transaction === undefined) {
      fail(t('purch.invoice.credit.noTransaction'));
      return false;
    }
    return invoiceApi.generateCreditNote(transaction.id, picks, docNo, docDate, reason);
  };
  const submit = async () => {
    if (stopped(hasWrong)) {
      fail(t(rebate ? 'purch.invoice.credit.rebateInvalid' : 'purch.invoice.credit.qtyInvalid'));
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
            {[CreditReason.overInvoiced, CreditReason.toBeReinvoiced, CreditReason.priceRebate].map((r) => (
              <option key={r} value={r}>
                {t(CREDIT_REASON_LABEL[r] ?? 'purch.invoice.credit.reason.1')}
              </option>
            ))}
          </select>
        </label>
      </div>
      <p className="small">{t(HINT[reason ?? 0] ?? 'purch.invoice.credit.hint.none')}</p>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('purch.receipt.col.item')}</th>
            <th scope="col">{t('purch.invoice.col.source')}</th>
            <th scope="col" className="num">
              {rebate ? t('purch.invoice.credit.col.net', { currency: h.currencyCode }) : t('purch.invoice.credit.col.invoiced')}
            </th>
            <th scope="col" className="num">
              {rebate ? t('purch.invoice.credit.col.rebate', { currency: h.currencyCode }) : t('purch.invoice.credit.col.qty')}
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
                <td className="num">{rebate ? moneyText(l.netAmount) : qtyText(l.qtyBase)}</td>
                <td className="num">
                  {rebate && !isRebatable(l) ? (
                    t('purch.invoice.credit.notRebatable')
                  ) : !isCreditable(l) ? (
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
                      aria-label={t(rebate ? 'purch.invoice.credit.rebateOf' : 'purch.invoice.credit.qtyOf', { item: l.variantCode })}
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
          disabled={
            busy || (picks.length === 0 && rebates.length === 0 && !hasWrong) || docNo.trim() === '' || docDate === '' || (needsReason && reason === null)
          }
          onClick={() => void submit()}
        >
          {t('purch.invoice.credit.act.create')}
        </button>
      </div>
    </div>
  );
}
