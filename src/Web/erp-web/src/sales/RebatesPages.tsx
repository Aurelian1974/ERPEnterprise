import { addDecimals, decimalOf, negateDecimal, subtractDecimals, sumAmounts } from '../format/money';
import { useState } from 'react';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useMergedDraft } from '../components/useMergedDraft';
import { useExclusive } from '../components/useExclusive';
import { todayIso } from '../format/date';
import { PartnerPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import { TargetsEditor, targetRows } from './DiscountRulesPage';
import {
  AgreementStatus,
  RebateBasis,
  SettlementStatus,
  discountKeys,
  discountsApi,
  previousPeriod,
  nextThreshold,
  useRebateAgreement,
  useRebateAgreements,
  useRebateSettlement,
  useRebateSettlements,
  type RebateAgreement,
  type RebateSettlement,
} from './discountsApi';
import { useReasons } from './DocumentParts';
import { ReasonKind } from './returnsApi';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';

const statusPill: Record<number, string> = { 1: 'pill', 2: 'pill ok', 3: 'pill off' };
const settlementPill: Record<number, string> = { 1: 'pill warn', 2: 'pill info', 3: 'pill ok' };
const measure = (basis: number, value: number | string) => (basis === RebateBasis.quantity ? numberText(value) : moneyText(value));

/** Vânzări › Prețuri › Rabaturi pe rulaj (02.03, V2 3.11; macheta v2-07): acordurile, rulajul la zi, rabatul estimat și deconturile perioadelor. */
export function RebatesPage() {
  const [status, setStatus] = useState<number | undefined>(AgreementStatus.active);
  const agreements = useRebateAgreements(status);
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.Rebate.Manage') ?? false;
  const rows = agreements.data ?? [];
  const {
    selected,
    current: currentId,
    select,
    reset,
    set,
  } = useGuardedSelection<number, 'new'>(
    rows.map((a) => a.id),
    NEW_MODE,
  );

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesRebates')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesRebates')}</h1>
          <div className="sub2">{t('sales.rb.subtitle')}</div>
        </div>
      </div>
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesRebates')}>
          <div className="toolbar">
            <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
              {([AgreementStatus.active, AgreementStatus.draft, AgreementStatus.closed] as const).map((s) => (
                <button
                  key={s}
                  type="button"
                  className={status === s ? 'chip on' : 'chip'}
                  aria-pressed={status === s}
                  onClick={() => {
                    setStatus(s);
                    reset();
                  }}
                >
                  {t(`sales.rb.view.${s}` as TextKey)}
                </button>
              ))}
            </div>
            {canManage && (
              <button type="button" className="btn ghost" onClick={() => void select('new')}>
                {t('sales.rb.add')}
              </button>
            )}
          </div>
          {agreements.isError && <LoadError message={errorText(agreements.error)} onRetry={() => void agreements.refetch()} />}
          {agreements.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.rb.empty')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list">
              <thead>
                <tr>
                  <th scope="col">{t('sales.rb.col.agreement')}</th>
                  <th scope="col" className="num">
                    {t('sales.rb.col.turnover')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.rb.col.tier')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.rb.col.estimated')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((a) => (
                  <tr key={a.id} className={a.id === currentId ? 'current' : ''} onClick={() => void select(a.id)}>
                    <td>
                      <button type="button" className="link-button" aria-current={a.id === currentId} onClick={() => void select(a.id)}>
                        {a.code}
                      </button>
                      <div className="muted small">
                        {a.partnerName} · {t(`sales.rb.period.${a.periodKind}` as TextKey)}
                      </div>
                    </td>
                    <td className="num">{a.accrual == null ? '—' : measure(a.basis, a.accrual.turnover)}</td>
                    <td className="num">{a.accrual == null || Number(a.accrual.tierPct) === 0 ? '—' : `${numberText(a.accrual.tierPct)} %`}</td>
                    <td className="num">{a.accrual == null ? '—' : moneyText(a.accrual.rebateAmount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">{t('sales.rb.listHelp')}</p>
        </section>
        <section className="card">
          {selected === 'new' ? (
            <AgreementEditor key="new" agreement={undefined} canManage={canManage} onSaved={set} />
          ) : currentId === undefined ? (
            <p className="muted">{t('sales.rb.pick')}</p>
          ) : (
            <AgreementLoader key={currentId} id={currentId} canManage={canManage} onSaved={set} />
          )}
        </section>
      </div>
    </div>
  );
}

function AgreementLoader({ id, canManage, onSaved }: { readonly id: number; readonly canManage: boolean; readonly onSaved: (id: number) => void }) {
  const agreement = useRebateAgreement(id);
  if (agreement.isLoadingError) return <LoadError message={errorText(agreement.error)} onRetry={() => void agreement.refetch()} />;
  if (agreement.data === undefined) return <p className="muted">{t('app.loading')}</p>;
  return <AgreementEditor agreement={agreement.data} canManage={canManage} onSaved={onSaved} />;
}

interface TierRow {
  readonly threshold: string;
  readonly value: string;
}

function AgreementEditor({
  agreement,
  canManage,
  onSaved,
}: {
  readonly agreement: RebateAgreement | undefined;
  readonly canManage: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const a = agreement;
  const year = todayIso().slice(0, 4);
  const initial = {
    code: a?.code ?? '',
    name: a?.name ?? '',
    partner: a === undefined ? (undefined as { id: number; name: string } | undefined) : { id: a.partnerId, name: a.partnerName },
    periodKind: a?.periodKind ?? 2,
    basis: a?.basis ?? RebateBasis.netAmount,
    isRetroactive: a?.isRetroactive ?? true,
    validFrom: a?.validFrom ?? `${year}-01-01`,
    validTo: a?.validTo ?? `${year}-12-31`,
    notes: a?.notes ?? '',
    targets: targetRows(a?.targets ?? []),
    tiers: (a?.tiers ?? []).map((x): TierRow => ({ threshold: numberText(x.threshold), value: numberText(x.value) })),
  };
  const editable = canManage && a?.status !== AgreementStatus.closed;
  const { draft: d, isDirty: dirty, set, version, saved: keepSaved } = useMergedDraft(initial, a?.rowVersion ?? null, undefined, editable);
  const [error, setError] = useState<string | undefined>();
  const tiers = d.tiers.map((x) => ({ threshold: parseNumber(x.threshold), value: parseNumber(x.value) }));
  const tiersInvalid =
    tiers.length === 0 || tiers.some((x) => Number.isNaN(x.threshold) || x.threshold < 0 || Number.isNaN(x.value) || x.value < 0 || x.value > 100);
  const invalid =
    d.code.trim() === '' ||
    d.name.trim() === '' ||
    d.partner === undefined ||
    d.validFrom === '' ||
    d.validTo === '' ||
    d.validTo < d.validFrom ||
    tiersInvalid;

  const fail = (e: unknown) => {
    const message = errorText(e);
    setError(message);
    notify(message, 'error');
  };
  const refresh = () => queryClient.invalidateQueries({ queryKey: discountKeys.all });

  const save = exclusive(async () => {
    if (d.partner === undefined) return;
    setError(undefined);
    try {
      const saved = await discountsApi.saveAgreement({
        id: a?.id ?? null,
        code: d.code.trim(),
        name: d.name.trim(),
        partnerId: d.partner.id,
        periodKind: d.periodKind,
        basis: d.basis,
        isRetroactive: d.isRetroactive,
        validFrom: d.validFrom,
        validTo: d.validTo,
        notes: d.notes.trim() === '' ? null : d.notes.trim(),
        targets: d.targets.map((x) => ({ targetKind: x.targetKind, targetId: x.targetId, isExcluded: x.isExcluded, targetName: null })),
        tiers: tiers.map((x) => ({ threshold: decimalOf(x.threshold), value: decimalOf(x.value) })),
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

  const setStatus = exclusive(async (status: number) => {
    if (a === undefined) return;
    setError(undefined);
    try {
      const saved = await discountsApi.setAgreementStatus(a.id, status, version ?? a.rowVersion);
      keepSaved(d, saved.rowVersion);
      await refresh();
      notify(t(status === AgreementStatus.active ? 'sales.rb.activated' : 'sales.rb.closed'));
    } catch (e) {
      fail(e);
    }
  });

  const accrual = a?.accrual ?? null;
  const next =
    accrual === null || tiersInvalid
      ? null
      : nextThreshold(
          accrual.turnover,
          tiers.map((x) => ({ threshold: decimalOf(x.threshold) })),
        );

  return (
    <>
      <form
        className="node-form"
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          void save();
        }}
      >
        <h2 className="form-title">
          {a === undefined ? t('sales.rb.add') : `${a.code} · ${a.partnerName}`}
          {a !== undefined && <span className={statusPill[a.status] ?? 'pill'}>{t(`sales.rb.status.${a.status}` as TextKey)}</span>}
        </h2>
        <ErrorBanner message={error} />
        {a !== undefined && accrual !== null && (
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('sales.rb.kpi.turnover')}</div>
              <div className="kpi-value">{measure(a.basis, accrual.turnover)}</div>
              <div className="muted small">
                {dateText(accrual.periodStart)} – {dateText(accrual.accrualDate)}
              </div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('sales.rb.kpi.tier')}</div>
              <div className="kpi-value">{Number(accrual.tierPct) === 0 ? '—' : `${numberText(accrual.tierPct)} %`}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('sales.rb.kpi.estimated')}</div>
              <div className="kpi-value">{moneyText(accrual.rebateAmount)}</div>
              <div className="muted small">{t('sales.rb.kpi.estimatedHelp')}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('sales.rb.kpi.next')}</div>
              <div className="kpi-value">
                {accrual.nextThreshold == null ? '—' : measure(a.basis, subtractDecimals(accrual.nextThreshold, accrual.turnover))}
              </div>
              {accrual.nextThreshold != null && (
                <div className="muted small">{t('sales.rb.kpi.nextAt', { threshold: measure(a.basis, accrual.nextThreshold) })}</div>
              )}
            </div>
          </div>
        )}
        {a !== undefined && accrual === null && a.status === AgreementStatus.active && <p className="muted small">{t('sales.rb.noAccrual')}</p>}
        <div className="grid g3">
          <label className="stacked">
            {t('field.code')} *
            <input className="cell-input" value={d.code} maxLength={20} disabled={!editable} onChange={(e) => set({ code: e.target.value })} />
          </label>
          <label className="stacked wide">
            {t('field.name')} *
            <input className="cell-input" value={d.name} maxLength={100} disabled={!editable} onChange={(e) => set({ name: e.target.value })} />
          </label>
          <div className="stacked wide">
            {t('sales.doc.customer')} *
            {editable ? (
              <PartnerPicker value={d.partner} placeholder={t('sales.doc.customer')} onChange={(p) => set({ partner: p })} />
            ) : (
              <span>{d.partner?.name}</span>
            )}
          </div>
          <label className="stacked">
            {t('sales.rb.periodKind')}
            <select className="cell-input" value={d.periodKind} disabled={!editable} onChange={(e) => set({ periodKind: Number(e.target.value) })}>
              {[1, 2, 3].map((k) => (
                <option key={k} value={k}>
                  {t(`sales.rb.period.${k}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('sales.rb.basis')}
            <select className="cell-input" value={d.basis} disabled={!editable} onChange={(e) => set({ basis: Number(e.target.value) })}>
              <option value={1}>{t('sales.rb.basis.1')}</option>
              <option value={2}>{t('sales.rb.basis.2')}</option>
            </select>
          </label>
          <label className="stacked">
            {t('sales.rb.apply')}
            <select
              className="cell-input"
              value={d.isRetroactive ? '1' : '0'}
              disabled={!editable}
              onChange={(e) => set({ isRetroactive: e.target.value === '1' })}
            >
              <option value="1">{t('sales.rb.apply.1')}</option>
              <option value="0">{t('sales.rb.apply.0')}</option>
            </select>
          </label>
          <label className="stacked">
            {t('sales.dr.validFrom')} *
            <DateInput value={d.validFrom} required disabled={!editable} onChange={(v) => set({ validFrom: v })} />
          </label>
          <label className="stacked">
            {t('sales.dr.validTo')} *
            <DateInput value={d.validTo} required disabled={!editable} onChange={(v) => set({ validTo: v })} />
          </label>
          <label className="stacked wide">
            {t('field.notes')}
            <input className="cell-input" value={d.notes} maxLength={500} disabled={!editable} onChange={(e) => set({ notes: e.target.value })} />
          </label>
        </div>

        <div className="card-head">
          <h3>{t('sales.dr.tiers')}</h3>
          {editable && (
            <button type="button" className="btn ghost" onClick={() => set({ tiers: [...d.tiers, { threshold: '', value: '' }] })}>
              {t('sales.dr.addTier')}
            </button>
          )}
        </div>
        {d.tiers.length === 0 ? (
          <p className="muted small">{t('sales.rb.noTiers')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col" className="num">
                  {t(d.basis === RebateBasis.quantity ? 'sales.rb.tier.fromQty' : 'sales.rb.tier.fromValue')}
                </th>
                <th scope="col" className="num">
                  {t('sales.rb.tier.pct')}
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
                      aria-label={t('sales.rb.tier.fromValue')}
                      value={x.threshold}
                      disabled={!editable}
                      onChange={(e) => set({ tiers: d.tiers.map((y, j) => (j === i ? { ...y, threshold: e.target.value } : y)) })}
                    />
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num narrow"
                      inputMode="decimal"
                      aria-label={t('sales.rb.tier.pct')}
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
        )}
        {next !== null && accrual !== null && (
          <p className="muted small">
            {t('sales.rb.nextHelp', { missing: measure(d.basis, subtractDecimals(next, accrual.turnover)), threshold: measure(d.basis, next) })}
          </p>
        )}
        <TargetsEditor targets={d.targets} editable={editable} itemOnly onChange={(targets) => set({ targets })} />
        <p className="muted small">{t('sales.rb.help')}</p>
        <div className="actions end">
          {editable && (
            <button type="submit" className="btn primary" disabled={!dirty || invalid}>
              {t('common.save')}
            </button>
          )}
          {a !== undefined && canManage && !dirty && a.status === AgreementStatus.draft && (
            <button type="button" className="btn" onClick={() => void setStatus(AgreementStatus.active)}>
              {t('sales.dr.activate')}
            </button>
          )}
          {a !== undefined && canManage && !dirty && a.status === AgreementStatus.active && (
            <button type="button" className="btn ghost danger" onClick={() => void setStatus(AgreementStatus.closed)}>
              {t('sales.rb.close')}
            </button>
          )}
        </div>
      </form>
      {a !== undefined && a.status !== AgreementStatus.draft && <SettlementsCard agreement={a} />}
    </>
  );
}

function SettlementsCard({ agreement }: { readonly agreement: RebateAgreement }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canSettle = user.data?.permissions.includes('Sales.Rebate.Settle') ?? false;
  const settlements = useRebateSettlements(agreement.id);
  const [error, setError] = useState<string | undefined>();
  const last = previousPeriod(todayIso(), agreement.periodKind);
  const period = { from: last.from < agreement.validFrom ? agreement.validFrom : last.from, to: last.to > agreement.validTo ? agreement.validTo : last.to };
  const rows = settlements.data ?? [];
  const canCalculate = canSettle && period.to >= period.from && !rows.some((s) => s.periodFrom === period.from);
  const calculate = exclusive(async () => {
    setError(undefined);
    try {
      await discountsApi.calculateSettlement(agreement.id, period.from, period.to);
      await queryClient.invalidateQueries({ queryKey: discountKeys.all });
      notify(t('sales.rs.calculated'));
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });
  return (
    <section aria-label={t('sales.rs.title')}>
      <div className="card-head">
        <h3>{t('sales.rs.title')}</h3>
        {canCalculate && (
          <button type="button" className="btn ghost" onClick={() => void calculate()}>
            {t('sales.rs.calculate', { from: dateText(period.from), to: dateText(period.to) })}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {settlements.isError && <LoadError message={errorText(settlements.error)} onRetry={() => void settlements.refetch()} />}
      {settlements.data !== undefined && rows.length === 0 && <p className="muted small">{t('sales.rs.none')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.rs.col.period')}</th>
              <th scope="col" className="num">
                {t('sales.rb.col.turnover')}
              </th>
              <th scope="col" className="num">
                {t('sales.rb.col.tier')}
              </th>
              <th scope="col" className="num">
                {t('sales.rs.col.toGrant')}
              </th>
              <th scope="col">{t('sales.rs.col.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((s) => (
              <tr key={s.id}>
                <td>
                  <Link to={`/vanzari/rabaturi/deconturi/${s.id}`}>
                    {dateText(s.periodFrom)} – {dateText(s.periodTo)}
                  </Link>
                </td>
                <td className="num">{measure(s.basis, s.turnoverNet)}</td>
                <td className="num">{numberText(s.tierPct)} %</td>
                <td className="num">{moneyText(s.toGrant)}</td>
                <td>
                  <span className={settlementPill[s.status] ?? 'pill'}>{t(`sales.rs.status.${s.status}` as TextKey)}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.rs.help')}</p>
    </section>
  );
}

/** Vânzări › Rabaturi › Decont de rabat (02.03, V6 3.5; macheta v6-06): rulajul net, pragul atins, repartizarea pe cote și nota de reducere FS-RED. */
export function RebateSettlementPage() {
  const params = useParams();
  const id = Number(params.id);
  const settlement = useRebateSettlement(Number.isInteger(id) && id > 0 ? id : undefined);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/rabaturi">{t('menu.salesRebates')}</Link> › {t('sales.rs.one')}
      </div>
      {settlement.isError && <LoadError message={errorText(settlement.error)} onRetry={() => void settlement.refetch()} />}
      {settlement.data === undefined && !settlement.isError && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {settlement.data !== undefined && <SettlementBody key={settlement.data.id} s={settlement.data} />}
    </div>
  );
}

function SettlementBody({ s }: { readonly s: RebateSettlement }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const reasons = useReasons(ReasonKind.reversal);
  const { version, tracked } = useDocumentVersion(s.rowVersion);
  const [reasonId, setReasonId] = useState<number | undefined>();
  // Eroarea tine de versiunea pe care s-a incercat, ca in `useRunner`.
  const [failed, setFailed] = useState<{ readonly rowVersion: string; readonly message: string } | undefined>();
  const error = failed?.rowVersion === s.rowVersion ? failed.message : undefined;
  const fail = (e: unknown) => {
    const message = errorText(e);
    setFailed({ rowVersion: s.rowVersion, message });
    notify(message, 'error');
  };
  const approve = exclusive(async () => {
    setFailed(undefined);
    try {
      await tracked(() => discountsApi.approveSettlement(s.id, version))();
      await queryClient.invalidateQueries({ queryKey: discountKeys.all });
      notify(t('sales.rs.approved'));
    } catch (e) {
      fail(e);
    }
  });
  const credit = exclusive(async () => {
    if (reasonId === undefined) return;
    setFailed(undefined);
    try {
      const note = await discountsApi.rebateCredit(s.id, reasonId, null, version);
      await queryClient.invalidateQueries({ queryKey: discountKeys.all });
      notify(t('sales.rs.credited'));
      void navigate(`/vanzari/facturi/${note.id}`);
    } catch (e) {
      fail(e);
    }
  });
  const totalVat = sumAmounts(s.vat.map((v) => v.vatAmount));
  const base = sumAmounts(s.vat.map((v) => v.baseAmount));
  return (
    <>
      <div className="head">
        <div>
          <h1>
            {t('sales.rs.heading', { code: s.agreementCode })}{' '}
            <span className={settlementPill[s.status] ?? 'pill'}>{t(`sales.rs.status.${s.status}` as TextKey)}</span>
          </h1>
          <div className="sub2">
            {s.partnerName} · {dateText(s.periodFrom)} – {dateText(s.periodTo)}
            {s.approvedByName == null ? '' : ` · ${t('sales.rs.approvedBy', { name: s.approvedByName })}`}
          </div>
        </div>
      </div>
      <section className="card">
        <ErrorBanner message={error} />
        <div className="kpi-row">
          <div className="kpi">
            <div className="kpi-label">{t('sales.rs.kpi.turnover')}</div>
            <div className="kpi-value">{measure(s.basis, s.turnoverNet)}</div>
            <div className="muted small">{t('sales.rs.kpi.turnoverHelp')}</div>
          </div>
          <div className="kpi">
            <div className="kpi-label">{t('sales.rb.kpi.tier')}</div>
            <div className="kpi-value">{numberText(s.tierPct)} %</div>
          </div>
          <div className="kpi">
            <div className="kpi-label">{t('sales.rs.kpi.rebate')}</div>
            <div className="kpi-value">{moneyText(s.rebateAmount)}</div>
          </div>
          <div className="kpi">
            <div className="kpi-label">{t('sales.rs.kpi.granted')}</div>
            <div className="kpi-value">{moneyText(s.alreadyGranted)}</div>
          </div>
          <div className="kpi">
            <div className="kpi-label">{t('sales.rs.col.toGrant')}</div>
            <div className="kpi-value">{moneyText(s.toGrant)}</div>
          </div>
        </div>
        <h2>{t('sales.rs.vatTitle')}</h2>
        {s.vat.length === 0 ? (
          <p className="muted">{t('sales.rs.noVat')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col" className="num">
                  {t('sales.rs.vat.rate')}
                </th>
                <th scope="col" className="num">
                  {t('sales.rb.col.turnover')}
                </th>
                <th scope="col" className="num">
                  {t('sales.rs.vat.share')}
                </th>
                <th scope="col" className="num">
                  {t('sales.rs.kpi.rebate')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.vat')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {s.vat.map((v) => (
                <tr key={`${v.vatRateId}-${v.vatCategoryCode}`}>
                  <td className="num">{numberText(v.vatPercent)} %</td>
                  <td className="num">{moneyText(v.baseAmount)}</td>
                  <td className="num">{v.sharePct == null ? '—' : `${numberText(v.sharePct)} %`}</td>
                  <td className="num">{moneyText(negateDecimal(v.rebateAmount))}</td>
                  <td className="num">{moneyText(negateDecimal(v.vatAmount))}</td>
                  <td className="num">{moneyText(negateDecimal(v.totalAmount))}</td>
                </tr>
              ))}
              <tr className="total-row">
                <th scope="row" className="num">
                  {t('sales.doc.total')}
                </th>
                <td className="num">{moneyText(base)}</td>
                <td className="num">100 %</td>
                <td className="num">{moneyText(negateDecimal(s.toGrant))}</td>
                <td className="num">{moneyText(negateDecimal(totalVat))}</td>
                <td className="num">{moneyText(negateDecimal(addDecimals(s.toGrant, totalVat)))}</td>
              </tr>
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.rs.noteHelp', { from: dateText(s.periodFrom), to: dateText(s.periodTo) })}</p>
        {s.creditNoteId != null && (
          <p>
            {t('sales.rs.creditNote')}: <Link to={`/vanzari/facturi/${s.creditNoteId}`}>{s.creditNoteNumber ?? t('sales.rs.creditDraft')}</Link>
          </p>
        )}
        <div className="actions end">
          {s.status === SettlementStatus.calculated && permissions.includes('Sales.Rebate.Settle') && (
            <button type="button" className="btn primary" onClick={() => void approve()}>
              {t('sales.rs.approve')}
            </button>
          )}
          {s.status === SettlementStatus.approved && Number(s.toGrant) > 0 && permissions.includes('Sales.CreditNote.Edit') && (
            <>
              <select
                className="cell-input"
                aria-label={t('sales.ret.reason')}
                value={reasonId ?? ''}
                onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}
              >
                <option value="">{t('sales.doc.chooseReason')}</option>
                {reasons.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.code} · {r.name}
                  </option>
                ))}
              </select>
              <button type="button" className="btn primary" disabled={reasonId === undefined} onClick={() => void credit()}>
                {t('sales.rs.emit')}
              </button>
            </>
          )}
        </div>
      </section>
    </>
  );
}
