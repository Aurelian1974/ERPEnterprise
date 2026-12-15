import { useState } from 'react';
import { Link } from 'react-router';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { LoadError } from '../components/LoadError';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';
import { cashFlowKeys, periodLabel } from './cashFlowApi';
import { toCents } from './paymentProposalApi';

type Document = components['schemas']['ActualDocumentDto'];

interface Cell {
  readonly snapshotId: number;
  readonly periodStart: string;
  readonly categoryId: number | null;
  readonly title: string;
}

/** Linkul spre documentul din spatele unei sume reale: documentul de casa sau contul bancar al liniei de extras. */
export function documentLink(document: Pick<Document, 'source' | 'documentId' | 'accountId'>): string {
  return document.source === 1
    ? `/finante/trezorerie/casa/document?id=${String(document.documentId)}`
    : `/finante/banca/extras-de-cont?cont=${String(document.accountId)}`;
}

/** Abatere negativa (realizat sub prognoza) a unei sume: clasa de culoare a celulei. */
export const deviationClass = (value: string | null | undefined): string => (value == null ? 'num muted' : toCents(value) < 0n ? 'num neg' : 'num');

/** Prognoza dintr-un instantaneu fata de realizat (F5 4.5), cu detalierea unei celule pana la partener si document. */
export function CashFlowVsActual() {
  const snapshots = useQuery({ queryKey: [...cashFlowKeys.all, 'snapshots'], queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/snapshots')) });
  const [picked, setPicked] = useState<number | undefined>();
  const [cell, setCell] = useState<Cell | undefined>();
  const current = picked ?? snapshots.data?.[0]?.id;
  const report = useQuery({
    queryKey: [...cashFlowKeys.all, 'vs-actual', current],
    enabled: current !== undefined,
    queryFn: async () => unwrap(await api.GET('/api/finance/cash-flow/snapshots/{id}/vs-actual', { params: { path: { id: current ?? 0 } } })),
    placeholderData: keepPreviousData,
  });

  if (snapshots.isError) return <LoadError message={snapshots.error.message} onRetry={() => void snapshots.refetch()} />;
  if (snapshots.data === undefined)
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  if (snapshots.data.length === 0) return <p className="muted">{t('cf.vs.none')}</p>;
  const data = report.data;

  return (
    <>
      <section className="card chips-row">
        <label className="inline-field">
          {t('cf.vs.snapshot')}
          <select
            className="cell-input"
            value={current ?? ''}
            onChange={(e) => {
              setPicked(Number(e.target.value));
              setCell(undefined);
            }}
          >
            {snapshots.data.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} · {isoToRo(s.horizonFrom)}–{isoToRo(s.horizonTo)}
              </option>
            ))}
          </select>
        </label>
        <span className="muted small">{t('cf.vs.hint')}</span>
      </section>
      {report.isError && <LoadError message={report.error.message} onRetry={() => void report.refetch()} />}
      {data !== undefined && (
        <section className="card" aria-label={t('cf.vs.title')}>
          <h2>{t('cf.vs.title')}</h2>
          <div className="table-scroll">
            <table className="partner-list">
              <thead>
                <tr>
                  <th scope="col">{t('cf.vs.deviation')}</th>
                  {data.periods.map((p) => (
                    <th key={p.start} scope="col" className="num">
                      {periodLabel(p.start, p.end)}
                    </th>
                  ))}
                  <th scope="col" className="num">
                    {t('cf.vs.forecast')}
                  </th>
                  <th scope="col" className="num">
                    {t('cf.vs.actual')}
                  </th>
                  <th scope="col" className="num">
                    {t('cf.vs.deviation')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.rows.map((r) => (
                  <tr key={r.code}>
                    <th scope="row">{r.name}</th>
                    {data.periods.map((p, i) => (
                      <td key={p.start} className={deviationClass(r.deviationRon[i])}>
                        {r.deviationRon[i] == null ? (
                          '—'
                        ) : (
                          <button
                            type="button"
                            className="row-link"
                            title={t('cf.vs.cell', { forecast: formatAmount(r.forecastRon[i]), actual: formatAmount(r.actualRon[i]) })}
                            onClick={() =>
                              setCell({
                                snapshotId: data.snapshotId,
                                periodStart: p.start,
                                categoryId: r.categoryId,
                                title: `${r.name} · ${periodLabel(p.start, p.end)}`,
                              })
                            }
                          >
                            {formatAmount(r.deviationRon[i])}
                          </button>
                        )}
                      </td>
                    ))}
                    <td className="num">{formatAmount(r.totalForecastRon)}</td>
                    <td className="num">{formatAmount(r.totalActualRon)}</td>
                    <td className={deviationClass(r.totalDeviationRon)}>{formatAmount(r.totalDeviationRon)}</td>
                  </tr>
                ))}
                <tr className="strong">
                  <th scope="row">{t('cf.vs.net')}</th>
                  {data.periods.map((p, i) => (
                    <td key={p.start} className="num">
                      {data.netActualRon[i] == null ? '—' : formatAmount(data.netActualRon[i])}
                    </td>
                  ))}
                  <td />
                  <td />
                  <td />
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      )}
      {cell !== undefined && (
        <Drill key={`${String(cell.snapshotId)}-${cell.periodStart}-${String(cell.categoryId)}`} cell={cell} onClose={() => setCell(undefined)} />
      )}
    </>
  );
}

