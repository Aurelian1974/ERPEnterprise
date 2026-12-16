import { compareDecimals, subtractDecimals, sumAmounts } from '../format/money';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { CountSelect, EmployeePicker } from './CountPickers';
import {
  countKeys,
  countsApi,
  CountStatus,
  countStatusLabel,
  countStatusTone,
  imputationTotals,
  PairKind,
  settlementParts,
  useCount,
  useDifferences,
  useSettlement,
  type CountDifference,
  type Settlement,
} from './countsApi';
import { quantityForApi } from './inventoryApi';
import { qtyToRo } from './lotsApi';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';

const money = (value: string | number | null | undefined): string =>
  value == null ? '—' : Number(value).toLocaleString('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const keyOf = (d: Pick<CountDifference, 'variantCode' | 'lotCode' | 'newLotCode' | 'serialNo'>): string =>
  d.serialNo ?? (d.lotCode != null ? `${d.variantCode}·${d.lotCode}` : d.newLotCode != null ? `${d.variantCode}·${d.newLotCode}` : d.variantCode);

/**
 * Stocuri › Inventar › Diferente de inventar (02.05, S6 3.4–3.7; machetele s6-03 si s6-04): fapticul fata de scriptic pe fiecare cheie, propunerea
 * automata, stabilirea pe linie (perisabilitate, imputabil cu persoana si pretul de inlocuire, neimputabil cu motiv, depreciere), perechile
 * (compensari si corectii de lot), perisabilitatea pe articol, imputarile, incheierea stabilirii si aprobarea peste prag.
 */
export function CountDifferencesPage() {
  const [params, setParams] = useSearchParams();
  const countId = params.get('count') === null ? undefined : Number(params.get('count'));
  const [nonZeroOnly, setNonZeroOnly] = useState(true);
  const [selected, setSelected] = useState<number | undefined>();
  const count = useCount(countId);
  const differences = useDifferences(countId, nonZeroOnly);
  const settlement = useSettlement(countId);
  const rows = differences.data ?? [];
  const editable = count.data?.status === CountStatus.CountingClosed;
  const current = rows.find((d) => d.id === selected);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.countDifferences')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.countDifferences')}</h1>
          <div className="sub2">{t('inv.diff.subtitle')}</div>
        </div>
        {count.data !== undefined && settlement.data !== undefined && countId !== undefined && (
          <SettlementActions countId={countId} status={count.data.status} settlement={settlement.data} rowVersion={count.data.rowVersion} />
        )}
      </div>
      <div className="chips-row">
        <CountSelect
          value={countId}
          onChange={(id) => {
            setSelected(undefined);
            setParams(id === undefined ? {} : { count: String(id) }, { replace: true });
          }}
          minStatus={CountStatus.CountingClosed}
        />
        <button type="button" className={`chip${nonZeroOnly ? ' on' : ''}`} aria-pressed={nonZeroOnly} onClick={() => setNonZeroOnly(!nonZeroOnly)}>
          {t('inv.diff.nonZeroOnly')}
        </button>
        {count.data !== undefined && <span className={`pill ${countStatusTone(count.data.status)}`}>{t(countStatusLabel(count.data.status))}</span>}
      </div>
      {settlement.data !== undefined && <SummaryCards settlement={settlement.data} />}
      {countId !== undefined && (
        <div className="split partners">
          <section className="card list-card" aria-label={t('menu.countDifferences')}>
            {differences.isError && <LoadError message={differences.error.message} onRetry={() => void differences.refetch()} />}
            <table className="inline-table">
              <thead>
                <tr>
                  <th scope="col">{t('inv.diff.key')}</th>
                  <th scope="col" className="num">
                    {t('inv.list.book')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.diff.counted')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.diff.diff')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.diff.unitCost')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.diff.value')}
                  </th>
                  <th scope="col">{t('inv.diff.settlement')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((d) => {
                  const parts = settlementParts(d);
                  const pending = Number(d.unsettledQty) > 0;
                  return (
                    <tr key={d.id} className={selected === d.id ? 'selected' : undefined} onClick={() => setSelected(d.id)}>
                      <td>
                        {keyOf(d)}
                        <div className="muted small">{d.variantName}</div>
                      </td>
                      <td className="num">{qtyToRo(d.bookQty)}</td>
                      <td className="num">{qtyToRo(d.countedQty)}</td>
                      <td className="num">{Number(d.diffQty) > 0 ? `+${qtyToRo(d.diffQty)}` : qtyToRo(d.diffQty)}</td>
                      <td className="num">{money(d.unitCost)}</td>
                      <td className="num">{money(d.diffValue)}</td>
                      <td>
                        {d.isForeignSerial ? (
                          <span className="pill violet">{t('inv.count.line.foreignSerialShort')}</span>
                        ) : Number(d.diffQty) === 0 ? (
                          <span className="muted small">{t('inv.diff.none')}</span>
                        ) : (
                          parts.map((p) => <span key={p.key} className="pill ok">{`${t(p.key)} ${qtyToRo(p.qty)}`}</span>)
                        )}
                        {pending && <span className="pill warn">{t('inv.diff.unsettled', { qty: qtyToRo(d.unsettledQty) })}</span>}
                        {d.isDepreciationProposal && <span className="pill violet">{t('inv.diff.depreciation')}</span>}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </section>
          <section className="card detail-card">
            {current === undefined ? (
              <p className="muted empty-detail">{t('inv.diff.select')}</p>
            ) : (
              <SettleForm key={`${current.id}-${current.rowVersion}`} countId={countId} difference={current} editable={editable} />
            )}
          </section>
        </div>
      )}
      {countId !== undefined && settlement.data !== undefined && (
        <div className="split partners">
          <section className="card">
            <ShrinkageAndImputations settlement={settlement.data} />
          </section>
          <section className="card">
            <Pairs countId={countId} settlement={settlement.data} differences={rows} editable={editable} />
          </section>
        </div>
      )}
    </div>
  );
}

