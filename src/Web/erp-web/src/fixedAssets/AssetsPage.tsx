import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { TextBoxComponent } from '@syncfusion/ej2-react-inputs';
import { ApiError, problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { tabKeyTarget } from '../components/tabs';
import { formatAmount } from '../finance/cashApi';
import { isTextKey, t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useAssetGroups } from './fixedAssetsApi';
import { TechnicalDataTab } from './TechnicalDataTab';
import { AssetLabelsTab } from './AssetLabelsTab';
import { SubsidiesTab } from './SubsidiesTab';
import { PropertyVatSection } from './PropertyVatSection';
import { PdfButton } from './PdfButton';
import { DepreciationPlanTab } from './DepreciationPlanTab';
import { canLabel, printLabels } from './labelsApi';
import { useDocumentLookups } from './documentsApi';
import {
  ASSET_PAGE_SIZE,
  assetKeys,
  descriptiveErrors,
  descriptiveOf,
  registerApi,
  useAsset,
  useAssets,
  type AssetCriteria,
  type AssetDetail,
  type AssetQuick,
  type AssetScope,
  type DescriptiveDraft,
} from './registerApi';
import { useDebounced } from '../components/useDebounced';
import { settleList, useListPage } from '../components/useListPage';
import { useExclusive } from '../components/useExclusive';
import { useKeptTabs } from '../components/useKeptTabs';
import { useMergedDraft } from '../components/useMergedDraft';

const statusKey = (status: number) => `fa.asset.status.${status}` as TextKey;
const statusPill = (status: number) => (status === 2 ? 'pill ok' : status === 1 ? 'pill warn' : status >= 7 ? 'pill off' : 'pill violet');
/** Suma de pe server in format romanesc; „—” cand lipseste (fara dreptul de valori). */
const money = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));

/**
 * Mijloace fixe › Fișe (m2-01): lista paginata pe server in stanga, fisa aleasa (m2-02) in dreapta, selectata prin ?id=. Linkul din QR-ul etichetei
 * (plan 5.3, punctul 9) vine cu ?nr=<numarul de inventar>: lista se filtreaza dupa el, in toate starile, si fisa gasita se deschide.
 */
