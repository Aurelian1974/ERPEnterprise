import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useDebounced } from '../components/useDebounced';
import { useErrorStop } from '../components/useErrorStop';
import { settleList, useListPage } from '../components/useListPage';
import { useDocumentForms } from '../components/useActionForm';
import { useLeave } from '../components/useLeave';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import { WarehouseSelect } from '../inventory/LotPickers';
import { PAGE_SIZE } from '../partners/partnerApi';
import { isoToRo } from '../partners/partnerModel';
import { Pager } from '../partners/PartnersPage';
import { GroupInvoiceMatches } from '../fixedAssets/GroupTransferPanels';
import { CreditNotePanel } from './CreditNotePanel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { InvoiceTradePanel } from './ImportPages';
import { InboxLines } from './InboxLines';
import { InvoiceReceiptPanel, useInvoiceReceipt } from './InvoiceReceiptPanel';
import { isEditableInvoice, totalDiffers } from './invoiceForm';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { receiptKeys } from './receiptsApi';
import { trailKeys } from './trailApi';
import {
  BLOCK_REASON_LABEL,
  CREDIT_REASON_LABEL,
  INBOX_STATUS_LABEL,
  INBOX_STATUS_PILL,
  INVOICE_KIND_LABEL,
  INVOICE_STATUS_LABEL,
  INVOICE_STATUS_PILL,
  CreditReason,
  InvoiceStatus,
  LINE_KIND_LABEL,
  MATCH_DECISION_LABEL,
  MATCH_RESULT_LABEL,
  SERVICE_LINE_KINDS,
  fileToBase64,
  invoiceApi,
  invoiceKeys,
  invoiceLabel,
  needsDecision,
  useInbox,
  useInboxItem,
  useInvoice,
  useInvoices,
  type InvoiceDetail,
} from './invoicesApi';
import { LoadError } from '../components/LoadError';

/**
 * Inbox-ul e-Factura (02.04, A5 4.1, ecranul a5-01): încărcarea manuală a XML-ului sau a arhivei ZIP din SPV, elementele de lucru cu furnizorul, totalul și starea potrivirii;
 * detaliul elementului ales arată liniile cu articolul găsit și sursa propusă (`InboxLines`, cu potrivirea lor), apoi înregistrarea ca factură, reluarea potrivirii sau ignorarea cu motiv.
 */
export function InboxPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('element') ?? '') || undefined;
  const inbox = useInbox();
  const item = useInboxItem(selected);
  const navigate = useNavigate();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const canProcess = permissions.includes('Purch.Inbox.Process');
  const { run, error, setError, busy } = useServerAction(invoiceKeys.all, trailKeys.all);
  const { round, leaveForms } = useDocumentForms<never>();
  /** Acțiunile pleacă de la potrivirea salvată: una începută și nesalvată se pierde numai cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) => leaveForms(undefined, work);

  const upload = async (file: File | undefined) => {
    if (file === undefined) return;
    let created: number | undefined;
    const done = await run(
      async () => {
        let content: string;
        try {
          content = await fileToBase64(file);
        } catch {
          setError(t('purch.import.unreadable'));
          return false;
        }
        return invoiceApi.importFile(file.name, content);
      },
      'purch.inbox.imported',
      (result) => {
        created = result.created[0];
      },
    );
    if (done && created !== undefined) setParams({ element: String(created) });
  };
  const register = async (id: number, warehouseId: number | undefined) => {
    let invoiceId = 0;
    const done = await run(
      () => invoiceApi.registerInbox(id, warehouseId),
      'purch.inbox.registered',
      (saved) => {
        invoiceId = saved.id;
      },
    );
    if (done) void navigate(`/achizitii/facturi/${invoiceId}`);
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
          {h.partnerId === null && open && <p className="muted small">{t('purch.inbox.match.noPartner')}</p>}
          <InboxLines
            key={h.id}
            round={round}
            onMatched={() => setError(undefined)}
            detail={detail}
            canMatch={open && canProcess && h.partnerId !== null}
            canRule={permissions.includes('Purch.SupplierItem.Manage')}
            canCreate={permissions.includes('Core.Item.Manage')}
          />
          {open && canProcess && (
            <div className="actions">
              <RegisterInbox
                key={`register/${h.id}`}
                busy={busy}
                canReceive={detail.canReceive && permissions.includes('Inv.Warehouse.View')}
                onRegister={(warehouseId) => actOnSaved(() => void register(h.id, warehouseId))}
              />
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => actOnSaved(() => void run(() => invoiceApi.refreshInbox(h.id), 'purch.inbox.refreshed'))}
              >
                {t('purch.inbox.act.refresh')}
              </button>
              <IgnoreInbox
                key={h.id}
                busy={busy}
                onIgnore={(reason, clear) => actOnSaved(() => void run(() => invoiceApi.ignoreInbox(h.id, reason, false), 'purch.inbox.ignored', clear))}
              />
            </div>
          )}
        </section>
      )}
    </div>
  );
}

/**
 * Înregistrarea facturii primite. Când nicio linie nu vine din NIR sau din comandă și are marfă de stoc (`canReceive`), se poate alege gestiunea în care intră
 * marfa la validarea facturii; fără ea, marfa se recepționează pe un NIR separat.
 */
