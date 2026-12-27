import { useMemo, useState } from 'react';
import { DateInput } from '../components/DateInput';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { downloadCsv, toCsv } from '../inventory/stockReportsApi';
import { dateText } from '../sales/salesApi';
import {
  forecastApi,
  forecastGroupRows,
  forecastKeys,
  forecastYearLabel,
  monthLabel,
  nextJanuary,
  useDepreciationForecast,
  type ForecastConstruction,
} from './depreciationApi';
import { useExclusive } from '../components/useExclusive';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';

const BOOKS = ['BOOK', 'TAX', 'IFRS'] as const;
const YEARS = [1, 2, 3, 4, 5] as const;

/**
 * Mijloace fixe › Rapoarte › Proiectia amortizarii (02.15 M3 3.7, macheta m3-05): amortizarea pe 1–5 ani, pe grupe, din planurile curente, cu investitiile
 * in curs dupa data PIF estimata (editabila aici). Calculul si totalurile vin de pe server (UI-05); proiectia nu se salveaza. Achizitiile planificate nu sunt
 * incluse cat necesarul A2 nu poarta felul imobilizarii.
 */
export function DepreciationForecastPage() {
  const user = useCurrentUser();
  const canEdit = user.data?.permissions.includes('FixedAssets.Construction.Manage') ?? false;
  const [fromMonth, setFromMonth] = useState(() => nextJanuary(todayIso()));
  const [years, setYears] = useState(5);
  const [bookCode, setBookCode] = useState<string>('BOOK');
  const [includeConstructions, setIncludeConstructions] = useState(true);
  const forecast = useDepreciationForecast({ fromMonth, years, bookCode, includeConstructions });
  const rows = useMemo(() => (forecast.data === undefined ? [] : forecastGroupRows(forecast.data)), [forecast.data]);
  const queryClient = useQueryClient();
  const data = forecast.data;

  const exportCsv = () => {
    if (data === undefined) {
      return;
    }
    const csv = toCsv(
      [t('fa.forecast.month'), t('fa.forecast.existing'), t('fa.forecast.construction'), t('fa.forecast.total')],
      data.months.map((m) => [m.periodMonth.slice(0, 7), formatAmount(m.plan), formatAmount(m.construction), formatAmount(m.total)]),
    );
    downloadCsv(`proiectie-amortizare-${bookCode}-${data.fromMonth.slice(0, 7)}.csv`, csv);
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.depreciation')} › {t('menu.faForecast')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faForecast')}</h1>
          <div className="sub2">{t('fa.forecast.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className="btn ghost" disabled={data === undefined} onClick={exportCsv}>
            {t('fa.forecast.export')}
          </button>
        </div>
      </div>
      <div className="card">
        <div className="actions">
          <label>
            {t('fa.forecast.from')}{' '}
            <input
              type="month"
              value={fromMonth.slice(0, 7)}
              onChange={(e) => {
                if (e.target.value !== '') {
                  const next = `${e.target.value}-01`;
                  unsavedChanges.whenDiscarded(() => setFromMonth(next), 'form');
                }
              }}
            />
          </label>
          <label>
            {t('fa.forecast.book')}{' '}
            <select
              value={bookCode}
              onChange={(e) => {
                const next = e.target.value;
                unsavedChanges.whenDiscarded(() => setBookCode(next), 'form');
              }}
            >
              {BOOKS.map((b) => (
                <option key={b} value={b}>
                  {b}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('fa.forecast.years')}{' '}
            <select
              value={years}
              onChange={(e) => {
                const next = Number(e.target.value);
                unsavedChanges.whenDiscarded(() => setYears(next), 'form');
              }}
            >
              {YEARS.map((y) => (
                <option key={y} value={y}>
                  {t('fa.forecast.yearsOption', { count: y })}
                </option>
              ))}
            </select>
          </label>
          <label>
            <input
              type="checkbox"
              checked={includeConstructions}
              onChange={(e) => {
                const next = e.target.checked;
                unsavedChanges.whenDiscarded(() => setIncludeConstructions(next), 'form');
              }}
            />{' '}
            {t('fa.forecast.includeConstructions')}
          </label>
          <span className="muted small">{t('fa.forecast.purchasesNote')}</span>
        </div>
      </div>
      {forecast.isError && (
        <LoadError message={problemMessage(forecast.error)} onRetry={() => void queryClient.invalidateQueries({ queryKey: forecastKeys.all })} />
      )}
      {data === undefined && !forecast.isError && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {data !== undefined && (
        <>
          <div className="kpi-row">
            {data.years.map((y) => (
              <div key={y.year} className="kpi">
                <div className="kpi-label">{forecastYearLabel(y)}</div>
                <div className="kpi-value">{formatAmount(y.total)}</div>
              </div>
            ))}
          </div>
          <div className="card">
            <h2>{t('fa.forecast.byGroup', { from: monthLabel(data.fromMonth), to: monthLabel(data.toMonth) })}</h2>
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('fa.forecast.group')}</th>
                  {data.years.map((y) => (
                    <th key={y.year} scope="col" className="num">
                      {forecastYearLabel(y)}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.length === 0 && (
                  <tr>
                    <td colSpan={data.years.length + 1} className="muted">
                      {t('fa.forecast.empty')}
                    </td>
                  </tr>
                )}
                {rows.map((r) => (
                  <tr key={r.id}>
                    <td>
                      <span className="mono">{r.code}</span> {r.name}
                    </td>
                    {r.amounts.map((a, i) => (
                      <td key={i} className="num">
                        {formatAmount(a)}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <th scope="row">{t('fa.forecast.existing')}</th>
                  {data.years.map((y) => (
                    <td key={y.year} className="num">
                      {formatAmount(y.plan)}
                    </td>
                  ))}
                </tr>
                {includeConstructions && (
                  <tr>
                    <th scope="row">{t('fa.forecast.plusConstruction')}</th>
                    {data.years.map((y) => (
                      <td key={y.year} className="num">
                        {formatAmount(y.construction)}
                      </td>
                    ))}
                  </tr>
                )}
                <tr>
                  <th scope="row">{t('fa.forecast.total')}</th>
                  {data.years.map((y) => (
                    <td key={y.year} className="num">
                      <strong>{formatAmount(y.total)}</strong>
                    </td>
                  ))}
                </tr>
              </tfoot>
            </table>
            <p className="muted small">{t('fa.forecast.hint')}</p>
          </div>
          {includeConstructions && (
            <div className="card">
              <h2>{t('fa.forecast.constructions')}</h2>
              {data.constructions.length === 0 ? (
                <p className="muted">{t('fa.forecast.noConstructions')}</p>
              ) : (
                <table className="simple">
                  <thead>
                    <tr>
                      <th scope="col">{t('fa.forecast.constructionNumber')}</th>
                      <th scope="col">{t('fa.forecast.group')}</th>
                      <th scope="col" className="num">
                        {t('fa.forecast.openAmount')}
                      </th>
                      <th scope="col">{t('fa.forecast.estimatedDate')}</th>
                      <th scope="col">{t('fa.forecast.firstMonth')}</th>
                      <th scope="col" className="num">
                        {t('fa.forecast.inHorizon')}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.constructions.map((c) => (
                      // Alta prognoza, dupa „Renunt”, porneste de la data de pe server, nu de la cea la care s-a renuntat (UI-18).
                      <ConstructionRow
                        key={`${String(c.constructionId)}-${fromMonth}-${String(years)}-${bookCode}`}
                        construction={c}
                        readAt={forecast.dataUpdatedAt}
                        canEdit={canEdit}
                      />
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          )}
        </>
      )}
    </div>
  );
}

function ConstructionRow({
  construction: c,
  readAt,
  canEdit,
}: {
  readonly construction: ForecastConstruction;
  readonly readAt: number;
  readonly canEdit: boolean;
}) {
  const exclusive = useExclusive();
  const { draft, isDirty, isChanged, set, saved } = useMergedDraft({ value: c.estimatedCommissioningDate ?? '' }, null, undefined, canEdit, readAt);
  const { value } = draft;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  useConflictError(isChanged, setError);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  const save = exclusive(async () => {
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    setBusy(true);
    setError(undefined);
    try {
      await forecastApi.setEstimatedCommissioning(c.constructionId, value === '' ? null : value);
      saved(draft);
      await queryClient.invalidateQueries({ queryKey: forecastKeys.all });
      notify(t('fa.forecast.dateSaved', { number: c.number }));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  return (
    <tr>
      <td>
        <span className="mono">{c.number}</span> {c.name}
        {error !== undefined && <ErrorBanner message={error} />}
      </td>
      <td className="mono">{c.assetGroupCode}</td>
      <td className="num">{formatAmount(c.openAmount)}</td>
      <td>
        {canEdit ? (
          <>
            <DateInput aria-label={t('fa.forecast.estimatedDateFor', { number: c.number })} value={value} onChange={(next) => set({ value: next })} />{' '}
            {isDirty && (
              <button type="button" className="btn ghost" disabled={busy} onClick={() => void save()}>
                {t('common.save')}
              </button>
            )}
          </>
        ) : (
          dateText(c.estimatedCommissioningDate)
        )}
      </td>
      <td>
        {c.missingLife ? (
          <span className="pill warn">{t('fa.forecast.missingLife')}</span>
        ) : c.firstMonth != null ? (
          monthLabel(c.firstMonth)
        ) : (
          <span className="muted">{t('fa.forecast.noDate')}</span>
        )}
      </td>
      <td className="num">{formatAmount(c.amountInHorizon)}</td>
    </tr>
  );
}
