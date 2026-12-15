import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';
import { Link } from 'react-router';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { dateTimeText } from '../users/UserTabs';
import {
  MESSAGE_KINDS,
  MESSAGE_STATUSES,
  REQUEST_STATUSES,
  RequestStatus,
  downloadMessageZip,
  integrationsKeys,
  retryAnafRequest,
  syncAnafInbox,
  useAnafMessages,
  useAnafRequests,
  type AnafMessage,
  type AnafRequestRow,
  type MessageKind,
} from './integrationsApi';

const KIND_KEY: Readonly<Record<string, TextKey>> = {
  P: 'intg.spv.kind.P',
  R: 'intg.spv.kind.R',
  T: 'intg.spv.kind.T',
  E: 'intg.spv.kind.E',
};
const MESSAGE_STATUS_KEY: Readonly<Record<number, TextKey>> = {
  1: 'intg.spv.msgStatus.1',
  2: 'intg.spv.msgStatus.2',
  3: 'intg.spv.msgStatus.3',
  4: 'intg.spv.msgStatus.4',
};
const MESSAGE_STATUS_PILL: Readonly<Record<number, string>> = { 1: 'pill', 2: 'pill info', 3: 'pill ok', 4: 'pill bad' };
const REQUEST_STATUS_KEY: Readonly<Record<number, TextKey>> = {
  1: 'intg.spv.reqStatus.1',
  2: 'intg.spv.reqStatus.2',
  3: 'intg.spv.reqStatus.3',
  4: 'intg.spv.reqStatus.4',
  5: 'intg.spv.reqStatus.5',
  6: 'intg.spv.reqStatus.6',
};
const REQUEST_STATUS_PILL: Readonly<Record<number, string>> = { 1: 'pill', 2: 'pill info', 3: 'pill ok', 4: 'pill bad', 5: 'pill warn', 6: 'pill bad' };

/** Documentul sursa al unei cereri sau al unui mesaj T/E: legatura spre fisa lui, daca modulul are una. */
function SourceDocument({
  type,
  id,
  attempt,
}: {
  readonly type: string | null | undefined;
  readonly id: number | null | undefined;
  readonly attempt?: number;
}) {
  if (type == null || id == null) return <>—</>;
  const label = `${t(type === 'Sales.Invoice' ? 'intg.spv.source.salesInvoice' : 'intg.spv.source.other')} #${id}`;
  const suffix = attempt === undefined ? '' : ` · ${t('intg.spv.attempt', { attempt })}`;
  return type === 'Sales.Invoice' ? (
    <>
      <Link to={`/vanzari/facturi/${id}`}>{label}</Link>
      {suffix}
    </>
  ) : (
    <>
      {label}
      {suffix}
    </>
  );
}

/**
 * Integrari › Mesaje SPV (i2-01, 02.14 sectiunea 9): mesajele SPV ale firmei curente (primite, mesaje cumparator, trimise, erori) cu ZIP-ul lor, si cererile
 * catre ANAF cu documentul sursa, incercarile si eroarea; „Reincearca” pentru o eroare de transmitere, „Sincronizeaza acum” pentru lista SPV.
 */
