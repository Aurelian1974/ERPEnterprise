import { useCallback, useState, type ReactNode } from 'react';
import type { Control, FieldPath, FieldValues } from 'react-hook-form';
import { ErrorBanner, type Option } from '../components/Field';
import { SearchSelectField } from '../components/SearchSelectField';
import { useDebounced } from '../components/useDebounced';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { costSources, useCostReceipts, type CostReceipt } from './importApi';
import { invoiceLabel, useInvoice, type InvoiceLine } from './invoicesApi';
import { moneyText } from './ordersApi';
import { problemText } from './purchasingApi';
import { receiptLabel } from './receiptsApi';

/** Felul liniei „Cost de achiziție”: singurul pe care serverul îl repartizează pe NIR-uri (A6 §3.3). */
const COST_LINE_KIND = 3;

const isCostLine = (line: InvoiceLine) => line.lineKind === COST_LINE_KIND;

async function searchInvoices(text: string): Promise<Option[]> {
  const page = await costSources.invoices(text);
  return page.rows.map((i) => ({ value: String(i.id), text: `${invoiceLabel(i.number, i.supplierDocNo)} · ${i.partnerName} · ${isoToRo(i.documentDate)}` }));
}

/** DVI-ul e opțional: lista fără căutare începe cu „fără DVI”. */
async function searchDeclarations(text: string): Promise<Option[]> {
  const page = await costSources.declarations(text);
  const rows = page.rows.map((d) => ({ value: String(d.id), text: `${d.number ?? d.mrn} · ${d.partnerName} · ${isoToRo(d.declarationDate)}` }));
  return text === '' ? [{ value: '', text: t('purch.cost.pick.noDeclaration') }, ...rows] : rows;
}

/** Căutarea pentru câmpul cu listă, cu eroarea ei (lipsa dreptului, serverul oprit) ținută la vedere: câmpul singur ar arăta doar o listă goală. */
function useSearch(search: (text: string) => Promise<Option[]>) {
  const [error, setError] = useState<string | undefined>();
  const run = useCallback(
    async (text: string) => {
      try {
        const options = await search(text);
        setError(undefined);
        return options;
      } catch (e) {
        setError(problemText(e));
        throw e;
      }
    },
    [search],
  );
  return { error, run };
}

/** Eroarea unei alegeri cu bife, sub lista ei. */
function PickError({ message }: { message: string | undefined }) {
  return message === undefined ? null : (
    <span className="field-error" role="alert">
      {message}
    </span>
  );
}

/** DVI-ul (opțional) căutat printre cele validate. */
export function DeclarationField<T extends FieldValues>({ control, name, onPicked }: { control: Control<T>; name: FieldPath<T>; onPicked?: () => void }) {
  const { error, run } = useSearch(searchDeclarations);
  return (
    <div className="cost-source">
      <ErrorBanner message={error} />
      <SearchSelectField
        control={control}
        name={name}
        label={t('purch.cost.declaration')}
        current={undefined}
        search={run}
        {...(onPicked === undefined ? {} : { onPicked })}
      />
    </div>
  );
}

/** Factura de cost căutată printre cele validate care au linii de cost de achiziție. */
export function CostInvoiceField<T extends FieldValues>({ control, name, onPicked }: { control: Control<T>; name: FieldPath<T>; onPicked?: () => void }) {
  const { error, run } = useSearch(searchInvoices);
  return (
    <div className="cost-source">
      <ErrorBanner message={error} />
      <SearchSelectField
        control={control}
        name={name}
        label={t('purch.cost.invoice')}
        current={undefined}
        search={run}
        {...(onPicked === undefined ? {} : { onPicked })}
      />
    </div>
  );
}

/** Liniile de cost de achiziție ale facturii alese, cu bifă; `extra` adaugă o celulă pe linia bifată. */
export function CostLinesPicker({
  invoiceId,
  picked,
  onToggle,
  extra,
  error,
}: {
  invoiceId: number | null;
  picked: readonly number[];
  onToggle: (lineId: number) => void;
  extra?: (line: InvoiceLine) => ReactNode;
  error: string | undefined;
}) {
  const invoice = useInvoice(invoiceId ?? undefined);
  const lines = invoiceId === null ? [] : (invoice.data?.lines ?? []).filter(isCostLine);
  return (
    <div className="cost-picker">
      {invoice.isError && <ErrorBanner message={problemText(invoice.error)} />}
      {lines.length > 0 && (
        <table className="simple compact" aria-label={t('purch.cost.invoiceLines')}>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>
                  <label>
                    <input type="checkbox" checked={picked.includes(l.id)} onChange={() => onToggle(l.id)} /> {`${l.lineNumber}. ${l.variantName}`}
                  </label>
                </td>
                <td className="num">{moneyText(l.netAmountRon)}</td>
                {extra !== undefined && <td className="cost-extra">{picked.includes(l.id) ? extra(l) : null}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <PickError message={error} />
    </div>
  );
}

/** NIR-urile pe care se poate repartiza costul, căutate pe server și aduse pe pagini; cele bifate rămân la vedere, primele. */
export function ReceiptsPicker({ picked, onToggle, error }: { picked: readonly number[]; onToggle: (receiptId: number) => void; error: string | undefined }) {
  const [filter, setFilter] = useState('');
  const receipts = useCostReceipts(useDebounced(filter.trim()));
  // Rândurile bifate se țin minte, ca să rămână afișate și când căutarea aduce altele.
  const [kept, setKept] = useState<readonly CostReceipt[]>([]);
  const pages = receipts.data?.pages ?? [];
  // Un NIR validat între două pagini împinge rândurile: același NIR apare o singură dată.
  const found = [...new Map(pages.flatMap((p) => p.rows).map((r) => [r.id, r])).values()];
  const chosen = kept.filter((r) => picked.includes(r.id));
  const rows = [...chosen, ...found.filter((r) => !picked.includes(r.id))];
  const total = pages.at(-1)?.total ?? 0;
  const toggle = (row: CostReceipt) => {
    if (!picked.includes(row.id)) setKept((current) => [...current.filter((r) => r.id !== row.id), row]);
    onToggle(row.id);
  };
  return (
    <div className="cost-picker">
      {receipts.isError && <ErrorBanner message={problemText(receipts.error)} />}
      <label className="cost-search">
        {t('purch.cost.receipts')}
        <input
          type="search"
          className="cell-input"
          placeholder={t('purch.cost.receiptFilter')}
          maxLength={100}
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          onKeyDown={(e) => {
            // Enter în căutare nu trimite formularul.
            if (e.key === 'Enter') e.preventDefault();
          }}
        />
      </label>
      {rows.length > 0 && (
        <table className="simple compact" aria-label={t('purch.cost.receipts')}>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td>
                  <label>
                    <input type="checkbox" checked={picked.includes(r.id)} onChange={() => toggle(r)} /> {receiptLabel(r.number, r.id)}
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
      )}
      {receipts.isSuccess && found.length === 0 && <p className="muted">{t('purch.cost.pick.noReceipts')}</p>}
      {receipts.hasNextPage && (
        <p className="muted cost-more">
          {t('purch.cost.pick.more', { shown: found.length, total })}{' '}
          <button type="button" className="link" disabled={receipts.isFetchingNextPage} onClick={() => void receipts.fetchNextPage()}>
            {t('purch.cost.pick.loadMore')}
          </button>
        </p>
      )}
      <PickError message={error} />
    </div>
  );
}

/** Bifa unui identificator într-o listă, fără a schimba lista primită. */
export function toggled(list: readonly number[], id: number): number[] {
  return list.includes(id) ? list.filter((x) => x !== id) : [...list, id];
}
