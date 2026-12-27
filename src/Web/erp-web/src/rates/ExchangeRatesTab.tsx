import { useMemo, useState } from 'react';
import { Lock, RefreshCw, X } from 'lucide-react';
import { errorMessage } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useDraftGuard } from '../components/useDraftGuard';
import { useAnnouncedAction, useServerAction } from '../components/useServerAction';
import { formatDate } from '../format/date';
import { t } from '../i18n';
import { ratesApi, rateKeys, useExchangeRates, type Currency, type ManualRate } from './ratesApi';
import { addDays, dayLabel, formatRate, importTime, nextBankingDay, rateRows, shortDay } from './ratesModel';
import { DateInput } from '../components/DateInput';
import { decimalForApi } from '../format/typedNumber';

const today = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Bucharest' }).format(new Date());

/** Ordinea monedelor uzuale in tabel (macheta 07b); celelalte urmeaza alfabetic. */
const COMMON = ['EUR', 'USD', 'GBP', 'CHF'];
const rank = (code: string) => (COMMON.includes(code) ? COMMON.indexOf(code) : COMMON.length);

/** Raza garzii cursului manual: alt curs deschis in formular intreaba numai de el (UI-18). */
const MANUAL_FORM = 'card:manual';

/** Monedele afisate implicit in tabelul BNR (macheta 07b): primele active, fara leu. */
const DEFAULT_COLUMNS = 5;

/**
 * Configurare › Cursuri valutare (02.01, 4.3; macheta 07b): cursurile BNR pe zile (doar citire, zilele fara curs arata ziua cursului
 * folosit), cursurile manuale (motiv obligatoriu) si monedele active. „Preia acum de la BNR” aduce cursurile ultimelor zile bancare.
 */
