import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { quantityText } from '../format/money';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import {
  IN_USE_DOCUMENT_TYPE,
  IN_USE_OPENING_BEHAVIOR,
  inUseApi,
  inUseErrors,
  inUseKeys,
  OPENING_CSV_HEADER,
  OPENING_MISMATCH,
  pendingLines,
  splitLine,
  useInUseIssue,
  useInUseIssues,
  useInUseItems,
  useInUseOpeningCheck,
  type InUseDraft,
  type InUseIssue,
  type InUseLineDraft,
} from './inUseApi';
import { operationPill, operationStatusKey } from './transfersApi';

type Lookups = NonNullable<ReturnType<typeof useDocumentLookups>['data']>;
const idOf = (value: string) => (value === '' ? null : Number(value));
const PERMISSION = 'FixedAssets.InUse.Issue';
const FILTERS: readonly { readonly key: string; readonly status?: number; readonly pending?: boolean; readonly label: TextKey }[] = [
  { key: 'all', label: 'fa.asset.scope.all' },
  { key: 'pending', pending: true, label: 'fa.inuse.pending' },
  { key: 'draft', status: 1, label: 'fa.op.status.1' },
  { key: 'valid', status: 3, label: 'fa.op.status.3' },
];

/**
 * Mijloace fixe › Dare în folosință (m6-02, pasul M6.1): darea din bonul de consum (OBF-BC, cu nota 8035) se completează cu primitorii, preluarea
 * inițială (OBF-INI, fără notă) se introduce manual. „De dat în folosință” = ciornele cu linii fără persoană și fără locație.
 */
