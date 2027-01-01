import { Plus, Trash2 } from 'lucide-react';
import type { ReactNode } from 'react';
import { DateInput } from '../components/DateInput';
import { decimalOf } from '../format/money';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { parseDecimal } from './purchasingApi';
import type { ReceiptTrackingInput } from './receiptsApi';

/** Un rând de urmărire scris pe ecran: lotul, datele, seria și cantitatea lui, în unitatea liniei. */
export interface TrackingDraft {
  readonly key: string;
  readonly seq: number | null;
  readonly qty: string;
  readonly lot: string;
  readonly production: string;
  readonly expiry: string;
  readonly serial: string;
  readonly gs1: string | null;
}

let nextKey = 1;
const nz = (text: string) => (text.trim() === '' ? null : text.trim());

/** Rândurile de urmărire ca în cerere. Rândul nou primește un număr nefolosit: numărul după poziție l-ar repeta pe al unui rând păstrat, dacă altul s-a șters înaintea lui. */
export function trackingInput(rows: readonly TrackingDraft[]): ReceiptTrackingInput[] {
  let lastSeq = Math.max(0, ...rows.map((x) => x.seq ?? 0));
  return rows.map((x) => ({
    seq: x.seq ?? ++lastSeq,
    qty: decimalOf(Number.isNaN(parseDecimal(x.qty)) ? 0 : parseDecimal(x.qty)),
    lotCode: nz(x.lot),
    productionDate: nz(x.production),
    expiryDate: nz(x.expiry),
    serialNo: nz(x.serial),
    gs1Raw: x.gs1,
  }));
}

/** Loturile, seriile și termenele unei linii recepționate, comune NIR-ului și facturii cu recepție; rândul nou pornește cu `qty`, cantitatea liniei. */
export function TrackingRows({
  rows,
  editable,
  qty,
  onChange,
  children,
}: {
  readonly rows: readonly TrackingDraft[];
  readonly editable: boolean;
  readonly qty: string;
  readonly onChange: (rows: readonly TrackingDraft[]) => void;
  readonly children?: ReactNode;
}) {
  const set = (index: number, patch: Partial<TrackingDraft>) => onChange(rows.map((x, i) => (i === index ? { ...x, ...patch } : x)));
  return (
    <div className="tracking-panel">
      <div className="small muted tracking-title">{t('purch.receipt.tracking')}</div>
      {rows.length > 0 && (
        <div className="tracking-grid tracking-head" aria-hidden="true">
          <span>{t('purch.receipt.tr.lot')}</span>
          <span>{t('purch.receipt.tr.production')}</span>
          <span>{t('purch.receipt.tr.expiry')}</span>
          <span>{t('purch.receipt.tr.serial')}</span>
          <span className="num">{t('purch.receipt.tr.qty')}</span>
          <span />
        </div>
      )}
      {rows.map((x, i) => (
        <div className="tracking-grid" key={x.key}>
          {editable ? (
            <>
              <input
                className="cell-input"
                value={x.lot}
                maxLength={60}
                aria-label={t('purch.receipt.tr.lot')}
                onChange={(e) => set(i, { lot: e.target.value })}
              />
              <DateInput value={x.production} aria-label={t('purch.receipt.tr.production')} onChange={(v) => set(i, { production: v })} />
              <DateInput value={x.expiry} aria-label={t('purch.receipt.tr.expiry')} onChange={(v) => set(i, { expiry: v })} />
              <input
                className="cell-input"
                value={x.serial}
                maxLength={60}
                aria-label={t('purch.receipt.tr.serial')}
                onChange={(e) => set(i, { serial: e.target.value })}
              />
              <input
                className="cell-input num"
                inputMode="decimal"
                value={x.qty}
                aria-label={t('purch.receipt.tr.qty')}
                onChange={(e) => set(i, { qty: e.target.value })}
              />
              <button type="button" className="icon-btn" aria-label={t('purch.receipt.tr.remove')} onClick={() => onChange(rows.filter((_, k) => k !== i))}>
                <Trash2 size={16} aria-hidden="true" />
              </button>
            </>
          ) : (
            <>
              <span>{x.lot || '—'}</span>
              <span>{x.production === '' ? '—' : isoToRo(x.production)}</span>
              <span>{x.expiry === '' ? '—' : isoToRo(x.expiry)}</span>
              <span>{x.serial || '—'}</span>
              <span className="num">{x.qty}</span>
              <span />
            </>
          )}
        </div>
      ))}
      {editable && (
        <button
          type="button"
          className="link-button"
          onClick={() => onChange([...rows, { key: `n${nextKey++}`, seq: null, qty, lot: '', production: '', expiry: '', serial: '', gs1: null }])}
        >
          <Plus size={14} /> {t('purch.receipt.tr.add')}
        </button>
      )}
      {children}
    </div>
  );
}