function SummaryCards({ settlement }: { readonly settlement: Settlement }) {
  const s = settlement.summary;
  const imputed = imputationTotals(settlement.imputations);
  return (
    <div className="kpi-row">
      <div className="kpi">
        <div className="kpi-label">{t('inv.diff.plus')}</div>
        <div className="kpi-value">{`+${money(s.plusValue)}`}</div>
      </div>
      <div className="kpi">
        <div className="kpi-label">{t('inv.diff.minus')}</div>
        <div className="kpi-value">{`−${money(s.minusValue)}`}</div>
      </div>
      <div className="kpi">
        <div className="kpi-label">{t('inv.count.mode.shrinkage')}</div>
        <div className="kpi-value">{money(s.shrinkageValue)}</div>
      </div>
      <div className="kpi">
        <div className="kpi-label">{t('inv.diff.imputed')}</div>
        <div className="kpi-value">{money(sumAmounts(imputed.map((p) => p.total)))}</div>
        <div className="muted small">{imputed.map((p) => p.person).join(', ')}</div>
      </div>
      <div className="kpi">
        <div className="kpi-label">{t('inv.diff.unsettledLines')}</div>
        <div className="kpi-value">{s.unsettledLines}</div>
      </div>
    </div>
  );
}

function SettlementActions({
  countId,
  status,
  settlement,
  rowVersion,
}: {
  readonly countId: number;
  readonly status: number;
  readonly settlement: Settlement;
  readonly rowVersion: string;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const run = exclusive(async (action: () => Promise<unknown>, done: TextKey) => {
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: countKeys.all });
      notify(t(done));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  });
  const s = settlement.summary;
  return (
    <div className="actions">
      {status === CountStatus.CountingClosed && (
        <>
          <button
            type="button"
            className="btn ghost"
            onClick={() =>
              void run(async () => {
                const r = await countsApi.propose(countId);
                notify(t('inv.diff.proposedDetail', { lots: r.lotCorrections, pairs: r.compensations, shrinkage: r.shrinkageLines, open: r.unsettledLines }));
              }, 'inv.diff.proposed')
            }
          >
            {t('inv.diff.propose')}
          </button>
          <button
            type="button"
            className="btn"
            disabled={s.unsettledLines > 0}
            onClick={() => void run(() => countsApi.completeSettlement(countId, rowVersion), 'inv.diff.completed')}
          >
            {t('inv.diff.complete')}
          </button>
        </>
      )}
      {status === CountStatus.Settled && (
        <>
          <button type="button" className="btn ghost" onClick={() => void run(() => countsApi.reopenSettlement(countId, rowVersion), 'inv.diff.reopened')}>
            {t('inv.diff.reopen')}
          </button>
          {s.needsApproval && s.approvedAt == null && (
            <button type="button" className="btn" onClick={() => void run(() => countsApi.approve(countId, rowVersion), 'inv.diff.approved')}>
              {t('inv.diff.approve')}
            </button>
          )}
        </>
      )}
    </div>
  );
}