export function AssetsPage() {
  const [params, setParams] = useSearchParams();
  const selectedId = Number(params.get('id'));
  const selected = Number.isInteger(selectedId) && selectedId > 0 ? selectedId : undefined;
  const groups = useAssetGroups();
  const scanned = params.get('nr');
  const [search, setSearch] = useState(scanned ?? '');
  const [scope, setScope] = useState<AssetScope>(scanned == null ? 1 : 0);
  const [quick, setQuick] = useState<AssetQuick>('none');
  const [assetGroupId, setAssetGroupId] = useState<number | undefined>();
  const [locationId, setLocationId] = useState<number | undefined>();
  const [responsibleEmployeeId, setResponsible] = useState<number | undefined>();
  const lookups = useDocumentLookups();
  const debounced = useDebounced(search);
  const paging = useListPage(JSON.stringify([debounced, scope, quick, assetGroupId, locationId, responsibleEmployeeId]));
  const criteria: AssetCriteria = { search: debounced, scope, assetGroupId, locationId, responsibleEmployeeId, quick, page: paging.page };
  const list = useAssets(criteria);
  const empty = settleList(list, paging, ASSET_PAGE_SIZE);
  const data = list.data;
  const scannedMatch = scanned == null || selected !== undefined ? undefined : data?.items.find((i) => i.inventoryNumber === scanned);
  useEffect(() => {
    if (scannedMatch !== undefined) {
      setParams({ id: String(scannedMatch.id) }, { replace: true });
    }
  }, [scannedMatch, setParams]);

  const scopes: [AssetScope, TextKey][] = [
    [1, 'fa.asset.scope.active'],
    [2, 'fa.asset.scope.closed'],
    [0, 'fa.asset.scope.all'],
  ];
  const quicks: [Exclude<AssetQuick, 'none'>, TextKey, number | undefined][] = [
    ['withoutCommissioning', 'fa.asset.quick.withoutCommissioning', data?.withoutCommissioning],
    ['belowThreshold', 'fa.asset.quick.belowThreshold', data?.belowThreshold],
    ['warrantyExpiring', 'fa.asset.quick.warrantyExpiring', data?.warrantyExpiring],
  ];

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faAssets')}
      </div>
      <div className="head">
        <div>
          <h1>{t('fa.asset.title')}</h1>
          <div className="sub2">{t('fa.asset.subtitle')}</div>
        </div>
      </div>

      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faAssets')}>
          <TextBoxComponent
            placeholder={t('fa.asset.searchPlaceholder')}
            value={search}
            input={(args: { value: string }) => setSearch(args.value)}
            showClearButton
            htmlAttributes={{ 'aria-label': t('fa.asset.searchPlaceholder') }}
          />
          <div className="chips-row">
            {scopes.map(([key, label]) => (
              <button key={key} type="button" className={scope === key ? 'chip on' : 'chip'} aria-pressed={scope === key} onClick={() => setScope(key)}>
                {t(label)}
              </button>
            ))}
            <select
              className="chip"
              aria-label={t('fa.asset.filter.group')}
              value={assetGroupId ?? ''}
              onChange={(e) => setAssetGroupId(e.target.value === '' ? undefined : Number(e.target.value))}
            >
              <option value="">{t('fa.asset.filter.anyGroup')}</option>
              {(groups.data ?? []).map((g) => (
                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
              ))}
            </select>
            <select
              className="chip"
              aria-label={t('fa.asset.location')}
              value={locationId ?? ''}
              onChange={(e) => setLocationId(e.target.value === '' ? undefined : Number(e.target.value))}
            >
              <option value="">{t('fa.asset.filter.anyLocation')}</option>
              {(lookups.data?.locations ?? []).map((l) => (
                <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
              ))}
            </select>
            <select
              className="chip"
              aria-label={t('fa.asset.responsible')}
              value={responsibleEmployeeId ?? ''}
              onChange={(e) => setResponsible(e.target.value === '' ? undefined : Number(e.target.value))}
            >
              <option value="">{t('fa.asset.filter.anyResponsible')}</option>
              {(lookups.data?.employees ?? []).map((x) => (
                <option key={x.id} value={x.id}>
                  {x.name}
                </option>
              ))}
            </select>
          </div>
          <div className="chips-row">
            {quicks.map(([key, label, count]) => (
              <button
                key={key}
                type="button"
                className={quick === key ? 'chip on' : 'chip'}
                aria-pressed={quick === key}
                onClick={() => setQuick(quick === key ? 'none' : key)}
              >
                {t(label)}
                {count === undefined ? '' : ` (${count.toLocaleString('ro-RO')})`}
              </button>
            ))}
          </div>
          {list.isError && data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {empty && <p className="muted">{t('fa.asset.empty')}</p>}
          {data !== undefined && !empty && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.col.asset')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                  <th scope="col">{t('fa.asset.col.place')}</th>
                  {data.valuesVisible && (
                    <th scope="col" className="num">
                      {t('fa.asset.col.net')}
                    </th>
                  )}
                </tr>
              </thead>
              <tbody>
                {data.items.map((item) => {
                  const current = item.id === selected;
                  return (
                    <tr key={item.id} className={current ? 'current' : undefined} onClick={() => setParams({ id: String(item.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={current ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(item.id) });
                          }}
                        >
                          {item.name}
                        </button>
                        <div className="muted small">
                          <span className="mono">{item.inventoryNumber}</span> · {item.assetGroupCode}
                          {item.serialNumber == null ? '' : ` · ${item.serialNumber}`}
                        </div>
                      </td>
                      <td>
                        <span className={statusPill(item.status)}>{t(statusKey(item.status))}</span>
                        {item.belowThreshold && <span className="tag type">{t('fa.asset.belowThreshold')}</span>}
                      </td>
                      <td className="small">
                        {item.locationName ?? '—'}
                        <div className="muted">{item.responsibleName ?? ''}</div>
                      </td>
                      {data.valuesVisible && <td className="num">{money(item.bookNet)}</td>}
                    </tr>
                  );
                })}
              </tbody>
              {data.valuesVisible && data.items.length > 0 && (
                <tfoot>
                  <tr>
                    <th scope="row" colSpan={3}>
                      {t('fa.asset.totals', { gross: money(data.bookGross), depreciation: money(data.bookDepreciation) })}
                    </th>
                    <td className="num">{money(data.bookNet)}</td>
                  </tr>
                </tfoot>
              )}
            </table>
          )}
          {data !== undefined && data.total > 0 && <Pager page={paging.page} total={data.total} onPage={paging.setPage} />}
          {data !== undefined && <PageLabels items={data.items} />}
        </section>

        <section className="card detail-card">
          {selected === undefined ? <p className="muted empty-detail">{t('fa.asset.select')}</p> : <AssetPanel key={selected} assetId={selected} />}
        </section>
      </div>
    </div>
  );
}

