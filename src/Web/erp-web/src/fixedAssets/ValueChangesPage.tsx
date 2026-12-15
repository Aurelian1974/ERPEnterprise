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
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { useConstructions, usePendingIntakes } from './documentsApi';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import {
  AVAILABLE_BEHAVIORS,
  IMPROVEMENT_FROM_INVOICE,
  improvementSources,
  nextMonth,
  VALUE_CHANGE_DOCUMENT_TYPE,
  valueChangeApi,
  valueChangeErrors,
  valueChangeKeys,
  useValueChange,
  useValueChanges,
  type PendingIntake,
  type ValueChange,
  type ValueChangeDraft,
  type ValueChangeLineDraft,
} from './valueChangesApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string) => (iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const sourceText = (p: PendingIntake) => `${p.invoiceNumber} · ${p.partnerName} · ${p.variantName} · ${money(p.valueRon)}`;

/** Mijloace fixe › Modernizări (m4-02): lista, documentul nou sau ales, validarea cu efectul pe regimuri, stornarea. */
export function ValueChangesPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const presetSource = Number(params.get('sursa')) || undefined;
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useValueChanges(status, 'IMPROVEMENT');
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.ValueChange.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faValueChanges')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faValueChanges')}</h1>
          <div className="sub2">{t('fa.mvm.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.mvm.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faValueChanges')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.mvm.empty')}</p>}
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
            <ValueChangeForm key="new" options={options.data} canSave presetSourceLineId={presetSource} onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <ValueChangePanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function ValueChangePanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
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
            {dateText(data.documentDate)} · {t('fa.mvm.effect', { month: monthText(data.effectiveMonth) })}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
            {data.constructionName == null ? '' : ` · ${data.constructionName}`}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {data.status === 1 ? (
        <ValueChangeForm key={data.rowVersion} document={data} options={options} canSave={canCreate} onSaved={() => undefined} />
      ) : (
        <ValueChangeLines document={data} />
      )}
      <ValueChangeBooks document={data} />
      <ValueChangeActions
        document={data}
        canCreate={canCreate}
        canValidate={permissions.includes('FixedAssets.ValueChange.Validate')}
        canReverse={permissions.includes('FixedAssets.Operation.Reverse')}
      />
    </div>
  );
}

