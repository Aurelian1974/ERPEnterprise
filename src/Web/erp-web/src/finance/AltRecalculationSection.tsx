import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { isoToday } from '../users/userModel';
import { chartKeys } from './AltChartsPage';
import { isRequestOpen, requestProgress, skippedMonthsText } from './mappingModel';

/**
 * Recalcularea maparii unui plan alternativ (02.02, C1 4.4): previzualizarea lunilor (linii, inghetare), cererea pusa in coada jobului de fundal
 * si lista cererilor cu progresul lor, reimprospatata cat timp una e deschisa. Cere Fin.Mapping.Manage.
 */
export function AltRecalculationSection({ chartId }: { readonly chartId: number }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const today = isoToday();
  const [from, setFrom] = useState(`${today.slice(0, 4)}-01-01`);
  const [to, setTo] = useState(today);
  const [error, setError] = useState<string | undefined>();
  const requestsKey = [...chartKeys.all, chartId, 'recalculation-requests'];
  const requests = useQuery({
    queryKey: requestsKey,
    queryFn: async () => unwrap(await api.GET('/api/finance/charts/{id}/recalculation/requests', { params: { path: { id: chartId } } })),
    refetchInterval: (query) => (query.state.data?.some(isRequestOpen) === true ? 5000 : false),
  });
  const preview = useQuery({
    queryKey: [...chartKeys.all, chartId, 'recalculation-preview', from, to],
    enabled: from !== '' && to !== '' && from <= to,
    queryFn: async () => unwrap(await api.GET('/api/finance/charts/{id}/recalculation', { params: { path: { id: chartId }, query: { from, to } } })),
  });
  const months = preview.data ?? [];
  const lines = months.reduce((sum, m) => sum + m.lineCount, 0);
  const frozen = months.filter((m) => m.isFrozen).length;
  const busy = requests.data?.some(isRequestOpen) === true;

  const start = exclusive(async () => {
    setError(undefined);
    try {
      unwrap(await api.POST('/api/finance/charts/{id}/recalculation', { params: { path: { id: chartId } }, body: { chartId, from, to } }));
      await queryClient.invalidateQueries({ queryKey: requestsKey });
      notify(t('recalc.queued'));
    } catch (e) {
      const message = e instanceof ApiError ? e.message : t('common.notSaved');
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <section className="card" aria-label={t('recalc.title')}>
      <h2>{t('recalc.title')}</h2>
      <p className="muted small">{t('recalc.help')}</p>
      <div className="toolbar-row">
        <label>
          {t('recalc.from')}
          <DateInput value={from} required onChange={setFrom} />
        </label>
        <label>
          {t('recalc.to')}
          <DateInput value={to} required onChange={setTo} />
        </label>
        <button type="button" className="btn primary" disabled={busy || months.length === 0} onClick={() => void start()}>
          {t('recalc.start')}
        </button>
      </div>
      {preview.data !== undefined && <p>{months.length === 0 ? t('recalc.noMonths') : t('recalc.preview', { months: months.length, lines, frozen })}</p>}
      {busy && <p className="muted small">{t('recalc.busy')}</p>}
      {error !== undefined && <ErrorBanner message={error} />}
      {requests.isError && <LoadError message={requests.error.message} onRetry={() => void requests.refetch()} />}
      {requests.data !== undefined && requests.data.length > 0 && (
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th>{t('recalc.interval')}</th>
              <th>{t('recalc.status')}</th>
              <th className="num">{t('recalc.progress')}</th>
              <th className="num">{t('recalc.lines')}</th>
              <th>{t('recalc.skipped')}</th>
            </tr>
          </thead>
          <tbody>
            {requests.data.map((r) => (
              <tr key={r.id}>
                <td>
                  {isoToRo(r.from)} – {isoToRo(r.to)}
                </td>
                <td>
                  {t(`recalc.status.${r.status}` as TextKey)}
                  {r.errorMessage !== null && <div className="muted small">{r.errorMessage}</div>}
                </td>
                <td className="num">
                  {requestProgress(r)}% ({r.monthsDone + r.monthsSkipped}/{r.monthsTotal})
                </td>
                <td className="num">{r.lineCount.toLocaleString('ro-RO')}</td>
                <td>{skippedMonthsText(r)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
