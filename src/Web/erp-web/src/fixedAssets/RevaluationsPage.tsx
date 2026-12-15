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
import { JustificationAttachments } from './ImpairmentsPage';
import { PdfButton } from './PdfButton';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import {
  MASS_REVALUATION_BEHAVIOR,
  massRevaluationApi,
  nextMonth,
  REVALUATION,
  REVALUATION_BEHAVIOR,
  revaluationApi,
  revaluationReportPath,
  useRevaluationPreview,
  revaluationErrors,
  VALUE_CHANGE_DOCUMENT_TYPE,
  valueChangeApi,
  valueChangeKeys,
  useValueChange,
  useValueChanges,
  type ImpairmentHeader,
  type MassRevaluationDraft,
  type RevaluationLineDraft,
  type ValueChange,
} from './valueChangesApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string) => (iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');

/**
 * Mijloace fixe › Reevaluări (m4-04, pasul M4.4): reevaluarea ocazionala (MVM-REV) cu valoarea justa din raportul de evaluare atasat si durata ramasa
 * optionala; efectul pe regimuri (valoare, amortizare eliminata sau recalculata, rezerva 105, 6813/7813) il calculeaza serverul la validare.
 */
export function RevaluationsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const creatingMass = params.get('nou') === 'masa';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useValueChanges(status, REVALUATION);
  const rows = useMemo(() => (list.data ?? []).filter((x) => x.changeKind === REVALUATION), [list.data]);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.ValueChange.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faRevaluations')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faRevaluations')}</h1>
          <div className="sub2">{t('fa.rev.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: 'masa' })}>
              {t('fa.rev.newMass')}
            </button>
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.rev.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faRevaluations')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && rows.length === 0 && <p className="muted">{t('fa.rev.empty')}</p>}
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
          ) : creatingMass && canCreate ? (
            <MassRevaluationForm options={options.data} onCreated={(id) => setParams({ id: String(id) })} />
          ) : creating && canCreate ? (
            <RevaluationForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <RevaluationPanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function RevaluationPanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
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
  const mass = data.behavior === MASS_REVALUATION_BEHAVIOR;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {t(mass ? 'fa.rev.kindMass' : 'fa.rev.kind')} · {dateText(data.documentDate)} · {t('fa.mvm.effect', { month: monthText(data.effectiveMonth) })}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
        <PdfButton path={revaluationReportPath(data.id)} fileName="pv-reevaluare.pdf" label={t('fa.rev.printRecord')} />
      </div>
      {data.status === 1 ? (
        <RevaluationForm key={data.rowVersion} document={data} options={options} canSave={canCreate} allowMissing={mass} onSaved={() => undefined} />
      ) : (
        <RevaluationLines document={data} />
      )}
      {data.status === 1 && mass && permissions.includes('FixedAssets.Revaluation.Import') && <RevaluationImport document={data} />}
      {data.status === 1 && <RevaluationPreviewPanel document={data} />}
      <RevaluationBooks document={data} />
      <JustificationAttachments document={data} canAttach={canCreate && data.status === 1} />
      <RevaluationActions
        document={data}
        canCreate={canCreate}
        canValidate={permissions.includes('FixedAssets.ValueChange.Validate')}
        canReverse={permissions.includes('FixedAssets.Operation.Reverse')}
      />
    </div>
  );
}

