import { useEffect, useRef } from 'react';
import { errorMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { t } from '../i18n';
import { useItem, useItemLookups, useItemDetails } from '../items/itemApi';
import { allowedUnits, itemUomIds } from './catalogApi';

/**
 * Alegerea UM-ului unui articol: doar unitatile din setul lui (serverul refuza altele cu 53005); fara articol cunoscut, toate cele active. Cand articolul e cunoscut si UM-ul
 * nu e ales, se preia UM de baza al articolului (sau singura unitate permisa); linia goala apare doar cat nu se poate stabili nicio unitate. Cu un set de UM definit lista
 * ofera unitatile setului, iar utilizatorul poate alege alta decat cea de baza. `onSuggest` primeste separat UM-ul preluat, pentru ecranul care nu il socoteste
 * o alegere a utilizatorului; cu `mustChoose` nu se preia nimic: UM-ul se alege de om.
 */
export function UomSelect({
  itemId,
  value,
  onChange,
  onSuggest = onChange,
  mustChoose = false,
  disabled,
  invalid,
  label,
}: {
  readonly itemId: number | null;
  readonly value: number | null;
  readonly onChange: (id: number | null) => void;
  readonly onSuggest?: ((id: number) => void) | undefined;
  readonly mustChoose?: boolean;
  readonly disabled?: boolean;
  readonly invalid?: boolean;
  readonly label: string;
}) {
  const lookups = useItemLookups();
  const item = useItem(itemId ?? undefined);
  const baseId = item.data?.baseUomId;
  // UM de baza prima (de exemplu buc), apoi cele din set (set, cutie…) in ordinea nomenclatorului.
  const units = allowedUnits(lookups.data?.units.filter((u) => u.isActive || u.id === value) ?? [], itemUomIds(item.data, lookups.data?.uomSets), value).sort(
    (a, b) => Number(b.id === baseId) - Number(a.id === baseId),
  );
  const fallback =
    mustChoose || itemId === null || item.data === undefined
      ? undefined
      : (units.find((u) => u.id === baseId)?.id ?? (units.length === 1 ? units[0]?.id : undefined));
  const suggest = useRef(onSuggest);
  useEffect(() => {
    suggest.current = onSuggest;
  });
  // UI-19, exceptie: propunerea se scrie într-un efect fiindcă UM de bază vine cu articolul, citit după alegerea variantei. Fără dependențe, cât UM-ul lipsește:
  // două linii completate deodată pornesc de la aceeași ciornă, deci numai ultima propunere rămâne; cealaltă se reia.
  useEffect(() => {
    if (value === null && fallback !== undefined && disabled !== true) suggest.current(fallback);
  });
  return (
    <select
      className="cell-input"
      value={value ?? fallback ?? ''}
      disabled={disabled}
      aria-label={label}
      aria-invalid={invalid}
      onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
    >
      {value === null && fallback === undefined && <option value="" />}
      {units.map((u) => (
        <option key={u.id} value={u.id}>
          {u.code}
        </option>
      ))}
    </select>
  );
}

/**
 * Sub liniile documentului: de ce nu se propune UM-ul, când articolul unei linii sau unitățile de măsură nu s-au putut citi. O singură dată pe document,
 * oricâte linii ar fi, și numai când o linie are articol; câmpul gol nu spune cauza, iar fără UM documentele de vânzare nu se salvează.
 */
export function UomReadError({ itemIds }: { readonly itemIds: readonly (number | null | undefined)[] }) {
  const lookups = useItemLookups();
  const items = useItemDetails(itemIds);
  const failed = [lookups, ...items].filter((query) => query.isLoadingError);
  if (items.length === 0 || failed.length === 0) return null;
  return (
    <LoadError
      message={t('uom.readError', { cause: errorMessage(failed[0]?.error, t('app.loadError')) })}
      onRetry={() => {
        for (const query of failed) void query.refetch();
      }}
    />
  );
}
