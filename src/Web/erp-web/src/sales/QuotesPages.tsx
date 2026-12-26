import { decimalOf } from '../format/money';
import { useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { downloadFile } from '../api/download';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useDocumentForms } from '../components/useActionForm';
import { useDocumentVersion, type DocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useKeptTabs } from '../components/useKeptTabs';
import { useLeave } from '../components/useLeave';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { ApprovalPanel, ReasonForm, RevisionsPanel, SendForm, TotalsRow, useRunner } from './DocumentParts';
import { DocumentForm } from './DocumentForm';
import { OrderPricingPanel } from './OrderPricingPanel';
import {
  DocType,
  LineKind,
  QUOTE_PILL,
  QUOTE_VIEWS,
  QuoteStatus,
  ReasonKind,
  acceptRowsOf,
  docKeys,
  docLabel,
  docsApi,
  draftOfQuote,
  newDraft,
  quoteStatusKey,
  quoteViewFilter,
  snapshotOfQuote,
  toggleAccept,
  totalsByCurrency,
  useQuote,
  useQuotes,
  type AcceptRow,
  type QuoteDetail,
  type QuoteViewKey,
} from './documentsApi';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';

const label = (number: string | null | undefined, id: number) => docLabel('OV', number, id);
const totalsText = (rows: readonly { currencyCode: string; netAmount: string }[]) =>
  totalsByCurrency(rows)
    .map((x) => `${moneyText(x.amount)} ${x.currency}`)
    .join(' + ');

/**
 * Vânzări › Oferte (02.03, V3 3.1–3.3; macheta v3-01): ofertele cu starea, valoarea principală și maximă, valabilitatea, „expiră curând” și
 * „fără răspuns”; vederile pe stări și căutarea după număr, client sau referința cererii.
 */
