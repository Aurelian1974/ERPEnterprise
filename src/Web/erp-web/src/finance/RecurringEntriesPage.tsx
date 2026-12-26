import { useMemo, useState } from 'react';
import { X } from 'lucide-react';
import { useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useDraftGuard } from '../components/useDraftGuard';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { useDimensions } from '../dimensions/dimensionsApi';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { fractionText, isBalanced, periodicities, recurringLines, type RecurringRow } from './recurringModel';

type Template = components['schemas']['RecurringTemplateDto'];

const keys = { all: ['finance', 'recurring-entries'] as const };
let rowKey = 0;
const emptyRow = (side: number): RecurringRow => ({
  key: ++rowKey,
  accountCode: '',
  side,
  kind: 'fixed',
  amountRon: '',
  balanceAccountCode: '',
  numerator: '1',
  denominator: '12',
  costCenterId: undefined,
  description: '',
});

/**
 * Contabilitate › Note recurente (02.02, C2 3.8, C2.4b): șabloanele de note cu periodicitate (lunar, trimestrial, semestrial, anual), cu linii
 * de sumă fixă sau „fracție din soldul unui cont” (de exemplu 1/12 din soldul 471); ciornele se generează zilnic sau la cerere și se validează de om.
 */
export function RecurringEntriesPage() {
  const user = useOutletContext<CurrentUser>();
  const canManage = user.permissions.includes('Fin.ManualEntry.Create');
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [editing, setEditing] = useState<Template | 'new' | undefined>();
  const open = (next: Template | 'new') => {
    const id = (x: Template | 'new' | undefined) => (typeof x === 'object' ? x.id : x);
    if (id(next) === id(editing)) return;
    void unsavedChanges.confirmDiscard('form').then((discard) => {
      if (discard) setEditing(next);
    });
  };
  const [error, setError] = useState<string | undefined>();
  const list = useQuery({ queryKey: keys.all, queryFn: async () => unwrap(await api.GET('/api/finance/recurring-entries')) });
  const templates = useMemo(() => list.data ?? [], [list.data]);

  const toggle = exclusive(async (template: Template) => {
    setError(undefined);
    try {
      unwrap(
        await api.POST('/api/finance/recurring-entries/{id}/active', {
          params: { path: { id: template.id } },
          body: { id: template.id, isActive: !template.isActive, rowVersion: template.rowVersion },
        }),
      );
      notify(t(template.isActive ? 'rec.deactivated' : 'rec.activated'));
      await queryClient.invalidateQueries({ queryKey: keys.all });
      // Șablonul deschis ia versiunea nouă, altfel salvarea lui ar fi refuzată; ce s-a scris în formular rămâne. Numai dacă era versiunea
      // din listă: altfel l-a schimbat și altcineva, iar refuzul e corect.
      const fresh = queryClient.getQueryData<readonly Template[]>(keys.all)?.find((x) => x.id === template.id);
      if (fresh !== undefined) {
        setEditing((current) =>
          typeof current === 'object' && current.id === fresh.id && current.rowVersion === template.rowVersion
            ? { ...current, isActive: fresh.isActive, rowVersion: fresh.rowVersion }
            : current,
        );
      }
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  const generate = exclusive(async () => {
    setError(undefined);
    try {
      const created = unwrap(await api.POST('/api/finance/recurring-entries/generate', { body: { onDate: null } }));
      notify(t('rec.generated', { count: created }));
      await queryClient.invalidateQueries({ queryKey: keys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.entriesSection')} › {t('menu.recurringEntries')}
      </div>
      <div className="head">
        <div>
          <h1>{t('rec.title')}</h1>
          <div className="sub2">{t('rec.subtitle')}</div>
        </div>
        {canManage && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => void generate()}>
              {t('rec.generate')}
            </button>
            <button type="button" className="btn primary" onClick={() => open('new')}>
              {t('rec.new')}
            </button>
          </div>
        )}
      </div>
      <ErrorBanner message={error} />
      <div className="split">
        <section className="card" aria-label={t('rec.title')}>
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {templates.length === 0 && !list.isPending ? (
            <p className="muted">{t('rec.empty')}</p>
          ) : (
            <table className="partner-list cash-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('rec.name')}</th>
                  <th scope="col">{t('entry.journal')}</th>
                  <th scope="col">{t('rec.periodicity')}</th>
                  <th scope="col">{t('rec.nextDate')}</th>
                  <th scope="col">{t('rec.endDate')}</th>
                  <th scope="col">{t('rec.state')}</th>
                  <th scope="col" />
                </tr>
              </thead>
              <tbody>
                {templates.map((x) => (
                  <tr
                    key={x.id}
                    className="clickable"
                    tabIndex={0}
                    onClick={() => open(x)}
                    onKeyDown={(e) => e.key === 'Enter' && e.target === e.currentTarget && open(x)}
                  >
                    <td>
                      {x.name}
                      <div className="muted small">
                        {x.lines
                          .filter((l) => l.balanceAccountId !== null && l.balanceAccountId !== undefined)
                          .map((l) => fractionText(l.numerator ?? null, l.denominator ?? null))
                          .join(' · ')}
                      </div>
                    </td>
                    <td className="mono">{x.journalCode}</td>
                    <td>{t(`rec.periodicity.${x.periodicity}` as TextKey)}</td>
                    <td>{isoToRo(x.nextDate)}</td>
                    <td>{x.endDate === null ? '' : isoToRo(x.endDate)}</td>
                    <td>{x.isActive ? <span className="pill ok">{t('common.active')}</span> : <span className="pill">{t('common.inactive')}</span>}</td>
                    <td>
                      {canManage && (
                        <button
                          type="button"
                          className="btn small"
                          onClick={(e) => {
                            e.stopPropagation();
                            void toggle(x);
                          }}
                        >
                          {t(x.isActive ? 'rec.deactivate' : 'rec.activate')}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        {editing !== undefined && (
          <aside className="card">
            <TemplateForm
              key={editing === 'new' ? 0 : editing.id}
              template={editing === 'new' ? undefined : editing}
              canManage={canManage}
              onDone={() => setEditing(undefined)}
            />
          </aside>
        )}
      </div>
    </div>
  );
}

type Account = components['schemas']['GlAccountItemDto'];

/** Încarcă planul de conturi și jurnalele, apoi deschide formularul: liniile unui șablon existent poartă ids, codurile se află din plan. */
function TemplateForm({ template, canManage, onDone }: { readonly template: Template | undefined; readonly canManage: boolean; readonly onDone: () => void }) {
  const journals = useQuery({ queryKey: ['finance', 'journals'], queryFn: async () => unwrap(await api.GET('/api/finance/journals')) });
  const accounts = useQuery({ queryKey: ['finance', 'gl-accounts'], queryFn: async () => unwrap(await api.GET('/api/finance/gl-accounts')) });
  // O reîncărcare eșuată nu scoate formularul de pe ecran: ce s-a scris în el s-ar pierde (UI-18).
  if (accounts.isError && accounts.data === undefined) return <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />;
  if (journals.isError && journals.data === undefined) return <LoadError message={journals.error.message} onRetry={() => void journals.refetch()} />;
  if (accounts.data === undefined || journals.data === undefined)
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  return (
    <>
      {accounts.isError && <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />}
      {journals.isError && <LoadError message={journals.error.message} onRetry={() => void journals.refetch()} />}
      <TemplateEditor template={template} canManage={canManage} accounts={accounts.data} journals={journals.data} onDone={onDone} />
    </>
  );
}

function TemplateEditor({
  template,
  canManage,
  accounts,
  journals,
  onDone,
}: {
  readonly template: Template | undefined;
  readonly canManage: boolean;
  readonly accounts: readonly Account[];
  readonly journals: readonly components['schemas']['JournalDto'][];
  readonly onDone: () => void;
}) {
  const exclusive = useExclusive();
  const user = useOutletContext<CurrentUser>();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const centers = useDimensions({ type: 'COST_CENTER', companyId: user.companyId, search: '', includeInactive: false });
  const byCode = useMemo(() => new Map(accounts.filter((a) => a.isActive).map((a) => [a.code, a])), [accounts]);
  const byId = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const postable = useMemo(() => [...byCode.values()].filter((a) => a.isPostable), [byCode]);
  const [name, setName] = useState(template?.name ?? '');
  const [journalId, setJournalId] = useState<number | undefined>(template?.journalId);
  const [periodicity, setPeriodicity] = useState<number>(template?.periodicity ?? 1);
  const [nextDate, setNextDate] = useState(template?.nextDate ?? todayIso());
  const [endDate, setEndDate] = useState(template?.endDate ?? '');
  const [description, setDescription] = useState(template?.description ?? '');
  const [rows, setRows] = useState<RecurringRow[]>(() =>
    template === undefined
      ? [emptyRow(1), emptyRow(2)]
      : template.lines.map((l) => ({
          key: ++rowKey,
          accountCode: byId.get(l.accountId)?.code ?? '',
          side: l.side,
          kind: l.balanceAccountId === null || l.balanceAccountId === undefined ? 'fixed' : 'balance',
          amountRon: l.amountRon ?? '',
          balanceAccountCode: l.balanceAccountId === null || l.balanceAccountId === undefined ? '' : (byId.get(l.balanceAccountId)?.code ?? ''),
          numerator: String(l.numerator ?? 1),
          denominator: String(l.denominator ?? 12),
          costCenterId: l.costCenterId ?? undefined,
          description: l.description ?? '',
        })),
  );
  const guard = useDraftGuard(canManage ? [name, journalId, periodicity, nextDate, endDate, description, rows] : null);
  const [error, setError] = useState<string | undefined>();
  const journal = journalId ?? journals.find((j) => j.code === 'DV')?.id;
  const update = (key: number, change: Partial<RecurringRow>) => setRows((all) => all.map((r) => (r.key === key ? { ...r, ...change } : r)));
  const checked = recurringLines(rows, (code) => byCode.get(code)?.id);
  const problemOf = (key: number) => checked.problems.find((p) => p.key === key)?.problem;

  const save = exclusive(async () => {
    setError(undefined);
    if (journal === undefined || checked.problems.length > 0 || checked.lines.length === 0) {
      setError(t('rec.fixLines'));
      return;
    }
    if (!isBalanced(rows)) {
      setError(t('rec.notBalanced'));
      return;
    }
    try {
      const body = {
        id: template?.id ?? null,
        name: name.trim(),
        journalId: journal,
        periodicity,
        nextDate,
        endDate: endDate === '' ? null : endDate,
        description: description.trim() === '' ? null : description.trim(),
        lines: [...checked.lines],
        rowVersion: template?.rowVersion ?? null,
      };
      if (template === undefined) {
        unwrap(await api.POST('/api/finance/recurring-entries', { body }));
      } else {
        unwrap(await api.PUT('/api/finance/recurring-entries/{id}', { params: { path: { id: template.id } }, body }));
      }
      guard.markClean();
      notify(t('rec.saved'));
      await queryClient.invalidateQueries({ queryKey: keys.all });
      onDone();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <div className="settings-form">
      <h2>{template === undefined ? t('rec.new') : template.name}</h2>
      <label>
        {t('rec.name')}
        <input className="cell-input wide-input" maxLength={200} value={name} disabled={!canManage} onChange={(e) => setName(e.target.value)} />
      </label>
      <div className="row-between">
        <label>
          {t('entry.journal')}
          <select className="cell-input" value={journal ?? ''} disabled={!canManage} onChange={(e) => setJournalId(Number(e.target.value))}>
            {journals.map((j) => (
              <option key={j.id} value={j.id}>
                {j.code} · {j.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('rec.periodicity')}
          <select className="cell-input" value={periodicity} disabled={!canManage} onChange={(e) => setPeriodicity(Number(e.target.value))}>
            {periodicities.map((p) => (
              <option key={p} value={p}>
                {t(`rec.periodicity.${p}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('rec.nextDate')}
          <DateInput value={nextDate} onChange={setNextDate} />
        </label>
        <label>
          {t('rec.endDate')}
          <DateInput value={endDate} onChange={setEndDate} />
        </label>
      </div>
      <label>
        {t('manual.description')}
        <input className="cell-input wide-input" maxLength={400} value={description} disabled={!canManage} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <datalist id="recurring-accounts">
        {postable.map((a) => (
          <option key={a.id} value={a.code}>
            {a.name}
          </option>
        ))}
      </datalist>
      <datalist id="recurring-balance-accounts">
        {[...byCode.values()]
          .filter((a) => a.level >= 3)
          .map((a) => (
            <option key={a.id} value={a.code}>
              {a.name}
            </option>
          ))}
      </datalist>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th scope="col">{t('entry.account')}</th>
            <th scope="col">{t('manual.side')}</th>
            <th scope="col">{t('rec.amountKind')}</th>
            <th scope="col">{t('rec.amountOrFraction')}</th>
            <th scope="col">{t('manual.costCenter')}</th>
            <th scope="col" />
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const problem = problemOf(r.key);
            return (
              <tr key={r.key}>
                <td>
                  <input
                    className="cell-input mono"
                    list="recurring-accounts"
                    aria-label={t('entry.account')}
                    value={r.accountCode}
                    disabled={!canManage}
                    onChange={(e) => update(r.key, { accountCode: e.target.value })}
                  />
                  <div className={problem === 'account' ? 'bad small' : 'muted small'}>
                    {byCode.get(r.accountCode.trim())?.name ?? (r.accountCode.trim() === '' ? '' : t('manual.unknownAccount'))}
                  </div>
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('manual.side')}
                    value={r.side}
                    disabled={!canManage}
                    onChange={(e) => update(r.key, { side: Number(e.target.value) })}
                  >
                    <option value={1}>{t('entry.debit')}</option>
                    <option value={2}>{t('entry.credit')}</option>
                  </select>
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('rec.amountKind')}
                    value={r.kind}
                    disabled={!canManage}
                    onChange={(e) => update(r.key, { kind: e.target.value === 'balance' ? 'balance' : 'fixed' })}
                  >
                    <option value="fixed">{t('rec.kind.fixed')}</option>
                    <option value="balance">{t('rec.kind.balance')}</option>
                  </select>
                </td>
                <td>
                  {r.kind === 'fixed' ? (
                    <input
                      className="cell-input num"
                      aria-label={t('manual.amount')}
                      inputMode="decimal"
                      value={r.amountRon}
                      disabled={!canManage}
                      onChange={(e) => update(r.key, { amountRon: e.target.value })}
                    />
                  ) : (
                    <div className="row-between">
                      <input
                        className="cell-input num"
                        aria-label={t('rec.numerator')}
                        inputMode="numeric"
                        value={r.numerator}
                        disabled={!canManage}
                        onChange={(e) => update(r.key, { numerator: e.target.value })}
                      />
                      <span aria-hidden="true">/</span>
                      <input
                        className="cell-input num"
                        aria-label={t('rec.denominator')}
                        inputMode="numeric"
                        value={r.denominator}
                        disabled={!canManage}
                        onChange={(e) => update(r.key, { denominator: e.target.value })}
                      />
                      <span>{t('rec.ofBalance')}</span>
                      <input
                        className="cell-input mono"
                        list="recurring-balance-accounts"
                        aria-label={t('rec.balanceAccount')}
                        value={r.balanceAccountCode}
                        disabled={!canManage}
                        onChange={(e) => update(r.key, { balanceAccountCode: e.target.value })}
                      />
                    </div>
                  )}
                  {problem !== undefined && problem !== 'account' && <div className="bad small">{t(`rec.problem.${problem}` as TextKey)}</div>}
                </td>
                <td>
                  <select
                    className="cell-input"
                    aria-label={t('manual.costCenter')}
                    value={r.costCenterId ?? ''}
                    disabled={!canManage}
                    onChange={(e) => update(r.key, { costCenterId: e.target.value === '' ? undefined : Number(e.target.value) })}
                  >
                    <option value="" />
                    {(centers.data?.values ?? []).map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.code}
                      </option>
                    ))}
                  </select>
                </td>
                <td>
                  {canManage && (
                    <button
                      type="button"
                      className="btn small"
                      aria-label={t('entry.delete')}
                      onClick={() => setRows((all) => all.filter((x) => x.key !== r.key))}
                    >
                      <X size={14} aria-hidden="true" />
                    </button>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {canManage && (
        <div className="actions">
          <button type="button" className="btn" onClick={() => setRows((all) => [...all, emptyRow(1)])}>
            {t('manual.addDebit')}
          </button>
          <button type="button" className="btn" onClick={() => setRows((all) => [...all, emptyRow(2)])}>
            {t('manual.addCredit')}
          </button>
        </div>
      )}
      <p className="muted small">{t('rec.help')}</p>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onDone}>
          {t('common.cancel')}
        </button>
        {canManage && (
          <button type="button" className="btn primary" disabled={name.trim() === ''} onClick={() => void save()}>
            {t('common.save')}
          </button>
        )}
      </div>
    </div>
  );
}
