import { useEffect, useMemo, useRef, useState } from 'react';
import { X } from 'lucide-react';
import { DropDownListComponent, type ChangeEventArgs, type FilteringEventArgs } from '@syncfusion/ej2-react-dropdowns';
import { t } from '../i18n';
import { searchVariants } from './documentsApi';
import { useWarehouses } from './inventoryApi';
import { searchPartners, type PartnerOption } from './lotsApi';

interface VariantItem { readonly text: string; readonly value: string; readonly itemId: number | undefined }

const asItems = (rows: Awaited<ReturnType<typeof searchVariants>>): VariantItem[] => rows.map((o) => ({ text: `${o.code} · ${o.name}`, value: String(o.id), itemId: o.itemId }));

/**
 * Alegerea variantei (S4.5), comuna ecranelor de stoc, loturi si serii: lista cu cautare directa pe server (se tasteaza codul sau
 * numele in lista). Cu `value` nedefinit se comporta ca un adaugator: dupa alegere lista se goleste, iar apelantul pastreaza alegerea.
 */
export function VariantPicker({ value, onChange }: {
  readonly value: { id: number; label: string } | undefined; readonly onChange: (v: { id: number; label: string; itemId?: number } | undefined) => void;
}) {
  const list = useRef<DropDownListComponent>(null);
  const [first, setFirst] = useState<readonly VariantItem[]>([]);
  useEffect(() => {
    let active = true;
    void searchVariants('', undefined).then((rows) => { if (active) { setFirst(asItems(rows)); } }, () => undefined);
    return () => { active = false; };
  }, []);
  // Proprietati stabile (UI-12): lista se schimba doar cu varianta aleasa sau cu primele rezultate.
  const selectedId = value?.id;
  const selectedLabel = value?.label;
  const items = useMemo<VariantItem[]>(() => {
    if (selectedId === undefined || selectedLabel === undefined) {
      return [...first];
    }
    return [{ text: selectedLabel, value: String(selectedId), itemId: undefined }, ...first.filter((o) => o.value !== String(selectedId))];
  }, [first, selectedId, selectedLabel]);
  const filtering = useMemo(() => (args: FilteringEventArgs) => {
    args.preventDefaultAction = true;
    void searchVariants(args.text.trim(), undefined).then(
      (rows) => args.updateData(asItems(rows) as unknown as { [key: string]: object }[]),
      () => args.updateData([]),
    );
  }, []);
  const changed = (args: ChangeEventArgs) => {
    if (args.isInteracted !== true) {
      return;
    }
    const item = args.itemData as unknown as VariantItem | null;
    if (item === null || item === undefined || args.value === null) {
      onChange(undefined);
      return;
    }
    onChange({ id: Number(item.value), label: item.text, ...(item.itemId === undefined ? {} : { itemId: item.itemId }) });
    if (value === undefined && list.current !== null) {
      list.current.value = null;
    }
  };
  return (
    <span className="picker variant-picker">
      <DropDownListComponent
        ref={list}
        dataSource={items as unknown as { [key: string]: object }[]}
        fields={{ text: 'text', value: 'value' }}
        value={selectedId === undefined ? null : String(selectedId)}
        placeholder={t('inv.doc.searchVariant')}
        allowFiltering
        filterBarPlaceholder={t('common.searchType')}
        filtering={filtering}
        change={changed}
        showClearButton
        width="260px"
        popupWidth="340px"
        htmlAttributes={{ 'aria-label': t('inv.doc.searchVariant') }}
      />
    </span>
  );
}

/** Gestiunile active ale firmei, cu optiunea „toate” cand allowAll. */
export function WarehouseSelect({ value, onChange, allowAll = true }: {
  readonly value: number | undefined; readonly onChange: (id: number | undefined) => void; readonly allowAll?: boolean;
}) {
  const warehouses = useWarehouses('');
  const rows = (warehouses.data?.warehouses ?? []).filter((w) => w.isActive);
  return (
    <select className="chip" aria-label={t('inv.col.warehouse')} value={value ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}>
      {allowAll ? <option value="">{t('inv.movements.allWarehouses')}</option> : <option value="">{t('inv.lot.chooseWarehouse')}</option>}
      {rows.map((w) => <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>)}
    </select>
  );
}

/** Alegerea partenerului (client sau furnizor) dupa nume, cod sau CUI. */
export function PartnerPicker({ value, onChange, placeholder }: {
  readonly value: { id: number; name: string } | undefined; readonly onChange: (p: { id: number; name: string } | undefined) => void;
  readonly placeholder: string;
}) {
  const [search, setSearch] = useState('');
  const [options, setOptions] = useState<PartnerOption[]>([]);
  if (value !== undefined) {
    return <button type="button" className="chip on" onClick={() => onChange(undefined)}>{value.name} <X size={14} aria-hidden="true" /></button>;
  }
  const find = () => void searchPartners(search).then(setOptions, () => setOptions([]));
  return (
    <span className="picker">
      <input className="cell-input" placeholder={placeholder} aria-label={placeholder} value={search} onChange={(e) => setSearch(e.target.value)}
        onKeyDown={(e) => { if (e.key === 'Enter') { find(); } }} />
      <button type="button" className="btn ghost" onClick={find}>{t('inv.doc.find')}</button>
      {options.map((o) => (
        <button key={o.id} type="button" className="chip" onClick={() => { onChange({ id: o.id, name: o.name }); setOptions([]); }}>{o.name}</button>
      ))}
    </span>
  );
}
