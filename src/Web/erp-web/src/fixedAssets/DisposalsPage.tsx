import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { formatDate, todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import {
  bookOf, DISPOSAL_DOCUMENT_TYPE, disposalApi, disposalErrors, disposalKeys, needsApproval, SCRAP_BEHAVIOR, useDisposal, useDisposals, type Disposal,
  type DisposalDraft, type DisposalMemberDraft,
} from './disposalsApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const kindKey = (kind: string) => `fa.imf.kind.${kind}` as TextKey;
const CREATE = 'FixedAssets.Disposal.Create';
const APPROVE = 'FixedAssets.Disposal.Approve';
const VALIDATE = 'FixedAssets.Disposal.Validate';
const REVERSE = 'FixedAssets.Disposal.Reverse';

/**
 * Mijloace fixe › Ieșiri (m5-03, pasul M5.1): casarea cu comisia și aprobarea șefului administrativ; la validare ieșirea scrie cota lunii, scoate fișele
 * din evidență (starea „Ieșită”) și dă nota „6811 = 28xx”, „28xx = 21x”, „6583 = 21x”, „105 = 1175”. Vânzarea pornește din factură (M5.3).
 */
export function DisposalsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useDisposals(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes(CREATE);

  return (
    <div className="page wide">
      <div className="crumb">{t('module.FixedAssets')} › {t('menu.faDisposals')}</div>
      <div className="head">
        <div>
          <h1>{t('menu.faDisposals')}</h1>
          <div className="sub2">{t('fa.imf.subtitle')}</div>
        </div>
        {canCreate && <div className="actions"><button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>{t('fa.imf.newScrap')}</button></div>}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faDisposals')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.imf.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col" className="num">{t('fa.imf.net')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((x) => {
                  const current = x.id === selected;
                  return (
                    <tr key={x.id} className={current ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button type="button" className="row-link" aria-current={current ? 'true' : undefined} onClick={(e) => {
                          e.stopPropagation();
                          setParams({ id: String(x.id) });
                        }}>
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {t(kindKey(x.disposalKind))} · {dateText(x.documentDate)} · {t('fa.pif.assets', { count: x.assetCount })}
                          {x.reasonName == null ? '' : ` · ${x.reasonName}`}
                          {x.status === 1 && needsApproval(x.disposalKind) ? ` · ${t(x.approvedAt == null ? 'fa.imf.unapproved' : 'fa.imf.approved')}` : ''}
                        </div>
                      </td>
                      <td className="num">{money(x.netValue)}</td>
                      <td><span className={operationPill(x.status)}>{t(operationStatusKey(x.status))}</span></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {options.data === undefined
            ? (options.isError ? <LoadError message={t('app.loadError')} onRetry={options.refetch} /> : <p className="muted" role="status">{t('app.loading')}</p>)
            : creating && canCreate
              ? <DisposalForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
              : selected === undefined
                ? <p className="muted empty-detail">{t('fa.mvm.select')}</p>
                : <DisposalPanel key={selected} id={selected} options={options.data} permissions={permissions} />}
        </section>
      </div>
    </div>
  );
}

function DisposalPanel({ id, options, permissions }: {
  readonly id: number;
  readonly options: DocumentOptions;
  readonly permissions: readonly string[];
}) {
  const doc = useDisposal(id);
  if (doc.data === undefined) {
    return doc.isError ? <LoadError message={doc.error.message} onRetry={() => void doc.refetch()} /> : <p className="muted" role="status">{t('app.loading')}</p>;
  }
  const data = doc.data;
  const canSave = permissions.includes(CREATE) && data.disposalKind === 'SCRAP';
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>{data.transactionCode} {data.number ?? t('fa.doc.draftNumber')} <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span></h2>
          <div className="muted">
            {t(kindKey(data.disposalKind))} · {dateText(data.documentDate)}{data.reasonName == null ? '' : ` · ${data.reasonName}`}
            {data.partnerName == null ? '' : ` · ${data.partnerName}`}
          </div>
          {needsApproval(data.disposalKind) && (
            <div className="muted small">
              {data.approvedAt == null
                ? t('fa.imf.unapproved')
                : t('fa.imf.approvedBy', { name: data.approvedByName ?? '—', date: formatDate(new Date(data.approvedAt)) })}
            </div>
          )}
          {data.reversalReason != null && <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>}
        </div>
      </div>
      <DisposalValues document={data} />
      {data.status === 1
        ? <DisposalForm key={data.rowVersion} document={data} options={options} canSave={canSave} onSaved={() => undefined} />
        : <Committee document={data} />}
      <DisposalActions document={data} permissions={permissions} />
    </div>
  );
}

/** Valorile la ieșire pe fișă: brutul, amortizarea cumulată (din care cota lunii ieșirii), deprecierea, valoarea netă BOOK și TAX. */
function DisposalValues({ document }: { readonly document: Disposal }) {
  if (document.books.length === 0) {
    return null;
  }
  const net = document.books.filter((b) => b.bookCode === 'BOOK').reduce((sum, b) => sum + b.netValue, 0);
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.asset.col.asset')}</th>
            <th scope="col" className="num">{t('fa.mvm.gross')}</th>
            <th scope="col" className="num">{t('fa.imf.accumulated')}</th>
            <th scope="col" className="num">{t('fa.imf.exitRate')}</th>
            <th scope="col" className="num">{t('fa.imf.impairment')}</th>
            <th scope="col" className="num">{t('fa.imf.netBook')}</th>
            <th scope="col" className="num">{t('fa.imf.netTax')}</th>
          </tr>
        </thead>
        <tbody>
          {document.lines.map((l) => {
            const book = bookOf(document.books, l.id, 'BOOK');
            const tax = bookOf(document.books, l.id, 'TAX');
            return (
              <tr key={l.id}>
                <td>
                  <Link to={`/mijloace-fixe/fise?id=${String(l.assetId)}`}><span className="mono">{l.inventoryNumber}</span> {l.assetName}</Link>
                  {l.parentInventoryNumber != null && <div className="muted small">{t('fa.imf.componentOf', { number: l.parentInventoryNumber })}</div>}
                </td>
                <td className="num">{money(book?.grossValue)}</td>
                <td className="num">{money(book?.accumulatedDepreciation)}</td>
                <td className="num">{money(book?.exitDepreciation)}</td>
                <td className="num">{money(book?.impairment)}</td>
                <td className="num">{money(book?.netValue)}</td>
                <td className="num">{money(tax?.netValue)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="muted small">{t(document.status === 1 ? 'fa.imf.estimateHint' : 'fa.imf.postedHint', { net: money(net) })}</p>
    </>
  );
}

function Committee({ document }: { readonly document: Disposal }) {
  if (document.members.length === 0) {
    return null;
  }
  return (
    <p className="muted small">
      {t('fa.pif.committee')}: {document.members.map((m) => `${m.employeeName}${m.isChairman ? ` (${t('fa.pif.chairman')})` : ''}`).join(', ')}
    </p>
  );
}

const draftOf = (document: Disposal | undefined): DisposalDraft => ({
  transactionTypeId: document?.transactionTypeId ?? null, date: document?.documentDate ?? todayIso(), reasonId: document?.reasonId ?? null,
  notes: document?.notes ?? '',
  assets: (document?.lines ?? []).filter((l) => l.parentLineId == null)
    .map((l) => ({ id: l.assetId, inventoryNumber: l.inventoryNumber, name: l.assetName })),
  members: (document?.members ?? []).map((m) => ({ employeeId: m.employeeId, isChairman: m.isChairman, role: m.role ?? '' })),
});

/** Ciorna casării: data, motivul, fișele (componentele active se adaugă la salvare) și comisia. */
function DisposalForm({ document, options, canSave, onSaved }: {
  readonly document?: Disposal;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(() => options.lookups.transactions.find((x) => x.documentType === DISPOSAL_DOCUMENT_TYPE && x.behavior === SCRAP_BEHAVIOR),
    [options]);
  const reasons = useMemo(() => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === 4 && (r.isActive || r.id === document?.reasonId)),
    [options, document]);
  const baseline = useMemo(() => draftOf(document), [document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const errors = disposalErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);

  const guarded = async (work: () => Promise<void>) => {
    setError(undefined);
    setBusy(true);
    try {
      await work();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const addAsset = () => guarded(async () => {
    const page = await transferApi.findAsset(search.trim());
    const exact = page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
    if (exact === undefined) {
      setError(t('fa.bmf.assetNotFound'));
      return;
    }
    if (!draft.assets.some((a) => a.id === exact.id)) {
      setDraft({ ...draft, assets: [...draft.assets, { id: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name }] });
    }
    setSearch('');
  });

  const setMember = (index: number, patch: Partial<DisposalMemberDraft>) =>
    setDraft({ ...draft, members: draft.members.map((m, i) => (i === index ? { ...m, ...patch } : patch.isChairman === true ? { ...m, isChairman: false } : m)) });

  const save = () => guarded(async () => {
    const saved = document === undefined
      ? await disposalApi.create({ ...draft, transactionTypeId: transaction?.id ?? null })
      : await disposalApi.save(document.id, draft, document.rowVersion);
    markClean();
    await queryClient.invalidateQueries({ queryKey: disposalKeys.all });
    notify(t('fa.doc.saved'));
    onSaved(saved.id);
  });

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">{t('fa.imf.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.imf.date')} />
          </label>
          <label className="stacked">{t('fa.mvm.reason')}
            <select className="cell-input" value={draft.reasonId ?? ''} onChange={(e) => setDraft({ ...draft, reasonId: idOf(e.target.value) })}>
              <option value="">—</option>
              {reasons.map((r) => <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>)}
            </select>
          </label>
        </div>
        <label className="stacked">{t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.est.lines')}</legend>
        {canSave && (
          <div className="cols3">
            <label className="stacked">{t('fa.bmf.byNumber')}
              <input className="cell-input mono" value={search} maxLength={30} onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => { if (e.key === 'Enter' && search.trim() !== '') { e.preventDefault(); void addAsset(); } }} />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addAsset()}>{t('fa.bmf.addAsset')}</button>
            </div>
          </div>
        )}
        {draft.assets.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.assets.length > 0 && (
          <table className="simple">
            <tbody>
              {draft.assets.map((a) => (
                <tr key={a.id}>
                  <td><span className="mono">{a.inventoryNumber}</span> {a.name}</td>
                  <td>
                    <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, assets: draft.assets.filter((x) => x.id !== a.id) })}>
                      {t('fa.bmf.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('fa.imf.linesHint')}</p>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.pif.committee')}</legend>
        {draft.members.length === 0 && <p className="muted small">{t('fa.pif.noMembers')}</p>}
        {draft.members.map((m, i) => (
          <div key={i} className="cols3">
            <label className="stacked">{t('fa.pif.member')}
              <select className="cell-input" value={m.employeeId ?? ''} onChange={(e) => setMember(i, { employeeId: e.target.value === '' ? null : Number(e.target.value) })}>
                <option value="">{t('common.select')}</option>
                {options.lookups.employees.map((e) => <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>)}
              </select>
            </label>
            <label className="stacked">{t('fa.pif.role')}
              <input className="cell-input" value={m.role} maxLength={100} onChange={(e) => setMember(i, { role: e.target.value })} />
            </label>
            <div className="stacked">
              <label className="check inline">
                <input type="radio" name="fa-imf-chairman" checked={m.isChairman} onChange={() => setMember(i, { isChairman: true })} />{t('fa.pif.chairman')}
              </label>
              <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, members: draft.members.filter((_, j) => j !== i) })}>
                {t('fa.pif.removeMember')}
              </button>
            </div>
          </div>
        ))}
        {canSave && (
          <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, members: [...draft.members, { employeeId: null, isChairman: draft.members.length === 0, role: '' }] })}>
            {t('fa.pif.addMember')}
          </button>
        )}
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && <p className="field-error" role="alert">{t('fa.imf.noTransaction')}</p>}
          {errors.map((key) => <p key={key} className="field-error" role="alert">{t(key)}</p>)}
          {document?.approvedAt != null && dirty && <p className="muted small">{t('fa.imf.saveResetsApproval')}</p>}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={!dirty || busy || errors.length > 0 || (transaction === undefined && document === undefined)}
              onClick={() => void save()}>{t('common.save')}</button>
          </div>
        </>
      )}
    </>
  );
}