export function QuotesPage() {
  const navigate = useNavigate();
  const canEdit = useCurrentUser().data?.permissions.includes('Sales.Quote.Edit') ?? false;
  const [view, setView] = useState<QuoteViewKey>('all');
  const [search, setSearch] = useState('');
  const quotes = useQuotes({ ...quoteViewFilter(view), ...(search.trim() === '' ? {} : { search: search.trim() }) });
  const expiring = useQuotes({ expiringSoon: true });
  const unanswered = useQuotes({ unanswered: true });
  const pending = useQuotes({ status: QuoteStatus.pending });
  const rows = quotes.data ?? [];

  const kpi = (key: QuoteViewKey, list: readonly { currencyCode: string; netAmount: string }[] | undefined, tone?: string) => (
    <button type="button" className={`kpi link-card ${tone ?? ''}`} aria-pressed={view === key} onClick={() => setView(key)}>
      <span className="kpi-label">{t(`sales.quote.view.${key}` as TextKey)}</span>
      <span className="kpi-value">{list?.length ?? '…'}</span>
      <span className="muted small">{list === undefined || list.length === 0 ? '—' : totalsText(list)}</span>
    </button>
  );

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesQuotes')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesQuotes')}</h1>
          <div className="sub2">{t('sales.quote.subtitle')}</div>
        </div>
        {canEdit && (
          <div className="actions">
            <Link className="btn primary" to="/vanzari/oferte/nou">
              {t('sales.quote.new')}
            </Link>
          </div>
        )}
      </div>
      <div className="kpi-row">
        {kpi('toApprove', pending.data, (pending.data?.length ?? 0) > 0 ? 'warn' : undefined)}
        {kpi('expiring', expiring.data, (expiring.data?.length ?? 0) > 0 ? 'warn' : undefined)}
        {kpi('unanswered', unanswered.data)}
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.quote.search')}
            aria-label={t('sales.quote.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            {QUOTE_VIEWS.map((key) => (
              <button key={key} type="button" className={view === key ? 'chip on' : 'chip'} aria-pressed={view === key} onClick={() => setView(key)}>
                {t(`sales.quote.view.${key}` as TextKey)}
              </button>
            ))}
          </div>
        </div>
        {quotes.data === undefined &&
          (quotes.isError ? (
            <LoadError message={errorText(quotes.error)} onRetry={() => void quotes.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ))}
        {quotes.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.quote.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.quote.col.quote')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.agent')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col" className="num">
                  {t('sales.quote.col.net')}
                </th>
                <th scope="col" className="num">
                  {t('sales.quote.col.max')}
                </th>
                <th scope="col">{t('sales.quote.validUntil')}</th>
                <th scope="col">{t('sales.doc.col.signs')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/oferte/${r.id}`)}>
                  <td>
                    <button
                      type="button"
                      className="link-button"
                      onClick={(e) => {
                        e.stopPropagation();
                        void navigate(`/vanzari/oferte/${r.id}`);
                      }}
                    >
                      {label(r.number, r.id)}
                    </button>
                    {r.revision > 0 && <span className="muted small"> · rev. {r.revision}</span>}
                    <div className="muted small">
                      {dateText(r.docDate)}
                      {r.customerRfqRef == null ? '' : ` · ${r.customerRfqRef}`}
                    </div>
                  </td>
                  <td>
                    {r.partnerName}
                    {r.isProspect && <span className="pill off">{t('sales.quote.prospect')}</span>}
                  </td>
                  <td>{r.salesAgentName ?? '—'}</td>
                  <td>
                    <span className={QUOTE_PILL[r.status] ?? 'pill'}>{t(quoteStatusKey(r.status))}</span>
                  </td>
                  <td className="num">
                    {moneyText(r.netAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                  <td className="num">{Number(r.maxNetAmount) === Number(r.netAmount) ? '' : moneyText(r.maxNetAmount)}</td>
                  <td>{dateText(r.validUntil)}</td>
                  <td className="small">
                    {r.expiringSoon && <span className="pill warn">{t('sales.quote.expiresIn', { count: r.daysToExpiry ?? 0 })}</span>}
                    {r.daysWithoutAnswer != null && r.daysWithoutAnswer > 0 && (
                      <span className="pill">{t('sales.quote.noAnswer', { count: r.daysWithoutAnswer })}</span>
                    )}
                    {r.nextFollowUpDate != null && <span className="muted"> {t('sales.quote.followUp', { date: dateText(r.nextFollowUpDate) })}</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.quote.listNote')}</p>
      </section>
    </div>
  );
}

function useQuoteId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

/** Incarcarea ofertei din adresa, comuna fisei si ecranelor ei (editare, revizie). */
function QuoteScreen({ crumb, children }: { readonly crumb?: TextKey; readonly children: (q: QuoteDetail) => ReactNode }) {
  const id = useQuoteId();
  const quote = useQuote(id);
  if (id === undefined)
    return (
      <div className="page">
        <p className="muted">{t('sales.doc.notFound')}</p>
      </div>
    );
  if (quote.data === undefined) {
    return (
      <div className="page">
        {quote.isError ? (
          <LoadError message={errorText(quote.error)} onRetry={() => void quote.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  }
  const h = quote.data.header;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/oferte">{t('menu.salesQuotes')}</Link> ›{' '}
        {crumb === undefined ? (
          label(h.number, h.id)
        ) : (
          <>
            <Link to={`/vanzari/oferte/${h.id}`}>{label(h.number, h.id)}</Link> › {t(crumb)}
          </>
        )}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.quote.heading', { number: label(h.number, h.id) })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={QUOTE_PILL[h.status] ?? 'pill'}>{t(quoteStatusKey(h.status))}</span>
            {h.kind === 2 && <span className="pill info">{t('sales.quote.kind.2')}</span>}
          </div>
        </div>
      </div>
      {children(quote.data)}
    </div>
  );
}

export function NewQuotePage() {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/oferte">{t('menu.salesQuotes')}</Link> › {t('sales.quote.new')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.quote.new')}</h1>
          <div className="sub2">{t('sales.quote.editSubtitle')}</div>
        </div>
      </div>
      <DocumentForm mode="quote" initial={newDraft(todayIso())} />
    </div>
  );
}

const editable = (status: number) => status === QuoteStatus.draft || status === QuoteStatus.approved;
const revisable = (status: number) =>
  status === QuoteStatus.sent || status === QuoteStatus.accepted || status === QuoteStatus.expired || status === QuoteStatus.lost;

export function EditQuotePage() {
  return (
    <QuoteScreen crumb="sales.doc.edit">
      {(q) =>
        editable(q.header.status) ? (
          <DocumentForm key={q.header.rowVersion} mode="quote" initial={draftOfQuote(q)} />
        ) : (
          <p className="banner warn">{t('sales.quote.editLocked')}</p>
        )
      }
    </QuoteScreen>
  );
}

export function ReviseQuotePage() {
  return (
    <QuoteScreen crumb="sales.doc.revise">
      {(q) =>
        revisable(q.header.status) ? (
          <DocumentForm key={q.header.rowVersion} mode="quote" initial={draftOfQuote(q)} revise />
        ) : (
          <p className="banner warn">{t('sales.quote.reviseLocked')}</p>
        )
      }
    </QuoteScreen>
  );
}

type Tab = 'lines' | 'pricing' | 'sends' | 'revisions' | 'trail';
type Action = 'send' | 'accept' | 'lost' | 'cancel' | 'order';

/** Fisa ofertei (v3-02): valorile, liniile cu alternative si optionale, trimiterile, reviziile, aprobarea si actiunile starii curente. */
export function QuotePage() {
  return <QuoteScreen>{(q) => <QuoteBody key={q.header.id} quote={q} />}</QuoteScreen>;
}

function QuoteBody({ quote }: { readonly quote: QuoteDetail }) {
  const h = quote.header;
  const leave = useLeave();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run, download } = useRunner(h.rowVersion);
  const [tab, setTab] = useState<Tab>('lines');
  const keeps = useKeptTabs(tab, ['pricing']);
  const { form: action, round, show: setAction, leaveForms } = useDocumentForms<Action>();
  /** Oferta acceptata, a carei comanda nu s-a creat: referinta si data trec in formularul comenzii. */
  const [accepted, setAccepted] = useState<OrderReference | undefined>();
  const current = useMemo(() => snapshotOfQuote(quote), [quote]);
  const s = h.status;
  const canEdit = can('Sales.Quote.Edit');
  const done = () => setAction(undefined);
  const open = (next: Action) => {
    if (next === action) return;
    leaveForms(next, () => setAccepted(undefined));
  };

  return (
    <>
      <section className="card order-head">
        <TotalsRow
          items={[
            { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
            { label: t('sales.doc.vat'), value: h.vatAmount },
            { label: t('sales.doc.total'), value: h.totalAmount },
            { label: t('sales.quote.col.max'), value: h.maxNetAmount },
          ]}
        />
        <p className="muted small">
          {t('sales.quote.meta', {
            transaction: h.transactionCode,
            date: dateText(h.docDate),
            valid: dateText(h.validUntil),
            term: h.paymentTermDays,
            list: h.priceListCode ?? '—',
            priceDate: dateText(h.priceDate),
          })}
          {h.revision > 0 && ` · rev. ${h.revision}`}
          {h.customerRfqRef != null && ` · ${t('sales.quote.rfqRef')}: ${h.customerRfqRef}`}
          {h.tentativeReserve && ` · ${t('sales.quote.tentativeReserve')}`}
        </p>
        {h.lostReasonName != null && (
          <p className="banner error">{t('sales.quote.lostBecause', { reason: h.lostReasonName, competitor: h.competitorName ?? '—' })}</p>
        )}
        {h.cancelledAt != null && <p className="banner error">{t('sales.quote.cancelled', { note: h.cancelNote ?? '' })}</p>}
        {h.acceptedAt != null && (
          <p className="banner ok">
            {t('sales.quote.acceptedOn', { date: dateText(h.acceptedAt), by: h.acceptedByContact ?? '—', ref: h.acceptanceRef ?? '—' })}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          {editable(s) && canEdit && (
            <Link className="btn" to={`/vanzari/oferte/${h.id}/editeaza`}>
              {t('sales.doc.edit')}
            </Link>
          )}
          {s === QuoteStatus.draft && canEdit && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      tracked(() => docsApi.submitQuote(h.id, version)),
                      (r) => t(r.status === QuoteStatus.pending ? 'sales.quote.sentToApproval' : 'sales.quote.approvedNow'),
                    ),
                )
              }
            >
              {t('sales.quote.submit')}
            </button>
          )}
          {s === QuoteStatus.draft && h.number == null && canEdit && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  undefined,
                  () =>
                    void run(
                      () => docsApi.deleteQuote(h.id, version),
                      t('sales.doc.deleted'),
                      () => leave('/vanzari/oferte'),
                    ),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          )}
          {(s === QuoteStatus.approved || s === QuoteStatus.sent) && can('Sales.Quote.Send') && (
            <button type="button" className={s === QuoteStatus.approved ? 'btn primary' : 'btn'} disabled={busy} onClick={() => open('send')}>
              {t(s === QuoteStatus.sent ? 'sales.doc.resend' : 'sales.doc.send')}
            </button>
          )}
          {s === QuoteStatus.sent && canEdit && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => open('accept')}>
              {t('sales.quote.accept')}
            </button>
          )}
          {(s === QuoteStatus.sent || s === QuoteStatus.accepted) && can('Sales.Order.Edit') && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('order')}>
              {t('sales.quote.toOrder')}
            </button>
          )}
          {revisable(s) && canEdit && (
            <Link className="btn" to={`/vanzari/oferte/${h.id}/revizie`}>
              {t('sales.doc.revise')}
            </Link>
          )}
          {s === QuoteStatus.sent && canEdit && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('lost')}>
              {t('sales.quote.lost')}
            </button>
          )}
          {h.number != null && s !== QuoteStatus.cancelled && s !== QuoteStatus.closed && s !== QuoteStatus.accepted && can('Sales.Quote.Cancel') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => open('cancel')}>
              {t('sales.doc.cancel')}
            </button>
          )}
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => void download(() => downloadFile(`/api/sales/quotes/${h.id}/pdf`, {}, `Oferta ${h.number ?? h.id}.pdf`), t('sales.doc.pdfDone'))}
          >
            {t('sales.doc.pdf')}
          </button>
        </div>
        {action === 'send' && (
          <SendForm
            defaultRecipient={h.quoteEmail}
            busy={busy}
            onCancel={done}
            onSend={(channel, recipient) =>
              void run(
                tracked(() => docsApi.sendQuote(h.id, channel, recipient, version)),
                t('sales.doc.sent'),
                done,
              )
            }
          />
        )}
        {action === 'lost' && (
          <ReasonForm
            kind={ReasonKind.quoteLost}
            title={t('sales.quote.lostReason')}
            action={t('sales.quote.lost')}
            busy={busy}
            onCancel={done}
            extra={(note, setNote) => (
              <label className="stacked">
                {t('sales.quote.competitor')}
                <input className="cell-input" value={note} maxLength={150} onChange={(e) => setNote(e.target.value)} />
              </label>
            )}
            onSubmit={(reasonId, note) =>
              void run(
                tracked(() => docsApi.loseQuote(h.id, reasonId, note.trim() === '' ? null : note.trim(), null, version)),
                t('sales.quote.markedLost'),
                done,
              )
            }
          />
        )}
        {action === 'cancel' && (
          <ReasonForm
            kind={ReasonKind.cancel}
            title={t('sales.doc.cancelReason')}
            action={t('sales.doc.cancel')}
            danger
            busy={busy}
            onCancel={done}
            onSubmit={(reasonId, note) =>
              void run(
                tracked(() => docsApi.cancelQuote(h.id, reasonId, note.trim() === '' ? null : note.trim(), version)),
                t('sales.doc.cancelledDone'),
                done,
              )
            }
          />
        )}
        {action === 'order' && <OrderFromQuoteForm quoteId={h.id} initial={accepted} busy={busy} run={run} onCancel={done} />}
      </section>

      {action === 'accept' && (
        <AcceptForm
          quote={quote}
          version={version}
          tracked={tracked}
          onDone={done}
          onOrderFailed={(reference) => {
            setAccepted(reference);
            setAction('order');
          }}
        />
      )}

      <ApprovalPanel
        documentType={DocType.quote}
        id={h.id}
        partnerId={h.partnerId}
        rowVersion={version}
        tracked={tracked}
        leaveForms={(work) => leaveForms(undefined, work)}
        pending={s === QuoteStatus.pending}
        requiredLevel={null}
        canDecide={can('Sales.Approval.Value') && h.createdBy !== user.data?.userId}
      />

      <section className="card">
        <div className="tabs" role="tablist">
          {(['lines', 'pricing', 'sends', 'revisions', 'trail'] as const).map((id) => (
            <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
              {t(`sales.doc.tab.${id}` as TextKey)}
              {id === 'lines' && ` (${quote.lines.length})`}
              {id === 'sends' && ` (${quote.sends.length})`}
            </button>
          ))}
        </div>
        <div className="tab-body">
          {tab === 'lines' && <QuoteLinesTable quote={quote} />}
          {keeps('pricing') && (
            <div hidden={tab !== 'pricing'}>
              <OrderPricingPanel
                key={round}
                quote
                orderId={h.id}
                version={version}
                tracked={tracked}
                canJustify={(s === QuoteStatus.draft || s === QuoteStatus.approved || s === QuoteStatus.sent) && canEdit}
              />
            </div>
          )}
          {tab === 'sends' &&
            (quote.sends.length === 0 ? (
              <p className="muted">{t('sales.doc.noSends')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.doc.sentAt')}</th>
                    <th scope="col">{t('sales.doc.channel')}</th>
                    <th scope="col">{t('sales.doc.recipient')}</th>
                    <th scope="col">{t('sales.doc.sentBy')}</th>
                    <th scope="col" className="num">
                      rev.
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {quote.sends.map((x) => (
                    <tr key={x.id}>
                      <td>{dateText(x.sentAt, true)}</td>
                      <td>{t(`sales.doc.channel.${x.channel}` as TextKey)}</td>
                      <td>{x.recipient ?? '—'}</td>
                      <td>{x.sentByName}</td>
                      <td className="num">{x.revision}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))}
          {tab === 'revisions' && <RevisionsPanel documentType={DocType.quote} id={h.id} current={current} />}
          {tab === 'trail' && <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.Quote', documentId: h.id }} />}
        </div>
      </section>
    </>
  );
}

function QuoteLinesTable({ quote }: { readonly quote: QuoteDetail }) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">#</th>
          <th scope="col">{t('sales.doc.col.item')}</th>
          <th scope="col" className="num">
            {t('sales.doc.col.qty')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.listPrice')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.price')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.discount')}
          </th>
          <th scope="col" className="num">
            {t('sales.doc.col.value')}
          </th>
          <th scope="col">{t('sales.doc.col.group')}</th>
          <th scope="col">{t('sales.doc.col.deliveries')}</th>
        </tr>
      </thead>
      <tbody>
        {quote.lines.map((l) =>
          l.kind === LineKind.text ? (
            <tr key={l.id}>
              <td>{l.lineNo}</td>
              <td colSpan={8} className="muted">
                {l.description}
              </td>
            </tr>
          ) : (
            <tr key={l.id} className={l.isOptional || !l.isPrincipal ? 'muted' : ''}>
              <td>{l.lineNo}</td>
              <td>
                {l.variantCode} · {l.variantName}
                {l.customerItemCode != null && <div className="muted small">{t('sales.doc.customerCode', { code: l.customerItemCode })}</div>}
                {l.isAccepted === true && <span className="pill ok">{t('sales.quote.lineAccepted')}</span>}
              </td>
              <td className="num">
                {numberText(l.qty)} {l.uomCode}
              </td>
              <td className="num">{moneyText(l.listPrice)}</td>
              <td className="num">
                {moneyText(l.unitPrice)}
                {l.isPriceOverridden && <span className="pill warn">{t('sales.doc.manualPrice')}</span>}
              </td>
              <td className="num">{Number(l.manualDiscountPct) === 0 ? '' : `${numberText(l.manualDiscountPct)} %`}</td>
              <td className="num">{moneyText(l.netAmount)}</td>
              <td>
                {l.alternativeGroup == null ? '' : `${l.alternativeGroup}${l.isPrincipal ? ' ★' : ''}`}
                {l.isOptional && <span className="pill off">{t('sales.doc.col.optional')}</span>}
              </td>
              <td className="small">
                {l.schedules.map((x) => `${dateText(x.requestedDate)} × ${numberText(x.qty)}`).join(', ')}
                {l.leadTimeText != null && ` · ${l.leadTimeText}`}
              </td>
            </tr>
          ),
        )}
      </tbody>
    </table>
  );
}

/** Referinta clientului si data ei, cu care se face comanda. */
interface OrderReference {
  readonly reference: string;
  readonly date: string;
}

/** Acceptarea ofertei (v3-03): liniile bifate (o alternativa pe grup), cantitatea acceptata, cine a acceptat si referinta clientului. */
function AcceptForm({
  quote,
  version,
  tracked,
  onDone,
  onOrderFailed,
}: DocumentVersion & {
  readonly quote: QuoteDetail;
  readonly onDone: () => void;
  /** Acceptarea s-a salvat, dar comanda nu: se reia numai comanda. */
  readonly onOrderFailed: (reference: OrderReference) => void;
}) {
  const h = quote.header;
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { busy, error, run } = useRunner();
  const [rows, setRows] = useState<AcceptRow[]>(() => acceptRowsOf(quote.lines));
  const [acceptedAt, setAcceptedAt] = useState(todayIso());
  const [by, setBy] = useState('');
  const [reference, setReference] = useState('');
  const guard = useDraftGuard([rows, acceptedAt, by, reference]);
  const lines = new Map(quote.lines.map((l) => [l.id, l]));
  const invalid = rows.every((r) => !r.accepted) || rows.some((r) => r.accepted && (Number.isNaN(parseNumber(r.qty)) || parseNumber(r.qty) <= 0));
  const body = () => ({
    id: h.id,
    acceptedAt,
    acceptedByContact: by.trim() === '' ? null : by.trim(),
    acceptanceRef: reference.trim() === '' ? null : reference.trim(),
    lines: rows.map((r) => ({ lineId: r.lineId, isAccepted: r.accepted, acceptedQty: r.accepted ? decimalOf(parseNumber(r.qty)) : null })),
    rowVersion: version,
  });
  const acceptAndOrder = async () => {
    await tracked(() => docsApi.acceptQuote(body()))();
    try {
      return await docsApi.orderFromQuote(h.id, reference.trim() === '' ? null : reference.trim(), acceptedAt);
    } catch (e) {
      // Oferta e deja acceptata: o noua apasare ar trimite acceptarea inca o data, cu versiunea veche.
      guard.markClean();
      onOrderFailed({ reference: reference.trim(), date: acceptedAt });
      await queryClient.invalidateQueries({ queryKey: docKeys.all });
      throw e;
    }
  };
  return (
    <section className="card" aria-labelledby="accept-title">
      <h2 id="accept-title">{t('sales.quote.acceptTitle')}</h2>
      <div className="grid g3">
        <label className="stacked">
          {t('sales.quote.acceptedAt')}
          <DateInput value={acceptedAt} required onChange={setAcceptedAt} aria-label={t('sales.quote.acceptedAt')} />
        </label>
        <label className="stacked">
          {t('sales.quote.acceptedBy')}
          <input className="cell-input" value={by} maxLength={150} onChange={(e) => setBy(e.target.value)} />
        </label>
        <label className="stacked">
          {t('sales.order.customerRef')}
          <input className="cell-input" value={reference} maxLength={60} onChange={(e) => setReference(e.target.value)} />
        </label>
      </div>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('sales.quote.acceptCol')}</th>
            <th scope="col">{t('sales.doc.col.item')}</th>
            <th scope="col">{t('sales.doc.col.group')}</th>
            <th scope="col" className="num">
              {t('sales.quote.offered')}
            </th>
            <th scope="col" className="num">
              {t('sales.quote.acceptedQty')}
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const l = lines.get(r.lineId);
            return (
              <tr key={r.lineId}>
                <td>
                  <input
                    type={r.group === null ? 'checkbox' : 'radio'}
                    name={r.group === null ? undefined : `group-${r.group}`}
                    checked={r.accepted}
                    aria-label={t('sales.quote.acceptCol')}
                    onChange={(e) => setRows(toggleAccept(rows, r.lineId, e.target.checked))}
                    onClick={() => {
                      if (r.group !== null && r.accepted) setRows(toggleAccept(rows, r.lineId, false));
                    }}
                  />
                </td>
                <td>
                  {l?.variantCode} · {l?.variantName}
                  {l?.isOptional === true && <span className="pill off">{t('sales.doc.col.optional')}</span>}
                </td>
                <td>{r.group ?? ''}</td>
                <td className="num">
                  {numberText(l?.qty)} {l?.uomCode}
                </td>
                <td className="num">
                  <input
                    className="cell-input num narrow"
                    inputMode="decimal"
                    value={r.qty}
                    disabled={!r.accepted}
                    aria-label={t('sales.quote.acceptedQty')}
                    onChange={(e) => setRows(rows.map((x) => (x.lineId === r.lineId ? { ...x, qty: e.target.value } : x)))}
                  />
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="muted small">{t('sales.quote.acceptHelp')}</p>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn"
          disabled={busy || invalid}
          onClick={() =>
            void run(
              tracked(() => docsApi.acceptQuote(body())),
              t('sales.quote.accepted'),
              onDone,
            )
          }
        >
          {t('sales.quote.acceptOnly')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || invalid}
          onClick={() =>
            void run(acceptAndOrder, t('sales.quote.orderCreated'), (saved) => {
              guard.markClean();
              void navigate(`/vanzari/comenzi/${saved.id}`);
            })
          }
        >
          {t('sales.quote.acceptAndOrder')}
        </button>
      </div>
    </section>
  );
}

function OrderFromQuoteForm({
  quoteId,
  initial,
  busy,
  run,
  onCancel,
}: {
  readonly quoteId: number;
  readonly initial: OrderReference | undefined;
  readonly busy: boolean;
  readonly run: ReturnType<typeof useRunner>['run'];
  readonly onCancel: () => void;
}) {
  const navigate = useNavigate();
  const [reference, setReference] = useState(initial?.reference ?? '');
  const [date, setDate] = useState<string | null>(initial?.date ?? todayIso());
  const guard = useDraftGuard([reference, date]);
  return (
    <div className="banner info reason-form">
      <div className="grid g3">
        <label className="stacked">
          {t('sales.order.customerRef')}
          <input className="cell-input" value={reference} maxLength={60} onChange={(e) => setReference(e.target.value)} />
        </label>
        <label className="stacked">
          {t('sales.order.customerRefDate')}
          <DateInput value={date} onChange={(v) => setDate(v === '' ? null : v)} aria-label={t('sales.order.customerRefDate')} />
        </label>
      </div>
      <p className="muted small">{t('sales.quote.toOrderHelp')}</p>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy}
          onClick={() =>
            void run(
              () => docsApi.orderFromQuote(quoteId, reference.trim() === '' ? null : reference.trim(), date),
              t('sales.quote.orderCreated'),
              (saved) => {
                guard.markClean();
                void navigate(`/vanzari/comenzi/${saved.id}`);
              },
            )
          }
        >
          {t('sales.quote.toOrder')}
        </button>
      </div>
    </div>
  );
}
