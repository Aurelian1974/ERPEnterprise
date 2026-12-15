import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { LoadError } from '../components/LoadError';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';

type EntryContext = components['schemas']['JournalEntryContextDto'];
type AltMapping = components['schemas']['EntryAltMappingDto'];

export type EntryTab = 'lines' | 'source' | 'alt' | 'related';

/** Maparile unei note grupate pe planul alternativ, in ordinea planurilor (tab-ul Planuri alternative). */
export function groupByChart(rows: readonly AltMapping[]): [string, AltMapping[]][] {
  const groups = new Map<string, AltMapping[]>();
  for (const row of rows) {
    groups.set(row.chartCode, [...(groups.get(row.chartCode) ?? []), row]);
  }
  return [...groups.entries()];
}

/**
 * Tab-urile fisei notei (02.02, macheta c2-01): Document sursa (evenimentul pastrat al notei automate, cu componentele), Planuri alternative
 * (maparea fiecarei linii, „nemapat” cand nu are regula) si Note legate (acelasi document sursa, nota stornata si stornarea ei).
 */
export function EntryContextTabs({
  entryId,
  tab,
  onOpen,
}: {
  readonly entryId: number;
  readonly tab: Exclude<EntryTab, 'lines'>;
  readonly onOpen: (id: number) => void;
}) {
  const context = useQuery({
    queryKey: ['finance', 'journal-entries', entryId, 'context'],
    queryFn: async () => unwrap(await api.GET('/api/finance/journal-entries/{id}/context', { params: { path: { id: entryId } } })),
  });
  const c: EntryContext | undefined = context.data;
  if (c === undefined) {
    return context.isError ? (
      <LoadError message={context.error.message} onRetry={() => void context.refetch()} />
    ) : (
      <p role="status" className="muted">
        {t('app.loading')}
      </p>
    );
  }
  if (tab === 'source') {
    return c.source === null ? (
      <p className="muted">{t('entry.ctx.noSource')}</p>
    ) : (
      <div>
        <p>{t('entry.ctx.event', { event: c.source.eventType, module: c.source.sourceModule })}</p>
        <p className="muted small">
          {t('entry.ctx.document', {
            type: c.source.documentType,
            number: c.source.documentNumber ?? '—',
            date: isoToRo(c.source.documentDate),
            currency: c.source.currencyCode,
          })}
        </p>
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('entry.ctx.component')}</th>
              <th scope="col" className="num">
                {t('entry.ctx.amount')}
              </th>
              <th scope="col" className="num">
                {t('entry.ctx.amountRon')}
              </th>
            </tr>
          </thead>
          <tbody>
            {c.source.components.map((x, i) => (
              <tr key={`${x.component}-${String(i)}`}>
                <td className="mono">{x.component}</td>
                <td className="num">{formatAmount(x.amount)}</td>
                <td className="num">{formatAmount(x.amountRon)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    );
  }
  if (tab === 'alt') {
    return c.altMappings.length === 0 ? (
      <p className="muted">{t('entry.ctx.noAlt')}</p>
    ) : (
      <div>
        {groupByChart(c.altMappings).map(([chart, rows]) => (
          <div key={chart}>
            <h3>
              {chart} · {rows[0]?.chartName}
            </h3>
            <table className="partner-list cash-list">
              <thead>
                <tr>
                  <th scope="col">{t('entry.ctx.line')}</th>
                  <th scope="col">{t('entry.account')}</th>
                  <th scope="col">{t('entry.ctx.target')}</th>
                  <th scope="col" className="num">
                    {t('entry.debit')}
                  </th>
                  <th scope="col" className="num">
                    {t('entry.credit')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r, i) => (
                  <tr key={`${String(r.lineNumber)}-${r.targetCode ?? ''}-${String(i)}`}>
                    <td>{r.lineNumber}</td>
                    <td className="mono">{r.sourceCode}</td>
                    <td>
                      {r.targetCode === null ? (
                        <span className="pill warn">{t('entry.ctx.unmapped')}</span>
                      ) : (
                        <>
                          <span className="mono">{r.targetCode}</span> {r.targetName}
                          {r.percentShare !== null && r.percentShare !== '100' ? ` (${r.percentShare}%)` : ''}
                        </>
                      )}
                    </td>
                    <td className="num">{r.side === 1 ? formatAmount(r.amountRon) : ''}</td>
                    <td className="num">{r.side === 2 ? formatAmount(r.amountRon) : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ))}
      </div>
    );
  }
  return c.related.length === 0 ? (
    <p className="muted">{t('entry.ctx.noRelated')}</p>
  ) : (
    <table className="partner-list cash-list">
      <thead>
        <tr>
          <th scope="col">{t('entry.entry')}</th>
          <th scope="col">{t('entry.ctx.relation')}</th>
          <th scope="col" className="num">
            {t('entry.total')}
          </th>
        </tr>
      </thead>
      <tbody>
        {c.related.map((r) => (
          <tr key={r.id} onClick={() => onOpen(r.id)}>
            <td>
              <span className="mono strong">{r.displayNumber ?? `${r.journalCode} —`}</span>
              <div className="muted small">
                {isoToRo(r.accountingDate)} · {[r.sourceDocumentType, r.sourceDocumentNumber, r.description].filter((x) => x != null).join(' · ')}
              </div>
            </td>
            <td>{t(`entry.ctx.relation.${String(r.relation)}` as TextKey)}</td>
            <td className="num">{formatAmount(r.totalRon)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