export function ExchangeRatesTab({ user }: { readonly user: CurrentUser }) {
  const canManual = user.permissions.includes('Core.ExchangeRate.ManageManual');
  const canCurrencies = user.permissions.includes('Core.Nomenclature.Manage');
  const [days, setDays] = useState(7);
  const to = today();
  const from = addDays(to, -(days - 1));
  const rates = useExchangeRates(from, to);
  const [shown, setShown] = useState<readonly string[] | undefined>();
  const [editing, setEditing] = useState<ManualRate | 'new' | undefined>();
  const { busy, error, run } = useAnnouncedAction(rateKeys.all);

  // La un interval citit fara succes raman ultimele date: formularul cursului manual nu dispare de pe ecran (UI-18).
  const [lastRead, setLastRead] = useState(rates.data);
  if (rates.data !== undefined && rates.data !== lastRead) {
    setLastRead(rates.data);
  }
  const data = rates.data ?? lastRead;
  const active = useMemo(
    () => (data?.currencies ?? []).filter((c) => c.isActive && c.code !== 'RON').sort((a, b) => rank(a.code) - rank(b.code) || a.code.localeCompare(b.code)),
    [data],
  );
  const columns = shown ?? active.slice(0, DEFAULT_COLUMNS).map((c) => c.code);
  const rows = useMemo(() => (data === undefined ? [] : rateRows(data)), [data]);
  const multipliers = useMemo(() => new Map((data?.bnrRates ?? []).map((r) => [r.currencyCode, r.multiplier])), [data]);

  const importBnr = () =>
    void run(
      () => ratesApi.importBnr(),
      (result) => (result.added === 0 ? t('rates.importNothing') : t('rates.importDone', { count: result.added, days: result.days })),
    );

  const toggleColumn = (code: string) => setShown(columns.includes(code) ? columns.filter((c) => c !== code) : [...columns, code]);

  const setActive = (currency: Currency, isActive: boolean) => void run(() => ratesApi.setActive(currency.code, isActive, currency.rowVersion), 'common.saved');

  const edit = (next: ManualRate | 'new') => {
    const rowOf = (row: ManualRate | 'new') => (row === 'new' ? {} : row);
    openRecord(editing === undefined ? undefined : rowOf(editing), rowOf(next), () => setEditing(next), MANUAL_FORM);
  };

  if (data === undefined) {
    return rates.isError ? (
      <LoadError message={errorMessage(rates.error)} onRetry={() => void rates.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const inactive = data.currencies.filter((c) => !c.isActive);

  return (
    <div className="rates-split">
      <section className="card rates-bnr" aria-labelledby="rates-bnr-title">
        <div className="card-head rates-head">
          <div>
            <h2 id="rates-bnr-title">{t('rates.bnr.title')}</h2>
            <p className="muted small">{t('rates.bnr.subtitle')}</p>
          </div>
          <div className="rates-filters">
            <select className="chip" aria-label={t('rates.interval')} value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {[7, 14, 31, 92].map((n) => (
                <option key={n} value={n}>
                  {t('rates.lastDays', { count: n })}
                </option>
              ))}
            </select>
            {active.map((c) => (
              <button
                key={c.code}
                type="button"
                className={columns.includes(c.code) ? 'chip on' : 'chip'}
                aria-pressed={columns.includes(c.code)}
                onClick={() => toggleColumn(c.code)}
              >
                {c.code}
              </button>
            ))}
          </div>
        </div>
        <ErrorBanner message={error} />
        {rates.isError && rates.data === undefined && <LoadError message={errorMessage(rates.error)} onRetry={() => void rates.refetch()} />}
        <div className="matrix-scroll">
          <table className="simple rates-table">
            <thead>
              <tr>
                <th scope="col">{t('rates.col.date')}</th>
                {columns.map((code) => (
                  <th key={code} scope="col" className="num">
                    {(multipliers.get(code) ?? 1) > 1 ? `${multipliers.get(code)} ${code}` : code}
                  </th>
                ))}
                <th scope="col">{t('rates.col.source')}</th>
                <th scope="col">{t('rates.col.documents')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.day} className={row.rates.size === 0 ? 'no-rate' : ''}>
                  <th scope="row">{dayLabel(row.day)}</th>
                  {columns.map((code) => {
                    const rate = row.rates.get(code);
                    return (
                      <td key={code} className="num">
                        {rate === undefined ? '—' : formatRate(rate.rate)}
                      </td>
                    );
                  })}
                  <td className="muted">
                    {row.rates.size > 0 ? (
                      <span title={t('rates.locked')}>
                        <Lock size={13} aria-hidden="true" /> {t('rates.bnrAt', { time: row.importedAt === undefined ? '' : importTime(row.importedAt) })}
                      </span>
                    ) : (
                      t('rates.noBnrRate')
                    )}
                  </td>
                  <td className="muted">
                    {row.documentsRateDay === undefined ? t('rates.noRateYet') : t('rates.usesRateOf', { date: shortDay(row.documentsRateDay) })}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="banner dashed small">{t('rates.bnr.hint')}</p>
        <div className="form-footer">
          <span className="muted small">
            {data.lastImportAt == null
              ? t('rates.neverImported')
              : t('rates.lastImport', {
                  at: `${formatDate(new Date(data.lastImportAt))}, ${importTime(data.lastImportAt)}`,
                  next: data.lastRateDate == null ? '' : dayLabel(nextBankingDay(data.lastRateDate)).toLocaleLowerCase('ro-RO'),
                })}
          </span>
          {canManual && (
            <button type="button" className="btn ghost" disabled={busy} onClick={importBnr}>
              <RefreshCw size={14} aria-hidden="true" /> {t('rates.importNow')}
            </button>
          )}
        </div>
      </section>

      <section className="card rates-manual" aria-labelledby="rates-manual-title">
        <div className="card-head">
          <h2 id="rates-manual-title">{t('rates.manual.title')}</h2>
          {canManual && (
            <button type="button" className="btn primary" onClick={() => edit('new')}>
              {t('rates.manual.new')}
            </button>
          )}
        </div>
        {canManual && editing !== undefined && (
          <ManualRateForm
            key={editing === 'new' ? 'new' : `${editing.id}-${editing.rowVersion}`}
            rate={editing === 'new' ? undefined : editing}
            currencies={active}
            onDone={() => setEditing(undefined)}
          />
        )}
        <table className="simple rates-table">
          <thead>
            <tr>
              <th scope="col">{t('rates.col.currency')}</th>
              <th scope="col">{t('rates.col.date')}</th>
              <th scope="col" className="num">
                {t('rates.col.rate')}
              </th>
              <th scope="col">{t('rates.col.reason')}</th>
            </tr>
          </thead>
          <tbody>
            {data.manualRates.length === 0 && (
              <tr>
                <td colSpan={4} className="muted">
                  {t('rates.manual.empty')}
                </td>
              </tr>
            )}
            {data.manualRates.map((m) => (
              <tr key={m.id} className={canManual ? 'clickable' : ''} onClick={canManual ? () => edit(m) : undefined}>
                <td>
                  <strong>{m.currencyCode}</strong>
                </td>
                <td>{shortDay(m.rateDate)}</td>
                <td className="num">{m.multiplier > 1 ? `${formatRate(m.rate)} / ${m.multiplier}` : formatRate(m.rate)}</td>
                <td>
                  {m.note}
                  <div className="muted small">{m.changedByName}</div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="banner dashed small">{t('rates.manual.hint')}</p>
        <div className="currencies-box">
          <div className="currencies-head">
            <h3 className="section">{t('rates.currencies.title')}</h3>
            <span className="muted small">{t('rates.currencies.count', { active: active.length + 1, total: data.currencies.length })}</span>
          </div>
          <div className="currency-chips">
            {data.currencies
              .filter((c) => c.isActive)
              .map((c) => (
                <span key={c.code} className={c.code === 'RON' ? 'pill info' : 'pill ok'} title={c.name}>
                  {c.code === 'RON' ? t('rates.currencies.base') : c.code}
                  {canCurrencies && c.code !== 'RON' && (
                    <button
                      type="button"
                      className="chip-remove"
                      aria-label={t('rates.currencies.deactivate', { code: c.code })}
                      onClick={() => setActive(c, false)}
                    >
                      <X size={14} aria-hidden="true" />
                    </button>
                  )}
                </span>
              ))}
          </div>
          {canCurrencies && inactive.length > 0 && (
            <select
              className="chip"
              aria-label={t('rates.currencies.add')}
              value=""
              onChange={(e) => {
                const c = inactive.find((x) => x.code === e.target.value);
                if (c !== undefined) {
                  setActive(c, true);
                }
              }}
            >
              <option value="">{t('rates.currencies.add')}</option>
              {inactive.map((c) => (
                <option key={c.code} value={c.code}>
                  {c.code} · {c.name}
                </option>
              ))}
            </select>
          )}
        </div>
      </section>
    </div>
  );
}

function ManualRateForm({
  rate,
  currencies,
  onDone,
}: {
  readonly rate: ManualRate | undefined;
  readonly currencies: readonly Currency[];
  readonly onDone: () => void;
}) {
  const [currency, setCurrency] = useState(rate?.currencyCode ?? currencies[0]?.code ?? '');
  const [date, setDate] = useState(rate?.rateDate ?? today());
  const [value, setValue] = useState(rate === undefined ? '' : formatRate(rate.rate));
  const [multiplier, setMultiplier] = useState(rate?.multiplier ?? 1);
  const [note, setNote] = useState(rate?.note ?? '');
  const guard = useDraftGuard([currency, date, value, multiplier, note], MANUAL_FORM);
  const { busy, error, setError, run } = useServerAction(rateKeys.all);

  const save = () => {
    if (note.trim() === '') {
      setError(t('rates.manual.reasonRequired'));
      return;
    }
    void run(
      () =>
        ratesApi.saveManual({
          id: rate?.id ?? null,
          currencyCode: currency,
          rateDate: date,
          rate: decimalForApi(value),
          multiplier,
          note: note.trim(),
          rowVersion: rate?.rowVersion ?? null,
        }),
      'common.saved',
      () => {
        guard.markClean();
        onDone();
      },
    );
  };

  return (
    <div className="manual-form">
      <ErrorBanner message={error} />
      <div className="grid g2">
        <label className="field">
          <span className="label">{t('rates.col.currency')}</span>
          <select className="cell-input" value={currency} onChange={(e) => setCurrency(e.target.value)}>
            {currencies.map((c) => (
              <option key={c.code} value={c.code}>
                {c.code} · {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span className="label">{t('rates.col.date')}</span>
          <DateInput value={date} onChange={setDate} />
        </label>
        <label className="field">
          <span className="label">{t('rates.col.rate')}</span>
          <input className="cell-input num" inputMode="decimal" value={value} placeholder="5,0950" onChange={(e) => setValue(e.target.value)} />
        </label>
        <label className="field">
          <span className="label">{t('rates.multiplier')}</span>
          <select className="cell-input" value={multiplier} onChange={(e) => setMultiplier(Number(e.target.value))}>
            {[1, 10, 100, 1000].map((n) => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="field">
        <span className="label">{t('rates.col.reason')}</span>
        <input
          className="cell-input"
          value={note}
          maxLength={500}
          placeholder={t('rates.manual.reasonPlaceholder')}
          onChange={(e) => setNote(e.target.value)}
        />
      </label>
      <div className="actions">
        <button type="button" className="btn ghost" disabled={busy} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={save}>
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}