export function SpvMessagesPage() {
  const user = useCurrentUser();
  const canRetry = user.data?.permissions.includes('Intg.Message.Retry') ?? false;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [kind, setKind] = useState<MessageKind | undefined>();
  const [messageStatus, setMessageStatus] = useState<number | undefined>();
  const [requestStatus, setRequestStatus] = useState<number | undefined>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const running = useRef(false);
  const range = { ...(from === '' ? {} : { from }), ...(to === '' ? {} : { to }) };
  const messages = useAnafMessages({ ...range, ...(kind === undefined ? {} : { kind }), ...(messageStatus === undefined ? {} : { status: messageStatus }) });
  const requests = useAnafRequests({ ...range, ...(requestStatus === undefined ? {} : { status: requestStatus }) });

  const run = async <T,>(work: () => Promise<T>, done: (result: T) => string) => {
    if (running.current) return;
    running.current = true;
    setBusy(true);
    setError(undefined);
    try {
      const result = await work();
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: integrationsKeys.messages }),
        queryClient.invalidateQueries({ queryKey: integrationsKeys.requests }),
      ]);
      notify(done(result));
    } catch (e) {
      const message = problemMessage(e);
      setError(message);
      notify(message, 'error');
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Integrations')} › {t('menu.spvMessages')}
      </div>
      <div className="head">
        <div>
          <h1>{t('intg.spv.title')}</h1>
          <div className="sub2">{t('intg.spv.subtitle')}</div>
        </div>
        {canRetry && (
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(syncAnafInbox, (r) =>
                  r.error == null ? t('intg.spv.synced', { listed: r.listed, handed: r.handedOver }) : t('intg.spv.syncFailed', { error: r.error }),
                )
              }
            >
              {t('intg.spv.syncNow')}
            </button>
          </div>
        )}
      </div>
      <ErrorBanner message={error} />
      <section className="card">
        <div className="toolbar-row">
          <label className="inline">
            {t('intg.spv.from')} <DateInput value={from} onChange={setFrom} aria-label={t('intg.spv.from')} />
          </label>
          <label className="inline">
            {t('intg.spv.to')} <DateInput value={to} onChange={setTo} aria-label={t('intg.spv.to')} />
          </label>
        </div>
      </section>

      <section className="card">
        <h2>{t('intg.spv.messages')}</h2>
        <div className="toolbar-row">
          <div className="chips-row" role="group" aria-label={t('intg.spv.kind')}>
            <button type="button" className={kind === undefined ? 'chip on' : 'chip'} aria-pressed={kind === undefined} onClick={() => setKind(undefined)}>
              {t('intg.spv.all')}
            </button>
            {MESSAGE_KINDS.map((k) => (
              <button key={k} type="button" className={kind === k ? 'chip on' : 'chip'} aria-pressed={kind === k} onClick={() => setKind(k)}>
                {t(KIND_KEY[k] ?? 'intg.spv.kind.P')}
              </button>
            ))}
          </div>
          <select
            className="cell-input"
            aria-label={t('intg.spv.status')}
            value={messageStatus ?? ''}
            onChange={(e) => setMessageStatus(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('intg.spv.allStatuses')}</option>
            {MESSAGE_STATUSES.map((s) => (
              <option key={s} value={s}>
                {t(MESSAGE_STATUS_KEY[s] ?? 'intg.spv.msgStatus.1')}
              </option>
            ))}
          </select>
        </div>
        {messages.data === undefined ? (
          messages.isError ? (
            <LoadError message={problemMessage(messages.error)} onRetry={() => void messages.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : messages.data.length === 0 ? (
          <p className="muted">{t('intg.spv.noMessages')}</p>
        ) : (
          <MessagesTable rows={messages.data} onError={(m) => notify(m, 'error')} />
        )}
      </section>

      <section className="card">
        <h2>{t('intg.spv.requests')}</h2>
        <div className="toolbar-row">
          <select
            className="cell-input"
            aria-label={t('intg.spv.requestStatus')}
            value={requestStatus ?? ''}
            onChange={(e) => setRequestStatus(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('intg.spv.allStatuses')}</option>
            {REQUEST_STATUSES.map((s) => (
              <option key={s} value={s}>
                {t(REQUEST_STATUS_KEY[s] ?? 'intg.spv.reqStatus.1')}
              </option>
            ))}
          </select>
        </div>
        {requests.data === undefined ? (
          requests.isError ? (
            <LoadError message={problemMessage(requests.error)} onRetry={() => void requests.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : requests.data.length === 0 ? (
          <p className="muted">{t('intg.spv.noRequests')}</p>
        ) : (
          <RequestsTable
            rows={requests.data}
            canRetry={canRetry}
            busy={busy}
            onRetry={(r) =>
              void run(
                () => retryAnafRequest(r.id),
                () => t('intg.spv.retried', { id: r.sourceDocumentId }),
              )
            }
          />
        )}
        <p className="muted small">{t('intg.spv.help')}</p>
      </section>
    </div>
  );
}

function MessagesTable({ rows, onError }: { readonly rows: readonly AnafMessage[]; readonly onError: (message: string) => void }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('intg.spv.col.createdAt')}</th>
          <th scope="col">{t('intg.spv.kind')}</th>
          <th scope="col">{t('intg.spv.col.anafId')}</th>
          <th scope="col">{t('intg.spv.col.uploadIndex')}</th>
          <th scope="col">{t('intg.spv.col.issuer')}</th>
          <th scope="col">{t('intg.spv.col.buyer')}</th>
          <th scope="col">{t('intg.spv.status')}</th>
          <th scope="col">{t('intg.spv.col.document')}</th>
          <th scope="col">
            <span className="sr-only">{t('intg.spv.zip')}</span>
          </th>
        </tr>
      </thead>
      <tbody>
        {rows.map((m) => (
          <tr key={m.id}>
            <td>{dateTimeText(m.createdAtAnaf)}</td>
            <td>{t(KIND_KEY[m.kind] ?? 'intg.spv.kind.P')}</td>
            <td>{m.anafId}</td>
            <td>{m.uploadIndex ?? '—'}</td>
            <td>{m.issuerCif ?? '—'}</td>
            <td>{m.buyerCif ?? '—'}</td>
            <td>
              <span className={MESSAGE_STATUS_PILL[m.status] ?? 'pill'}>{t(MESSAGE_STATUS_KEY[m.status] ?? 'intg.spv.msgStatus.1')}</span>
              {m.handedOverAt != null && <div className="muted small">{dateTimeText(m.handedOverAt)}</div>}
            </td>
            <td>
              {m.kind === 'P' ? (
                <Link to="/achizitii/facturi/inbox">{t('intg.spv.purchaseInbox')}</Link>
              ) : (
                <SourceDocument type={m.sourceDocumentType} id={m.sourceDocumentId} />
              )}
            </td>
            <td>
              {m.zipAttachmentId != null && (
                <button type="button" className="btn small" onClick={() => void downloadMessageZip(m).catch((e: unknown) => onError(problemMessage(e)))}>
                  {t('intg.spv.zip')}
                </button>
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function RequestsTable({
  rows,
  canRetry,
  busy,
  onRetry,
}: {
  readonly rows: readonly AnafRequestRow[];
  readonly canRetry: boolean;
  readonly busy: boolean;
  readonly onRetry: (row: AnafRequestRow) => void;
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('intg.spv.col.created')}</th>
          <th scope="col">{t('intg.spv.col.document')}</th>
          <th scope="col">{t('intg.spv.requestStatus')}</th>
          <th scope="col">{t('intg.spv.col.uploadIndex')}</th>
          <th scope="col" className="num">
            {t('intg.spv.col.attempts')}
          </th>
          <th scope="col">{t('intg.spv.col.next')}</th>
          <th scope="col">{t('intg.spv.col.error')}</th>
          <th scope="col">
            <span className="sr-only">{t('intg.spv.retry')}</span>
          </th>
        </tr>
      </thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.id} className={r.status === RequestStatus.TransmissionError || r.status === RequestStatus.Abandoned ? 'row-warn' : ''}>
            <td>{dateTimeText(r.createdAt)}</td>
            <td>
              <SourceDocument type={r.sourceDocumentType} id={r.sourceDocumentId} attempt={r.sourceAttempt} />
            </td>
            <td>
              <span className={REQUEST_STATUS_PILL[r.status] ?? 'pill'}>{t(REQUEST_STATUS_KEY[r.status] ?? 'intg.spv.reqStatus.1')}</span>
            </td>
            <td>{r.uploadIndex ?? '—'}</td>
            <td className="num">{r.attempts}</td>
            <td>{r.nextAttemptAt == null ? '—' : dateTimeText(r.nextAttemptAt)}</td>
            <td className="small">{r.lastError ?? '—'}</td>
            <td>
              {canRetry && r.status === RequestStatus.TransmissionError && (
                <button type="button" className="btn small" disabled={busy} onClick={() => onRetry(r)}>
                  {t('intg.spv.retry')}
                </button>
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
