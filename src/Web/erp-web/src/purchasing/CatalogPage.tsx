import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useErrorStop } from '../components/useErrorStop';
import { openRecord } from '../components/openRecord';
import { unsavedChanges, type DiscardScope } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { useKeptTabs } from '../components/useKeptTabs';
import { useServerAction } from '../components/useServerAction';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useItemLookups } from '../items/itemApi';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import {
  ItemSource,
  catalogApi,
  catalogKeys,
  catalogStats,
  suppliersWithCatalog,
  draftOfItem,
  emptyItem,
  toSaveItem,
  useMatchRules,
  useCatalogOverview,
  useSupplierItems,
  useSupplierTermsList,
  useUomMaps,
  validateItem,
  type ItemDraft,
  type MatchRule,
  type SupplierItem,
  type UomMap,
} from './catalogApi';
import { CostTargetFields } from './CostTargetFields';
import { PATTERN_LENGTH } from './inboxMatch';
import { ImportRunner } from './ImportPanel';
import { UomSelect } from './UomSelect';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { LoadError } from '../components/LoadError';

type Tab = 'items' | 'rules' | 'uoms';

/** Catalogul tuturor furnizorilor: rândurile celui deschis și lista din stânga, făcută din toate. */
const ALL_ITEMS = ['purchasing', 'supplier-items'] as const;

const SOURCE_LABEL: Record<number, TextKey> = {
  [ItemSource.manual]: 'purch.cat.source.1',
  [ItemSource.import]: 'purch.cat.source.2',
  [ItemSource.learned]: 'purch.cat.source.3',
};

/**
 * Achizitii › Furnizori › Catalog furnizori (02.04, A1 3.5, 4.3; macheta a1-04): codurile si denumirile furnizorului legate de variantele
 * noastre, regulile de potrivire pe denumire si maparea UM a furnizorului. Folosit la e-Factura primite, la comenzi si la necesar.
 */
