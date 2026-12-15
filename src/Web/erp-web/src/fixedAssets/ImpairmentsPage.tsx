import { useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import {
  attachmentApi,
  IMPAIRMENT,
  IMPAIRMENT_BEHAVIOR,
  IMPAIRMENT_REVERSAL,
  IMPAIRMENT_REVERSAL_BEHAVIOR,
  impairmentApi,
  impairmentErrors,
  nextMonth,
  VALUE_CHANGE_DOCUMENT_TYPE,
  valueChangeApi,
  valueChangeKeys,
  useValueChange,
  useValueChangeAttachments,
  useValueChanges,
  type ImpairmentHeader,
  type ImpairmentLineDraft,
  type ValueChange,
} from './valueChangesApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string) => (iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const isImpairment = (kind: string) => kind === IMPAIRMENT || kind === IMPAIRMENT_REVERSAL;

/**
 * Mijloace fixe › Deprecieri (m4-03, pasul M4.3): deprecierea cu valoarea recuperabila din raportul de evaluare atasat (MVM-DEP), reluarea ei din
 * deprecierea validata (MVM-DEPR), efectul pe regimuri, validarea si stornarea.
 */
export function ImpairmentsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const [kind, setKind] = useState<string | undefined>(undefined);
  const list = useValueChanges(status);
  const rows = useMemo(() => (list.data ?? []).filter((x) => isImpairment(x.changeKind) && (kind === undefined || x.changeKind === kind)), [list.data, kind]);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.ValueChange.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faImpairments')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faImpairments')}</h1>
          <div className="sub2">{t('fa.dep.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.dep.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faImpairments')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          <div className="chips-row" role="group" aria-label={t('fa.dep.filter.kind')}>
            {[undefined, IMPAIRMENT, IMPAIRMENT_REVERSAL].map((k) => (
              <button key={k ?? ''} type="button" className={kind === k ? 'chip on' : 'chip'} aria-pressed={kind === k} onClick={() => setKind(k)}>
                {k === undefined ? t('fa.asset.scope.all') : t(k === IMPAIRMENT ? 'fa.dep.filter.impairments' : 'fa.dep.filter.reversals')}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && rows.length === 0 && <p className="muted">{t('fa.dep.empty')}</p>}
          {rows.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((x) => {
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
                          {dateText(x.documentDate)} · {t('fa.mvm.effect', { month: monthText(x.effectiveMonth) })} ·{' '}
                          {t('fa.pif.assets', { count: x.assetCount })}
                          {x.amount == null ? '' : ` · ${money(x.amount)}`}
                          {x.reasonName == null ? '' : ` · ${x.reasonName}`}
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
            <ImpairmentForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <ImpairmentPanel key={selected} id={selected} options={options.data} permissions={permissions} onCreated={(id) => setParams({ id: String(id) })} />
          )}
        </section>
      </div>
    </div>
  );
}

function ImpairmentPanel({
  id,
  options,
  permissions,
  onCreated,
}: {
  readonly id: number;
  readonly options: DocumentOptions;
  readonly permissions: readonly string[];
  readonly onCreated: (id: number) => void;
}) {
  const doc = useValueChange(id);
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
  const canCreate = permissions.includes('FixedAssets.ValueChange.Create');
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {t(data.changeKind === IMPAIRMENT ? 'fa.dep.kind.impairment' : 'fa.dep.kind.reversal')} · {dateText(data.documentDate)} ·{' '}
            {t('fa.mvm.effect', { month: monthText(data.effectiveMonth) })}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {data.status === 1 ? (
        <ImpairmentForm key={data.rowVersion} document={data} options={options} canSave={canCreate} onSaved={() => undefined} />
      ) : (
        <ImpairmentLines document={data} />
      )}
      <ImpairmentBooks document={data} />
      <JustificationAttachments document={data} canAttach={canCreate && data.status === 1} />
      <ImpairmentActions
        document={data}
        options={options}
        canCreate={canCreate}
        canValidate={permissions.includes('FixedAssets.ValueChange.Validate')}
        canReverse={permissions.includes('FixedAssets.Operation.Reverse')}
        onCreated={onCreated}
      />
    </div>
  );
}

/** Liniile documentului validat: fisa, valoarea recuperabila din raport si suma deprecierii sau a reluarii. */
function ImpairmentLines({ document }: { readonly document: ValueChange }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col" className="num">
            {t('fa.dep.recoverable')}
          </th>
          <th scope="col" className="num">
            {t(document.changeKind === IMPAIRMENT ? 'fa.dep.amount' : 'fa.dep.reversalAmount')}
          </th>
        </tr>
      </thead>
      <tbody>
        {document.lines.map((l) => (
          <tr key={l.id}>
            <td>
              <Link to={`/mijloace-fixe/fise?id=${l.assetId}`}>
                <span className="mono">{l.inventoryNumber}</span> {l.assetName}
              </Link>
            </td>
            <td className="num">{money(l.recoverableValue)}</td>
            <td className="num">{money(l.amount)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Regimurile fiselor: valoarea bruta, amortizarea, deprecierea si valoarea neta curente, cu deprecierea adusa de document. */
function ImpairmentBooks({ document }: { readonly document: ValueChange }) {
  if (document.books.length === 0) {
    return null;
  }
  const numberOf = new Map(document.lines.map((l) => [l.assetId, l.inventoryNumber]));
  return (
    <>
      <h3>{t('fa.mvm.books')}</h3>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.asset.col.asset')}</th>
            <th scope="col">{t('fa.mvm.book')}</th>
            <th scope="col" className="num">
              {t('fa.mvm.gross')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.depreciation')}
            </th>
            <th scope="col" className="num">
              {t('fa.dep.impairment')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.net')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.delta')}
            </th>
          </tr>
        </thead>
        <tbody>
          {document.books.map((b) => (
            <tr key={`${b.assetId}-${b.bookCode}`}>
              <td className="mono">{numberOf.get(b.assetId) ?? b.assetId}</td>
              <td>{t(`fa.book.${b.bookCode}` as TextKey)}</td>
              <td className="num">{money(b.grossValue)}</td>
              <td className="num">{money(b.accumulatedDepreciation)}</td>
              <td className="num">{money(b.impairment)}</td>
              <td className="num">{money(b.netValue)}</td>
              <td className="num">{b.documentImpairmentDelta === '0.00' ? '—' : money(b.documentImpairmentDelta)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small">{t('fa.dep.taxHint')}</p>
    </>
  );
}

/** Documentele justificative (raportul de evaluare): lista, descarcarea si atasarea cat timp documentul e ciorna (65430 la validare fara ele). */
export function JustificationAttachments({ document, canAttach }: { readonly document: ValueChange; readonly canAttach: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const list = useValueChangeAttachments(document.id);
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const attach = async (file: File) => {
    setBusy(true);
    setError(undefined);
    try {
      await attachmentApi.attach(document.id, file);
      await queryClient.invalidateQueries({ queryKey: valueChangeKeys.attachments(document.id) });
      notify(t('fa.dep.attached'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
      if (input.current !== null) input.current.value = '';
    }
  };
  return (
    <fieldset>
      <legend>{t('fa.dep.attachments')}</legend>
      <ErrorBanner message={error} />
      {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
      {list.data !== undefined && list.data.length === 0 && <p className="muted small">{t('fa.dep.noAttachments')}</p>}
      {list.data !== undefined && list.data.length > 0 && (
        <ul className="plain">
          {list.data.map((a) => (
            <li key={a.id}>
              <button
                type="button"
                className="link"
                onClick={() => void attachmentApi.download(document.id, a).catch((e: unknown) => setError(problemMessage(e)))}
              >
                {a.fileName}
              </button>
              <span className="muted small">
                {' '}
                · {a.createdByName ?? ''} · {new Date(a.createdAt).toLocaleString('ro-RO', { timeZone: 'Europe/Bucharest' })}
              </span>
            </li>
          ))}
        </ul>
      )}
      {canAttach && (
        <label className="btn ghost">
          {t('fa.dep.attach')}
          <input
            ref={input}
            type="file"
            hidden
            disabled={busy}
            accept=".pdf,.png,.jpg,.jpeg,.tif,.tiff"
            onChange={(e) => {
              const file = e.target.files?.[0];
              if (file !== undefined) void attach(file);
            }}
          />
        </label>
      )}
    </fieldset>
  );
}

const linesOf = (document: ValueChange | undefined): ImpairmentLineDraft[] =>
  (document?.lines ?? []).map((l) => ({
    assetId: l.assetId,
    inventoryNumber: l.inventoryNumber,
    name: l.assetName,
    recoverable: l.recoverableValue == null ? '' : String(l.recoverableValue),
    amount: l.recoverableValue == null && l.amount != null ? String(l.amount) : '',
  }));

/** Ciorna deprecierii (MVM-DEP) sau a reluarii (MVM-DEPR, cu fisele deprecierii sursa): antetul si, pe fisa, valoarea recuperabila sau suma. */
function ImpairmentForm({
  document,
  options,
  canSave,
  onSaved,
}: {
  readonly document?: ValueChange;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === IMPAIRMENT_BEHAVIOR),
    [options],
  );
  const reasons = useMemo(
    () => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === 5 && (r.isActive || r.id === document?.reasonId)),
    [options, document],
  );
  const baseline = useMemo(
    () => ({
      date: document?.documentDate ?? todayIso(),
      effectiveMonth: document?.effectiveMonth ?? '',
      reasonId: document?.reasonId ?? null,
      notes: document?.notes ?? '',
      lines: linesOf(document),
    }),
    [document],
  );
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const reversal = document?.changeKind === IMPAIRMENT_REVERSAL;
  const errors = impairmentErrors(draft.date, draft.lines);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (index: number, patch: Partial<ImpairmentLineDraft>) =>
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

  const addAsset = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(search.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      setDraft({
        ...draft,
        lines: [...draft.lines, { assetId: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name, recoverable: '', amount: '' }],
      });
      setSearch('');
    });

  const save = () =>
    guarded(async () => {
      const header: ImpairmentHeader = {
        transactionTypeId: document?.transactionTypeId ?? transaction?.id ?? 0,
        date: draft.date,
        effectiveMonth: draft.effectiveMonth,
        reasonId: draft.reasonId,
        notes: draft.notes,
      };
      const saved =
        document === undefined
          ? await impairmentApi.create(header, draft.lines, null)
          : await impairmentApi.save(document.id, header, draft.lines, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: valueChangeKeys.all });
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
            {t('fa.mvm.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.mvm.date')} />
          </label>
          <label className="stacked">
            {t('fa.mvm.effectiveMonth')}
            <input
              className="cell-input"
              type="month"
              value={(draft.effectiveMonth || nextMonth(draft.date)).slice(0, 7)}
              onChange={(e) => setDraft({ ...draft, effectiveMonth: e.target.value === '' ? '' : `${e.target.value}-01` })}
            />
          </label>
          <label className="stacked">
            {t('fa.mvm.reason')}
            <select className="cell-input" value={draft.reasonId ?? ''} onChange={(e) => setDraft({ ...draft, reasonId: idOf(e.target.value) })}>
              <option value="">—</option>
              {reasons.map((r) => (
                <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>
              ))}
            </select>
          </label>
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.dep.lines')}</legend>
        {canSave && !reversal && (
          <div className="cols3">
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
                    void addAsset();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addAsset()}>
                {t('fa.bmf.addAsset')}
              </button>
            </div>
          </div>
        )}
        {draft.lines.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.lines.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.asset.col.asset')}</th>
                <th scope="col">{t('fa.dep.recoverable')}</th>
                <th scope="col">{t(reversal ? 'fa.dep.reversalAmount' : 'fa.dep.amount')}</th>
                <th scope="col">
                  <span className="sr-only">{t('fa.bmf.remove')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {draft.lines.map((l, i) => (
                <tr key={`${l.assetId}-${i}`}>
                  <td>
                    <span className="mono">{l.inventoryNumber}</span> {l.name}
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.recoverable}
                      aria-label={t('fa.dep.recoverable')}
                      onChange={(e) => setLine(i, { recoverable: e.target.value })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.amount}
                      placeholder={t('fa.dep.computed')}
                      aria-label={t(reversal ? 'fa.dep.reversalAmount' : 'fa.dep.amount')}
                      onChange={(e) => setLine(i, { amount: e.target.value })}
                    />
                  </td>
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
        <p className="muted small">{t(reversal ? 'fa.dep.reversalHint' : 'fa.dep.linesHint')}</p>
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.dep.noTransaction')}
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

function ImpairmentActions({
  document,
  options,
  canCreate,
  canValidate,
  canReverse,
  onCreated,
}: {
  readonly document: ValueChange;
  readonly options: DocumentOptions;
  readonly canCreate: boolean;
  readonly canValidate: boolean;
  readonly canReverse: boolean;
  readonly onCreated: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const reversalTransaction = options.lookups.transactions.find(
    (x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === IMPAIRMENT_REVERSAL_BEHAVIOR,
  );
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
  // Reluarea pleaca din deprecierea validata: ciorna MVM-DEPR cu fisele ei, fara valori (se completeaza din raportul nou).
  const startReversal = () =>
    run(async () => {
      const saved = await impairmentApi.create(
        { transactionTypeId: reversalTransaction?.id ?? 0, date: todayIso(), effectiveMonth: '', reasonId: null, notes: '' },
        document.lines.map((l) => ({
          assetId: l.assetId,
          inventoryNumber: l.inventoryNumber,
          name: l.assetName,
          recoverable: '',
          amount: String(l.amount ?? 0),
        })),
        document.id,
      );
      onCreated(saved.id);
    }, 'fa.doc.saved');
  return (
    <>
      <ErrorBanner message={error} />
      {document.status === 3 && <p className="muted small">{t('fa.mvm.noteHint')}</p>}
      <div className="actions">
        {document.status === 1 && canCreate && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => valueChangeApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        {document.status === 1 && canValidate && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => valueChangeApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {document.status === 3 && document.changeKind === IMPAIRMENT && canCreate && reversalTransaction !== undefined && (
          <button type="button" className="btn ghost" disabled={busy} onClick={() => void startReversal()}>
            {t('fa.dep.startReversal')}
          </button>
        )}
        {document.status === 3 && canReverse && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => valueChangeApi.reverse(document.id, document.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}
