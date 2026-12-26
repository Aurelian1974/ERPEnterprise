import { useState } from 'react';
import { Link } from 'react-router';
import { DateInput } from '../components/DateInput';
import { formatDate } from '../format/date';
import { t } from '../i18n';
import { countTypeLabel, useAccuracy, useStatusReport } from './countsApi';
import { WarehouseSelect } from './LotPickers';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';

const money = (value: string | number): string => Number(value).toLocaleString('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/**
 * Stocuri › Inventar › Rapoarte (02.05, S6 10): situatia inventarelor pe gestiuni (ultimul inventar, rezultatul, gestiunile fara inventar in an,
 * Legea 82/1991) si precizia stocului pe gestiune si luna.
 */
export function CountReportsPage() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [from, setFrom] = useState(`${now.getFullYear()}-01-01`);
  const [to, setTo] = useState(todayIso());
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const status = useStatusReport(year);
  const accuracy = useAccuracy(from, to, warehouse);
  const missing = (status.data ?? []).filter((r) => r.countsInYear === 0).length;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.countReports')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.countReports')}</h1>
          <div className="sub2">{t('inv.rep.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="node-form">
          <h2 className="form-title">{t('inv.rep.statusTitle')}</h2>
          <div className="chips-row">
            <select className="chip" aria-label={t('inv.rep.year')} value={year} onChange={(e) => setYear(Number(e.target.value))}>
              {[0, 1, 2, 3].map((d) => (
                <option key={d} value={now.getFullYear() - d}>
                  {now.getFullYear() - d}
                </option>
              ))}
            </select>
            {missing > 0 && <span className="pill warn">{t('inv.rep.missing', { count: missing })}</span>}
          </div>
          {status.isError && <LoadError message={status.error.message} onRetry={() => void status.refetch()} />}
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.col.warehouse')}</th>
                <th scope="col">{t('inv.rep.lastCount')}</th>
                <th scope="col">{t('inv.count.type')}</th>
                <th scope="col" className="num">
                  {t('inv.diff.plus')}
                </th>
                <th scope="col" className="num">
                  {t('inv.diff.minus')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.inYear')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.open')}
                </th>
              </tr>
            </thead>
            <tbody>
              {(status.data ?? []).map((r) => (
                <tr key={r.warehouseId}>
                  <td>{`${r.warehouseCode} · ${r.warehouseName}`}</td>
                  <td>
                    {r.lastCountId == null ? (
                      <span className="pill warn">{t('inv.rep.never')}</span>
                    ) : (
                      <>
                        <Link to={`/stocuri/inventar?id=${r.lastCountId}`}>{r.lastNumber}</Link>
                        {r.lastReferenceAt == null ? '' : ` · ${formatDate(new Date(r.lastReferenceAt))}`}
                      </>
                    )}
                  </td>
                  <td>{r.lastCountType == null ? '—' : t(countTypeLabel(r.lastCountType))}</td>
                  <td className="num">{money(r.lastPlusValue)}</td>
                  <td className="num">{money(r.lastMinusValue)}</td>
                  <td className="num">{r.countsInYear === 0 ? <span className="pill warn">0</span> : r.countsInYear}</td>
                  <td className="num">{r.openCounts}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
      <section className="card">
        <div className="node-form">
          <h2 className="form-title">{t('inv.rep.accuracyTitle')}</h2>
          <div className="chips-row">
            <label className="picker">
              <span className="muted small">{t('inv.rep.from')}</span>
              <DateInput value={from} onChange={setFrom} />
            </label>
            <label className="picker">
              <span className="muted small">{t('inv.rep.to')}</span>
              <DateInput value={to} onChange={setTo} />
            </label>
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
          </div>
          {accuracy.isError && <LoadError message={accuracy.error.message} onRetry={() => void accuracy.refetch()} />}
          {(accuracy.data ?? []).length === 0 && !accuracy.isFetching && !accuracy.isError && <p className="muted">{t('inv.rep.noCounts')}</p>}
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.col.warehouse')}</th>
                <th scope="col">{t('inv.rep.month')}</th>
                <th scope="col" className="num">
                  {t('inv.rep.counts')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.keyLines')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.accuracy')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.absDiff')}
                </th>
                <th scope="col" className="num">
                  {t('inv.rep.netDiff')}
                </th>
              </tr>
            </thead>
            <tbody>
              {(accuracy.data ?? []).map((r) => (
                <tr key={`${r.warehouseId}-${r.month}`}>
                  <td>{r.warehouseCode}</td>
                  <td>{r.month.slice(0, 7)}</td>
                  <td className="num">{r.counts}</td>
                  <td className="num">{`${r.exactLines}/${r.keyLines}`}</td>
                  <td className="num">{`${Number(r.accuracyPct).toLocaleString('ro-RO')}%`}</td>
                  <td className="num">{money(r.absDiffValue)}</td>
                  <td className="num">{money(r.netDiffValue)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
