import { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { Link } from 'react-router';
import { problemMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { formatAmount } from '../finance/cashApi';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useAssetGroups } from './fixedAssetsApi';
import { PdfButton } from './PdfButton';
import {
  IN_USE_GROUPINGS,
  REGISTER_PAGE_SIZE,
  STATEMENT_BOOKS,
  numberRegisterPrintPath,
  numberStatusKey,
  useAssetGroupBalance,
  useDepreciationStatement,
  useInUseGrouped,
  useNumberRegister,
  type NumberFilters,
} from './registerReportsApi';

// Panourile rapoartelor M7.4 din pagina Mijloace fixe › Rapoarte: balanța pe grupe (m7-05), situația amortizării, registrul numerelor de inventar (m7-06)
// și obiectele în folosință grupate. Filtrele care intră în export rămân în pagină.

const money = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));
const assetLink = (id: number, number: string, name: string) => (
  <Link to={`/mijloace-fixe/fise?id=${id}`}>
    <span className="mono">{number}</span> {name}
  </Link>
);
const idOf = (value: string) => (value === '' ? null : Number(value));

export function GroupBalanceReport({
  year,
  month,
  onYear,
  onMonth,
}: {
  readonly year: number;
  readonly month: string;
  readonly onYear: (v: number) => void;
  readonly onMonth: (v: string) => void;
}) {
  const [book, setBook] = useState('BOOK');
  // Comutatoarele m7-05 (plan 5.1, E8): pe conturi, cu deprecieri, lunile nevalidate estimate din plan.
  const [byAccount, setByAccount] = useState(false);
  const [withImpairment, setWithImpairment] = useState(false);
  const [estimate, setEstimate] = useState(false);
  const report = useAssetGroupBalance(year, month, book, estimate);
  const data = report.data;
  const rows = data === undefined ? [] : byAccount ? data.accountRows : data.rows;
  const chip = (on: boolean, set: (v: boolean) => void, label: TextKey) => (
    <button type="button" className={on ? 'chip on' : 'chip'} aria-pressed={on} onClick={() => set(!on)}>
      {t(label)}
    </button>
  );
  const kindKey = (kind: number) => `fa.reg.checkKind.${String(kind)}` as TextKey;
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.year')} <input type="number" min={2000} max={2100} value={year} onChange={(e) => onYear(Number(e.target.value))} />
        </label>
        <label>
          {t('fa.reg.toMonth')} <input type="month" value={month.slice(0, 7)} onChange={(e) => onMonth(`${e.target.value}-01`)} />
        </label>
        <label>
          {t('fa.reg.book')}{' '}
          <select value={book} onChange={(e) => setBook(e.target.value)}>
            <option value="BOOK">{t('fa.reg.book.BOOK')}</option>
            <option value="TAX">{t('fa.reg.book.TAX')}</option>
          </select>
        </label>
        <div className="chips-row">
          {chip(byAccount, setByAccount, 'fa.reg.byAccount')}
          {chip(withImpairment, setWithImpairment, 'fa.reg.withImpairment')}
          {chip(estimate, setEstimate, 'fa.reg.estimate')}
        </div>
      </div>
      {data?.estimatedFromMonth != null && (
        <p className="muted">{t('fa.reg.estimatedNote', { from: dateText(data.estimatedFromMonth).slice(3), to: dateText(data.toMonth).slice(3) })}</p>
      )}
      {!month.startsWith(String(year)) && <p className="muted">{t('fa.reg.monthInYear')}</p>}
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      {data !== undefined && (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th>{byAccount ? t('fa.reg.groups') : t('fa.report.group')}</th>
                <th>{t('fa.reg.account')}</th>
                <th className="num">{t('fa.reg.grossOpening')}</th>
                <th className="num">{t('fa.reg.increase')}</th>
                <th className="num">{t('fa.reg.decrease')}</th>
                <th className="num">{t('fa.reg.grossClosing')}</th>
                <th className="num">{t('fa.reg.depOpening')}</th>
                <th className="num">{t('fa.reg.depIncrease')}</th>
                <th className="num">{t('fa.reg.depDecrease')}</th>
                <th className="num">{t('fa.reg.depClosing')}</th>
                {withImpairment && (
                  <>
                    <th className="num">{t('fa.reg.impOpening')}</th>
                    <th className="num">{t('fa.reg.impIncrease')}</th>
                    <th className="num">{t('fa.reg.impDecrease')}</th>
                    <th className="num">{t('fa.reg.impClosing')}</th>
                  </>
                )}
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={byAccount ? `${r.assetAccountCode}-${r.depreciationAccountCode ?? ''}-${r.impairmentAccountCode ?? ''}` : r.assetGroupId}>
                  {byAccount ? (
                    <td>{r.name}</td>
                  ) : (
                    <td title={r.name}>
                      <span className="mono">{r.code}</span>
                    </td>
                  )}
                  <td className="mono">{[r.assetAccountCode, r.depreciationAccountCode].filter((a) => a != null && a !== '').join(' / ')}</td>
                  <td className="num">{money(r.grossOpening)}</td>
                  <td className="num">{money(r.grossIncrease)}</td>
                  <td className="num">{money(r.grossDecrease)}</td>
                  <td className="num">{money(r.grossClosing)}</td>
                  <td className="num">{money(r.depreciationOpening)}</td>
                  <td className="num">{money(r.depreciationIncrease)}</td>
                  <td className="num">{money(r.depreciationDecrease)}</td>
                  <td className="num">{money(r.depreciationClosing)}</td>
                  {withImpairment && (
                    <>
                      <td className="num">{money(r.impairmentOpening)}</td>
                      <td className="num">{money(r.impairmentIncrease)}</td>
                      <td className="num">{money(r.impairmentDecrease)}</td>
                      <td className="num">{money(r.impairmentClosing)}</td>
                    </>
                  )}
                </tr>
              ))}
              {rows.length === 0 && (
                <tr>
                  <td colSpan={withImpairment ? 14 : 10} className="muted">
                    {t('fa.reg.emptyBalance')}
                  </td>
                </tr>
              )}
            </tbody>
            <tfoot>
              <tr>
                <th colSpan={2}>{t('fa.reg.total')}</th>
                <th className="num">{money(data.total.grossOpening)}</th>
                <th className="num">{money(data.total.grossIncrease)}</th>
                <th className="num">{money(data.total.grossDecrease)}</th>
                <th className="num">{money(data.total.grossClosing)}</th>
                <th className="num">{money(data.total.depreciationOpening)}</th>
                <th className="num">{money(data.total.depreciationIncrease)}</th>
                <th className="num">{money(data.total.depreciationDecrease)}</th>
                <th className="num">{money(data.total.depreciationClosing)}</th>
                {withImpairment && (
                  <>
                    <th className="num">{money(data.total.impairmentOpening)}</th>
                    <th className="num">{money(data.total.impairmentIncrease)}</th>
                    <th className="num">{money(data.total.impairmentDecrease)}</th>
                    <th className="num">{money(data.total.impairmentClosing)}</th>
                  </>
                )}
              </tr>
            </tfoot>
          </table>
          {data.checks.length > 0 && (
            <>
              <h3>{t('fa.reg.concordance', { date: dateText(data.toMonth) })}</h3>
              <div className="chips-row">
                {data.checks.map((c) => (
                  <span
                    key={`${c.accountCode}-${String(c.kind)}`}
                    className={c.difference === '0.00' ? 'chip static' : 'chip on'}
                    title={t('fa.reg.checkTitle', { register: money(c.register), ledger: money(c.ledger) })}
                  >
                    {`${c.accountCode} · ${t(kindKey(c.kind))} · ${c.difference === '0.00' ? '✓' : money(c.difference)}`}
                  </span>
                ))}
              </div>
              {!data.concordant && <p className="banner warn">{t('fa.reg.notConcordant')}</p>}
            </>
          )}
        </>
      )}
    </>
  );
}

