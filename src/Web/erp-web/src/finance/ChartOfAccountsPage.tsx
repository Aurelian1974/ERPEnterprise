import { splitPlan } from './accountSplit';
import { useMemo, useState } from 'react';
import { ChevronDown, ChevronRight } from 'lucide-react';
import { useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, atShownRow, problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { fileToBase64 } from './bankApi';
import { accountTypeKey, levelKey, nextAnalyticCode, visibleRows, type ChartFilter, type GlAccountItem } from './chartModel';
import { downloadFile } from './paymentOrderApi';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { useKeptTabs } from '../components/useKeptTabs';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';

type Detail = components['schemas']['GlAccountDetailDto'];
type ImportResult = components['schemas']['GlAccountImportDto'];

const keys = { all: ['finance', 'gl-accounts'] as const };
const download = (file: components['schemas']['DownloadedFile']) =>
  downloadFile({ fileName: file.fileName, contentType: file.contentType, contentBase64: file.content });
const filters: readonly { value: ChartFilter; label: TextKey }[] = [
  { value: 'all', label: 'chart.filter.all' },
  { value: 'analytics', label: 'chart.filter.analytics' },
  { value: 'inactive', label: 'chart.filter.inactive' },
];
const dimensionTypes = ['COST_CENTER', 'PROJECT', 'WAREHOUSE', 'SITE'] as const;
const modeKeys: readonly TextKey[] = ['chart.mode.0', 'chart.mode.1', 'chart.mode.2'];

function typeText(type: number | null, empty: string) {
  const key = accountTypeKey(type);
  return key === undefined ? empty : t(key);
}

/** Panoul din dreapta: fișa contului ales, importul sau un formular deschis din contul `parent`. */
interface View {
  readonly mode: 'detail' | 'new' | 'import' | 'split';
  readonly selected?: number | undefined;
  /** Contul de la deschiderea formularului: reîncărcarea sau alt filtru al arborelui nu ia formularul de pe ecran. */
  readonly parent?: GlAccountItem;
}

/**
 * Contabilitate › Plan de conturi (02.02, C1 3.2–3.4, 4.1; macheta c1-01): arborele planului românesc (clase, grupe, sintetice, analitice)
 * cu căutare și filtre; fișa contului cu Date generale, Dimensiuni, Roluri și Istoric; analiticele noi și importul lor din Excel.
 */
export function ChartOfAccountsPage() {
  const user = useOutletContext<CurrentUser>();
  const canManage = user.permissions.includes('Fin.Account.Manage');
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<ChartFilter>('all');
  const [expanded, setExpanded] = useState<ReadonlySet<number>>(new Set());
  const [view, setView] = useState<View>({ mode: 'detail' });
  const { selected, mode, parent } = view;
  const list = useQuery({
    queryKey: [...keys.all, filter === 'inactive'],
    queryFn: async () => unwrap(await api.GET('/api/finance/gl-accounts', { params: { query: { includeInactive: filter === 'inactive' } } })),
  });
  // Ultimul plan citit rămâne pe ecran cât se citește alt filtru sau când citirea lui eșuează (UI-12, UI-18).
  const [known, setKnown] = useState<readonly GlAccountItem[]>([]);
  if (list.data !== undefined && list.data !== known) setKnown(list.data);
  const accounts = list.data ?? known;
  const rows = useMemo(() => visibleRows(accounts, expanded, search, filter), [accounts, expanded, search, filter]);
  const analytics = accounts.filter((a) => !a.isSystem).length;
  const current = accounts.find((a) => a.id === selected);

  const openView = (next: View) => {
    if (next.mode === mode && next.selected === selected) return;
    void unsavedChanges.confirmDiscard('form').then((discard) => {
      if (discard) setView(next);
    });
  };
  const close = (saved?: number) => setView((now) => ({ mode: 'detail', selected: saved ?? now.selected }));

  const toggle = (id: number) =>
    setExpanded((old) => {
      const next = new Set(old);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.chartsSection')} › {t('menu.chartOfAccounts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('chart.title')}</h1>
          <div className="sub2">{t('chart.subtitle')}</div>
        </div>
        {canManage && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => openView({ mode: 'import', selected })}>
              {t('chart.import')}
            </button>
            <button
              type="button"
              className="btn"
              disabled={current === undefined || current.level < 3 || !current.isActive}
              onClick={() => current !== undefined && openView({ mode: 'split', selected, parent: current })}
            >
              {t('chart.split')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={current === undefined || current.level < 3 || !current.isActive}
              title={current === undefined || current.level < 3 ? t('chart.pickParent') : undefined}
              onClick={() => current !== undefined && openView({ mode: 'new', selected, parent: current })}
            >
              {t('chart.newAnalytic')}
            </button>
          </div>
        )}
      </div>
      <div className="split">
        <section className="card tree-card" aria-label={t('chart.title')}>
          <input
            className="cell-input wide-input"
            type="search"
            placeholder={t('chart.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            aria-label={t('chart.search')}
          />
          <div className="chips-row" role="group" aria-label={t('chart.filter')}>
            {filters.map((f) => (
              <button
                key={f.value}
                type="button"
                className={filter === f.value ? 'chip on' : 'chip'}
                aria-pressed={filter === f.value}
                onClick={() => setFilter(f.value)}
              >
                {t(f.label)}
              </button>
            ))}
          </div>
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          <table className="partner-list cash-list chart-tree" aria-busy={list.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('chart.col.account')}</th>
                <th scope="col">{t('chart.col.type')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map(({ account: a, depth, hasChildren, expanded: open }) => (
                <tr
                  key={a.id}
                  className={`${a.id === selected ? 'clickable picked' : 'clickable'}${a.isActive ? '' : ' inactive'}`}
                  tabIndex={0}
                  onClick={() => openView({ mode: 'detail', selected: a.id })}
                  onKeyDown={(e) => e.key === 'Enter' && e.target === e.currentTarget && openView({ mode: 'detail', selected: a.id })}
                >
                  <td style={{ paddingLeft: `${8 + depth * 16}px` }}>
                    {hasChildren ? (
                      <button
                        type="button"
                        className="link tree-toggle"
                        aria-expanded={open}
                        aria-label={open ? t('chart.collapse') : t('chart.expand')}
                        onClick={(e) => {
                          e.stopPropagation();
                          toggle(a.id);
                        }}
                      >
                        {open ? <ChevronDown size={14} aria-hidden="true" /> : <ChevronRight size={14} aria-hidden="true" />}
                      </button>
                    ) : (
                      <span className="tree-toggle" />
                    )}
                    <span className={a.level <= 2 ? 'strong' : a.isSystem ? 'mono' : 'mono analytic'}>{a.code}</span> {a.name}
                    {a.companyId !== null && <span className="pill small">{t('chart.oneCompany')}</span>}
                  </td>
                  <td className="muted small">{typeText(a.accountType, '')}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="muted small">{t('chart.summary', { shipped: accounts.length - analytics, analytics })}</p>
        </section>
        <aside className="card">
          {mode === 'import' ? (
            <ImportPanel onDone={() => close()} />
          ) : mode === 'split' && parent !== undefined ? (
            <SplitPanel key={parent.id} account={parent} accounts={accounts} onDone={() => close()} />
          ) : mode === 'new' && parent !== undefined ? (
            <NewAnalytic
              key={parent.id}
              parent={parent}
              code={nextAnalyticCode(parent.code, accounts)}
              onSaved={(id) => {
                setExpanded((old) => new Set([...old, parent.id]));
                close(id);
              }}
            />
          ) : selected === undefined ? (
            <p className="muted">{t('chart.pick')}</p>
          ) : (
            <AccountDetail key={selected} id={selected} canManage={canManage} />
          )}
        </aside>
      </div>
    </div>
  );
}

function NewAnalytic({ parent, code: proposed, onSaved }: { readonly parent: GlAccountItem; readonly code: string; readonly onSaved: (id: number) => void }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [code, setCode] = useState(proposed);
  const [name, setName] = useState('');
  const [currency, setCurrency] = useState('');
  const [onlyCompany, setOnlyCompany] = useState(false);
  const [validFrom, setValidFrom] = useState('');
  const [error, setError] = useState<string | undefined>();
  const guard = useDraftGuard([code, name, currency, onlyCompany, validFrom]);

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = unwrap(
        await api.POST('/api/finance/gl-accounts', {
          body: {
            id: null,
            parentId: parent.id,
            code: code.trim(),
            name: name.trim(),
            onlyThisCompany: onlyCompany,
            currencyMode: currency.trim() === '' ? 0 : 2,
            currencyCode: currency.trim() === '' ? null : currency.trim().toUpperCase(),
            partyRequirement: 0,
            statutoryReporting: true,
            manualPosting: parent.manualPosting,
            taxTreatment: parent.taxTreatment,
            validFrom: validFrom === '' ? null : validFrom,
            validTo: null,
            rowVersion: null,
          },
        }),
      );
      guard.markClean();
      onSaved(saved.id);
      notify(t('chart.saved'));
      await queryClient.invalidateQueries({ queryKey: keys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="settings-form">
      <h2>{t('chart.newUnder', { code: parent.code, name: parent.name })}</h2>
      <label>
        {t('chart.code')}
        <input className="cell-input" value={code} onChange={(e) => setCode(e.target.value)} />
      </label>
      <label>
        {t('chart.name')}
        <input className="cell-input wide-input" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
      </label>
      <label>
        {t('chart.currencyOnly')}
        <input className="cell-input" value={currency} maxLength={3} placeholder="EUR" onChange={(e) => setCurrency(e.target.value)} />
      </label>
      <label className="check">
        <input type="checkbox" checked={onlyCompany} onChange={(e) => setOnlyCompany(e.target.checked)} />
        {t('chart.onlyCompany')}
      </label>
      <label>
        {t('chart.validFromOptional')}
        <input className="cell-input" type="date" value={validFrom} onChange={(e) => setValidFrom(e.target.value)} />
      </label>
      <p className="muted small">{t('chart.inherits')}</p>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn primary" disabled={name.trim() === '' || code.trim() === ''} onClick={() => void save()}>
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

/** „Împarte contul” (C1 3.4, C1-A4): soldul contului trece pe analitice printr-o ciornă de notă de reclasificare. */
function SplitPanel({
  account,
  accounts,
  onDone,
}: {
  readonly account: GlAccountItem;
  readonly accounts: readonly GlAccountItem[];
  readonly onDone: () => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const children = useMemo(() => accounts.filter((a) => a.parentId === account.id && a.isActive), [accounts, account.id]);
  const journals = useQuery({
    queryKey: ['finance', 'journals'],
    queryFn: async () => unwrap(await api.GET('/api/finance/journals')),
  });
  const [date, setDate] = useState('');
  const [journalId, setJournalId] = useState<number | undefined>();
  const [percents, setPercents] = useState<Readonly<Record<number, string>>>({});
  const [error, setError] = useState<string | undefined>();
  const guard = useDraftGuard([date, journalId, Object.entries(percents).filter(([, percent]) => percent !== '')]);
  const journal = journalId ?? journals.data?.find((j) => j.code === 'DV')?.id;
  const { total, complete, invalid, targets } = splitPlan(
    children.map((c) => c.id),
    percents,
  );

  const run = exclusive(async () => {
    setError(undefined);
    try {
      const result = unwrap(
        await api.POST('/api/finance/gl-accounts/{id}/split', {
          params: { path: { id: account.id } },
          body: { accountId: account.id, splitDate: date, journalId: journal ?? 0, targets, description: null },
        }),
      );
      guard.markClean();
      onDone();
      notify(t('chart.splitDone', { lines: result.lineCount, moved: result.movedRon }));
      await queryClient.invalidateQueries({ queryKey: keys.all });
    } catch (e) {
      // Pleacă numai analiticele cu procent, iar tabelul nu le numerotează: refuzul numește contul.
      setError(problemMessage(atShownRow(e, targets, (x) => children.find((c) => c.id === x.accountId)?.code)));
    }
  });

  return (
    <div className="settings-form">
      <h2>{t('chart.splitTitle', { code: account.code })}</h2>
      <p className="muted small">{t('chart.splitHelp')}</p>
      {journals.isError && <LoadError message={journals.error.message} onRetry={() => void journals.refetch()} />}
      {children.length === 0 ? (
        <p className="muted">{t('chart.splitNoChildren')}</p>
      ) : (
        <>
          <label>
            {t('chart.splitDate')}
            <input className="cell-input" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </label>
          <label>
            {t('chart.splitJournal')}
            <select className="cell-input" value={journal ?? ''} onChange={(e) => setJournalId(Number(e.target.value))}>
              {(journals.data ?? [])
                .filter((j) => j.isActive)
                .map((j) => (
                  <option key={j.id} value={j.id}>
                    {j.code} · {j.name}
                  </option>
                ))}
            </select>
          </label>
          <table className="partner-list cash-list">
            <caption className="muted small">{t('chart.splitTargets')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('chart.col.account')}</th>
                <th scope="col">{t('chart.splitPercent')}</th>
              </tr>
            </thead>
            <tbody>
              {children.map((c) => (
                <tr key={c.id}>
                  <td>
                    <span className="mono">{c.code}</span> {c.name} <span className="muted small">{c.validFrom === null ? '' : isoToRo(c.validFrom)}</span>
                  </td>
                  <td>
                    <input
                      className="cell-input"
                      inputMode="decimal"
                      aria-label={`${t('chart.splitPercent')} ${c.code}`}
                      aria-invalid={invalid.includes(c.id)}
                      value={percents[c.id] ?? ''}
                      onChange={(e) => setPercents({ ...percents, [c.id]: e.target.value })}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className={complete ? 'muted small' : 'small'}>{t('chart.splitTotal', { total })}</p>
        </>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={children.length === 0 || date === '' || journal === undefined || !complete}
          onClick={() => void run()}
        >
          {t('chart.splitRun')}
        </button>
      </div>
    </div>
  );
}

function AccountDetail({ id, canManage }: { readonly id: number; readonly canManage: boolean }) {
  const [tab, setTab] = useState<'general' | 'dimensions' | 'roles' | 'history'>('general');
  // Taburile cu formulare rămân montate după prima deschidere: trecerea la alt tab nu pierde ce s-a scris (UI-18).
  const keeps = useKeptTabs(tab, ['general', 'dimensions']);
  const detail = useQuery({
    queryKey: [...keys.all, 'detail', id],
    queryFn: async () => unwrap(await api.GET('/api/finance/gl-accounts/{id}', { params: { path: { id } } })),
  });
  if (detail.isError && detail.data === undefined) return <LoadError message={detail.error.message} onRetry={() => void detail.refetch()} />;
  const a = detail.data;
  if (a === undefined)
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  const tabs: readonly { value: typeof tab; label: TextKey }[] = [
    { value: 'general', label: 'chart.tab.general' },
    { value: 'dimensions', label: 'chart.tab.dimensions' },
    { value: 'roles', label: 'chart.tab.roles' },
    { value: 'history', label: 'chart.tab.history' },
  ];

  return (
    <div>
      {detail.isError && <LoadError message={detail.error.message} onRetry={() => void detail.refetch()} />}
      <h2>
        <span className="mono">{a.code}</span> {a.name}{' '}
        {a.isSystem ? <span className="pill">{t('chart.shipped')}</span> : <span className="pill info">{t('chart.analytic')}</span>}
        {!a.isActive && <span className="pill warn">{t('chart.inactiveOne')}</span>}
      </h2>
      <p className="muted small">
        {t(levelKey(a.level))} · {a.isPostable ? t('chart.postable') : t('chart.notPostable')} ·{' '}
        {a.companyId === null ? t('chart.allCompanies') : t('chart.oneCompany')}
        {a.closingTarget === 1 ? ` · ${t('chart.closesMonthly')}` : a.closingTarget === 2 ? ` · ${t('chart.closesYearly')}` : ''}
      </p>
      <div className="tabs" role="tablist">
        {tabs.map((x) => (
          <button
            key={x.value}
            type="button"
            role="tab"
            aria-selected={tab === x.value}
            className={tab === x.value ? 'tab on' : 'tab'}
            onClick={() => setTab(x.value)}
          >
            {t(x.label)}
          </button>
        ))}
      </div>
      <div hidden={tab !== 'general'}>
        <General a={a} canManage={canManage} />
      </div>
      {keeps('dimensions') && (
        <div hidden={tab !== 'dimensions'}>
          <Dimensions a={a} readAt={detail.dataUpdatedAt} canManage={canManage} />
        </div>
      )}
      {tab === 'roles' &&
        (a.roles.length === 0 ? (
          <p className="muted">{t('chart.noRoles')}</p>
        ) : (
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th scope="col">{t('chart.role')}</th>
                <th scope="col">{t('chart.roleScope')}</th>
                <th scope="col">{t('chart.validFrom')}</th>
              </tr>
            </thead>
            <tbody>
              {a.roles.map((r) => (
                <tr key={r.id}>
                  <td className="mono">{r.role}</td>
                  <td>
                    {r.companyId === null ? t('chart.allCompanies') : t('chart.oneCompany')}
                    {r.partnerKind !== null ? ` · ${t(`chart.partnerKind.${r.partnerKind}` as TextKey)}` : ''}
                    {r.currencyCode !== null ? ` · ${r.currencyCode}` : ''}
                  </td>
                  <td>{isoToRo(r.validFrom)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
      {tab === 'history' &&
        (a.nameHistory.length === 0 ? (
          <p className="muted">{t('chart.noHistory')}</p>
        ) : (
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th scope="col">{t('chart.oldName')}</th>
                <th scope="col">{t('chart.until')}</th>
                <th scope="col">{t('chart.changedBy')}</th>
              </tr>
            </thead>
            <tbody>
              {a.nameHistory.map((h) => (
                <tr key={h.validTo}>
                  <td>{h.name}</td>
                  <td>{isoToRo(h.validTo.slice(0, 10))}</td>
                  <td>{h.changedByName ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
    </div>
  );
}

function General({ a, canManage }: { readonly a: Detail; readonly canManage: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const { draft, set, version, saved } = useMergedDraft(
    { name: a.name, currency: a.currencyCode ?? '', party: a.partyRequirement, statutory: a.statutoryReporting, manual: a.manualPosting },
    a.rowVersion,
  );
  const { name, currency, party, statutory, manual } = draft;
  const [error, setError] = useState<string | undefined>();
  const editable = canManage;

  const run = exclusive(async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: keys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  const save = () =>
    run(async () => {
      const answer = unwrap(
        await api.PUT('/api/finance/gl-accounts/{id}', {
          params: { path: { id: a.id } },
          body: {
            id: a.id,
            parentId: a.parentId,
            code: a.code,
            name: name.trim(),
            onlyThisCompany: a.companyId !== null,
            currencyMode: currency.trim() === '' ? (a.currencyMode === 1 ? 1 : 0) : 2,
            currencyCode: currency.trim() === '' ? null : currency.trim().toUpperCase(),
            partyRequirement: party,
            statutoryReporting: statutory,
            manualPosting: manual,
            taxTreatment: a.taxTreatment,
            validFrom: a.validFrom,
            validTo: a.validTo,
            rowVersion: version,
          },
        }),
      );
      saved(draft, answer.rowVersion);
    }, 'chart.saved');
  const setActive = (isActive: boolean) =>
    run(
      async () =>
        unwrap(
          await api.PUT('/api/finance/gl-accounts/{id}/active', {
            params: { path: { id: a.id } },
            body: { id: a.id, isActive, rowVersion: a.rowVersion },
          }),
        ),
      isActive ? 'chart.activated' : 'chart.deactivated',
    );

  return (
    <div className="settings-form">
      <dl className="facts">
        <dt>{t('chart.code')}</dt>
        <dd className="mono">{a.code}</dd>
        <dt>{t('chart.col.type')}</dt>
        <dd>{typeText(a.accountType, '—')}</dd>
        <dt>{t('chart.saft')}</dt>
        <dd className="mono">{a.saftAccountCode ?? '—'}</dd>
        {a.parentCode !== null && (
          <>
            <dt>{t('chart.parent')}</dt>
            <dd className="mono">{a.parentCode}</dd>
          </>
        )}
        {a.validTo !== null && (
          <>
            <dt>{t('chart.validTo')}</dt>
            <dd>{isoToRo(a.validTo)}</dd>
          </>
        )}
      </dl>
      <label>
        {t('chart.name')}
        <input
          className="cell-input wide-input"
          value={name}
          maxLength={200}
          disabled={!editable || a.isSystem}
          onChange={(e) => set({ name: e.target.value })}
        />
      </label>
      {a.isSystem && <p className="muted small">{t('chart.systemReadonly')}</p>}
      <label>
        {t('chart.currencyOnly')}
        <input className="cell-input" value={currency} maxLength={3} disabled={!editable} onChange={(e) => set({ currency: e.target.value })} />
      </label>
      <label>
        {t('chart.party')}
        <select className="cell-input" value={party} disabled={!editable} onChange={(e) => set({ party: Number(e.target.value) })}>
          {[0, 1, 2, 3].map((p) => (
            <option key={p} value={p}>
              {t(`chart.party.${p}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <label className="check">
        <input type="checkbox" checked={statutory} disabled={!editable} onChange={(e) => set({ statutory: e.target.checked })} />
        {t('chart.statutory')}
      </label>
      <label className="check">
        <input type="checkbox" checked={manual} disabled={!editable} onChange={(e) => set({ manual: e.target.checked })} />
        {t('chart.manual')}
      </label>
      <ErrorBanner message={error} />
      {editable && (
        <div className="actions">
          {a.isActive ? (
            <button type="button" className="btn" onClick={() => void setActive(false)}>
              {t('chart.deactivate')}
            </button>
          ) : (
            <button type="button" className="btn" onClick={() => void setActive(true)}>
              {t('chart.activate')}
            </button>
          )}
          <button type="button" className="btn primary" onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </div>
  );
}

function Dimensions({ a, readAt, canManage }: { readonly a: Detail; readonly readAt: number; readonly canManage: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const own = a.dimensions.filter((d) => !d.isInherited);
  // Fiecare dimensiune e un câmp: regulile neatinse urmează reîncărcările, fiindcă salvarea le trimite pe toate.
  const {
    draft: modes,
    isChanged,
    set,
    saved,
  } = useMergedDraft<Record<string, number | undefined>>(Object.fromEntries(own.map((d) => [d.dimensionType, d.mode])), null, undefined, canManage, readAt);
  const [error, setError] = useState<string | undefined>();
  useConflictError(isChanged, setError);
  const inherited = (type: string) => a.dimensions.find((d) => d.dimensionType === type && d.isInherited);

  const save = exclusive(async () => {
    setError(undefined);
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    try {
      const rules = Object.entries(modes).flatMap(([dimensionType, mode]) => (mode === undefined ? [] : [{ dimensionType, mode }]));
      unwrap(await api.PUT('/api/finance/gl-accounts/{id}/dimension-rules', { params: { path: { id: a.id } }, body: { accountId: a.id, rules } }));
      saved(modes);
      notify(t('chart.saved'));
      await queryClient.invalidateQueries({ queryKey: keys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="settings-form">
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th scope="col">{t('chart.dimension')}</th>
            <th scope="col">{t('chart.mode')}</th>
            <th scope="col">{t('chart.source')}</th>
          </tr>
        </thead>
        <tbody>
          {dimensionTypes.map((type) => {
            const from = inherited(type);
            const value = modes[type];
            return (
              <tr key={type}>
                <td>{t(`chart.dim.${type}` as TextKey)}</td>
                <td>
                  <select
                    className="cell-input"
                    value={value ?? ''}
                    disabled={!canManage}
                    onChange={(e) => set({ [type]: e.target.value === '' ? undefined : Number(e.target.value) })}
                  >
                    <option value="">
                      {from === undefined ? t('chart.mode.default') : t('chart.mode.inherited', { mode: t(modeKeys[from.mode] ?? 'chart.mode.1') })}
                    </option>
                    {modeKeys.map((k, i) => (
                      <option key={k} value={i}>
                        {t(k)}
                      </option>
                    ))}
                  </select>
                </td>
                <td className="muted small">
                  {value !== undefined ? t('chart.ownRule') : from !== undefined ? t('chart.inheritedFrom', { code: from.fromCode }) : ''}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <ErrorBanner message={error} />
      {canManage && (
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </div>
  );
}

function ImportPanel({ onDone }: { readonly onDone: () => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [file, setFile] = useState<File | undefined>();
  const [result, setResult] = useState<ImportResult | undefined>();
  const [error, setError] = useState<string | undefined>();

  const exclusive = useExclusive();
  const send = exclusive(async (confirm: boolean) => {
    if (file === undefined) return;
    setError(undefined);
    try {
      const r = unwrap(await api.POST('/api/finance/gl-accounts/import', { body: { fileName: file.name, fileBase64: await fileToBase64(file), confirm } }));
      setResult(r);
      if (confirm) {
        notify(t('chart.imported', { count: r.importedRows }));
        await queryClient.invalidateQueries({ queryKey: keys.all });
      }
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="settings-form">
      <h2>{t('chart.importTitle')}</h2>
      <p className="muted small">{t('chart.importHelp')}</p>
      <button type="button" className="link" onClick={() => void (async () => download(unwrap(await api.GET('/api/finance/gl-accounts/import-template'))))()}>
        {t('chart.template')}
      </button>
      <input
        type="file"
        accept=".xlsx"
        aria-label={t('chart.file')}
        onChange={(e) => {
          setFile(e.target.files?.[0]);
          setResult(undefined);
        }}
      />
      {result !== undefined && (
        <div>
          <p>
            {t('chart.importResult', {
              total: result.totalRows,
              valid: result.validRows,
              existing: result.existingRows,
              errors: result.errorRows,
              imported: result.importedRows,
            })}
          </p>
          {result.errors.length > 0 && (
            <table className="partner-list cash-list">
              <thead>
                <tr>
                  <th scope="col">{t('chart.row')}</th>
                  <th scope="col">{t('chart.code')}</th>
                  <th scope="col">{t('chart.problem')}</th>
                </tr>
              </thead>
              <tbody>
                {result.errors.map((e) => (
                  <tr key={e.row}>
                    <td>{e.row}</td>
                    <td className="mono">{e.code}</td>
                    <td>{e.message}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {result.errorFile !== null && (
            <button
              type="button"
              className="link"
              onClick={() => {
                if (result.errorFile !== null) download(result.errorFile);
              }}
            >
              {t('chart.downloadErrors')}
            </button>
          )}
        </div>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn" disabled={file === undefined} onClick={() => void send(false)}>
          {t('chart.check')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={file === undefined || result === undefined || result.validRows === 0 || result.importedRows > 0}
          onClick={() => void send(true)}
        >
          {t('chart.confirmImport')}
        </button>
      </div>
    </div>
  );
}
