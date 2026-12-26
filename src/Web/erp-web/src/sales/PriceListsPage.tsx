import { decimalOf, decimalOrNull } from '../format/money';
import { useState } from 'react';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useExclusive } from '../components/useExclusive';
import { todayIso } from '../format/date';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useCurrencies } from '../rates/ratesApi';
import { t, type TextKey } from '../i18n';
import { NomenclatureKind, dateText, errorText, fold, moneyText, numberText, optionalNumber, parseNumber, useSalesNomenclature } from './salesApi';
import {
  LineView,
  ListKind,
  inEffect,
  pricingApi,
  pricingKeys,
  targetText,
  usePriceListLines,
  usePriceLists,
  useRoundingRules,
  type PriceList,
  type PriceListLine,
} from './pricingApi';

type Filter = 'all' | 'sales' | 'retail' | 'partner';

/** Vânzări › Prețuri › Liste de prețuri (02.03, V2 3.1; macheta v2-01): listele firmei, liniile în vigoare și viitoare, istoricul și atribuirea pe grupe. */
export function PriceListsPage() {
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.PriceList.Manage') ?? false;
  const lists = usePriceLists();
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<Filter>('all');
  const term = fold(search.trim());
  const rows = (lists.data ?? []).filter(
    (l) =>
      (term === '' || fold(`${l.code} ${l.name} ${l.partnerName ?? ''}`).includes(term)) &&
      (filter === 'all' ||
        (filter === 'partner' ? l.partnerId != null : filter === 'retail' ? l.kind === ListKind.retail : l.kind === ListKind.sales && l.partnerId == null)),
  );
  const {
    selected,
    current: currentId,
    select,
    set,
  } = useGuardedSelection<number, 'new'>(
    rows.map((l) => l.id),
    NEW_MODE,
  );
  const current = lists.data?.find((l) => l.id === currentId);

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesPriceLists')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesPriceLists')}</h1>
          <div className="sub2">{t('sales.pl.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesPriceLists')}>
          <div className="toolbar">
            <input
              className="cell-input"
              type="search"
              value={search}
              placeholder={t('sales.pl.search')}
              aria-label={t('sales.pl.search')}
              onChange={(e) => setSearch(e.target.value)}
            />
            {canManage && (
              <button type="button" className="btn ghost" onClick={() => void select('new')}>
                {t('sales.pl.add')}
              </button>
            )}
          </div>
          <div className="chips-row" role="group" aria-label={t('sales.pl.filter')}>
            {(['all', 'sales', 'retail', 'partner'] as const).map((f) => (
              <button key={f} type="button" className={filter === f ? 'chip on' : 'chip'} aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t(`sales.pl.filter.${f}` as TextKey)}
              </button>
            ))}
          </div>
          {lists.isError && <LoadError message={errorText(lists.error)} onRetry={() => void lists.refetch()} />}
          {lists.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.pl.empty')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <tbody>
                {rows.map((l) => (
                  <tr key={l.id} className={l.id === current?.id ? 'current' : ''} onClick={() => void select(l.id)}>
                    <td>
                      <button type="button" className="link-button" aria-current={l.id === current?.id} onClick={() => void select(l.id)}>
                        {l.code}
                      </button>
                      {l.isDefault && <span className="pill ok">{t('sales.pl.default')}</span>}
                      {!l.isActive && <span className="pill off">{t('common.inactive')}</span>}
                      <div className="muted small">{listSummary(l)}</div>
                    </td>
                    <td className="num">{t('sales.pl.lines', { count: l.lineCount })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card">
          {selected === 'new' ? (
            <PriceListForm key="new" list={undefined} lists={lists.data ?? []} canManage={canManage} onSaved={set} />
          ) : current === undefined ? (
            <p className="muted">{t('sales.pl.pick')}</p>
          ) : (
            <>
              <PriceListForm key={current.id} list={current} lists={lists.data ?? []} canManage={canManage} onSaved={set} />
              <LinesSection key={`l-${current.id}`} list={current} canManage={canManage} />
              {canManage && current.partnerId == null && current.kind === ListKind.sales && <AssignGroup key={`g-${current.id}`} list={current} />}
            </>
          )}
        </section>
      </div>
    </div>
  );
}

/** Rezumatul listei: denumirea, moneda, TVA, parintele cu ajustarea, clientul listei proprii. */
export function listSummary(l: PriceList): string {
  const parts = [l.name, `${l.currencyCode}${l.pricesIncludeVat ? ` · ${t('sales.pl.withVat')}` : ''}`];
  if (l.parentCode != null)
    parts.push(t('sales.pl.parentAdj', { code: l.parentCode, pct: `${Number(l.parentAdjustPct) >= 0 ? '+' : ''}${numberText(l.parentAdjustPct)}` }));
  if (l.partnerName != null) parts.push(l.partnerName);
  if (l.requiresApproval) parts.push(t('sales.pl.approval'));
  return parts.join(' · ');
}

function PriceListForm({
  list,
  lists,
  canManage,
  onSaved,
}: {
  readonly list: PriceList | undefined;
  readonly lists: readonly PriceList[];
  readonly canManage: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const rules = useRoundingRules();
  const currencies = useCurrencies();
  const initial = {
    code: list?.code ?? '',
    name: list?.name ?? '',
    kind: list?.kind ?? ListKind.sales,
    currencyCode: list?.currencyCode ?? 'RON',
    pricesIncludeVat: list?.pricesIncludeVat ?? false,
    parentPriceListId: list?.parentPriceListId ?? (null as number | null),
    parentAdjustPct: numberText(list?.parentAdjustPct ?? 0),
    roundingRuleId: list?.roundingRuleId ?? (null as number | null),
    requiresApproval: list?.requiresApproval ?? false,
    validFrom: list?.validFrom ?? todayIso(),
    validTo: list?.validTo ?? (null as string | null),
    partnerId: list?.partnerId ?? (null as number | null),
    partnerName: list?.partnerName ?? '',
    isDefault: list?.isDefault ?? false,
    isActive: list?.isActive ?? true,
    notes: list?.notes ?? '',
  };
  const { draft: d, isDirty: dirty, set, version, saved: keepSaved, reset } = useMergedDraft(initial, list?.rowVersion ?? null);
  const [error, setError] = useState<string | undefined>();
  const retail = d.kind === ListKind.retail;
  const adjust = d.parentPriceListId === null ? 0 : parseNumber(d.parentAdjustPct);
  const adjustInvalid = Number.isNaN(adjust) || adjust < -90 || adjust > 500;
  const invalid = d.code.trim() === '' || d.name.trim() === '' || adjustInvalid || d.validFrom === '';
  const ro = !canManage;
  const locked = list?.isUsed === true;
  // Parintele: o lista generala a firmei, de acelasi fel, aceeasi moneda si aceeasi baza de TVA (52103), nu lista insasi.
  const parents = lists.filter(
    (l) =>
      l.id !== list?.id &&
      l.partnerId == null &&
      l.kind === d.kind &&
      l.currencyCode === d.currencyCode &&
      l.pricesIncludeVat === d.pricesIncludeVat &&
      (l.isActive || l.id === d.parentPriceListId),
  );
  const currencyCodes = (currencies.data ?? []).filter((c) => c.isActive || c.code === d.currencyCode).map((c) => c.code);

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = await pricingApi.saveList({
        id: list?.id ?? null,
        code: d.code.trim().toUpperCase(),
        name: d.name.trim(),
        kind: d.kind,
        currencyCode: retail ? 'RON' : d.currencyCode,
        pricesIncludeVat: retail ? true : d.pricesIncludeVat,
        parentPriceListId: d.parentPriceListId,
        parentAdjustPct: decimalOf(adjust),
        roundingRuleId: d.roundingRuleId,
        precisionPolicyId: list?.precisionPolicyId ?? null,
        requiresApproval: d.requiresApproval,
        validFrom: d.validFrom,
        validTo: d.validTo,
        partnerId: retail ? null : d.partnerId,
        isDefault: retail || d.partnerId !== null ? false : d.isDefault,
        isActive: d.isActive,
        notes: d.notes.trim() === '' ? null : d.notes.trim(),
        rowVersion: version,
      });
      keepSaved(d, saved.rowVersion);
      await queryClient.invalidateQueries({ queryKey: pricingKeys.all });
      notify(t('common.saved'));
      onSaved(saved.id);
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h2 className="form-title">
        {list === undefined ? t('sales.pl.add') : `${list.code} · ${list.name}`}
        {list?.isDefault === true && <span className="pill ok">{t('sales.pl.default')}</span>}
      </h2>
      {list !== undefined && (
        <div className="muted">{t('sales.pl.usage', { customers: list.customerCount, groups: list.groupCount, children: list.childCount })}</div>
      )}
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('field.code')} *
          <input className="cell-input" value={d.code} maxLength={20} disabled={ro || locked} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked">
          {t('field.name')} *
          <input className="cell-input" value={d.name} maxLength={100} disabled={ro} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.pl.kind')}
          <select
            className="cell-input"
            value={d.kind}
            disabled={ro || locked}
            onChange={(e) => {
              const kind = Number(e.target.value);
              set(
                kind === ListKind.retail ? { kind, currencyCode: 'RON', pricesIncludeVat: true, partnerId: null, partnerName: '', isDefault: false } : { kind },
              );
            }}
          >
            <option value={ListKind.sales}>{t('sales.pl.kind.1')}</option>
            <option value={ListKind.retail}>{t('sales.pl.kind.2')}</option>
          </select>
        </label>
        <label className="stacked">
          {t('sales.pl.currency')}
          <select
            className="cell-input"
            value={d.currencyCode}
            disabled={ro || locked || retail}
            onChange={(e) => set({ currencyCode: e.target.value, parentPriceListId: null })}
          >
            {(currencyCodes.includes(d.currencyCode) ? currencyCodes : [d.currencyCode, ...currencyCodes]).map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.pl.parent')}
          <select
            className="cell-input"
            value={d.parentPriceListId ?? ''}
            disabled={ro}
            onChange={(e) =>
              set({ parentPriceListId: e.target.value === '' ? null : Number(e.target.value), ...(e.target.value === '' ? { parentAdjustPct: '0' } : {}) })
            }
          >
            <option value="">{t('common.none')}</option>
            {parents.map((l) => (
              <option key={l.id} value={l.id}>
                {l.code} · {l.name}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.pl.adjust')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={d.parentAdjustPct}
            disabled={ro || d.parentPriceListId === null}
            aria-invalid={adjustInvalid}
            onChange={(e) => set({ parentAdjustPct: e.target.value })}
          />
        </label>
        <label className="stacked">
          {t('sales.pl.rounding')}
          <select
            className="cell-input"
            value={d.roundingRuleId ?? ''}
            disabled={ro}
            onChange={(e) => set({ roundingRuleId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.pl.roundingNone')}</option>
            {(rules.data ?? [])
              .filter((r) => r.isActive || r.id === d.roundingRuleId)
              .map((r) => (
                <option key={r.id} value={r.id}>
                  {r.code} · {r.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.validFrom')} *
          <DateInput value={d.validFrom} required disabled={ro} onChange={(v) => set({ validFrom: v })} />
        </label>
        <label className="stacked">
          {t('sales.validTo')}
          <DateInput value={d.validTo} disabled={ro} onChange={(v) => set({ validTo: v === '' ? null : v })} />
        </label>
        {!retail && (
          <label className="stacked">
            {t('sales.pl.partner')}
            <PartnerPicker
              value={d.partnerId === null ? undefined : { id: d.partnerId, name: d.partnerName || `#${d.partnerId}` }}
              placeholder={t('sales.pl.partnerNone')}
              onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '', ...(p === undefined ? {} : { isDefault: false }) })}
            />
          </label>
        )}
        <label className="stacked wide">
          {t('field.notes')}
          <input className="cell-input" value={d.notes} maxLength={500} disabled={ro} onChange={(e) => set({ notes: e.target.value })} />
        </label>
      </div>
      <div className="chips-row">
        <label className="check inline">
          <input
            type="checkbox"
            checked={retail || d.pricesIncludeVat}
            disabled={ro || locked || retail}
            onChange={(e) => set({ pricesIncludeVat: e.target.checked, parentPriceListId: null })}
          />
          {t('sales.pl.withVat')}
        </label>
        <label className="check inline">
          <input type="checkbox" checked={d.requiresApproval} disabled={ro} onChange={(e) => set({ requiresApproval: e.target.checked })} />
          {t('sales.pl.requiresApproval')}
        </label>
        {!retail && d.partnerId === null && (
          <label className="check inline">
            <input type="checkbox" checked={d.isDefault} disabled={ro} onChange={(e) => set({ isDefault: e.target.checked })} />
            {t('sales.pl.isDefault')}
          </label>
        )}
        <label className="check inline">
          <input type="checkbox" checked={d.isActive} disabled={ro} onChange={(e) => set({ isActive: e.target.checked })} />
          {t('field.isActive')}
        </label>
      </div>
      <p className="muted small">{t(retail ? 'sales.pl.retailHelp' : d.partnerId === null ? 'sales.pl.precedenceHelp' : 'sales.pl.partnerHelp')}</p>
      {canManage && (
        <div className="actions end">
          <button type="button" className="btn ghost" disabled={!dirty} onClick={reset}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="btn primary" disabled={!dirty || invalid}>
            {t('common.save')}
          </button>
        </div>
      )}
    </form>
  );
}

/** Liniile listei: in vigoare azi, in vigoare si viitoare, sau tot istoricul; adaugarea si stergerea liniilor viitoare pe listele fara aprobare. */
function LinesSection({ list, canManage }: { readonly list: PriceList; readonly canManage: boolean }) {
  const [view, setView] = useState<number>(LineView.currentAndFuture);
  const [search, setSearch] = useState('');
  const [adding, setAdding] = useState(false);
  const lines = usePriceListLines(list.id, view);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const today = todayIso();
  const direct = canManage && !list.requiresApproval && list.isActive;
  const term = fold(search.trim());
  const rows = (lines.data ?? []).filter((l) => term === '' || fold(`${targetText(l)} ${l.itemCode}`).includes(term));

  const remove = exclusive(async (line: PriceListLine) => {
    try {
      await pricingApi.deleteLine(list.id, line.id, line.rowVersion);
      await queryClient.invalidateQueries({ queryKey: pricingKeys.all });
      notify(t('sales.pl.lineDeleted'));
    } catch (e) {
      notify(errorText(e), 'error');
    }
  });

  return (
    <section className="card">
      <div className="card-head">
        <h3>{t('sales.pl.linesTitle')}</h3>
        <span className="actions">
          <select className="chip" aria-label={t('sales.pl.view')} value={view} onChange={(e) => setView(Number(e.target.value))}>
            <option value={LineView.today}>{t('sales.pl.view.1')}</option>
            <option value={LineView.currentAndFuture}>{t('sales.pl.view.2')}</option>
            <option value={LineView.history}>{t('sales.pl.view.3')}</option>
          </select>
          {direct && (
            <button type="button" className="btn ghost" onClick={() => setAdding(true)}>
              {t('sales.pl.addLine')}
            </button>
          )}
        </span>
      </div>
      {list.requiresApproval && <p className="muted small">{t('sales.pl.approvalHelp')}</p>}
      {adding && <LineForm list={list} onDone={() => setAdding(false)} />}
      <input
        className="cell-input"
        type="search"
        value={search}
        placeholder={t('sales.pl.searchItem')}
        aria-label={t('sales.pl.searchItem')}
        onChange={(e) => setSearch(e.target.value)}
      />
      {lines.isError && <LoadError message={errorText(lines.error)} onRetry={() => void lines.refetch()} />}
      {lines.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.pl.noLines')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.pl.col.target')}</th>
              <th scope="col" className="num">
                {t('sales.pl.col.minQty')}
              </th>
              <th scope="col" className="num">
                {t('sales.pl.col.price')}
              </th>
              <th scope="col" className="num">
                {t('sales.pl.col.minPrice')}
              </th>
              <th scope="col">{t('sales.pl.col.period')}</th>
              <th scope="col">{t('sales.pl.col.origin')}</th>
              <th scope="col">
                <span className="sr-only">{t('common.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((l) => {
              const live = inEffect(l, today);
              return (
                <tr key={l.id} className={!live && l.validFrom < today ? 'muted' : ''}>
                  <td>
                    {targetText(l)}
                    {l.itemVariantId == null && <span className="pill">{t('sales.pl.model')}</span>}
                    {l.isTemporary && <span className="pill warn">{t('sales.pl.temporary')}</span>}
                  </td>
                  <td className="num">{numberText(l.minQty)}</td>
                  <td className="num">{moneyText(l.price)}</td>
                  <td className="num">{l.minPrice == null ? '—' : moneyText(l.minPrice)}</td>
                  <td>
                    {dateText(l.validFrom)} – {l.validTo == null ? t('sales.pf.open') : dateText(l.validTo)}
                    {live && <span className="pill ok">{t('sales.pl.inEffect')}</span>}
                    {l.validFrom > today && <span className="pill">{t('sales.pl.future')}</span>}
                  </td>
                  <td className="small">{[l.priceChangeNumber, l.createdByName, l.reasonCode, l.notes].filter((x) => x != null && x !== '').join(' · ')}</td>
                  <td>
                    {direct && l.validFrom > today && (
                      <button type="button" className="btn ghost small" onClick={() => void remove(l)}>
                        {t('common.delete')}
                      </button>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}

export function LineForm({ list, onDone }: { readonly list: PriceList; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const reasons = useSalesNomenclature(NomenclatureKind.reasonCode);
  const [variant, setVariant] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [d, setD] = useState({
    wholeItem: false,
    minQty: '0',
    price: '',
    minPrice: '',
    validFrom: todayIso(),
    temporary: false,
    validTo: null as string | null,
    reasonCodeId: null as number | null,
    notes: '',
  });
  const [error, setError] = useState<string | undefined>();
  // Linia în curs de completare e o modificare nesalvată (UI-18); la închiderea formularului garda o uită singură.
  const guard = useDraftGuard([variant?.id, d]);
  const set = (patch: Partial<typeof d>) => setD({ ...d, ...patch });
  const price = parseNumber(d.price);
  const minQty = parseNumber(d.minQty);
  const minPrice = optionalNumber(d.minPrice);
  const retail = list.kind === ListKind.retail;
  const invalid =
    variant === undefined ||
    Number.isNaN(price) ||
    price < 0 ||
    Number.isNaN(minQty) ||
    minQty < 0 ||
    (retail && minQty > 0) ||
    (minPrice !== null && (Number.isNaN(minPrice) || minPrice < 0)) ||
    d.validFrom === '' ||
    (d.temporary && d.validTo === null) ||
    (d.wholeItem && variant?.itemId === undefined);

  const save = exclusive(async () => {
    if (variant === undefined) return;
    setError(undefined);
    try {
      await pricingApi.saveLine({
        id: null,
        priceListId: list.id,
        itemVariantId: d.wholeItem ? null : variant.id,
        itemId: d.wholeItem ? (variant.itemId ?? null) : null,
        minQty: decimalOf(minQty),
        price: decimalOf(price),
        minPrice: decimalOrNull(minPrice),
        validFrom: d.validFrom,
        validTo: d.temporary ? d.validTo : null,
        isTemporary: d.temporary,
        reasonCodeId: d.reasonCodeId,
        notes: d.notes.trim() === '' ? null : d.notes.trim(),
        rowVersion: null,
      });
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: pricingKeys.all });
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
      className="node-form inset"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.pl.col.target')} *
          <VariantPicker value={variant} onChange={setVariant} />
        </label>
        <label className="stacked">
          {t('sales.pl.col.price')} ({list.currencyCode}
          {list.pricesIncludeVat ? `, ${t('sales.pl.withVat')}` : ''}) *
          <input className="cell-input num" inputMode="decimal" value={d.price} onChange={(e) => set({ price: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.pl.col.minQty')}
          <input className="cell-input num" inputMode="decimal" value={d.minQty} disabled={retail} onChange={(e) => set({ minQty: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.pl.col.minPrice')}
          <input className="cell-input num" inputMode="decimal" value={d.minPrice} onChange={(e) => set({ minPrice: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.validFrom')} *
          <DateInput value={d.validFrom} required onChange={(v) => set({ validFrom: v })} />
        </label>
        {d.temporary && (
          <label className="stacked">
            {t('sales.validTo')} *
            <DateInput value={d.validTo} required onChange={(v) => set({ validTo: v === '' ? null : v })} />
          </label>
        )}
        <label className="stacked">
          {t('sales.pl.reason')}
          <select
            className="cell-input"
            value={d.reasonCodeId ?? ''}
            onChange={(e) => set({ reasonCodeId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.none')}</option>
            {(reasons.data ?? [])
              .filter((r) => r.reasonKind === 6 && r.isActive)
              .map((r) => (
                <option key={r.id} value={r.id}>
                  {r.code} · {r.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('field.notes')}
          <input className="cell-input" value={d.notes} maxLength={300} onChange={(e) => set({ notes: e.target.value })} />
        </label>
      </div>
      <div className="chips-row">
        <label className="check inline">
          <input type="checkbox" checked={d.wholeItem} onChange={(e) => set({ wholeItem: e.target.checked })} />
          {t('sales.pl.wholeItem')}
        </label>
        <label className="check inline">
          <input type="checkbox" checked={d.temporary} onChange={(e) => set({ temporary: e.target.checked })} />
          {t('sales.pl.temporaryLine')}
        </label>
      </div>
      <p className="muted small">{t(d.temporary ? 'sales.pl.temporaryHelp' : 'sales.pl.permanentHelp')}</p>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={invalid}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}

/** Atribuirea listei unei grupe comerciale (regula 1); clientii primesc lista in fisa lor (Vânzări › Prețuri). */
export function AssignGroup({ list }: { readonly list: PriceList }) {
  const groups = useSalesNomenclature(NomenclatureKind.customerGroup);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  // Grupa aleasă ține de lista pe care s-a ales: la altă listă selectorul e gol, ca atribuirea să nu ajungă pe lista greșită.
  const [choice, setChoice] = useState<{ readonly listId: number; readonly groupId: number } | undefined>();
  const groupId = choice?.listId === list.id ? choice.groupId : undefined;
  // Grupa ramane aleasa dupa atribuire: atunci nu mai e o modificare nesalvata (UI-18).
  const [assigned, setAssigned] = useState<number | undefined>();
  const guard = useUnsavedChanges(groupId !== undefined && groupId !== assigned);
  const assign = exclusive(async (priceListId: number | null) => {
    if (groupId === undefined) return;
    try {
      await pricingApi.assign(null, groupId, priceListId);
      setAssigned(groupId);
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: pricingKeys.all });
      notify(t('common.saved'));
    } catch (e) {
      notify(errorText(e), 'error');
    }
  });
  return (
    <section className="card">
      <h3>{t('sales.pl.assignTitle')}</h3>
      <div className="toolbar">
        <select
          className="cell-input"
          aria-label={t('sales.pl.group')}
          value={groupId ?? ''}
          onChange={(e) => setChoice(e.target.value === '' ? undefined : { listId: list.id, groupId: Number(e.target.value) })}
        >
          <option value="">{t('sales.pl.group')}</option>
          {(groups.data ?? [])
            .filter((g) => g.isActive)
            .map((g) => (
              <option key={g.id} value={g.id}>
                {g.code} · {g.name}
              </option>
            ))}
        </select>
        <button type="button" className="btn" disabled={groupId === undefined} onClick={() => void assign(list.id)}>
          {t('sales.pl.assign')}
        </button>
        <button type="button" className="btn ghost" disabled={groupId === undefined} onClick={() => void assign(null)}>
          {t('sales.pl.unassign')}
        </button>
      </div>
      <p className="muted small">{t('sales.pl.assignHelp', { count: list.groupCount })}</p>
    </section>
  );
}
