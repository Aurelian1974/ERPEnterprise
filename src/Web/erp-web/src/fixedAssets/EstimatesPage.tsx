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
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import {
  ESTIMATE,
  ESTIMATE_BEHAVIOR,
  estimateApi,
  estimateErrors,
  nextMonth,
  RECLASS,
  RECLASS_BEHAVIOR,
  RECLASS_CAUSE_CORRECTION,
  RECLASS_CAUSE_RECLASS,
  VALUE_CHANGE_DOCUMENT_TYPE,
  valueChangeApi,
  valueChangeKeys,
  useValueChange,
  useValueChanges,
  type EstimateLineDraft,
  type ImpairmentHeader,
  type ValueChange,
} from './valueChangesApi';

const BOOKS = ['BOOK', 'TAX', 'IFRS'] as const;
const BOOK_BITS: Record<string, number> = { BOOK: 1, TAX: 2, IFRS: 4 };
const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string) => (iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const isEstimateKind = (kind: string) => kind === ESTIMATE || kind === RECLASS;
const kindKey = (kind: string): TextKey => (kind === RECLASS ? 'fa.est.kind.reclass' : 'fa.est.kind.estimate');
const causeKey = (cause: number | null | undefined): TextKey | undefined =>
  cause === RECLASS_CAUSE_RECLASS ? 'fa.est.cause.reclass' : cause === RECLASS_CAUSE_CORRECTION ? 'fa.est.cause.correction' : undefined;
const causeText = (cause: number | null | undefined) => {
  const key = causeKey(cause);
  return key === undefined ? '—' : t(key);
};

/**
 * Mijloace fixe › Estimări și reclasificări (02.15 M4 3.2 și 4.9, pasul M4.6): schimbarea duratei rămase, a metodei sau a valorii reziduale
 * (MVM-DNU; pe fiscal numai durata, în intervalul clasei) și mutarea fișei în altă grupă (MVM-RCL), cu validarea și stornarea.
 */
export function EstimatesPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useValueChanges(status);
  const rows = useMemo(() => (list.data ?? []).filter((x) => isEstimateKind(x.changeKind)), [list.data]);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes('FixedAssets.ValueChange.Create');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faEstimates')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faEstimates')}</h1>
          <div className="sub2">{t('fa.est.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.est.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faEstimates')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && rows.length === 0 && <p className="muted">{t('fa.est.empty')}</p>}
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
                          {t(kindKey(x.changeKind))} · {dateText(x.documentDate)} · {t('fa.mvm.effect', { month: monthText(x.effectiveMonth) })} ·{' '}
                          {t('fa.pif.assets', { count: x.assetCount })}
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
            <EstimateForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <EstimatePanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function EstimatePanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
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
            {t(kindKey(data.changeKind))} · {dateText(data.documentDate)} · {t('fa.mvm.effect', { month: monthText(data.effectiveMonth) })}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {data.status === 1 ? (
        <EstimateForm key={data.rowVersion} document={data} options={options} canSave={canCreate} onSaved={() => undefined} />
      ) : (
        <EstimateLines document={data} options={options} />
      )}
      <EstimateBooks document={data} />
      <EstimateActions
        document={data}
        canCreate={canCreate}
        canValidate={permissions.includes('FixedAssets.ValueChange.Validate')}
        canReverse={permissions.includes('FixedAssets.Operation.Reverse')}
      />
    </div>
  );
}

const nameOf = (items: readonly { id: number | null; code: string; name: string }[], id: number | null | undefined) => {
  const item = items.find((x) => x.id === id);
  return item === undefined ? '—' : `${item.code} · ${item.name}`;
};

