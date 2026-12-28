import { addDecimals, compareDecimals, negateDecimal, subtractDecimals } from '../format/money';
import { useSearchParams } from 'react-router';
import { fileToBase64 } from '../api/download';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { CountSelect } from './CountPickers';
import {
  CommissionRole,
  countKeys,
  countsApi,
  CountStatus,
  countStatusLabel,
  countStatusTone,
  finalizeChecks,
  imputationTotals,
  roleLabel,
  saveInventoryFile,
  useCount,
  useCounts,
  useDifferences,
  useSettlement,
} from './countsApi';
import { qtyToRo } from './lotsApi';
import { LoadError } from '../components/LoadError';
import { useToastAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

const money = (value: number | string): string => Number(value).toLocaleString('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/**
 * Stocuri › Inventar › Finalizare si proces-verbal (02.05, S6 3.9; macheta s6-05): verificarile, ce se genereaza la data de referinta (DI, SL,
 * imputarile), procesul-verbal semnat atasat si tiparit, finalizarea. Serverul reface toate verificarile (54656, 54657, 54663–54665).
 */
export function CountFinalizePage() {
  const [params, setParams] = useSearchParams();
  const countId = params.get('count') === null ? undefined : Number(params.get('count'));
  const { notify } = useNotifier();
  const count = useCount(countId);
  const settlement = useSettlement(countId);
  const differences = useDifferences(countId, true);
  const c = count.data;
  const s = settlement.data;
  const rows = (differences.data ?? []).filter((d) => !d.isForeignSerial);
  const { run } = useToastAction(countKeys.all);
  const can = useStockRights();
  const counts = useCounts(undefined, false);
  const failed = [counts, count, settlement, differences].find((q) => q.isError && q.data === undefined);
  const upload = async (file: File | undefined) => {
    if (file === undefined || c === undefined) return;
    await run(
      async () => countsApi.attach(c.id, 2, file.name, file.type === '' ? 'application/pdf' : file.type, await fileToBase64(file)),
      'inv.count.attached',
    );
  };
  const checks = c !== undefined && s !== undefined ? finalizeChecks(c, s, c.minutesFileId != null) : [];
  const minusRows = rows.filter((d) => Number(d.diffQty) < 0 && compareDecimals(addDecimals(d.diffQty, d.lotCorrectionQty)) < 0);
  const plusRows = rows.filter((d) => Number(d.diffQty) > 0 && compareDecimals(subtractDecimals(d.diffQty, d.lotCorrectionQty)) > 0);
  const lotRows = rows.filter((d) => Number(d.diffQty) < 0 && Number(d.lotCorrectionQty) > 0);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.counts')} › {t('inv.count.finalizeTitle')}
      </div>
      <div className="head">
        <div>
          <h1>{t('inv.count.finalizeTitle')}</h1>
          <div className="sub2">{t('inv.fin.subtitle')}</div>
        </div>
        {c !== undefined && (
          <div className="actions">
            {c.status >= CountStatus.CountingClosed && (
              <button
                type="button"
                className="btn ghost"
                onClick={() => void run(async () => saveInventoryFile(await countsApi.printMinutes(c.id)), 'inv.count.printed')}
              >
                {t('inv.count.printMinutes')}
              </button>
            )}
            {c.status === CountStatus.Settled && can('Count.Finalize') && (
              <button
                type="button"
                className="btn"
                disabled={checks.some((x) => !x.ok)}
                onClick={() =>
                  void run(async () => {
                    const r = await countsApi.finalize(c.id, c.rowVersion);
                    if (r.warning != null) notify(r.warning);
                  }, 'inv.fin.done')
                }
              >
                {t('inv.fin.finalize')}
              </button>
            )}
          </div>
        )}
      </div>
      <div className="chips-row">
        <CountSelect
          value={countId}
          onChange={(id) => setParams(id === undefined ? {} : { count: String(id) }, { replace: true })}
          minStatus={CountStatus.CountingClosed}
        />
        {c !== undefined && <span className={`pill ${countStatusTone(c.status)}`}>{t(countStatusLabel(c.status))}</span>}
      </div>
      {failed !== undefined && <LoadError message={failed.error?.message} onRetry={() => void failed.refetch()} />}
      {c !== undefined && s !== undefined && (
        <div className="split partners">
          <section className="card">
            <div className="node-form">
              <h2 className="form-title">{`${c.number} · ${c.warehouseCode}`}</h2>
              <p className="muted small">{c.commission.map((m) => `${m.name} (${t(roleLabel(m.role))})`).join(' · ')}</p>
              <h3>{t('inv.fin.checks')}</h3>
              <ul className="check-list">
                {checks.map((x) => (
                  <li
                    key={x.key}
                    className={x.ok ? 'ok' : 'bad'}
                  >{`${x.ok ? '✓' : '✗'} ${t(x.key, { threshold: money(s.summary.approvalThreshold ?? 0) })}`}</li>
                ))}
              </ul>
              {c.status !== CountStatus.Finalized && can('Count.Manage') && (
                <label className="picker">
                  <span className="muted small">{t(c.minutesFileId == null ? 'inv.fin.attachMinutes' : 'inv.fin.replaceMinutes')}</span>
                  <input
                    type="file"
                    accept="application/pdf,image/*"
                    aria-label={t('inv.fin.attachMinutes')}
                    onChange={(e) => void upload(e.target.files?.[0])}
                  />
                </label>
              )}
              <h3>{t('inv.fin.signatures')}</h3>
              <table className="inline-table">
                <tbody>
                  {c.commission.map((m) => (
                    <tr key={m.employeeId}>
                      <td>{m.name}</td>
                      <td>
                        {t(roleLabel(m.role))}
                        {m.role === CommissionRole.Attends ? ` · ${t('inv.fin.keeperSigns')}` : ''}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
          <section className="card">
            <div className="node-form">
              <h2 className="form-title">
                {t('inv.fin.generated', { date: c.referenceAt == null ? '' : new Date(c.referenceAt).toLocaleDateString('ro-RO') })}
              </h2>
              <table className="inline-table">
                <thead>
                  <tr>
                    <th scope="col">{t('inv.fin.document')}</th>
                    <th scope="col">{t('inv.fin.content')}</th>
                    <th scope="col" className="num">
                      {t('inv.diff.value')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {minusRows.length > 0 && (
                    <tr>
                      <td>{c.differenceNumber ?? 'DI'}</td>
                      <td>{`COUNT_MINUS: ${minusRows.map((d) => `${d.variantCode} ${qtyToRo(negateDecimal(addDecimals(d.diffQty, d.lotCorrectionQty)))}`).join(', ')}`}</td>
                      <td className="num">{`−${money(s.summary.minusValue)}`}</td>
                    </tr>
                  )}
                  {plusRows.length > 0 && (
                    <tr>
                      <td>{c.differenceNumber ?? 'DI'}</td>
                      <td>{`COUNT_PLUS: ${plusRows.map((d) => `${d.variantCode} ${qtyToRo(subtractDecimals(d.diffQty, d.lotCorrectionQty))}`).join(', ')}`}</td>
                      <td className="num">{`+${money(s.summary.plusValue)}`}</td>
                    </tr>
                  )}
                  {lotRows.length > 0 && (
                    <tr>
                      <td>SL</td>
                      <td>{lotRows.map((d) => `${d.variantCode} ${qtyToRo(d.lotCorrectionQty)}`).join(', ')}</td>
                      <td className="num">0,00</td>
                    </tr>
                  )}
                  {imputationTotals(s.imputations).map((p) => (
                    <tr key={p.person}>
                      <td>ImputareInventar</td>
                      <td>{p.person}</td>
                      <td className="num">{money(p.total)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {c.status === CountStatus.Finalized ? (
                <div className="banner">{t('inv.fin.finalized', { di: c.differenceNumber ?? '—', date: c.accountingDate ?? '' })}</div>
              ) : (
                <div className="banner dashed">{t('inv.fin.hint')}</div>
              )}
            </div>
          </section>
        </div>
      )}
    </div>
  );
}
