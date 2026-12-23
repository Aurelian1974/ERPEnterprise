import { decimalOrNull } from '../format/money';
import { useCallback, useLayoutEffect, useRef, useState } from 'react';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useFirstResults } from '../components/useFirstResults';
import { todayIso } from '../format/date';
import { PartnerPicker } from '../inventory/LotPickers';
import { useWarehouses } from '../inventory/inventoryApi';
import { t, type TextKey } from '../i18n';
import {
  AGENT_KINDS,
  NomenclatureKind,
  dateText,
  errorText,
  fold,
  numberText,
  optionalNumber,
  salesApi,
  salesKeys,
  searchUsers,
  useAgentPortfolio,
  useSalesAgents,
  useSalesNomenclature,
  useSalesZones,
  zoneTree,
  type AgentPortfolioRow,
  type SalesAgent,
  type SalesZone,
} from './salesApi';

type Tab = 'agents' | 'zones';

/** Vânzări › Agenți și zone (02.03, V1 3.6, 3.7; macheta v1-05): agenții pe echipe, portofoliul (clienți, zone, grupe), înlocuitorii și zonele comerciale. */
export function AgentsPage() {
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.Agent.Manage') ?? false;
  const [tab, setTab] = useState<Tab>('agents');
  /** Alt tab inlocuieste fisa deschisa: modificarile nesalvate se pierd numai cu acordul utilizatorului (UI-18). */
  const open = (next: Tab) => {
    if (next === tab) return;
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) setTab(next);
    });
  };
  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesAgents')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesAgents')}</h1>
          <div className="sub2">{t('sales.ag.subtitle')}</div>
        </div>
      </div>
      <div className="tabs" role="tablist" aria-label={t('menu.salesAgents')}>
        {(['agents', 'zones'] as const).map((key) => (
          <button key={key} type="button" role="tab" aria-selected={tab === key} className={tab === key ? 'tab on' : 'tab'} onClick={() => open(key)}>
            {t(key === 'agents' ? 'sales.ag.tab.agents' : 'sales.ag.tab.zones')}
          </button>
        ))}
      </div>
      {tab === 'agents' ? <AgentsTab canManage={canManage} /> : <ZonesTab canManage={canManage} />}
    </div>
  );
}

