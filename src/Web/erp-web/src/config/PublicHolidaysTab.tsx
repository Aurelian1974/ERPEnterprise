import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { problemMessage } from '../api/problem';
import { dateText } from '../sales/salesApi';
import { t } from '../i18n';
import { nomenclatureApi, usePublicHolidays } from './eInvoiceNomenclatureApi';

const currentYear = () => Number(new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' }).slice(0, 4));

/**
 * Configurare › Sărbători legale (V5.5): zilele nelucratoare din Codul muncii (art. 139), folosite la termenul e-Factura. Anii 2026–2030 vin livrati;
 * Pastele, Rusaliile si zilele adaugate prin lege se introduc aici pentru anii urmatori.
 */
export function PublicHolidaysTab({ canSave }: { readonly canSave: boolean }) {
  const [year, setYear] = useState(currentYear);
  const holidays = usePublicHolidays(year);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [date, setDate] = useState('');
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();

  const run = async (action: () => Promise<unknown>, after?: () => void) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: ['core', 'public-holidays'] });
      notify(t('common.saved'));
      after?.();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const invalid = date === '' || name.trim() === '';

  return (
    <section className="card" aria-labelledby="holidays-title">
      <div className="card-head">
        <h2 id="holidays-title">{t('holiday.title')}</h2>
        <label className="inline">
          {t('holiday.year')}
          <select className="cell-input" value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {Array.from({ length: 7 }, (_, i) => currentYear() - 2 + i).map((y) => (
              <option key={y} value={y}>
                {y}
              </option>
            ))}
          </select>
        </label>
      </div>
      <p className="muted small">{t('holiday.help')}</p>
      {holidays.data === undefined ? (
        holidays.isError ? (
          <LoadError message={problemMessage(holidays.error)} onRetry={() => void holidays.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )
      ) : holidays.data.length === 0 ? (
        <p className="muted">{t('holiday.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('holiday.date')}</th>
              <th scope="col">{t('holiday.name')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {holidays.data.map((h) => (
              <tr key={h.holidayDate}>
                <td>{dateText(h.holidayDate)}</td>
                <td>{h.name}</td>
                <td>
                  {canSave && (
                    <button
                      type="button"
                      className="btn ghost small"
                      disabled={busy}
                      aria-label={t('holiday.deleteOf', { name: h.name })}
                      onClick={() => void run(() => nomenclatureApi.deleteHoliday(h.holidayDate.slice(0, 10)))}
                    >
                      {t('common.delete')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('holiday.date')} *<DateInput value={date} required onChange={setDate} aria-label={t('holiday.date')} />
            </label>
            <label>
              {t('holiday.name')} *<input className="cell-input" value={name} maxLength={150} onChange={(e) => setName(e.target.value)} />
            </label>
          </div>
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy || invalid}
              onClick={() =>
                void run(
                  () => nomenclatureApi.saveHoliday(date, name.trim()),
                  () => {
                    setDate('');
                    setName('');
                  },
                )
              }
            >
              {t('holiday.add')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
