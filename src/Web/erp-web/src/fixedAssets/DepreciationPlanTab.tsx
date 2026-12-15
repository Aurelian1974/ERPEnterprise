import { useMemo, useState } from 'react';
import { downloadFile } from '../api/download';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { LoadError } from '../components/LoadError';
import { formatAmount } from '../finance/cashApi';
import { t } from '../i18n';
import { dateText } from '../sales/salesApi';
import { bookOrder, monthLabel, operatingYear, phaseKey, planMonths, sourceKey, useDepreciationPlan } from './depreciationApi';

const amount = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));

/**
 * Tab-ul „Plan de amortizare” al fisei (02.15 M3 3.1, macheta m3-02): planul curent pe luni sau pe ani de functionare, regimurile pe coloane,
 * faza metodei, lunile deja amortizate prin fisa lunara si versiunile planului. Planul e o prognoza; amortizarea reala e cea din fisele lunare validate.
 */
export function DepreciationPlanTab({ assetId }: { readonly assetId: number }) {
  const plan = useDepreciationPlan(assetId);
  const [view, setView] = useState<'month' | 'year'>('month');
  const rows = plan.data?.rows;
  const months = useMemo(() => planMonths(rows ?? []), [rows]);
  const books = useMemo(() => bookOrder((rows ?? []).map((r) => r.bookCode)), [rows]);

  if (plan.data === undefined) {
    return plan.isError ? (
      <LoadError message={problemMessage(plan.error)} onRetry={() => void plan.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = plan.data;
  if (data.rows.length === 0) {
    return <p className="muted">{t('fa.plan.empty')}</p>;
  }

  return (
    <div className="stack">
      <div className="toolbar" role="group" aria-label={t('fa.plan.view')}>
        <button type="button" className={view === 'month' ? 'btn' : 'btn ghost'} aria-pressed={view === 'month'} onClick={() => setView('month')}>
          {t('fa.plan.monthly')}
        </button>
        <button type="button" className={view === 'year' ? 'btn' : 'btn ghost'} aria-pressed={view === 'year'} onClick={() => setView('year')}>
          {t('fa.plan.yearly')}
        </button>
        <span className="muted small">{t('fa.plan.forecastNote')}</span>
        <PrintSheet assetId={assetId} books={books} />
      </div>

      {view === 'month' ? (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.plan.month')}</th>
              {books.map((b) => (
                <th key={b} scope="col" className="num" colSpan={data.valuesVisible ? 2 : 1}>
                  {b}
                </th>
              ))}
              <th scope="col">{t('fa.plan.phase')}</th>
            </tr>
            {data.valuesVisible && (
              <tr>
                <th scope="col" />
                {books.map((b) => [
                  <th key={`${b}-a`} scope="col" className="num small">
                    {t('fa.plan.amount')}
                  </th>,
                  <th key={`${b}-n`} scope="col" className="num small">
                    {t('fa.plan.remaining')}
                  </th>,
                ])}
                <th scope="col" />
              </tr>
            )}
          </thead>
          <tbody>
            {months.map((m) => {
              const first = books.map((b) => m.books.get(b)).find((r) => r !== undefined);
              const realized = [...m.books.values()].some((r) => r.realized != null);
              return (
                <tr key={m.periodMonth} className={realized ? 'muted' : undefined}>
                  <td>
                    {monthLabel(m.periodMonth)}
                    {realized && (
                      <>
                        {' '}
                        <span className="pill">{t('fa.plan.realized')}</span>
                      </>
                    )}
                  </td>
                  {books.map((b) => {
                    const r = m.books.get(b);
                    const suspended = r?.isSuspended === true;
                    return data.valuesVisible ? (
                      [
                        <td key={`${b}-a`} className="num">
                          {r === undefined ? '' : suspended ? t('fa.plan.suspended') : amount(r.amount)}
                        </td>,
                        <td key={`${b}-n`} className="num">
                          {r === undefined ? '' : amount(r.closingNet)}
                        </td>,
                      ]
                    ) : (
                      <td key={b} className="num">
                        {r === undefined ? '' : suspended ? t('fa.plan.suspended') : '✓'}
                      </td>
                    );
                  })}
                  <td>{first === undefined ? '' : `${t('fa.plan.year', { year: operatingYear(first.monthNo) })} · ${t(phaseKey(first.methodPhase))}`}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.plan.operatingYear')}</th>
              <th scope="col">{t('fa.plan.book')}</th>
              <th scope="col">{t('fa.plan.period')}</th>
              {data.valuesVisible && (
                <th scope="col" className="num">
                  {t('fa.plan.amount')}
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {[...data.years]
              .sort((a, b) => a.operatingYear - b.operatingYear || books.indexOf(a.bookCode) - books.indexOf(b.bookCode))
              .map((y) => (
                <tr key={`${y.bookCode}-${String(y.operatingYear)}`}>
                  <td>{y.operatingYear}</td>
                  <td className="mono">{y.bookCode}</td>
                  <td>
                    {monthLabel(y.fromMonth)} – {monthLabel(y.toMonth)}
                  </td>
                  {data.valuesVisible && <td className="num">{amount(y.amount)}</td>}
                </tr>
              ))}
          </tbody>
        </table>
      )}

      <h3>{t('fa.plan.versions')}</h3>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.plan.book')}</th>
            <th scope="col">{t('fa.plan.version')}</th>
            <th scope="col">{t('fa.plan.period')}</th>
            <th scope="col" className="num">
              {t('fa.plan.months')}
            </th>
            {data.valuesVisible && (
              <th scope="col" className="num">
                {t('fa.plan.amount')}
              </th>
            )}
            <th scope="col">{t('fa.plan.source')}</th>
            <th scope="col">{t('fa.plan.createdAt')}</th>
          </tr>
        </thead>
        <tbody>
          {data.versions.map((v) => (
            <tr key={`${v.bookCode}-${String(v.planVersion)}`}>
              <td className="mono">{v.bookCode}</td>
              <td>
                v{v.planVersion} {v.isCurrent && <span className="pill ok">{t('fa.plan.current')}</span>}
              </td>
              <td>
                {monthLabel(v.fromMonth)} – {monthLabel(v.toMonth)}
              </td>
              <td className="num">{v.months}</td>
              {data.valuesVisible && <td className="num">{amount(v.amount)}</td>}
              <td>{t(sourceKey(v.sourceDocumentType))}</td>
              <td>{dateText(v.createdAt, true)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Fisa de amortizare tiparibila (M3.9): PDF-ul planului curent pe un regim, din exportul comun al rapoartelor. */
function PrintSheet({ assetId, books }: { readonly assetId: number; readonly books: readonly string[] }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const { notify } = useNotifier();

  const print = async (bookCode: string) => {
    setBusy(true);
    setError(undefined);
    try {
      await downloadFile('/api/fixed-assets/reports/depreciation-sheet/export', { assetId, bookCode, format: 'Pdf' });
      notify(t('fa.report.downloaded'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      {books.map((b) => (
        <button key={b} type="button" className="btn ghost" title={t('fa.plan.printSheetTitle', { book: b })} disabled={busy} onClick={() => void print(b)}>
          {t('fa.plan.printSheet', { book: b })}
        </button>
      ))}
      {error !== undefined && <ErrorBanner message={error} />}
    </>
  );
}
