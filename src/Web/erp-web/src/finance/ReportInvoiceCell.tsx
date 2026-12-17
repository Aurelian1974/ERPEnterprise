import { useMemo, useRef } from 'react';
import { SearchPicker, type PickItem } from '../inventory/LotPickers';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { searchReportInvoices, type ExpenseReportInvoice } from './advanceApi';
import { formatAmount } from './cashApi';

const invoiceText = (i: ExpenseReportInvoice) =>
  `${i.documentNo} · ${i.supplierName} · ${isoToRo(i.documentDate)} · ${t('report.invoiceOpen', { amount: formatAmount(i.openAmount), currency: i.currencyCode })}`;

/**
 * Factura de furnizor plătită de angajat, pe linia „Factură pe firmă” a decontului (F1 3.7 regula 1): se alege dintre facturile validate în Achiziții
 * care mai au rest de plată. O factură salvată mai demult și nevalidată încă e semnalată, pentru că oprește validarea decontului.
 */
export function ReportInvoiceCell({
  selected,
  notPosted,
  editable,
  onPick,
}: {
  readonly selected: { id: number; label: string } | undefined;
  readonly notPosted: boolean;
  readonly editable: boolean;
  readonly onPick: (invoice: ExpenseReportInvoice | undefined) => void;
}) {
  // Facturile aduse de căutare, ca alegerea să aibă și restul de plată, nu numai textul din listă.
  const found = useRef(new Map<string, ExpenseReportInvoice>());
  const find = useMemo(
    () =>
      async (text: string): Promise<PickItem[]> =>
        (await searchReportInvoices(text)).map((i) => {
          found.current.set(String(i.id), i);
          return { value: String(i.id), text: invoiceText(i) };
        }),
    [],
  );
  return (
    <>
      {editable ? (
        <SearchPicker
          selected={selected}
          find={find}
          placeholder={t('report.invoice')}
          className="invoice-picker"
          width="220px"
          popupWidth="560px"
          onPick={(item) => onPick(item === undefined ? undefined : found.current.get(item.value))}
        />
      ) : (
        selected !== undefined && <span>{selected.label}</span>
      )}
      {editable && selected === undefined && <div className="muted small">{t('report.invoiceMissing')}</div>}
      {notPosted && (
        <div className="field-error" role="alert">
          {t('report.invoiceNotPosted')}
        </div>
      )}
    </>
  );
}