export function DepreciationStatementReport({
  month,
  groupId,
  bookCode,
  onMonth,
  onGroup,
  onBook,
}: {
  readonly month: string;
  readonly groupId: number | null;
  readonly bookCode: string;
  readonly onMonth: (v: string) => void;
  readonly onGroup: (v: number | null) => void;
  readonly onBook: (v: string) => void;
}) {
  const groups = useAssetGroups();
  const report = useDepreciationStatement(month, groupId, bookCode);
  const data = report.data;
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.month')} <input type="month" value={month.slice(0, 7)} onChange={(e) => onMonth(`${e.target.value}-01`)} />
        </label>
        <label>
          {t('fa.report.group')}{' '}
          <select value={groupId ?? ''} onChange={(e) => onGroup(idOf(e.target.value))}>
            <option value="">{t('fa.reg.allGroups')}</option>
            {(groups.data ?? [])
              .filter((g) => g.nature !== 5)
              .map((g) => (
                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
              ))}
          </select>
        </label>
        <label>
          {t('fa.forecast.book')}{' '}
          <select value={bookCode} onChange={(e) => onBook(e.target.value)}>
            {STATEMENT_BOOKS.map((b) => (
              <option key={b} value={b}>
                {b}
              </option>
            ))}
          </select>
        </label>
      </div>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      {data !== undefined && (
        <>
          <div className="kpi-row">
            <div>
              <span className="muted small">{t('fa.reg.monthAmount')}</span>
              <strong>{money(data.monthAmount)}</strong>
            </div>
            <div>
              <span className="muted small">{t('fa.reg.yearAmount')}</span>
              <strong>{money(data.yearAmount)}</strong>
            </div>
            <div>
              <span className="muted small">{t('fa.reg.accumulated')}</span>
              <strong>{money(data.accumulated)}</strong>
            </div>
          </div>
          <table className="simple">
            <thead>
              <tr>
                <th>{t('fa.report.asset')}</th>
                <th>{t('fa.report.group')}</th>
                <th className="num">{t('fa.reg.gross')}</th>
                <th className="num">{t('fa.reg.monthAmount')}</th>
                <th className="num">{t('fa.reg.yearAmount')}</th>
                <th className="num">{t('fa.reg.accumulated')}</th>
                <th className="num">{t('fa.reg.net')}</th>
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.assetId}>
                  <td>{assetLink(r.assetId, r.inventoryNumber, r.name)}</td>
                  <td className="mono">{r.assetGroupCode}</td>
                  <td className="num">{money(r.grossValue)}</td>
                  <td className="num">{money(r.monthAmount)}</td>
                  <td className="num">{money(r.yearAmount)}</td>
                  <td className="num">{money(r.accumulated)}</td>
                  <td className="num">{money(r.netValue)}</td>
                </tr>
              ))}
              {data.rows.length === 0 && (
                <tr>
                  <td colSpan={7} className="muted">
                    {t('fa.reg.emptyStatement')}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </>
      )}
    </>
  );
}