/** Liniile documentului validat: fisa, valoarea justa si variatia neta pe contabil. */
function RevaluationLines({ document }: { readonly document: ValueChange }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col" className="num">
            {t('fa.rev.fairValue')}
          </th>
          <th scope="col" className="num">
            {t('fa.rev.replacementCost')}
          </th>
          <th scope="col" className="num">
            {t('fa.rev.netChange')}
          </th>
          <th scope="col" className="num">
            {t('fa.mvm.remainingLife')}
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
            <td className="num">{l.replacementCost == null ? '—' : money(l.replacementCost)}</td>
            <td className="num">{money(l.amount)}</td>
            <td className="num">{l.remainingLifeMonths ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

// Sumele documentului si ale previzualizarii reevaluarii vin ca text (plan 5.1, E19f, E19g).
const deltaText = (value: string) => (value === '0.00' ? '—' : money(value));

/** Regimurile reevaluate: soldurile curente si efectul documentului pe valoare, amortizare, depreciere si rezerva. */
function RevaluationBooks({ document }: { readonly document: ValueChange }) {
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
              {t('fa.rev.reserve')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.net')}
            </th>
            <th scope="col" className="num">
              {t('fa.rev.grossDelta')}
            </th>
            <th scope="col" className="num">
              {t('fa.rev.depreciationDelta')}
            </th>
            <th scope="col" className="num">
              {t('fa.rev.impairmentDelta')}
            </th>
            <th scope="col" className="num">
              {t('fa.rev.reserveDelta')}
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
              <td className="num">{money(b.revaluationReserve)}</td>
              <td className="num">{money(b.netValue)}</td>
              <td className="num">{deltaText(b.documentGrossDelta)}</td>
              <td className="num">{deltaText(b.documentDepreciationDelta)}</td>
              <td className="num">{deltaText(b.documentImpairmentDelta)}</td>
              <td className="num">{deltaText(b.documentReserveDelta)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small">{t('fa.rev.booksHint')}</p>
    </>
  );
}

const linesOf = (document: ValueChange | undefined): RevaluationLineDraft[] =>
  (document?.lines ?? []).map((l) => ({
    assetId: l.assetId,
    inventoryNumber: l.inventoryNumber,
    name: l.assetName,
    fairValue: l.recoverableValue == null ? '' : String(l.recoverableValue),
    remainingLife: l.remainingLifeMonths == null ? '' : String(l.remainingLifeMonths),
    replacementCost: l.replacementCost == null ? '' : String(l.replacementCost),
  }));

/** Ciorna reevaluarii (MVM-REV): antetul si, pe fisa, valoarea justa din raport si durata ramasa noua (optionala). */
function RevaluationForm({
  document,
  options,
  canSave,
  allowMissing = false,
  onSaved,
}: {
  readonly document?: ValueChange;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly allowMissing?: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === REVALUATION_BEHAVIOR),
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
  const errors = revaluationErrors(draft.date, draft.lines, allowMissing);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (index: number, patch: Partial<RevaluationLineDraft>) =>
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
        lines: [...draft.lines, { assetId: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name, fairValue: '', remainingLife: '' }],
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
          ? await revaluationApi.create(header, draft.lines)
          : await revaluationApi.save(document.id, header, draft.lines, document.rowVersion);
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
        <legend>{t('fa.rev.lines')}</legend>
        {canSave && (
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
                <th scope="col">{t('fa.rev.fairValue')}</th>
                <th scope="col">{t('fa.rev.replacementCost')}</th>
                <th scope="col">{t('fa.mvm.remainingLife')}</th>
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
                      value={l.fairValue}
                      aria-label={t('fa.rev.fairValue')}
                      onChange={(e) => setLine(i, { fairValue: e.target.value })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.replacementCost ?? ''}
                      placeholder={t('fa.rev.replacementCostHint')}
                      aria-label={t('fa.rev.replacementCost')}
                      onChange={(e) => setLine(i, { replacementCost: e.target.value })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="numeric"
                      value={l.remainingLife}
                      placeholder={t('fa.rev.lifeUnchanged')}
                      aria-label={t('fa.mvm.remainingLife')}
                      onChange={(e) => setLine(i, { remainingLife: e.target.value })}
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
        <p className="muted small">{t('fa.rev.linesHint')}</p>
        {allowMissing && <p className="muted small">{t('fa.rev.massHint')}</p>}
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.rev.noTransaction')}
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

/** Importul raportului evaluatorului (CSV): completeaza liniile documentului; o fisa din afara lui sau o valoare gresita opreste tot importul. */
function RevaluationImport({ document }: { readonly document: ValueChange }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const send = async (file: File) => {
    setBusy(true);
    setError(undefined);
    try {
      const result = await massRevaluationApi.importReport(document.id, file, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: valueChangeKeys.all });
      notify(t('fa.rev.imported', { rows: result.importedRows, missing: result.linesWithoutValue }));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
      if (input.current !== null) input.current.value = '';
    }
  };
  return (
    <fieldset>
      <legend>{t('fa.rev.import')}</legend>
      <ErrorBanner message={error} />
      <p className="muted small">
        {t('fa.rev.importFormat')} <span className="mono">NrInventar;ValoareJusta;DurataRamasa;Nota</span>
      </p>
      <label className="btn ghost">
        {t('fa.rev.importFile')}
        <input
          ref={input}
          type="file"
          hidden
          disabled={busy}
          accept=".csv,.txt,.xlsx"
          onChange={(e) => {
            const file = e.target.files?.[0];
            if (file !== undefined) void send(file);
          }}
        />
      </label>
    </fieldset>
  );
}

const OPERATION_KEYS: Record<string, TextKey> = {
  REV_DEP_OFF: 'fa.rev.op.depOff',
  REV_DEP_ON: 'fa.rev.op.depOn',
  REV_IMP_OFF: 'fa.rev.op.impOff',
  REV_RESERVE_UP: 'fa.rev.op.reserveUp',
  REV_RESERVE_DOWN: 'fa.rev.op.reserveDown',
  REV_GAIN: 'fa.rev.op.gain',
  REV_LOSS: 'fa.rev.op.loss',
};

/** Previzualizarea ciornei (de pe server, cu rotunjirea firmei): totalurile, efectul pe fise si nota pe grupa. */
function RevaluationPreviewPanel({ document }: { readonly document: ValueChange }) {
  const preview = useRevaluationPreview(document.id, document.lines.length > 0);
  if (preview.data === undefined) {
    return preview.isError ? <LoadError message={preview.error.message} onRetry={() => void preview.refetch()} /> : null;
  }
  const p = preview.data;
  return (
    <>
      <h3>{t('fa.rev.preview')}</h3>
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('fa.rev.kpi.assets')}</div>
          <div className="kpi-value">{p.assets}</div>
          <div className="muted small">{t('fa.rev.kpi.withoutValue', { count: p.withoutValue })}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.mvm.net')}</div>
          <div className="kpi-value">{money(p.netValue)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.rev.fairValue')}</div>
          <div className="kpi-value">{money(p.fairValue)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.rev.kpi.increases', { count: p.increases })}</div>
          <div className="kpi-value">{money(p.increaseAmount)}</div>
        </div>
        <div className={p.decreases > 0 ? 'kpi bad' : 'kpi'}>
          <div className="kpi-label">{t('fa.rev.kpi.decreases', { count: p.decreases })}</div>
          <div className="kpi-value">{money(p.decreaseAmount)}</div>
        </div>
      </div>
      {p.lines.length > 0 && (
        <table className="simple" aria-busy={preview.isFetching}>
          <thead>
            <tr>
              <th scope="col">{t('fa.asset.col.asset')}</th>
              <th scope="col" className="num">
                {t('fa.mvm.net')}
              </th>
              <th scope="col" className="num">
                {t('fa.rev.fairValue')}
              </th>
              <th scope="col" className="num">
                {t('fa.rev.difference')}
              </th>
              <th scope="col" className="num">
                {t('fa.rev.reserveDelta')}
              </th>
              <th scope="col" className="num">
                {t('fa.rev.result')}
              </th>
            </tr>
          </thead>
          <tbody>
            {p.lines.map((l) => (
              <tr key={l.lineId}>
                <td className="mono">{l.inventoryNumber}</td>
                <td className="num">{money(l.netValue)}</td>
                <td className="num">{money(l.fairValue)}</td>
                <td className="num">{deltaText(l.difference)}</td>
                <td className="num">{deltaText(l.reserveDelta)}</td>
                <td className="num">{deltaText(l.result)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {p.note.length > 0 && (
        <>
          <h3>{t('fa.rev.note')}</h3>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.doc.group')}</th>
                <th scope="col">{t('fa.rev.debit')}</th>
                <th scope="col">{t('fa.rev.credit')}</th>
                <th scope="col" className="num">
                  {t('fa.rev.amount')}
                </th>
                <th scope="col">{t('fa.rev.operation')}</th>
              </tr>
            </thead>
            <tbody>
              {p.note.map((n) => (
                <tr key={`${n.assetGroupCode}-${n.operation}`}>
                  <td className="mono">{n.assetGroupCode}</td>
                  <td className="mono">{n.debitAccount ?? '—'}</td>
                  <td className="mono">{n.creditAccount ?? '—'}</td>
                  <td className="num">{money(n.amount)}</td>
                  <td>
                    {t(OPERATION_KEYS[n.operation] ?? 'fa.rev.operation')} · {t('fa.pif.assets', { count: n.assets })}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="muted small">{t('fa.rev.noteHint')}</p>
        </>
      )}
    </>
  );
}

/** Ciorna reevaluarii in masa (MVM-REVM): antetul si filtrul (grupa, locul, gestiunea); fisele filtrului devin liniile, fara valori. */
function MassRevaluationForm({ options, onCreated }: { readonly options: DocumentOptions; readonly onCreated: (id: number) => void }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === MASS_REVALUATION_BEHAVIOR),
    [options],
  );
  const groups = useMemo(() => options.groups.filter((g) => g.isActive && [1, 2, 3].includes(g.nature)), [options]);
  const custodies = useMemo(() => options.reasons.filter((r) => r.kind === 'CUSTODY' && r.isActive), [options]);
  const [draft, setDraft] = useState<MassRevaluationDraft>({
    transactionTypeId: transaction?.id ?? 0,
    date: todayIso(),
    effectiveMonth: '',
    reasonId: null,
    notes: '',
    assetGroupId: null,
    locationId: null,
    custodyId: null,
    classificationCode: '',
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const create = async () => {
    setBusy(true);
    setError(undefined);
    try {
      const saved = await massRevaluationApi.create({ ...draft, transactionTypeId: transaction?.id ?? 0 });
      await queryClient.invalidateQueries({ queryKey: valueChangeKeys.all });
      notify(t('fa.doc.saved'));
      onCreated(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <>
      <h2>{t('fa.rev.kindMass')}</h2>
      <fieldset>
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
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset>
        <legend>{t('fa.rev.filter')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.doc.group')}
            <select className="cell-input" value={draft.assetGroupId ?? ''} onChange={(e) => setDraft({ ...draft, assetGroupId: idOf(e.target.value) })}>
              <option value="">{t('fa.rev.all')}</option>
              {groups.map((g) => (
                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.asset.location')}
            <select className="cell-input" value={draft.locationId ?? ''} onChange={(e) => setDraft({ ...draft, locationId: idOf(e.target.value) })}>
              <option value="">{t('fa.rev.all')}</option>
              {options.lookups.locations.map((l) => (
                <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.bmf.custody')}
            <select className="cell-input" value={draft.custodyId ?? ''} onChange={(e) => setDraft({ ...draft, custodyId: idOf(e.target.value) })}>
              <option value="">{t('fa.rev.all')}</option>
              {custodies.map((c) => (
                <option key={c.id} value={c.id ?? ''}>{`${c.code} · ${c.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.doc.classification')}
            <input
              className="cell-input mono"
              maxLength={20}
              value={draft.classificationCode}
              placeholder={t('fa.rev.all')}
              onChange={(e) => setDraft({ ...draft, classificationCode: e.target.value })}
            />
          </label>
        </div>
        <p className="muted small">{t('fa.rev.filterHint')}</p>
      </fieldset>
      {transaction === undefined && (
        <p className="field-error" role="alert">
          {t('fa.rev.noMassTransaction')}
        </p>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn primary" disabled={busy || transaction === undefined || draft.date === ''} onClick={() => void create()}>
          {t('fa.rev.createMass')}
        </button>
      </div>
    </>
  );
}

function RevaluationActions({
  document,
  canCreate,
  canValidate,
  canReverse,
}: {
  readonly document: ValueChange;
  readonly canCreate: boolean;
  readonly canValidate: boolean;
  readonly canReverse: boolean;
}) {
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
