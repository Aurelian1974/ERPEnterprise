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
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import { nextMonth } from './valueChangesApi';
import {
  emptyTarget,
  MERGE,
  newRestructureDraft,
  RESTRUCTURE_DOCUMENT_TYPE,
  restructureApi,
  restructureBehavior,
  restructureErrors,
  restructureKeys,
  SPLIT,
  useRestructure,
  useRestructures,
  type Restructure,
  type RestructureDraft,
  type RestructureKind,
  type RestructureTargetDraft,
} from './restructuresApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string | null | undefined) => (iso != null && iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const kindKey = (kind: string): TextKey => (kind === SPLIT ? 'fa.cdm.kind.split' : 'fa.cdm.kind.merge');
// Suma vine ca text de pe server (plan 5.1, E19g), procentul cotei ca numar.
const decimalText = (value: string | number | null | undefined) => (value == null ? '' : String(value).replace('.', ','));

/**
 * Mijloace fixe › Compunere și descompunere (m4-07, m4-08; pasul M4.8): compunerea închide sursele (starea 7) într-o fișă nouă care preia toate
 * valorile; descompunerea împarte o fișă pe procente sau valori brute, cu diferența de rotunjire pe ultima fișă. Aceeași grupă: fără notă.
 */
export function RestructuresPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou');
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useRestructures(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.Restructure.Create');
  const newKind: RestructureKind | undefined = creating === MERGE || creating === SPLIT ? creating : undefined;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faRestructures')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faRestructures')}</h1>
          <div className="sub2">{t('fa.cdm.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: SPLIT })}>
              {t('fa.cdm.newSplit')}
            </button>
            <button type="button" className="btn primary" onClick={() => setParams({ nou: MERGE })}>
              {t('fa.cdm.newMerge')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faRestructures')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.cdm.empty')}</p>}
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
                          {t(kindKey(x.restructureKind))} · {dateText(x.documentDate)} ·{' '}
                          {t('fa.cdm.counts', { sources: x.sourceCount, targets: x.targetCount })}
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
          ) : newKind !== undefined && canCreate ? (
            <RestructureForm key={`new-${newKind}`} kind={newKind} options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <RestructurePanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function RestructurePanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
  const doc = useRestructure(id);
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
  const kind: RestructureKind = data.restructureKind === SPLIT ? SPLIT : MERGE;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {t(kindKey(data.restructureKind))} · {dateText(data.documentDate)} · {t('fa.cdm.from', { month: monthText(data.effectiveMonth) })}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {data.status === 1 ? (
        <RestructureForm
          key={data.rowVersion}
          kind={kind}
          document={data}
          options={options}
          canSave={permissions.includes('FixedAssets.Restructure.Create')}
          onSaved={() => undefined}
        />
      ) : (
        <RestructureEffects document={data} />
      )}
      <RestructureActions
        document={data}
        canValidate={permissions.includes('FixedAssets.Restructure.Validate')}
        canCancel={permissions.includes('FixedAssets.Restructure.Create')}
        canReverse={permissions.includes('FixedAssets.Operation.Reverse')}
      />
    </div>
  );
}

