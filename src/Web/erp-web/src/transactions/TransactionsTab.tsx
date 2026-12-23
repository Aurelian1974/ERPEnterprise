import { useMemo, useState } from 'react';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { Lock } from 'lucide-react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { ApiError } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { formatDate } from '../format/date';
import { t } from '../i18n';
import {
  asDate,
  copyOf,
  draftOf,
  setRole,
  toSaveBody,
  toggleStatus,
  transactionApi,
  transactionKeys,
  useTransactionTypes,
  withBehavior,
  type TransactionAdmin,
  type TransactionBehavior,
  type TransactionDraft,
  type TransactionsPage,
} from './transactionsApi';

/** Modul „copie” al selecției: formularul pornește de la o tranzacție existentă. */
const COPY_MODE = ['copy'] as const;

function problem(error: unknown): string {
  if (!(error instanceof ApiError)) {
    return error instanceof Error ? error.message : t('app.loadError');
  }
  const messages = Object.values(error.fieldErrors).flat();
  return messages.length > 0 ? [...new Set(messages)].join(' · ') : error.message;
}

type FormTab = 'general' | 'sources' | 'roles' | 'history';

/**
 * Configurare › Documente › Tranzactii (02.01, 3.6; macheta a1-01): lista filtrata pe modul si tip de document, fisa cu tab-urile
 * General, Surse, Roluri si Istoric. Comportamentul vine din cod; o tranzactie proprie se creeaza prin „Copiaza”.
 */
