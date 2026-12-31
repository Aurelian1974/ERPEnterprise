import { useMemo, useState } from 'react';
import { useOutletContext, useParams } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap, withShownRows } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useDraftGuard } from '../components/useDraftGuard';
import { useGuardedSelection } from '../components/useGuardedSelection';
import type { AskScope } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { isoToday } from '../users/userModel';
import { formatAmount } from './cashApi';
import {
  approvalProgress,
  DecisionValue,
  groupByPartner,
  LineStatusValue,
  proposalKeys,
  ProposalStatusValue,
  statusLabels,
  statusPills,
  totalsByAccount,
  type ProposalDetail,
} from './paymentProposalApi';
import { useTreasuryAccounts } from './treasuryApi';

type Filter = 'active' | 'draft' | 'inApproval' | 'approved' | 'all';

const filters: readonly { readonly value: Filter; readonly label: TextKey; readonly status?: number }[] = [
  { value: 'active', label: 'pp.filter.active' },
  { value: 'draft', label: 'pp.filter.draft', status: ProposalStatusValue.draft },
  { value: 'inApproval', label: 'pp.filter.inApproval', status: ProposalStatusValue.inApproval },
  { value: 'approved', label: 'pp.filter.approved', status: ProposalStatusValue.approved },
  { value: 'all', label: 'pp.filter.all' },
];

/** Planificare › Propuneri de plată (02.02, F5 3.1–3.3, 4.1–4.3; macheta f5-01). */
export function PaymentProposalsPage() {
  return <ProposalsScreen mode="all" />;
}

/** Planificare › De aprobat (macheta f5-02): propunerile la care utilizatorul curent poate decide nivelul urmator. */
export function PaymentApprovalsPage() {
  return <ProposalsScreen mode="pending" />;
}

function ProposalsScreen({ mode }: { readonly mode: 'all' | 'pending' }) {
  const user = useOutletContext<CurrentUser>();
  const routeId = Number(useParams().id);
  const [filter, setFilter] = useState<Filter>('active');
  const [building, setBuilding] = useState(false);
  const status = filters.find((f) => f.value === filter)?.status;
  const list = useQuery({
    queryKey: [...proposalKeys.all, 'list', mode, filter],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/payment-proposals', {
          params: {
            query: {
              ...(mode === 'pending' ? { pendingForMe: true } : status === undefined ? {} : { status: status }),
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });
  const items = useMemo(
    () =>
      (list.data ?? []).filter(
        (p) => mode === 'pending' || filter !== 'active' || (p.status !== ProposalStatusValue.generated && p.status !== ProposalStatusValue.rejected),
      ),
    [list.data, mode, filter],
  );
  const selection = useGuardedSelection(
    items.map((p) => p.id),
    [],
    Number.isFinite(routeId) && routeId > 0 ? routeId : undefined,
  );
  const current = selection.current;
  const canCreate = user.permissions.includes('Fin.PaymentProposal.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.planning')} › {t(mode === 'pending' ? 'menu.paymentApprovals' : 'menu.paymentProposals')}
      </div>
      <div className="head">
        <div>
          <h1>{t(mode === 'pending' ? 'pp.approvals.title' : 'pp.title')}</h1>
          <div className="sub2">{t(mode === 'pending' ? 'pp.approvals.subtitle' : 'pp.subtitle')}</div>
        </div>
        {mode === 'all' && canCreate && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setBuilding(true)}>
              {t('pp.new')}
            </button>
          </div>
        )}
      </div>
      {building && (
        <BuildForm
          onClose={() => setBuilding(false)}
          onBuilt={(id) => {
            setBuilding(false);
            setFilter('all');
            void selection.select(id);
          }}
        />
      )}
      <div className="split cash-document">
        <section className="card" aria-label={t('pp.title')}>
          {mode === 'all' && (
            <div className="chips-row" role="group" aria-label={t('pp.filter')}>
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
          )}
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && items.length === 0 ? (
            <p className="muted">{t(mode === 'pending' ? 'pp.approvals.empty' : 'pp.empty')}</p>
          ) : (
            <table className="partner-list cash-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('pp.col.proposal')}</th>
                  <th scope="col" className="num">
                    {t('pp.col.total')}
                  </th>
                  <th scope="col">{t('pp.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {items.map((p) => (
                  <tr
                    key={p.id}
                    className={p.id === current ? 'clickable picked' : 'clickable'}
                    tabIndex={0}
                    onClick={() => void selection.select(p.id)}
                    onKeyDown={(e) => e.key === 'Enter' && void selection.select(p.id)}
                  >
                    <td>
                      <div className="strong">{p.number}</div>
                      <div className="muted small">{p.name ?? isoToRo(p.plannedPaymentDate)}</div>
                    </td>
                    <td className="num strong">{formatAmount(p.totalAmountRon)}</td>
                    <td>
                      <span className={statusPills[p.status] ?? 'pill'}>
                        {p.status === ProposalStatusValue.inApproval
                          ? t('pp.approvalProgress', { progress: approvalProgress(p) })
                          : t(statusLabels[p.status] ?? 'pp.status.draft')}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('pp.thresholdsHint')}</p>
        </section>
        <aside className="card cash-side">
          {current === undefined ? (
            <p className="muted">{t('pp.pick')}</p>
          ) : (
            <Detail key={current} id={current} user={user} onDeleted={() => selection.set(undefined)} />
          )}
        </aside>
      </div>
    </div>
  );
}