export function NumberRegisterReport() {
  const [filters, setFilters] = useState<NumberFilters>({ search: '', includeDisposed: true, includeCancelled: true, includeComponents: true });
  const [offset, setOffset] = useState(0);
  const report = useNumberRegister(filters, offset);
  const data = report.data;
  const change = (next: Partial<NumberFilters>) => {
    setFilters({ ...filters, ...next });
    setOffset(0);
  };
  const toggle = (key: 'includeDisposed' | 'includeCancelled' | 'includeComponents', label: TextKey) => (
    <button type="button" className={filters[key] ? 'chip on' : 'chip'} aria-pressed={filters[key]} onClick={() => change({ [key]: !filters[key] })}>
      {t(label)}
    </button>
  );
  const total = data?.totalCount ?? 0;
  return (
    <>
      <div className="toolbar">
        <input
          type="search"
          maxLength={100}
          placeholder={t('fa.reg.searchNumber')}
          aria-label={t('fa.reg.searchNumber')}
          value={filters.search}
          onChange={(e) => change({ search: e.target.value })}
        />
        <div className="chips-row">
          {toggle('includeDisposed', 'fa.reg.includeDisposed')}
          {toggle('includeCancelled', 'fa.reg.includeCancelled')}
          {toggle('includeComponents', 'fa.reg.includeComponents')}
        </div>
        <PdfButton path={numberRegisterPrintPath(filters)} fileName="registru-numere.pdf" label={t('fa.reg.printForm')} />
      </div>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      {data !== undefined && (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th>{t('fa.reg.number')}</th>
                <th>{t('fa.reg.allocated')}</th>
                <th>{t('fa.reg.name')}</th>
                <th>{t('fa.reg.document')}</th>
                <th>{t('fa.report.group')}</th>
                <th>{t('fa.reg.status')}</th>
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.assetId}>
                  <td>
                    <Link to={`/mijloace-fixe/fise?id=${r.assetId}`} className="mono">
                      {r.inventoryNumber}
                    </Link>
                  </td>
                  <td title={`${t('fa.reg.intakeDate')} ${dateText(r.intakeDate)}`}>{dateText(r.allocatedOn)}</td>
                  <td>
                    {r.name}
                    {r.parentInventoryNumber != null && (
                      <span className="muted small">{` · ${t('fa.asset.componentOf', { number: r.parentInventoryNumber })}`}</span>
                    )}
                  </td>
                  <td>{r.intakeDocument ?? '—'}</td>
                  <td className="mono">{r.assetGroupCode}</td>
                  <td>
                    {t(numberStatusKey(r.status))}
                    {r.disposalDate != null && ` · ${dateText(r.disposalDate)}`}
                  </td>
                </tr>
              ))}
              {data.rows.length === 0 && (
                <tr>
                  <td colSpan={6} className="muted">
                    {t('fa.reg.emptyNumbers')}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
          <div className="pager">
            <span className="muted">
              {t('fa.reg.summary', { last: data.lastNumber ?? '—', numbers: data.numbers, disposed: data.disposedThisYear, cancelled: data.cancelled })}
            </span>
            <div className="actions">
              <button
                type="button"
                className="btn ghost"
                disabled={offset === 0}
                aria-label={t('partner.prevPage')}
                onClick={() => setOffset(Math.max(0, offset - REGISTER_PAGE_SIZE))}
              >
                ‹
              </button>
              <span>{`${String(total === 0 ? 0 : offset + 1)}–${String(Math.min(offset + REGISTER_PAGE_SIZE, total))} / ${String(total)}`}</span>
              <button
                type="button"
                className="btn ghost"
                disabled={offset + REGISTER_PAGE_SIZE >= total}
                aria-label={t('partner.nextPage')}
                onClick={() => setOffset(offset + REGISTER_PAGE_SIZE)}
              >
                ›
              </button>
            </div>
          </div>
        </>
      )}
    </>
  );
}

