import { useItem, useItemLookups } from '../items/itemApi';
import { allowedUnits, itemUomIds } from './catalogApi';

/** Alegerea UM-ului unui articol: doar unitatile din setul lui (serverul refuza altele cu 53005); fara articol cunoscut, toate cele active. */
export function UomSelect({ itemId, value, onChange, disabled, invalid, label }: {
  readonly itemId: number | null; readonly value: number | null; readonly onChange: (id: number | null) => void;
  readonly disabled?: boolean; readonly invalid?: boolean; readonly label: string;
}) {
  const lookups = useItemLookups();
  const item = useItem(itemId ?? undefined);
  const units = allowedUnits(lookups.data?.units.filter((u) => u.isActive || u.id === value) ?? [], itemUomIds(item.data, lookups.data?.uomSets), value);
  return (
    <select className="cell-input" value={value ?? ''} disabled={disabled} aria-label={label} aria-invalid={invalid}
      onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}>
      <option value="" />
      {units.map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}
    </select>
  );
}
