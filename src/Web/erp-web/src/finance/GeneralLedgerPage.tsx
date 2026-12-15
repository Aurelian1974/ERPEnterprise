import { useState } from 'react';
import { Link } from 'react-router';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { t } from '../i18n';
import { formatAmount } from './cashApi';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { ReportExport } from './reportExport';

const amount = (value: string) => (Number(value) === 0 ? '' : formatAmount(value));

/**
 * Rapoarte › Cartea mare (02.02, C5 3.3): pe luna aleasa, pe fiecare cont sintetic de gradul II, soldul initial, rulajele pe conturi corespondente
 * („%” pentru mai multe), rulajele lunii si soldul final; contul deschide fisa lui. Exportul (PDF lunar, Excel, CSV) are aceleasi cifre.
 */
export function GeneralLedgerPage() {
  const [month, setMonth] = useState(todayIso().slice(0, 7));
  const [year, mon] = month.split('-').map(Number) as [number, number];
  const book = useQuery({
    queryKey: ['finance', 'general-ledger', month],
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/finance/reports/general-ledger', { params: { query: { year, month: mon } }, signal })),
    placeholderData: keepPreviousData,
  });
  const accounts = book.data ?? [];

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.reports')} › {t('menu.generalLedger')}
      </div>
      <div className="head">
        <div>
          <h1>{t('book.title')}</h1>
          <div className="sub2">{t('book.subtitle')}</div>
        </div>
        <ReportExport path="/api/finance/reports/general-ledger/export" fileName={`Cartea_mare_${month}`} query={{ year, month: mon }} />
      </div>
      <section className="card" aria-label={t('book.title')}>
        <div className="chips filter-row" role="group" aria-label={t('balance.filters')}>
          <input
            className="cell-input"
            type="month"
            aria-label={t('entry.month')}
            value={month}
            onChange={(e) => {
              if (e.target.value !== '') setMonth(e.target.value);
            }}
          />
        </div>
        {book.isError && <LoadError message={book.error.message} onRetry={() => void book.refetch()} />}
        {book.data !== undefined && accounts.length === 0 ? (
          <p className="muted">{t('book.none')}</p>
        ) : (
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th scope="col">{t('entry.account')}</th>
                <th scope="col">{t('book.counter')}</th>
                <th scope="col" className="num">
                  {t('entry.debit')}
                </th>
                <th scope="col" className="num">
                  {t('entry.credit')}
                </th>
              </tr>
            </thead>
            {accounts.map((a) => (
              <tbody key={a.accountCode}>
                <tr className="group-row">
                  <th scope="rowgroup" colSpan={4}>
                    <Link className="mono" to={`/finante/rapoarte/fisa-contului?cont=${encodeURIComponent(a.accountCode)}&luna=${month}`}>
                      {a.accountCode}
                    </Link>{' '}
                    {a.accountName}
                  </th>
                </tr>
                <tr>
                  <td />
                  <td className="muted">{t('book.opening')}</td>
                  <td className="num">{amount(a.openingDebit)}</td>
                  <td className="num">{amount(a.openingCredit)}</td>
                </tr>
                {a.moves.map((m) => (
                  <tr key={m.counterAccount}>
                    <td />
                    <td className="mono">{m.counterAccount}</td>
                    <td className="num">{amount(m.debit)}</td>
                    <td className="num">{amount(m.credit)}</td>
                  </tr>
                ))}
                <tr className="strong">
                  <td />
                  <td>{t('book.period')}</td>
                  <td className="num">{formatAmount(a.periodDebit)}</td>
                  <td className="num">{formatAmount(a.periodCredit)}</td>
                </tr>
                <tr className="strong">
                  <td />
                  <td>{t('book.closing')}</td>
                  <td className="num">{amount(a.closingDebit)}</td>
                  <td className="num">{amount(a.closingCredit)}</td>
                </tr>
              </tbody>
            ))}
          </table>
        )}
      </section>
    </div>
  );
}
