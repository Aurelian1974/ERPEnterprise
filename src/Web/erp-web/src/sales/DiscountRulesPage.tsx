import { decimalOf, decimalOrNull } from '../format/money';
import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { todayIso } from '../format/date';
import { useItemGroups } from '../inventory/countsApi';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import {
  CLIENT_TARGETS,
  DOCUMENT_BITS,
  DiscountCalc,
  DiscountKind,
  DiscountLevel,
  ITEM_TARGETS,
  RuleStatus,
  discountKeys,
  discountsApi,
  documentBits,
  useFreeGoodsSimulation,
  useDiscountRoles,
  useDiscountRule,
  useDiscountRules,
  type DiscountRule,
  type DiscountRuleRow,
  type DiscountTarget,
} from './discountsApi';
import { usePriceLists } from './pricingApi';
import {
  NomenclatureKind,
  dateText,
  errorText,
  numberText,
  optionalNumber,
  parseNumber,
  useSalesAgents,
  useSalesNomenclature,
  useSalesZones,
} from './salesApi';

const statusPill: Record<number, string> = { 1: 'pill', 2: 'pill ok', 3: 'pill warn', 4: 'pill off' };
/** Rezumatul unei reguli in lista (macheta v2-03): felul, nivelul sau promotia si valoarea. */
export function ruleSummary(r: Pick<DiscountRuleRow, 'kind' | 'level' | 'calc' | 'value' | 'maxValue' | 'isPromotion' | 'tierCount'>): string {
  const parts = [t(`sales.dr.kind.${r.kind}` as TextKey)];
  if (r.isPromotion) parts.push(t('sales.dr.promotion').toLowerCase());
  else if (r.calc !== DiscountCalc.freeGoods) parts.push(t(`sales.dr.level.${r.level}` as TextKey).toLowerCase());
  if (r.calc === DiscountCalc.freeGoods) parts.push(t('sales.dr.calc.4').toLowerCase());
  else if (r.tierCount > 0) parts.push(t('sales.dr.tiersCount', { count: r.tierCount }));
  else if (r.value != null) parts.push(r.calc === DiscountCalc.percent ? `${numberText(r.value)} %` : numberText(r.value));
  else if (r.maxValue != null) parts.push(`≤ ${numberText(r.maxValue)}${r.calc === DiscountCalc.percent ? ' %' : ''}`);
  return parts.join(' · ');
}

