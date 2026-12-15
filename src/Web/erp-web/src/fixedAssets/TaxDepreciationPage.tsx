import { useState } from 'react';
import { Link } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { downloadFile } from '../api/download';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { ExportButtons, type ExportFormat } from '../reports/ExportButtons';
import { taxDepreciationKeys, taxYears, useTaxDepreciation } from './depreciationApi';

/**
 * Mijloace fixe › Amortizare › Contabil vs fiscal (02.15 M3 3.6, macheta m3-03): pe an, amortizarea contabila (D101 rd. 28), cea fiscala, partea
 * nedeductibila (plafonul lunar pe bun, de exemplu 1.500 lei la autoturismele M1, si cota nedeductibila a grupei) si deducerea (rd. 11), pe grupe si
 * pe fisele limitate. Sumele vin de pe server (UI-05); Finantele citesc aceleasi cifre in fisa impozitului pe profit.
 */
export function TaxDepreciationPage() {
  const years = taxYears(todayIso());
  const [year, setYear] = useState(years[0] ?? 2026);
  const report = useTaxDepreciation(year);
  const data = report.data;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  const onExport = async (format: ExportFormat) => {
    setBusy(true);
    setError(undefined);
    try {
      await downloadFile('/api/fixed-assets/reports/tax-differences/export', { year, format });
      notify(t('fa.report.downloaded'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.depreciation')} › {t('menu.faTaxDepreciation')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faTaxDepreciation')}</h1>
          <div className="sub2">{t('fa.tax.subtitle')}</div>
        </div>
        <div className="actions">
          <label>
            {t('fa.tax.year')}{' '}
            <select value={year} onChange={(e) => setYear(Number(e.target.value))}>
              {years.map((y) => (
                <option key={y} value={y}>
                  {y}
                </option>
              ))}
            </select>
          </label>
          <ExportButtons busy={busy} onExport={(format) => void onExport(format)} />
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {report.isError && (
        <LoadError message={problemMessage(report.error)} onRetry={() => void queryClient.invalidateQueries({ queryKey: taxDepreciationKeys.all })} />
      )}
      {data === undefined && !report.isError && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {data !== undefined && (
        <>
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-label">{t('fa.tax.book')}</div>
              <div className="kpi-value">{formatAmount(data.total.book)}</div>
              <div className="muted small">{t('fa.tax.bookHint')}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('fa.tax.tax')}</div>
              <div className="kpi-value">{formatAmount(data.total.tax)}</div>
              <div className="muted small">{t('fa.tax.taxHint')}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('fa.tax.nonDeductible')}</div>
              <div className="kpi-value">{formatAmount(data.total.nonDeductible)}</div>
              <div className="muted small">{t('fa.tax.nonDeductibleHint')}</div>
            </div>
            <div className="kpi">
              <div className="kpi-label">{t('fa.tax.deductible')}</div>
              <div className="kpi-value">{formatAmount(data.total.deductible)}</div>
              <div className="muted small">{t('fa.tax.deductibleHint')}</div>
            </div>
          </div>
          <div className="card">
            <h2>{t('fa.tax.byGroup', { year: data.year })}</h2>
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('fa.report.group')}</th>
                  <th scope="col" className="num">
                    {t('fa.report.assets')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.tax.book')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.tax.tax')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.tax.nonDeductible')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.tax.deductible')}
                  </th>
                  <th scope="col" className="num">
                    {t('fa.tax.difference')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.groups.length === 0 && (
                  <tr>
                    <td colSpan={7} className="muted">
                      {t('fa.tax.empty')}
                    </td>
                  </tr>
                )}
                {data.groups.map((g) => (
                  <tr key={g.assetGroupId}>
                    <td>
                      <span className="mono">{g.code}</span> {g.name}
                    </td>
                    <td className="num">{g.assets}</td>
                    <td className="num">{formatAmount(g.amounts.book)}</td>
                    <td className="num">{formatAmount(g.amounts.tax)}</td>
                    <td className="num">{formatAmount(g.amounts.nonDeductible)}</td>
                    <td className="num">{formatAmount(g.amounts.deductible)}</td>
                    <td className="num">{formatAmount(g.amounts.difference)}</td>
                  </tr>
                ))}
              </tbody>
              {data.groups.length > 0 && (
                <tfoot>
                  <tr>
                    <th scope="row">{t('fa.report.total')}</th>
                    <td />
                    <th className="num">{formatAmount(data.total.book)}</th>
                    <th className="num">{formatAmount(data.total.tax)}</th>
                    <th className="num">{formatAmount(data.total.nonDeductible)}</th>
                    <th className="num">{formatAmount(data.total.deductible)}</th>
                    <th className="num">{formatAmount(data.total.difference)}</th>
                  </tr>
                </tfoot>
              )}
            </table>
            <p className="muted small">{t('fa.tax.d101', { row28: formatAmount(data.d101Row28), row11: formatAmount(data.d101Row11) })}</p>
          </div>
          <div className="card">
            <h2>{t('fa.tax.limited')}</h2>
            {data.limitedAssets.length === 0 ? (
              <p className="muted">{t('fa.tax.noLimited')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('fa.report.asset')}</th>
                    <th scope="col">{t('fa.tax.rule')}</th>
                    <th scope="col" className="num">
                      {t('fa.tax.months')}
                    </th>
                    <th scope="col" className="num">
                      {t('fa.tax.tax')}
                    </th>
                    <th scope="col" className="num">
                      {t('fa.tax.nonDeductible')}
                    </th>
                    <th scope="col" className="num">
                      {t('fa.tax.deductible')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {data.limitedAssets.map((a) => (
                    <tr key={a.assetId}>
                      <td>
                        <Link to={`/mijloace-fixe/fise?id=${String(a.assetId)}`}>
                          <span className="mono">{a.inventoryNumber}</span> {a.name}
                        </Link>
                      </td>
                      <td>
                        {a.monthlyCap != null
                          ? t('fa.tax.cap', { cap: formatAmount(a.monthlyCap) })
                          : t('fa.tax.share', { share: formatAmount(a.nonDeductibleShare ?? '0') })}
                      </td>
                      <td className="num">{a.monthlyCap != null ? t('fa.tax.cappedMonths', { capped: a.cappedMonths, months: a.months }) : a.months}</td>
                      <td className="num">{formatAmount(a.amounts.tax)}</td>
                      <td className="num">{formatAmount(a.amounts.nonDeductible)}</td>
                      <td className="num">{formatAmount(a.amounts.deductible)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <p className="muted small">{t('fa.tax.limitedNote')}</p>
          </div>
        </>
      )}
    </div>
  );
}