/** Liniile documentului validat: fisa, felul (valoare adaugata sau componenta noua), valoarea si durata ramasa. */
function ValueChangeLines({ document }: { readonly document: ValueChange }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col">{t('fa.mvm.where')}</th>
          <th scope="col" className="num">
            {t('fa.mvm.amount')}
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
            <td className="small">
              {l.asComponent ? (
                <>
                  {t('fa.mvm.asComponent')}
                  {l.componentAssetId == null ? '' : ' '}
                  {l.componentAssetId != null && (
                    <Link to={`/mijloace-fixe/fise?id=${l.componentAssetId}`} className="mono">
                      {l.componentInventoryNumber}
                    </Link>
                  )}
                  {l.componentName == null ? '' : ` · ${l.componentName}`}
                </>
              ) : (
                t('fa.mvm.addedToParent')
              )}
            </td>
            <td className="num">{money(l.amount)}</td>
            <td className="num">{l.remainingLifeMonths ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Regimurile fiselor: valoarea bruta, amortizarea, neta si lunile ramase, cu ce a adus documentul. */
function ValueChangeBooks({ document }: { readonly document: ValueChange }) {
  if (document.books.length === 0) {
    return null;
  }
  const numberOf = new Map<number, string>();
  document.lines.forEach((l) => {
    numberOf.set(l.assetId, l.inventoryNumber);
    if (l.componentAssetId != null && l.componentInventoryNumber != null) {
      numberOf.set(l.componentAssetId, l.componentInventoryNumber);
    }
  });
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
              {t('fa.mvm.net')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.months')}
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
              <td className="num">{money(b.netValue)}</td>
              <td className="num">{t('fa.mvm.monthsOf', { remaining: b.remainingMonths, total: b.usefulLifeMonths })}</td>
              <td className="num">{b.documentGrossDelta === '0.00' ? '—' : money(b.documentGrossDelta)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

function ValueChangeForm({
  document,
  options,
  canSave,
  presetSourceLineId,
  onSaved,
}: {
  readonly document?: ValueChange;
  /** Linia facturii aleasa in coada de preluat („Adaugă ca modernizare”, D5): tranzactia din factura si sursa pusa pe prima fisa adaugata. */
  readonly presetSourceLineId?: number | undefined;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const pending = usePendingIntakes();
  const constructions = useConstructions(1);
  const transactions = useMemo(
    () => options.lookups.transactions.filter((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && AVAILABLE_BEHAVIORS.includes(x.behavior)),
    [options],
  );
  const reasons = useMemo(
    () => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === 1 && (r.isActive || r.id === document?.reasonId)),
    [options, document],
  );
  const sources = useMemo(() => improvementSources(pending.data ?? []), [pending.data]);
  const baseline = useMemo<ValueChangeDraft>(
    () =>
      document === undefined
        ? {
            transactionTypeId:
              (presetSourceLineId === undefined ? undefined : transactions.find((x) => x.behavior === IMPROVEMENT_FROM_INVOICE)?.id) ??
              transactions[0]?.id ??
              null,
            date: todayIso(),
            effectiveMonth: '',
            reasonId: null,
            constructionId: null,
            notes: '',
            lines: [],
          }
        : {
            transactionTypeId: document.transactionTypeId,
            date: document.documentDate,
            effectiveMonth: document.effectiveMonth,
            reasonId: document.reasonId ?? null,
            constructionId: document.constructionId ?? null,
            notes: document.notes ?? '',
            lines: document.lines.map((l) => ({
              assetId: l.assetId,
              inventoryNumber: l.inventoryNumber,
              name: l.assetName,
              amount: l.amount == null ? '' : String(l.amount),
              remainingLife: l.remainingLifeMonths == null ? '' : String(l.remainingLifeMonths),
              asComponent: l.asComponent,
              componentName: l.componentName ?? '',
              invoiceId: l.sourceDocumentId ?? null,
              invoiceLineId: l.sourceLineId ?? null,
              source: l.sourceLineId == null ? '' : money(l.amount),
            })),
          },
    [document, transactions, presetSourceLineId],
  );
  const [draft, setDraft] = useState(baseline);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const [search, setSearch] = useState('');
  const behavior = transactions.find((x) => x.id === draft.transactionTypeId)?.behavior;
  const fromInvoice = behavior === IMPROVEMENT_FROM_INVOICE;
  const errors = valueChangeErrors(draft, fromInvoice);
  const preset =
    fromInvoice && presetSourceLineId !== undefined && !draft.lines.some((l) => l.invoiceLineId === presetSourceLineId)
      ? sources.find((s) => s.lineId === presetSourceLineId)
      : undefined;
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (index: number, patch: Partial<ValueChangeLineDraft>) =>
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
        lines: [
          ...draft.lines,
          {
            assetId: exact.id,
            inventoryNumber: exact.inventoryNumber,
            name: exact.name,
            amount: '',
            remainingLife: '',
            asComponent: false,
            componentName: '',
            invoiceId: preset?.invoiceId ?? null,
            invoiceLineId: preset?.lineId ?? null,
            source: preset === undefined ? '' : sourceText(preset),
          },
        ],
      });
      setSearch('');
    });

  const save = () =>
    guarded(async () => {
      const saved =
        document === undefined
          ? await valueChangeApi.create(draft, fromInvoice)
          : await valueChangeApi.save(document.id, draft, fromInvoice, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: valueChangeKeys.all });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    });

  const pickSource = (index: number, lineId: number | null) => {
    const source = sources.find((s) => s.lineId === lineId);
    setLine(index, { invoiceId: source?.invoiceId ?? null, invoiceLineId: source?.lineId ?? null, source: source === undefined ? '' : sourceText(source) });
  };

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.mvm.transaction')}
            <select
              className="cell-input"
              value={draft.transactionTypeId ?? ''}
              disabled={document !== undefined}
              onChange={(e) => setDraft({ ...draft, transactionTypeId: idOf(e.target.value), constructionId: null })}
            >
              <option value="">{t('common.select')}</option>
              {transactions.map((x) => (
                <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
              ))}
            </select>
          </label>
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
          {!fromInvoice && (
            <label className="stacked">
              {t('fa.mvm.construction')}
              <select className="cell-input" value={draft.constructionId ?? ''} onChange={(e) => setDraft({ ...draft, constructionId: idOf(e.target.value) })}>
                <option value="">{t('fa.mvm.ownProduction')}</option>
                {(constructions.data ?? []).map((c) => (
                  <option key={c.id} value={c.id}>{`${c.number} · ${c.name}`}</option>
                ))}
              </select>
            </label>
          )}
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.mvm.lines')}</legend>
        {preset !== undefined && <p className="banner info">{t('fa.mvm.presetSource', { source: sourceText(preset) })}</p>}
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
        {draft.lines.length === 0 && <p className="muted small">{t('fa.mvm.noLines')}</p>}
        {draft.lines.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.asset.col.asset')}</th>
                <th scope="col">{fromInvoice ? t('fa.mvm.source') : t('fa.mvm.amount')}</th>
                <th scope="col">{t('fa.mvm.where')}</th>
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
                    {fromInvoice ? (
                      <select
                        className="cell-input"
                        value={l.invoiceLineId ?? ''}
                        aria-label={t('fa.mvm.source')}
                        onChange={(e) => pickSource(i, idOf(e.target.value))}
                      >
                        <option value="">{l.invoiceLineId !== null && !sources.some((s) => s.lineId === l.invoiceLineId) ? l.source : '—'}</option>
                        {sources.map((s) => (
                          <option key={s.lineId} value={s.lineId}>
                            {sourceText(s)}
                          </option>
                        ))}
                      </select>
                    ) : (
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.amount}
                        aria-label={t('fa.mvm.amount')}
                        onChange={(e) => setLine(i, { amount: e.target.value })}
                      />
                    )}
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={l.asComponent ? '1' : '0'}
                      aria-label={t('fa.mvm.where')}
                      onChange={(e) => setLine(i, { asComponent: e.target.value === '1' })}
                    >
                      <option value="0">{t('fa.mvm.addedToParent')}</option>
                      <option value="1">{t('fa.mvm.asComponent')}</option>
                    </select>
                    {l.asComponent && (
                      <input
                        className="cell-input"
                        maxLength={200}
                        placeholder={t('fa.mvm.componentName')}
                        aria-label={t('fa.mvm.componentName')}
                        value={l.componentName}
                        onChange={(e) => setLine(i, { componentName: e.target.value })}
                      />
                    )}
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="numeric"
                      value={l.remainingLife}
                      placeholder={t('fa.mvm.lifeUnchanged')}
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
        <p className="muted small">{t('fa.mvm.lifeHint')}</p>
      </fieldset>
      {canSave && (
        <>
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

function ValueChangeActions({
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
