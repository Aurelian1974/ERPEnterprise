import { useState } from 'react';
import { RotateCw } from 'lucide-react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { whenLongText, whenText } from '../audit/auditModel';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import {
  durationText,
  OUTBOX_BADGE_REFRESH_MS,
  OUTBOX_PAGE_SIZE,
  OUTBOX_STATUS,
  outboxKeys,
  prettyPayload,
  retryOutbox,
  useOutboxMessage,
  useOutboxPage,
  useOutboxSummary,
  type OutboxStatus,
} from './outboxApi';

const STATUS_PILL: Record<number, string> = { 0: 'pill warn', 1: 'pill ok', 2: 'pill bad' };
const statusText = (status: number) =>
  t(status === OUTBOX_STATUS.failed ? 'outbox.status.failed' : status === OUTBOX_STATUS.processed ? 'outbox.status.processed' : 'outbox.status.pending');

/** Contorul tab-ului din meniul Configurare (02.01, 11.1): numarul mesajelor esuate, doar cand exista. */
export function OutboxBadge() {
  const summary = useOutboxSummary(OUTBOX_BADGE_REFRESH_MS);
  const failed = summary.data?.failed ?? 0;
  return failed > 0 ? (
    <span className="pill bad small-pill" title={t('outbox.badge', { count: failed })}>
      {failed}
    </span>
  ) : null;
}

/**
 * Configurare › Integrări (02.01, 4.5 si 11.1; macheta 07i): contoarele, lista mesajelor outbox cu filtre pe stare si eveniment, detaliul
 * mesajului (eroarea, consumatorii care l-au procesat, continutul) si reluarea celor esuate. Se actualizeaza singur la 10 secunde.
 */