function Drill({ cell, onClose }: { readonly cell: Cell; readonly onClose: () => void }) {
  const docs = useQuery({
    queryKey: [...cashFlowKeys.all, 'vs-actual-docs', cell.snapshotId, cell.periodStart, cell.categoryId],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/cash-flow/snapshots/{id}/vs-actual/documents', {
          params: {
            path: { id: cell.snapshotId },
            query: { periodStart: cell.periodStart, ...(cell.categoryId === null ? {} : { categoryId: cell.categoryId }) },
          },
        }),
      ),
  });
  return (
    <section className="card" aria-label={cell.title}>
      <div className="head">
        <h2>{cell.title}</h2>
        <div className="actions">
          <button type="button" className="btn ghost" onClick={onClose}>
            {t('cf.vs.close')}
          </button>
        </div>
      </div>
      {docs.isError && <LoadError message={docs.error.message} onRetry={() => void docs.refetch()} />}
      {docs.data === undefined ? (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      ) : docs.data.partners.length === 0 ? (
        <p className="muted">{t('cf.vs.noDocuments')}</p>
      ) : (
        <>
          <p className="muted small">
            {t('cf.vs.docsRange', { from: isoToRo(docs.data.from), to: isoToRo(docs.data.to), total: formatAmount(docs.data.totalRon) })}
          </p>
          {docs.data.partners.map((g) => (
            <div key={g.partnerId ?? 'none'}>
              <h3>
                {g.partnerId === null ? t('cf.vs.noPartner') : <Link to={`/finante/decontari/parteneri/${String(g.partnerId)}`}>{g.partnerName}</Link>}
                <span className="muted small">
                  {' '}
                  · {formatAmount(g.totalRon)} {t('cf.vs.lei')}
                </span>
              </h3>
              <table className="partner-list cash-list">
                <tbody>
                  {g.documents.map((d) => (
                    <tr key={`${String(d.source)}-${String(d.documentId)}`}>
                      <td>{isoToRo(d.date)}</td>
                      <td>
                        <Link to={documentLink(d)}>{d.reference ?? t(d.source === 1 ? 'cf.vs.cashDoc' : 'cf.vs.bankLine')}</Link>
                      </td>
                      <td className="muted small">{d.accountCode}</td>
                      <td className="num">
                        {formatAmount(d.amount)} {d.currencyCode}
                      </td>
                      <td className="num strong">{formatAmount(d.amountRon)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
        </>
      )}
    </section>
  );
}