/** Documentul validat: sumele mutate pe fișă și regim (ieșirile de pe surse, intrările pe fișele rezultate). */
function RestructureEffects({ document }: { readonly document: Restructure }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col">{t('fa.cdm.book')}</th>
          <th scope="col">{t('fa.cdm.movement')}</th>
          <th scope="col" className="num">
            {t('fa.mvm.gross')}
          </th>
          <th scope="col" className="num">
            {t('fa.mvm.depreciation')}
          </th>
        </tr>
      </thead>
      <tbody>
        {document.effects.map((e) => (
          <tr key={`${e.assetId}-${e.bookCode}-${e.movementType}`}>
            <td>
              <Link to={`/mijloace-fixe/fise?id=${e.assetId}`} className="mono">
                {e.inventoryNumber}
              </Link>
            </td>
            <td>{t(`fa.book.${e.bookCode}` as TextKey)}</td>
            <td>{t(e.movementType.endsWith('_OUT') ? 'fa.cdm.out' : 'fa.cdm.in')}</td>
            <td className="num">{money(e.grossDelta)}</td>
            <td className="num">{money(e.depreciationDelta)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

const draftOf = (kind: RestructureKind, document: Restructure | undefined): RestructureDraft => {
  if (document === undefined) {
    return newRestructureDraft(kind, todayIso());
  }
  const gross = document.targets.some((x) => x.grossAmount != null);
  return {
    kind,
    transactionTypeId: document.transactionTypeId,
    date: document.documentDate,
    effectiveMonth: document.effectiveMonth,
    notes: document.notes ?? '',
    mode: gross ? 'gross' : 'percent',
    sources: document.sources.map((s) => ({ id: s.assetId, inventoryNumber: s.inventoryNumber, name: s.assetName })),
    existing:
      document.targetAssetId == null
        ? null
        : { id: document.targetAssetId, inventoryNumber: document.targetInventoryNumber ?? '', name: document.targetName ?? '' },
    targets: document.targets.map((x) => ({
      keepsSource: x.keepsSource,
      name: x.keepsSource ? '' : (x.name ?? ''),
      share: decimalText(gross ? x.grossAmount : x.sharePercent),
      locationId: x.locationId ?? null,
      costCenterId: x.costCenterId ?? null,
      life: x.remainingLifeMonths == null ? '' : String(x.remainingLifeMonths),
    })),
  };
};

/** Ciorna: sursele după numărul de inventar și fișele rezultate (denumire, parte, loc, durată rămasă). */
function RestructureForm({
  kind,
  document,
  options,
  canSave,
  onSaved,
}: {
  readonly kind: RestructureKind;
  readonly document?: Restructure;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === RESTRUCTURE_DOCUMENT_TYPE && x.behavior === restructureBehavior(kind)),
    [options, kind],
  );
  const costCenters = useMemo(() => options.lookups.dimensions.filter((d) => d.dimensionType === 'COST_CENTER'), [options]);
  const baseline = useMemo(() => draftOf(kind, document), [kind, document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const [targetSearch, setTargetSearch] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const split = kind === SPLIT;
  const errors = restructureErrors(draft);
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

  const addSource = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(search.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      const source = { id: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name };
      if (split) {
        setDraft({ ...draft, sources: [source] });
      } else if (!draft.sources.some((a) => a.id === exact.id)) {
        setDraft({ ...draft, sources: [...draft.sources, source] });
      }
      setSearch('');
    });

  /** Fișa țintă existentă a compunerii (răspunsul 10), după numărul de inventar. */
  const chooseExisting = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(targetSearch.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === targetSearch.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      setDraft({ ...draft, existing: { id: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name } });
      setTargetSearch('');
    });

  const setTarget = (index: number, change: Partial<RestructureTargetDraft>) =>
    setDraft({ ...draft, targets: draft.targets.map((x, i) => (i === index ? { ...x, ...change } : x)) });

  const save = () =>
    guarded(async () => {
      const saved =
        document === undefined
          ? await restructureApi.create({ ...draft, transactionTypeId: transaction?.id ?? null })
          : await restructureApi.save(document.id, draft, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: restructureKeys.all });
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
            {t('fa.cdm.effectMonth')}
            <input
              className="cell-input"
              type="month"
              value={(draft.effectiveMonth || nextMonth(draft.date)).slice(0, 7)}
              onChange={(e) => setDraft({ ...draft, effectiveMonth: e.target.value === '' ? '' : `${e.target.value}-01` })}
            />
          </label>
          {split && (
            <label className="stacked">
              {t('fa.cdm.mode')}
              <select
                className="cell-input"
                value={draft.mode}
                onChange={(e) => setDraft({ ...draft, mode: e.target.value === 'gross' ? 'gross' : 'percent' })}
              >
                <option value="percent">{t('fa.cdm.mode.percent')}</option>
                <option value="gross">{t('fa.cdm.mode.gross')}</option>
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
        <legend>{t(split ? 'fa.cdm.source' : 'fa.cdm.sources')}</legend>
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
                    void addSource();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addSource()}>
                {t('fa.bmf.addAsset')}
              </button>
            </div>
          </div>
        )}
        {draft.sources.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.sources.length > 0 && (
          <table className="simple">
            <tbody>
              {draft.sources.map((a) => {
                const balance = document?.sources.find((s) => s.assetId === a.id);
                return (
                  <tr key={a.id}>
                    <td>
                      <span className="mono">{a.inventoryNumber}</span> {a.name}
                    </td>
                    <td className="num">{balance === undefined ? '' : money(balance.grossValue)}</td>
                    <td>
                      <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, sources: draft.sources.filter((x) => x.id !== a.id) })}>
                        {t('fa.bmf.remove')}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </fieldset>
      {!split && (
        <fieldset disabled={!canSave}>
          <legend>{t('fa.cdm.existing')}</legend>
          <p className="muted small">{t('fa.cdm.existingHint')}</p>
          {draft.existing === null ? (
            canSave && (
              <div className="cols3">
                <label className="stacked">
                  {t('fa.bmf.byNumber')}
                  <input
                    className="cell-input mono"
                    value={targetSearch}
                    maxLength={30}
                    onChange={(e) => setTargetSearch(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' && targetSearch.trim() !== '') {
                        e.preventDefault();
                        void chooseExisting();
                      }
                    }}
                  />
                </label>
                <div className="stacked">
                  <button type="button" className="btn ghost" disabled={busy || targetSearch.trim() === ''} onClick={() => void chooseExisting()}>
                    {t('fa.cdm.chooseExisting')}
                  </button>
                </div>
              </div>
            )
          ) : (
            <p>
              <span className="mono">{draft.existing.inventoryNumber}</span> {draft.existing.name}{' '}
              {canSave && (
                <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, existing: null })}>
                  {t('fa.cdm.newTarget')}
                </button>
              )}
            </p>
          )}
        </fieldset>
      )}
      <fieldset disabled={!canSave}>
        <legend>{t('fa.cdm.targets')}</legend>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.cdm.targetName')}</th>
              {split && (
                <th scope="col" className="num">
                  {t(draft.mode === 'percent' ? 'fa.cdm.percent' : 'fa.mvm.gross')}
                </th>
              )}
              <th scope="col">{t('fa.cdm.location')}</th>
              <th scope="col">{t('fa.cdm.costCenter')}</th>
              <th scope="col" className="num">
                {t('fa.cdm.life')}
              </th>
              {split && <th scope="col" />}
            </tr>
          </thead>
          <tbody>
            {draft.targets.map((x, i) => (
              <tr key={i}>
                <td>
                  {x.keepsSource ? (
                    <span className="muted">{t('fa.cdm.keepsSource')}</span>
                  ) : draft.existing !== null ? (
                    <span>
                      <span className="mono">{draft.existing.inventoryNumber}</span> {draft.existing.name}
                    </span>
                  ) : (
                    <input
                      className="cell-input"
                      value={x.name}
                      maxLength={200}
                      aria-label={t('fa.cdm.targetName')}
                      onChange={(e) => setTarget(i, { name: e.target.value })}
                    />
                  )}
                </td>
                {split && (
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={x.share}
                      aria-label={t(draft.mode === 'percent' ? 'fa.cdm.percent' : 'fa.mvm.gross')}
                      onChange={(e) => setTarget(i, { share: e.target.value })}
                    />
                  </td>
                )}
                <td>
                  <select
                    className="cell-input wide-select"
                    value={x.locationId ?? ''}
                    aria-label={t('fa.cdm.location')}
                    disabled={draft.existing !== null}
                    onChange={(e) => setTarget(i, { locationId: idOf(e.target.value) })}
                  >
                    <option value="">{t('fa.cdm.sameAsSource')}</option>
                    {options.lookups.locations.map((l) => (
                      <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
                    ))}
                  </select>
                </td>
                <td>
                  <select
                    className="cell-input wide-select"
                    value={x.costCenterId ?? ''}
                    aria-label={t('fa.cdm.costCenter')}
                    disabled={draft.existing !== null}
                    onChange={(e) => setTarget(i, { costCenterId: idOf(e.target.value) })}
                  >
                    <option value="">{t('fa.cdm.sameAsSource')}</option>
                    {costCenters.map((c) => (
                      <option key={c.id} value={c.id}>{`${c.code} · ${c.name}`}</option>
                    ))}
                  </select>
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="numeric"
                    value={x.life}
                    maxLength={4}
                    placeholder={t(draft.existing !== null ? 'fa.cdm.lifeKeep' : 'fa.cdm.lifeDefault')}
                    aria-label={t('fa.cdm.life')}
                    onChange={(e) => setTarget(i, { life: e.target.value })}
                  />
                </td>
                {split && (
                  <td>
                    {!x.keepsSource && draft.targets.length > 2 && (
                      <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, targets: draft.targets.filter((_, j) => j !== i) })}>
                        {t('fa.bmf.remove')}
                      </button>
                    )}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
        {split && canSave && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, targets: [...draft.targets, emptyTarget()] })}>
              {t('fa.cdm.addTarget')}
            </button>
            {!draft.targets.some((x) => x.keepsSource) && (
              <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, targets: [emptyTarget(true), ...draft.targets] })}>
                {t('fa.cdm.keepPart')}
              </button>
            )}
            {draft.targets[0]?.keepsSource === true && (
              <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, targets: draft.targets.slice(1) })}>
                {t('fa.cdm.closeSource')}
              </button>
            )}
          </div>
        )}
        <p className="muted small">{t(split ? 'fa.cdm.splitHint' : 'fa.cdm.mergeHint')}</p>
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.cdm.noTransaction')}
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

function RestructureActions({
  document,
  canValidate,
  canCancel,
  canReverse,
}: {
  readonly document: Restructure;
  readonly canValidate: boolean;
  readonly canCancel: boolean;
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
      {document.status === 3 && <p className="muted small">{t(document.restructureKind === SPLIT ? 'fa.cdm.splitDone' : 'fa.cdm.mergeDone')}</p>}
      <div className="actions">
        {document.status === 1 && canCancel && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => restructureApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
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
            onClick={() => void run(() => restructureApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {document.status !== 9 && (
          <PdfButton path={`/api/fixed-assets/restructures/${String(document.id)}/pdf`} fileName="pv-restructurare.pdf" label={t('fa.form.record')} />
        )}
        {document.status === 3 && canReverse && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => restructureApi.reverse(document.id, document.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}
