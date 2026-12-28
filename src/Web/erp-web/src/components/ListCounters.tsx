import type { components } from '../api/schema';
import { formatAmount } from '../finance/cashApi';
import { LoadError } from './LoadError';

/** Câte documente sunt într-o vedere a listei și valoarea lor, pe o monedă; numărate de server pe toate documentele, nu pe rândurile aduse (R258). */
export type ListCounter = components['schemas']['ListCounter'];

/** Ce contează din interogarea contoarelor pentru cum se arată. */
interface CountersAnswer {
  readonly data: readonly ListCounter[] | undefined;
  readonly error: Error | null;
  readonly refetch: () => unknown;
}

/** Numărul documentelor dintr-o vedere; nedefinit cât nu a răspuns serverul. */
export const counterCount = (counters: readonly ListCounter[] | undefined, view: number): number | undefined =>
  counters?.filter((c) => c.view === view).reduce((sum, c) => sum + c.count, 0);

/** Valoarea documentelor dintr-o vedere, pe monede („1.200,50 EUR + 300,00 RON”): o sumă între monede diferite nu are sens. Gol, dacă nu e niciunul. */
export const counterTotals = (counters: readonly ListCounter[] | undefined, view: number): string =>
  (counters ?? [])
    .filter((c) => c.view === view)
    .map((c) => `${formatAmount(c.amount)} ${c.currencyCode}`)
    .join(' + ');

export const countText = (count: number | undefined): string => (count === undefined ? '…' : count.toLocaleString('ro-RO'));

export interface CounterCard<K extends string> {
  readonly key: K;
  /** Numărul vederii în răspunsul serverului. */
  readonly view: number;
  readonly label: string;
  /** Culoarea cardului când vederea are documente. */
  readonly tone?: 'warn' | 'bad';
}

/** Cardurile din capul unei liste: numărul și valoarea documentelor din fiecare vedere; un clic alege vederea. O recitire eșuată lasă cifrele dinainte și o spune. */
export function CounterCards<K extends string>({
  cards,
  counters,
  active,
  onPick,
  noneText,
}: {
  readonly cards: readonly CounterCard<K>[];
  readonly counters: CountersAnswer;
  readonly active: string;
  readonly onPick: (key: K) => void;
  /** Ce scrie sub zero. */
  readonly noneText: string;
}) {
  return (
    <>
      {counters.error !== null && <LoadError message={counters.error.message} onRetry={() => void counters.refetch()} />}
      <div className="kpi-row">
        {cards.map(({ key, view, label, tone }) => {
          const count = counterCount(counters.data, view);
          return (
            <button
              key={key}
              type="button"
              className={`kpi link-card ${tone !== undefined && (count ?? 0) > 0 ? tone : ''}`}
              aria-pressed={active === key}
              onClick={() => onPick(key)}
            >
              <span className="kpi-label">{label}</span>
              <span className="kpi-value">{countText(count)}</span>
              <span className="muted small">{count === 0 ? noneText : counterTotals(counters.data, view)}</span>
            </button>
          );
        })}
      </div>
    </>
  );
}