/** Liniile documentului validat: la estimare regimul și estimările noi, la reclasificare grupa veche și cea nouă. */
function EstimateLines({ document, options }: { readonly document: ValueChange; readonly options: DocumentOptions }) {
  const reclass = document.changeKind === RECLASS;
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          {reclass ? (
            <>
              <th scope="col">{t('fa.est.oldGroup')}</th>
              <th scope="col">{t('fa.est.newGroup')}</th>
              <th scope="col">{t('fa.est.classification')}</th>
              <th scope="col">{t('fa.est.cause')}</th>
              <th scope="col" className="num">
                {t('fa.mvm.remainingLife')}
              </th>
              <th scope="col" className="num">
                {t('fa.est.taxPriorYears')}
              </th>
            </>
          ) : (
            <>
              <th scope="col">{t('fa.mvm.book')}</th>
              <th scope="col" className="num">
                {t('fa.mvm.remainingLife')}
              </th>
              <th scope="col">{t('fa.est.profile')}</th>
              <th scope="col" className="num">
                {t('fa.est.salvage')}
              </th>
              <th scope="col" className="num">
                {t('fa.est.units')}
              </th>
            </>
          )}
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
            {reclass ? (
              <>
                <td>{nameOf(options.groups, l.oldAssetGroupId ?? l.assetGroupId)}</td>
                <td>{nameOf(options.groups, l.newAssetGroupId)}</td>
                <td>{l.newClassificationId == null ? '—' : nameOf(options.classifications, l.newClassificationId)}</td>
                <td>{causeText(l.reclassCause)}</td>
                <td className="num">{l.remainingLifeMonths ?? '—'}</td>
                <td className="num">{l.taxPriorYearsDifference == null ? '—' : money(l.taxPriorYearsDifference)}</td>
              </>
            ) : (
              <>
                <td>{l.bookCode == null ? '—' : t(`fa.book.${l.bookCode}` as TextKey)}</td>
                <td className="num">{l.remainingLifeMonths ?? '—'}</td>
                <td>{l.newDepreciationProfileId == null ? '—' : nameOf(options.profiles, l.newDepreciationProfileId)}</td>
                <td className="num">{l.newSalvageValue == null ? '—' : money(l.newSalvageValue)}</td>
                <td className="num">{l.newUnitsTotal == null ? '—' : String(l.newUnitsTotal).replace('.', ',')}</td>
              </>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Regimurile fișelor: durata, lunile rămase și valorile curente (planul se recalculează de la luna efectului la validare). */
function EstimateBooks({ document }: { readonly document: ValueChange }) {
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
              {t('fa.est.life')}
            </th>
            <th scope="col" className="num">
              {t('fa.est.remaining')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.gross')}
            </th>
            <th scope="col" className="num">
              {t('fa.mvm.net')}
            </th>
          </tr>
        </thead>
        <tbody>
          {document.books.map((b) => (
            <tr key={`${b.assetId}-${b.bookCode}`}>
              <td className="mono">{numberOf.get(b.assetId) ?? b.assetId}</td>
              <td>{t(`fa.book.${b.bookCode}` as TextKey)}</td>
              <td className="num">{b.usefulLifeMonths}</td>
              <td className="num">{b.remainingMonths}</td>
              <td className="num">{money(b.grossValue)}</td>
              <td className="num">{money(b.netValue)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

const linesOf = (document: ValueChange | undefined): EstimateLineDraft[] =>
  (document?.lines ?? []).map((l) => ({
    assetId: l.assetId,
    inventoryNumber: l.inventoryNumber,
    name: l.assetName,
    bookCode: l.bookCode ?? 'BOOK',
    remainingLife: l.remainingLifeMonths == null ? '' : String(l.remainingLifeMonths),
    profileId: l.newDepreciationProfileId ?? null,
    salvage: l.newSalvageValue == null ? '' : String(l.newSalvageValue),
    units: l.newUnitsTotal == null ? '' : String(l.newUnitsTotal),
    groupId: l.newAssetGroupId ?? null,
    classificationId: l.newClassificationId ?? null,
    cause: l.reclassCause ?? null,
  }));

/** Ciorna estimării (MVM-DNU) sau a reclasificării (MVM-RCL): antetul și, pe fișă, estimările noi ori grupa nouă. */
function EstimateForm({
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
  const transactions = useMemo(
    () => ({
      [ESTIMATE]: options.lookups.transactions.find((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === ESTIMATE_BEHAVIOR),
      [RECLASS]: options.lookups.transactions.find((x) => x.documentType === VALUE_CHANGE_DOCUMENT_TYPE && x.behavior === RECLASS_BEHAVIOR),
    }),
    [options],
  );
  const reasons = useMemo(() => options.reasons.filter((r) => r.kind === 'REASON' && (r.isActive || r.id === document?.reasonId)), [options, document]);
  const groups = useMemo(() => options.groups.filter((g) => g.isActive && [1, 2, 3].includes(g.nature)), [options]);
  const classifications = useMemo(() => options.classifications.filter((c) => c.isSelectable && c.validTo == null), [options]);
  const baseline = useMemo(
    () => ({
      kind: document?.changeKind ?? ESTIMATE,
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
  const reclass = draft.kind === RECLASS;
  const transaction = transactions[reclass ? RECLASS : ESTIMATE];
  const errors = estimateErrors(draft.kind, draft.date, draft.lines);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (index: number, patch: Partial<EstimateLineDraft>) =>
    setDraft({ ...draft, lines: draft.lines.map((l, i) => (i === index ? { ...l, ...patch } : l)) });
  const profilesFor = (book: string) => options.profiles.filter((p) => p.isActive && (p.allowedBooks & (BOOK_BITS[book] ?? 0)) !== 0);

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
            bookCode: 'BOOK',
            remainingLife: '',
            profileId: null,
            salvage: '',
            units: '',
            groupId: null,
            classificationId: null,
            cause: draft.kind === RECLASS ? RECLASS_CAUSE_RECLASS : null,
          },
        ],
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
          ? await estimateApi.create(draft.kind, header, draft.lines)
          : await estimateApi.save(draft.kind, document.id, header, draft.lines, document.rowVersion);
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
            {t('fa.est.kind')}
            <select className="cell-input" value={draft.kind} disabled={document !== undefined} onChange={(e) => setDraft({ ...draft, kind: e.target.value })}>
              <option value={ESTIMATE}>{t('fa.est.kind.estimate')}</option>
              <option value={RECLASS}>{t('fa.est.kind.reclass')}</option>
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
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.est.lines')}</legend>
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
                {reclass ? (
                  <>
                    <th scope="col">{t('fa.est.newGroup')}</th>
                    <th scope="col">{t('fa.est.classification')}</th>
                    <th scope="col">{t('fa.est.cause')}</th>
                    <th scope="col">{t('fa.est.taxRemainingLife')}</th>
                  </>
                ) : (
                  <>
                    <th scope="col">{t('fa.mvm.book')}</th>
                    <th scope="col">{t('fa.mvm.remainingLife')}</th>
                    <th scope="col">{t('fa.est.profile')}</th>
                    <th scope="col">{t('fa.est.salvage')}</th>
                    <th scope="col">{t('fa.est.units')}</th>
                  </>
                )}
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
                  {reclass ? (
                    <>
                      <td>
                        <select
                          className="cell-input"
                          value={l.groupId ?? ''}
                          aria-label={t('fa.est.newGroup')}
                          onChange={(e) => setLine(i, { groupId: idOf(e.target.value) })}
                        >
                          <option value="">—</option>
                          {groups.map((g) => (
                            <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <select
                          className="cell-input"
                          value={l.classificationId ?? ''}
                          aria-label={t('fa.est.classification')}
                          onChange={(e) => setLine(i, { classificationId: idOf(e.target.value) })}
                        >
                          <option value="">{t('fa.est.keepClassification')}</option>
                          {classifications.map((c) => (
                            <option key={c.id} value={c.id}>{`${c.code} · ${c.name}`}</option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <select
                          className="cell-input"
                          value={l.cause ?? ''}
                          aria-label={t('fa.est.cause')}
                          onChange={(e) => setLine(i, { cause: idOf(e.target.value), remainingLife: '' })}
                        >
                          <option value="">—</option>
                          <option value={RECLASS_CAUSE_RECLASS}>{t('fa.est.cause.reclass')}</option>
                          <option value={RECLASS_CAUSE_CORRECTION}>{t('fa.est.cause.correction')}</option>
                        </select>
                      </td>
                      <td>
                        <input
                          className="cell-input num"
                          inputMode="numeric"
                          value={l.remainingLife}
                          disabled={l.cause !== RECLASS_CAUSE_CORRECTION}
                          placeholder={t('fa.est.unchanged')}
                          aria-label={t('fa.est.taxRemainingLife')}
                          onChange={(e) => setLine(i, { remainingLife: e.target.value })}
                        />
                      </td>
                    </>
                  ) : (
                    <>
                      <td>
                        <select
                          className="cell-input"
                          value={l.bookCode}
                          aria-label={t('fa.mvm.book')}
                          onChange={(e) =>
                            setLine(i, e.target.value === 'TAX' ? { bookCode: e.target.value, profileId: null, salvage: '' } : { bookCode: e.target.value })
                          }
                        >
                          {BOOKS.map((b) => (
                            <option key={b} value={b}>
                              {t(`fa.book.${b}` as TextKey)}
                            </option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <input
                          className="cell-input num"
                          inputMode="numeric"
                          value={l.remainingLife}
                          aria-label={t('fa.mvm.remainingLife')}
                          onChange={(e) => setLine(i, { remainingLife: e.target.value })}
                        />
                      </td>
                      <td>
                        <select
                          className="cell-input"
                          value={l.profileId ?? ''}
                          disabled={l.bookCode === 'TAX'}
                          aria-label={t('fa.est.profile')}
                          onChange={(e) => setLine(i, { profileId: idOf(e.target.value) })}
                        >
                          <option value="">{t('fa.est.unchanged')}</option>
                          {profilesFor(l.bookCode).map((p) => (
                            <option key={p.id} value={p.id ?? ''}>{`${p.code} · ${p.name}`}</option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={l.salvage}
                          disabled={l.bookCode === 'TAX'}
                          placeholder={t('fa.est.unchanged')}
                          aria-label={t('fa.est.salvage')}
                          onChange={(e) => setLine(i, { salvage: e.target.value })}
                        />
                      </td>
                      <td>
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={l.units}
                          placeholder={t('fa.est.unchanged')}
                          aria-label={t('fa.est.units')}
                          title={t('fa.est.unitsHint')}
                          onChange={(e) => setLine(i, { units: e.target.value })}
                        />
                      </td>
                    </>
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
        <p className="muted small">{t(reclass ? 'fa.est.reclassHint' : 'fa.est.estimateHint')}</p>
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.est.noTransaction')}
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

function EstimateActions({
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
      {document.status === 3 && document.changeKind === RECLASS && <p className="muted small">{t('fa.mvm.noteHint')}</p>}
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
