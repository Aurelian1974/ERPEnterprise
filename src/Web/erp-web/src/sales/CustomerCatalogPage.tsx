import { decimalOrNull } from '../format/money';
import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { openRecord } from '../components/openRecord';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { useKeptTabs } from '../components/useKeptTabs';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useWarehouses } from '../inventory/inventoryApi';
import { UomSelect } from '../purchasing/UomSelect';
import { t, type TextKey } from '../i18n';
import {
  ItemSource,
  NomenclatureKind,
  dateText,
  errorText,
  fold,
  numberText,
  optionalNumber,
  salesApi,
  salesKeys,
  useCustomerItems,
  useCustomers,
  useDeliveryPoints,
  useSalesNomenclature,
  useSalesZones,
  type CustomerItem,
  type DeliveryPoint,
  type SaveCustomerItem,
} from './salesApi';

type Tab = 'items' | 'points';

/**
 * Vânzări › Catalog clienți (02.03, V1 3.2, 3.3; macheta v1-04): codurile și denumirile clientului pentru variantele noastre, UM-ul de comandă,
 * multiplul și listarea; punctele de livrare pe adresele de tip livrare ale clientului.
 */
export function CustomerCatalogPage() {
  const user = useCurrentUser();
  const canItems = user.data?.permissions.includes('Sales.CustomerItem.Manage') ?? false;
  const canPoints = user.data?.permissions.includes('Sales.CustomerTerms.Manage') ?? false;
  const customers = useCustomers();
  const [search, setSearch] = useState('');
  const [tab, setTab] = useState<Tab>('items');
  const term = fold(search.trim());
  const rows = (customers.data ?? []).filter((c) => term === '' || fold(`${c.partnerName} ${c.partnerCode}`).includes(term));
  const { selected, current: currentId, select, reset } = useGuardedSelection<number>(rows.map((c) => c.partnerId));
  const currentRow = customers.data?.find((c) => c.partnerId === currentId);
  // Numele clientului deschis, tinut minte: cel cautat sau cel iesit din lista nu are rand din care sa se citeasca.
  const [known, setKnown] = useState<{ id: number; name: string } | undefined>();
  if (currentRow !== undefined && (known?.id !== currentRow.partnerId || known.name !== currentRow.partnerName)) {
    setKnown({ id: currentRow.partnerId, name: currentRow.partnerName });
  }
  const currentName = currentRow?.partnerName ?? (known?.id === currentId ? known?.name : undefined) ?? '';
  // La „Ramân” campul de cautare se recreeaza, ca sa nu arate un client care nu s-a deschis.
  const [pickerRevision, setPickerRevision] = useState(0);
  const pick = (p: { id: number; name: string }) =>
    select(p.id, () => {
      setKnown(p);
      setTab('items');
    });

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesCatalog')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesCatalog')}</h1>
          <div className="sub2">{t('sales.cat.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesCustomers')}>
          <label className="stacked">
            {t('sales.cust.open')}
            <PartnerPicker
              key={pickerRevision}
              value={undefined}
              placeholder={t('sales.cust.openPlaceholder')}
              onChange={(p) => {
                if (p !== undefined) {
                  void pick(p).then((opened) => !opened && setPickerRevision((r) => r + 1));
                }
              }}
            />
          </label>
          <input
            className="cell-input"
            type="search"
            value={search}
            placeholder={t('sales.cust.search')}
            aria-label={t('sales.cust.search')}
            onChange={(e) => {
              // Clientul deschis implicit urmeaza lista filtrata, dar numai fara modificari nesalvate (UI-18); cel ales ramane.
              if (selected === undefined) reset();
              setSearch(e.target.value);
            }}
          />
          {customers.isError && <LoadError message={errorText(customers.error)} onRetry={() => void customers.refetch()} />}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <tbody>
                {rows.map((c) => (
                  <tr
                    key={c.partnerId}
                    className={c.partnerId === currentId ? 'current' : ''}
                    onClick={() => void pick({ id: c.partnerId, name: c.partnerName })}
                  >
                    <td>
                      <button
                        type="button"
                        className="link-button"
                        aria-current={c.partnerId === currentId}
                        onClick={() => void pick({ id: c.partnerId, name: c.partnerName })}
                      >
                        {c.partnerName}
                      </button>
                      <div className="muted small">{[c.customerGroupName, c.salesAgentName].filter((x) => x != null).join(' · ')}</div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('sales.cat.scopeNote')}</p>
        </section>
        <section className="card">
          {currentId === undefined ? (
            <p className="muted">{t('sales.cust.pick')}</p>
          ) : (
            <>
              <h2>{currentName}</h2>
              {currentRow !== undefined && (
                <div className="muted">{[currentRow.customerGroupName, currentRow.salesAgentName].filter((x) => x != null).join(' · ')}</div>
              )}
              <div className="tabs" role="tablist" aria-label={currentName}>
                {(['items', 'points'] as const).map((key) => (
                  <button key={key} type="button" role="tab" aria-selected={tab === key} className={tab === key ? 'tab on' : 'tab'} onClick={() => setTab(key)}>
                    {t(key === 'items' ? 'sales.cat.tab.items' : 'sales.cat.tab.points')}
                  </button>
                ))}
              </div>
              <CustomerTabs key={currentId} partnerId={currentId} tab={tab} canItems={canItems} canPoints={canPoints} />
            </>
          )}
        </section>
      </div>
    </div>
  );
}

