import { useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage, withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { decimalOf, decimalOrNull, decimalText, quantityText } from '../format/money';
import { dateText } from '../sales/salesApi';
import {
  AssetLineFields,
  emptyLine,
  lineErrors,
  lineFields,
  money,
  ReversePanel,
  useDocumentOptions,
  type AssetLineDraft,
  type DocumentOptions,
} from './DocumentParts';
import {
  faDocumentApi,
  faDocumentKeys,
  useConstruction,
  useConstructions,
  useConstructionStockIssues,
  usePendingIntakes,
  type Construction,
} from './documentsApi';
import { parseAmount } from './fixedAssetsApi';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';
import { useDraftGuard } from '../components/useDraftGuard';
import { useDocumentAction, useServerAction } from '../components/useServerAction';

const STATUSES = [1, 2, 3, 9] as const;
const statusKey = (status: number) => `fa.inc.status.${status}` as TextKey;
const statusPill = (status: number) => (status === 1 ? 'pill ok' : status === 2 ? 'pill warn' : status === 3 ? 'pill violet' : 'pill off');
const METHODS = [1, 2, 3] as const;

/** Mijloace fixe › Investiții în curs (m2-05): lista investitiilor, fisa cu costurile, manopera, dobanda, facturile din coada, bonurile de consum si decontarea pe fise noi. */
export function ConstructionsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(1);
  const list = useConstructions(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('FixedAssets.Construction.Manage') ?? false;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faConstructions')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faConstructions')}</h1>
          <div className="sub2">{t('fa.inc.subtitle')}</div>
        </div>
        {canManage && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.inc.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faConstructions')}>
          <div className="chips-row">
            {[undefined, ...STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(statusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.inc.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.inc.construction')}</th>
                  <th scope="col" className="num">
                    {t('fa.inc.accumulated')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.inc.remaining')}
                  </th>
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
                          <span className="mono">{x.number}</span> {x.name}
                        </button>
                        <div className="muted small">
                          {x.projectCode} · {dateText(x.startDate)} <span className={statusPill(x.status)}>{t(statusKey(x.status))}</span>
                        </div>
                      </td>
                      <td className="num">{money(x.accumulatedAmount)}</td>
                      <td className="num">{money(x.remainingAmount)}</td>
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
          ) : creating ? (
            <ConstructionForm key="new" construction={undefined} options={options.data} canSave={canManage} onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.inc.select')}</p>
          ) : (
            <ConstructionPanel key={selected} id={selected} options={options.data} canManage={canManage} />
          )}
        </section>
      </div>
    </div>
  );
}

function ConstructionPanel({ id, options, canManage }: { readonly id: number; readonly options: DocumentOptions; readonly canManage: boolean }) {
  const construction = useConstruction(id);
  if (construction.data === undefined) {
    return construction.isError ? (
      <LoadError message={construction.error.message} onRetry={() => void construction.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = construction.data;
  const open = data.status === 1 || data.status === 2;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            <span className="mono">{data.number}</span> {data.name} <span className={statusPill(data.status)}>{t(statusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {data.assetGroupCode} · {data.projectCode} {data.projectName} · {dateText(data.startDate)}
          </div>
          <div className="chips-row">
            <span className="chip static">
              {t('fa.inc.budget')}: {money(data.budget)}
            </span>
            <span className="chip static">
              {t('fa.inc.accumulated')}: {money(data.accumulatedAmount)}
            </span>
            <span className="chip static">
              {t('fa.inc.settled')}: {money(data.settledAmount)}
            </span>
            <span className="chip static">
              {t('fa.inc.remaining')}: {money(data.remainingAmount)}
            </span>
            {data.ifrsOnlyAmount !== '0.00' && (
              <span className="chip static">{t('fa.inc.ifrsInterest', { amount: money(data.ifrsOnlyAmount), settled: money(data.ifrsOnlySettled) })}</span>
            )}
            {data.budgetExceeded && <span className="pill warn">{t('fa.inc.overBudget')}</span>}
          </div>
        </div>
      </div>
      <ConstructionForm construction={data} options={options} canSave={canManage && open} onSaved={() => undefined} />
      <CostsTable construction={data} canManage={canManage && open} />
      {canManage && open && (
        <>
          <LaborForm construction={data} options={options} />
          <InterestForm construction={data} options={options} />
          <InvoicesForm construction={data} options={options} />
          <StockIssuesForm construction={data} options={options} />
          {data.remainingAmount !== '0.00' && <SettleForm construction={data} options={options} />}
        </>
      )}
      {canManage && data.status === 1 && data.costs.every((c) => c.status !== 2) && <CancelConstruction construction={data} />}
    </div>
  );
}

interface HeaderDraft {
  readonly name: string;
  readonly startDate: string;
  readonly assetGroupId: number | null;
  readonly projectId: number | null;
  readonly targetAssetGroupId: number | null;
  readonly budget: string;
  readonly notes: string;
}

function ConstructionForm({
  construction,
  options,
  canSave,
  onSaved,
}: {
  readonly construction: Construction | undefined;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo<HeaderDraft>(
    () => ({
      name: construction?.name ?? '',
      startDate: construction?.startDate ?? todayIso(),
      assetGroupId: construction?.assetGroupId ?? options.groups.find((g) => g.nature === 4 && g.isActive)?.id ?? null,
      projectId: construction?.projectId ?? null,
      targetAssetGroupId: construction?.targetAssetGroupId ?? null,
      budget: construction?.budget == null ? '' : decimalText(construction.budget),
      notes: construction?.notes ?? '',
    }),
    [construction, options.groups],
  );
  // Costurile adaugate mai jos schimba versiunea investitiei; antetul scris si nesalvat ramane (UI-18).
  const { draft, isDirty, set, version, saved: keep } = useMergedDraft<HeaderDraft>(baseline, construction?.rowVersion ?? null);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const budget = draft.budget.trim() === '' ? null : parseAmount(draft.budget);
  const invalid = draft.name.trim() === '' || draft.assetGroupId === null || draft.projectId === null || budget === undefined;
  const projects = options.lookups.dimensions.filter((d) => d.dimensionType === 'PROJECT');

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    try {
      const saved = await faDocumentApi.saveConstruction({
        id: construction?.id ?? null,
        name: draft.name.trim(),
        startDate: draft.startDate,
        assetGroupId: draft.assetGroupId ?? 0,
        projectId: draft.projectId ?? 0,
        targetAssetGroupId: draft.targetAssetGroupId,
        targetClassificationId: construction?.targetClassificationId ?? null,
        budget: decimalOrNull(budget),
        notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
        rowVersion: version,
      });
      keep(draft, saved.rowVersion);
      await queryClient.invalidateQueries({ queryKey: faDocumentKeys.constructions });
      notify(t('fa.doc.saved'));
      onSaved(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  });

  return (
    <fieldset disabled={!canSave}>
      <legend>{construction === undefined ? t('fa.inc.newTitle') : t('fa.doc.header')}</legend>
      <div className="cols3">
        <label className="stacked">
          {t('fa.asset.name')}
          <input className="cell-input" value={draft.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('fa.inc.startDate')}
          <DateInput value={draft.startDate} required onChange={(value) => set({ startDate: value })} aria-label={t('fa.inc.startDate')} />
        </label>
        <label className="stacked">
          {t('fa.doc.group')}
          <select
            className="cell-input"
            value={draft.assetGroupId ?? ''}
            onChange={(e) => set({ assetGroupId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.select')}</option>
            {options.groups
              .filter((g) => g.nature === 4)
              .map((g) => (
                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.inc.project')}
          <select
            className="cell-input"
            value={draft.projectId ?? ''}
            onChange={(e) => set({ projectId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('common.select')}</option>
            {projects.map((p) => (
              <option key={p.id} value={p.id}>{`${p.code} · ${p.name}`}</option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.inc.targetGroup')}
          <select
            className="cell-input"
            value={draft.targetAssetGroupId ?? ''}
            onChange={(e) => set({ targetAssetGroupId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">—</option>
            {options.groups
              .filter((g) => [1, 2, 3].includes(g.nature))
              .map((g) => (
                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.inc.budget')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={draft.budget}
            aria-invalid={budget === undefined}
            onChange={(e) => set({ budget: e.target.value })}
          />
        </label>
      </div>
      <label className="stacked">
        {t('fa.asset.notes')}
        <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => set({ notes: e.target.value })} />
      </label>
      {canSave && (
        <>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={(!isDirty && construction !== undefined) || saving || invalid} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </fieldset>
  );
}

function CancelConstruction({ construction }: { readonly construction: Construction }) {
  const { busy, error, run } = useDocumentAction(['fixed-assets']);
  return (
    <>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn ghost"
          disabled={busy}
          onClick={() => {
            if (window.confirm(t('fa.doc.cancelConfirm'))) {
              void run(() => faDocumentApi.cancelConstruction(construction.id, construction.rowVersion), 'fa.doc.cancelled');
            }
          }}
        >
          {t('fa.inc.cancel')}
        </button>
      </div>
    </>
  );
}

const costKindKey = (kind: number) => `fa.inc.costKind.${kind}` as TextKey;

function CostsTable({ construction, canManage }: { readonly construction: Construction; readonly canManage: boolean }) {
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [reversing, setReversing] = useState<number | undefined>();
  return (
    <fieldset>
      <legend>{t('fa.inc.costs')}</legend>
      {construction.costs.length === 0 ? (
        <p className="muted">{t('fa.inc.noCosts')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.asset.document')}</th>
              <th scope="col">{t('fa.asset.date')}</th>
              <th scope="col">{t('fa.inc.description')}</th>
              <th scope="col" className="num">
                {t('fa.inc.amount')}
              </th>
              {canManage && (
                <th scope="col">
                  <span className="sr-only">{t('fa.pending.actions')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {construction.costs.map((c) => (
              <tr key={c.id} className={c.status === 3 ? 'inactive' : undefined}>
                <td>
                  {c.transactionCode} {c.sourceDocumentRef ?? ''}
                  <div className="muted small">
                    {t(costKindKey(c.costKind))}
                    {c.ifrsOnly && ` · ${t('fa.inc.ifrsOnly')}`}
                  </div>
                </td>
                <td>{dateText(c.costDate)}</td>
                <td>
                  {c.description ?? c.partnerName ?? '—'}
                  {c.status === 3 && (
                    <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(c.reversalDate), reason: c.reversalReason ?? '' })}</div>
                  )}
                </td>
                <td className="num">{money(c.amount)}</td>
                {canManage && (
                  <td>
                    {c.status === 2 && reversing !== c.id && (
                      <button type="button" className="btn ghost" onClick={() => setReversing(c.id)}>
                        {t('fa.doc.reverse')}
                      </button>
                    )}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {reversing !== undefined && (
        <ReversePanel
          busy={busy}
          label="fa.inc.reverseCost"
          onReverse={(reason, date) =>
            void run(() => faDocumentApi.reverseCost(reversing, reason, date), 'fa.doc.reversed').then((ok) => ok && setReversing(undefined))
          }
        />
      )}
      <ErrorBanner message={error} />
    </fieldset>
  );
}

/** Dobanda capitalizabila (M2.5b): cu politica firmei si in BOOK („231.INV = 722”, cu centrul de cost), altfel doar in IFRS; serverul alege dupa setari. */
function InterestForm({ construction, options }: { readonly construction: Construction; readonly options: DocumentOptions }) {
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [date, setDate] = useState(todayIso());
  const [amount, setAmount] = useState('');
  const [costCenterId, setCostCenterId] = useState<number | null>(null);
  const [description, setDescription] = useState('');
  const guard = useDraftGuard([date, amount, costCenterId, description]);
  const value = parseAmount(amount);
  return (
    <fieldset>
      <legend>{t('fa.inc.interest')}</legend>
      <p className="muted small">{t('fa.inc.interestHelp')}</p>
      <div className="cols3">
        <label className="stacked">
          {t('fa.asset.date')}
          <DateInput value={date} required onChange={setDate} aria-label={t('fa.asset.date')} />
        </label>
        <label className="stacked">
          {t('fa.inc.amount')}
          <input className="cell-input num" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="stacked">
          {t('fa.asset.costCenter')}
          <select className="cell-input" value={costCenterId ?? ''} onChange={(e) => setCostCenterId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('common.select')}</option>
            {options.lookups.dimensions
              .filter((d) => d.dimensionType === 'COST_CENTER')
              .map((d) => (
                <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
              ))}
          </select>
        </label>
      </div>
      <label className="stacked">
        {t('fa.inc.description')}
        <input className="cell-input" value={description} maxLength={300} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || value === undefined || value <= 0}
          onClick={() =>
            void run(
              () =>
                faDocumentApi.addInterest({
                  constructionId: construction.id,
                  costDate: date,
                  amount: decimalOf(value ?? 0),
                  costCenterId,
                  description: description.trim() === '' ? null : description.trim(),
                }),
              'fa.inc.interestAdded',
              () => {
                setAmount('');
                setDescription('');
                guard.markClean();
              },
            )
          }
        >
          {t('fa.inc.addInterest')}
        </button>
      </div>
    </fieldset>
  );
}

/** Manopera si regia proprie a lunii: „231.INV = 722”, cu centrul de cost. */
function LaborForm({ construction, options }: { readonly construction: Construction; readonly options: DocumentOptions }) {
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [date, setDate] = useState(todayIso());
  const [amount, setAmount] = useState('');
  const [costCenterId, setCostCenterId] = useState<number | null>(null);
  const [description, setDescription] = useState('');
  const guard = useDraftGuard([date, amount, costCenterId, description]);
  const value = parseAmount(amount);
  return (
    <fieldset>
      <legend>{t('fa.inc.labor')}</legend>
      <div className="cols3">
        <label className="stacked">
          {t('fa.asset.date')}
          <DateInput value={date} required onChange={setDate} aria-label={t('fa.asset.date')} />
        </label>
        <label className="stacked">
          {t('fa.inc.amount')}
          <input className="cell-input num" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="stacked">
          {t('fa.asset.costCenter')}
          <select className="cell-input" value={costCenterId ?? ''} onChange={(e) => setCostCenterId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('common.select')}</option>
            {options.lookups.dimensions
              .filter((d) => d.dimensionType === 'COST_CENTER')
              .map((d) => (
                <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
              ))}
          </select>
        </label>
      </div>
      <label className="stacked">
        {t('fa.inc.description')}
        <input className="cell-input" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || value === undefined || value <= 0 || costCenterId === null}
          onClick={() =>
            void run(
              () =>
                faDocumentApi.addLabor({
                  constructionId: construction.id,
                  costDate: date,
                  amount: decimalOf(value ?? 0),
                  costCenterId: costCenterId ?? 0,
                  description: description.trim() === '' ? null : description.trim(),
                }),
              'fa.inc.laborAdded',
              () => {
                setAmount('');
                setDescription('');
                guard.markClean();
              },
            )
          }
        >
          {t('fa.inc.addLabor')}
        </button>
      </div>
    </fieldset>
  );
}

/** „Adaugă la investiție”: liniile de investitie din coada (Kind 2) ale proiectului investitiei, cu tot restul. */
function InvoicesForm({ construction, options }: { readonly construction: Construction; readonly options: DocumentOptions }) {
  const queue = usePendingIntakes();
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [chosen, setChosen] = useState<ReadonlySet<number>>(new Set());
  const lines = (queue.data ?? []).filter((l) => l.kind === 2 && l.projectId === construction.projectId);
  const checked = lines.filter((l) => chosen.has(l.lineId));
  const guard = useUnsavedChanges(checked.length > 0);
  const transaction = options.lookups.transactions.find((x) => x.documentType === 'FixedAssets.ConstructionCost' && x.behavior === 'Construction.AddInvoice');
  if (lines.length === 0 || transaction === undefined) {
    return null;
  }
  return (
    <fieldset>
      <legend>{t('fa.inc.invoices')}</legend>
      <table className="simple">
        <tbody>
          {lines.map((l) => (
            <tr key={l.lineId}>
              <td>
                <input
                  type="checkbox"
                  checked={chosen.has(l.lineId)}
                  aria-label={t('fa.pending.pickLine', { number: l.invoiceNumber })}
                  onChange={(e) => {
                    const next = new Set(chosen);
                    if (e.target.checked) {
                      next.add(l.lineId);
                    } else {
                      next.delete(l.lineId);
                    }
                    setChosen(next);
                  }}
                />
              </td>
              <td>
                {l.invoiceNumber}
                <div className="muted small">
                  {dateText(l.invoiceDate)} · {l.partnerName}
                </div>
              </td>
              <td>{l.variantName}</td>
              <td className="num">{money(l.valueRon)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || chosen.size === 0}
          onClick={() =>
            void run(
              () =>
                withShownRows(
                  faDocumentApi.addInvoices({
                    constructionId: construction.id,
                    transactionTypeId: transaction.id,
                    lines: checked.map((l) => ({ invoiceId: l.invoiceId, invoiceLineId: l.lineId, qty: l.remainingQty })),
                  }),
                  checked,
                  (l) => `${l.invoiceNumber}, ${l.variantName}`,
                ),
              'fa.inc.invoicesAdded',
              () => {
                setChosen(new Set());
                guard.markClean();
              },
            )
          }
        >
          {t('fa.inc.addInvoices')}
        </button>
      </div>
    </fieldset>
  );
}

/** Bonurile de consum validate pe proiectul investitiei (INC-BC): materialele contate deja „231.INV = 3xx”; adaugarea nu mai face nota, doar acumuleaza costul. */
function StockIssuesForm({ construction, options }: { readonly construction: Construction; readonly options: DocumentOptions }) {
  const queue = useConstructionStockIssues(construction.id);
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [picked, setPicked] = useState<ReadonlyMap<number, string>>(new Map());
  const lines = queue.data ?? [];
  const guard = useUnsavedChanges(lines.some((l) => picked.has(l.lineId)));
  const transaction = options.lookups.transactions.find(
    (x) => x.documentType === 'FixedAssets.ConstructionCost' && x.behavior === 'Construction.AddStockIssue',
  );
  if (lines.length === 0 || transaction === undefined) {
    return null;
  }
  const chosen = lines.flatMap((l) => (picked.has(l.lineId) ? [{ line: l, qty: parseAmount(picked.get(l.lineId) ?? '') ?? 0 }] : []));
  return (
    <fieldset>
      <legend>{t('fa.inc.stockIssues')}</legend>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">
              <span className="sr-only">{t('fa.pending.actions')}</span>
            </th>
            <th scope="col">{t('fa.asset.document')}</th>
            <th scope="col">{t('fa.inc.material')}</th>
            <th scope="col" className="num">
              {t('fa.inc.remainingQty')}
            </th>
            <th scope="col" className="num">
              {t('fa.inc.amount')}
            </th>
            <th scope="col" className="num">
              {t('fa.inc.qtyToAdd')}
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.lineId}>
              <td>
                <input
                  type="checkbox"
                  checked={picked.has(l.lineId)}
                  aria-label={t('fa.inc.pickStockIssue', { number: l.number, line: l.lineNumber })}
                  onChange={(e) => {
                    const next = new Map(picked);
                    if (e.target.checked) {
                      next.set(l.lineId, decimalText(l.remainingQty));
                    } else {
                      next.delete(l.lineId);
                    }
                    setPicked(next);
                  }}
                />
              </td>
              <td>
                {l.number}
                <div className="muted small">
                  {dateText(l.documentDate)}
                  {l.warehouseCode ? ` · ${l.warehouseCode}` : ''}
                </div>
              </td>
              <td>
                {l.variantCode} · {l.itemName}
              </td>
              <td className="num">{quantityText(l.remainingQty)}</td>
              <td className="num">{money(l.remainingAmount)}</td>
              <td className="num">
                {picked.has(l.lineId) && (
                  <input
                    className="num"
                    inputMode="decimal"
                    value={picked.get(l.lineId)}
                    aria-label={t('fa.inc.qtyToAdd')}
                    aria-invalid={chosen.some((c) => c.line === l && c.qty <= 0)}
                    onChange={(e) => setPicked(new Map(picked).set(l.lineId, e.target.value))}
                  />
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || chosen.length === 0 || chosen.some((c) => c.qty <= 0)}
          onClick={() =>
            void run(
              () =>
                withShownRows(
                  faDocumentApi.addStockIssues({
                    constructionId: construction.id,
                    transactionTypeId: transaction.id,
                    lines: chosen.map(({ line, qty }) => ({ documentId: line.documentId, lineId: line.lineId, qty: decimalOf(qty) })),
                  }),
                  chosen,
                  ({ line }) => `${line.number}, ${line.variantCode}`,
                ),
              'fa.inc.stockIssuesAdded',
              () => {
                setPicked(new Map());
                guard.markClean();
              },
            )
          }
        >
          {t('fa.inc.addInvoices')}
        </button>
      </div>
    </fieldset>
  );
}

interface SettleLine {
  readonly line: AssetLineDraft;
  readonly share: string;
}

/** Decontarea (MFI-INC): fisele noi cu partea fiecareia dupa metoda; serverul repartizeaza si creeaza ciorna de intrare, completata apoi in ecranul intrarii. */
function SettleForm({ construction, options }: { readonly construction: Construction; readonly options: DocumentOptions }) {
  const exclusive = useExclusive();
  const navigate = useNavigate();
  const { busy, error, run } = useServerAction(['fixed-assets']);
  const [date, setDate] = useState(todayIso());
  const [method, setMethod] = useState<number>(1);
  const [amount, setAmount] = useState('');
  const [commission, setCommission] = useState(false);
  const [lines, setLines] = useState<readonly SettleLine[]>([{ line: emptyLine(construction.targetAssetGroupId), share: '100' }]);
  const guard = useDraftGuard([date, method, amount, commission, lines]);
  const partial = amount.trim() === '' ? null : parseAmount(amount);
  const invalid =
    partial === undefined ||
    lines.some(
      (l) => Object.keys(lineErrors(l.line, options.classifications)).length > 0 || parseAmount(l.share) === undefined || (parseAmount(l.share) ?? 0) <= 0,
    );
  const setLine = (index: number, patch: Partial<SettleLine>) => setLines(lines.map((l, i) => (i === index ? { ...l, ...patch } : l)));

  const settle = exclusive(async () => {
    let intakeId: number | undefined;
    const action = async () => {
      const saved = await faDocumentApi.settle({
        constructionId: construction.id,
        documentDate: date,
        method,
        amount: decimalOrNull(partial),
        commissionImmediately: commission,
        notes: null,
        transactionTypeId: null,
        lines: lines.map((l) => ({
          ...lineFields(l.line, options.classifications),
          share: decimalOf(parseAmount(l.share) ?? 0),
          departmentId: null,
          books: null,
        })),
      });
      intakeId = saved.id;
    };
    if ((await run(action, 'fa.inc.settledDone', guard.markClean)) && intakeId !== undefined) {
      void navigate(`/mijloace-fixe/intrari?id=${intakeId}`);
    }
  });

  return (
    <fieldset>
      <legend>{t('fa.inc.settle')}</legend>
      <div className="cols3">
        <label className="stacked">
          {t('fa.doc.documentDate')}
          <DateInput value={date} required onChange={setDate} aria-label={t('fa.doc.documentDate')} />
        </label>
        <label className="stacked">
          {t('fa.inc.method')}
          <select className="cell-input" value={method} onChange={(e) => setMethod(Number(e.target.value))}>
            {METHODS.map((m) => (
              <option key={m} value={m}>
                {t(`fa.inc.method.${m}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.inc.partialAmount')}
          <input
            className="cell-input num"
            inputMode="decimal"
            value={amount}
            placeholder={money(construction.remainingAmount)}
            aria-invalid={partial === undefined}
            onChange={(e) => setAmount(e.target.value)}
          />
        </label>
      </div>
      <label className="check inline">
        <input type="checkbox" checked={commission} onChange={(e) => setCommission(e.target.checked)} />
        {t('fa.intake.commission')}
      </label>
      {lines.map((l, i) => (
        <fieldset key={i}>
          <legend>{t('fa.inc.newAsset', { number: i + 1 })}</legend>
          <AssetLineFields
            draft={l.line}
            options={options}
            disabled={false}
            idPrefix={`fa-settle-${i}`}
            onChange={(line) => setLine(i, { line })}
            extra={
              <label className="stacked">
                {t(`fa.inc.share.${method}` as TextKey)}
                <input className="cell-input num" inputMode="decimal" value={l.share} onChange={(e) => setLine(i, { share: e.target.value })} />
              </label>
            }
          />
          {lines.length > 1 && (
            <button type="button" className="btn ghost" onClick={() => setLines(lines.filter((_, j) => j !== i))}>
              {t('fa.intake.removeLine')}
            </button>
          )}
        </fieldset>
      ))}
      <p className="muted small">{t('fa.inc.settleHelp')}</p>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" onClick={() => setLines([...lines, { line: emptyLine(construction.targetAssetGroupId), share: '' }])}>
          {t('fa.inc.addAsset')}
        </button>
        <button type="button" className="btn primary" disabled={busy || invalid} onClick={() => void settle()}>
          {t('fa.inc.settleAction')}
        </button>
      </div>
    </fieldset>
  );
}