export function CatalogPage() {
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Purch.SupplierItem.Manage') ?? false;
  const suppliers = useSupplierTermsList();
  const [tab, setTab] = useState<Tab>('items');
  const overview = useCatalogOverview();
  const rows = suppliersWithCatalog(overview.data ?? []);
  const { current: currentId, select, set } = useGuardedSelection<number>(rows.map((s) => s.partnerId));
  const currentRow = rows.find((s) => s.partnerId === currentId);
  // Numele furnizorului deschis, ținut minte: cel căutat sau cel ieșit din listă nu are rând din care să se citească.
  const [known, setKnown] = useState<{ id: number; name: string } | undefined>();
  if (currentRow !== undefined && (known?.id !== currentRow.partnerId || known.name !== currentRow.partnerName)) {
    setKnown({ id: currentRow.partnerId, name: currentRow.partnerName });
  }
  const currentName = currentRow?.partnerName ?? (known?.id === currentId ? known?.name : undefined) ?? '';
  const current = currentId === undefined ? undefined : { id: currentId, name: currentName };
  // Căutarea arată numai furnizorul ales de utilizator, nu și primul din listă, chiar dacă modificările lui îl țin deschis.
  const [isPicked, setIsPicked] = useState(false);
  /** UI-18: alt furnizor înlocuiește fișa deschisă numai cu acordul utilizatorului, dacă are modificări nesalvate. */
  const pick = (p: { id: number; name: string }) =>
    void select(p.id, () => {
      setKnown(p);
      setIsPicked(true);
      setTab('items');
    });
  /** Fără furnizor ales se deschide primul din listă; dacă e chiar cel deschis, fișa lui rămâne cum e. */
  const clear = () => {
    const first = () => {
      set(undefined);
      setIsPicked(false);
      setTab('items');
    };
    if (rows[0]?.partnerId === currentId) first();
    else unsavedChanges.whenDiscarded(first, 'form');
  };
  const terms = suppliers.data?.find((s) => s.partnerId === current?.id);

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('purch.menu.suppliers')} › {t('menu.supplierCatalog')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.supplierCatalog')}</h1>
          <div className="sub2">{t('purch.cat.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('purch.cat.suppliers')}>
          <label className="stacked">
            {t('purch.cat.supplier')}
            <PartnerPicker
              value={isPicked ? current : undefined}
              placeholder={t('purch.cat.supplierPlaceholder')}
              onChange={(p) => (p === undefined ? clear() : pick(p))}
            />
          </label>
          {overview.isError && <LoadError message={problemText(overview.error)} onRetry={() => void overview.refetch()} />}
          {overview.data !== undefined && rows.length === 0 && <p className="muted">{t('purch.cat.noCatalogs')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <thead>
                <tr>
                  <th scope="col">{t('purch.cat.withCatalog')}</th>
                  <th scope="col" className="num">
                    {t('purch.cat.col.rows')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((s) => (
                  <tr key={s.partnerId} className={s.partnerId === current?.id ? 'current' : ''} onClick={() => pick({ id: s.partnerId, name: s.partnerName })}>
                    <td>
                      <button
                        type="button"
                        className="link-button"
                        aria-current={s.partnerId === current?.id}
                        onClick={() => pick({ id: s.partnerId, name: s.partnerName })}
                      >
                        {s.partnerName}
                      </button>
                      {suppliers.data?.find((x) => x.partnerId === s.partnerId)?.isBlocked === true && (
                        <span className="pill bad">{t('purch.cat.blocked')}</span>
                      )}
                      {s.learned > 0 && <div className="muted small">{t('purch.cat.learnedCount', { count: s.learned })}</div>}
                    </td>
                    <td className="num">{s.rows}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('purch.cat.scopeNote')}</p>
        </section>
        {current === undefined ? (
          <section className="card">
            <p className="muted">{t('purch.cat.pick')}</p>
          </section>
        ) : (
          <section className="card" aria-labelledby="cat-title">
            <div className="card-head">
              <h2 id="cat-title">
                {current.name}
                {terms?.isBlocked === true && (
                  <>
                    {' '}
                    <span className="pill bad">{t('purch.cat.blocked')}</span>
                  </>
                )}
              </h2>
            </div>
            {terms !== undefined && (
              <p className="muted small">{t('purch.cat.termsFull', { currency: terms.currencyCode, days: terms.paymentTermDays, lead: terms.leadTimeDays })}</p>
            )}
            <div className="tabs" role="tablist">
              {(['items', 'rules', 'uoms'] as const).map((id) => (
                <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
                  {t(`purch.cat.tab.${id}`)}
                </button>
              ))}
            </div>
            <SupplierTabs key={current.id} partnerId={current.id} tab={tab} canManage={canManage} />
          </section>
        )}
      </div>
    </div>
  );
}

/** Filele furnizorului deschis: formularul început într-una rămâne cât se citesc celelalte (UI-18). */
function SupplierTabs({ partnerId, tab, canManage }: { readonly partnerId: number; readonly tab: Tab; readonly canManage: boolean }) {
  const keeps = useKeptTabs(tab, ['items', 'rules', 'uoms']);
  return (
    <>
      {keeps('items') && (
        <div hidden={tab !== 'items'}>
          <ItemsTab partnerId={partnerId} canManage={canManage} />
        </div>
      )}
      {keeps('rules') && (
        <div hidden={tab !== 'rules'}>
          <RulesTab partnerId={partnerId} canManage={canManage} />
        </div>
      )}
      {keeps('uoms') && (
        <div hidden={tab !== 'uoms'}>
          <UomsTab partnerId={partnerId} canManage={canManage} />
        </div>
      )}
    </>
  );
}

/** Razele celor trei file, toate ținute pe ecran: „Modifică” într-una nu întreabă de formularul început în alta (UI-18). */
const ITEMS = 'card:supplier-items';
const RULES = 'card:supplier-rules';
const UOMS = 'card:supplier-uoms';

/**
 * Dezactivarea sau ștergerea unui rând din listă. Dacă rândul e chiar cel deschis în formular, formularul se închide, după întrebare: cu
 * versiunea dinaintea acțiunii nu s-ar mai putea salva. Formularul altui rând rămâne cum e.
 */
const actOnRow = (isOpen: boolean, close: () => void, write: () => void, scope: DiscardScope) => {
  if (!isOpen) {
    write();
    return;
  }
  unsavedChanges.whenDiscarded(() => {
    close();
    write();
  }, scope);
};

function ItemsTab({ partnerId, canManage }: { readonly partnerId: number; readonly canManage: boolean }) {
  const stopped = useErrorStop();
  const queryClient = useQueryClient();
  const [includeInactive, setIncludeInactive] = useState(false);
  const items = useSupplierItems(partnerId, includeInactive);
  const [draft, setDraft] = useState<ItemDraft | undefined>();
  const [showErrors, setShowErrors] = useState(false);
  const guard = useDraftGuard(draft, ITEMS);
  const { busy, error, setError, run } = useServerAction(ALL_ITEMS);
  const [importOpen, setImportOpen] = useState(false);
  const errors = draft === undefined ? {} : validateItem(draft);
  const stats = catalogStats(items.data ?? []);
  const refresh = () => queryClient.invalidateQueries({ queryKey: ALL_ITEMS });
  const set = (patch: Partial<ItemDraft>) => draft !== undefined && setDraft({ ...draft, ...patch });

  /** Ce se deschide sau se închide e punctul de pornire al modificărilor. */
  const open = (next: ItemDraft | undefined) => {
    setDraft(next);
    setShowErrors(false);
    setError(undefined);
    guard.markClean();
  };
  const save = () => {
    if (draft === undefined) return;
    setShowErrors(true);
    if (stopped(Object.keys(errors).length > 0)) return;
    void run(
      () => catalogApi.saveItem(toSaveItem(draft, partnerId)),
      'purch.cat.saved',
      () => open(undefined),
    );
  };
  const toggleActive = (item: SupplierItem) =>
    actOnRow(
      draft?.id === item.id,
      () => open(undefined),
      () => void run(() => catalogApi.setItemActive(item.id, !item.isActive), item.isActive ? 'purch.cat.deactivated' : 'purch.cat.activated'),
      ITEMS,
    );
  const shown = (key: keyof typeof errors) => showErrors && errors[key] === true;

  return (
    <>
      <div className="kv2">
        <div>
          <div className="l">{t('purch.cat.stat.active')}</div>
          <div className="v">{stats.active}</div>
        </div>
        <div>
          <div className="l">{t('purch.cat.stat.learned')}</div>
          <div className="v">{stats.learned}</div>
        </div>
        <div>
          <div className="l">{t('purch.cat.stat.preferred')}</div>
          <div className="v">{stats.preferred}</div>
        </div>
      </div>
      <div className="filter-row">
        <label className="check">
          <input type="checkbox" checked={includeInactive} onChange={(e) => setIncludeInactive(e.target.checked)} /> {t('purch.cat.showInactive')}
        </label>
      </div>
      {items.data === undefined &&
        (items.isError ? (
          <LoadError message={problemText(items.error)} onRetry={() => void items.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ))}
      {items.data?.length === 0 && <p className="muted">{t('purch.cat.noItems')}</p>}
      {items.data !== undefined && items.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('purch.cat.col.supplierItem')}</th>
              <th scope="col">{t('purch.cat.col.sku')}</th>
              <th scope="col">{t('purch.cat.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.cat.col.minMultiple')}
              </th>
              <th scope="col" className="num">
                {t('purch.cat.col.days')}
              </th>
              <th scope="col" className="num">
                {t('purch.cat.col.lastPrice')}
              </th>
              <th scope="col">{t('purch.cat.col.source')}</th>
              <th scope="col">{t('purch.cat.col.scope')}</th>
              <th scope="col">{t('purch.cat.col.preferred')}</th>
              {canManage && (
                <th scope="col">
                  <span className="sr-only">{t('purch.price.col.actions')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {items.data.map((i) => (
              <tr key={i.id} className={i.isActive ? '' : 'off'}>
                <td>
                  <strong>{i.supplierCode ?? '—'}</strong>
                  {i.supplierName !== null && <div className="muted small">{i.supplierName}</div>}
                  {i.gtin !== null && <div className="muted small">GTIN {i.gtin}</div>}
                </td>
                <td>
                  <span className="code">{i.variantCode}</span>
                  <div className="muted small">{i.variantName}</div>
                </td>
                <td>{i.purchaseUomCode}</td>
                <td className="num">{`${i.minOrderQty === null ? '—' : qtyText(i.minOrderQty)} · ${i.orderMultiple === null ? '—' : qtyText(i.orderMultiple)}`}</td>
                <td className="num">{i.leadTimeDays ?? '—'}</td>
                <td className="num">
                  {i.lastPrice === null ? '—' : `${priceText(i.lastPrice)} ${i.lastPriceCurrency ?? ''}`}
                  {i.lastPurchaseDate !== null && <div className="muted small">{isoToRo(i.lastPurchaseDate)}</div>}
                </td>
                <td>
                  <span className={i.source === ItemSource.learned ? 'pill info' : 'pill'}>{t(SOURCE_LABEL[i.source] ?? 'purch.cat.source.1')}</span>
                </td>
                <td>{t(i.companyId === null ? 'purch.cat.scope.all' : 'purch.cat.scope.company')}</td>
                <td>{i.isPreferred ? t('common.yes') : ''}</td>
                {canManage && (
                  <td className="row-actions">
                    <button type="button" className="btn ghost small" onClick={() => openRecord(draft, i, () => open(draftOfItem(i)), ITEMS)}>
                      {t('common.edit')}
                    </button>
                    <button type="button" className="btn ghost small" disabled={busy} onClick={() => toggleActive(i)}>
                      {t(i.isActive ? 'purch.cat.deactivate' : 'purch.cat.activate')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {!(items.data ?? []).every((i) => i.variantIsActive) && <p className="muted small">{t('purch.cat.inactiveVariant')}</p>}
      <ErrorBanner message={error} />
      {canManage && draft === undefined && (
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => setImportOpen(!importOpen)} aria-expanded={importOpen}>
            {t('purch.cat.importExcel')}
          </button>
          <button type="button" className="btn primary" onClick={() => open(emptyItem())}>
            <Plus size={16} aria-hidden="true" /> {t('purch.cat.addRow')}
          </button>
        </div>
      )}
      {canManage && importOpen && draft === undefined && (
        <div className="simulation">
          <h3>{t('purch.cat.importTitle')}</h3>
          <p className="muted small">{t('purch.cat.importHelp')}</p>
          <ImportRunner template={catalogApi.template} run={(file, confirm) => catalogApi.importFile({ ...file, confirm })} onImported={refresh} />
        </div>
      )}
      {draft !== undefined && (
        <div className="simulation" role="group" aria-label={t(draft.id === null ? 'purch.cat.addRow' : 'common.edit')}>
          <h3>{t(draft.id === null ? 'purch.cat.addRow' : 'common.edit')}</h3>
          {draft.source === ItemSource.learned && <p className="muted small">{t('purch.cat.learnedNote')}</p>}
          <div className="form-grid">
            <label>
              {t('purch.cat.col.sku')}
              {draft.id === null ? (
                <VariantPicker
                  kind="all"
                  value={draft.itemVariantId === null ? undefined : { id: draft.itemVariantId, label: draft.variantLabel }}
                  onChange={(v) =>
                    v !== undefined && v.id === draft.itemVariantId
                      ? set({ itemId: v.itemId ?? null })
                      : set({ itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', purchaseUomId: null })
                  }
                />
              ) : (
                <input className="cell-input" value={draft.variantLabel} readOnly disabled />
              )}
              {shown('variant') && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </label>
            <label>
              {t('purch.cat.f.code')}
              <input className="cell-input" maxLength={60} value={draft.supplierCode} onChange={(e) => set({ supplierCode: e.target.value })} />
              {shown('identity') && (
                <span className="field-error" role="alert">
                  {t('purch.cat.err.identity')}
                </span>
              )}
            </label>
            <label>
              {t('purch.cat.f.name')}
              <input className="cell-input" maxLength={300} value={draft.supplierName} onChange={(e) => set({ supplierName: e.target.value })} />
            </label>
            <label>
              GTIN
              <input
                className="cell-input"
                inputMode="numeric"
                maxLength={14}
                value={draft.gtin}
                aria-invalid={shown('gtin')}
                onChange={(e) => set({ gtin: e.target.value })}
              />
              {shown('gtin') && (
                <span className="field-error" role="alert">
                  {t('purch.cat.err.gtin')}
                </span>
              )}
            </label>
            <label>
              {t('purch.cat.col.uom')}
              <UomSelect
                itemId={draft.itemId}
                value={draft.purchaseUomId}
                invalid={shown('uom')}
                label={t('purch.cat.col.uom')}
                onChange={(id) => set({ purchaseUomId: id })}
              />
              {shown('uom') && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </label>
            <label>
              {t('purch.cat.f.min')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={draft.minOrderQty}
                aria-invalid={shown('minOrderQty')}
                onChange={(e) => set({ minOrderQty: e.target.value })}
              />
            </label>
            <label>
              {t('purch.cat.f.multiple')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={draft.orderMultiple}
                aria-invalid={shown('orderMultiple')}
                onChange={(e) => set({ orderMultiple: e.target.value })}
              />
            </label>
            <label>
              {t('purch.cat.f.lead')}
              <input
                className="cell-input num"
                inputMode="numeric"
                value={draft.leadTimeDays}
                aria-invalid={shown('leadTimeDays')}
                onChange={(e) => set({ leadTimeDays: e.target.value })}
              />
            </label>
            <label>
              {t('purch.cat.f.country')}
              <input
                className="cell-input"
                maxLength={2}
                value={draft.countryOfOriginCode}
                aria-invalid={shown('country')}
                onChange={(e) => set({ countryOfOriginCode: e.target.value })}
              />
            </label>
            <label className="check">
              <input type="checkbox" checked={draft.isPreferred} onChange={(e) => set({ isPreferred: e.target.checked })} />
              {t('purch.cat.col.preferred')}
            </label>
            <label className="check">
              <input type="checkbox" checked={draft.allCompanies} onChange={(e) => set({ allCompanies: e.target.checked })} />
              {t('purch.cat.f.allCompanies')}
            </label>
          </div>
          {showErrors && Object.keys(errors).length > 0 && (
            <p className="field-error" role="alert">
              {t('purch.price.err.fix')}
            </p>
          )}
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => open(undefined)}>
              {t('common.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </>
  );
}

interface RuleDraft {
  readonly id: number | null;
  readonly pattern: string;
  readonly variant: { id: number; label: string } | undefined;
  readonly priority: string;
  readonly costCenterId: number | null;
  readonly projectId: number | null;
  readonly isActive: boolean;
  readonly rowVersion: string | null;
}
const emptyRule: RuleDraft = {
  id: null,
  pattern: '',
  variant: undefined,
  priority: '100',
  costCenterId: null,
  projectId: null,
  isActive: true,
  rowVersion: null,
};
const draftOfRule = (r: MatchRule): RuleDraft => ({
  id: r.id,
  pattern: r.pattern,
  variant: { id: r.itemVariantId, label: `${r.variantCode} · ${r.variantName}` },
  priority: String(r.priority),
  costCenterId: r.costCenterId,
  projectId: r.projectId,
  isActive: r.isActive,
  rowVersion: r.rowVersion,
});

function RulesTab({ partnerId, canManage }: { readonly partnerId: number; readonly canManage: boolean }) {
  const stopped = useErrorStop();
  const rules = useMatchRules(partnerId);
  const [draft, setDraft] = useState<RuleDraft | undefined>();
  const [showErrors, setShowErrors] = useState(false);
  const guard = useDraftGuard(draft, RULES);
  const { busy, error, setError, run } = useServerAction(catalogKeys.rules(partnerId));
  /** Ce se deschide sau se închide e punctul de pornire al modificărilor. */
  const open = (next: RuleDraft | undefined) => {
    setDraft(next);
    setShowErrors(false);
    setError(undefined);
    guard.markClean();
  };
  const rule = rules.data?.find((r) => r.id === draft?.id);
  const invalid = draft !== undefined && (draft.pattern.trim() === '' || draft.variant === undefined || !/^\d{1,5}$/.test(draft.priority.trim()));

  const save = () => {
    if (draft === undefined) return;
    setShowErrors(true);
    if (stopped(invalid) || draft.variant === undefined) return;
    const body = {
      id: draft.id,
      partnerId,
      pattern: draft.pattern.trim(),
      itemVariantId: draft.variant.id,
      priority: Number(draft.priority),
      costCenterId: draft.costCenterId,
      projectId: draft.projectId,
      isActive: draft.isActive,
      rowVersion: draft.rowVersion,
    };
    void run(
      () => catalogApi.saveRule(body),
      'purch.cat.rule.saved',
      () => open(undefined),
    );
  };
  const remove = (id: number) =>
    actOnRow(
      draft?.id === id,
      () => open(undefined),
      () => void run(() => catalogApi.deleteRule(id), 'purch.cat.rule.deleted'),
      RULES,
    );

  return (
    <>
      <p className="muted small">{t('purch.cat.rule.help')}</p>
      {rules.data === undefined &&
        (rules.isError ? (
          <LoadError message={problemText(rules.error)} onRetry={() => void rules.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ))}
      {rules.data?.length === 0 && <p className="muted">{t('purch.cat.rule.none')}</p>}
      {rules.data !== undefined && rules.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('purch.cat.rule.pattern')}</th>
              <th scope="col">{t('purch.cat.col.sku')}</th>
              <th scope="col" className="num">
                {t('purch.cat.rule.priority')}
              </th>
              <th scope="col">{t('purch.cat.rule.costTarget')}</th>
              <th scope="col">{t('purch.price.col.status')}</th>
              {canManage && <th scope="col" />}
            </tr>
          </thead>
          <tbody>
            {rules.data.map((r) => (
              <tr key={r.id} className={r.isActive ? '' : 'off'}>
                <td>
                  <code>{r.pattern}</code>
                </td>
                <td>
                  <span className="code">{r.variantCode}</span>
                  <div className="muted small">{r.variantName}</div>
                </td>
                <td className="num">{r.priority}</td>
                <td>{[r.costCenterCode, r.projectCode].filter((x) => x !== null).join(' · ')}</td>
                <td>{t(r.isActive ? 'purch.cat.rule.active' : 'purch.cat.rule.inactive')}</td>
                {canManage && (
                  <td className="row-actions">
                    <button type="button" className="btn ghost small" onClick={() => openRecord(draft, r, () => open(draftOfRule(r)), RULES)}>
                      {t('common.edit')}
                    </button>
                    <button type="button" className="icon-btn" aria-label={t('common.delete')} disabled={busy} onClick={() => remove(r.id)}>
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <ErrorBanner message={error} />
      {canManage && draft === undefined && (
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => open(emptyRule)}>
            <Plus size={16} aria-hidden="true" /> {t('purch.cat.rule.add')}
          </button>
        </div>
      )}
      {draft !== undefined && (
        <div className="simulation" role="group" aria-label={t('purch.cat.rule.add')}>
          <div className="form-grid">
            <label className="wide">
              {t('purch.cat.rule.pattern')}
              <input
                className="cell-input"
                maxLength={PATTERN_LENGTH}
                placeholder={t('purch.cat.rule.patternExample')}
                value={draft.pattern}
                aria-invalid={showErrors && draft.pattern.trim() === ''}
                onChange={(e) => setDraft({ ...draft, pattern: e.target.value })}
              />
            </label>
            <label>
              {t('purch.cat.col.sku')}
              <VariantPicker kind="all" value={draft.variant} onChange={(v) => setDraft({ ...draft, variant: v })} />
            </label>
            <label>
              {t('purch.cat.rule.priority')}
              <input className="cell-input num" inputMode="numeric" value={draft.priority} onChange={(e) => setDraft({ ...draft, priority: e.target.value })} />
            </label>
            <CostTargetFields value={draft} saved={rule} onChange={(patch) => setDraft({ ...draft, ...patch })} />
            <label className="check">
              <input type="checkbox" checked={draft.isActive} onChange={(e) => setDraft({ ...draft, isActive: e.target.checked })} />
              {t('purch.cat.rule.active')}
            </label>
          </div>
          {showErrors && invalid && (
            <p className="field-error" role="alert">
              {t('purch.price.err.fix')}
            </p>
          )}
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => open(undefined)}>
              {t('common.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </>
  );
}

interface UomDraft {
  readonly id: number | null;
  readonly supplierCode: string;
  readonly variant: { id: number; label: string } | undefined;
  readonly uomId: number | null;
  readonly rowVersion: string | null;
}
const emptyUom: UomDraft = { id: null, supplierCode: '', variant: undefined, uomId: null, rowVersion: null };
const draftOfUom = (m: UomMap): UomDraft => ({
  id: m.id,
  supplierCode: m.supplierUomCode,
  variant: m.itemVariantId === null ? undefined : { id: m.itemVariantId, label: m.variantCode ?? '' },
  uomId: m.uomId,
  rowVersion: m.rowVersion,
});

function UomsTab({ partnerId, canManage }: { readonly partnerId: number; readonly canManage: boolean }) {
  const stopped = useErrorStop();
  const maps = useUomMaps(partnerId);
  const lookups = useItemLookups();
  const [draft, setDraft] = useState<UomDraft | undefined>();
  const [showErrors, setShowErrors] = useState(false);
  const guard = useDraftGuard(draft, UOMS);
  const { busy, error, setError, run } = useServerAction(catalogKeys.uoms(partnerId));
  const units = lookups.data?.units.filter((u) => u.isActive) ?? [];
  /** Ce se deschide sau se închide e punctul de pornire al modificărilor. */
  const open = (next: UomDraft | undefined) => {
    setDraft(next);
    setShowErrors(false);
    setError(undefined);
    guard.markClean();
  };
  const invalid = draft !== undefined && (draft.supplierCode.trim() === '' || draft.uomId === null);

  const save = () => {
    if (draft === undefined) return;
    setShowErrors(true);
    if (stopped(invalid) || draft.uomId === null) return;
    const body = {
      id: draft.id,
      partnerId,
      supplierUomCode: draft.supplierCode.trim(),
      itemVariantId: draft.variant?.id ?? null,
      uomId: draft.uomId,
      rowVersion: draft.rowVersion,
    };
    void run(
      () => catalogApi.saveUom(body),
      'purch.cat.uom.saved',
      () => open(undefined),
    );
  };
  const remove = (id: number) =>
    actOnRow(
      draft?.id === id,
      () => open(undefined),
      () => void run(() => catalogApi.deleteUom(id), 'purch.cat.uom.deleted'),
      UOMS,
    );

  return (
    <>
      <p className="muted small">{t('purch.cat.uom.help')}</p>
      {maps.data === undefined &&
        (maps.isError ? (
          <LoadError message={problemText(maps.error)} onRetry={() => void maps.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        ))}
      {maps.data?.length === 0 && <p className="muted">{t('purch.cat.uom.none')}</p>}
      {maps.data !== undefined && maps.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('purch.cat.uom.supplierCode')}</th>
              <th scope="col">{t('purch.cat.uom.ours')}</th>
              <th scope="col">{t('purch.cat.uom.scope')}</th>
              {canManage && <th scope="col" />}
            </tr>
          </thead>
          <tbody>
            {maps.data.map((m) => (
              <tr key={m.id}>
                <td>
                  <code>{m.supplierUomCode}</code>
                </td>
                <td>{m.uomCode}</td>
                <td>{m.variantCode ?? t('purch.cat.uom.allItems')}</td>
                {canManage && (
                  <td className="row-actions">
                    <button type="button" className="btn ghost small" onClick={() => openRecord(draft, m, () => open(draftOfUom(m)), UOMS)}>
                      {t('common.edit')}
                    </button>
                    <button type="button" className="icon-btn" aria-label={t('common.delete')} disabled={busy} onClick={() => remove(m.id)}>
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <ErrorBanner message={error} />
      {canManage && draft === undefined && (
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => open(emptyUom)}>
            <Plus size={16} aria-hidden="true" /> {t('purch.cat.uom.add')}
          </button>
        </div>
      )}
      {draft !== undefined && (
        <div className="simulation" role="group" aria-label={t('purch.cat.uom.add')}>
          {lookups.isLoadingError && <LoadError message={problemText(lookups.error)} onRetry={() => void lookups.refetch()} />}
          <div className="form-grid">
            <label>
              {t('purch.cat.uom.supplierCode')}
              <input
                className="cell-input"
                maxLength={20}
                value={draft.supplierCode}
                aria-invalid={showErrors && draft.supplierCode.trim() === ''}
                onChange={(e) => setDraft({ ...draft, supplierCode: e.target.value })}
              />
            </label>
            <label>
              {t('purch.cat.uom.ours')}
              <select
                className="cell-input"
                value={draft.uomId ?? ''}
                aria-invalid={showErrors && draft.uomId === null}
                onChange={(e) => setDraft({ ...draft, uomId: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="" />
                {units.map((u) => (
                  <option key={u.id} value={u.id}>
                    {u.code}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('purch.cat.uom.scope')}
              <VariantPicker kind="all" value={draft.variant} onChange={(v) => setDraft({ ...draft, variant: v })} />
            </label>
          </div>
          {showErrors && invalid && (
            <p className="field-error" role="alert">
              {t('purch.price.err.fix')}
            </p>
          )}
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => open(undefined)}>
              {t('common.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </>
  );
}
