import { useState, useRef } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useDebounced } from '../components/useDebounced';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { Pager } from '../partners/PartnersPage';
import { GroupInvoiceMatches } from '../fixedAssets/GroupTransferPanels';
import { CreditNotePanel } from './CreditNotePanel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { InvoiceTradePanel } from './ImportPages';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import {
  BLOCK_REASON_LABEL,
  CREDIT_REASON_LABEL,
  INBOX_STATUS_LABEL,
  INBOX_STATUS_PILL,
  INVOICE_KIND_LABEL,
  INVOICE_STATUS_LABEL,
  INVOICE_STATUS_PILL,
  InvoiceStatus,
  LINE_KIND_LABEL,
  MATCH_DECISION_LABEL,
  MATCH_RESULT_LABEL,
  SERVICE_LINE_KINDS,
  fileToBase64,
  invoiceApi,
  invoiceKeys,
  invoiceLabel,
  lastPage,
  needsDecision,
  useInbox,
  useInboxItem,
  useInvoice,
  useInvoices,
} from './invoicesApi';
import { LoadError } from '../components/LoadError';

/** Rulează o acțiune: eroarea în banner, notificarea la reușită, datele facturilor reîncărcate. */
function useRunner() {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const run = async <T,>(work: () => Promise<T>, done: string, after?: (result: T) => void) => {
    if (running.current) return;
    running.current = true;
    setError(undefined);
    setBusy(true);
    try {
      const result = await work();
      await queryClient.invalidateQueries({ queryKey: invoiceKeys.all });
      notify(done);
      after?.(result);
    } catch (e) {
      setError(problemText(e));
    } finally {
      running.current = false;
      setBusy(false);
    }
  };
  return { run, error, busy };
}

/**
 * Inbox-ul e-Factura (02.04, A5 4.1, ecranul a5-01): încărcarea manuală a XML-ului sau a arhivei ZIP din SPV, elementele de lucru cu furnizorul, totalul și starea potrivirii;
 * detaliul elementului ales arată liniile cu articolul găsit și sursa propusă, apoi înregistrarea ca factură, reluarea potrivirii sau ignorarea cu motiv.
 */