export function InUseIssuesPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const importing = params.get('import') === '1';
  const [filter, setFilter] = useState('all');
  const current = FILTERS.find((f) => f.key === filter) ?? FILTERS[0];
  const list = useInUseIssues(current?.status, current?.pending ?? false);
  const lookups = useDocumentLookups();
  const user = useCurrentUser();
  const canIssue = (user.data?.permissions ?? []).includes(PERMISSION);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faInUseIssues')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faInUseIssues')}</h1>
          <div className="sub2">{t('fa.inuse.issueSubtitle')}</div>
        </div>
        {canIssue && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => setParams({ import: '1' })}>
              {t('fa.inuse.importOpening')}
            </button>
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.inuse.newOpening')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faInUseIssues')}>
          <div className="chips-row">
            {FILTERS.map((f) => (
              <button
                key={f.key}
                type="button"
                className={filter === f.key ? 'chip on' : 'chip'}
                aria-pressed={filter === f.key}
                onClick={() => setFilter(f.key)}
              >
                {t(f.label)}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.inuse.noIssues')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((x) => {
                  const isCurrent = x.id === selected;
                  return (
                    <tr key={x.id} className={isCurrent ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={isCurrent ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(x.id) });
                          }}
                        >
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {dateText(x.documentDate)} · {t('fa.inuse.lineCount', { count: x.lineCount })} · {money(x.amount)}
                          {x.sourceNumber == null ? '' : ` · ${x.sourceNumber}`}
                          {x.status === 1 && x.pendingCount > 0 ? ` · ${t('fa.inuse.pendingCount', { count: x.pendingCount })}` : ''}
                        </div>
                      </td>
                      <td>
                        <span className={operationPill(x.status)}>{t(operationStatusKey(x.status))}</span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {lookups.data === undefined ? (
            lookups.isError ? (
              <LoadError message={t('app.loadError')} onRetry={() => void lookups.refetch()} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : importing && canIssue ? (
            <OpeningImport lookups={lookups.data} onImported={(id) => setParams({ id: String(id) })} />
          ) : creating && canIssue ? (
            <InUseForm key="new" lookups={lookups.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <InUsePanel key={selected} id={selected} lookups={lookups.data} canIssue={canIssue} />
          )}
        </section>
      </div>
    </div>
  );
}

function InUsePanel({ id, lookups, canIssue }: { readonly id: number; readonly lookups: Lookups; readonly canIssue: boolean }) {
  const doc = useInUseIssue(id);
  if (doc.data === undefined) {
    return doc.isError ? (
      <LoadError message={doc.error.message} onRetry={() => void doc.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = doc.data;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {dateText(data.documentDate)}
            {data.sourceNumber == null ? '' : ` · ${t('fa.inuse.source', { number: data.sourceNumber })}`} · {money(data.amount)}
          </div>
          <div className="muted small">{t(data.postsOffBalance ? 'fa.inuse.postsOffBalance' : 'fa.inuse.noPosting')}</div>
        </div>
      </div>
      {data.status === 1 ? (
        <InUseForm key={data.rowVersion} document={data} lookups={lookups} canSave={canIssue} onSaved={() => undefined} />
      ) : (
        <InUseLines document={data} />
      )}
      <InUseActions document={data} canIssue={canIssue} />
    </div>
  );
}

function InUseLines({ document }: { readonly document: InUseIssue }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">#</th>
          <th scope="col">{t('fa.inuse.col.item')}</th>
          <th scope="col" className="num">
            {t('fa.inuse.col.quantity')}
          </th>
          <th scope="col" className="num">
            {t('fa.inuse.col.value')}
          </th>
          <th scope="col">{t('fa.inuse.person')}</th>
          <th scope="col">{t('fa.inuse.location')}</th>
          <th scope="col">{t('fa.inuse.col.number')}</th>
        </tr>
      </thead>
      <tbody>
        {document.lines.map((l) => {
          const numbers = document.records.filter((r) => r.issueLineId === l.id && r.individualNumber != null).map((r) => r.individualNumber);
          return (
            <tr key={l.id}>
              <td>{l.lineNumber}</td>
              <td>
                <span className="mono">{l.itemCode}</span> {l.itemName}
              </td>
              <td className="num">
                {quantityText(l.quantity)} {l.uomCode}
              </td>
              <td className="num">{money(l.amount)}</td>
              <td>{l.employeeName ?? '—'}</td>
              <td>
                {l.locationName ?? '—'}
                {l.costCenterName == null ? '' : ` · ${l.costCenterName}`}
              </td>
              <td className="mono">{numbers.length === 0 ? '—' : numbers.join(', ')}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

const draftOf = (document: InUseIssue | undefined): InUseDraft => ({
  date: document?.documentDate ?? todayIso(),
  notes: document?.notes ?? '',
  lines: (document?.lines ?? []).map((l) => ({
    lineNumber: l.lineNumber,
    sourceLineId: l.sourceLineId,
    itemId: l.itemId,
    itemLabel: `${l.itemCode} · ${l.itemName}`,
    quantity: l.quantity,
    unitValue: l.unitValue,
    employeeId: l.employeeId,
    locationId: l.locationId,
    costCenterId: l.costCenterId,
    placedOn: l.placedOn ?? null,
  })),
});

/** Ciorna: la OBF-BC articolele și valorile sunt ale bonului (se completează primitorii, o linie se poate împărți); la OBF-INI totul e manual. */
function InUseForm({
  document,
  lookups,
  canSave,
  onSaved,
}: {
  readonly document?: InUseIssue;
  readonly lookups: Lookups;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => lookups.transactions.find((x) => x.documentType === IN_USE_DOCUMENT_TYPE && x.behavior === IN_USE_OPENING_BEHAVIOR),
    [lookups],
  );
  const costCenters = useMemo(() => lookups.dimensions.filter((d) => d.dimensionType === 'COST_CENTER'), [lookups]);
  const baseline = useMemo(() => draftOf(document), [document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const items = useInUseItems(search);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const fromStock = document?.sourceStockIssueId != null;
  const errors = inUseErrors(draft);
  const pending = pendingLines(draft.lines);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (lineNumber: number, patch: Partial<InUseLineDraft>) =>
    setDraft({ ...draft, lines: draft.lines.map((l) => (l.lineNumber === lineNumber ? { ...l, ...patch } : l)) });

  const addItem = (itemId: number) => {
    const item = items.data?.find((i) => i.id === itemId);
    if (item === undefined) return;
    const next = draft.lines.length === 0 ? 1 : Math.max(...draft.lines.map((l) => l.lineNumber)) + 1;
    setDraft({
      ...draft,
      lines: [
        ...draft.lines,
        {
          lineNumber: next,
          sourceLineId: null,
          itemId: item.id,
          itemLabel: `${item.code} · ${item.name}`,
          quantity: '1',
          unitValue: '0',
          employeeId: null,
          locationId: null,
          costCenterId: null,
        },
      ],
    });
    setSearch('');
  };

  const save = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = document === undefined ? await inUseApi.create(transaction?.id ?? 0, draft) : await inUseApi.save(document.id, draft, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.mvm.date')}
            <DateInput
              value={draft.date}
              required
              disabled={fromStock}
              onChange={(value) => setDraft({ ...draft, date: value })}
              aria-label={t('fa.mvm.date')}
            />
          </label>
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.est.lines')}</legend>
        {canSave && !fromStock && (
          <div className="cols3">
            <label className="stacked">
              {t('fa.inuse.findItem')}
              <input className="cell-input" value={search} maxLength={100} onChange={(e) => setSearch(e.target.value)} />
            </label>
            <label className="stacked">
              {t('fa.inuse.col.item')}
              <select className="cell-input" value="" onChange={(e) => addItem(Number(e.target.value))}>
                <option value="">{t('fa.inuse.addItem')}</option>
                {(items.data ?? []).map((i) => (
                  <option key={i.id} value={i.id}>{`${i.code} · ${i.name} (${i.uomCode})`}</option>
                ))}
              </select>
            </label>
          </div>
        )}
        {draft.lines.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.lines.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.inuse.col.item')}</th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.quantity')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.unitValue')}
                </th>
                <th scope="col">{t('fa.inuse.person')}</th>
                <th scope="col">{t('fa.inuse.location')}</th>
                <th scope="col">{t('fa.inuse.costCenter')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {draft.lines.map((l) => (
                <tr key={l.lineNumber}>
                  <td>{l.itemLabel}</td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.quantity}
                      aria-label={t('fa.inuse.col.quantity')}
                      onChange={(e) => setLine(l.lineNumber, { quantity: e.target.value })}
                    />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.unitValue}
                      disabled={fromStock}
                      aria-label={t('fa.inuse.col.unitValue')}
                      onChange={(e) => setLine(l.lineNumber, { unitValue: e.target.value })}
                    />
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.employeeId ?? ''}
                      aria-label={t('fa.inuse.person')}
                      onChange={(e) => setLine(l.lineNumber, { employeeId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {lookups.employees.map((e) => (
                        <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.locationId ?? ''}
                      aria-label={t('fa.inuse.location')}
                      onChange={(e) => setLine(l.lineNumber, { locationId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {lookups.locations.map((x) => (
                        <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.costCenterId ?? ''}
                      aria-label={t('fa.inuse.costCenter')}
                      onChange={(e) => setLine(l.lineNumber, { costCenterId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {costCenters.map((d) => (
                        <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    {fromStock ? (
                      <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, lines: splitLine(draft.lines, l.lineNumber) })}>
                        {t('fa.inuse.split')}
                      </button>
                    ) : (
                      <button
                        type="button"
                        className="btn ghost"
                        onClick={() => setDraft({ ...draft, lines: draft.lines.filter((x) => x.lineNumber !== l.lineNumber) })}
                      >
                        {t('fa.bmf.remove')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {pending > 0 && <p className="muted small">{t('fa.inuse.pendingHint', { count: pending })}</p>}
        <p className="muted small">{t(fromStock ? 'fa.inuse.stockHint' : 'fa.inuse.openingHint')}</p>
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.inuse.noTransaction')}
            </p>
          )}
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={!dirty || busy || errors.length > 0 || (transaction === undefined && document === undefined)}
              onClick={() => void save()}
            >
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function InUseActions({ document, canIssue }: { readonly document: InUseIssue; readonly canIssue: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
      notify(t(done));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const opening = document.behavior === IN_USE_OPENING_BEHAVIOR && document.status === 1;
  const check = useInUseOpeningCheck(document.documentDate, document.id, opening && canIssue);
  // Preluarea nepotrivită cu soldul 8035 (65790) se validează numai cu motivul diferenței, cerut la confirmare.
  const validate = async () => {
    setBusy(true);
    setError(undefined);
    try {
      try {
        await inUseApi.validate(document.id, document.rowVersion);
      } catch (e) {
        if (!(e instanceof ApiError) || e.code !== OPENING_MISMATCH) throw e;
        const reason = window.prompt(`${e.message}\n\n${t('fa.inuse.openingReason')}`);
        if (reason == null || reason.trim() === '') return;
        await inUseApi.validate(document.id, document.rowVersion, reason.trim());
      }
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
      notify(t('fa.doc.validated'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  if (document.status !== 1 || !canIssue) {
    return null;
  }
  return (
    <>
      {opening && check.data !== undefined && (
        <p className={check.data.balanced ? 'muted small' : 'field-error'} role="status">
          {t('fa.inuse.openingCheck', { register: money(check.data.register), ledger: money(check.data.ledger), difference: money(check.data.difference) })}
          {check.data.employees != null &&
            check.data.employees.length > 0 &&
            ` ${t('fa.inuse.openingCheckPersons', { count: String(check.data.employees.length) })}`}
        </p>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        {document.sourceStockIssueId == null && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => inUseApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        <button type="button" className="btn primary" disabled={busy || pendingLines(document.lines) > 0} onClick={() => void validate()}>
          {t('fa.doc.validate')}
        </button>
      </div>
    </>
  );
}

/** Importul CSV al preluării inițiale (pasul M6.4): un rând pe poziție; cu erori nu se creează ciorna, se arată rândurile greșite. */
function OpeningImport({ lookups, onImported }: { readonly lookups: Lookups; readonly onImported: (id: number) => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => lookups.transactions.find((x) => x.documentType === IN_USE_DOCUMENT_TYPE && x.behavior === IN_USE_OPENING_BEHAVIOR),
    [lookups],
  );
  const [date, setDate] = useState(todayIso());
  const [file, setFile] = useState<File | undefined>();
  const [errors, setErrors] = useState<readonly string[]>([]);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (transaction === undefined || file === undefined) return;
    setBusy(true);
    setError(undefined);
    try {
      const result = await inUseApi.importOpening(transaction.id, date, file);
      setErrors(result.errors);
      if (result.id != null) {
        await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
        notify(t('fa.inuse.imported', { rows: result.rows, value: money(result.total) }));
        onImported(result.id);
      }
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="company-panel">
      <h2>{t('fa.inuse.importOpening')}</h2>
      <p className="muted small">{t('fa.inuse.importHint')}</p>
      <p className="mono small">{OPENING_CSV_HEADER}</p>
      {transaction === undefined && (
        <p className="field-error" role="alert">
          {t('fa.inuse.noTransaction')}
        </p>
      )}
      <div className="cols3">
        <label className="stacked">
          {t('fa.mvm.date')}
          <DateInput value={date} required onChange={setDate} aria-label={t('fa.mvm.date')} />
        </label>
        <label className="stacked">
          {t('fa.inuse.importFile')}
          <input type="file" accept=".csv,text/csv" onChange={(e) => setFile(e.target.files?.[0])} />
        </label>
      </div>
      {errors.length > 0 && (
        <ul className="field-error" role="alert">
          {errors.map((x) => (
            <li key={x}>{x}</li>
          ))}
        </ul>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || transaction === undefined || file === undefined || date === ''}
          onClick={() => void submit()}
        >
          {t('fa.inuse.importRun')}
        </button>
      </div>
    </div>
  );
}
