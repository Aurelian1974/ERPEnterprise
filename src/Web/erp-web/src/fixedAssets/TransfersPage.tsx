import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { PdfButton } from './PdfButton';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { RunningCountWarning } from './RunningCountWarning';
import {
  addCandidates,
  applyPlaceToAll,
  OPERATION_STATUSES,
  operationPill,
  operationStatusKey,
  scannedLine,
  TRANSFER_DOCUMENT_TYPE,
  transferApi,
  transferErrors,
  transferKeys,
  useTransfer,
  useTransfers,
  type Transfer,
  type TransferCandidate,
  type TransferDraft,
  type TransferLineDraft,
} from './transfersApi';

const idOf = (value: string) => (value === '' ? null : Number(value));

/** Locul ca text: locatia · responsabilul · centrul de cost · gestiunea. */
function placeText(
  options: DocumentOptions,
  p: {
    locationId?: number | null;
    responsibleEmployeeId?: number | null;
    costCenterId?: number | null;
    custodyId?: number | null;
  },
) {
  const location = options.lookups.locations.find((l) => l.id === p.locationId)?.name;
  const person = options.lookups.employees.find((e) => e.id === p.responsibleEmployeeId)?.name;
  const center = options.lookups.dimensions.find((d) => d.id === p.costCenterId)?.code;
  const custody = options.reasons.find((r) => r.kind === 'CUSTODY' && r.id === p.custodyId)?.code;
  return [location, person, center, custody].filter((x) => x != null).join(' · ') || '—';
}

