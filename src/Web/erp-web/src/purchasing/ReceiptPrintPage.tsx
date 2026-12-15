import { Link } from 'react-router';
import { useCurrentUser } from '../api/session';
import { sumAmounts } from '../format/money';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { isoToRo } from '../partners/partnerModel';
import { dateTimeText } from './OrderPage';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { ReceiptScreen } from './ReceiptPage';
import { canPrint, receiptLabel, type ReceiptDetail } from './receiptsApi';

/** Valorile formularului: doar liniile cu marfa acceptata, in lei, cu totalul pe NIR. */
export function printTotals(receipt: Pick<ReceiptDetail, 'lines'>): { net: string; vat: string; gross: string } {
  const lines = receipt.lines.filter((l) => Number(l.acceptedQty) > 0);
  const net = sumAmounts(lines.map((l) => l.netAmountRon));
  const vat = sumAmounts(lines.map((l) => l.vatAmountRon));
  return { net, vat, gross: sumAmounts([net, vat]) };
}

/**
 * NIR-ul tiparit (02.04, A4 3.2, 4.2; macheta a4-05): formularul „Nota de receptie si constatare de diferente” cu datele firmei, ale furnizorului si ale documentului lui,
 * liniile acceptate cu lotul si termenul, valorile in lei si semnaturile. Tiparirea o face browserul (butonul sau Ctrl+P); la NIR in ciorna sau in numarare nu exista
 * formular, fiindca numarul si valorile se fixeaza la validare. Varianta la amanunt (pret de vanzare, adaos, TVA inclus) vine cu recepția la amănunt (A4-A7).
 */
export function ReceiptPrintPage() {
  return <ReceiptScreen>{(receipt) => <PrintBody receipt={receipt} />}</ReceiptScreen>;
}

function PrintBody({ receipt }: { readonly receipt: ReceiptDetail }) {
  const h = receipt.header;
  const user = useCurrentUser();
  const warehouses = useWarehouses('');
  const company = user.data?.companies.find((c) => c.id === user.data?.companyId)?.name ?? '';
  const warehouse = warehouses.data?.warehouses.find((w) => w.id === h.warehouseId);
  if (!canPrint(h)) {
    return (
      <div className="page">
        <p className="banner warn">{t('purch.receipt.print.unavailable')}</p>
        <Link to={`/achizitii/receptii/${h.id}`}>{t('purch.receipt.print.back')}</Link>
      </div>
    );
  }
  const totals = printTotals(receipt);
  const lines = receipt.lines.filter((l) => Number(l.acceptedQty) > 0);
  return (
    <div className="page wide purchasing-page">
      <div className="head no-print">
        <div>
          <Link to={`/achizitii/receptii/${h.id}`}>{t('purch.receipt.print.back')}</Link>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => window.print()}>
            {t('purch.receipt.print.action')}
          </button>
        </div>
      </div>
      <article className="print-sheet card">
        <header className="print-head">
          <div>
            <strong>{company}</strong>
            <div className="small">
              {t('purch.receipt.print.warehouse', { warehouse: warehouse === undefined ? `#${h.warehouseId}` : `${warehouse.code} · ${warehouse.name}` })}
            </div>
          </div>
          <div className="print-title">
            <h1>{t('purch.receipt.print.title')}</h1>
            <div>{t('purch.receipt.print.number', { number: receiptLabel(h.number, h.id), date: isoToRo(h.receiptDate) })}</div>
            {h.isReversal && <div className="pill off">{t('purch.receipt.isReversal')}</div>}
          </div>
        </header>
        <p>
          {t('purch.receipt.print.supplier', { supplier: h.partnerName })}
          {h.supplierDocNo !== null && (
            <> · {t('purch.receipt.print.supplierDoc', { doc: h.supplierDocNo, date: h.supplierDocDate === null ? '' : isoToRo(h.supplierDocDate) })}</>
          )}
          {' · '}
          {t('purch.receipt.print.currency', { currency: h.currencyCode, rate: h.exchangeRate })}
        </p>
        <table className="simple print-table">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col">{t('purch.receipt.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.receipt.col.accepted')}
              </th>
              <th scope="col" className="num">
                {t('purch.receipt.col.price')}
              </th>
              <th scope="col" className="num">
                {t('purch.receipt.col.valueRon')}
              </th>
              <th scope="col" className="num">
                {t('purch.receipt.col.vatPct')}
              </th>
              <th scope="col">{t('purch.receipt.tracking')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  <strong>{l.variantCode}</strong> {l.variantName}
                </td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.acceptedQty)}</td>
                <td className="num">{priceText(l.unitPrice)}</td>
                <td className="num">{moneyText(l.netAmountRon)}</td>
                <td className="num">{qtyText(l.vatPercent)}%</td>
                <td className="small">
                  {receipt.tracking
                    .filter((x) => x.lineId === l.id)
                    .map((x) => [x.lotCode, x.serialNo, x.expiryDate === null ? null : isoToRo(x.expiryDate)].filter(Boolean).join(' · '))
                    .join('; ')}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={5}>{t('purch.receipt.print.net')}</td>
              <td className="num">{moneyText(totals.net)}</td>
              <td colSpan={2} />
            </tr>
            <tr>
              <td colSpan={5}>{t('purch.receipt.print.vat')}</td>
              <td className="num">{moneyText(totals.vat)}</td>
              <td colSpan={2} />
            </tr>
            <tr>
              <td colSpan={5}>
                <strong>{t('purch.receipt.print.gross')}</strong>
              </td>
              <td className="num">
                <strong>{moneyText(totals.gross)}</strong>
              </td>
              <td colSpan={2} />
            </tr>
          </tfoot>
        </table>
        {receipt.lines.some((l) => Number(l.refusedQty) > 0) && (
          <p className="small">
            {t('purch.receipt.print.refused', {
              items: receipt.lines
                .filter((l) => Number(l.refusedQty) > 0)
                .map((l) => `${l.variantCode} ${qtyText(l.refusedQty)} ${l.uomCode}`)
                .join('; '),
            })}
          </p>
        )}
        <footer className="print-signatures">
          <div>
            {t('purch.receipt.print.sigReceiver')}
            <div className="sig-line" />
          </div>
          <div>
            {t('purch.receipt.print.sigAccounting')}
            <div className="sig-line" />
          </div>
          {h.validatedAt !== null && <div className="small muted">{t('purch.receipt.validatedAt', { when: dateTimeText(h.validatedAt) })}</div>}
        </footer>
      </article>
    </div>
  );
}
