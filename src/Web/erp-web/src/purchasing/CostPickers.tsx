import { useCallback, useMemo, useState, type ReactNode } from 'react';
import type { Control, FieldPath, FieldValues } from 'react-hook-form';
import { ErrorBanner, type Option } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { SearchSelectField } from '../components/SearchSelectField';
import { useDebounced } from '../components/useDebounced';
import { useFirstRead } from '../components/useFirstResults';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { CostConsumer, costSources, useCostLines, useCostReceipts, type CostLine, type CostReceipt } from './importApi';
import { invoiceLabel } from './invoicesApi';
import { moneyText } from './ordersApi';
import { problemText } from './purchasingApi';
import { receiptLabel } from './receiptsApi';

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

/**
 * Căutarea pentru câmpul cu listă, cu eroarea ei (lipsa dreptului, serverul oprit) ținută la vedere: câmpul singur ar arăta doar o listă goală.
 * Primele rezultate necitite se spun cu reîncercare, o singură dată (R241): căutarea lor scrie și ea eroarea, cu același text.
 */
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
  const first = useFirstRead(run);
  const cause = first.isError ? problemText(first.error) : undefined;
  const failure = (
    <>
      {cause !== undefined && <LoadError message={cause} onRetry={() => void first.refetch()} />}
      <ErrorBanner message={first.isFetching || error === cause ? undefined : error} />
    </>
  );
  return { failure, run };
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
  const { failure, run } = useSearch(searchDeclarations);
  return (
    <div className="cost-source">
      {failure}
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
  const { failure, run } = useSearch(searchInvoices);
  return (
    <div className="cost-source">
      {failure}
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

/**
 * Documentul care a consumat linia, cum se arată în marcaj: numărul NIR-ului, „un NIR în ciornă” sau data repartizării (documentul CA nu are număr). Documentul pe
 * care utilizatorul nu îl poate deschide (o gestiune nepermisă) vine fără identificator și nu se numește.
 */
function consumerText(line: CostLine): string {
  const hidden = line.consumerId === null || line.consumerId === undefined;
  if (line.consumerKind === CostConsumer.landedCost) {
    return hidden || line.consumerDate === null || line.consumerDate === undefined
      ? t('purch.cost.consumer.allocationHidden')
      : t('purch.cost.consumer.allocation', { date: isoToRo(line.consumerDate) });
  }
  if (hidden) return t('purch.cost.consumer.receiptHidden');
  return line.consumerNumber === null || line.consumerNumber === undefined
    ? t('purch.cost.consumer.receiptDraft')
    : t('purch.cost.consumer.receipt', { number: line.consumerNumber });
}

/** Linia e folosită de chiar NIR-ul deschis: rămâne de ales, fiindcă salvarea lui o rescrie. */
const usedBy = (line: CostLine, receiptId: number | undefined) =>
  receiptId !== undefined && line.consumerKind === CostConsumer.receipt && line.consumerId === receiptId;

/** Linia e deja repartizată pe alt document: nu se poate alege. */
const takenBy = (line: CostLine, receiptId: number | undefined) => line.consumerKind !== null && line.consumerKind !== undefined && !usedBy(line, receiptId);

/**
 * Liniile facturii afișate care nu se pot alege (deja repartizate pe alt document decât NIR-ul deschis). Formularul le scoate din alegere la afișare și la trimitere,
 * deci o linie bifată și repartizată între timp de altcineva nu ajunge în cerere cât timp factura ei e cea afișată. Liniile bifate dintr-o factură care nu mai e
 * afișată (a6-02 ține alegerile din mai multe facturi) nu se pot verifica aici: pe ele le refuză serverul la salvare (`53655`).
 */
export function useTakenCostLines(invoiceId: number | null, receiptId?: number): ReadonlySet<number> {
  const query = useCostLines(invoiceId);
  // Liniile facturii dinainte, ținute la vedere până vin cele noi, nu spun nimic despre factura aleasă.
  const lines = invoiceId === null || query.isPlaceholderData ? undefined : query.data;
  return useMemo(() => new Set((lines ?? []).filter((l) => takenBy(l, receiptId)).map((l) => l.id)), [lines, receiptId]);
}

/**
 * Liniile de cost de achiziție ale facturii alese, cu bifă; `extra` adaugă o celulă pe linia bifată. Linia deja repartizată apare marcată, cu documentul ei, nu se
 * poate bifa și se arată nebifată chiar dacă era aleasă; pe NIR-ul deschis (`receiptId`), liniile folosite de el rămân de ales.
 */
export function CostLinesPicker({
  invoiceId,
  receiptId,
  picked,
  onToggle,
  extra,
  error,
}: {
  invoiceId: number | null;
  receiptId?: number;
  picked: readonly number[];
  onToggle: (lineId: number) => void;
  extra?: (line: CostLine) => ReactNode;
  error: string | undefined;
}) {
  const query = useCostLines(invoiceId);
  const lines = invoiceId === null ? [] : (query.data ?? []);
  // Cât sunt la vedere liniile facturii dinainte, nu se bifează nimic.
  const waiting = query.isPlaceholderData;
  return (
    <div className="cost-picker">
      {query.isError && <LoadError message={problemText(query.error)} onRetry={() => void query.refetch()} />}
      {lines.length > 0 && (
        <table className="simple compact" aria-label={t('purch.cost.invoiceLines')} aria-busy={waiting}>
          <tbody>
            {lines.map((l) => {
              const taken = takenBy(l, receiptId);
              const mark = taken ? t('purch.cost.consumed', { document: consumerText(l) }) : usedBy(l, receiptId) ? t('purch.cost.consumedHere') : undefined;
              // Linia repartizată între timp de altcineva se arată nebifată; formularul o scoate din alegere (useTakenCostLines).
              const checked = picked.includes(l.id) && !(taken && !waiting);
              const markId = `cost-line-${l.id}-mark`;
              return (
                <tr key={l.id}>
                  <td>
                    <label>
                      <input
                        type="checkbox"
                        checked={checked}
                        disabled={waiting || taken}
                        {...(mark === undefined ? {} : { 'aria-describedby': markId })}
                        onChange={() => onToggle(l.id)}
                      />{' '}
                      {`${l.lineNumber}. ${l.variantName}`}
                    </label>
                  </td>
                  <td>
                    {mark !== undefined && (
                      <span id={markId} className={taken ? 'pill off' : 'pill info'}>
                        {mark}
                      </span>
                    )}
                  </td>
                  <td className="num">{moneyText(l.netAmountRon)}</td>
                  {extra !== undefined && <td className="cost-extra">{checked ? extra(l) : null}</td>}
                </tr>
              );
            })}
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
      {receipts.isError && <LoadError message={problemText(receipts.error)} onRetry={() => void receipts.refetch()} />}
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
