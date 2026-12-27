import { decimalOf, decimalOrNull } from '../format/money';
import { useState } from 'react';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useExclusive } from '../components/useExclusive';
import { todayIso } from '../format/date';
import { VariantPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';
import {
  CHANGE_METHODS,
  CHANGE_STATUSES,
  ChangeMethod,
  ChangeStatus,
  usePriceVariations,
  shownVariation,
  pricingApi,
  pricingKeys,
  usePriceChange,
  usePriceChanges,
  usePriceLists,
  useRoundingRules,
  type PriceChange,
  type PriceChangeLine,
} from './pricingApi';

const statusPill: Record<number, string> = { 1: 'pill', 2: 'pill warn', 3: 'pill info', 4: 'pill ok', 9: 'pill off' };

/** Vânzări › Prețuri › Modificări de preț (02.03, V2 3.3; macheta v2-02): pregătire, calculul rândurilor, trimitere, aprobare și anulare. */
export function PriceChangesPage() {
  const [status, setStatus] = useState<number | undefined>();
  const changes = usePriceChanges(undefined, status);
  const user = useCurrentUser();
  const canPrepare = user.data?.permissions.includes('Sales.PriceChange.Prepare') ?? false;
  const rows = changes.data ?? [];
  const {
    selected,
    current: currentId,
    select,
    set,
  } = useGuardedSelection<number, 'new'>(
    rows.map((c) => c.id),
    NEW_MODE,
  );

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesPriceChanges')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesPriceChanges')}</h1>
          <div className="sub2">{t('sales.pc.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesPriceChanges')}>
          <div className="toolbar">
            <select
              className="chip"
              aria-label={t('sales.pc.status')}
              value={status ?? ''}
              onChange={(e) => setStatus(e.target.value === '' ? undefined : Number(e.target.value))}
            >
              <option value="">{t('sales.pc.allStatuses')}</option>
              {CHANGE_STATUSES.map((s) => (
                <option key={s} value={s}>
                  {t(`sales.pc.status.${s}` as TextKey)}
                </option>
              ))}
            </select>
            {canPrepare && (
              <button type="button" className="btn ghost" onClick={() => void select('new')}>
                {t('sales.pc.add')}
              </button>
            )}
          </div>
          {changes.isError && <LoadError message={errorText(changes.error)} onRetry={() => void changes.refetch()} />}
          {changes.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.pc.empty')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <tbody>
                {rows.map((c) => (
                  <tr key={c.id} className={c.id === currentId ? 'current' : ''} onClick={() => void select(c.id)}>
                    <td>
                      <button type="button" className="link-button" aria-current={c.id === currentId} onClick={() => void select(c.id)}>
                        {c.number}
                      </button>
                      <span className={statusPill[c.status] ?? 'pill'}>{t(`sales.pc.status.${c.status}` as TextKey)}</span>
                      <div className="muted small">
                        {c.name} · {c.priceListCode} · {dateText(c.effectiveFrom)}
                        {c.effectiveTo == null ? '' : ` – ${dateText(c.effectiveTo)}`}
                      </div>
                    </td>
                    <td className="num">{t('sales.pc.rows', { count: c.lineCount })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card">
          {selected === 'new' ? (
            <ChangeEditor key="new" change={undefined} onSaved={set} />
          ) : currentId === undefined ? (
            <p className="muted">{t('sales.pc.pick')}</p>
          ) : (
            <ChangeLoader key={currentId} id={currentId} onSaved={set} />
          )}
        </section>
      </div>
    </div>
  );
}

function ChangeLoader({ id, onSaved }: { readonly id: number; readonly onSaved: (id: number) => void }) {
  const change = usePriceChange(id);
  if (change.isLoadingError) return <LoadError message={errorText(change.error)} onRetry={() => void change.refetch()} />;
  if (change.data === undefined) return <p className="muted">{t('app.loading')}</p>;
  return <ChangeEditor change={change.data} onSaved={onSaved} />;
}

interface Row {
  readonly key: string;
  readonly itemVariantId: number | null;
  readonly itemId: number | null;
  readonly label: string;
  readonly minQty: string;
  readonly oldPrice: string | null;
  readonly calculatedPrice: string | null;
  readonly newPrice: string;
  readonly minPrice: string | null;
  readonly isExcluded: boolean;
  /** Prețul și variația primite de la server; un preț corectat își cere variația din nou. */
  readonly served?: { readonly newPrice: string; readonly changePct: string | null; readonly isExcluded: boolean };
}

const rowOf = (l: PriceChangeLine, i: number): Row => ({
  key: `${l.itemVariantId ?? 0}-${l.itemId ?? 0}-${l.minQty}-${i}`,
  itemVariantId: l.itemVariantId,
  itemId: l.itemId,
  label: l.itemVariantId == null ? `${l.itemCode} · ${l.itemName} (${t('sales.pl.model')})` : `${l.variantCode ?? ''} · ${l.variantName ?? ''}`,
  minQty: l.minQty,
  oldPrice: l.oldPrice,
  calculatedPrice: l.calculatedPrice,
  newPrice: numberText(l.newPrice),
  minPrice: l.minPrice,
  isExcluded: l.isExcluded,
  served: { newPrice: numberText(l.newPrice), changePct: l.changePct ?? null, isExcluded: l.isExcluded },
});

function ChangeEditor({
  change,
  onSaved,
}: {
  readonly change: { header: PriceChange; lines: PriceChangeLine[] } | undefined;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canPrepare = permissions.includes('Sales.PriceChange.Prepare');
  const canApprove = permissions.includes('Sales.PriceChange.Approve');
  const lists = usePriceLists();
  const rules = useRoundingRules();
  const h = change?.header;
  const initial = {
    priceListId: h?.priceListId ?? (null as number | null),
    name: h?.name ?? '',
    effectiveFrom: h?.effectiveFrom ?? todayIso(),
    temporary: h?.effectiveTo != null,
    effectiveTo: h?.effectiveTo ?? (null as string | null),
    method: h?.method ?? ChangeMethod.percent,
    value: numberText(h?.value),
    sourcePriceListId: h?.sourcePriceListId ?? (null as number | null),
    roundingRuleId: h?.roundingRuleId ?? (null as number | null),
    filterItemId: h?.filterItemId ?? (null as number | null),
    notes: h?.notes ?? '',
    rows: (change?.lines ?? []).map(rowOf),
  };
  const draft = h === undefined || h.status === ChangeStatus.draft;
  const editable = canPrepare && draft;
  const { draft: d, isDirty: dirty, set, version, saved: keepSaved, acted, reset } = useMergedDraft(initial, h?.rowVersion ?? null, undefined, editable);
  const { rows } = d;
  const setRows = (next: Row[]) => set({ rows: next });
  const [adding, setAdding] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [error, setError] = useState<string | undefined>();
  useDraftGuard(adding?.id);
  // Ajustare la randare (UI-19): dupa ce altcineva aproba modificarea, randul in curs de adaugare nu mai are buton, deci nu mai e pazit.
  if (!editable && adding !== undefined) setAdding(undefined);
  const value = optionalNumber(d.value);
  const needsValue = d.method !== ChangeMethod.newPrice;
  const valueInvalid = needsValue && (value === null || Number.isNaN(value));
  const rowInvalid = rows.some((r) => {
    const p = parseNumber(r.newPrice);
    return Number.isNaN(p) || p < 0;
  });
  const list = lists.data?.find((l) => l.id === d.priceListId);
  const invalid =
    d.priceListId === null ||
    d.name.trim() === '' ||
    d.effectiveFrom === '' ||
    (d.temporary && d.effectiveTo === null) ||
    valueInvalid ||
    (d.method === ChangeMethod.copy && d.sourcePriceListId === null) ||
    rowInvalid;

  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: pricingKeys.all });
  };
  const fail = (e: unknown) => {
    const message = errorText(e);
    setError(message);
    notify(message, 'error');
  };

  const calculate = exclusive(async () => {
    if (d.priceListId === null) return;
    setError(undefined);
    try {
      const lines = await pricingApi.preview({
        priceListId: d.priceListId,
        effectiveFrom: d.effectiveFrom,
        method: d.method,
        value: decimalOrNull(needsValue ? value : null),
        sourcePriceListId: d.method === ChangeMethod.copy ? d.sourcePriceListId : null,
        roundingRuleId: d.roundingRuleId,
        filterItemGroupId: null,
        filterItemId: d.filterItemId,
      });
      setRows(lines.map(rowOf));
      if (lines.length === 0) notify(t('sales.pc.noCandidates'), 'error');
    } catch (e) {
      fail(e);
    }
  });

  /** Calculul inlocuieste liniile: preturile corectate, bifele si liniile adaugate de mana se pierd numai cu acordul utilizatorului (UI-18). */
  const startCalculation = () => {
    if (rows.some((r) => r.newPrice !== r.served?.newPrice || r.isExcluded !== r.served.isExcluded))
      unsavedChanges.whenDiscarded(() => {
        // Prețul la care s-a renunțat nu mai oprește calculul (R239); valoarea și data din antet pleacă, deci rămân.
        setRows(rows.flatMap((r) => (r.served === undefined ? [] : [{ ...r, newPrice: r.served.newPrice, isExcluded: r.served.isExcluded }])));
        void calculate();
      }, 'form');
    else void calculate();
  };

  const save = exclusive(async () => {
    if (d.priceListId === null) return;
    setError(undefined);
    try {
      const saved = await pricingApi.saveChange({
        id: h?.id ?? null,
        priceListId: d.priceListId,
        name: d.name.trim(),
        effectiveFrom: d.effectiveFrom,
        effectiveTo: d.temporary ? d.effectiveTo : null,
        method: d.method,
        value: decimalOrNull(needsValue ? value : null),
        sourcePriceListId: d.method === ChangeMethod.copy ? d.sourcePriceListId : null,
        roundingRuleId: d.roundingRuleId,
        filterItemGroupId: null,
        filterItemId: d.filterItemId,
        notes: d.notes.trim() === '' ? null : d.notes.trim(),
        lines: rows.map((r) => ({
          itemVariantId: r.itemVariantId,
          itemId: r.itemId,
          minQty: r.minQty,
          oldPrice: r.oldPrice,
          calculatedPrice: r.calculatedPrice,
          newPrice: decimalOf(parseNumber(r.newPrice)),
          minPrice: r.minPrice,
          isExcluded: r.isExcluded,
        })),
        rowVersion: version,
      });
      keepSaved(d, saved.rowVersion);
      await refresh();
      notify(t('common.saved'));
      onSaved(saved.id);
    } catch (e) {
      fail(e);
    }
  });

  const act = exclusive(async (action: 'submit' | 'return' | 'approve' | 'cancel', rowVersion: string) => {
    if (h === undefined) return;
    setError(undefined);
    try {
      const done = await pricingApi.changeAction(action, h.id, rowVersion);
      acted(done.rowVersion);
      await refresh();
      notify(t(`sales.pc.done.${action}` as TextKey));
    } catch (e) {
      fail(e);
    }
  });

  /** Pleaca de la modificarea salvata: ce e scris si nesalvat, cu varianta aleasa, se pierde numai cu acordul utilizatorului (UI-18). */
  const start = (action: 'submit' | 'return' | 'approve' | 'cancel') =>
    unsavedChanges.whenDiscarded(() => {
      const saved = reset();
      setAdding(undefined);
      if (h !== undefined) void act(action, saved ?? h.rowVersion);
    }, 'form');

  const addRow = () => {
    if (adding === undefined) return;
    setRows([
      ...rows,
      {
        key: `n-${adding.id}-${rows.length}`,
        itemVariantId: adding.id,
        itemId: null,
        label: adding.label,
        minQty: '0',
        oldPrice: null,
        calculatedPrice: null,
        newPrice: '',
        minPrice: null,
        isExcluded: false,
      },
    ]);
    setAdding(undefined);
  };
  const patchRow = (key: string, patch: Partial<Row>) => setRows(rows.map((r) => (r.key === key ? { ...r, ...patch } : r)));
  const active = rows.filter((r) => !r.isExcluded);
  const corrected = rows.flatMap((r) => {
    const price = parseNumber(r.newPrice);
    return r.oldPrice === null || r.newPrice === r.served?.newPrice || Number.isNaN(price) || price < 0
      ? []
      : [{ key: r.key, oldPrice: r.oldPrice, newPrice: decimalOf(price) }];
  });
  const variations = usePriceVariations(corrected);

  return (
    <form
      className="node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h2 className="form-title">
        {h === undefined ? t('sales.pc.add') : `${h.number} · ${h.name}`}
        {h !== undefined && <span className={statusPill[h.status] ?? 'pill'}>{t(`sales.pc.status.${h.status}` as TextKey)}</span>}
      </h2>
      {h !== undefined && (
        <div className="muted">
          {[
            t('sales.pc.preparedBy', { name: h.preparedByName }),
            h.approvedByName == null ? null : t('sales.pc.approvedBy', { name: h.approvedByName, at: dateText(h.approvedAt, true) }),
          ]
            .filter((x) => x !== null)
            .join(' · ')}
        </div>
      )}
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('sales.pc.list')} *
          <select
            className="cell-input"
            value={d.priceListId ?? ''}
            disabled={!editable || rows.length > 0}
            onChange={(e) => set({ priceListId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.pc.chooseList')}</option>
            {(lists.data ?? [])
              .filter((l) => l.isActive || l.id === d.priceListId)
              .map((l) => (
                <option key={l.id} value={l.id}>
                  {l.code} · {l.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked">
          {t('field.name')} *
          <input className="cell-input" value={d.name} maxLength={150} disabled={!editable} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.pc.method')}
          <select className="cell-input" value={d.method} disabled={!editable} onChange={(e) => set({ method: Number(e.target.value) })}>
            {CHANGE_METHODS.map((m) => (
              <option key={m} value={m}>
                {t(`sales.pc.method.${m}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.pc.effectiveFrom')} *
          <DateInput value={d.effectiveFrom} required disabled={!editable} onChange={(v) => set({ effectiveFrom: v })} />
        </label>
        {d.temporary && (
          <label className="stacked">
            {t('sales.pc.effectiveTo')} *
            <DateInput value={d.effectiveTo} required disabled={!editable} onChange={(v) => set({ effectiveTo: v === '' ? null : v })} />
          </label>
        )}
        {needsValue && (
          <label className="stacked">
            {t(d.method === ChangeMethod.amount ? 'sales.pc.valueAmount' : 'sales.pc.valuePct')} *
            <input
              className="cell-input num"
              inputMode="decimal"
              value={d.value}
              disabled={!editable}
              aria-invalid={valueInvalid && d.value.trim() !== ''}
              onChange={(e) => set({ value: e.target.value })}
            />
          </label>
        )}
        {d.method === ChangeMethod.copy && (
          <label className="stacked">
            {t('sales.pc.source')} *
            <select
              className="cell-input"
              value={d.sourcePriceListId ?? ''}
              disabled={!editable}
              onChange={(e) => set({ sourcePriceListId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('sales.pc.chooseList')}</option>
              {(lists.data ?? [])
                .filter((l) => l.id !== d.priceListId && l.currencyCode === list?.currencyCode && l.pricesIncludeVat === list.pricesIncludeVat)
                .map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.code} · {l.name}
                  </option>
                ))}
            </select>
          </label>
        )}
        <label className="stacked">
          {t('sales.pl.rounding')}
          <select
            className="cell-input"
            value={d.roundingRuleId ?? ''}
            disabled={!editable}
            onChange={(e) => set({ roundingRuleId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{list?.roundingCode == null ? t('sales.pl.roundingNone') : t('sales.pc.listRounding', { code: list.roundingCode })}</option>
            {(rules.data ?? [])
              .filter((r) => r.isActive)
              .map((r) => (
                <option key={r.id} value={r.id}>
                  {r.code} · {r.name}
                </option>
              ))}
          </select>
        </label>
        <label className="stacked wide">
          {t('field.notes')}
          <input className="cell-input" value={d.notes} maxLength={500} disabled={!editable} onChange={(e) => set({ notes: e.target.value })} />
        </label>
      </div>
      <label className="check inline">
        <input type="checkbox" checked={d.temporary} disabled={!editable} onChange={(e) => set({ temporary: e.target.checked })} />
        {t('sales.pc.temporary')}
      </label>
      <p className="muted small">{t(d.temporary ? 'sales.pc.temporaryHelp' : 'sales.pc.permanentHelp')}</p>

      <div className="card-head">
        <h3>{t('sales.pc.rowsTitle', { count: active.length })}</h3>
        {editable && (
          <span className="actions">
            {d.method !== ChangeMethod.newPrice || rows.length === 0 ? (
              <button type="button" className="btn" disabled={d.priceListId === null || valueInvalid} onClick={startCalculation}>
                {t('sales.pc.calculate')}
              </button>
            ) : null}
            <VariantPicker value={adding} onChange={setAdding} />
            <button type="button" className="btn ghost" disabled={adding === undefined} onClick={addRow}>
              {t('sales.pc.addRow')}
            </button>
          </span>
        )}
      </div>
      {rows.length === 0 && <p className="muted">{t('sales.pc.noRows')}</p>}
      {adding !== undefined && <p className="muted small">{t('common.addChosenFirst')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.pl.col.target')}</th>
              <th scope="col" className="num">
                {t('sales.pl.col.minQty')}
              </th>
              <th scope="col" className="num">
                {t('sales.pc.col.old')}
              </th>
              <th scope="col" className="num">
                {t('sales.pc.col.calculated')}
              </th>
              <th scope="col" className="num">
                {t('sales.pc.col.new')}
              </th>
              <th scope="col" className="num">
                {t('sales.pc.col.change')}
              </th>
              <th scope="col">{t('sales.pc.col.excluded')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => {
              const p = parseNumber(r.newPrice);
              const pct = shownVariation(r, variations);
              return (
                <tr key={r.key} className={r.isExcluded ? 'muted' : ''}>
                  <td>{r.label}</td>
                  <td className="num">{numberText(r.minQty)}</td>
                  <td className="num">{r.oldPrice == null ? '—' : moneyText(r.oldPrice)}</td>
                  <td className="num">{r.calculatedPrice == null ? '—' : moneyText(r.calculatedPrice)}</td>
                  <td className="num">
                    <input
                      className="cell-input num narrow"
                      inputMode="decimal"
                      aria-label={t('sales.pc.col.new')}
                      value={r.newPrice}
                      disabled={!editable}
                      aria-invalid={Number.isNaN(p) || p < 0}
                      onChange={(e) => patchRow(r.key, { newPrice: e.target.value })}
                    />
                  </td>
                  <td className="num">{pct === null ? '—' : `${Number(pct) > 0 ? '+' : ''}${numberText(pct)} %`}</td>
                  <td>
                    <input
                      type="checkbox"
                      aria-label={t('sales.pc.col.excluded')}
                      checked={r.isExcluded}
                      disabled={!editable}
                      onChange={(e) => patchRow(r.key, { isExcluded: e.target.checked })}
                    />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      <div className="actions end">
        {editable && (
          <button type="submit" className="btn primary" disabled={!dirty || invalid || adding !== undefined}>
            {t('common.save')}
          </button>
        )}
        {h !== undefined && !dirty && canPrepare && h.status === ChangeStatus.draft && (
          <button type="button" className="btn" disabled={h.lineCount === 0} onClick={() => start('submit')}>
            {t('sales.pc.submit')}
          </button>
        )}
        {h !== undefined && canApprove && h.status === ChangeStatus.pending && (
          <>
            <button type="button" className="btn ghost" onClick={() => start('return')}>
              {t('sales.pc.return')}
            </button>
            <button type="button" className="btn primary" onClick={() => start('approve')}>
              {t('sales.pc.approve')}
            </button>
          </>
        )}
        {h !== undefined &&
          canPrepare &&
          (h.status === ChangeStatus.draft || h.status === ChangeStatus.pending || (h.status === ChangeStatus.approved && h.effectiveFrom > todayIso())) && (
            <button type="button" className="btn ghost danger" onClick={() => start('cancel')}>
              {t('sales.pc.cancel')}
            </button>
          )}
      </div>
      {h?.status === ChangeStatus.pending && <p className="muted small">{t('sales.pc.selfApprovalHelp')}</p>}
    </form>
  );
}