export function OutboxTab() {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [status, setStatus] = useState<OutboxStatus | undefined>();
  const [eventType, setEventType] = useState<string | undefined>();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<number | undefined>();
  const [busy, setBusy] = useState(false);
  const summary = useOutboxSummary();
  const list = useOutboxPage({ status, eventType, search, page });
  const data = list.data;
  const s = summary.data;
  const reset =
    <T,>(set: (value: T) => void) =>
    (value: T) => {
      set(value);
      setPage(1);
      setSelected(undefined);
    };

  const retry = async (ids: readonly number[] | null) => {
    setBusy(true);
    try {
      const count = await retryOutbox(ids);
      notify(t('outbox.retried', { count }));
      await queryClient.invalidateQueries({ queryKey: outboxKeys.all });
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setBusy(false);
    }
  };

  const total = data?.total ?? 0;
  const rows = data?.items.length ?? 0;
  const pages = Math.max(1, Math.ceil(total / OUTBOX_PAGE_SIZE));
  const first = (page - 1) * OUTBOX_PAGE_SIZE + 1;

  return (
    <>
      {summary.error !== null && <LoadError message={problemMessage(summary.error)} onRetry={() => void summary.refetch()} />}
      <div className="kpi-row">
        <div className="kpi warn">
          <div className="kpi-label">{t('outbox.kpi.pending')}</div>
          <div className="kpi-value">{s === undefined ? '—' : s.pending.toLocaleString('ro-RO')}</div>
          <div className="muted small">
            {s?.oldestPendingAt == null ? t('outbox.kpi.noneWaiting') : t('outbox.kpi.oldest', { when: whenText(s.oldestPendingAt) })}
          </div>
        </div>
        <div className={s !== undefined && s.failed > 0 ? 'kpi bad' : 'kpi'}>
          <div className="kpi-label">{t('outbox.kpi.failed')}</div>
          <div className={s !== undefined && s.failed > 0 ? 'kpi-value bad' : 'kpi-value'}>{s === undefined ? '—' : s.failed.toLocaleString('ro-RO')}</div>
          <div className="muted small">{t('outbox.kpi.failedHint')}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('outbox.kpi.processed')}</div>
          <div className="kpi-value">{s === undefined ? '—' : s.processedLast24h.toLocaleString('ro-RO')}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('outbox.kpi.average')}</div>
          <div className="kpi-value">{durationText(s?.averageProcessingMs)}</div>
          <div className="muted small">{t('outbox.kpi.averageHint')}</div>
        </div>
      </div>

      <div className="audit-layout">
        <section className="card audit-list" aria-label={t('config.tab.integrations')}>
          <div className="role-filter audit-filters">
            <input
              className="search"
              type="search"
              placeholder={t('outbox.search')}
              aria-label={t('outbox.search')}
              value={search}
              onChange={(e) => reset(setSearch)(e.target.value)}
            />
            <select
              className={status === undefined ? 'chip' : 'chip on'}
              aria-label={t('outbox.col.status')}
              value={status ?? ''}
              onChange={(e) => reset(setStatus)(e.target.value === '' ? undefined : (Number(e.target.value) as OutboxStatus))}
            >
              <option value="">{t('outbox.allStatuses')}</option>
              <option value={OUTBOX_STATUS.failed}>{t('outbox.status.failed')}</option>
              <option value={OUTBOX_STATUS.pending}>{t('outbox.status.pending')}</option>
              <option value={OUTBOX_STATUS.processed}>{t('outbox.status.processed')}</option>
            </select>
            <select
              className={eventType === undefined ? 'chip' : 'chip on'}
              aria-label={t('outbox.col.event')}
              value={eventType ?? ''}
              onChange={(e) => reset(setEventType)(e.target.value === '' ? undefined : e.target.value)}
            >
              <option value="">{t('outbox.allEvents')}</option>
              {(data?.eventTypes ?? []).map((x) => (
                <option key={x} value={x}>
                  {x}
                </option>
              ))}
            </select>
            <button type="button" className="btn ghost small" disabled={busy || (s?.failed ?? 0) === 0} onClick={() => void retry(null)}>
              <RotateCw size={14} aria-hidden="true" /> {t('outbox.retryAll')}
            </button>
          </div>
          {list.error !== null && <LoadError message={problemMessage(list.error)} onRetry={() => void list.refetch()} />}
          <div className="matrix-scroll">
            <table className="simple audit-table">
              <thead>
                <tr>
                  <th scope="col">{t('outbox.col.created')}</th>
                  <th scope="col">{t('outbox.col.event')}</th>
                  <th scope="col">{t('outbox.col.company')}</th>
                  <th scope="col">{t('outbox.col.status')}</th>
                  <th scope="col" className="num">
                    {t('outbox.col.attempts')}
                  </th>
                  <th scope="col" className="num">
                    {t('outbox.col.duration')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data !== undefined && data.items.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted">
                      {t('outbox.empty')}
                    </td>
                  </tr>
                )}
                {(data?.items ?? []).map((m) => (
                  <tr key={m.id} className={m.id === selected ? 'current' : ''} onClick={() => setSelected(m.id)}>
                    <td className="nowrap">
                      <button
                        type="button"
                        className="row-link"
                        aria-current={m.id === selected ? 'true' : undefined}
                        onClick={(ev) => {
                          ev.stopPropagation();
                          setSelected(m.id);
                        }}
                      >
                        {whenText(m.createdAt)}
                      </button>
                    </td>
                    <td className="mono">{m.eventType}</td>
                    <td>{m.companyName ?? '—'}</td>
                    <td>
                      <span className={STATUS_PILL[m.status] ?? 'pill'}>{statusText(m.status)}</span>
                    </td>
                    <td className="num">{m.attempts}</td>
                    <td className="num">{durationText(m.durationMs)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="audit-footer">
            <span className="muted small">
              {rows === 0 ? t('outbox.footerEmpty') : t('outbox.footer', { from: first, to: first + rows - 1, total: total.toLocaleString('ro-RO') })}
            </span>
            <span className="audit-pager">
              <button
                type="button"
                className="btn ghost small"
                disabled={page <= 1}
                onClick={() => {
                  setPage(page - 1);
                  setSelected(undefined);
                }}
              >
                {t('audit.prev')}
              </button>
              <span className="muted small">{t('audit.page', { page, pages })}</span>
              <button
                type="button"
                className="btn ghost small"
                disabled={page >= pages}
                onClick={() => {
                  setPage(page + 1);
                  setSelected(undefined);
                }}
              >
                {t('audit.next')}
              </button>
            </span>
          </div>
        </section>

        <section className="card audit-detail">
          {selected === undefined ? (
            <p className="muted empty-detail">{t('outbox.select')}</p>
          ) : (
            <MessageDetail id={selected} busy={busy} onRetry={(id) => void retry([id])} />
          )}
        </section>
      </div>
    </>
  );
}

function MessageDetail({ id, busy, onRetry }: { readonly id: number; readonly busy: boolean; readonly onRetry: (id: number) => void }) {
  const message = useOutboxMessage(id);
  const [showPayload, setShowPayload] = useState(false);
  const m = message.data;
  if (m === undefined) {
    return message.isError ? (
      <LoadError message={problemMessage(message.error)} onRetry={() => void message.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }

  return (
    <div className="role-editor">
      <div className="role-editor-head">
        <h2>{t('outbox.detail.title')}</h2>
        <span className={STATUS_PILL[m.status] ?? 'pill'}>{statusText(m.status)}</span>
      </div>
      <dl className="audit-kv">
        <dt>{t('outbox.col.event')}</dt>
        <dd className="mono">
          {m.eventType} v{m.eventVersion}
        </dd>
        <dt>{t('outbox.col.company')}</dt>
        <dd>{m.companyName ?? '—'}</dd>
        <dt>{t('outbox.col.created')}</dt>
        <dd>{whenLongText(m.createdAt)}</dd>
        <dt>{t('outbox.col.attempts')}</dt>
        <dd>{m.nextAttemptAt == null ? m.attempts : t('outbox.detail.next', { attempts: m.attempts, when: whenText(m.nextAttemptAt) })}</dd>
        {m.processedAt != null && (
          <>
            <dt>{t('outbox.detail.processedAt')}</dt>
            <dd>{whenLongText(m.processedAt)}</dd>
          </>
        )}
        <dt>{t('outbox.detail.eventId')}</dt>
        <dd className="mono small">{m.eventId}</dd>
        <dt>{t('outbox.detail.correlation')}</dt>
        <dd className="mono small">{m.correlationId}</dd>
      </dl>
      {m.lastError != null && (
        <div className={m.status === OUTBOX_STATUS.failed ? 'banner error' : 'banner dashed small'} role="note">
          <strong>{t('outbox.detail.lastError')}</strong> {m.lastError}
        </div>
      )}
      <h3>{t('outbox.detail.consumers')}</h3>
      {m.consumers.length === 0 ? (
        <p className="muted small">{t('outbox.detail.noConsumers')}</p>
      ) : (
        <ul className="plain-list">
          {m.consumers.map((c) => (
            <li key={c.consumer}>
              <span className="mono small">{c.consumer}</span> · <span className="muted small">{whenText(c.processedAt)}</span>
            </li>
          ))}
        </ul>
      )}
      {m.status === OUTBOX_STATUS.failed && <p className="muted small">{t('outbox.detail.retryHint')}</p>}
      <div className="actions">
        <button type="button" className="btn ghost" aria-expanded={showPayload} onClick={() => setShowPayload(!showPayload)}>
          {showPayload ? t('outbox.detail.hidePayload') : t('outbox.detail.showPayload')}
        </button>
        {m.status === OUTBOX_STATUS.failed && (
          <button type="button" className="btn primary" disabled={busy} onClick={() => onRetry(m.id)}>
            <RotateCw size={14} aria-hidden="true" /> {t('outbox.retry')}
          </button>
        )}
      </div>
      {showPayload && <pre className="mono small payload">{prettyPayload(m.payload)}</pre>}
    </div>
  );
}