/** Mijloace fixe › Bonuri de mișcare (m4-01): lista (cu bunurile neconfirmate), bonul nou sau ales, validarea, primirea prin scanare, stornarea. */
export function TransfersPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const [unconfirmed, setUnconfirmed] = useState(() => params.get('neconfirmate') === '1');
  const list = useTransfers(status, unconfirmed);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.Transfer.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faTransfers')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faTransfers')}</h1>
          <div className="sub2">{t('fa.bmf.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.bmf.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faTransfers')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button
                key={s ?? 0}
                type="button"
                className={!unconfirmed && status === s ? 'chip on' : 'chip'}
                aria-pressed={!unconfirmed && status === s}
                onClick={() => {
                  setUnconfirmed(false);
                  setStatus(s);
                }}
              >
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
            <button
              type="button"
              className={unconfirmed ? 'chip on' : 'chip'}
              aria-pressed={unconfirmed}
              onClick={() => {
                setUnconfirmed(true);
                setStatus(undefined);
              }}
            >
              {t('fa.bmf.unconfirmed')}
            </button>
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.bmf.empty')}</p>}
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
                  const current = x.id === selected;
                  return (
                    <tr key={x.id} className={current ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={current ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(x.id) });
                          }}
                        >
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {dateText(x.documentDate)} · {t('fa.pif.assets', { count: x.assetCount })}
                          {x.toEmployeeName == null ? '' : ` · ${x.toEmployeeName}`}
                          {x.reasonName == null ? '' : ` · ${x.reasonName}`}
                          {x.pendingReceiptCount > 0 ? ` · ${t('fa.bmf.pending', { count: x.pendingReceiptCount })}` : ''}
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
          {options.data === undefined ? (
            options.isError ? (
              <LoadError message={t('app.loadError')} onRetry={options.refetch} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : creating && canCreate ? (
            <TransferForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.bmf.select')}</p>
          ) : (
            <TransferPanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function TransferPanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
  const bmf = useTransfer(id);
  if (bmf.data === undefined) {
    return bmf.isError ? (
      <LoadError message={bmf.error.message} onRetry={() => void bmf.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = bmf.data;
  const canCreate = permissions.includes('FixedAssets.Transfer.Create');
  const canValidate = permissions.includes('FixedAssets.Transfer.Validate');
  const canReceive = permissions.includes('FixedAssets.Transfer.ConfirmReceipt');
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
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
            {data.requiresReceipt ? ` · ${t('fa.bmf.receiptRequired')}` : ''}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {data.status === 1 ? (
        <TransferForm key={data.rowVersion} transfer={data} options={options} canSave={canCreate} onSaved={() => undefined} />
      ) : (
        <TransferLines transfer={data} options={options} />
      )}
      <p className="muted small">{t('fa.bmf.noteHint')}</p>
      <TransferActions transfer={data} canCreate={canCreate} canValidate={canValidate} canReceive={canReceive} />
    </div>
  );
}

/** Liniile bonului validat: locul vechi → locul nou si primirea. */
function TransferLines({ transfer, options }: { readonly transfer: Transfer; readonly options: DocumentOptions }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col">{t('fa.bmf.from')}</th>
          <th scope="col">{t('fa.bmf.to')}</th>
          {transfer.requiresReceipt && <th scope="col">{t('fa.bmf.receipt')}</th>}
        </tr>
      </thead>
      <tbody>
        {transfer.lines.map((l) => (
          <tr key={l.id}>
            <td>
              <Link to={`/mijloace-fixe/fise?id=${l.assetId}`}>
                <span className="mono">{l.inventoryNumber ?? '—'}</span> {l.assetName}
              </Link>
            </td>
            <td className="small">
              {placeText(options, {
                locationId: l.fromLocationId,
                responsibleEmployeeId: l.fromResponsibleEmployeeId,
                costCenterId: l.fromCostCenterId,
                custodyId: l.fromCustodyId,
              })}
            </td>
            <td className="small">{placeText(options, l)}</td>
            {transfer.requiresReceipt && (
              <td className="small">{l.receivedAt == null ? t('fa.bmf.notReceived') : t('fa.bmf.received', { date: dateText(l.receivedAt.slice(0, 10)) })}</td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function TransferForm({
  transfer,
  options,
  canSave,
  onSaved,
}: {
  readonly transfer?: Transfer;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transactions = useMemo(() => options.lookups.transactions.filter((x) => x.documentType === TRANSFER_DOCUMENT_TYPE), [options]);
  const reasons = useMemo(
    () => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === 7 && (r.isActive || r.id === transfer?.reasonId)),
    [options, transfer],
  );
  const costCenters = useMemo(() => options.lookups.dimensions.filter((d) => d.dimensionType === 'COST_CENTER'), [options]);
  const custodies = useMemo(() => options.reasons.filter((r) => r.kind === 'CUSTODY' && r.isActive), [options]);
  const describe = (c: TransferCandidate) => placeText(options, c);
  const baseline = useMemo<TransferDraft>(
    () =>
      transfer === undefined
        ? { transactionTypeId: transactions[0]?.id ?? null, date: todayIso(), reasonId: null, fromEmployeeId: null, toEmployeeId: null, notes: '', lines: [] }
        : {
            transactionTypeId: transfer.transactionTypeId,
            date: transfer.documentDate,
            reasonId: transfer.reasonId ?? null,
            fromEmployeeId: transfer.fromEmployeeId ?? null,
            toEmployeeId: transfer.toEmployeeId ?? null,
            notes: transfer.notes ?? '',
            lines: transfer.lines.map((l) => ({
              assetId: l.assetId,
              inventoryNumber: l.inventoryNumber ?? '',
              name: l.assetName,
              from: placeText(options, {
                locationId: l.fromLocationId,
                responsibleEmployeeId: l.fromResponsibleEmployeeId,
                costCenterId: l.fromCostCenterId,
                custodyId: l.fromCustodyId,
              }),
              locationId: l.locationId ?? null,
              responsibleEmployeeId: l.responsibleEmployeeId ?? null,
              costCenterId: l.costCenterId ?? null,
              departmentId: l.departmentId ?? null,
              custodyId: l.custodyId ?? null,
            })),
          },
    [transfer, transactions, options],
  );
  const [draft, setDraft] = useState(baseline);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const [search, setSearch] = useState('');
  const [byEmployee, setByEmployee] = useState<number | null>(null);
  const [byLocation, setByLocation] = useState<number | null>(null);
  const errors = transferErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (index: number, patch: Partial<TransferLineDraft>) =>
    setDraft({ ...draft, lines: draft.lines.map((l, i) => (i === index ? { ...l, ...patch } : l)) });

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

  const addByPlace = () =>
    guarded(async () => {
      const found = await transferApi.candidates(draft.date, byEmployee, byLocation);
      setDraft({ ...draft, lines: addCandidates(draft.lines, found, describe) });
    });

  const addBySearch = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(search.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      const place = (await transferApi.candidates(draft.date, null, null, exact.id))[0];
      setDraft({
        ...draft,
        lines: addCandidates(
          draft.lines,
          [
            place ?? {
              assetId: exact.id,
              inventoryNumber: exact.inventoryNumber,
              name: exact.name,
              locationId: null,
              responsibleEmployeeId: null,
              costCenterId: null,
              departmentId: null,
              validFrom: draft.date,
              custodyId: null,
            },
          ],
          describe,
        ),
      });
      setSearch('');
    });

  const save = () =>
    guarded(async () => {
      const saved = transfer === undefined ? await transferApi.create(draft) : await transferApi.save(transfer.id, draft, transfer.rowVersion);
      await queryClient.invalidateQueries({ queryKey: transferKeys.all });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    });

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.bmf.transaction')}
            <select
              className="cell-input"
              value={draft.transactionTypeId ?? ''}
              disabled={transfer !== undefined}
              onChange={(e) => setDraft({ ...draft, transactionTypeId: idOf(e.target.value) })}
            >
              <option value="">{t('common.select')}</option>
              {transactions.map((x) => (
                <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.bmf.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.bmf.date')} />
          </label>
          <label className="stacked">
            {t('fa.bmf.reason')}
            <select className="cell-input" value={draft.reasonId ?? ''} onChange={(e) => setDraft({ ...draft, reasonId: idOf(e.target.value) })}>
              <option value="">—</option>
              {reasons.map((r) => (
                <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.bmf.giver')}
            <select className="cell-input" value={draft.fromEmployeeId ?? ''} onChange={(e) => setDraft({ ...draft, fromEmployeeId: idOf(e.target.value) })}>
              <option value="">—</option>
              {options.lookups.employees.map((e) => (
                <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.bmf.receiver')}
            <select className="cell-input" value={draft.toEmployeeId ?? ''} onChange={(e) => setDraft({ ...draft, toEmployeeId: idOf(e.target.value) })}>
              <option value="">—</option>
              {options.lookups.employees.map((e) => (
                <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
              ))}
            </select>
          </label>
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      {canSave && (
        <fieldset>
          <legend>{t('fa.bmf.massSelection')}</legend>
          <div className="cols3">
            <label className="stacked">
              {t('fa.bmf.byEmployee')}
              <select
                className="cell-input"
                value={byEmployee ?? ''}
                onChange={(e) => {
                  setByEmployee(idOf(e.target.value));
                  setByLocation(null);
                }}
              >
                <option value="">—</option>
                {options.lookups.employees.map((e) => (
                  <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.bmf.byLocation')}
              <select
                className="cell-input"
                value={byLocation ?? ''}
                onChange={(e) => {
                  setByLocation(idOf(e.target.value));
                  setByEmployee(null);
                }}
              >
                <option value="">—</option>
                {options.lookups.locations.map((l) => (
                  <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
                ))}
              </select>
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || (byEmployee === null && byLocation === null)} onClick={() => void addByPlace()}>
                {t('fa.bmf.addSelection')}
              </button>
            </div>
            <label className="stacked">
              {t('fa.bmf.byNumber')}
              <input
                className="cell-input mono"
                value={search}
                maxLength={30}
                onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && search.trim() !== '') {
                    e.preventDefault();
                    void addBySearch();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addBySearch()}>
                {t('fa.bmf.addAsset')}
              </button>
            </div>
          </div>
        </fieldset>
      )}
      <fieldset disabled={!canSave}>
        <legend>{t('fa.bmf.lines')}</legend>
        {draft.lines.length === 0 && <p className="muted small">{t('fa.bmf.noLines')}</p>}
        {draft.lines.length > 1 && canSave && (
          <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, lines: applyPlaceToAll(draft.lines) })}>
            {t('fa.bmf.applyAll')}
          </button>
        )}
        {draft.lines.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.asset.col.asset')}</th>
                <th scope="col">{t('fa.bmf.from')}</th>
                <th scope="col">{t('fa.asset.location')}</th>
                <th scope="col">{t('fa.asset.responsible')}</th>
                <th scope="col">{t('fa.asset.costCenter')}</th>
                {custodies.length > 0 && <th scope="col">{t('fa.bmf.custody')}</th>}
                <th scope="col">
                  <span className="sr-only">{t('fa.bmf.remove')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {draft.lines.map((l, i) => (
                <tr key={l.assetId}>
                  <td>
                    <span className="mono">{l.inventoryNumber}</span> {l.name}
                  </td>
                  <td className="small">{l.from}</td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.locationId ?? ''}
                      aria-label={t('fa.asset.location')}
                      onChange={(e) => setLine(i, { locationId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {options.lookups.locations.map((x) => (
                        <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.responsibleEmployeeId ?? ''}
                      aria-label={t('fa.asset.responsible')}
                      onChange={(e) => setLine(i, { responsibleEmployeeId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {options.lookups.employees.map((x) => (
                        <option key={x.id} value={x.id}>
                          {x.name}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.costCenterId ?? ''}
                      aria-label={t('fa.asset.costCenter')}
                      onChange={(e) => setLine(i, { costCenterId: idOf(e.target.value) })}
                    >
                      <option value="">—</option>
                      {costCenters.map((x) => (
                        <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
                      ))}
                    </select>
                  </td>
                  {custodies.length > 0 && (
                    <td>
                      <select
                        className="cell-input"
                        value={l.custodyId ?? ''}
                        aria-label={t('fa.bmf.custody')}
                        onChange={(e) => setLine(i, { custodyId: idOf(e.target.value) })}
                      >
                        <option value="">—</option>
                        {custodies.map((x) => (
                          <option key={x.id} value={x.id ?? ''}>{`${x.code} · ${x.name}`}</option>
                        ))}
                      </select>
                    </td>
                  )}
                  <td>
                    <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, lines: draft.lines.filter((_, j) => j !== i) })}>
                      {t('fa.bmf.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </fieldset>
      {canSave && (
        <>
          <RunningCountWarning locationIds={[...draft.lines.map((l) => l.locationId), ...(transfer?.lines ?? []).map((l) => l.fromLocationId)]} />
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={!dirty || busy || errors.length > 0} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function TransferActions({
  transfer,
  canCreate,
  canValidate,
  canReceive,
}: {
  readonly transfer: Transfer;
  readonly canCreate: boolean;
  readonly canValidate: boolean;
  readonly canReceive: boolean;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const [scan, setScan] = useState('');
  const pending = transfer.lines.filter((l) => l.receivedAt == null).length;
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
  const receiveScanned = () => {
    const found = scannedLine(transfer.lines, scan);
    if ('error' in found) {
      setError(t(found.error));
      return;
    }
    setScan('');
    void run(() => transferApi.receipt(transfer.id, [found.assetId], transfer.rowVersion), 'fa.bmf.receivedDone');
  };
  return (
    <>
      <ErrorBanner message={error} />
      {transfer.status === 3 && transfer.requiresReceipt && pending > 0 && canReceive && (
        <fieldset>
          <legend>{t('fa.bmf.receiptTitle', { count: pending })}</legend>
          <div className="cols3">
            <label className="stacked">
              {t('fa.bmf.scan')}
              <input
                className="cell-input mono"
                value={scan}
                maxLength={30}
                onChange={(e) => setScan(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && scan.trim() !== '') {
                    e.preventDefault();
                    receiveScanned();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || scan.trim() === ''} onClick={receiveScanned}>
                {t('fa.bmf.confirmScanned')}
              </button>
            </div>
            <div className="stacked">
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() => void run(() => transferApi.receipt(transfer.id, null, transfer.rowVersion), 'fa.bmf.receivedDone')}
              >
                {t('fa.bmf.confirmAll')}
              </button>
            </div>
          </div>
        </fieldset>
      )}
      <div className="actions">
        {transfer.status === 1 && canCreate && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => transferApi.cancel(transfer.id, transfer.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        {transfer.status === 1 && canValidate && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => transferApi.validate(transfer.id, transfer.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {transfer.status !== 9 && (
          <PdfButton path={`/api/fixed-assets/transfers/${String(transfer.id)}/pdf`} fileName="bon-miscare.pdf" label={t('fa.form.transfer')} />
        )}
        {transfer.status === 3 && canValidate && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => transferApi.reverse(transfer.id, transfer.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}