export function TransactionsTab({ user }: { readonly user: CurrentUser }) {
  const query = useTransactionTypes();
  const [search, setSearch] = useState('');
  const [documentType, setDocumentType] = useState('');
  const [onlyActive, setOnlyActive] = useState(true);
  const [copyFrom, setCopyFrom] = useState<TransactionAdmin | undefined>();
  const page = query.data;

  const rows = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return (page?.transactions ?? []).filter(
      (x) =>
        (documentType === '' || x.documentType === documentType) &&
        (!onlyActive || x.isActive) &&
        (needle === '' || x.code.toLowerCase().includes(needle) || x.name.toLowerCase().includes(needle)),
    );
  }, [page, search, documentType, onlyActive]);
  const {
    selected,
    current: currentId,
    select,
    set,
  } = useGuardedSelection<number, 'copy'>(
    rows.map((x) => x.id),
    COPY_MODE,
  );

  if (page === undefined) {
    return query.isError ? (
      <LoadError message={problem(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const documentTypes = [...new Set(page.transactions.map((x) => x.documentType))].sort();
  const current = page.transactions.find((x) => x.id === currentId);
  /** UI-18: copia înlocuiește fișa deschisă numai cu acordul utilizatorului, dacă are modificări nesalvate. */
  const copy = (source: TransactionAdmin | undefined) => void select('copy', () => setCopyFrom(source));
  const draft = selected === 'copy' && copyFrom !== undefined ? copyOf(copyFrom) : current === undefined ? undefined : draftOf(current);

  return (
    <div className="dimensions-layout precision-layout transactions-layout">
      <section className="card dimension-types" aria-labelledby="tx-list-title">
        <div className="card-head">
          <h2 id="tx-list-title">{t('tx.title')}</h2>
        </div>
        <div className="filter-row">
          <input
            className="cell-input"
            type="search"
            value={search}
            placeholder={t('tx.search')}
            aria-label={t('tx.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <select className="cell-input" value={documentType} aria-label={t('tx.documentType')} onChange={(e) => setDocumentType(e.target.value)}>
            <option value="">{t('tx.allTypes')}</option>
            {documentTypes.map((d) => (
              <option key={d} value={d}>
                {d}
              </option>
            ))}
          </select>
          <label className="check">
            <input type="checkbox" checked={onlyActive} onChange={(e) => setOnlyActive(e.target.checked)} /> {t('tx.onlyActive')}
          </label>
        </div>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('tx.col.transaction')}</th>
              <th scope="col">{t('tx.col.mode')}</th>
              <th scope="col" className="num">
                {t('tx.col.tolerance')}
              </th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rows.map((x) => (
              <tr key={x.id} className={x.id === current?.id && selected !== 'copy' ? 'current' : ''}>
                <td>
                  <button type="button" className="link-button" onClick={() => void select(x.id)}>
                    <strong>{x.code}</strong> <span className="muted">{x.name}</span>
                  </button>
                </td>
                <td>
                  {x.mode === 1
                    ? t('tx.mode.manual')
                    : t('tx.mode.generated', { sources: x.sources.map((s) => s.sourceDocumentType.replace(/^Purchasing\./, '')).join(', ') })}
                </td>
                <td className="num">{x.mode === 1 ? '—' : `${x.overTolerancePct} %`}</td>
                <td>
                  <span className={x.isSystem ? 'pill' : 'pill info'}>{x.isSystem ? t('tx.shipped') : t('tx.own')}</span>
                  {!x.isActive && <span className="pill off">{t('dim.inactiveOne')}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="muted small">{t('tx.count', { shown: rows.length, total: page.transactions.length })}</p>
      </section>
      {draft === undefined || (current === undefined && selected !== 'copy') ? (
        <section className="card dimension-values">
          <p className="muted">{t('tx.none')}</p>
        </section>
      ) : (
        <TransactionForm
          key={selected === 'copy' ? `copy-${copyFrom?.id}` : `${current?.id}-${current?.rowVersion}`}
          page={page}
          user={user}
          source={current ?? copyFrom}
          initial={draft}
          onCopy={() => copy(current)}
          onSaved={(id) => {
            set(id);
            setCopyFrom(undefined);
          }}
        />
      )}
    </div>
  );
}

function TransactionForm({
  page,
  user,
  source,
  initial,
  onCopy,
  onSaved,
}: {
  readonly page: TransactionsPage;
  readonly user: CurrentUser;
  readonly source: TransactionAdmin | undefined;
  readonly initial: TransactionDraft;
  readonly onCopy: () => void;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState(initial);
  const [tab, setTab] = useState<FormTab>('general');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const isNew = initial.id === null;
  const shipped = source?.isSystem === true;
  const used = (source?.usedDocuments ?? 0) > 0;
  const behaviors = page.behaviors.filter((b) => b.documentType === draft.documentType);
  const behavior: TransactionBehavior | undefined = page.behaviors.find((b) => b.behavior === draft.behavior);
  const toleranceLocked = shipped || behavior === undefined || behavior.forbidsTolerance || !behavior.limitsConsumption || behavior.mode === 1;
  const dirty = JSON.stringify(draft) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty || isNew);

  const patch = (change: Partial<TransactionDraft>) => setDraft((d) => ({ ...d, ...change }));

  const save = async (isActive = draft.isActive) => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = await transactionApi.save(toSaveBody({ ...draft, isActive }));
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: transactionKeys.all });
      notify(t('common.saved'));
      onSaved(saved.id);
    } catch (e) {
      setError(problem(e));
    } finally {
      setBusy(false);
    }
  };

  const tabs: readonly [FormTab, string][] = [
    ['general', t('tx.tab.general')],
    ['sources', t('tx.tab.sources')],
    ['roles', t('tx.tab.roles')],
    ['history', t('tx.tab.history')],
  ];
  const text = (label: string, value: string, set: (v: string) => void, extra: { maxLength?: number; disabled?: boolean; upper?: boolean } = {}) => (
    <label className="field">
      <span className="label">{label}</span>
      <input
        className="cell-input"
        value={value}
        maxLength={extra.maxLength}
        disabled={extra.disabled}
        onChange={(e) => set(extra.upper === true ? e.target.value.toUpperCase() : e.target.value)}
      />
    </label>
  );

  return (
    <section className="card dimension-values" aria-labelledby="tx-form-title">
      <div className="role-editor-head">
        <h2 id="tx-form-title">{isNew ? t('tx.newTitle', { code: source?.code ?? '' }) : draft.code}</h2>
        <span className="muted">
          {draft.documentType} · {t('tx.behavior')}: <code>{draft.behavior}</code>
          {source?.copiedFromCode != null && ` · ${t('tx.copiedFrom', { code: source.copiedFromCode })}`}
          {used && ` · ${t('tx.usedOn', { count: source?.usedDocuments ?? 0 })}`}
        </span>
      </div>
      <ErrorBanner message={error} />
      <div className="segmented" role="tablist" aria-label={t('tx.title')}>
        {tabs.map(([id, label]) => (
          <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'on' : ''} onClick={() => setTab(id)}>
            {label}
            {id === 'sources' && ` ${draft.sources.length === 0 ? '' : draft.sources.length}`}
            {id === 'roles' && draft.roles.length > 0 ? ` ${draft.roles.length}` : ''}
          </button>
        ))}
      </div>

      {tab === 'general' && (
        <>
          <div className="grid g2">
            {text(t('field.code'), draft.code, (v) => patch({ code: v }), { maxLength: 20, disabled: shipped, upper: true })}
            {text(t('tx.name'), draft.name, (v) => patch({ name: v }), { maxLength: 150 })}
            <label className="field">
              <span className="label">{t('tx.company')}</span>
              <select
                className="cell-input"
                value={draft.companyId === null ? '' : String(draft.companyId)}
                disabled={shipped}
                onChange={(e) => patch({ companyId: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('tx.allCompanies')}</option>
                <option value={user.companyId}>{t('tx.thisCompany')}</option>
              </select>
            </label>
            <label className="field">
              <span className="label">
                {t('tx.behavior')} {(shipped || used) && <Lock size={13} aria-label={t('tx.locked')} />}
              </span>
              <select
                className="cell-input"
                value={draft.behavior}
                disabled={shipped || used}
                onChange={(e) => setDraft((d) => withBehavior(d, e.target.value))}
              >
                {behaviors.some((b) => b.behavior === draft.behavior) ? null : <option value={draft.behavior}>{draft.behavior}</option>}
                {behaviors.map((b) => (
                  <option key={b.behavior} value={b.behavior}>
                    {b.behavior}
                  </option>
                ))}
              </select>
            </label>
            <div className="field">
              <span className="label">
                {t('tx.group')} <Lock size={13} aria-hidden="true" />
              </span>
              <span className="readonly-value">{source?.consumptionGroup ?? t('tx.noGroup')}</span>
            </div>
            <label className="field">
              <span className="label">{t('tx.tolerance')}</span>
              <input
                className="cell-input"
                type="number"
                min={0}
                max={100}
                step="0.01"
                value={draft.overTolerancePct}
                disabled={toleranceLocked}
                onChange={(e) => patch({ overTolerancePct: Number(e.target.value) })}
              />
              {toleranceLocked && !shipped && behavior !== undefined && <span className="muted small">{t('tx.toleranceLocked')}</span>}
            </label>
            <label className="check">
              <input type="checkbox" checked={draft.allowManualLines} disabled={shipped} onChange={(e) => patch({ allowManualLines: e.target.checked })} />{' '}
              {t('tx.manualLines')}
            </label>
            <label className="check">
              <input type="checkbox" checked={draft.allowCostCenter} disabled={shipped} onChange={(e) => patch({ allowCostCenter: e.target.checked })} />{' '}
              {t('tx.costCenter')}
            </label>
            {text(t('tx.postingFlags'), draft.postingFlags, (v) => patch({ postingFlags: v }), { disabled: shipped })}
            {text(t('tx.sortOrder'), String(draft.sortOrder), (v) => patch({ sortOrder: Number(v) || 0 }))}
          </div>
          <label className="field">
            <span className="label">
              {t('tx.defaults')}{' '}
              {behavior !== undefined && behavior.allowedDefaults.length > 0 && <span className="muted small">({behavior.allowedDefaults.join(', ')})</span>}
            </span>
            <textarea
              className="cell-input"
              rows={3}
              value={draft.defaultsJson}
              disabled={shipped}
              spellCheck={false}
              onChange={(e) => patch({ defaultsJson: e.target.value })}
            />
          </label>
          <label className="field">
            <span className="label">{t('tx.description')}</span>
            <textarea className="cell-input" rows={2} value={draft.description} maxLength={1000} onChange={(e) => patch({ description: e.target.value })} />
          </label>
          <p className="banner dashed small">{t('tx.fromCode')}</p>
        </>
      )}

      {tab === 'sources' && <SourcesPanel draft={draft} behavior={behavior} shipped={shipped} setDraft={setDraft} />}

      {tab === 'roles' && (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('tx.role')}</th>
                <th scope="col">{t('tx.canUse')}</th>
                <th scope="col">{t('tx.roleDefault')}</th>
              </tr>
            </thead>
            <tbody>
              {page.roles.map((r) => {
                const row = draft.roles.find((x) => x.roleId === r.id);
                return (
                  <tr key={r.id}>
                    <td>{r.name}</td>
                    <td>
                      <input
                        type="checkbox"
                        aria-label={`${r.name}: ${t('tx.canUse')}`}
                        checked={row !== undefined}
                        onChange={(e) =>
                          patch({ roles: setRole(draft.roles, r.id, { allowed: e.target.checked, isDefault: e.target.checked ? undefined : false }) })
                        }
                      />
                    </td>
                    <td>
                      <input
                        type="checkbox"
                        aria-label={`${r.name}: ${t('tx.roleDefault')}`}
                        checked={row?.isDefault === true}
                        onChange={(e) => patch({ roles: setRole(draft.roles, r.id, { isDefault: e.target.checked }) })}
                      />
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <p className="banner dashed small">{draft.roles.length === 0 ? t('tx.rolesNone') : t('tx.rolesHint')}</p>
        </>
      )}

      {tab === 'history' && source !== undefined && (
        <dl className="kv">
          <dt>{t('tx.created')}</dt>
          <dd>{formatDate(asDate(source.createdAt))}</dd>
          <dt>{t('tx.modified')}</dt>
          <dd>{source.modifiedAt === null ? '—' : formatDate(asDate(source.modifiedAt))}</dd>
          <dt>{t('tx.copiedFromLabel')}</dt>
          <dd>{source.copiedFromCode ?? '—'}</dd>
          <dt>{t('tx.usedLabel')}</dt>
          <dd>{t('tx.usedOn', { count: source.usedDocuments })}</dd>
        </dl>
      )}

      <div className="form-footer">
        <span className="muted small">{shipped ? t('tx.shippedHint') : ''}</span>
        <div className="actions">
          {!isNew && (
            <button type="button" className="btn ghost" disabled={busy || dirty} onClick={onCopy}>
              {t('tx.copy')}
            </button>
          )}
          {!isNew && (
            <button type="button" className="btn ghost" disabled={busy} onClick={() => void save(!draft.isActive)}>
              {draft.isActive ? t('dim.deactivate') : t('dim.activate')}
            </button>
          )}
          <button
            type="button"
            className="btn primary"
            disabled={busy || (!dirty && !isNew) || draft.code.trim() === '' || draft.name.trim() === ''}
            onClick={() => void save()}
          >
            {t('common.save')}
          </button>
        </div>
      </div>
    </section>
  );
}

function SourcesPanel({
  draft,
  behavior,
  shipped,
  setDraft,
}: {
  readonly draft: TransactionDraft;
  readonly behavior: TransactionBehavior | undefined;
  readonly shipped: boolean;
  readonly setDraft: (update: (d: TransactionDraft) => TransactionDraft) => void;
}) {
  if (behavior === undefined || behavior.sources.length === 0) {
    return <p className="muted">{t('tx.noSources')}</p>;
  }
  const change = (type: string, update: (s: TransactionDraft['sources'][number]) => TransactionDraft['sources'][number]) =>
    setDraft((d) => ({
      ...d,
      sources: behavior.sources.map((spec) => {
        const row = d.sources.find((s) => s.sourceDocumentType === spec.sourceDocumentType) ?? {
          sourceDocumentType: spec.sourceDocumentType,
          allowedStatuses: spec.defaultStatuses,
          filterCode: '',
        };
        return spec.sourceDocumentType === type ? update(row) : row;
      }),
    }));
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('tx.src.document')}</th>
            <th scope="col">{t('tx.src.level')}</th>
            <th scope="col">{t('tx.src.statuses')}</th>
            <th scope="col">{t('tx.src.filter')}</th>
          </tr>
        </thead>
        <tbody>
          {behavior.sources.map((spec) => {
            const row = draft.sources.find((s) => s.sourceDocumentType === spec.sourceDocumentType);
            const statuses = row?.allowedStatuses.length ? row.allowedStatuses : spec.defaultStatuses;
            return (
              <tr key={spec.sourceDocumentType}>
                <td>
                  {spec.sourceDocumentType} {spec.isPrimary && <span className="pill info">{t('tx.src.primary')}</span>}
                </td>
                <td>
                  {spec.level === 1 ? t('tx.src.line') : t('tx.src.header')} · {t(`tx.src.measure.${spec.measure}` as 'tx.src.measure.1')}
                </td>
                <td>
                  {spec.defaultStatuses.length === 0 ? (
                    <span className="muted">{t('tx.src.anyStatus')}</span>
                  ) : (
                    spec.defaultStatuses.map((s) => (
                      <label key={s} className="check">
                        <input
                          type="checkbox"
                          checked={statuses.includes(s)}
                          disabled={shipped || (statuses.length === 1 && statuses.includes(s))}
                          onChange={(e) => change(spec.sourceDocumentType, (r) => ({ ...r, allowedStatuses: toggleStatus(statuses, s, e.target.checked) }))}
                        />
                        {t('tx.src.status', { n: s })}
                      </label>
                    ))
                  )}
                </td>
                <td>
                  {spec.allowedFilters.length === 0 ? (
                    <span className="muted">—</span>
                  ) : (
                    <select
                      className="cell-input"
                      value={row?.filterCode ?? ''}
                      disabled={shipped}
                      aria-label={t('tx.src.filter')}
                      onChange={(e) => change(spec.sourceDocumentType, (r) => ({ ...r, filterCode: e.target.value }))}
                    >
                      <option value="">{t('tx.src.noFilter')}</option>
                      {spec.allowedFilters.map((f) => (
                        <option key={f} value={f}>
                          {f}
                        </option>
                      ))}
                    </select>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="banner dashed small">{t('tx.src.hint')}</p>
    </>
  );
}
