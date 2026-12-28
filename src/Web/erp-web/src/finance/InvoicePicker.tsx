import { useState } from 'react';
import { Controller, type Control, type FieldPath, type FieldValues } from 'react-hook-form';
import { absDecimal, sumAmounts } from '../format/money';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';
import { Role, useOpenItems, type OpenItem } from './settlementApi';

/** Facturile de ales pentru o plata (F3 4.2): resturile de sensul rolului (de incasat de la client, de platit furnizorului), fara litigii. */
export function invoiceChoices(items: readonly OpenItem[], role: number): OpenItem[] {
  return items.filter(
    (i) => i.role === role && (role === Role.Customer ? Number(i.openAmount) > 0 : Number(i.openAmount) < 0) && i.kind !== 5 && i.kind !== 10,
  );
}

/** Numarul de comparat, ca in registrul Achizitiilor (A5, regula 2): cu majuscule, fara spatii si fara separatorii „-”, „/” si „.”. */
const numberKey = (number: string) => number.toUpperCase().replace(/[\s\-/.]/g, '');

/**
 * Referinta facturii scrise de mana: „OI:id” cand numarul (al furnizorului sau cel intern) e al uneia deschise din lista; mai multe numere, despartite prin
 * virgula sau punct si virgula, dau „OI:id,OI:id”, in ordinea scrisa, cand toate sunt ale unor facturi deschise. Altfel ramane chiar textul (factura inca
 * neinregistrata). Un numar potrivit cu mai multe facturi (`ambiguous`) nu se ghiceste: se alege din lista sau se scrie numarul intern.
 */
export function invoiceRef(text: string, items: readonly OpenItem[]): { readonly ref: string } | { readonly ambiguous: string } {
  const choices = invoiceChoices(items, Role.Supplier);
  const find = (number: string) => {
    const key = numberKey(number);
    return key === '' ? [] : choices.filter((i) => [i.supplierDocNo ?? '', i.documentNo].some((n) => numberKey(n) === key));
  };
  // Intai textul intreg: si numarul unei singure facturi poate avea virgula in el.
  const whole = find(text);
  const parts = text.split(/[,;]/).filter((part) => part.trim() !== '');
  const numbers = whole.length > 0 ? [text] : parts;
  const matches = numbers.map(find);
  const ambiguous = numbers.find((_, index) => (matches[index]?.length ?? 0) > 1);
  if (ambiguous !== undefined) return { ambiguous: ambiguous.trim() };
  const ids = new Set(matches.flat().map((i) => i.openItemId));
  return { ref: ids.size === 0 || matches.some((m) => m.length === 0) ? text.trim() : [...ids].map((id) => `OI:${String(id)}`).join(',') };
}

/** Numarul facturii pentru om: la furnizor, intai cel scris de el, dupa care o recunoaste utilizatorul, apoi cel intern. */
const invoiceNumber = (item: OpenItem) => (item.supplierDocNo == null ? item.documentNo : `${item.supplierDocNo} (${item.documentNo})`);

/** Eticheta facturii in lista: numarul, restul si scadenta; la o factura in rate, a celei mai vechi rate neachitate, ca in fisa partenerului. */
export function invoiceText(item: OpenItem): string {
  const open = formatAmount(sumAmounts([absDecimal(item.openAmount)]));
  return (
    `${invoiceNumber(item)} · ${t('invoice.rest', { amount: open })}${item.currencyCode === 'RON' ? '' : ` ${item.currencyCode}`} · ${t('invoice.due', { date: isoToRo(item.nextDueDate) })}` +
    (item.isDisputed ? ` · ${t('settle.disputed')}` : '')
  );
}

/** Liniile salvate ale documentului: referinta lor si textul ei pentru om, scris de server. */
type SavedRefs = readonly { readonly settlementRef?: string | null; readonly invoiceText?: string | null }[];

/**
 * Factura stinsa de o linie de plata (F1 4.1, F2 3.6 si 4.4, F3 4.2): lista facturilor deschise ale partenerului pe rol; valoarea e referinta „OI:id” din
 * SettlementRef. Fara alegere, plata merge FIFO, dupa profilul partenerului. O referinta care nu mai e printre cele deschise isi arata numarul: cel venit cu
 * linia salvata (factura stinsa chiar de plata asta) sau cel vazut in lista cat era aleasa (factura stinsa intre timp de altcineva). Un text liber ramane cum
 * e scris.
 * Lista se citeste aici, nu intr-o componenta din interiorul lui `select`: altfel, la sosirea ei, optiunea aleasa se inlocuieste fara ca `select` sa se
 * redeseneze, iar ecranul arata prima optiune in locul facturii alese.
 */
export function InvoiceSelect({
  value,
  onChange,
  onBlur,
  partnerId,
  role,
  label,
  emptyText = t('invoice.fifo'),
  disabled,
  saved = [],
}: {
  readonly value: string | null;
  readonly onChange: (value: string | null) => void;
  readonly onBlur?: () => void;
  readonly partnerId: number;
  readonly role: number;
  readonly label: string;
  /** Ce inseamna lipsa alegerii; implicit, plata merge pe cele mai vechi scadente. */
  readonly emptyText?: string;
  readonly disabled?: boolean;
  /** Liniile salvate ale documentului: din ele se ia numarul unei facturi care nu mai e deschisa. Lipsesc unde alegerea incepe goala. */
  readonly saved?: SavedRefs | undefined;
}) {
  const open = useOpenItems(partnerId, true, role);
  const choices = invoiceChoices(open.data ?? [], role);
  const current = value ?? '';
  const chosen = choices.find((c) => `OI:${c.openItemId}` === current);
  const listed = current === '' || chosen !== undefined;
  // Numarul alegerii, tinut cat e in lista: dupa ce iese din ea, numai de aici se mai stie.
  const [seen, setSeen] = useState({ ref: '', number: '' });
  if (chosen !== undefined && (seen.ref !== current || seen.number !== invoiceNumber(chosen))) setSeen({ ref: current, number: invoiceNumber(chosen) });
  const unlistedText = saved.find((l) => l.settlementRef === current)?.invoiceText ?? (seen.ref === current ? seen.number : current);
  return (
    <select
      className="cell-input"
      aria-label={label}
      value={current}
      disabled={disabled}
      onChange={(e) => onChange(e.target.value === '' ? null : e.target.value)}
      onBlur={onBlur}
    >
      <option value="">{emptyText}</option>
      {!listed && <option value={current}>{unlistedText}</option>}
      {choices.map((c) => (
        <option key={c.openItemId} value={`OI:${c.openItemId}`}>
          {invoiceText(c)}
        </option>
      ))}
    </select>
  );
}

/** Aceeasi alegere, pentru un camp de formular; fara factura, campul ramane gol. */
export function InvoicePicker<T extends FieldValues>({
  control,
  name,
  partnerId,
  role,
  label,
  className,
  saved,
}: {
  readonly control: Control<T>;
  readonly name: FieldPath<T>;
  readonly partnerId: number;
  readonly role: number;
  readonly label: string;
  readonly className?: string;
  readonly saved: SavedRefs | undefined;
}) {
  return (
    <Controller
      control={control}
      name={name}
      render={({ field }) => (
        <label className={className}>
          <span className="sr-only">{label}</span>
          <InvoiceSelect
            value={field.value}
            partnerId={partnerId}
            role={role}
            label={label}
            saved={saved}
            onChange={(value) => field.onChange(value ?? '')}
            onBlur={field.onBlur}
          />
        </label>
      )}
    />
  );
}