function RegisterInbox({
  busy,
  canReceive,
  onRegister,
}: {
  readonly busy: boolean;
  readonly canReceive: boolean;
  readonly onRegister: (warehouseId: number | undefined) => void;
}) {
  const [warehouse, setWarehouse] = useState<number | undefined>();
  return (
    <>
      {canReceive && (
        <label className="stacked">
          {t('purch.inbox.receive')}
          <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} label={t('purch.inbox.receive')} />
          <span className="muted small">{t('purch.inbox.receive.hint')}</span>
        </label>
      )}
      <button type="button" className="btn primary" disabled={busy} onClick={() => onRegister(canReceive ? warehouse : undefined)}>
        {t('purch.inbox.act.register')}
      </button>
    </>
  );
}

/** Motivul ignorării ține de elementul deschis: alt element începe cu el gol. */
function IgnoreInbox({ busy, onIgnore }: { readonly busy: boolean; readonly onIgnore: (reason: string, clear: () => void) => void }) {
  const [reason, setReason] = useState('');
  return (
    <>
      <input
        className="cell-input"
        aria-label={t('purch.inbox.ignoreReason')}
        placeholder={t('purch.inbox.ignoreReason')}
        value={reason}
        onChange={(e) => setReason(e.target.value)}
      />
      <button type="button" className="btn danger" disabled={busy || reason.trim() === ''} onClick={() => onIgnore(reason, () => setReason(''))}>
        {t('purch.inbox.act.ignore')}
      </button>
    </>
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
  const canEdit = useCurrentUser().data?.permissions.includes('Purch.Invoice.Edit') === true;
  const paging = useListPage(JSON.stringify([view, blockedOnly, debounced]));
  const invoices = useInvoices({ status, blockedOnly, search: debounced, page: paging.page });
  const empty = settleList(invoices, paging, PAGE_SIZE);
  const rows = invoices.data?.rows ?? [];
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
          {canEdit && (
            <Link className="btn primary" to="/achizitii/facturi/nou">
              + {t('purch.invoice.edit.new')}
            </Link>
          )}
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
        ) : empty ? (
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
        {invoices.data !== undefined && invoices.data.total > 0 && <Pager page={paging.page} total={invoices.data.total} onPage={paging.setPage} />}
      </section>
    </div>
  );
}

/** Factura din adresa paginii, citită; cât nu e (adresă greșită, citire, eroare) pagina o spune. */
export function InvoiceScreen({ children }: { readonly children: (invoice: InvoiceDetail) => ReactNode }) {
  const { id } = useParams();
  const invoiceId = Number(id);
  const valid = Number.isInteger(invoiceId) && invoiceId > 0;
  const detail = useInvoice(valid ? invoiceId : undefined);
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
  return children(detail.data);
}

/**
 * Fișa facturii de furnizor (A5, ecranele a5-06, a5-02, a5-04): antetul cu furnizorul, numărul furnizorului, datele, e-Factura și tranzacția; liniile cu sursa și rezultatul
 * potrivirii, cu decizia pe diferențe; TVA-ul pe cote și scadențele; validarea, aprobarea, blocarea la plată, stornarea internă și drumul documentului.
 */
export function InvoicePage() {
  return <InvoiceScreen>{(invoice) => <InvoiceBody key={invoice.header.id} invoice={invoice} />}</InvoiceScreen>;
}