export function InboxPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('element') ?? '') || undefined;
  const inbox = useInbox();
  const item = useInboxItem(selected);
  const navigate = useNavigate();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const canProcess = permissions.includes('Purch.Inbox.Process');
  const { run, error, busy } = useRunner();
  const [reason, setReason] = useState('');

  const upload = async (file: File | undefined) => {
    if (file === undefined) return;
    await run(
      async () => invoiceApi.importFile(file.name, await fileToBase64(file)),
      t('purch.inbox.imported'),
      (result) => {
        if (result.created.length > 0) setParams({ element: String(result.created[0]) });
      },
    );
  };

  const detail = item.data;
  const h = detail?.header;
  const open = h !== undefined && (h.status === 1 || h.status === 2 || h.status === 3);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/facturi">{t('menu.invoices.purch')}</Link> › {t('menu.inbox.purch')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.inbox.title')}</h1>
          <div className="sub2">{t('purch.inbox.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        {canProcess && (
          <label className="field">
            <span>{t('purch.inbox.upload')}</span>
            <input
              type="file"
              accept=".xml,.zip,application/xml,text/xml,application/zip"
              disabled={busy}
              onChange={(e) => {
                void upload(e.target.files?.[0]);
                e.target.value = '';
              }}
            />
          </label>
        )}
        <ErrorBanner message={error} />
        {inbox.data === undefined ? (
          inbox.isError ? (
            <LoadError message={problemText(inbox.error)} onRetry={() => void inbox.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : inbox.data.length === 0 ? (
          <p className="muted">{t('purch.inbox.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.invoice.col.supplierDoc')}</th>
                <th scope="col">{t('purch.invoice.col.partner')}</th>
                <th scope="col">{t('purch.invoice.col.date')}</th>
                <th scope="col" className="num">
                  {t('purch.invoice.col.total')}
                </th>
                <th scope="col">{t('purch.invoice.col.status')}</th>
              </tr>
            </thead>
            <tbody>
              {inbox.data.map((r) => (
                <tr key={r.id} className={r.id === selected ? 'selected' : undefined}>
                  <td>
                    <button type="button" className="link" onClick={() => setParams({ element: String(r.id) })}>
                      {r.invoiceNo}
                    </button>
                  </td>
                  <td>
                    {r.partnerName ?? (
                      <span className="pill warn">{t('purch.inbox.newSupplier', { name: r.supplierName ?? r.supplierFiscalCode ?? '—' })}</span>
                    )}
                  </td>
                  <td>{isoToRo(r.issueDate)}</td>
                  <td className="num">
                    {moneyText(r.totalAmount)} {r.currencyCode}
                  </td>
                  <td>
                    <span className={INBOX_STATUS_PILL[r.status] ?? 'pill'}>{t(INBOX_STATUS_LABEL[r.status] ?? 'purch.inbox.status.1')}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {detail !== undefined && h !== undefined && (
        <section className="card" aria-label={t('purch.inbox.detail', { number: h.invoiceNo })}>
          <h2>
            {t('purch.inbox.detail', { number: h.invoiceNo })}{' '}
            <span className={INBOX_STATUS_PILL[h.status] ?? 'pill'}>{t(INBOX_STATUS_LABEL[h.status] ?? 'purch.inbox.status.1')}</span>
          </h2>
          <p className="muted small">
            {t('purch.inbox.meta', {
              index: h.spvIndexNo,
              supplier: h.partnerName ?? h.supplierName ?? '—',
              fiscal: h.supplierFiscalCode ?? '—',
              date: isoToRo(h.issueDate),
            })}
            {detail.despatchReference !== null && <> · {t('purch.inbox.despatch', { ref: detail.despatchReference })}</>}
            {detail.orderReference !== null && <> · {t('purch.inbox.order', { ref: detail.orderReference })}</>}
            {detail.statusReason !== null && <> · {detail.statusReason}</>}
          </p>
          {h.invoiceId !== null && (
            <p>
              <Link to={`/achizitii/facturi/${h.invoiceId}`}>{t('purch.inbox.openInvoice', { number: h.invoiceNumber ?? h.invoiceNo })}</Link>
            </p>
          )}
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">{t('purch.inbox.col.supplierItem')}</th>
                <th scope="col" className="num">
                  {t('purch.invoice.col.qty')}
                </th>
                <th scope="col" className="num">
                  {t('purch.invoice.col.price')}
                </th>
                <th scope="col">{t('purch.inbox.col.item')}</th>
                <th scope="col">{t('purch.inbox.col.source')}</th>
              </tr>
            </thead>
            <tbody>
              {detail.lines.map((l) => (
                <tr key={l.id}>
                  <td>{l.lineNo}</td>
                  <td>
                    {l.name} <span className="muted small">{l.sellerItemCode ?? l.gtin ?? ''}</span>
                  </td>
                  <td className="num">
                    {qtyText(l.qty)} {l.uneceCode ?? ''}
                  </td>
                  <td className="num">{priceText(l.unitPrice)}</td>
                  <td>
                    {l.itemVariantId === null ? (
                      <span className="pill warn">{t('purch.inbox.unmatched')}</span>
                    ) : (
                      <>
                        <strong>{l.variantCode}</strong> {l.variantName}{' '}
                        <span className={l.confidence === 2 ? 'pill ok' : 'pill info'}>
                          {t(l.confidence === 2 ? 'purch.inbox.certain' : 'purch.inbox.probable')}
                        </span>
                      </>
                    )}
                  </td>
                  <td>{l.sourceNumber ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {open && canProcess && (
            <div className="actions">
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() =>
                  void run(
                    () => invoiceApi.registerInbox(h.id),
                    t('purch.inbox.registered'),
                    (saved) => void navigate(`/achizitii/facturi/${saved.id}`),
                  )
                }
              >
                {t('purch.inbox.act.register')}
              </button>
              <button type="button" className="btn" disabled={busy} onClick={() => void run(() => invoiceApi.refreshInbox(h.id), t('purch.inbox.refreshed'))}>
                {t('purch.inbox.act.refresh')}
              </button>
              <input
                className="cell-input"
                aria-label={t('purch.inbox.ignoreReason')}
                placeholder={t('purch.inbox.ignoreReason')}
                value={reason}
                onChange={(e) => setReason(e.target.value)}
              />
              <button
                type="button"
                className="btn danger"
                disabled={busy || reason.trim() === ''}
                onClick={() =>
                  void run(
                    () => invoiceApi.ignoreInbox(h.id, reason, false),
                    t('purch.inbox.ignored'),
                    () => setReason(''),
                  )
                }
              >
                {t('purch.inbox.act.ignore')}
              </button>
            </div>
          )}
        </section>
      )}
    </div>
  );
}

const VIEWS = [
  { key: 'all', label: 'purch.invoice.view.all', status: undefined },
  { key: 'draft', label: 'purch.invoice.view.draft', status: InvoiceStatus.draft },
  { key: 'approval', label: 'purch.invoice.view.approval', status: InvoiceStatus.inApproval },
  { key: 'validated', label: 'purch.invoice.view.validated', status: InvoiceStatus.validated },
] as const;

/**
 * Facturile de furnizor (A5, ecranul a5-05): registrul pe pagini, citit de pe server, pe stări, cu blocarea la plată și căutare după număr, numărul furnizorului
 * sau furnizor; inbox-ul e-Factura e la un clic.
 */
export function InvoicesPage() {
  const [view, setView] = useState<(typeof VIEWS)[number]['key']>('all');
  const [blockedOnly, setBlockedOnly] = useState(false);
  const [search, setSearch] = useState('');
  const debounced = useDebounced(search);
  const status = VIEWS.find((v) => v.key === view)?.status;
  // Schimbarea filtrului sau a căutării readuce prima pagină (pagina ține minte filtrul pentru care a fost aleasă).
  const filterKey = JSON.stringify([view, blockedOnly, debounced]);
  const [paging, setPaging] = useState({ key: filterKey, page: 1 });
  const page = paging.key === filterKey ? paging.page : 1;
  const invoices = useInvoices({ status, blockedOnly, search: debounced, page });
  const rows = invoices.data?.rows ?? [];
  // Pagina cerută a rămas dincolo de capăt (facturi ieșite din filtru între timp): se revine la ultima care există, cu rândurile vechi pe ecran până vine ea.
  const total = invoices.isPlaceholderData ? undefined : invoices.data?.total;
  if (total !== undefined && page > lastPage(total)) setPaging({ key: filterKey, page: lastPage(total) });
  const filtered = view !== 'all' || blockedOnly || debounced.trim() !== '';
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.invoices.purch')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.invoice.list.title')}</h1>
          <div className="sub2">{t('purch.invoice.list.subtitle')}</div>
        </div>
        <div className="actions">
          <Link className="btn" to="/achizitii/facturi/inbox">
            {t('menu.inbox.purch')}
          </Link>
        </div>
      </div>
      <section className="card">
        <div className="actions" role="group" aria-label={t('purch.invoice.list.views')}>
          {VIEWS.map((v) => (
            <button key={v.key} type="button" className={view === v.key ? 'btn primary' : 'btn'} aria-pressed={view === v.key} onClick={() => setView(v.key)}>
              {t(v.label)}
            </button>
          ))}
          <label className="check">
            <input type="checkbox" checked={blockedOnly} onChange={(e) => setBlockedOnly(e.target.checked)} /> {t('purch.invoice.view.blocked')}
          </label>
        </div>
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            maxLength={100}
            placeholder={t('purch.invoice.list.search')}
            aria-label={t('purch.invoice.list.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        {invoices.data === undefined ? (
          invoices.isError ? (
            <LoadError message={problemText(invoices.error)} onRetry={() => void invoices.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : invoices.data.total === 0 ? (
          <p className="muted">{t(filtered ? 'purch.invoice.list.none' : 'purch.invoice.list.empty')}</p>
        ) : (
          <table className="simple" aria-busy={invoices.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('purch.invoice.col.number')}</th>
                <th scope="col">{t('purch.invoice.col.supplierDoc')}</th>
                <th scope="col">{t('purch.invoice.col.partner')}</th>
                <th scope="col">{t('purch.invoice.col.date')}</th>
                <th scope="col" className="num">
                  {t('purch.invoice.col.total')}
                </th>
                <th scope="col">{t('purch.invoice.col.status')}</th>
                <th scope="col">{t('purch.invoice.col.block')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/achizitii/facturi/${r.id}`}>{invoiceLabel(r.number, `#${r.id}`)}</Link>{' '}
                    <span className="muted small">{t(INVOICE_KIND_LABEL[r.docKind] ?? 'purch.invoice.kind.1')}</span>
                  </td>
                  <td>{r.supplierDocNo}</td>
                  <td>{r.partnerName}</td>
                  <td>{isoToRo(r.documentDate)}</td>
                  <td className="num">
                    {moneyText(r.totalAmount)} {r.currencyCode}
                  </td>
                  <td>
                    <span className={INVOICE_STATUS_PILL[r.status] ?? 'pill'}>{t(INVOICE_STATUS_LABEL[r.status] ?? 'purch.invoice.status.1')}</span>
                  </td>
                  <td>
                    {r.paymentBlockReason === null || r.paymentBlockReason === undefined ? (
                      '—'
                    ) : (
                      <span className="pill bad">{t(BLOCK_REASON_LABEL[r.paymentBlockReason] ?? 'purch.invoice.block.4')}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {invoices.data !== undefined && invoices.data.total > 0 && (
          <Pager page={page} total={invoices.data.total} onPage={(next) => setPaging({ key: filterKey, page: next })} />
        )}
      </section>
    </div>
  );
}

/**
 * Fișa facturii de furnizor (A5, ecranele a5-06, a5-02, a5-04): antetul cu furnizorul, numărul furnizorului, datele, e-Factura și tranzacția; liniile cu sursa și rezultatul
 * potrivirii, cu decizia pe diferențe; TVA-ul pe cote și scadențele; validarea, aprobarea, blocarea la plată, stornarea internă și drumul documentului.
 */
export function InvoicePage() {
  const { id } = useParams();
  const invoiceId = Number(id);
  const valid = Number.isInteger(invoiceId) && invoiceId > 0;
  const detail = useInvoice(valid ? invoiceId : undefined);
  const navigate = useNavigate();
  const currentUser = useCurrentUser().data;
  const permissions = currentUser?.permissions ?? [];
  const { run, error, busy } = useRunner();
  const [reason, setReason] = useState('');
  // Asistentul notei de credit ține minte factura pe care a fost deschis: pe alt document (nota creată, stornarea) nu mai apare.
  const [creditingId, setCreditingId] = useState<number | null>(null);
  if (!valid)
    return (
      <div className="page">
        <p className="muted">{t('purch.invoice.notFound')}</p>
      </div>
    );
  if (detail.data === undefined)
    return (
      <div className="page">
        {detail.isError ? (
          <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  const invoice = detail.data;
  const h = invoice.header;
  const draft = h.status === InvoiceStatus.draft;
  const validated = h.status === InvoiceStatus.validated;
  const matches = invoice.matches ?? [];
  const label = invoiceLabel(h.number, h.supplierDocNo);
  const can = (p: string) => permissions.includes(p);
  // Nota de credit din factură (FS-FF): numai din factura sau factura de avans validată, nu din altă notă sau din stornarea internă.
  const canCredit = validated && h.docKind !== 3 && !h.isInternalReversal && can('Purch.Invoice.Edit');
  const crediting = canCredit && creditingId === h.id;

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/facturi">{t('menu.invoices.purch')}</Link> › {label}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.invoice.heading', { kind: t(INVOICE_KIND_LABEL[h.docKind] ?? 'purch.invoice.kind.1'), number: label })}</h1>
          <div className="sub2">
            {h.partnerName} · {h.supplierDocNo}{' '}
            <span className={INVOICE_STATUS_PILL[h.status] ?? 'pill'}>{t(INVOICE_STATUS_LABEL[h.status] ?? 'purch.invoice.status.1')}</span>{' '}
            {h.paymentBlockReason !== null && h.paymentBlockReason !== undefined && (
              <span className="pill bad">{t('purch.invoice.blocked', { reason: t(BLOCK_REASON_LABEL[h.paymentBlockReason] ?? 'purch.invoice.block.4') })}</span>
            )}
          </div>
        </div>
      </div>
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.invoice.net')}</span>
            <span className="kpi-value">
              {moneyText(h.netAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.invoice.vat')}</span>
            <span className="kpi-value">{moneyText(h.vatAmount)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.invoice.total')}</span>
            <span className="kpi-value">
              {moneyText(h.totalAmount)} {h.currencyCode}
            </span>
          </div>
        </div>
        <p className="muted small">
          {t('purch.invoice.meta', { date: isoToRo(h.documentDate), accounting: isoToRo(h.accountingDate), transaction: h.transactionCode })}
          {h.eInvoiceStatus === 4 && <> · {t('purch.invoice.spv', { index: h.eInvoiceIndexNo ?? '' })}</>}
          {h.isVatOnCollection && <> · {t('purch.invoice.vatOnCollection')}</>}
          {h.approvalStatus === 1 && <> · {t('purch.invoice.inApproval')}</>}
          {h.approvalStatus === 2 && <> · {t('purch.invoice.approved')}</>}
          {h.creditReason !== null && h.creditReason !== undefined && (
            <> · {t('purch.invoice.credit.reasonOf', { reason: t(CREDIT_REASON_LABEL[h.creditReason] ?? 'purch.invoice.credit.reason.1') })}</>
          )}
        </p>
        <ErrorBanner message={error} />
        <div className="actions">
          {(draft || h.status === InvoiceStatus.inApproval) && can('Purch.Invoice.Validate') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => invoiceApi.validate(h.id), t('purch.invoice.validated'))}
            >
              {t('purch.invoice.act.validate')}
            </button>
          )}
          {draft && can('Purch.Invoice.Edit') && h.approvalStatus !== 1 && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(() => invoiceApi.submit(h.id), t('purch.invoice.submitted'))}>
              {t('purch.invoice.act.submit')}
            </button>
          )}
          {h.approvalStatus === 1 && (
            <>
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => void run(() => invoiceApi.approve(h.id, 1, null), t('purch.invoice.approvedDone'))}
              >
                {t('purch.invoice.act.approve')}
              </button>
              <button
                type="button"
                className="btn"
                disabled={busy || reason.trim() === ''}
                onClick={() =>
                  void run(
                    () => invoiceApi.approve(h.id, 3, reason.trim()),
                    t('purch.invoice.rejectedDone'),
                    () => setReason(''),
                  )
                }
              >
                {t('purch.invoice.act.reject')}
              </button>
            </>
          )}
          {validated &&
            can('Purch.Invoice.DecideDifferences') &&
            (h.paymentBlockReason === null || h.paymentBlockReason === undefined ? (
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => void run(() => invoiceApi.setBlock(h.id, true), t('purch.invoice.blockedDone'))}
              >
                {t('purch.invoice.act.block')}
              </button>
            ) : (
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => void run(() => invoiceApi.setBlock(h.id, false), t('purch.invoice.unblockedDone'))}
              >
                {t('purch.invoice.act.unblock')}
              </button>
            ))}
          {validated && !h.isInternalReversal && can('Purch.Invoice.Reverse') && (
            <button
              type="button"
              className="btn danger"
              disabled={busy || reason.trim() === ''}
              onClick={() =>
                void run(
                  () => invoiceApi.reverse(h.id, reason),
                  t('purch.invoice.reversedDone'),
                  (r) => void navigate(`/achizitii/facturi/${r.id}`),
                )
              }
            >
              {t('purch.invoice.act.reverse')}
            </button>
          )}
          {canCredit && !crediting && (
            <button type="button" className="btn" disabled={busy} onClick={() => setCreditingId(h.id)}>
              {t('purch.invoice.credit.act.open')}
            </button>
          )}
          {draft && can('Purch.Invoice.Edit') && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() =>
                void run(
                  () => invoiceApi.cancel(h.id),
                  t('purch.invoice.cancelledDone'),
                  () => void navigate('/achizitii/facturi'),
                )
              }
            >
              {t('purch.invoice.act.cancel')}
            </button>
          )}
          <input
            className="cell-input"
            aria-label={t('purch.invoice.reason')}
            placeholder={t('purch.invoice.reason')}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
        </div>
        {crediting && <CreditNotePanel invoice={invoice} busy={busy} run={run} onClose={() => setCreditingId(null)} />}
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col" className="num">
                {t('purch.invoice.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('purch.invoice.col.price')}
              </th>
              <th scope="col" className="num">
                {t('purch.invoice.col.net')}
              </th>
              <th scope="col">{t('purch.invoice.col.kind')}</th>
              <th scope="col">{t('purch.invoice.col.vatType')}</th>
              <th scope="col">{t('purch.invoice.col.source')}</th>
              <th scope="col">{t('purch.invoice.col.match')}</th>
            </tr>
          </thead>
          <tbody>
            {invoice.lines.map((l) => {
              const match = matches.find((m) => m.lineId === l.id);
              return (
                <tr key={l.id}>
                  <td>{l.lineNumber}</td>
                  <td>
                    <strong>{l.variantCode}</strong> {l.variantName}
                  </td>
                  <td className="num">
                    {qtyText(l.qty)} {l.uomCode}
                  </td>
                  <td className="num">{priceText(l.unitPrice)}</td>
                  <td className="num">{moneyText(l.netAmount)}</td>
                  <td>
                    {draft && can('Purch.Invoice.Edit') && (SERVICE_LINE_KINDS as readonly number[]).includes(l.lineKind) ? (
                      <select
                        className="cell-input"
                        aria-label={t('purch.invoice.col.kindOf', { n: String(l.lineNumber) })}
                        value={l.lineKind}
                        disabled={busy}
                        onChange={(e) => void run(() => invoiceApi.setLineKind(h.id, l.id, Number(e.target.value)), t('purch.invoice.kindSaved'))}
                      >
                        {SERVICE_LINE_KINDS.map((k) => (
                          <option key={k} value={k}>
                            {t(LINE_KIND_LABEL[k] ?? 'purch.invoice.lineKind.2')}
                          </option>
                        ))}
                      </select>
                    ) : (
                      t(LINE_KIND_LABEL[l.lineKind] ?? 'purch.invoice.lineKind.1')
                    )}
                  </td>
                  <td>{l.vatOperationType}</td>
                  <td>{l.sourceNumber ?? '—'}</td>
                  <td>
                    {match === undefined ? (
                      '—'
                    ) : (
                      <>
                        <span className={match.result === 1 || match.result === 2 ? 'pill ok' : match.result >= 5 ? 'pill info' : 'pill bad'}>
                          {t(MATCH_RESULT_LABEL[match.result] ?? 'purch.invoice.match.1')}
                        </span>
                        {match.result === 3 && <> {t('purch.invoice.qtyDiff', { qty: qtyText(match.qtyDiff) })}</>}
                        {match.result === 4 && <> {t('purch.invoice.priceDiff', { amount: moneyText(match.priceDiffAmountRon) })}</>}
                        {match.decision !== null && match.decision !== undefined && (
                          <> · {t(MATCH_DECISION_LABEL[match.decision] ?? 'purch.invoice.decision.1')}</>
                        )}
                        {validated && needsDecision(match) && can('Purch.Invoice.DecideDifferences') && (
                          <span className="actions inline">
                            <button
                              type="button"
                              className="btn small"
                              disabled={busy}
                              onClick={() =>
                                void run(() => invoiceApi.decide(h.id, match.id, 1, reason.trim() === '' ? null : reason.trim()), t('purch.invoice.decided'))
                              }
                            >
                              {t('purch.invoice.decision.1')}
                            </button>
                            <button
                              type="button"
                              className="btn small"
                              disabled={busy}
                              onClick={() =>
                                void run(() => invoiceApi.decide(h.id, match.id, 2, reason.trim() === '' ? null : reason.trim()), t('purch.invoice.decided'))
                              }
                            >
                              {t('purch.invoice.decision.2')}
                            </button>
                          </span>
                        )}
                      </>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.invoice.vatTitle')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('purch.invoice.col.vatType')}</th>
              <th scope="col" className="num">
                {t('purch.invoice.col.base')}
              </th>
              <th scope="col" className="num">
                {t('purch.invoice.vat')}
              </th>
            </tr>
          </thead>
          <tbody>
            {invoice.vat.map((v) => (
              <tr key={`${v.vatRateId}-${v.vatOperationType}`}>
                <td>
                  {v.vatOperationType} ({v.vatRateCode})
                </td>
                <td className="num">{moneyText(v.baseAmount)}</td>
                <td className="num">{moneyText(v.vatAmount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="muted small">
          {t('purch.invoice.schedule')}: {invoice.schedule.map((s) => `${isoToRo(s.dueDate)} — ${moneyText(s.amount)}`).join(' · ') || '—'}
        </p>
      </section>
      {h.docKind !== 3 && (
        <InvoiceTradePanel
          invoiceId={h.id}
          draft={draft || h.status === InvoiceStatus.inApproval}
          validatedImport={validated && invoice.lines.some((l) => l.vatOperationType === 'A-IMP')}
        />
      )}
      {!draft && (
        <section className="card">
          <DocumentTrailPanel
            document={{ module: 'purch', documentType: h.docKind === 3 ? 'Purchasing.SupplierCreditNote' : 'Purchasing.SupplierInvoice', documentId: h.id }}
          />
        </section>
      )}
      {/* Factura de grup legata de MFI-GRP (Mijloace fixe M5.8; plan 5.1, E13): numai cu modulul licentiat si dreptul de vizualizare. */}
      {validated && h.docKind !== 3 && currentUser?.modules.includes('FixedAssets') === true && permissions.includes('FixedAssets.Asset.View') && (
        <GroupInvoiceMatches invoiceId={h.id} />
      )}
    </div>
  );
}