export function InUseGroupedReport({
  atDate,
  groupBy,
  onDate,
  onGroupBy,
}: {
  readonly atDate: string;
  readonly groupBy: number;
  readonly onDate: (v: string) => void;
  readonly onGroupBy: (v: number) => void;
}) {
  const report = useInUseGrouped(atDate, groupBy);
  const data = report.data;
  const keyText = (r: { readonly keyId?: number | null; readonly keyCode?: string | null; readonly keyName?: string | null }) =>
    groupBy === 4
      ? r.keyId == null
        ? '—'
        : t(`fa.reg.age.${String(r.keyId)}` as TextKey)
      : r.keyName == null
        ? t('fa.reg.noKey')
        : `${r.keyCode ?? ''} ${r.keyName}`.trim();
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.atDate')} <DateInput value={atDate} onChange={onDate} aria-label={t('fa.report.atDate')} />
        </label>
        <div className="chips-row" role="group" aria-label={t('fa.reg.groupBy')}>
          {IN_USE_GROUPINGS.map((g) => (
            <button key={g} type="button" className={groupBy === g ? 'chip on' : 'chip'} aria-pressed={groupBy === g} onClick={() => onGroupBy(g)}>
              {t(`fa.reg.groupBy.${String(g)}` as TextKey)}
            </button>
          ))}
        </div>
      </div>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      {data !== undefined && (
        <table className="simple">
          <thead>
            <tr>
              <th>{t(`fa.reg.groupBy.${String(groupBy)}` as TextKey)}</th>
              <th className="num">{t('fa.reg.positions')}</th>
              <th className="num">{t('fa.inuse.col.quantity')}</th>
              <th className="num">{t('fa.reg.value')}</th>
              <th className="num">{t('fa.reg.averageAge')}</th>
            </tr>
          </thead>
          <tbody>
            {data.rows.map((r) => (
              <tr key={`${String(r.keyId)}-${r.keyCode ?? ''}`}>
                <td>{keyText(r)}</td>
                <td className="num">{r.positions}</td>
                <td className="num">{r.quantity.replace('.', ',')}</td>
                <td className="num">{money(r.value)}</td>
                <td className="num">{r.averageAgeDays}</td>
              </tr>
            ))}
            {data.rows.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('fa.reg.emptyInUse')}
                </td>
              </tr>
            )}
          </tbody>
          <tfoot>
            <tr>
              <th>{t('fa.reg.total')}</th>
              <th className="num">{data.positions}</th>
              <th />
              <th className="num">{money(data.value)}</th>
              <th />
            </tr>
          </tfoot>
        </table>
      )}
    </>
  );
}