/** Celelalte documente ale reducerilor de preț (R212): pe factură, notele care o reduc; pe nota de reducere, facturile reduse. */
function RebateDocuments({ invoice, title }: { readonly invoice: InvoiceDetail; readonly title: TextKey }) {
  const documents = invoice.rebateDocuments ?? [];
  if (documents.length === 0) return null;
  return (
    <section className="card" aria-labelledby="rebates-title">
      <h2 id="rebates-title">{t(title)}</h2>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.invoice.rebate.document')}</th>
            <th scope="col">{t('purch.invoice.rebate.date')}</th>
            <th scope="col" className="num">
              {t('purch.invoice.rebate.amount', { currency: invoice.header.currencyCode })}
            </th>
            <th scope="col">{t('purch.invoice.rebate.status')}</th>
          </tr>
        </thead>
        <tbody>
          {documents.map((d) => (
            <tr key={d.invoiceId}>
              <td>
                <Link to={`/achizitii/facturi/${d.invoiceId}`}>
                  {t('purch.invoice.heading', {
                    kind: t(INVOICE_KIND_LABEL[d.docKind] ?? 'purch.invoice.kind.1'),
                    number: invoiceLabel(d.number, d.supplierDocNo),
                  })}
                </Link>
              </td>
              <td>{isoToRo(d.documentDate)}</td>
              <td className="num">{moneyText(d.netAmount)}</td>
              <td>
                <span className={INVOICE_STATUS_PILL[d.status] ?? 'pill'}>{t(INVOICE_STATUS_LABEL[d.status] ?? 'purch.invoice.status.1')}</span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

function InvoiceBody({ invoice }: { readonly invoice: InvoiceDetail }) {
  const h = invoice.header;
  const leave = useLeave();
  const currentUser = useCurrentUser().data;
  const permissions = currentUser?.permissions ?? [];
  const { run, error, setError, busy } = useServerAction(invoiceKeys.all, trailKeys.all, receiptKeys.all);
  const stopped = useErrorStop();
  const receipt = useInvoiceReceipt(invoice);
  const { form, round, show, leaveForms } = useDocumentForms<'credit'>();
  const [reason, setReason] = useState('');
  // Ajustare la randare (UI-19): motivul scris pentru o stare (respingerea) nu trece la actiunile starii urmatoare (stornarea).
  const stage = `${h.status}/${h.approvalStatus}`;
  const [reasonStage, setReasonStage] = useState(stage);
  if (stage !== reasonStage) {
    setReasonStage(stage);
    setReason('');
  }
  const rebateNote = h.creditReason === CreditReason.priceRebate;
  const draft = h.status === InvoiceStatus.draft;
  const validated = h.status === InvoiceStatus.validated;
  const matches = invoice.matches ?? [];
  const label = invoiceLabel(h.number, h.supplierDocNo);
  const can = (p: string) => permissions.includes(p);
  // Factura cu recepție validează și NIR-ul, deci cere amândouă drepturile, ca serverul.
  const awaitsValidation = (draft || h.status === InvoiceStatus.inApproval) && can('Purch.Invoice.Validate');
  const canValidate = awaitsValidation && (!receipt.isOpen || can('Purch.Receipt.Validate'));
  /** Actiunile care duc factura salvata in alta stare: datele de comert exterior si nota de credit incepute se pierd numai cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) => leaveForms(undefined, work);
  const decideReason = reason.trim() === '' ? null : reason.trim();
  const reverse = async () => {
    let reversalId = 0;
    const done = await run(
      () => invoiceApi.reverse(h.id, reason),
      'purch.invoice.reversedDone',
      (reversal) => {
        reversalId = reversal.id;
      },
    );
    if (done) leave(`/achizitii/facturi/${reversalId}`);
  };
  /** Factura cu recepție pleacă la validare cu data și loturile scrise în „Recepția”; o cantitate care nu se poate citi oprește validarea. */
  const validate = () => {
    const request = receipt.isOpen ? receipt.request() : null;
    if (request !== null && 'unreadable' in request) {
      setError(request.unreadable);
      stopped(true);
      return;
    }
    actOnSaved(
      () =>
        void run(
          () => withShownRows(receipt.sending(invoiceApi.validate(h.id, request?.input ?? null)), request?.sent ?? [], (l) => l.lineNumber, 'lines'),
          ({ receiptNumber }) =>
            receiptNumber === null || receiptNumber === undefined ? t('purch.invoice.validated') : t('purch.invoice.receipt.done', { number: receiptNumber }),
          () => receipt.done(),
        ),
    );
  };
  /** Ciorna anulată nu mai are ce recepționa: loturile scrise se pierd odată cu ea, deci întrebarea le cuprinde și pe ele. */
  const cancel = async () => {
    receipt.done();
    if (await run(() => invoiceApi.cancel(h.id), 'purch.invoice.cancelledDone')) leave('/achizitii/facturi');
  };
  // Nota de credit din factură (FS-FF): numai din factura sau factura de avans validată, nu din altă notă sau din stornarea internă.
  const canCredit = validated && h.docKind !== 3 && !h.isInternalReversal && can('Purch.Invoice.Edit');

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
        {h.receiptId !== null && can('Purch.Receipt.View') && (
          <p>
            <Link to={`/achizitii/receptii/${h.receiptId}`}>{t('purch.invoice.receipt.open')}</Link>
          </p>
        )}
        {awaitsValidation && !canValidate && <p className="muted small">{t('purch.invoice.receipt.needsRight')}</p>}
        {draft && totalDiffers(h.supplierTotalAmount, h.totalAmount) && (
          <p className="banner warn">
            {t('purch.invoice.controlDiffers', { control: moneyText(h.supplierTotalAmount ?? '0'), total: moneyText(h.totalAmount), currency: h.currencyCode })}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          {can('Purch.Invoice.Edit') && isEditableInvoice(invoice) && (
            <Link className="btn" to={`/achizitii/facturi/${h.id}/modifica`}>
              {t('purch.order.act.edit')}
            </Link>
          )}
          {canValidate && (
            <button type="button" className="btn primary" disabled={busy} onClick={validate}>
              {t('purch.invoice.act.validate')}
            </button>
          )}
          {draft && can('Purch.Invoice.Edit') && h.approvalStatus !== 1 && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() => actOnSaved(() => void run(() => invoiceApi.submit(h.id), 'purch.invoice.submitted'))}
            >
              {t('purch.invoice.act.submit')}
            </button>
          )}
          {h.approvalStatus === 1 && (
            <>
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => actOnSaved(() => void run(() => invoiceApi.approve(h.id, 1, null), 'purch.invoice.approvedDone'))}
              >
                {t('purch.invoice.act.approve')}
              </button>
              <button
                type="button"
                className="btn"
                disabled={busy || reason.trim() === ''}
                onClick={() =>
                  actOnSaved(
                    () =>
                      void run(
                        () => invoiceApi.approve(h.id, 3, reason.trim()),
                        'purch.invoice.rejectedDone',
                        () => setReason(''),
                      ),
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
                onClick={() => void run(() => invoiceApi.setBlock(h.id, true), 'purch.invoice.blockedDone')}
              >
                {t('purch.invoice.act.block')}
              </button>
            ) : (
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => void run(() => invoiceApi.setBlock(h.id, false), 'purch.invoice.unblockedDone')}
              >
                {t('purch.invoice.act.unblock')}
              </button>
            ))}
          {validated && !h.isInternalReversal && can('Purch.Invoice.Reverse') && (
            <button type="button" className="btn danger" disabled={busy || reason.trim() === ''} onClick={() => actOnSaved(() => void reverse())}>
              {t('purch.invoice.act.reverse')}
            </button>
          )}
          {canCredit && form !== 'credit' && (
            <button type="button" className="btn" disabled={busy} onClick={() => show('credit')}>
              {t('purch.invoice.credit.act.open')}
            </button>
          )}
          {draft && can('Purch.Invoice.Edit') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => leaveForms(undefined, () => void cancel(), 'screen')}>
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
        {canCredit && form === 'credit' && <CreditNotePanel invoice={invoice} busy={busy} run={run} fail={setError} onClose={() => show(undefined)} />}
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
                    {(l.costCenterCode ?? l.projectCode) != null && (
                      <div className="muted small">
                        {[
                          l.costCenterCode == null ? '' : `${t('purch.cat.rule.costCenter')} ${l.costCenterCode}`,
                          l.projectCode == null ? '' : `${t('purch.cat.rule.project')} ${l.projectCode}`,
                        ]
                          .filter((x) => x !== '')
                          .join(' · ')}
                      </div>
                    )}
                    {l.costAdjustmentRon !== null && l.costAdjustmentRon !== undefined && (
                      <div className="muted small">
                        {t(l.nonStockAssetKind ? 'purch.invoice.credit.assetRest' : 'purch.invoice.credit.costAdjustment', {
                          amount: moneyText(l.costAdjustmentRon),
                        })}
                      </div>
                    )}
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
                        onChange={(e) => void run(() => invoiceApi.setLineKind(h.id, l.id, Number(e.target.value)), 'purch.invoice.kindSaved')}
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
                              onClick={() => void run(() => invoiceApi.decide(h.id, match.id, 1, decideReason), 'purch.invoice.decided')}
                            >
                              {t('purch.invoice.decision.1')}
                            </button>
                            <button
                              type="button"
                              className="btn small"
                              disabled={busy}
                              onClick={() => void run(() => invoiceApi.decide(h.id, match.id, 2, decideReason), 'purch.invoice.decided')}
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
      {receipt.isOpen && canValidate && <InvoiceReceiptPanel invoice={invoice} receipt={receipt} />}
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
          key={round}
          invoiceId={h.id}
          draft={draft || h.status === InvoiceStatus.inApproval}
          validatedImport={validated && invoice.lines.some((l) => l.vatOperationType === 'A-IMP')}
        />
      )}
      <RebateDocuments invoice={invoice} title={rebateNote ? 'purch.invoice.rebate.invoices' : 'purch.invoice.rebate.notes'} />
      {/* Nota de reducere nu consumă cantități, deci nu are legături în „Drumul documentului”: facturile ei sunt în tabelul de mai sus. */}
      {!draft && !rebateNote && (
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