/** Filele clientului deschis: formularul inceput intr-una ramane cat se citeste cealalta (UI-18). */
function CustomerTabs({
  partnerId,
  tab,
  canItems,
  canPoints,
}: {
  readonly partnerId: number;
  readonly tab: Tab;
  readonly canItems: boolean;
  readonly canPoints: boolean;
}) {
  const keeps = useKeptTabs(tab, ['items', 'points']);
  return (
    <>
      {keeps('items') && (
        <div hidden={tab !== 'items'}>
          <CustomerItemsTab partnerId={partnerId} canManage={canItems} />
        </div>
      )}
      {keeps('points') && (
        <div hidden={tab !== 'points'}>
          <DeliveryPointsTab partnerId={partnerId} canManage={canPoints} />
        </div>
      )}
    </>
  );
}

/** Razele celor doua file, amandoua tinute pe ecran: „Modifica” intr-una nu intreaba de formularul inceput in cealalta (UI-18). */
const ITEMS = 'card:customer-items';
const POINTS = 'card:delivery-points';

const SOURCE: Record<number, TextKey> = {
  [ItemSource.manual]: 'sales.cat.source.1',
  [ItemSource.import]: 'sales.cat.source.2',
  [ItemSource.learned]: 'sales.cat.source.3',
};

function listedText(row: CustomerItem): string {
  if (!row.isListed) return t('sales.cat.notListed');
  if (row.listedFrom != null && row.listedTo != null) return `${dateText(row.listedFrom)} – ${dateText(row.listedTo)}`;
  if (row.listedFrom != null) return t('sales.cat.since', { date: dateText(row.listedFrom) });
  return t('sales.cat.listed');
}

