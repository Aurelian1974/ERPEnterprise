import { decimalOf, decimalOrNull } from '../format/money';
import { useRef, useState } from 'react';
import { Link } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { atShownRow, problemMessage, type RowPlace } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import {
  monthLabel,
  parseReadingsCsv,
  previousMonth,
  saveUsageReadings,
  unitsOf,
  useUsageReadings,
  type UsageReadingInput,
  type UsageReadingRow,
} from './depreciationApi';
import { useExclusive } from '../components/useExclusive';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';

const number = (value: string | null | undefined) => (value == null ? '—' : Number(value).toLocaleString('ro-RO', { maximumFractionDigits: 4 }));
const sourceKey = (source: number | null | undefined): TextKey =>
  source === 2 ? 'fa.reading.source.import' : source === 3 ? 'fa.reading.source.event' : 'fa.reading.source.manual';

/** Ce s-a scris in tabel pentru o fisa: unitatile si contorul, ca text. */
interface Draft {
  readonly units: string;
  readonly meter: string;
}

/**
 * Mijloace fixe › Citiri utilaje (02.15 M3 3.3, macheta m3-04): unitatile folosite in luna pentru fisele amortizate pe unitati produse, introduse in
 * tabel sau importate din CSV. Salvarea rescrie cota lunii in planul fisei; fara citire cota e 0. Lunile deja amortizate raman doar citire.
 */