function AgentsTab({ canManage }: { readonly canManage: boolean }) {
  const agents = useSalesAgents();
  const [search, setSearch] = useState('');
  const term = fold(search.trim());
  const rows = (agents.data ?? []).filter((a) => term === '' || fold(`${a.name} ${a.code} ${a.managerName ?? ''}`).includes(term));
  const {
    selected,
    current: currentId,
    select,
    set,
  } = useGuardedSelection<number, 'new'>(
    rows.map((a) => a.id),
    NEW_MODE,
  );
  const current = agents.data?.find((a) => a.id === currentId);

  return (
    <div className="split">
      <section className="card list-card" aria-label={t('sales.ag.tab.agents')}>
        <div className="toolbar">
          <input
            className="cell-input"
            type="search"
            value={search}
            placeholder={t('sales.ag.search')}
            aria-label={t('sales.ag.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          {canManage && (
            <button type="button" className="btn ghost" onClick={() => void select('new')}>
              {t('sales.ag.add')}
            </button>
          )}
        </div>
        {agents.isError && <LoadError message={errorText(agents.error)} onRetry={() => void agents.refetch()} />}
        {agents.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.ag.empty')}</p>}
        {rows.length > 0 && (
          <table className="simple pick-list">
            <tbody>
              {rows.map((a) => (
                <tr key={a.id} className={a.id === current?.id ? 'current' : ''} onClick={() => void select(a.id)}>
                  <td>
                    <button type="button" className="link-button" aria-current={a.id === current?.id} onClick={() => void select(a.id)}>
                      {a.name}
                    </button>
                    {!a.isActive && <span className="pill off">{t('common.inactive')}</span>}
                    <div className="muted small">
                      {[t(`sales.agentKind.${a.agentKind}` as TextKey), a.managerName == null ? null : t('sales.ag.lead', { name: a.managerName })]
                        .filter((x) => x !== null)
                        .join(' · ')}
                    </div>
                  </td>
                  <td className="num">{t('sales.ag.rows', { count: a.openPortfolioRows })}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {agents.data !== undefined && <p className="muted small">{t('sales.ag.count', { count: agents.data.filter((a) => a.isActive).length })}</p>}
      </section>
      <section className="card">
        {selected === 'new' ? (
          <AgentForm key="new" agent={undefined} agents={agents.data ?? []} canManage={canManage} onSaved={set} />
        ) : current === undefined ? (
          <p className="muted">{t('sales.ag.pick')}</p>
        ) : (
          <>
            <AgentForm key={`${current.id}-${current.rowVersion}`} agent={current} agents={agents.data ?? []} canManage={canManage} onSaved={set} />
            <PortfolioSection key={`p-${current.id}`} agent={current} agents={agents.data ?? []} canManage={canManage} />
          </>
        )}
      </section>
    </div>
  );
}

/** Lista utilizatorilor pentru legarea agentului; utilizatorul deja legat ramane in lista chiar daca nu e intre primele rezultate. */
function UserSelect({
  value,
  currentName,
  onChange,
  disabled,
}: {
  readonly value: number | null;
  readonly currentName: string | null;
  readonly onChange: (id: number | null) => void;
  readonly disabled: boolean;
}) {
  const options = useFirstResults(searchUsers);
  const all =
    value === null || options.some((o) => o.value === String(value)) ? options : [{ value: String(value), text: currentName ?? `#${value}` }, ...options];
  return (
    <select className="cell-input" value={value ?? ''} disabled={disabled} onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}>
      <option value="">{t('common.none')}</option>
      {all.map((o) => (
        <option key={o.value} value={o.value}>
          {o.text}
        </option>
      ))}
    </select>
  );
}

function AgentForm({
  agent,
  agents,
  canManage,
  onSaved,
}: {
  readonly agent: SalesAgent | undefined;
  readonly agents: readonly SalesAgent[];
  readonly canManage: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const warehouses = useWarehouses('');
  const initial = {
    code: agent?.code ?? '',
    name: agent?.name ?? '',
    userId: agent?.userId ?? (null as number | null),
    partnerId: agent?.partnerId ?? (null as number | null),
    partnerName: agent?.partnerName ?? '',
    agentKind: agent?.agentKind ?? 1,
    managerAgentId: agent?.managerAgentId ?? (null as number | null),
    defaultWarehouseId: agent?.defaultWarehouseId ?? (null as number | null),
    maxDiscountPct: numberText(agent?.maxDiscountPct),
    validFrom: agent?.validFrom ?? todayIso(),
    validTo: agent?.validTo ?? (null as string | null),
    isActive: agent?.isActive ?? true,
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const discount = optionalNumber(d.maxDiscountPct);
  const discountInvalid = discount !== null && (Number.isNaN(discount) || discount < 0 || discount > 100);
  const external = d.agentKind === 4;
  const invalid = d.code.trim() === '' || d.name.trim() === '' || discountInvalid || d.validFrom === '';
  const ro = !canManage;

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = await salesApi.saveAgent({
        id: agent?.id ?? null,
        code: d.code.trim().toUpperCase(),
        name: d.name.trim(),
        userId: external ? null : d.userId,
        employeeId: agent?.employeeId ?? null,
        partnerId: external ? d.partnerId : null,
        agentKind: d.agentKind,
        managerAgentId: d.managerAgentId,
        defaultWarehouseId: d.defaultWarehouseId,
        maxDiscountPct: decimalOrNull(discount),
        commissionSchemeId: agent?.commissionSchemeId ?? null,
        validFrom: d.validFrom,
        validTo: d.validTo,
        isActive: d.isActive,
        rowVersion: agent?.rowVersion ?? null,
      });
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.agents });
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
        {agent === undefined ? t('sales.ag.add') : agent.name}
        {agent !== undefined && <span className={agent.isActive ? 'pill ok' : 'pill off'}>{t(agent.isActive ? 'common.active' : 'common.inactive')}</span>}
      </h2>
      {agent !== undefined && (
        <div className="muted">
          {[
            agent.userName == null ? null : t('sales.ag.user', { name: agent.userName }),
            agent.managerName == null ? null : t('sales.ag.lead', { name: agent.managerName }),
          ]
            .filter((x) => x !== null)
            .join(' · ')}
        </div>
      )}
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('field.code')} *
          <input className="cell-input" value={d.code} maxLength={20} disabled={ro || agent?.isUsed === true} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked">
          {t('field.name')} *
          <input className="cell-input" value={d.name} maxLength={150} disabled={ro} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.ag.kind')}
          <select className="cell-input" value={d.agentKind} disabled={ro} onChange={(e) => set({ agentKind: Number(e.target.value) })}>
            {AGENT_KINDS.map((k) => (
              <option key={k} value={k}>
                {t(`sales.agentKind.${k}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        {external ? (
          <label className="stacked">
            {t('sales.ag.partner')}
            <PartnerPicker
              value={d.partnerId === null ? undefined : { id: d.partnerId, name: d.partnerName || `#${d.partnerId}` }}
              placeholder={t('sales.ag.partner')}
              onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
            />
          </label>
        ) : (
          <label className="stacked">
            {t('sales.ag.userField')}
            <UserSelect value={d.userId} currentName={agent?.userName ?? null} disabled={ro} onChange={(id) => set({ userId: id })} />
          </label>
        )}
        <label className="stacked">
          {t('sales.ag.manager')}
          <select
            className="cell-input"
            value={d.managerAgentId ?? ''}
            disabled={ro}
            onChange={(e) => set({ managerAgentId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.none')}</option>
            {agents
              .filter((a) => a.id !== agent?.id && (a.isActive || a.id === d.managerAgentId))
              .map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.ag.warehouse')}
          <select
            className="cell-input"
            value={d.defaultWarehouseId ?? ''}
            disabled={ro}
            onChange={(e) => set({ defaultWarehouseId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.none')}</option>
            {(warehouses.data?.warehouses ?? [])
              .filter((w) => w.isActive || w.id === d.defaultWarehouseId)
              .map((w) => (
                <option key={w.id} value={w.id}>
                  {w.code} · {w.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.ag.discount')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={d.maxDiscountPct}
            disabled={ro}
            aria-invalid={discountInvalid}
            onChange={(e) => set({ maxDiscountPct: e.target.value })}
          />
        </label>
        <label className="stacked">
          {t('sales.validFrom')} *
          <DateInput value={d.validFrom} required disabled={ro} onChange={(v) => set({ validFrom: v })} />
        </label>
        <label className="stacked">
          {t('sales.validTo')}
          <DateInput value={d.validTo} disabled={ro} onChange={(v) => set({ validTo: v === '' ? null : v })} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={d.isActive} disabled={ro} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      {canManage && (
        <div className="actions end">
          <button type="button" className="btn ghost" disabled={!dirty} onClick={() => setD(initial)}>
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

function portfolioTarget(row: AgentPortfolioRow): [TextKey, string] {
  if (row.partnerId != null) return ['sales.pf.kind.customer', row.partnerName ?? `#${row.partnerId}`];
  if (row.salesZoneId != null) return ['sales.pf.kind.zone', row.salesZoneName ?? `#${row.salesZoneId}`];
  return ['sales.pf.kind.group', row.customerGroupName ?? `#${row.customerGroupId ?? ''}`];
}

function PortfolioSection({ agent, agents, canManage }: { readonly agent: SalesAgent; readonly agents: readonly SalesAgent[]; readonly canManage: boolean }) {
  const portfolio = useAgentPortfolio(agent.id);
  const [selected, setSelected] = useState<AgentPortfolioRow | 'new' | undefined>();
  const formDirty = useRef(false);
  const noteDirty = useCallback((dirty: boolean) => {
    formDirty.current = dirty;
  }, []);
  /**
   * UI-18: alt rand inlocuieste formularul de portofoliu deschis; modificarile lui nesalvate se pierd numai cu acordul
   * utilizatorului. Intrebarea priveste numai acest formular: fisa agentului si mutarea portofoliului raman pe ecran, pazite.
   */
  const choose = (next: AgentPortfolioRow | 'new') => {
    if (next === selected || (next !== 'new' && selected !== 'new' && next.id === selected?.id)) return;
    if (!formDirty.current) {
      setSelected(next);
      return;
    }
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) setSelected(next);
    });
  };
  const [moving, setMoving] = useState(false);
  const rows = portfolio.data ?? [];
  const today = todayIso();
  const open = rows.filter((r) => r.validTo == null || r.validTo >= today);
  const substitutes = open.filter((r) => r.substituteAgentId != null);
  return (
    <section className="card">
      <div className="card-head">
        <h3>{t('sales.pf.title')}</h3>
        {canManage && (
          <span className="actions">
            <button type="button" className="btn ghost" onClick={() => setMoving(true)}>
              {t('sales.pf.move')}
            </button>
            <button type="button" className="btn ghost" onClick={() => choose('new')}>
              {t('sales.pf.add')}
            </button>
          </span>
        )}
      </div>
      {moving && <MovePortfolioForm agent={agent} agents={agents} onDone={() => setMoving(false)} />}
      {selected !== undefined && (
        <PortfolioForm
          key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
          agentId={agent.id}
          row={selected === 'new' ? undefined : selected}
          agents={agents}
          onDirty={noteDirty}
          onDone={() => setSelected(undefined)}
        />
      )}
      {portfolio.isError && <LoadError message={errorText(portfolio.error)} onRetry={() => void portfolio.refetch()} />}
      {portfolio.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.pf.empty')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.pf.col.kind')}</th>
              <th scope="col">{t('sales.pf.col.target')}</th>
              <th scope="col">{t('sales.pf.col.role')}</th>
              <th scope="col">{t('sales.pf.col.period')}</th>
              <th scope="col">{t('sales.pf.col.substitute')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => {
              const [kind, target] = portfolioTarget(r);
              const closed = r.validTo != null && r.validTo < today;
              return (
                <tr key={r.id} className={closed ? 'muted' : ''} onClick={() => canManage && !closed && choose(r)}>
                  <td>{t(kind)}</td>
                  <td>{target}</td>
                  <td>{t(r.isPrimary ? 'sales.pf.primary' : 'sales.pf.secondary')}</td>
                  <td>
                    {dateText(r.validFrom)} – {r.validTo == null ? t('sales.pf.open') : dateText(r.validTo)}
                  </td>
                  <td>{r.substituteAgentName == null ? '—' : `${r.substituteAgentName} · ${dateText(r.substituteFrom)} – ${dateText(r.substituteTo)}`}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      {substitutes.length > 0 && <p className="muted small">{t('sales.pf.substituteNote')}</p>}
      <p className="muted small">{t('sales.pf.proposalNote')}</p>
    </section>
  );
}

function PortfolioForm({
  agentId,
  row,
  agents,
  onDirty,
  onDone,
}: {
  readonly agentId: number;
  readonly row: AgentPortfolioRow | undefined;
  readonly agents: readonly SalesAgent[];
  /** Sectiunea afla daca formularul are modificari, ca alt rand sa intrebe numai atunci. */
  readonly onDirty: (dirty: boolean) => void;
  readonly onDone: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const zones = useSalesZones();
  const groups = useSalesNomenclature(NomenclatureKind.customerGroup);
  const initialKind: 'customer' | 'zone' | 'group' =
    row === undefined ? 'customer' : row.partnerId != null ? 'customer' : row.salesZoneId != null ? 'zone' : 'group';
  const initial = {
    kind: initialKind,
    partnerId: row?.partnerId ?? (null as number | null),
    partnerName: row?.partnerName ?? '',
    salesZoneId: row?.salesZoneId ?? (null as number | null),
    customerGroupId: row?.customerGroupId ?? (null as number | null),
    isPrimary: row?.isPrimary ?? true,
    substituteAgentId: row?.substituteAgentId ?? (null as number | null),
    substituteFrom: row?.substituteFrom ?? (null as string | null),
    substituteTo: row?.substituteTo ?? (null as string | null),
    validFrom: row?.validFrom ?? todayIso(),
    validTo: row?.validTo ?? (null as string | null),
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  useLayoutEffect(() => {
    onDirty(dirty);
    return () => onDirty(false);
  }, [dirty, onDirty]);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const target = d.kind === 'customer' ? d.partnerId : d.kind === 'zone' ? d.salesZoneId : d.customerGroupId;
  const substituteInvalid = d.substituteAgentId !== null && (d.substituteFrom === null || d.substituteTo === null);
  const invalid = target === null || d.validFrom === '' || substituteInvalid;

  const save = exclusive(async () => {
    setError(undefined);
    try {
      await salesApi.savePortfolio({
        id: row?.id ?? null,
        agentId,
        partnerId: d.kind === 'customer' ? d.partnerId : null,
        salesZoneId: d.kind === 'zone' ? d.salesZoneId : null,
        customerGroupId: d.kind === 'group' ? d.customerGroupId : null,
        isPrimary: d.isPrimary,
        substituteAgentId: d.substituteAgentId,
        substituteFrom: d.substituteAgentId === null ? null : d.substituteFrom,
        substituteTo: d.substituteAgentId === null ? null : d.substituteTo,
        validFrom: d.validFrom,
        validTo: d.validTo,
        rowVersion: row?.rowVersion ?? null,
      });
      guard.markClean();
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.portfolioAll }),
        queryClient.invalidateQueries({ queryKey: salesKeys.agents }),
        queryClient.invalidateQueries({ queryKey: salesKeys.customersAll }),
      ]);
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
      className="node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.pf.col.kind')}
          <select className="cell-input" value={d.kind} disabled={row !== undefined} onChange={(e) => set({ kind: e.target.value as typeof d.kind })}>
            <option value="customer">{t('sales.pf.kind.customer')}</option>
            <option value="zone">{t('sales.pf.kind.zone')}</option>
            <option value="group">{t('sales.pf.kind.group')}</option>
          </select>
        </label>
        <label className="stacked">
          {t('sales.pf.col.target')} *
          {d.kind === 'customer' ? (
            row !== undefined ? (
              <input className="cell-input" disabled value={d.partnerName} />
            ) : (
              <PartnerPicker
                value={d.partnerId === null ? undefined : { id: d.partnerId, name: d.partnerName }}
                placeholder={t('sales.cust.openPlaceholder')}
                onChange={(p) => set({ partnerId: p?.id ?? null, partnerName: p?.name ?? '' })}
              />
            )
          ) : d.kind === 'zone' ? (
            <select
              className="cell-input"
              value={d.salesZoneId ?? ''}
              disabled={row !== undefined}
              onChange={(e) => set({ salesZoneId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('common.choose')}</option>
              {(zones.data ?? [])
                .filter((z) => z.isActive || z.id === d.salesZoneId)
                .map((z) => (
                  <option key={z.id} value={z.id}>
                    {z.code} · {z.name}
                  </option>
                ))}
            </select>
          ) : (
            <select
              className="cell-input"
              value={d.customerGroupId ?? ''}
              disabled={row !== undefined}
              onChange={(e) => set({ customerGroupId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('common.choose')}</option>
              {(groups.data ?? [])
                .filter((g) => g.isActive || g.id === d.customerGroupId)
                .map((g) => (
                  <option key={g.id} value={g.id}>
                    {g.code} · {g.name}
                  </option>
                ))}
            </select>
          )}
        </label>
        <label className="stacked">
          {t('sales.pf.col.role')}
          <select className="cell-input" value={d.isPrimary ? 1 : 0} onChange={(e) => set({ isPrimary: e.target.value === '1' })}>
            <option value={1}>{t('sales.pf.primary')}</option>
            <option value={0}>{t('sales.pf.secondary')}</option>
          </select>
        </label>
        <label className="stacked">
          {t('sales.validFrom')} *
          <DateInput value={d.validFrom} required onChange={(v) => set({ validFrom: v })} />
        </label>
        <label className="stacked">
          {t('sales.validTo')}
          <DateInput value={d.validTo} onChange={(v) => set({ validTo: v === '' ? null : v })} />
        </label>
        <div />
        <label className="stacked">
          {t('sales.pf.col.substitute')}
          <select
            className="cell-input"
            value={d.substituteAgentId ?? ''}
            onChange={(e) => set({ substituteAgentId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.none')}</option>
            {agents
              .filter((a) => a.id !== agentId && (a.isActive || a.id === d.substituteAgentId))
              .map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
          </select>
        </label>
        {d.substituteAgentId !== null && (
          <>
            <label className="stacked">
              {t('sales.pf.substituteFrom')} *
              <DateInput value={d.substituteFrom} invalid={d.substituteFrom === null} onChange={(v) => set({ substituteFrom: v === '' ? null : v })} />
            </label>
            <label className="stacked">
              {t('sales.pf.substituteTo')} *
              <DateInput value={d.substituteTo} invalid={d.substituteTo === null} onChange={(v) => set({ substituteTo: v === '' ? null : v })} />
            </label>
          </>
        )}
      </div>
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

export function MovePortfolioForm({
  agent,
  agents,
  onDone,
}: {
  readonly agent: SalesAgent;
  readonly agents: readonly SalesAgent[];
  readonly onDone: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const [toAgentId, setToAgentId] = useState<number | null>(null);
  const [onDate, setOnDate] = useState(todayIso());
  // Mutarea în curs de completare e o modificare nesalvată (UI-18); la închiderea formularului garda o uită singură.
  useUnsavedChanges(toAgentId !== null);
  const [error, setError] = useState<string | undefined>();
  const save = exclusive(async () => {
    if (toAgentId === null) return;
    setError(undefined);
    try {
      const moved = await salesApi.reassign(agent.id, toAgentId, onDate);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: salesKeys.portfolioAll }),
        queryClient.invalidateQueries({ queryKey: salesKeys.agents }),
        queryClient.invalidateQueries({ queryKey: salesKeys.customersAll }),
      ]);
      notify(t('sales.pf.moved', { count: moved }));
      onDone();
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
      <ErrorBanner message={error} />
      <p className="muted small">{t('sales.pf.moveHelp', { name: agent.name })}</p>
      <div className="grid g3">
        <label className="stacked">
          {t('sales.pf.moveTo')} *
          <select className="cell-input" value={toAgentId ?? ''} onChange={(e) => setToAgentId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('common.choose')}</option>
            {agents
              .filter((a) => a.id !== agent.id && a.isActive)
              .map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.pf.moveDate')} *
          <DateInput value={onDate} required onChange={setOnDate} />
        </label>
      </div>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={toAgentId === null || onDate === ''}>
          {t('sales.pf.moveSave')}
        </button>
      </div>
    </form>
  );
}

function ZonesTab({ canManage }: { readonly canManage: boolean }) {
  const zones = useSalesZones();
  const [selected, setSelected] = useState<SalesZone | 'new' | undefined>();
  /** UI-18: alta zona inlocuieste formularul deschis; modificarile nesalvate se pierd numai cu acordul utilizatorului. */
  const choose = (next: SalesZone | 'new') => {
    if (next === selected || (next !== 'new' && selected !== 'new' && next.id === selected?.id)) return;
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) setSelected(next);
    });
  };
  const tree = zoneTree(zones.data ?? []);
  return (
    <div className="split">
      <section className="card list-card" aria-label={t('sales.ag.tab.zones')}>
        <div className="toolbar">
          <span className="muted">{t('sales.zone.hint')}</span>
          {canManage && (
            <button type="button" className="btn ghost" onClick={() => choose('new')}>
              {t('sales.zone.add')}
            </button>
          )}
        </div>
        {zones.isError && <LoadError message={errorText(zones.error)} onRetry={() => void zones.refetch()} />}
        {zones.data !== undefined && tree.length === 0 && <p className="muted">{t('sales.zone.empty')}</p>}
        {tree.length > 0 && (
          <table className="simple pick-list">
            <tbody>
              {tree.map(({ zone, depth }) => (
                <tr key={zone.id} className={selected !== 'new' && selected?.id === zone.id ? 'current' : ''} onClick={() => canManage && choose(zone)}>
                  <td style={{ paddingLeft: `${0.5 + depth * 1.25}rem` }}>
                    <code>{zone.code}</code> {zone.name}
                    {!zone.isActive && <span className="pill off">{t('common.inactive')}</span>}
                  </td>
                  <td className="muted">{zone.countyCode ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      <section className="card">
        {selected === undefined ? (
          <p className="muted">{t('sales.zone.pick')}</p>
        ) : (
          <ZoneForm
            key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
            zone={selected === 'new' ? undefined : selected}
            zones={zones.data ?? []}
            onDone={() => setSelected(undefined)}
          />
        )}
      </section>
    </div>
  );
}

function ZoneForm({ zone, zones, onDone }: { readonly zone: SalesZone | undefined; readonly zones: readonly SalesZone[]; readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const initial = {
    code: zone?.code ?? '',
    name: zone?.name ?? '',
    parentZoneId: zone?.parentZoneId ?? (null as number | null),
    countyCode: zone?.countyCode ?? '',
    isActive: zone?.isActive ?? true,
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  // Parintele posibil: zonele de nivel 1–2 (cel mult 3 niveluri), fara zona insasi.
  const parents = zones.filter((z) => z.id !== zone?.id && z.level < 3 && (z.isActive || z.id === d.parentZoneId));

  const save = exclusive(async () => {
    setError(undefined);
    try {
      await salesApi.saveZone({
        id: zone?.id ?? null,
        code: d.code.trim().toUpperCase(),
        name: d.name.trim(),
        parentZoneId: d.parentZoneId,
        countyCode: d.countyCode.trim() === '' ? null : d.countyCode.trim().toUpperCase(),
        isActive: d.isActive,
        rowVersion: zone?.rowVersion ?? null,
      });
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.zones });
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
      className="node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h2 className="form-title">{zone === undefined ? t('sales.zone.add') : zone.name}</h2>
      <ErrorBanner message={error} />
      <div className="grid g2">
        <label className="stacked">
          {t('field.code')} *
          <input className="cell-input" value={d.code} maxLength={20} disabled={zone?.isUsed === true} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked">
          {t('field.name')} *
          <input className="cell-input" value={d.name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.zone.parent')}
          <select
            className="cell-input"
            value={d.parentZoneId ?? ''}
            onChange={(e) => set({ parentZoneId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.zone.root')}</option>
            {parents.map((z) => (
              <option key={z.id} value={z.id}>
                {z.code} · {z.name}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.zone.county')}
          <input className="cell-input" value={d.countyCode} maxLength={2} onChange={(e) => set({ countyCode: e.target.value })} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={!dirty || d.code.trim() === '' || d.name.trim() === ''}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}
