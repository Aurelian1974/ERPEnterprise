import { useEffect, useRef } from 'react';
import { useItem, useItemLookups } from '../items/itemApi';
import { allowedUnits, itemUomIds } from './catalogApi';

/**
 * Alegerea UM-ului unui articol: doar unitatile din setul lui (serverul refuza altele cu 53005); fara articol cunoscut, toate cele active. Cand articolul e cunoscut si UM-ul
 * nu e ales, se preia UM de baza al articolului (sau singura unitate permisa); linia goala apare doar cat nu se poate stabili nicio unitate. Cu un set de UM definit lista
 * ofera unitatile setului, iar utilizatorul poate alege alta decat cea de baza.
 */
export function UomSelect({
  itemId,
  value,
  onChange,
  disabled,
  invalid,
  label,
}: {
  readonly itemId: number | null;
  readonly value: number | null;
  readonly onChange: (id: number | null) => void;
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
    itemId === null || item.data === undefined ? undefined : (units.find((u) => u.id === baseId)?.id ?? (units.length === 1 ? units[0]?.id : undefined));
  const change = useRef(onChange);
  useEffect(() => {
    change.current = onChange;
  });
  useEffect(() => {
    if (value === null && fallback !== undefined && disabled !== true) change.current(fallback);
  }, [value, fallback, disabled]);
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
