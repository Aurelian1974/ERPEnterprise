import { compareDecimals, subtractDecimals, sumAmounts } from '../format/money';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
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
  useCounts,
  useDifferences,
  useSettlement,
  type CountDifference,
  type Settlement,
} from './countsApi';
import { quantityForApi, quantityForEdit } from './inventoryApi';
import { qtyToRo } from './lotsApi';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useToastAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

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
  const counts = useCounts(undefined, false);
  const failed = [counts, count, settlement].find((q) => q.isError && q.data === undefined);
  const rows = differences.data ?? [];
  // Ultimele linii citite ale inventarului din adresă: formularele se sprijină pe ele și când citirea cu alt filtru eșuează.
  const [known, setKnown] = useState<{ readonly countId: number | undefined; readonly rows: readonly CountDifference[] }>({ countId, rows: [] });
  if (known.countId !== countId) {
    // Ajustare la randare (UI-19): alt inventar ales (după confirmare, dacă era ceva nesalvat) închide linia deschisă.
    setKnown({ countId, rows: [] });
    setSelected(undefined);
  } else if (differences.data !== undefined && !differences.isPlaceholderData && differences.data !== known.rows) {
    setKnown({ countId, rows: differences.data });
  }
  // Cât se citește alt inventar, pe ecran sunt încă starea și stabilirea celui dinainte: nicio acțiune nu pleacă de la ele.
  const stale = count.isPlaceholderData || settlement.isPlaceholderData;
  const canSettle = useStockRights()('Count.Settle');
  const editable = count.data?.status === CountStatus.CountingClosed && !stale && canSettle;
  const current = known.rows.find((d) => d.id === selected);
  // Formularele pornesc din nou după o acțiune care a schimbat stabilirea, cu acordul utilizatorului pentru ce era scris în ele.
  const [formNo, setFormNo] = useState(0);
  const open = (id: number) => {
    if (id !== selected) {
      unsavedChanges.whenDiscarded(() => setSelected(id), 'form');
    }
  };
  const toggleNonZero = () => {
    if (!nonZeroOnly && current !== undefined && Number(current.diffQty) === 0 && !current.isForeignSerial) {
      // Linia deschisă, fără diferență, iese din listă odată cu filtrul.
      unsavedChanges.whenDiscarded(() => {
        setSelected(undefined);
        setNonZeroOnly(true);
      }, 'form');
    } else {
      setNonZeroOnly(!nonZeroOnly);
    }
  };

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
          <SettlementActions
            countId={countId}
            status={count.data.status}
            settlement={settlement.data}
            rowVersion={count.data.rowVersion}
            stale={stale}
            onDone={() => setFormNo((n) => n + 1)}
          />
        )}
      </div>
      <div className="chips-row">
        <CountSelect
          value={countId}
          onChange={(id) => setParams(id === undefined ? {} : { count: String(id) }, { replace: true })}
          minStatus={CountStatus.CountingClosed}
        />
        <button type="button" className={`chip${nonZeroOnly ? ' on' : ''}`} aria-pressed={nonZeroOnly} onClick={toggleNonZero}>
          {t('inv.diff.nonZeroOnly')}
        </button>
        {count.data !== undefined && <span className={`pill ${countStatusTone(count.data.status)}`}>{t(countStatusLabel(count.data.status))}</span>}
      </div>
      {failed !== undefined && <LoadError message={failed.error?.message} onRetry={() => void failed.refetch()} />}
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
                    <tr key={d.id} className={selected === d.id ? 'selected' : undefined} onClick={() => open(d.id)}>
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
              <SettleForm key={`${String(current.id)}-${String(formNo)}`} countId={countId} difference={current} editable={editable} />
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
            <Pairs key={`${String(countId)}-${String(formNo)}`} countId={countId} settlement={settlement.data} differences={known.rows} editable={editable} />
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
  stale,
  onDone,
}: {
  readonly countId: number;
  readonly status: number;
  readonly settlement: Settlement;
  readonly rowVersion: string;
  /** Datele sunt ale inventarului dinainte. */
  readonly stale: boolean;
  /** Acțiunea a reușit: formularele de pe ecran pornesc din nou din datele serverului. */
  readonly onDone: () => void;
}) {
  const { notify } = useNotifier();
  const action = useToastAction(countKeys.all);
  // Toate pleacă de la starea salvată și refac sau închid și linia, și perechea în lucru: întreabă de tot ce e nesalvat pe ecran.
  const run = (work: () => Promise<unknown>, done: TextKey) => action.run(work, done, onDone, 'screen');
  const s = settlement.summary;
  const can = useStockRights();
  return (
    <div className="actions">
      {status === CountStatus.CountingClosed && can('Count.Settle') && (
        <>
          <button
            type="button"
            className="btn ghost"
            disabled={stale}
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
            disabled={stale || s.unsettledLines > 0}
            onClick={() => void run(() => countsApi.completeSettlement(countId, rowVersion), 'inv.diff.completed')}
          >
            {t('inv.diff.complete')}
          </button>
        </>
      )}
      {status === CountStatus.Settled && (
        <>
          {can('Count.Settle') && (
            <button
              type="button"
              className="btn ghost"
              disabled={stale}
              onClick={() => void run(() => countsApi.reopenSettlement(countId, rowVersion), 'inv.diff.reopened')}
            >
              {t('inv.diff.reopen')}
            </button>
          )}
          {s.needsApproval && s.approvedAt == null && can('Count.Approve') && (
            <button type="button" className="btn" disabled={stale} onClick={() => void run(() => countsApi.approve(countId, rowVersion), 'inv.diff.approved')}>
              {t('inv.diff.approve')}
            </button>
          )}
        </>
      )}
    </div>
  );
}