function DisposalActions({ document, permissions }: { readonly document: Disposal; readonly permissions: readonly string[] }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: ['fixed-assets'] });
      notify(t(done));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const draft = document.status === 1;
  const manual = document.disposalKind === 'SCRAP';
  return (
    <>
      <ErrorBanner message={error} />
      {document.status === 3 && <p className="muted small">{t('fa.imf.done')}</p>}
      <div className="actions">
        {draft && manual && permissions.includes(CREATE) && (
          <button type="button" className="btn ghost" disabled={busy} onClick={() => {
            if (window.confirm(t('fa.doc.cancelConfirm'))) {
              void run(() => disposalApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
            }
          }}>{t('fa.doc.cancelDraft')}</button>
        )}
        {draft && needsApproval(document.disposalKind) && permissions.includes(APPROVE) && (
          <button type="button" className="btn ghost" disabled={busy}
            onClick={() => void run(() => disposalApi.approve(document.id, document.approvedAt == null, document.rowVersion),
              document.approvedAt == null ? 'fa.imf.approvedDone' : 'fa.imf.retractedDone')}>
            {t(document.approvedAt == null ? 'fa.imf.approve' : 'fa.imf.retract')}
          </button>
        )}
        {draft && manual && permissions.includes(VALIDATE) && (
          <button type="button" className="btn primary" disabled={busy} onClick={() => void run(() => disposalApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}>
            {t('fa.doc.validate')}
          </button>
        )}
        {document.status === 3 && manual && permissions.includes(REVERSE) && (
          <ReversePanel busy={busy} onReverse={(reason, date) => void run(() => disposalApi.reverse(document.id, document.rowVersion, reason, date), 'fa.doc.reversed')} />
        )}
      </div>
    </>
  );
}
