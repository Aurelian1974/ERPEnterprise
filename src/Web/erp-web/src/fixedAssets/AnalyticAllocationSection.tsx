import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel } from './DocumentParts';
import { analyticAllocationApi, analyticAllocationKeys, previewCounts, useAllocationPreview, useAnalyticAllocations } from './analyticAllocationsApi';

/**
 * Nota de repartizare pe analitice (02.15 M4 3.1, pasul M4.1c; decizia din 10.12.2026): dupa activarea analiticelor de loc si gestiune, soldurile
 * mijloacelor fixe de pe contul sintetic trec pe analiticul fiecarei fise. O singura repartizare nestornata; stornarea o anuleaza.
 */
export function AnalyticAllocationSection({ canSave }: { readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [date, setDate] = useState(todayIso());
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const list = useAnalyticAllocations();
  const preview = useAllocationPreview(date);
  const active = list.data?.find((a) => a.status === 3);
  const counts = previewCounts(preview.data ?? []);

  const run = async (action: () => Promise<unknown>, message: 'fa.alloc.created' | 'fa.alloc.reversed') => {
    setError(undefined);
    setBusy(true);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: analyticAllocationKeys.all });
      notify(t(message));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section aria-labelledby="fa-alloc-title">
      <h2 id="fa-alloc-title">{t('fa.alloc.title')}</h2>
      <p className="muted small">{t('fa.alloc.subtitle')}</p>
      {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
      {list.data !== undefined && list.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.alloc.number')}</th>
              <th scope="col">{t('fa.alloc.date')}</th>
              <th scope="col">{t('fa.alloc.status')}</th>
              <th scope="col" className="num">
                {t('fa.alloc.assets')}
              </th>
              <th scope="col" className="num">
                {t('fa.alloc.gross')}
              </th>
              <th scope="col" className="num">
                {t('fa.alloc.depreciation')}
              </th>
            </tr>
          </thead>
          <tbody>
            {list.data.map((a) => (
              <tr key={a.id}>
                <td className="mono">{a.number}</td>
                <td>{dateText(a.allocationDate)}</td>
                <td>{a.status === 3 ? t('fa.alloc.status.3') : `${t('fa.alloc.status.8')} ${a.reversalDate == null ? '' : dateText(a.reversalDate)}`}</td>
                <td className="num">{a.assetCount}</td>
                <td className="num">{money(a.grossValue)}</td>
                <td className="num">{money(a.accumulatedDepreciation)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {active !== undefined && canSave && (
        <ReversePanel
          busy={busy}
          label="fa.alloc.reverse"
          onReverse={(reason, reversalDate) =>
            void run(() => analyticAllocationApi.reverse(active.id, active.rowVersion, reason, reversalDate), 'fa.alloc.reversed')
          }
        />
      )}
      {active === undefined && canSave && (
        <fieldset>
          <legend>{t('fa.alloc.new')}</legend>
          <div className="cols3">
            <label className="stacked">
              {t('fa.alloc.date')}
              <DateInput value={date} required onChange={setDate} aria-label={t('fa.alloc.date')} />
            </label>
            <label className="stacked">
              {t('fa.alloc.notes')}
              <input className="cell-input" value={notes} maxLength={500} onChange={(e) => setNotes(e.target.value)} />
            </label>
          </div>
          {preview.data !== undefined && (
            <p className="muted small" role="status">
              {t('fa.alloc.preview', { ready: counts.ready, missing: counts.missing })}
            </p>
          )}
          {preview.data !== undefined && preview.data.length > 0 && (
            <div className="table-scroll">
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('fa.asset.col.asset')}</th>
                    <th scope="col">{t('fa.alloc.analytic')}</th>
                    <th scope="col" className="num">
                      {t('fa.alloc.gross')}
                    </th>
                    <th scope="col" className="num">
                      {t('fa.alloc.depreciation')}
                    </th>
                    <th scope="col" className="num">
                      {t('fa.alloc.impairment')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {preview.data.map((l) => (
                    <tr key={l.assetId}>
                      <td>
                        <span className="mono">{l.inventoryNumber ?? '—'}</span> {l.name}
                      </td>
                      <td className="mono">{l.accountAnalytic ?? t('fa.alloc.noAnalytic')}</td>
                      <td className="num">{money(l.grossValue)}</td>
                      <td className="num">{money(l.accumulatedDepreciation)}</td>
                      <td className="num">{money(l.impairment)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy || date === '' || counts.ready === 0}
              onClick={() => void run(() => analyticAllocationApi.create(date, notes.trim() === '' ? null : notes.trim()), 'fa.alloc.created')}
            >
              {t('fa.alloc.create')}
            </button>
          </div>
        </fieldset>
      )}
      <ErrorBanner message={error} />
    </section>
  );
}