function CustomerItemsTab({ partnerId, canManage }: { readonly partnerId: number; readonly canManage: boolean }) {
  const items = useCustomerItems(partnerId);
  const [selected, setSelected] = useState<CustomerItem | 'new' | undefined>();
  const open = (next: CustomerItem | 'new') => openRecord(selected === 'new' ? {} : selected, next === 'new' ? {} : next, () => setSelected(next), ITEMS);
  const rows = items.data ?? [];
  return (
    <div className="tab-body">
      <div className="toolbar">
        <span className="muted">
          {t('sales.cat.stats', { rows: rows.filter((r) => r.isActive).length, listed: rows.filter((r) => r.isActive && r.isListed).length })}
        </span>
        {canManage && (
          <button type="button" className="btn ghost" onClick={() => open('new')}>
            {t('sales.cat.add')}
          </button>
        )}
      </div>
      {selected !== undefined && (
        <CustomerItemForm
          key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
          partnerId={partnerId}
          row={selected === 'new' ? undefined : selected}
          onDone={() => setSelected(undefined)}
        />
      )}
      {items.isError && <LoadError message={errorText(items.error)} onRetry={() => void items.refetch()} />}
      {items.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.cat.empty')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.cat.col.customer')}</th>
              <th scope="col">{t('sales.cat.col.variant')}</th>
              <th scope="col">{t('sales.cat.col.uom')}</th>
              <th scope="col" className="num">
                {t('sales.cat.col.multiple')}
              </th>
              <th scope="col">{t('sales.cat.col.listed')}</th>
              <th scope="col">{t('sales.cat.col.source')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id} className={r.isActive ? '' : 'muted'} onClick={() => canManage && open(r)}>
                <td>
                  <code>{r.customerCode ?? '—'}</code>
                  <div className="muted small">{r.customerName ?? ''}</div>
                </td>
                <td>
                  {r.variantCode}
                  <div className="muted small">{r.variantName}</div>
                </td>
                <td>{r.orderUomCode}</td>
                <td className="num">{r.orderMultiple == null ? '—' : numberText(r.orderMultiple)}</td>
                <td>{listedText(r)}</td>
                <td>
                  {t(SOURCE[r.source] ?? 'sales.cat.source.1')}
                  {r.companyId == null && <span className="pill">{t('sales.cat.group')}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.cat.note')}</p>
    </div>
  );
}