/** Stabilirea unei linii, așa cum e scrisă în formular. */
interface SettleDraft {
  readonly shrinkage: string;
  readonly chargeable: string;
  readonly nonChargeable: string;
  readonly reason: string;
  readonly price: string;
  readonly person: { id: number; name: string } | undefined;
}

function SettleForm({ countId, difference, editable }: { readonly countId: number; readonly difference: CountDifference; readonly editable: boolean }) {
  const { run } = useToastAction(countKeys.all);
  const { notify } = useNotifier();
  const d = difference;
  // Două salvări separate pe aceeași linie: stabilirea și deprecierea. Fiecare păstrează ce e scris în cealaltă, iar stabilirea ia
  // versiunea nouă a liniei la recitire. Persoana nu vine de pe server, deci după salvare rămâne nealeasă.
  const settle = useMergedDraft<SettleDraft>(
    {
      shrinkage: quantityForEdit(d.shrinkageQty),
      chargeable: quantityForEdit(d.chargeableQty),
      nonChargeable: quantityForEdit(d.nonChargeableQty),
      reason: d.nonChargeableReason ?? '',
      price: quantityForEdit(d.replacementPrice),
      person: undefined,
    },
    d.rowVersion,
  );
  const { shrinkage, chargeable, nonChargeable, reason, price, person } = settle.draft;
  const [deprPct, setDeprPct] = useState('');
  const [deprReason, setDeprReason] = useState('');
  const minus = Number(d.diffQty) < 0 && !d.isForeignSerial;
  const depreciationGuard = useDraftGuard([deprPct, deprReason]);

  const save = async () => {
    const values = [shrinkage, chargeable, nonChargeable].map((v) => (v.trim() === '' ? '0' : quantityForApi(v)));
    const priceApi = price.trim() === '' ? null : quantityForApi(price);
    if (values.some((v) => v === null)) {
      notify(t('inv.diff.invalidQty'), 'error');
      return;
    }
    await run(
      () =>
        countsApi.settle({
          inventoryCountId: countId,
          id: d.id,
          shrinkageQty: values[0] ?? '0',
          chargeableQty: values[1] ?? '0',
          nonChargeableQty: values[2] ?? '0',
          nonChargeableReason: reason.trim() === '' ? null : reason.trim(),
          replacementPrice: priceApi,
          imputations: person === undefined || Number(values[1]) === 0 ? [] : [{ employeeId: person.id, partnerId: null, sharePct: '100' }],
          rowVersion: settle.version ?? d.rowVersion,
        }),
      'inv.diff.settled',
      (saved) => settle.saved(settle.draft, saved.rowVersion),
    );
  };

  const depreciation = (isProposal: boolean) =>
    run(
      () =>
        countsApi.depreciation({
          inventoryCountId: countId,
          id: d.id,
          isProposal,
          percent: isProposal ? quantityForApi(deprPct) : null,
          reason: isProposal ? deprReason.trim() : null,
        }),
      isProposal ? 'inv.diff.depreciationSaved' : 'inv.diff.depreciationRemoved',
      () => {
        setDeprPct('');
        setDeprReason('');
        depreciationGuard.markClean();
      },
    );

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
            <input
              className="cell-input num"
              aria-label={t('inv.count.mode.shrinkage')}
              value={shrinkage}
              onChange={(e) => settle.set({ shrinkage: e.target.value })}
            />
          </label>
          <label className="picker">
            <span className="muted small">{t('inv.count.mode.chargeable')}</span>
            <input
              className="cell-input num"
              aria-label={t('inv.count.mode.chargeable')}
              value={chargeable}
              onChange={(e) => settle.set({ chargeable: e.target.value })}
            />
          </label>
          <label className="picker">
            <span className="muted small">{t('inv.diff.replacementPrice')}</span>
            <input
              className="cell-input num"
              aria-label={t('inv.diff.replacementPrice')}
              value={price}
              onChange={(e) => settle.set({ price: e.target.value })}
            />
          </label>
          <EmployeePicker value={person} onChange={(value) => settle.set({ person: value })} placeholder={t('inv.diff.imputedTo')} />
          <label className="picker">
            <span className="muted small">{t('inv.count.mode.nonChargeable')}</span>
            <input
              className="cell-input num"
              aria-label={t('inv.count.mode.nonChargeable')}
              value={nonChargeable}
              onChange={(e) => settle.set({ nonChargeable: e.target.value })}
            />
          </label>
          <input
            className="cell-input"
            placeholder={t('inv.diff.nonChargeableReason')}
            aria-label={t('inv.diff.nonChargeableReason')}
            value={reason}
            onChange={(e) => settle.set({ reason: e.target.value })}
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
  const { run } = useToastAction(countKeys.all);
  const [kind, setKind] = useState<number>(PairKind.Compensation);
  const [chosenMinus, setMinus] = useState<number | undefined>();
  const [chosenPlus, setPlus] = useState<number | undefined>();
  const [qty, setQty] = useState('');
  const minuses = differences.filter((d) => Number(d.diffQty) < 0 && !d.isForeignSerial && Number(d.unsettledQty) > 0);
  const pluses = differences.filter(
    (d) => Number(d.diffQty) > 0 && !d.isForeignSerial && compareDecimals(subtractDecimals(d.diffQty, d.compensatedQty, d.lotCorrectionQty)) > 0,
  );
  // O linie stabilită între timp iese din listă: alegerea ei nu se mai trimite și nu mai e o modificare.
  const minus = minuses.find((d) => d.id === chosenMinus)?.id;
  const plus = pluses.find((d) => d.id === chosenPlus)?.id;
  // Perechea ține de tot ecranul: alegerea altei linii nu o atinge, deci nu întreabă de ea.
  const guard = useDraftGuard([kind, minus, plus, qty], 'page');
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
                guard.markClean,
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
