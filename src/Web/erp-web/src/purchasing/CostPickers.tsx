import { useState, type ReactNode } from 'react';
import { ErrorBanner } from '../components/Field';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { CustomsStatus, useCustomsDeclarations } from './importApi';
import { InvoiceStatus, invoiceLabel, useInvoice, useInvoices, type InvoiceLine } from './invoicesApi';
import { moneyText } from './ordersApi';
import { problemText } from './purchasingApi';
import { ReceiptStatus, receiptLabel, useReceipts } from './receiptsApi';

/** Câte NIR-uri arată lista o dată; restul se găsesc prin căutare. */
const RECEIPT_LIMIT = 50;

/** Felul liniei „Cost de achiziție”: singurul pe care serverul îl repartizează pe NIR-uri (A6 §3.3). */
const COST_LINE_KIND = 3;

const isCostLine = (line: InvoiceLine) => line.lineKind === COST_LINE_KIND;

/** DVI-ul (opțional) ales dintre cele validate. */
export function DeclarationSelect({ value, onChange }: { value: number | undefined; onChange: (id: number | undefined) => void }) {
  const declarations = useCustomsDeclarations();
  const rows = (declarations.data ?? []).filter((d) => d.status === CustomsStatus.validated);
  return (
    <>
      {declarations.isError && <ErrorBanner message={problemText(declarations.error)} />}
      <label>
        {t('purch.cost.declaration')}
        <select value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}>
          <option value="">{t('purch.cost.pick.noDeclaration')}</option>
          {rows.map((d) => (
            <option key={d.id} value={d.id}>
              {`${d.number ?? d.mrn} · ${d.partnerName} · ${isoToRo(d.declarationDate)}`}
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

/** Factura de cost aleasă dintre cele validate și liniile ei de cost de achiziție, cu bifă; `extra` adaugă o celulă pe linia bifată. */
export function CostLinesPicker({
  invoiceId,
  onInvoice,
  picked,
  onToggle,
  extra,
}: {
  invoiceId: number | undefined;
  onInvoice: (id: number | undefined) => void;
  picked: ReadonlySet<number>;
  onToggle: (lineId: number) => void;
  extra?: (line: InvoiceLine) => ReactNode;
}) {
  const invoices = useInvoices(InvoiceStatus.validated);
  const invoice = useInvoice(invoiceId);
  const lines = (invoice.data?.lines ?? []).filter(isCostLine);
  const failure = invoices.isError ? invoices.error : invoice.isError ? invoice.error : undefined;
  return (
    <div className="cost-picker">
      {failure !== undefined && failure !== null && <ErrorBanner message={problemText(failure)} />}
      <label>
        {t('purch.cost.invoice')}
        <select value={invoiceId ?? ''} onChange={(e) => onInvoice(e.target.value === '' ? undefined : Number(e.target.value))}>
          <option value="">{t('purch.cost.pick.none')}</option>
          {(invoices.data ?? []).map((i) => (
            <option key={i.id} value={i.id}>
              {`${invoiceLabel(i.number, i.supplierDocNo)} · ${i.partnerName} · ${isoToRo(i.documentDate)}`}
            </option>
          ))}
        </select>
      </label>
      {invoiceId !== undefined && invoice.data !== undefined && lines.length === 0 && <p className="muted">{t('purch.cost.pick.noLines')}</p>}
      {lines.length > 0 && (
        <table className="grid compact" aria-label={t('purch.cost.invoiceLines')}>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>
                  <label>
                    <input type="checkbox" checked={picked.has(l.id)} onChange={() => onToggle(l.id)} /> {`${l.lineNumber}. ${l.variantName}`}
                  </label>
                </td>
                <td className="num">{moneyText(l.netAmountRon)}</td>
                {extra !== undefined && <td>{picked.has(l.id) ? extra(l) : null}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** NIR-urile validate, bifate dintr-o listă căutată după număr, furnizor sau documentul furnizorului. */
export function ReceiptsPicker({ picked, onToggle }: { picked: ReadonlySet<number>; onToggle: (receiptId: number) => void }) {
  const receipts = useReceipts(ReceiptStatus.validated);
  const [filter, setFilter] = useState('');
  const needle = filter.trim().toLocaleLowerCase('ro');
  const matching = (receipts.data ?? []).filter(
    (r) =>
      picked.has(r.id) ||
      needle === '' ||
      [receiptLabel(r.number, r.id), r.partnerName, r.supplierDocNo ?? ''].some((text) => text.toLocaleLowerCase('ro').includes(needle)),
  );
  // Cele bifate rămân mereu la vedere, înaintea celorlalte.
  const shown = [...matching.filter((r) => picked.has(r.id)), ...matching.filter((r) => !picked.has(r.id))].slice(0, RECEIPT_LIMIT);
  return (
    <div className="cost-picker">
      {receipts.isError && <ErrorBanner message={problemText(receipts.error)} />}
      <label>
        {t('purch.cost.receipts')}
        <input type="search" placeholder={t('purch.cost.receiptFilter')} value={filter} onChange={(e) => setFilter(e.target.value)} />
      </label>
      <table className="grid compact" aria-label={t('purch.cost.receipts')}>
        <tbody>
          {shown.map((r) => (
            <tr key={r.id}>
              <td>
                <label>
                  <input type="checkbox" checked={picked.has(r.id)} onChange={() => onToggle(r.id)} /> {receiptLabel(r.number, r.id)}
                </label>
              </td>
              <td>{r.partnerName}</td>
              <td>{isoToRo(r.receiptDate)}</td>
              <td>{r.supplierDocNo ?? ''}</td>
              <td className="num">{moneyText(r.netAmountRon)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {matching.length > shown.length && <p className="muted">{t('purch.cost.pick.more', { shown: shown.length, total: matching.length })}</p>}
    </div>
  );
}

/** Bifa unui identificator într-o mulțime, fără a schimba mulțimea primită. */
export function toggled(set: ReadonlySet<number>, id: number): Set<number> {
  const next = new Set(set);
  if (!next.delete(id)) next.add(id);
  return next;
}