/** Vânzări › Prețuri › Discounturi (02.03, V2 3.6; machetele v2-03 și v2-04): regulile tipizate, condițiile, pragurile și bonusul în marfă. */
export function DiscountRulesPage() {
  const [search, setSearch] = useState('');
  const [view, setView] = useState<'current' | 'promotions' | 'expired'>('current');
  const rules = useDiscountRules(search.trim());
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.Discount.Manage') ?? false;
  const rows = (rules.data ?? []).filter((r) =>
    view === 'expired' ? r.status === RuleStatus.expired : r.status !== RuleStatus.expired && (view === 'current' || r.isPromotion),
  );
  const {
    selected,
    current: currentId,
    select,
    set,
  } = useGuardedSelection<number, 'new'>(
    rows.map((r) => r.id),
    NEW_MODE,
  );

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesDiscounts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesDiscounts')}</h1>
          <div className="sub2">{t('sales.dr.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesDiscounts')}>
          <div className="toolbar">
            <input
              className="cell-input"
              type="search"
              aria-label={t('sales.dr.search')}
              placeholder={t('sales.dr.search')}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            {canManage && (
              <button type="button" className="btn ghost" onClick={() => void select('new')}>
                {t('sales.dr.add')}
              </button>
            )}
          </div>
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            {(['current', 'promotions', 'expired'] as const).map((v) => (
              <button key={v} type="button" className={view === v ? 'chip on' : 'chip'} aria-pressed={view === v} onClick={() => setView(v)}>
                {t(`sales.dr.view.${v}`)}
              </button>
            ))}
          </div>
          {rules.isError && <LoadError message={errorText(rules.error)} onRetry={() => void rules.refetch()} />}
          {rules.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.dr.empty')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <tbody>
                {rows.map((r) => (
                  <tr key={r.id} className={r.id === currentId ? 'current' : ''} onClick={() => void select(r.id)}>
                    <td>
                      <button type="button" className="link-button" aria-current={r.id === currentId} onClick={() => void select(r.id)}>
                        {r.code}
                      </button>
                      <span className={statusPill[r.status] ?? 'pill'}>{t(`sales.dr.status.${r.status}` as TextKey)}</span>
                      <div className="muted small">{r.name}</div>
                      <div className="muted small">
                        {ruleSummary(r)} · {dateText(r.validFrom)}
                        {r.validTo == null ? '' : ` – ${dateText(r.validTo)}`}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card">
          {selected === 'new' ? (
            <RuleEditor key="new" rule={undefined} canManage={canManage} onSaved={set} />
          ) : currentId === undefined ? (
            <p className="muted">{t('sales.dr.pick')}</p>
          ) : (
            <RuleLoader key={currentId} id={currentId} canManage={canManage} onSaved={set} />
          )}
        </section>
      </div>
    </div>
  );
}

function RuleLoader({ id, canManage, onSaved }: { readonly id: number; readonly canManage: boolean; readonly onSaved: (id: number) => void }) {
  const rule = useDiscountRule(id);
  if (rule.isError) return <LoadError message={errorText(rule.error)} onRetry={() => void rule.refetch()} />;
  if (rule.data === undefined) return <p className="muted">{t('app.loading')}</p>;
  return <RuleEditor key={`${id}-${rule.data.rowVersion}`} rule={rule.data} canManage={canManage} onSaved={onSaved} />;
}

export interface TargetRow {
  readonly targetKind: number;
  readonly targetId: number;
  readonly isExcluded: boolean;
  readonly name: string;
}
interface TierRow {
  readonly threshold: string;
  readonly value: string;
}

export const targetRows = (targets: readonly DiscountTarget[]): TargetRow[] =>
  targets.map((x) => ({ targetKind: x.targetKind, targetId: x.targetId, isExcluded: x.isExcluded, name: x.targetName ?? `#${x.targetId}` }));

function RuleEditor({
  rule,
  canManage,
  onSaved,
}: {
  readonly rule: DiscountRule | undefined;
  readonly canManage: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const roles = useDiscountRoles(canManage);
  const initial = {
    code: rule?.code ?? '',
    name: rule?.name ?? '',
    kind: rule?.kind ?? DiscountKind.automatic,
    level: rule?.level ?? DiscountLevel.line,
    calc: rule?.calc ?? DiscountCalc.percent,
    value: numberText(rule?.value),
    isEditable: rule?.isEditable ?? false,
    maxValue: numberText(rule?.maxValue),
    tierBasis: rule?.tierBasis ?? (null as number | null),
    currencyCode: rule?.currencyCode ?? 'RON',
    isPromotion: rule?.isPromotion ?? false,
    exclusiveGroup: rule?.exclusiveGroup ?? '',
    priority: String(rule?.priority ?? 100),
    presentation: rule?.presentation ?? (null as number | null),
    documentTypes: rule?.documentTypes ?? 31,
    minDocumentAmount: numberText(rule?.minDocumentAmount),
    buyQty: numberText(rule?.buyQty),
    freeItemVariantId: rule?.freeItemVariantId ?? (null as number | null),
    freeItemVariantCode: rule?.freeItemVariantCode ?? (null as string | null),
    freeQty: numberText(rule?.freeQty),
    maxFreeQty: numberText(rule?.maxFreeQty),
    freeGoodsVatTreatment: rule?.freeGoodsVatTreatment ?? 1,
    validFrom: rule?.validFrom ?? todayIso(),
    validTo: rule?.validTo ?? (null as string | null),
    notes: rule?.notes ?? '',
    targets: targetRows(rule?.targets ?? []),
    tiers: (rule?.tiers ?? []).map((x): TierRow => ({ threshold: numberText(x.threshold), value: numberText(x.value) })),
    roleIds: [...(rule?.roleIds ?? [])],
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const editable = canManage && rule?.status !== RuleStatus.expired;
  const freeGoods = d.calc === DiscountCalc.freeGoods;
  const percent = d.calc === DiscountCalc.percent;
  const hasTiers = d.tiers.length > 0;
  const numbers = {
    value: optionalNumber(d.value),
    maxValue: optionalNumber(d.maxValue),
    priority: parseNumber(d.priority),
    minDocumentAmount: optionalNumber(d.minDocumentAmount),
    buyQty: optionalNumber(d.buyQty),
    freeQty: optionalNumber(d.freeQty),
    maxFreeQty: optionalNumber(d.maxFreeQty),
  };
  const bad = (n: number | null, max?: number) => n !== null && (Number.isNaN(n) || n < 0 || (max !== undefined && n > max));
  const tiersInvalid = d.tiers.some((x) => {
    const a = parseNumber(x.threshold);
    const b = parseNumber(x.value);
    return Number.isNaN(a) || a < 0 || Number.isNaN(b) || b < 0;
  });
  const invalid =
    d.code.trim() === '' ||
    d.name.trim() === '' ||
    d.validFrom === '' ||
    d.documentTypes === 0 ||
    Number.isNaN(numbers.priority) ||
    bad(numbers.value, percent ? 100 : undefined) ||
    bad(numbers.maxValue) ||
    bad(numbers.minDocumentAmount) ||
    tiersInvalid ||
    (freeGoods
      ? numbers.buyQty === null ||
        bad(numbers.buyQty) ||
        numbers.buyQty === 0 ||
        numbers.freeQty === null ||
        bad(numbers.freeQty) ||
        numbers.freeQty === 0 ||
        bad(numbers.maxFreeQty)
      : !hasTiers && (d.isEditable ? numbers.maxValue === null : numbers.value === null));

  const fail = (e: unknown) => {
    const message = errorText(e);
    setError(message);
    notify(message, 'error');
  };
  const refresh = () => queryClient.invalidateQueries({ queryKey: discountKeys.all });

  const save = exclusive(async () => {
    setError(undefined);
    try {
      const saved = await discountsApi.saveRule({
        id: rule?.id ?? null,
        code: d.code.trim(),
        name: d.name.trim(),
        kind: d.kind,
        level: freeGoods ? DiscountLevel.line : d.level,
        calc: d.calc,
        value: decimalOrNull(freeGoods || hasTiers || d.isEditable ? null : numbers.value),
        isEditable: !freeGoods && d.kind === DiscountKind.optional && d.isEditable,
        maxValue: decimalOrNull(!freeGoods && d.isEditable ? numbers.maxValue : null),
        tierBasis: hasTiers ? (d.tierBasis ?? (d.level === DiscountLevel.document ? 2 : 1)) : null,
        currencyCode: percent || freeGoods ? null : d.currencyCode.trim().toUpperCase(),
        isPromotion: d.isPromotion,
        exclusiveGroup: d.exclusiveGroup.trim() === '' ? null : d.exclusiveGroup.trim(),
        priority: numbers.priority,
        presentation: d.presentation,
        documentTypes: d.documentTypes,
        paymentMethodId: rule?.paymentMethodId ?? null,
        minDocumentAmount: decimalOrNull(d.level === DiscountLevel.document ? numbers.minDocumentAmount : null),
        buyQty: decimalOrNull(freeGoods ? numbers.buyQty : null),
        freeItemVariantId: freeGoods ? d.freeItemVariantId : null,
        freeQty: decimalOrNull(freeGoods ? numbers.freeQty : null),
        maxFreeQty: decimalOrNull(freeGoods ? numbers.maxFreeQty : null),
        freeGoodsVatTreatment: freeGoods ? d.freeGoodsVatTreatment : null,
        validFrom: d.validFrom,
        validTo: d.validTo,
        notes: d.notes.trim() === '' ? null : d.notes.trim(),
        targets: d.targets.map((x) => ({ targetKind: x.targetKind, targetId: x.targetId, isExcluded: x.isExcluded, targetName: null })),
        tiers: freeGoods ? [] : d.tiers.map((x) => ({ threshold: decimalOf(parseNumber(x.threshold)), value: decimalOf(parseNumber(x.value)) })),
        roleIds: d.kind === DiscountKind.optional ? d.roleIds : [],
        rowVersion: rule?.rowVersion ?? null,
      });
      guard.markClean();
      await refresh();
      notify(t('common.saved'));
      onSaved(saved.id);
    } catch (e) {
      fail(e);
    }
  });

  const setStatus = exclusive(async (status: number) => {
    if (rule === undefined) return;
    setError(undefined);
    try {
      await discountsApi.setRuleStatus(rule.id, status, rule.rowVersion);
      await refresh();
      notify(t(status === RuleStatus.active ? 'sales.dr.activated' : 'sales.dr.suspended'));
    } catch (e) {
      fail(e);
    }
  });

  const { buyQty, freeQty, maxFreeQty } = numbers;
  const simulation = useFreeGoodsSimulation(
    freeGoods && buyQty !== null && buyQty > 0 && freeQty !== null && freeQty > 0 && !bad(maxFreeQty)
      ? { buyQty: decimalOf(buyQty), freeQty: decimalOf(freeQty), maxFreeQty: decimalOrNull(maxFreeQty) }
      : null,
  );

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
        {rule === undefined ? t('sales.dr.add') : `${rule.code} · ${rule.name}`}
        {rule !== undefined && <span className={statusPill[rule.status] ?? 'pill'}>{t(`sales.dr.status.${rule.status}` as TextKey)}</span>}
      </h2>
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="stacked">
          {t('field.code')} *
          <input className="cell-input" value={d.code} maxLength={20} disabled={!editable} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked wide">
          {t('field.name')} *
          <input className="cell-input" value={d.name} maxLength={100} disabled={!editable} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.dr.kind')}
          <select className="cell-input" value={d.kind} disabled={!editable || freeGoods} onChange={(e) => set({ kind: Number(e.target.value) })}>
            <option value={1}>{t('sales.dr.kind.1')}</option>
            <option value={2}>{t('sales.dr.kind.2')}</option>
          </select>
        </label>
        <label className="stacked">
          {t('sales.dr.calc')}
          <select
            className="cell-input"
            value={d.calc}
            disabled={!editable}
            onChange={(e) => {
              const calc = Number(e.target.value);
              set({
                calc,
                ...(calc === DiscountCalc.freeGoods ? { kind: DiscountKind.automatic, level: DiscountLevel.line } : {}),
                ...(calc === DiscountCalc.amountPerDocument ? { level: DiscountLevel.document } : {}),
              });
            }}
          >
            {[1, 2, 3, 4].map((c) => (
              <option key={c} value={c}>
                {t(`sales.dr.calc.${c}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.dr.level')}
          <select
            className="cell-input"
            value={d.level}
            disabled={!editable || freeGoods || d.calc === DiscountCalc.amountPerDocument || d.calc === DiscountCalc.amountPerUnit}
            onChange={(e) => set({ level: Number(e.target.value) })}
          >
            <option value={1}>{t('sales.dr.level.1')}</option>
            <option value={2}>{t('sales.dr.level.2')}</option>
          </select>
        </label>
        {!freeGoods && !hasTiers && !d.isEditable && (
          <label className="stacked">
            {t(percent ? 'sales.dr.valuePct' : 'sales.dr.valueAmount')} *
            <input
              className="cell-input num"
              inputMode="decimal"
              value={d.value}
              disabled={!editable}
              aria-invalid={bad(numbers.value, percent ? 100 : undefined)}
              onChange={(e) => set({ value: e.target.value })}
            />
          </label>
        )}
        {!freeGoods && d.isEditable && (
          <label className="stacked">
            {t('sales.dr.maxValue')} *
            <input
              className="cell-input num"
              inputMode="decimal"
              value={d.maxValue}
              disabled={!editable}
              aria-invalid={bad(numbers.maxValue)}
              onChange={(e) => set({ maxValue: e.target.value })}
            />
          </label>
        )}
        {!percent && !freeGoods && (
          <label className="stacked">
            {t('sales.doc.currency')}
            <input className="cell-input" value={d.currencyCode} maxLength={3} disabled={!editable} onChange={(e) => set({ currencyCode: e.target.value })} />
          </label>
        )}
        <label className="stacked">
          {t('sales.dr.validFrom')} *
          <DateInput value={d.validFrom} required disabled={!editable} onChange={(v) => set({ validFrom: v })} />
        </label>
        <label className="stacked">
          {t('sales.dr.validTo')}
          <DateInput value={d.validTo} disabled={!editable} onChange={(v) => set({ validTo: v === '' ? null : v })} />
        </label>
        <label className="stacked">
          {t('sales.dr.priority')}
          <input
            className="cell-input num"
            inputMode="numeric"
            value={d.priority}
            disabled={!editable}
            aria-invalid={Number.isNaN(numbers.priority)}
            onChange={(e) => set({ priority: e.target.value })}
          />
        </label>
        <label className="stacked">
          {t('sales.dr.exclusiveGroup')}
          <input
            className="cell-input"
            value={d.exclusiveGroup}
            maxLength={20}
            disabled={!editable}
            onChange={(e) => set({ exclusiveGroup: e.target.value })}
          />
        </label>
        <label className="stacked">
          {t('sales.dr.presentation')}
          <select
            className="cell-input"
            value={d.presentation ?? ''}
            disabled={!editable}
            onChange={(e) => set({ presentation: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">{t('sales.dr.presentation.company')}</option>
            {[1, 2, 3].map((p) => (
              <option key={p} value={p}>
                {t(`sales.dr.presentation.${p}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        {d.level === DiscountLevel.document && !freeGoods && (
          <label className="stacked">
            {t('sales.dr.minDocumentAmount')}
            <input
              className="cell-input num"
              inputMode="decimal"
              value={d.minDocumentAmount}
              disabled={!editable}
              aria-invalid={bad(numbers.minDocumentAmount)}
              onChange={(e) => set({ minDocumentAmount: e.target.value })}
            />
          </label>
        )}
        <label className="stacked wide">
          {t('field.notes')}
          <input className="cell-input" value={d.notes} maxLength={500} disabled={!editable} onChange={(e) => set({ notes: e.target.value })} />
        </label>
      </div>
      <div className="chips-row">
        <label className="check inline">
          <input type="checkbox" checked={d.isPromotion} disabled={!editable} onChange={(e) => set({ isPromotion: e.target.checked })} />
          {t('sales.dr.promotion')}
        </label>
        {d.kind === DiscountKind.optional && !freeGoods && (
          <label className="check inline">
            <input type="checkbox" checked={d.isEditable} disabled={!editable || hasTiers} onChange={(e) => set({ isEditable: e.target.checked })} />
            {t('sales.dr.editable')}
          </label>
        )}
      </div>
      <fieldset className="chips-row">
        <legend className="muted small">{t('sales.dr.documents')}</legend>
        {DOCUMENT_BITS.map((bit) => (
          <label key={bit} className="check inline">
            <input
              type="checkbox"
              checked={documentBits(d.documentTypes).includes(bit)}
              disabled={!editable}
              onChange={(e) => set({ documentTypes: e.target.checked ? d.documentTypes | bit : d.documentTypes & ~bit })}
            />
            {t(`sales.dr.doc.${bit}` as TextKey)}
          </label>
        ))}
      </fieldset>
      {d.kind === DiscountKind.optional && (
        <fieldset className="chips-row">
          <legend className="muted small">{t('sales.dr.roles')}</legend>
          {(roles.data ?? []).map((r) => (
            <label key={r.id} className="check inline">
              <input
                type="checkbox"
                checked={d.roleIds.includes(r.id)}
                disabled={!editable}
                onChange={(e) => set({ roleIds: e.target.checked ? [...d.roleIds, r.id] : d.roleIds.filter((x) => x !== r.id) })}
              />
              {r.name}
            </label>
          ))}
        </fieldset>
      )}

      {freeGoods && (
        <>
          <div className="card-head">
            <h3>{t('sales.dr.freeGoods')}</h3>
          </div>
          <div className="grid g3">
            <label className="stacked">
              {t('sales.dr.buyQty')} *
              <input
                className="cell-input num"
                inputMode="decimal"
                value={d.buyQty}
                disabled={!editable}
                aria-invalid={bad(numbers.buyQty)}
                onChange={(e) => set({ buyQty: e.target.value })}
              />
            </label>
            <label className="stacked">
              {t('sales.dr.freeQty')} *
              <input
                className="cell-input num"
                inputMode="decimal"
                value={d.freeQty}
                disabled={!editable}
                aria-invalid={bad(numbers.freeQty)}
                onChange={(e) => set({ freeQty: e.target.value })}
              />
            </label>
            <label className="stacked">
              {t('sales.dr.maxFreeQty')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={d.maxFreeQty}
                disabled={!editable}
                aria-invalid={bad(numbers.maxFreeQty)}
                onChange={(e) => set({ maxFreeQty: e.target.value })}
              />
            </label>
            <div className="stacked wide">
              {t('sales.dr.freeItem')}
              {d.freeItemVariantId === null ? (
                <span className="muted">{t('sales.dr.freeItem.same')}</span>
              ) : (
                <span>
                  {d.freeItemVariantCode ?? `#${d.freeItemVariantId}`}{' '}
                  {editable && (
                    <button type="button" className="link-button" onClick={() => set({ freeItemVariantId: null, freeItemVariantCode: null })}>
                      {t('sales.dr.freeItem.clear')}
                    </button>
                  )}
                </span>
              )}
              {editable && (
                <VariantPicker
                  value={undefined}
                  onChange={(v) => {
                    if (v !== undefined) set({ freeItemVariantId: v.id, freeItemVariantCode: v.label });
                  }}
                />
              )}
            </div>
            <label className="stacked">
              {t('sales.dr.vatTreatment')}
              <select
                className="cell-input"
                value={d.freeGoodsVatTreatment}
                disabled={!editable}
                onChange={(e) => set({ freeGoodsVatTreatment: Number(e.target.value) })}
              >
                <option value={1}>{t('sales.dr.vatTreatment.1')}</option>
                <option value={2}>{t('sales.dr.vatTreatment.2')}</option>
              </select>
            </label>
          </div>
          <p className="muted small">{t('sales.dr.vatTreatmentHelp')}</p>
          {simulation != null && (
            <table className="simple" aria-label={t('sales.dr.simulation')}>
              <thead>
                <tr>
                  <th scope="col" className="num">
                    {t('sales.dr.sim.qty')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.dr.sim.times')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.dr.sim.free')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.dr.sim.effective')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {simulation.map((g, i) => (
                  <tr key={i}>
                    <td className="num">{numberText(g.qty)}</td>
                    <td className="num">
                      {numberText(g.times)}
                      {g.isCapped ? ` → ${t('sales.dr.sim.capped')}` : ''}
                    </td>
                    <td className="num">{numberText(g.freeQty)}</td>
                    <td className="num">{numberText(g.effectivePct)} %</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('sales.dr.simHelp')}</p>
        </>
      )}

      {!freeGoods && !d.isEditable && (
        <>
          <div className="card-head">
            <h3>{t('sales.dr.tiers')}</h3>
            {editable && (
              <button
                type="button"
                className="btn ghost"
                onClick={() =>
                  set({ tiers: [...d.tiers, { threshold: '', value: '' }], tierBasis: d.tierBasis ?? (d.level === DiscountLevel.document ? 2 : 1) })
                }
              >
                {t('sales.dr.addTier')}
              </button>
            )}
          </div>
          {!hasTiers && <p className="muted small">{t('sales.dr.noTiers')}</p>}
          {hasTiers && (
            <>
              <label className="stacked">
                {t('sales.dr.tierBasis')}
                <select className="cell-input" value={d.tierBasis ?? 1} disabled={!editable} onChange={(e) => set({ tierBasis: Number(e.target.value) })}>
                  {(d.level === DiscountLevel.document ? [2, 4] : [1, 2, 3, 4]).map((b) => (
                    <option key={b} value={b}>
                      {t(`sales.dr.tierBasis.${b}` as TextKey)}
                    </option>
                  ))}
                </select>
              </label>
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col" className="num">
                      {t('sales.dr.tier.threshold')}
                    </th>
                    <th scope="col" className="num">
                      {t(percent ? 'sales.dr.valuePct' : 'sales.dr.valueAmount')}
                    </th>
                    <th scope="col" />
                  </tr>
                </thead>
                <tbody>
                  {d.tiers.map((x, i) => (
                    <tr key={i}>
                      <td className="num">
                        <input
                          className="cell-input num narrow"
                          inputMode="decimal"
                          aria-label={t('sales.dr.tier.threshold')}
                          value={x.threshold}
                          disabled={!editable}
                          onChange={(e) => set({ tiers: d.tiers.map((y, j) => (j === i ? { ...y, threshold: e.target.value } : y)) })}
                        />
                      </td>
                      <td className="num">
                        <input
                          className="cell-input num narrow"
                          inputMode="decimal"
                          aria-label={t('sales.dr.valuePct')}
                          value={x.value}
                          disabled={!editable}
                          onChange={(e) => set({ tiers: d.tiers.map((y, j) => (j === i ? { ...y, value: e.target.value } : y)) })}
                        />
                      </td>
                      <td>
                        {editable && (
                          <button type="button" className="link-button" onClick={() => set({ tiers: d.tiers.filter((_, j) => j !== i) })}>
                            {t('common.delete')}
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </>
          )}
        </>
      )}

      <TargetsEditor targets={d.targets} editable={editable} onChange={(targets) => set({ targets })} />
      <p className="muted small">{t('sales.dr.orderHelp')}</p>

      <div className="actions end">
        {editable && (
          <button type="submit" className="btn primary" disabled={!dirty || invalid}>
            {t('common.save')}
          </button>
        )}
        {rule !== undefined && canManage && !dirty && (rule.status === RuleStatus.draft || rule.status === RuleStatus.suspended) && (
          <button type="button" className="btn" onClick={() => void setStatus(RuleStatus.active)}>
            {t('sales.dr.activate')}
          </button>
        )}
        {rule !== undefined && canManage && !dirty && rule.status === RuleStatus.active && (
          <button type="button" className="btn ghost danger" onClick={() => void setStatus(RuleStatus.suspended)}>
            {t('sales.dr.suspend')}
          </button>
        )}
      </div>
      <p className="muted small">{t('sales.dr.draftsOnlyHelp')}</p>
    </form>
  );
}

/** Conditiile unei reguli (V2 3.6): in acelasi tip oricare, intre tipuri toate, excluderea castiga. */
export function TargetsEditor({
  targets,
  editable,
  itemOnly,
  onChange,
}: {
  readonly targets: readonly TargetRow[];
  readonly editable: boolean;
  readonly itemOnly?: boolean;
  readonly onChange: (targets: TargetRow[]) => void;
}) {
  const kinds = itemOnly ? ITEM_TARGETS : [...CLIENT_TARGETS, ...ITEM_TARGETS];
  const [kind, setKind] = useState<number>(kinds[0] ?? 9);
  const [excluded, setExcluded] = useState(false);
  const groups = useSalesNomenclature(NomenclatureKind.customerGroup);
  const channels = useSalesNomenclature(NomenclatureKind.salesChannel);
  const zones = useSalesZones();
  const agents = useSalesAgents();
  const lists = usePriceLists();
  const itemGroups = useItemGroups();
  const add = (targetKind: number, targetId: number, name: string) => {
    if (targets.some((x) => x.targetKind === targetKind && x.targetId === targetId)) return;
    onChange([...targets, { targetKind, targetId, isExcluded: excluded, name }]);
  };
  const options: { id: number; name: string }[] =
    kind === 2
      ? (groups.data ?? []).filter((x) => x.isActive).map((x) => ({ id: x.id, name: `${x.code} · ${x.name}` }))
      : kind === 3
        ? (channels.data ?? []).filter((x) => x.isActive).map((x) => ({ id: x.id, name: `${x.code} · ${x.name}` }))
        : kind === 4
          ? (zones.data ?? []).map((x) => ({ id: x.id, name: `${x.code} · ${x.name}` }))
          : kind === 5
            ? (agents.data ?? []).map((x) => ({ id: x.id, name: x.name }))
            : kind === 7
              ? (lists.data ?? []).map((x) => ({ id: x.id, name: `${x.code} · ${x.name}` }))
              : kind === 13
                ? (itemGroups.data?.groups ?? []).filter((x) => x.isActive).map((x) => ({ id: x.id, name: `${x.code} · ${x.name}` }))
                : [];

  return (
    <>
      <div className="card-head">
        <h3>{t('sales.dr.targets', { count: targets.length })}</h3>
      </div>
      <p className="muted small">{t('sales.dr.targetsHelp')}</p>
      {targets.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.dr.target.kind')}</th>
              <th scope="col">{t('sales.dr.target.value')}</th>
              <th scope="col">{t('sales.dr.target.rule')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {targets.map((x) => (
              <tr key={`${x.targetKind}-${x.targetId}`}>
                <td>{t(`sales.dr.target.${x.targetKind}` as TextKey)}</td>
                <td>{x.name}</td>
                <td>
                  <span className={x.isExcluded ? 'pill warn' : 'pill ok'}>{t(x.isExcluded ? 'sales.dr.target.excluded' : 'sales.dr.target.included')}</span>
                </td>
                <td>
                  {editable && (
                    <button type="button" className="link-button" onClick={() => onChange(targets.filter((y) => y !== x))}>
                      {t('common.delete')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {editable && (
        <div className="toolbar">
          <select className="chip" aria-label={t('sales.dr.target.kind')} value={kind} onChange={(e) => setKind(Number(e.target.value))}>
            {kinds.map((k) => (
              <option key={k} value={k}>
                {t(`sales.dr.target.${k}` as TextKey)}
              </option>
            ))}
          </select>
          {kind === 1 && (
            <PartnerPicker
              value={undefined}
              placeholder={t('sales.dr.searchCustomer')}
              onChange={(p) => {
                if (p !== undefined) add(1, p.id, p.name);
              }}
            />
          )}
          {(kind === 9 || kind === 10) && (
            <VariantPicker
              value={undefined}
              onChange={(v) => {
                if (v === undefined) return;
                if (kind === 9) add(9, v.id, v.label);
                else if (v.itemId !== undefined) add(10, v.itemId, t('sales.dr.target.modelOf', { variant: v.label }));
              }}
            />
          )}
          {options.length > 0 && (
            <select
              className="chip"
              aria-label={t('sales.dr.target.value')}
              value=""
              onChange={(e) => {
                const o = options.find((x) => x.id === Number(e.target.value));
                if (o !== undefined) add(kind, o.id, o.name);
              }}
            >
              <option value="">{t('sales.dr.target.choose')}</option>
              {options.map((o) => (
                <option key={o.id} value={o.id}>
                  {o.name}
                </option>
              ))}
            </select>
          )}
          <label className="check inline">
            <input type="checkbox" checked={excluded} onChange={(e) => setExcluded(e.target.checked)} />
            {t('sales.dr.target.exclude')}
          </label>
        </div>
      )}
    </>
  );
}
