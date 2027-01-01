import { useEffect, useMemo, useRef } from 'react';
import { DropDownListComponent, type ChangeEventArgs, type FilteringEventArgs } from '@syncfusion/ej2-react-dropdowns';
import { withSaved, type SavedOption } from '../components/savedOption';
import { useFirstResults } from '../components/useFirstResults';
import { t } from '../i18n';
import { searchItemVariants } from '../items/itemApi';
import { searchVariants } from './documentsApi';
import { useWarehouses } from './inventoryApi';
import { searchPartners } from './lotsApi';

export interface PickItem {
  readonly text: string;
  readonly value: string;
  readonly itemId?: number | undefined;
}

const asVariantItems = (rows: readonly { readonly id: number; readonly code: string; readonly name: string; readonly itemId: number }[]): PickItem[] =>
  rows.map((o) => ({ text: `${o.code} · ${o.name}`, value: String(o.id), itemId: o.itemId }));
const asPartnerItems = (rows: Awaited<ReturnType<typeof searchPartners>>): PickItem[] => rows.map((o) => ({ text: o.name, value: String(o.id) }));
/** Ce articole se pot alege: numai cele stocabile (documentele de stoc), toate sau numai cele nestocabile (cheltuieli, servicii). */
export type VariantKind = 'stock' | 'all' | 'expense';
// Functii create o data (UI-12): altfel lista si-ar reincarca primele rezultate la fiecare redesenare.
const findByKind: Readonly<Record<VariantKind, (text: string) => Promise<PickItem[]>>> = {
  stock: async (text) => asVariantItems(await searchVariants(text, undefined)),
  all: async (text) => asVariantItems(await searchItemVariants(text)),
  expense: async (text) => asVariantItems(await searchItemVariants(text, false)),
};
const findPartners = async (text: string) => asPartnerItems(await searchPartners(text));

/**
 * Lista cu cautare directa pe server (se tasteaza in lista): primele rezultate se incarca la afisare, textul tastat aduce rezultatele
 * potrivite. Cu `selected` nedefinit se comporta ca un adaugator: dupa alegere lista revine goala, iar apelantul pastreaza alegerea.
 */
export function SearchPicker({
  selected,
  find,
  placeholder,
  className,
  onPick,
  width = '260px',
  popupWidth = '340px',
  disabled = false,
}: {
  readonly selected: { id: number | string; label: string } | undefined;
  readonly find: (text: string) => Promise<PickItem[]>;
  readonly placeholder: string;
  readonly className: string;
  readonly onPick: (item: PickItem | undefined) => void;
  readonly width?: string;
  readonly popupWidth?: string;
  readonly disabled?: boolean;
}) {
  const list = useRef<DropDownListComponent>(null);
  const first = useFirstResults(find);
  const selectedId = selected?.id;
  const selectedLabel = selected?.label;
  // Dupa alegere, lista trebuie sa arate ce tine apelantul (alegerea lui sau nimic), nu ce a ales utilizatorul.
  const latest = useRef(selectedId);
  useEffect(() => {
    latest.current = selectedId;
  });
  // Proprietati stabile (UI-12): lista se schimba doar cu alegerea curenta sau cu primele rezultate.
  const items = useMemo<PickItem[]>(() => {
    if (selectedId === undefined || selectedLabel === undefined) {
      return [...first];
    }
    return [{ text: selectedLabel, value: String(selectedId) }, ...first.filter((o) => o.value !== String(selectedId))];
  }, [first, selectedId, selectedLabel]);
  const filtering = useMemo(
    () => (args: FilteringEventArgs) => {
      args.preventDefaultAction = true;
      void find(args.text.trim()).then(
        (rows) => args.updateData(rows as unknown as { [key: string]: object }[]),
        () => args.updateData([]),
      );
    },
    [find],
  );
  const changed = (args: ChangeEventArgs) => {
    if (!args.isInteracted) {
      return;
    }
    const item = args.itemData as unknown as PickItem | null;
    onPick(item === null || item === undefined || args.value === null ? undefined : item);
    setTimeout(() => {
      const wanted = latest.current === undefined ? null : String(latest.current);
      if (list.current !== null && list.current.value !== wanted) {
        list.current.value = wanted;
      }
    }, 0);
  };
  return (
    <span className={`picker ${className}`}>
      <DropDownListComponent
        ref={list}
        dataSource={items as unknown as { [key: string]: object }[]}
        fields={{ text: 'text', value: 'value' }}
        value={selectedId === undefined ? null : String(selectedId)}
        placeholder={placeholder}
        allowFiltering
        filterBarPlaceholder={t('common.searchType')}
        filtering={filtering}
        change={changed}
        showClearButton
        cssClass="erp-search-popup"
        enabled={!disabled}
        width={width}
        popupWidth={popupWidth}
        htmlAttributes={{ 'aria-label': placeholder }}
      />
    </span>
  );
}