function SettleForm({ countId, difference, editable }: { readonly countId: number; readonly difference: CountDifference; readonly editable: boolean }) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const d = difference;
  const [shrinkage, setShrinkage] = useState(qtyToRo(d.shrinkageQty));
  const [chargeable, setChargeable] = useState(qtyToRo(d.chargeableQty));
  const [nonChargeable, setNonChargeable] = useState(qtyToRo(d.nonChargeableQty));
  const [reason, setReason] = useState(d.nonChargeableReason ?? '');
  const [price, setPrice] = useState(qtyToRo(d.replacementPrice));
  const [person, setPerson] = useState<{ id: number; name: string } | undefined>();
  const [deprPct, setDeprPct] = useState('');
  const [deprReason, setDeprReason] = useState('');
  const minus = Number(d.diffQty) < 0 && !d.isForeignSerial;
  const refresh = () => queryClient.invalidateQueries({ queryKey: countKeys.all });

  const save = exclusive(async () => {
    const values = [shrinkage, chargeable, nonChargeable].map((v) => (v.trim() === '' ? '0' : quantityForApi(v)));
    const priceApi = price.trim() === '' ? null : quantityForApi(price);
    if (values.some((v) => v === null)) {
      notify(t('inv.diff.invalidQty'), 'error');
      return;
    }
    try {
      await countsApi.settle({
        inventoryCountId: countId,
        id: d.id,
        shrinkageQty: values[0] ?? '0',
        chargeableQty: values[1] ?? '0',
        nonChargeableQty: values[2] ?? '0',
        nonChargeableReason: reason.trim() === '' ? null : reason.trim(),
        replacementPrice: priceApi,
        imputations: person === undefined || Number(values[1]) === 0 ? [] : [{ employeeId: person.id, partnerId: null, sharePct: '100' }],
        rowVersion: d.rowVersion,
      });
      await refresh();
      notify(t('inv.diff.settled'));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  });

  const depreciation = async (isProposal: boolean) => {
    try {
      await countsApi.depreciation({
        inventoryCountId: countId,
        id: d.id,
        isProposal,
        percent: isProposal ? quantityForApi(deprPct) : null,
        reason: isProposal ? deprReason.trim() : null,
      });
      await refresh();
      notify(t(isProposal ? 'inv.diff.depreciationSaved' : 'inv.diff.depreciationRemoved'));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  };

  return (
    <div className="node-form">
      <h2 className="form-title">{keyOf(d)}</h2>
      <p className="muted small">{`${d.variantName} · ${t('inv.diff.diff')} ${qtyToRo(d.diffQty)} · ${money(d.diffValue)} lei`}</p>
      <dl className="facts">
        <dt>{t('inv.count.mode.compensation')}</dt>
        <dd>{qtyToRo(d.compensatedQty)}</dd>
        <dt>{t('inv.count.mode.lotCorrection')}</dt>
        <dd>{qtyToRo(d.lotCorrectionQty)}</dd>
        {minus && (
          <>
            <dt>{t('inv.diff.unsettledShort')}</dt>
            <dd>{qtyToRo(d.unsettledQty)}</dd>
          </>
        )}
      </dl>
      {minus && editable && (
        <div className="form-grid">
          <label className="picker">
            <span className="muted small">{t('inv.count.mode.shrinkage')}</span>
            <input className="cell-input num" aria-label={t('inv.count.mode.shrinkage')} value={shrinkage} onChange={(e) => setShrinkage(e.target.value)} />
          </label>
          <label className="picker">
            <span className="muted small">{t('inv.count.mode.chargeable')}</span>
            <input className="cell-input num" aria-label={t('inv.count.mode.chargeable')} value={chargeable} onChange={(e) => setChargeable(e.target.value)} />
          </label>
          <label className="picker">
            <span className="muted small">{t('inv.diff.replacementPrice')}</span>
            <input className="cell-input num" aria-label={t('inv.diff.replacementPrice')} value={price} onChange={(e) => setPrice(e.target.value)} />
          </label>
          <EmployeePicker value={person} onChange={setPerson} placeholder={t('inv.diff.imputedTo')} />
          <label className="picker">
            <span className="muted small">{t('inv.count.mode.nonChargeable')}</span>
            <input
              className="cell-input num"
              aria-label={t('inv.count.mode.nonChargeable')}
              value={nonChargeable}
              onChange={(e) => setNonChargeable(e.target.value)}
            />
          </label>
          <input
            className="cell-input"
            placeholder={t('inv.diff.nonChargeableReason')}
            aria-label={t('inv.diff.nonChargeableReason')}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
          <button type="button" className="btn" onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
      {!minus && <p className="muted small">{t(d.isForeignSerial ? 'inv.diff.foreignHint' : 'inv.diff.plusHint')}</p>}
      {(editable || d.isDepreciationProposal) && (
        <div className="form-grid">
          <h3>{t('inv.diff.depreciation')}</h3>
          {d.isDepreciationProposal ? (
            <button type="button" className="btn ghost" disabled={!editable} onClick={() => void depreciation(false)}>
              {t('inv.diff.removeDepreciation')}
            </button>
          ) : (
            <>
              <input
                className="cell-input num"
                placeholder={t('inv.diff.depreciationPct')}
                aria-label={t('inv.diff.depreciationPct')}
                value={deprPct}
                onChange={(e) => setDeprPct(e.target.value)}
              />
              <input
                className="cell-input"
                placeholder={t('inv.diff.depreciationReason')}
                aria-label={t('inv.diff.depreciationReason')}
                value={deprReason}
                onChange={(e) => setDeprReason(e.target.value)}
              />
              <button
                type="button"
                className="btn ghost"
                disabled={quantityForApi(deprPct) === null || deprReason.trim() === ''}
                onClick={() => void depreciation(true)}
              >
                {t('inv.diff.proposeDepreciation')}
              </button>
            </>
          )}
        </div>
      )}
    </div>
  );
}

function ShrinkageAndImputations({ settlement }: { readonly settlement: Settlement }) {
  const imputed = imputationTotals(settlement.imputations);
  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.diff.shrinkageTitle')}</h2>
      {settlement.shrinkage.length === 0 ? (
        <p className="muted">{t('inv.diff.noMinus')}</p>
      ) : (
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col">{t('inv.list.item')}</th>
              <th scope="col">{t('inv.diff.norm')}</th>
              <th scope="col" className="num">
                {t('inv.diff.base')}
              </th>
              <th scope="col" className="num">
                {t('inv.diff.admitted')}
              </th>
              <th scope="col" className="num">
                {t('inv.diff.minusQty')}
              </th>
              <th scope="col" className="num">
                {t('inv.diff.applied')}
              </th>
            </tr>
          </thead>
          <tbody>
            {settlement.shrinkage.map((x) => (
              <tr key={x.itemVariantId}>
                <td>
                  {x.variantCode}
                  <div className="muted small">{x.variantName}</div>
                </td>
                <td>
                  {x.percent == null ? t('inv.diff.noNorm') : `${qtyToRo(x.percent)}%`}
                  <div className="muted small">{x.legalReference ?? ''}</div>
                </td>
                <td className="num">{qtyToRo(x.baseQty)}</td>
                <td className="num">{qtyToRo(x.admittedQty)}</td>
                <td className="num">{qtyToRo(x.minusQty)}</td>
                <td className="num">{qtyToRo(x.shrinkageQty)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <h3>{t('inv.diff.imputations')}</h3>
      {imputed.length === 0 ? (
        <p className="muted">{t('inv.diff.noImputations')}</p>
      ) : (
        imputed.map((p) => (
          <p key={p.person}>{t('inv.diff.imputedLine', { person: p.person, amount: money(p.amount), vat: money(p.vat), total: money(p.total) })}</p>
        ))
      )}
    </div>
  );
}

function Pairs({
  countId,
  settlement,
  differences,
  editable,
}: {
  readonly countId: number;
  readonly settlement: Settlement;
  readonly differences: readonly CountDifference[];
  readonly editable: boolean;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [kind, setKind] = useState<number>(PairKind.Compensation);
  const [minus, setMinus] = useState<number | undefined>();
  const [plus, setPlus] = useState<number | undefined>();
  const [qty, setQty] = useState('');
  const minuses = differences.filter((d) => Number(d.diffQty) < 0 && !d.isForeignSerial && Number(d.unsettledQty) > 0);
  const pluses = differences.filter(
    (d) => Number(d.diffQty) > 0 && !d.isForeignSerial && compareDecimals(subtractDecimals(d.diffQty, d.compensatedQty, d.lotCorrectionQty)) > 0,
  );
  const run = exclusive(async (action: () => Promise<unknown>, done: TextKey) => {
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: countKeys.all });
      notify(t(done));
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  });
  const qtyApi = quantityForApi(qty);

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.diff.pairsTitle')}</h2>
      {settlement.pairs.length === 0 && <p className="muted">{t('inv.diff.noPairs')}</p>}
      {settlement.pairs.map((p) => (
        <div key={p.id} className="banner">
          {p.kind === PairKind.Compensation
            ? t('inv.diff.compensationLine', {
                minus: p.minusVariantCode,
                plus: p.plusVariantCode,
                group: p.confusableGroupCode ?? '',
                qty: qtyToRo(p.qty),
                value: money(p.valueDiff),
              })
            : t('inv.diff.lotCorrectionLine', { item: p.minusVariantCode, from: p.minusLotCode ?? '', to: p.plusLotCode ?? '', qty: qtyToRo(p.qty) })}
          {p.isProposed && <span className="pill violet">{t('inv.diff.proposedTag')}</span>}
          {editable && (
            <button type="button" className="btn ghost" onClick={() => void run(() => countsApi.deletePair(countId, p.id), 'inv.diff.pairDeleted')}>
              {t('inv.diff.refuse')}
            </button>
          )}
        </div>
      ))}
      {editable && (
        <div className="form-grid">
          <select className="chip" aria-label={t('inv.diff.pairKind')} value={kind} onChange={(e) => setKind(Number(e.target.value))}>
            <option value={PairKind.Compensation}>{t('inv.count.mode.compensation')}</option>
            <option value={PairKind.LotCorrection}>{t('inv.count.mode.lotCorrection')}</option>
          </select>
          <select
            className="chip"
            aria-label={t('inv.diff.minus')}
            value={minus ?? ''}
            onChange={(e) => setMinus(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('inv.diff.chooseMinus')}</option>
            {minuses.map((d) => (
              <option key={d.id} value={d.id}>{`${keyOf(d)} · ${qtyToRo(d.unsettledQty)}`}</option>
            ))}
          </select>
          <select
            className="chip"
            aria-label={t('inv.diff.plus')}
            value={plus ?? ''}
            onChange={(e) => setPlus(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('inv.diff.choosePlus')}</option>
            {pluses.map((d) => (
              <option key={d.id} value={d.id}>{`${keyOf(d)} · +${qtyToRo(d.diffQty)}`}</option>
            ))}
          </select>
          <input
            className="cell-input num"
            placeholder={t('inv.prop.qty')}
            aria-label={t('inv.prop.qty')}
            value={qty}
            onChange={(e) => setQty(e.target.value)}
          />
          <button
            type="button"
            className="btn"
            disabled={minus === undefined || plus === undefined || qtyApi === null}
            onClick={() =>
              void run(
                () =>
                  countsApi.savePair({
                    inventoryCountId: countId,
                    kind,
                    minusDifferenceId: minus ?? 0,
                    plusDifferenceId: plus ?? 0,
                    qty: qtyApi ?? '0',
                    employeeId: null,
                  }),
                'inv.diff.pairSaved',
              )
            }
          >
            {t('inv.diff.addPair')}
          </button>
        </div>
      )}
      <div className="banner dashed">{t('inv.diff.pairsHint')}</div>
    </div>
  );
}