function BuildForm({ onClose, onBuilt }: { readonly onClose: () => void; readonly onBuilt: (id: number) => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const accounts = useTreasuryAccounts('');
  const [name, setName] = useState('');
  const [planned, setPlanned] = useState(isoToday());
  const [dueUntil, setDueUntil] = useState(isoToday());
  const [account, setAccount] = useState<number | undefined>();
  const [limit, setLimit] = useState(false);
  const [minAmount, setMinAmount] = useState('');
  // Stă deasupra listei și rămâne deschis la altă propunere: întreabă numai la plecarea de pe ecran.
  const guard = useDraftGuard([name, planned, dueUntil, account, limit, minAmount], 'page');
  const [error, setError] = useState<string | undefined>();
  const options = (accounts.data?.accounts ?? []).filter((a) => a.isActive);
  const chosen = account ?? options[0]?.id;

  const build = exclusive(async () => {
    if (chosen === undefined) return;
    setError(undefined);
    try {
      const built = unwrap(
        await api.POST('/api/finance/payment-proposals', {
          body: {
            name: name.trim() === '' ? null : name.trim(),
            plannedPaymentDate: planned,
            dueDateUntil: dueUntil,
            defaultTreasuryAccountId: chosen,
            limitToAvailableFunds: limit,
            minAmountRon: minAmount.trim() === '' ? null : minAmount.trim(),
          },
        }),
      );
      guard.markClean();
      notify(t('pp.built'));
      await queryClient.invalidateQueries({ queryKey: proposalKeys.all });
      onBuilt(built.id);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  return (
    <section className="card" aria-label={t('pp.new')}>
      <h2>{t('pp.new')}</h2>
      <ErrorBanner message={error} />
      <div className="form-grid">
        <label className="inline-field">
          {t('pp.f.name')}
          <input className="cell-input" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
        </label>
        <label className="inline-field">
          {t('pp.f.planned')}
          <input className="cell-input" type="date" value={planned} onChange={(e) => setPlanned(e.target.value)} />
        </label>
        <label className="inline-field">
          {t('pp.f.dueUntil')}
          <input className="cell-input" type="date" value={dueUntil} onChange={(e) => setDueUntil(e.target.value)} />
        </label>
        <label className="inline-field">
          {t('pp.f.account')}
          <select className="cell-input" value={chosen ?? ''} onChange={(e) => setAccount(Number(e.target.value))}>
            {options.map((a) => (
              <option key={a.id} value={a.id}>
                {a.code} · {a.currencyCode}
              </option>
            ))}
          </select>
        </label>
        <label className="inline-field">
          {t('pp.f.minAmount')}
          <input className="cell-input num" inputMode="decimal" value={minAmount} onChange={(e) => setMinAmount(e.target.value)} />
        </label>
        <label className="inline-field">
          <input type="checkbox" checked={limit} onChange={(e) => setLimit(e.target.checked)} /> {t('pp.f.limitFunds')}
        </label>
      </div>
      <div className="actions">
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={chosen === undefined || planned === '' || dueUntil === ''} onClick={() => void build()}>
          {t('pp.build')}
        </button>
      </div>
    </section>
  );
}

function Detail({ id, user, onDeleted }: { readonly id: number; readonly user: CurrentUser; readonly onDeleted: () => void }) {
  const detail = useQuery({
    queryKey: [...proposalKeys.all, 'detail', id],
    queryFn: async () => unwrap(await api.GET('/api/finance/payment-proposals/{id}', { params: { path: { id } } })),
  });
  if (detail.data === undefined)
    return detail.isError ? (
      <LoadError message={detail.error.message} onRetry={() => void detail.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  // Cheia include versiunea: dupa o salvare sau o decizie, starea locala (linii debifate, sume) se reia din serverul actualizat.
  // O reîncărcare eșuată nu scoate fișa de pe ecran: ce s-a scris în ea s-ar pierde (UI-18).
  return (
    <>
      {detail.isError && <LoadError message={detail.error.message} onRetry={() => void detail.refetch()} />}
      <DetailBody key={detail.data.rowVersion} p={detail.data} user={user} onDeleted={onDeleted} />
    </>
  );
}

function DetailBody({ p, user, onDeleted }: { readonly p: ProposalDetail; readonly user: CurrentUser; readonly onDeleted: () => void }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [comment, setComment] = useState('');
  const [skipped, setSkipped] = useState<readonly string[]>([]);
  const [unchecked, setUnchecked] = useState<ReadonlySet<number>>(
    () => new Set(p.lines.filter((l) => l.lineStatus !== LineStatusValue.proposed).map((l) => l.id)),
  );
  const [amounts, setAmounts] = useState<Readonly<Record<number, string>>>({});
  const guard = useDraftGuard([unchecked, amounts]);
  const can = (permission: string) => user.permissions.includes(permission);
  const isDraft = p.status === ProposalStatusValue.draft;
  const inApproval = p.status === ProposalStatusValue.inApproval;
  const selectable = isDraft || (inApproval && can('Fin.PaymentProposal.Approve'));
  const includedIds = useMemo(() => new Set(p.lines.filter((l) => !unchecked.has(l.id)).map((l) => l.id)), [p.lines, unchecked]);
  const totals = totalsByAccount(
    selectable ? p.lines.map((l) => ({ ...l, proposedAmount: amounts[l.id] ?? l.proposedAmount })) : p.lines,
    selectable ? includedIds : undefined,
  );
  const groups = groupByPartner(p.lines);

  type Run = [action: () => Promise<unknown>, message: TextKey, asks?: AskScope];
  const perform = async (...[action, message]: Run) => {
    setError(undefined);
    try {
      await action();
      guard.markClean();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: proposalKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const run = exclusive(perform, (...call) => call[2]);
  const toggle = (lineId: number) =>
    setUnchecked((current) => {
      const next = new Set(current);
      if (!next.delete(lineId)) next.add(lineId);
      return next;
    });
  const post = async (path: '/api/finance/payment-proposals/{id}/submit' | '/api/finance/payment-proposals/{id}/delete') =>
    unwrap(await api.POST(path, { params: { path: { id: p.id } }, body: { id: p.id, rowVersion: p.rowVersion } }));
  const decide = (decision: number) => {
    const rejectedLineIds =
      decision === DecisionValue.approve ? p.lines.filter((l) => l.lineStatus === LineStatusValue.proposed && unchecked.has(l.id)).map((l) => l.id) : [];
    return run(
      async () =>
        unwrap(
          await api.POST('/api/finance/payment-proposals/{id}/decide', {
            params: { path: { id: p.id } },
            body: {
              id: p.id,
              decision: decision as 1 | 2 | 3,
              comment: comment.trim() === '' ? null : comment.trim(),
              rejectedLineIds: rejectedLineIds.length === 0 ? null : rejectedLineIds,
              rowVersion: p.rowVersion,
            },
          }),
        ),
      decision === DecisionValue.approve ? 'pp.approved' : decision === DecisionValue.returned ? 'pp.returned' : 'pp.rejected',
    );
  };

  return (
    <div className="compensation">
      <h2>
        {p.number}
        {p.name === null ? '' : ` · ${p.name}`} <span className={statusPills[p.status] ?? 'pill'}>{t(statusLabels[p.status] ?? 'pp.status.draft')}</span>
      </h2>
      <p className="muted small">
        {t('pp.path', {
          due: isoToRo(p.dueDateUntil),
          planned: isoToRo(p.plannedPaymentDate),
          account: p.defaultTreasuryAccountCode,
          author: p.createdByName ?? '',
        })}
      </p>
      {p.returnReason !== null && isDraft && <div className="banner warn">{t('pp.returnedWith', { reason: p.returnReason })}</div>}
      {p.status === ProposalStatusValue.rejected && p.returnReason !== null && (
        <div className="banner warn">{t('pp.rejectedWith', { reason: p.returnReason })}</div>
      )}
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('pp.total')}</div>
          <div className="kpi-value">{formatAmount(p.totalAmountRon)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('pp.levels')}</div>
          <div className="kpi-value">
            {p.currentApprovalLevel}/{p.requiredApprovalLevel ?? '—'}
          </div>
        </div>
      </div>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            {selectable && (
              <th scope="col">
                <span className="sr-only">{t('pp.col.include')}</span>
              </th>
            )}
            <th scope="col">{t('pp.col.invoice')}</th>
            <th scope="col">{t('pp.col.due')}</th>
            <th scope="col">{t('pp.col.account')}</th>
            <th scope="col" className="num">
              {t('pp.col.amount')}
            </th>
          </tr>
        </thead>
        <tbody>
          {groups.map((g) => (
            <GroupRows
              key={g.lines[0]?.partnerId}
              group={g}
              selectable={selectable}
              isDraft={isDraft}
              unchecked={unchecked}
              amounts={amounts}
              onToggle={toggle}
              onAmount={(lineId, value) => setAmounts((current) => ({ ...current, [lineId]: value }))}
            />
          ))}
        </tbody>
      </table>
      <h3 className="section-title">{t('pp.byAccount')}</h3>
      <ul className="proposal-list">
        {totals.map((a) => (
          <li key={`${a.accountCode}-${a.currencyCode}`}>
            <span>{a.accountCode}</span>
            <span className="num strong">
              −{formatAmount(a.total)} {a.currencyCode}
            </span>
          </li>
        ))}
      </ul>
      <h3 className="section-title">{t('pp.approvals')}</h3>
      {p.approvals.length === 0 ? (
        <p className="muted small">{t('pp.noApprovals')}</p>
      ) : (
        <ul className="proposal-list">
          {p.approvals.map((a) => (
            <li key={a.id}>
              <span>
                {t('pp.level', { level: a.level })} · {a.userName}
                {a.comment === null ? '' : ` — ${a.comment}`}
              </span>
              <span className="muted small">
                {t(a.decision === DecisionValue.approve ? 'pp.d.approve' : a.decision === DecisionValue.returned ? 'pp.d.return' : 'pp.d.reject')} ·{' '}
                {isoToRo(a.decidedAt.slice(0, 10))}
              </span>
            </li>
          ))}
        </ul>
      )}
      <ErrorBanner message={error} />
      {skipped.length > 0 && (
        <div className="banner warn">
          <b>{t('pp.skipped')}</b>
          <ul>
            {skipped.map((s) => (
              <li key={s}>{s}</li>
            ))}
          </ul>
        </div>
      )}
      {inApproval && can('Fin.PaymentProposal.Approve') && (
        <div className="items-block">
          <label className="inline-field">
            {t('pp.comment')}
            <textarea className="cell-input" rows={2} maxLength={500} value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <p className="muted small">{t('pp.rejectLinesHint')}</p>
          <div className="actions">
            <button type="button" className="btn danger" disabled={comment.trim() === ''} onClick={() => void decide(DecisionValue.reject)}>
              {t('pp.act.reject')}
            </button>
            <button type="button" className="btn ghost" disabled={comment.trim() === ''} onClick={() => void decide(DecisionValue.returned)}>
              {t('pp.act.return')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={comment.trim() === '' && p.lines.some((l) => l.lineStatus === LineStatusValue.proposed && unchecked.has(l.id))}
              onClick={() => void decide(DecisionValue.approve)}
            >
              {t('pp.act.approve')}
            </button>
          </div>
        </div>
      )}
      <div className="actions">
        {isDraft && can('Fin.PaymentProposal.Create') && (
          <>
            <button
              type="button"
              className="btn ghost"
              onClick={() =>
                window.confirm(t('pp.confirmDelete')) &&
                void run(
                  async () => {
                    await post('/api/finance/payment-proposals/{id}/delete');
                    guard.markClean();
                    // Întâi lista, apoi selecția: altfel fișa propunerii șterse ar rămâne deschisă.
                    await queryClient.invalidateQueries({ queryKey: [...proposalKeys.all, 'list'] });
                    onDeleted();
                  },
                  'pp.deleted',
                  'confirmed',
                )
              }
            >
              {t('pp.act.delete')}
            </button>
            <button
              type="button"
              className="btn ghost"
              onClick={() =>
                void run(
                  () =>
                    // Pe ecran liniile stau grupate pe furnizori, fără număr: refuzul numește documentul.
                    withShownRows(
                      async () =>
                        unwrap(
                          await api.PUT('/api/finance/payment-proposals/{id}', {
                            params: { path: { id: p.id } },
                            body: {
                              id: p.id,
                              name: p.name,
                              plannedPaymentDate: p.plannedPaymentDate,
                              dueDateUntil: p.dueDateUntil,
                              defaultTreasuryAccountId: p.defaultTreasuryAccountId,
                              lines: p.lines.map((l) => ({
                                openItemId: l.openItemId,
                                proposedAmount: amounts[l.id] ?? l.proposedAmount,
                                treasuryAccountId: l.treasuryAccountId,
                                included: !unchecked.has(l.id),
                              })),
                              rowVersion: p.rowVersion,
                            },
                          }),
                        ),
                      p.lines,
                      (l) => l.documentNo,
                    ),
                  'pp.saved',
                )
              }
            >
              {t('pp.act.save')}
            </button>
            <button
              type="button"
              className="btn primary"
              // La aprobare pleacă propunerea salvată: sumele și bifele nesalvate se pierd numai cu acordul utilizatorului (UI-18).
              onClick={() => void run(() => post('/api/finance/payment-proposals/{id}/submit'), 'pp.submitted', 'form')}
            >
              {t('pp.act.submit')}
            </button>
          </>
        )}
        {(inApproval || p.status === ProposalStatusValue.approved) && can('Fin.PaymentProposal.Create') && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => {
              const reason = window.prompt(t('pp.withdrawReason'));
              if (reason !== null && reason.trim() !== '')
                void run(
                  async () =>
                    unwrap(
                      await api.POST('/api/finance/payment-proposals/{id}/withdraw', {
                        params: { path: { id: p.id } },
                        body: { id: p.id, reason: reason.trim(), rowVersion: p.rowVersion },
                      }),
                    ),
                  'pp.withdrawn',
                );
            }}
          >
            {t('pp.act.withdraw')}
          </button>
        )}
        {p.status === ProposalStatusValue.approved && can('Fin.PaymentProposal.GenerateOrders') && (
          <button
            type="button"
            className="btn primary"
            onClick={() =>
              void run(async () => {
                const result = unwrap(await api.POST('/api/finance/payment-proposals/{id}/generate', { params: { path: { id: p.id } } }));
                setSkipped(result.skipped);
              }, 'pp.generated')
            }
          >
            {t('pp.act.generate')}
          </button>
        )}
      </div>
    </div>
  );
}

function GroupRows({
  group,
  selectable,
  isDraft,
  unchecked,
  amounts,
  onToggle,
  onAmount,
}: {
  readonly group: ReturnType<typeof groupByPartner>[number];
  readonly selectable: boolean;
  readonly isDraft: boolean;
  readonly unchecked: ReadonlySet<number>;
  readonly amounts: Readonly<Record<number, string>>;
  readonly onToggle: (id: number) => void;
  readonly onAmount: (id: number, value: string) => void;
}) {
  return (
    <>
      <tr className="group-row">
        <th scope="rowgroup" colSpan={selectable ? 5 : 4}>
          {group.partnerName}
        </th>
      </tr>
      {group.lines.map((l) => {
        const off = unchecked.has(l.id) || l.lineStatus === LineStatusValue.rejected || l.lineStatus === LineStatusValue.skipped;
        return (
          <tr key={l.id} className={off ? 'muted' : undefined}>
            {selectable && (
              <td>
                <input type="checkbox" checked={!unchecked.has(l.id)} aria-label={t('pp.col.include')} onChange={() => onToggle(l.id)} />
              </td>
            )}
            <td>
              <div className="strong">{l.documentNo}</div>
              {l.warnings.map((w) => (
                <span key={w} className="pill warn">
                  {w}
                </span>
              ))}
              {l.rejectReason !== null && <div className="muted small">{l.rejectReason}</div>}
              {l.paymentOrderNumber !== null && <div className="muted small">{t('pp.order', { number: l.paymentOrderNumber })}</div>}
            </td>
            <td>{isoToRo(l.dueDate)}</td>
            <td>{l.treasuryAccountCode}</td>
            <td className="num">
              {isDraft && !off ? (
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  aria-label={t('pp.col.amount')}
                  value={amounts[l.id] ?? l.proposedAmount}
                  onChange={(e) => onAmount(l.id, e.target.value)}
                />
              ) : (
                <b>
                  {formatAmount(l.proposedAmount)} {l.currencyCode === 'RON' ? '' : l.currencyCode}
                </b>
              )}
            </td>
          </tr>
        );
      })}
    </>
  );
}