/** Alegerea variantei (S4.5), comuna ecranelor de stoc, loturi si serii: cautare directa dupa cod sau denumire. */
export function VariantPicker({
  value,
  onChange,
  disabled = false,
  kind = 'stock',
}: {
  readonly value: { id: number; label: string } | undefined;
  readonly onChange: (v: { id: number; label: string; itemId?: number } | undefined) => void;
  readonly disabled?: boolean;
  readonly kind?: VariantKind;
}) {
  return (
    <SearchPicker
      selected={value}
      find={findByKind[kind]}
      placeholder={t('inv.doc.searchVariant')}
      className="variant-picker"
      popupWidth="640px"
      disabled={disabled}
      onPick={(item) =>
        onChange(item === undefined ? undefined : { id: Number(item.value), label: item.text, ...(item.itemId === undefined ? {} : { itemId: item.itemId }) })
      }
    />
  );
}

/**
 * Gestiunile active ale firmei, cu optiunea „toate” cand allowAll. Gestiunea aleasa ramane in lista si daca a fost dezactivata intre timp; `saved` =
 * gestiunea documentului, cu numele venit odata cu el, pentru cine nu are drept pe ea. `label` = eticheta vizibila a campului, cand nu e „Gestiune”:
 * numele citit de cititorul de ecran trebuie sa o contina. `canClear` false = gestiunea aleasa se schimba, dar nu se scoate.
 */
export function WarehouseSelect({
  value,
  onChange,
  allowAll = true,
  saved = null,
  label = t('inv.col.warehouse'),
  canClear = true,
}: {
  readonly value: number | undefined;
  readonly onChange: (id: number | undefined) => void;
  readonly allowAll?: boolean;
  readonly saved?: SavedOption | null;
  readonly label?: string;
  readonly canClear?: boolean;
}) {
  const warehouses = useWarehouses('');
  const rows = withSaved(
    (warehouses.data?.warehouses ?? []).filter((w) => w.isActive || w.id === value).map((w) => ({ id: w.id, label: `${w.code} · ${w.name}` })),
    saved,
  );
  return (
    <select className="chip" aria-label={label} value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}>
      {(canClear || value === undefined) && <option value="">{t(allowAll ? 'inv.movements.allWarehouses' : 'inv.lot.chooseWarehouse')}</option>}
      {rows.map((w) => (
        <option key={w.id} value={w.id}>
          {w.label}
        </option>
      ))}
    </select>
  );
}

/** Alegerea partenerului (client sau furnizor) dupa nume, cod sau CUI. */
export function PartnerPicker({
  value,
  onChange,
  placeholder,
}: {
  readonly value: { id: number; name: string } | undefined;
  readonly onChange: (p: { id: number; name: string } | undefined) => void;
  readonly placeholder: string;
}) {
  const selected = useMemo(() => (value === undefined ? undefined : { id: value.id, label: value.name }), [value]);
  return (
    <SearchPicker
      selected={selected}
      find={findPartners}
      placeholder={placeholder}
      className="partner-picker"
      onPick={(item) => onChange(item === undefined ? undefined : { id: Number(item.value), name: item.text })}
    />
  );
}