function CustomerItemForm({ partnerId, row, onDone }: { readonly partnerId: number; readonly row: CustomerItem | undefined; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const initial = {
    variant:
      row === undefined
        ? undefined
        : ({ id: row.itemVariantId, label: `${row.variantCode} · ${row.variantName}` } as { id: number; label: string; itemId?: number } | undefined),
    customerCode: row?.customerCode ?? '',
    customerName: row?.customerName ?? '',
    orderUomId: row?.orderUomId ?? (null as number | null),
    orderMultiple: numberText(row?.orderMultiple),
    isListed: row?.isListed ?? true,
    listedFrom: row?.listedFrom ?? (null as string | null),
    listedTo: row?.listedTo ?? (null as string | null),
    allCompanies: row === undefined ? false : row.companyId == null,
    isActive: row?.isActive ?? true,
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty, ITEMS);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const multiple = optionalNumber(d.orderMultiple);
  const multipleInvalid = multiple !== null && (Number.isNaN(multiple) || multiple <= 0);
  const invalid = d.variant === undefined || d.orderUomId === null || multipleInvalid || (d.customerCode.trim() === '' && d.customerName.trim() === '');

  const save = exclusive(async () => {
    if (d.variant === undefined || d.orderUomId === null) return;
    setError(undefined);
    const body: SaveCustomerItem = {
      id: row?.id ?? null,
      allCompanies: d.allCompanies,
      partnerId,
      itemVariantId: d.variant.id,
      customerCode: d.customerCode.trim() || null,
      customerName: d.customerName.trim() || null,
      orderUomId: d.orderUomId,
      orderMultiple: decimalOrNull(multiple),
      isListed: d.isListed,
      listedFrom: d.listedFrom,
      listedTo: d.listedTo,
      isActive: d.isActive,
      rowVersion: row?.rowVersion ?? null,
      source: row?.source ?? ItemSource.manual,
    };
    try {
      await salesApi.saveCustomerItem(body);
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.customerItems(partnerId) });
      notify(t('common.saved'));
      onDone();
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="card node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.cat.col.variant')} *
          {row === undefined ? (
            <VariantPicker value={d.variant} onChange={(v) => set({ variant: v, orderUomId: null })} />
          ) : (
            <input className="cell-input" disabled value={d.variant?.label ?? ''} />
          )}
        </label>
        <label className="stacked">
          {t('sales.cat.customerCode')}
          <input className="cell-input" value={d.customerCode} maxLength={50} onChange={(e) => set({ customerCode: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.cat.customerName')}
          <input className="cell-input" value={d.customerName} maxLength={200} onChange={(e) => set({ customerName: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.cat.col.uom')} *
          <UomSelect itemId={d.variant?.itemId ?? null} value={d.orderUomId} label={t('sales.cat.col.uom')} onChange={(id) => set({ orderUomId: id })} />
        </label>
        <label className="stacked">
          {t('sales.cat.col.multiple')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={d.orderMultiple}
            aria-invalid={multipleInvalid}
            onChange={(e) => set({ orderMultiple: e.target.value })}
          />
        </label>
        <div />
        <label className="stacked">
          {t('sales.cat.listedFrom')}
          <DateInput value={d.listedFrom} onChange={(v) => set({ listedFrom: v === '' ? null : v })} />
        </label>
        <label className="stacked">
          {t('sales.cat.listedTo')}
          <DateInput value={d.listedTo} onChange={(v) => set({ listedTo: v === '' ? null : v })} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={d.isListed} onChange={(e) => set({ isListed: e.target.checked })} />
        {t('sales.cat.isListed')}
      </label>
      <label className="check">
        <input type="checkbox" checked={d.allCompanies} disabled={row !== undefined} onChange={(e) => set({ allCompanies: e.target.checked })} />
        {t('sales.cat.allCompanies')}
      </label>
      <label className="check">
        <input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={!dirty || invalid}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}

function DeliveryPointsTab({ partnerId, canManage }: { readonly partnerId: number; readonly canManage: boolean }) {
  const points = useDeliveryPoints(partnerId);
  const zones = useSalesZones();
  const [selected, setSelected] = useState<DeliveryPoint | undefined>();
  // Punctul neconfigurat nu are inca id: identitatea lui e adresa.
  const identity = (p: DeliveryPoint) => ({ id: p.partnerAddressId, rowVersion: p.rowVersion });
  const open = (next: DeliveryPoint) => openRecord(selected && identity(selected), identity(next), () => setSelected(next), POINTS);
  const rows = points.data ?? [];
  const zoneName = (id: number | null | undefined) => zones.data?.find((z) => z.id === id)?.code ?? '—';
  return (
    <div className="tab-body">
      <p className="muted">{t('sales.dp.hint')}</p>
      {selected !== undefined && (
        <DeliveryPointForm key={`${selected.partnerAddressId}-${selected.rowVersion ?? ''}`} point={selected} onDone={() => setSelected(undefined)} />
      )}
      {points.isError && <LoadError message={errorText(points.error)} onRetry={() => void points.refetch()} />}
      {points.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.dp.empty')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.dp.col.address')}</th>
              <th scope="col">{t('sales.dp.col.code')}</th>
              <th scope="col">{t('sales.dp.col.zone')}</th>
              <th scope="col">{t('sales.dp.col.window')}</th>
              <th scope="col">GLN</th>
              <th scope="col">{t('sales.dp.col.state')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((p) => (
              <tr key={p.partnerAddressId} onClick={() => canManage && open(p)}>
                <td>
                  {p.addressName ?? p.address}
                  <div className="muted small">{[p.address, p.city, p.countyCode].filter((x) => x != null && x !== '').join(', ')}</div>
                </td>
                <td>{p.code ?? '—'}</td>
                <td>{zoneName(p.salesZoneId)}</td>
                <td>{p.deliveryWindow ?? '—'}</td>
                <td>{p.gln ?? '—'}</td>
                <td>
                  {p.id == null ? (
                    <span className="pill off">{t('sales.dp.unconfigured')}</span>
                  ) : (
                    <span className={p.isActive ? 'pill ok' : 'pill off'}>{t(p.isActive ? 'common.active' : 'common.inactive')}</span>
                  )}
                  {p.isDefault && <span className="pill">{t('sales.dp.default')}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

function DeliveryPointForm({ point, onDone }: { readonly point: DeliveryPoint; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const zones = useSalesZones();
  const shipping = useSalesNomenclature(NomenclatureKind.shippingMethod);
  const warehouses = useWarehouses('');
  const initial = {
    code: point.code ?? '',
    salesZoneId: point.salesZoneId ?? null,
    deliveryWindow: point.deliveryWindow ?? '',
    defaultWarehouseId: point.defaultWarehouseId ?? null,
    shippingMethodId: point.shippingMethodId ?? null,
    instructions: point.instructions ?? '',
    isDefault: point.isDefault,
    isActive: point.id == null ? true : point.isActive,
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial) || point.id == null;
  const guard = useUnsavedChanges(JSON.stringify(d) !== JSON.stringify(initial), POINTS);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const choose = (value: number | null, onChange: (v: number | null) => void, options: { id: number; text: string; active: boolean }[]) => (
    <select className="cell-input" value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}>
      <option value="">{t('common.none')}</option>
      {options
        .filter((o) => o.active || o.id === value)
        .map((o) => (
          <option key={o.id} value={o.id}>
            {o.text}
          </option>
        ))}
    </select>
  );

  const save = exclusive(async () => {
    setError(undefined);
    try {
      await salesApi.saveDeliveryPoint({
        id: point.id ?? null,
        partnerId: point.partnerId,
        partnerAddressId: point.partnerAddressId,
        code: d.code.trim() || null,
        salesZoneId: d.salesZoneId,
        deliveryWindow: d.deliveryWindow.trim() || null,
        defaultWarehouseId: d.defaultWarehouseId,
        shippingMethodId: d.shippingMethodId,
        contactId: point.contactId ?? null,
        instructions: d.instructions.trim() || null,
        isDefault: d.isDefault,
        isActive: d.isActive,
        rowVersion: point.rowVersion ?? null,
      });
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.points(point.partnerId) });
      notify(t('common.saved'));
      onDone();
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="card node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h3 className="form-title">{point.addressName ?? point.address}</h3>
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.dp.col.code')}
          <input className="cell-input" value={d.code} maxLength={20} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.dp.col.zone')}
          {choose(
            d.salesZoneId,
            (v) => set({ salesZoneId: v }),
            (zones.data ?? []).map((z) => ({ id: z.id, text: `${z.code} · ${z.name}`, active: z.isActive })),
          )}
        </label>
        <label className="stacked">
          {t('sales.dp.col.window')}
          <input
            className="cell-input"
            value={d.deliveryWindow}
            maxLength={50}
            placeholder="08:00–12:00"
            onChange={(e) => set({ deliveryWindow: e.target.value })}
          />
        </label>
        <label className="stacked">
          {t('sales.terms.warehouse')}
          {choose(
            d.defaultWarehouseId,
            (v) => set({ defaultWarehouseId: v }),
            (warehouses.data?.warehouses ?? []).map((w) => ({ id: w.id, text: `${w.code} · ${w.name}`, active: w.isActive })),
          )}
        </label>
        <label className="stacked">
          {t('sales.terms.shipping')}
          {choose(
            d.shippingMethodId,
            (v) => set({ shippingMethodId: v }),
            (shipping.data ?? []).map((s) => ({ id: s.id, text: `${s.code} · ${s.name}`, active: s.isActive })),
          )}
        </label>
      </div>
      <label className="stacked">
        {t('sales.dp.instructions')}
        <input className="cell-input" value={d.instructions} maxLength={500} onChange={(e) => set({ instructions: e.target.value })} />
      </label>
      <label className="check">
        <input type="checkbox" checked={d.isDefault} onChange={(e) => set({ isDefault: e.target.checked })} />
        {t('sales.dp.isDefault')}
      </label>
      <label className="check">
        <input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={!dirty}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}