export function UsageReadingsPage() {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canEnter = user.data?.permissions.includes('FixedAssets.UsageReading.Enter') ?? false;
  const [month, setMonth] = useState(() => previousMonth(todayIso()));
  const readings = useUsageReadings(month);
  const [drafts, setDrafts] = useState<ReadonlyMap<number, Draft>>(new Map());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const file = useRef<HTMLInputElement>(null);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const rows = readings.data ?? [];
  const read = rows.filter((r) => r.units != null).length;

  const draftOf = (r: UsageReadingRow): Draft =>
    drafts.get(r.assetId) ?? { units: r.units?.replace('.', ',') ?? '', meter: r.meterValue?.replace('.', ',') ?? '' };
  const edit = (assetId: number, next: Draft) => setDrafts((current) => new Map(current).set(assetId, next));
  const changed = rows.filter((r) => {
    const d = drafts.get(r.assetId);
    return d !== undefined && !r.isLocked && (d.units !== (r.units?.replace('.', ',') ?? '') || d.meter !== (r.meterValue?.replace('.', ',') ?? ''));
  });
  const guard = useUnsavedChanges(canEnter && changed.length > 0);
  const invalid = changed.some((r) => {
    const d = draftOf(r);
    return unitsOf(d.units) === undefined || (d.meter !== '' && unitsOf(d.meter) === undefined);
  });

  const save = exclusive(
    async (items: UsageReadingInput[], source: 1 | 2, message: TextKey, place: (item: UsageReadingInput) => RowPlace) => {
      setBusy(true);
      setError(undefined);
      try {
        const count = await saveUsageReadings(items, source);
        setDrafts(new Map());
        guard.markClean();
        await queryClient.invalidateQueries({ queryKey: ['fixed-assets', 'usage-readings'] });
        await queryClient.invalidateQueries({ queryKey: ['fixed-assets', 'assets', 'depreciation-plan'] });
        notify(t(message, { count }));
      } catch (e) {
        setError(problemMessage(atShownRow(e, items, place)));
      } finally {
        setBusy(false);
      }
    },
    // Fisierul reincarca tabelul: citirile scrise si nesalvate se pierd numai cu acordul utilizatorului (UI-18).
    (_items, source) => (source === 2 ? 'form' : undefined),
  );

  const onSave = () =>
    void save(
      changed.map((r) => {
        const d = draftOf(r);
        return {
          assetId: r.assetId,
          inventoryNumber: null,
          periodMonth: month,
          units: decimalOf(unitsOf(d.units) ?? 0),
          meterValue: d.meter === '' ? null : decimalOrNull(unitsOf(d.meter)),
        };
      }),
      1,
      'fa.reading.saved',
      // Tabelul nu își numerotează rândurile și pleacă numai cele modificate: refuzul numește mijlocul fix.
      (item) => {
        const row = rows.find((r) => r.assetId === item.assetId);
        return row?.inventoryNumber ?? row?.name;
      },
    );

  const onImport = async (input: HTMLInputElement) => {
    const selected = input.files?.[0];
    input.value = '';
    if (selected === undefined) {
      return;
    }
    const parsed = parseReadingsCsv(await selected.text());
    if (parsed.readings.length === 0 || parsed.rejected.length > 0) {
      setError(parsed.readings.length === 0 ? t('fa.reading.importEmpty') : t('fa.reading.importRejected', { rows: parsed.rejected.join(', ') }));
      return;
    }
    // Rândul din fișier, cu antetul și rândurile goale numărate, ca în mesajul rândurilor respinse.
    void save(parsed.readings, 2, 'fa.reading.imported', (item) => parsed.fileRows[parsed.readings.indexOf(item)]);
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.depreciation')} › {t('menu.faReadings')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faReadings')}</h1>
          <div className="sub2">{t('fa.reading.subtitle')}</div>
        </div>
        {canEnter && (
          <div className="actions">
            <input ref={file} type="file" accept=".csv,text/csv,text/plain" hidden onChange={(e) => void onImport(e.currentTarget)} />
            <button type="button" className="btn ghost" disabled={busy} onClick={() => file.current?.click()}>
              {t('fa.reading.import')}
            </button>
            <button type="button" className="btn" disabled={busy || changed.length === 0 || invalid} onClick={onSave}>
              {t('fa.reading.save')}
            </button>
          </div>
        )}
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="toolbar">
        <label>
          {t('fa.reading.month')}{' '}
          <input
            type="month"
            value={month.slice(0, 7)}
            onChange={(e) => {
              if (e.target.value !== '') {
                const next = `${e.target.value}-01`;
                unsavedChanges.whenDiscarded(() => {
                  setMonth(next);
                  setDrafts(new Map());
                }, 'form');
              }
            }}
          />
        </label>
        {readings.data !== undefined && (
          <span className="muted">{t('fa.reading.summary', { month: monthLabel(month), total: rows.length, read, missing: rows.length - read })}</span>
        )}
      </div>
      {readings.isError && <LoadError message={problemMessage(readings.error)} onRetry={() => void readings.refetch()} />}
      {readings.data === undefined && !readings.isError && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {readings.data !== undefined && rows.length === 0 && <p className="muted">{t('fa.reading.none')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.reading.asset')}</th>
              <th scope="col">{t('fa.reading.unit')}</th>
              <th scope="col" className="num">
                {t('fa.reading.total')}
              </th>
              <th scope="col" className="num">
                {t('fa.reading.before')}
              </th>
              <th scope="col" className="num">
                {t('fa.reading.previous')}
              </th>
              <th scope="col" className="num">
                {t('fa.reading.units')}
              </th>
              <th scope="col" className="num">
                {t('fa.reading.meter')}
              </th>
              <th scope="col" className="num">
                {t('fa.reading.bookAmount')}
              </th>
              <th scope="col">{t('fa.reading.source')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => {
              const d = draftOf(r);
              // Randurile lunii vechi raman pe ecran pana sosesc cele noi: pe ele nu se scrie, s-ar salva pe luna noua.
              const editable = canEnter && !r.isLocked && !readings.isPlaceholderData;
              const badUnits = d.units !== '' && unitsOf(d.units) === undefined;
              const badMeter = d.meter !== '' && unitsOf(d.meter) === undefined;
              return (
                <tr key={r.assetId}>
                  <td>
                    <Link to={`/mijloace-fixe/fise?id=${String(r.assetId)}`}>
                      <span className="mono">{r.inventoryNumber ?? '—'}</span> {r.name}
                    </Link>
                  </td>
                  <td>{r.unitsBasis ?? '—'}</td>
                  <td className="num">{number(r.unitsTotal)}</td>
                  <td className="num">{number(r.unitsBefore)}</td>
                  <td className="num">{number(r.previousUnits)}</td>
                  <td className="num">
                    {editable ? (
                      <input
                        aria-label={t('fa.reading.unitsOf', { number: r.inventoryNumber ?? '' })}
                        inputMode="decimal"
                        value={d.units}
                        aria-invalid={badUnits}
                        style={{ width: '7em', textAlign: 'right' }}
                        placeholder={t('fa.reading.missing')}
                        onChange={(e) => edit(r.assetId, { ...d, units: e.target.value })}
                      />
                    ) : r.units == null ? (
                      <span className="pill warn">{t('fa.reading.missing')}</span>
                    ) : (
                      number(r.units)
                    )}
                    {badUnits && <div className="field-error">{t('fa.reading.unitsInvalid')}</div>}
                  </td>
                  <td className="num">
                    {editable ? (
                      <input
                        aria-label={t('fa.reading.meterOf', { number: r.inventoryNumber ?? '' })}
                        inputMode="decimal"
                        value={d.meter}
                        aria-invalid={badMeter}
                        style={{ width: '7em', textAlign: 'right' }}
                        onChange={(e) => edit(r.assetId, { ...d, meter: e.target.value })}
                      />
                    ) : (
                      number(r.meterValue)
                    )}
                  </td>
                  <td className="num">{r.bookAmount == null ? '—' : formatAmount(r.bookAmount)}</td>
                  <td>
                    {r.units == null ? '' : `${t(sourceKey(r.source))}${r.enteredBy == null ? '' : ` · ${r.enteredBy}`}`}
                    {r.isLocked && (
                      <>
                        {' '}
                        <span className="pill">{t('fa.reading.locked')}</span>
                      </>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('fa.reading.note')}</p>
    </div>
  );
}