/** Etichetele fiselor active din pagina curenta (PDF, cate un exemplar), cu dreptul FixedAssets.Label.Print. */
function PageLabels({ items }: { readonly items: readonly { readonly id: number; readonly inventoryNumber: string; readonly status: number }[] }) {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const printable = items.filter((i) => canLabel(i.status));
  if (!(user.data?.permissions.includes('FixedAssets.Label.Print') ?? false) || printable.length === 0) {
    return null;
  }
  const print = exclusive(async () => {
    setBusy(true);
    setError(undefined);
    try {
      await printLabels(
        printable.map((i) => i.id),
        printable.map((i) => i.inventoryNumber),
        1,
        1,
      );
      notify(t('fa.label.printedPage', { count: printable.length }));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });
  return (
    <div className="toolbar">
      <button type="button" className="btn ghost" disabled={busy} onClick={() => void print()}>
        {t('fa.label.pageLabels', { count: printable.length })}
      </button>
      {error !== undefined && <ErrorBanner message={error} />}
    </div>
  );
}

function Pager({ page, total, onPage }: { readonly page: number; readonly total: number; readonly onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / ASSET_PAGE_SIZE));
  return (
    <div className="pager">
      <span className="muted">
        {t('partner.pageInfo', { from: (page - 1) * ASSET_PAGE_SIZE + 1, to: Math.min(page * ASSET_PAGE_SIZE, total), total: total.toLocaleString('ro-RO') })}
      </span>
      <div className="actions">
        <button type="button" className="btn ghost" disabled={page <= 1} onClick={() => onPage(page - 1)} aria-label={t('partner.prevPage')}>
          ‹
        </button>
        <span>{`${page} / ${pages}`}</span>
        <button type="button" className="btn ghost" disabled={page >= pages} onClick={() => onPage(page + 1)} aria-label={t('partner.nextPage')}>
          ›
        </button>
      </div>
    </div>
  );
}

type AssetTab = 'general' | 'books' | 'plan' | 'components' | 'technical' | 'placement' | 'history' | 'labels' | 'subsidies';
const ALL_TABS: readonly [AssetTab, TextKey][] = [
  ['general', 'fa.asset.tab.general'],
  ['books', 'fa.asset.tab.books'],
  ['plan', 'fa.asset.tab.plan'],
  ['components', 'fa.asset.tab.components'],
  ['technical', 'fa.asset.tab.technical'],
  ['placement', 'fa.asset.tab.placement'],
  ['history', 'fa.asset.tab.history'],
  ['labels', 'fa.asset.tab.labels'],
  ['subsidies', 'fa.asset.tab.subsidies'],
];
/** Tab-ul planului de amortizare apare numai cu dreptul FixedAssets.Depreciation.View (M3 8). */
const WITHOUT_PLAN = ALL_TABS.filter(([key]) => key !== 'plan');

/** Taburile cu formulare, tinute in pagina dupa prima deschidere (UI-18). */
const FORM_TABS: readonly AssetTab[] = ['general', 'technical', 'subsidies'];

function AssetPanel({ assetId }: { readonly assetId: number }) {
  const asset = useAsset(assetId);
  const user = useCurrentUser();
  const canPrint = user.data?.permissions.includes('FixedAssets.Label.Print') ?? false;
  const canViewValues = user.data?.permissions.includes('FixedAssets.Asset.ViewValues') ?? false;
  const byPlan = (user.data?.permissions.includes('FixedAssets.Depreciation.View') ?? false) ? ALL_TABS : WITHOUT_PLAN;
  // Subventiile au valori: tab-ul apare numai cu dreptul FixedAssets.Asset.ViewValues.
  const TABS = canViewValues ? byPlan : byPlan.filter(([key]) => key !== 'subsidies');
  const [tab, setTab] = useState<AssetTab>('general');
  const keeps = useKeptTabs(tab, FORM_TABS);
  const buttons = useRef(new Map<AssetTab, HTMLButtonElement>());
  if (asset.data === undefined) {
    return asset.isError ? (
      <LoadError message={asset.error.message} onRetry={() => void asset.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = asset.data;
  const open = (next: AssetTab, focus = false) => {
    setTab(next);
    if (focus) {
      buttons.current.get(next)?.focus();
    }
  };
  const panel = (key: AssetTab, content: ReactNode) => (
    <div role="tabpanel" id={`fa-panel-${key}`} aria-labelledby={`fa-tab-${key}`} hidden={tab !== key}>
      {keeps(key) && content}
    </div>
  );

  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.name} <span className={statusPill(data.status)}>{t(statusKey(data.status))}</span>
          </h2>
          <div className="muted">
            <span className="mono">{data.inventoryNumber ?? '—'}</span> · {data.assetGroupCode} {data.assetGroupName}
            {data.classificationCode == null ? '' : ` · ${data.classificationCode}`}
          </div>
          <div className="chips-row">
            {data.isLeased && <span className="chip static">{t('fa.asset.leased')}</span>}
            {data.belowThreshold && <span className="chip static">{t('fa.asset.belowThreshold')}</span>}
            {data.parentInventoryNumber != null && <span className="chip static">{t('fa.asset.componentOf', { number: data.parentInventoryNumber })}</span>}
          </div>
        </div>
        {canViewValues && data.inventoryNumber != null && (
          <div className="actions">
            <PdfButton
              path={`/api/fixed-assets/assets/${String(data.id)}/sheet`}
              fileName={`fisa-mf-${data.inventoryNumber.replace(/ /g, '-')}.pdf`}
              label={t('fa.asset.sheet')}
            />
          </div>
        )}
      </div>
      <div className="tabs" role="tablist" aria-label={data.name}>
        {TABS.map(([key, label], index) => (
          <button
            key={key}
            ref={(b) => {
              if (b === null) {
                buttons.current.delete(key);
              } else {
                buttons.current.set(key, b);
              }
            }}
            type="button"
            role="tab"
            id={`fa-tab-${key}`}
            aria-selected={tab === key}
            aria-controls={`fa-panel-${key}`}
            tabIndex={tab === key ? 0 : -1}
            className={tab === key ? 'tab on' : 'tab'}
            onClick={() => open(key)}
            onKeyDown={(event) => {
              const target = tabKeyTarget(index, event.key, TABS.length);
              const next = target === undefined ? undefined : TABS[target]?.[0];
              if (next !== undefined) {
                event.preventDefault();
                open(next, true);
              }
            }}
          >
            {t(label)}
          </button>
        ))}
      </div>
      {panel('general', <GeneralTab asset={data} />)}
      {panel('books', <BooksTab asset={data} />)}
      {panel('plan', <DepreciationPlanTab assetId={data.id} />)}
      {panel('components', <ComponentsTab asset={data} />)}
      {panel('technical', <TechnicalDataTab asset={data} />)}
      {panel('placement', <PlacementTab asset={data} />)}
      {panel('history', <HistoryTab asset={data} />)}
      {panel('labels', <AssetLabelsTab asset={data} canPrint={canPrint} />)}
      {canViewValues && panel('subsidies', <SubsidiesTab asset={data} />)}
    </div>
  );
}

function Fact({ label, children }: { readonly label: TextKey; readonly children: ReactNode }) {
  return (
    <div className="stacked">
      <span className="muted small">{t(label)}</span>
      <span>{children}</span>
    </div>
  );
}

/** Tab-ul General: datele din intrare (doar citire) si campurile descriptive, editabile cu dreptul FixedAssets.Asset.EditDescriptive cat fisa nu e anulata. */
function GeneralTab({ asset }: { readonly asset: AssetDetail }) {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canEdit = (user.data?.permissions.includes('FixedAssets.Asset.EditDescriptive') ?? false) && asset.status !== 9;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo(() => descriptiveOf(asset), [asset]);
  // Fisa are trei formulare cu aceeasi versiune: salvarea unuia nu sterge ce e scris in celelalte (UI-18).
  const { draft, isDirty, set, version, saved } = useMergedDraft<DescriptiveDraft>(baseline, asset.rowVersion);
  const [serverErrors, setServerErrors] = useState<Partial<Record<keyof DescriptiveDraft, string>>>({});
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = descriptiveErrors(draft, asset.serialRequired);

  const save = exclusive(async () => {
    setError(undefined);
    setServerErrors({});
    setSaving(true);
    try {
      saved(draft, await registerApi.saveDescriptive(asset.id, draft, version ?? asset.rowVersion));
      await queryClient.invalidateQueries({ queryKey: assetKeys.all });
      notify(t('fa.asset.saved'));
    } catch (e) {
      if (e instanceof ApiError) {
        const fields = Object.fromEntries(
          Object.entries(e.fieldErrors)
            .filter(([key]) => key in baseline)
            .map(([key, messages]) => [key, messages.join(' ')]),
        );
        setServerErrors(fields);
        if (Object.keys(fields).length === 0) {
          setError(problemMessage(e));
        }
      } else {
        setError(problemMessage(e));
      }
    } finally {
      setSaving(false);
    }
  });

  const field = (label: TextKey, key: keyof DescriptiveDraft, input: ReactNode) => {
    const message = serverErrors[key] ?? (errors[key] === undefined ? undefined : t(errors[key]));
    return (
      <label className="stacked">
        {t(label)}
        {input}
        {message !== undefined && (
          <span className="field-error" role="alert">
            {message}
          </span>
        )}
      </label>
    );
  };
  const text = (key: Exclude<keyof DescriptiveDraft, 'notes'>, type = 'text', maxLength = 100) => (
    <input
      className="cell-input"
      type={type}
      value={draft[key]}
      maxLength={maxLength}
      aria-invalid={errors[key] !== undefined || serverErrors[key] !== undefined}
      inputMode={key === 'manufactureYear' ? 'numeric' : undefined}
      onChange={(e) => set({ [key]: e.target.value })}
    />
  );

  return (
    <>
      <div className="cols3">
        <Fact label="fa.asset.intakeDate">{dateText(asset.intakeDate)}</Fact>
        <Fact label="fa.asset.commissioningDate">{dateText(asset.commissioningDate)}</Fact>
        <Fact label="fa.asset.acquisitionMode">{asset.acquisitionModeName}</Fact>
        <Fact label="fa.asset.source">
          {asset.source == null ? '—' : `${asset.source.transactionCode} ${asset.source.intakeNumber ?? ''} · ${dateText(asset.source.documentDate)}`}
        </Fact>
        <Fact label="fa.asset.supplier">{asset.supplierName ?? '—'}</Fact>
        <Fact label="fa.asset.item">{asset.itemCode == null ? '—' : `${asset.itemCode} · ${asset.itemName ?? ''}`}</Fact>
        {asset.previousInventoryNumber != null && (
          <Fact label="fa.asset.previousNumber">
            <span className="mono">{asset.previousInventoryNumber}</span>
          </Fact>
        )}
        {asset.disposalDate != null && <Fact label="fa.asset.disposalDate">{dateText(asset.disposalDate)}</Fact>}
      </div>
      <fieldset disabled={!canEdit}>
        <legend>{t('fa.asset.descriptive')}</legend>
        <div className="cols3">
          {field('fa.asset.name', 'name', text('name', 'text', 200))}
          {field(asset.serialRequired ? 'fa.asset.serialRequiredLabel' : 'fa.asset.serial', 'serialNumber', text('serialNumber', 'text', 100))}
          {field('fa.asset.year', 'manufactureYear', text('manufactureYear', 'text', 4))}
          {field('fa.asset.warranty', 'warrantyUntil', text('warrantyUntil', 'date'))}
        </div>
        {field(
          'fa.asset.notes',
          'notes',
          <textarea className="cell-input" rows={3} maxLength={1000} value={draft.notes} onChange={(e) => set({ notes: e.target.value })} />,
        )}
      </fieldset>
      <ErrorBanner message={error} />
      {canEdit && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={!isDirty || saving} onClick={() => set(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!isDirty || saving || Object.keys(errors).length > 0} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
      {asset.isProperty && <PropertyVatSection asset={asset} />}
    </>
  );
}

function BooksTab({ asset }: { readonly asset: AssetDetail }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.book')}</th>
          <th scope="col">{t('fa.asset.profile')}</th>
          <th scope="col" className="num">
            {t('fa.asset.life')}
          </th>
          <th scope="col">{t('fa.asset.depreciationPeriod')}</th>
          {asset.valuesVisible && (
            <th scope="col" className="num">
              {t('fa.asset.gross')}
            </th>
          )}
          {asset.valuesVisible && (
            <th scope="col" className="num">
              {t('fa.asset.depreciation')}
            </th>
          )}
          {asset.valuesVisible && (
            <th scope="col" className="num">
              {t('fa.asset.net')}
            </th>
          )}
        </tr>
      </thead>
      <tbody>
        {asset.books.map((b) => (
          <tr key={b.bookCode}>
            <td className="mono">
              {b.bookCode}
              {b.isSuspended && <span className="pill warn">{t('fa.asset.suspended')}</span>}
            </td>
            <td>
              {b.profileCode} · {b.profileName}
            </td>
            <td className="num">{t('fa.asset.lifeMonths', { months: b.usefulLifeMonths, done: b.depreciatedMonths })}</td>
            <td>{b.depreciationStart == null ? '—' : `${dateText(b.depreciationStart)} – ${dateText(b.depreciationEnd)}`}</td>
            {asset.valuesVisible && <td className="num">{money(b.grossValue)}</td>}
            {asset.valuesVisible && <td className="num">{money(b.accumulatedDepreciation)}</td>}
            {asset.valuesVisible && <td className="num">{money(b.netValue)}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function ComponentsTab({ asset }: { readonly asset: AssetDetail }) {
  if (asset.components.length === 0) {
    return <p className="muted">{t('fa.asset.noComponents')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col">{t('fa.asset.col.status')}</th>
          {asset.valuesVisible && (
            <th scope="col" className="num">
              {t('fa.asset.gross')}
            </th>
          )}
        </tr>
      </thead>
      <tbody>
        {asset.components.map((c) => (
          <tr key={c.id}>
            <td>
              <span className="mono">{c.inventoryNumber ?? '—'}</span> {c.name}
            </td>
            <td>
              <span className={statusPill(c.status)}>{t(statusKey(c.status))}</span>
            </td>
            {asset.valuesVisible && <td className="num">{money(c.bookGross)}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function PlacementTab({ asset }: { readonly asset: AssetDetail }) {
  if (asset.placements.length === 0) {
    return <p className="muted">{t('fa.asset.noPlacement')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.period')}</th>
          <th scope="col">{t('fa.asset.location')}</th>
          <th scope="col">{t('fa.asset.responsible')}</th>
          <th scope="col">{t('fa.asset.costCenter')}</th>
          <th scope="col">{t('fa.asset.document')}</th>
        </tr>
      </thead>
      <tbody>
        {asset.placements.map((p) => (
          <tr key={`${p.validFrom}-${p.sourceDocumentType}-${p.sourceDocumentId}`} className={p.validTo == null ? 'current' : undefined}>
            <td>
              {dateText(p.validFrom)} – {p.validTo == null ? t('fa.asset.present') : dateText(p.validTo)}
            </td>
            <td>{p.locationName ?? '—'}</td>
            <td>{p.responsibleName ?? '—'}</td>
            <td>{p.costCenterCode == null ? '—' : `${p.costCenterCode} · ${p.costCenterName ?? ''}`}</td>
            <td className="mono small">{p.sourceNumber ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function HistoryTab({ asset }: { readonly asset: AssetDetail }) {
  if (asset.history.length === 0 && asset.commissionings.length === 0) {
    return <p className="muted">{t('fa.asset.noHistory')}</p>;
  }
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.asset.document')}</th>
            <th scope="col">{t('fa.asset.date')}</th>
            <th scope="col">{t('fa.asset.movement')}</th>
            {asset.valuesVisible && (
              <th scope="col" className="num">
                {t('fa.asset.bookGrossDelta')}
              </th>
            )}
            {asset.valuesVisible && (
              <th scope="col" className="num">
                {t('fa.asset.taxGrossDelta')}
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {asset.history.map((h) => (
            <tr key={`${h.documentType}-${h.documentId}-${h.movementType}-${h.periodDate}`}>
              <td>
                {h.transactionCode ?? ''} <span className="mono">{h.number ?? '—'}</span>
              </td>
              <td>{dateText(h.documentDate ?? h.periodDate)}</td>
              <td title={h.movementType}>{movementLabel(h.movementType)}</td>
              {asset.valuesVisible && <td className="num">{money(h.bookGrossDelta)}</td>}
              {asset.valuesVisible && <td className="num">{money(h.taxGrossDelta)}</td>}
            </tr>
          ))}
        </tbody>
      </table>
      {asset.commissionings.length > 0 && (
        <ul className="small">
          {asset.commissionings.map((c) => (
            <li key={c.id}>{t(c.status === 3 ? 'fa.asset.pifReversed' : 'fa.asset.pif', { number: c.number ?? '—', date: dateText(c.commissioningDate) })}</li>
          ))}
        </ul>
      )}
    </>
  );
}

/** Felul miscarii din istoricul fisei, cu eticheta din resurse; un cod nou, fara eticheta, ramane afisat ca atare. */
export function movementLabel(code: string): string {
  const key = `fa.mov.${code}`;
  return isTextKey(key) ? t(key) : code;
}
