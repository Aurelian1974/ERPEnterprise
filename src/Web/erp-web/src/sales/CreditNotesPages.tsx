import { decimalOf, subtractDecimals } from '../format/money';
import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useErrorStop } from '../components/useErrorStop';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import type { DocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { t } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import { ReasonForm, useReasons, useRunner } from './DocumentParts';
import { INVOICE_PILL, INVOICE_STATUSES, invoiceLabel, invoiceStatusKey, useInvoice, useInvoices, type InvoiceDetail } from './invoicesApi';
import {
  APPROVAL_PILL,
  CreditApproval,
  ReasonKind,
  creditActions,
  creditApprovalKey,
  creditKindKey,
  creditOriginals,
  priceDifferenceError,
  usePriceDifferencePreview,
  returnsApi,
  useCreditNotes,
} from './returnsApi';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';

const Loading = ({ query }: { readonly query: { isError: boolean; error: unknown; refetch: () => unknown } }) =>
  query.isError ? (
    <LoadError message={errorText(query.error)} onRetry={() => void query.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

/** Vanzari › Facturi storno si reduceri (v6-07): notele de credit pe feluri, cu aprobarile in asteptare. */
export function CreditNotesPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [waiting, setWaiting] = useState(false);
  const [search, setSearch] = useState('');
  const list = useCreditNotes({
    ...(status === undefined ? {} : { status }),
    ...(waiting ? { approval: CreditApproval.pending } : {}),
    ...(search.trim() === '' ? {} : { search: search.trim() }),
  });
  const rows = list.data ?? [];
  const canEdit = user.data?.permissions.includes('Sales.Credit.Edit') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesCreditNotes')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.cn.title')}</h1>
          <div className="sub2">{t('sales.cn.subtitle')}</div>
        </div>
        <div className="actions">
          {canEdit && (
            <Link className="btn primary" to="/vanzari/note-credit/reducere">
              {t('sales.cn.newValue')}
            </Link>
          )}
        </div>
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.inv.search')}
            aria-label={t('sales.inv.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined && !waiting ? 'chip on' : 'chip'}
              aria-pressed={status === undefined && !waiting}
              onClick={() => {
                setStatus(undefined);
                setWaiting(false);
              }}
            >
              {t('sales.pf.all')}
            </button>
            <button
              type="button"
              className={waiting ? 'chip on' : 'chip'}
              aria-pressed={waiting}
              onClick={() => {
                setStatus(undefined);
                setWaiting(true);
              }}
            >
              {t('sales.cn.waiting')}
            </button>
            {INVOICE_STATUSES.filter((s) => s !== 8).map((s) => (
              <button
                key={s}
                type="button"
                className={status === s ? 'chip on' : 'chip'}
                aria-pressed={status === s}
                onClick={() => {
                  setStatus(s);
                  setWaiting(false);
                }}
              >
                {t(invoiceStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.cn.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.cn.col.note')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.cn.col.kind')}</th>
                <th scope="col">{t('sales.cn.col.original')}</th>
                <th scope="col">{t('sales.ret.reason')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.cn.col.approval')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/facturi/${r.id}`)}>
                  <td>
                    <Link to={`/vanzari/facturi/${r.id}`} onClick={(e) => e.stopPropagation()}>
                      {invoiceLabel(r.number, r.id)}
                    </Link>
                    <div className="muted small">
                      {dateText(r.docDate)} · {r.transactionCode}
                    </div>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>{r.creditKind == null ? '—' : t(creditKindKey(r.creditKind))}</td>
                  <td>{r.reversedInvoiceNumber ?? '—'}</td>
                  <td>{r.reasonName ?? '—'}</td>
                  <td>
                    <span className={INVOICE_PILL[r.status] ?? 'pill'}>{t(invoiceStatusKey(r.status))}</span>
                  </td>
                  <td>
                    {r.approvalStatus == null ? (
                      '—'
                    ) : (
                      <span className={APPROVAL_PILL[r.approvalStatus] ?? 'pill'}>{t(creditApprovalKey(r.approvalStatus))}</span>
                    )}
                  </td>
                  <td className="num">
                    {moneyText(r.totalAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.cn.listHelp')}</p>
      </section>
    </div>
  );
}

export type ReverseMode = 'reverse' | 'reinvoice';

/**
 * Nota de credit pe pagina facturii (v6-03, v6-04): pe nota — felul, factura initiala, motivul, returul si aprobarea; pe factura validata — stornarea
 * integrala, „Storneaza si refactureaza” si diferenta de pret; pe factura stornata — refacturarea.
 */
export function CreditCard({
  invoice,
  version,
  tracked,
  mode,
  onOpen,
  onClose,
}: DocumentVersion & {
  readonly invoice: InvoiceDetail;
  /** Formularul de stornare deschis; il tine fisa facturii, care are un singur formular deschis odata. */
  readonly mode: ReverseMode | undefined;
  readonly onOpen: (mode: ReverseMode) => void;
  readonly onClose: () => void;
}) {
  const h = invoice.header;
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { busy, error, run } = useRunner(h.rowVersion);
  const [comment, setComment] = useState('');
  const actions = creditActions(h);
  const canEdit = can('Sales.Credit.Edit');
  const visible =
    h.isReversal ||
    h.replacesInvoiceId != null ||
    Number(h.creditedAmount) !== 0 ||
    (canEdit && (actions.reverse || actions.reinvoice)) ||
    (actions.decide && can('Sales.Credit.Approve'));
  if (!visible) return null;
  const text = comment.trim() === '' ? null : comment.trim();
  const sent = () => setComment('');
  const originals = creditOriginals(invoice);
  // Fara lista goala pe factura care doar poate fi stornata.
  const hasFacts = h.isReversal || originals.length > 0 || h.replacesInvoiceId != null || Number(h.creditedAmount) !== 0;
  return (
    <section className="card" aria-labelledby={`credit-${h.id}`}>
      <h2 id={`credit-${h.id}`}>
        {t(h.isReversal ? 'sales.cn.cardNote' : 'sales.cn.cardInvoice')}
        {h.approvalStatus != null && (
          <>
            {' '}
            <span className={APPROVAL_PILL[h.approvalStatus] ?? 'pill'}>{t(creditApprovalKey(h.approvalStatus))}</span>
          </>
        )}
      </h2>
      {hasFacts && (
        <dl className="facts">
          {h.creditKind != null && (
            <>
              <dt>{t('sales.cn.col.kind')}</dt>
              <dd>{t(creditKindKey(h.creditKind))}</dd>
            </>
          )}
          {originals.length > 0 && (
            <>
              <dt>{t('sales.cn.col.original')}</dt>
              <dd>
                {originals.map((o, i) => (
                  <span key={o.id}>
                    {i > 0 && ', '}
                    <Link to={`/vanzari/facturi/${o.id}`}>{o.number ?? `#${o.id}`}</Link>
                  </span>
                ))}
              </dd>
            </>
          )}
          {h.reasonName != null && (
            <>
              <dt>{t('sales.ret.reason')}</dt>
              <dd>
                {h.reasonName}
                {h.reasonNote != null && <span className="muted small"> · {h.reasonNote}</span>}
              </dd>
            </>
          )}
          {h.customerReturnId != null && (
            <>
              <dt>{t('sales.cn.return')}</dt>
              <dd>
                <Link to={`/vanzari/retururi/${h.customerReturnId}`}>{h.customerReturnNumber ?? `#${h.customerReturnId}`}</Link>
              </dd>
            </>
          )}
          {h.creditPeriodFrom != null && (
            <>
              <dt>{t('sales.cn.period')}</dt>
              <dd>
                {dateText(h.creditPeriodFrom)} – {dateText(h.creditPeriodTo)}
              </dd>
            </>
          )}
          {h.replacesInvoiceId != null && (
            <>
              <dt>{t('sales.cn.replaces')}</dt>
              <dd>
                <Link to={`/vanzari/facturi/${h.replacesInvoiceId}`}>{h.replacesInvoiceNumber ?? `#${h.replacesInvoiceId}`}</Link>
              </dd>
            </>
          )}
          {!h.isReversal && Number(h.creditedAmount) !== 0 && (
            <>
              <dt>{t('sales.cn.credited')}</dt>
              <dd>
                {moneyText(h.creditedAmount)} {h.currencyCode}
              </dd>
            </>
          )}
        </dl>
      )}
      {h.isReversal && h.status === 1 && <p className="muted small">{t('sales.cn.draftHelp')}</p>}
      {actions.decide && <p className="banner warn">{t('sales.cn.waitingLevel', { level: h.requiredApprovalLevel ?? 1 })}</p>}
      <ErrorBanner message={error} />
      {(actions.submit && canEdit) || (actions.decide && can('Sales.Credit.Approve')) ? (
        <label className="stacked">
          {t('sales.cn.comment')}
          <input className="cell-input" value={comment} maxLength={500} onChange={(e) => setComment(e.target.value)} />
        </label>
      ) : null}
      <div className="actions">
        {actions.submit && canEdit && (
          <button
            type="button"
            className="btn"
            disabled={busy}
            onClick={() =>
              void run(
                tracked(() => returnsApi.submitForApproval(h.id, text, version)),
                (r) => (r.approvalStatus == null ? t('sales.cn.noApprovalNeeded') : t('sales.cn.submitted')),
                sent,
              )
            }
          >
            {t('sales.cn.submit')}
          </button>
        )}
        {actions.decide && can('Sales.Credit.Approve') && (
          <>
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  tracked(() => returnsApi.decideApproval(h.id, true, text, version)),
                  t('sales.cn.approved'),
                  sent,
                )
              }
            >
              {t('sales.cn.approve')}
            </button>
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() =>
                void run(
                  tracked(() => returnsApi.decideApproval(h.id, false, text, version)),
                  t('sales.cn.rejected'),
                  sent,
                )
              }
            >
              {t('sales.cn.reject')}
            </button>
          </>
        )}
        {actions.reverse && canEdit && (
          <>
            <button type="button" className="btn" disabled={busy} onClick={() => onOpen('reverse')}>
              {t('sales.cn.reverse')}
            </button>
            <button type="button" className="btn" disabled={busy} onClick={() => onOpen('reinvoice')}>
              {t('sales.cn.reverseAndReinvoice')}
            </button>
            <Link className="btn" to={`/vanzari/facturi/${h.id}/diferenta-pret`}>
              {t('sales.cn.priceDifference')}
            </Link>
          </>
        )}
        {actions.reinvoice && canEdit && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() =>
              void run(
                () => returnsApi.reinvoice(h.id),
                t('sales.cn.reinvoiced'),
                (r) => void navigate(`/vanzari/facturi/${r.id}`),
              )
            }
          >
            {t('sales.cn.reinvoice')}
          </button>
        )}
      </div>
      {mode !== undefined && (
        <ReasonForm
          key={mode}
          kind={ReasonKind.reversal}
          title={t(mode === 'reverse' ? 'sales.cn.reverseReason' : 'sales.cn.reinvoiceReason')}
          danger
          busy={busy}
          action={t(mode === 'reverse' ? 'sales.cn.reverse' : 'sales.cn.reverseAndReinvoice')}
          onCancel={onClose}
          onSubmit={(reasonId, note, markClean) => {
            const reasonNote = note.trim() === '' ? null : note.trim();
            if (mode === 'reverse') {
              void run(
                () => returnsApi.reverse(h.id, reasonId, reasonNote),
                t('sales.cn.reversalCreated'),
                (r) => {
                  markClean();
                  void navigate(`/vanzari/facturi/${r.id}`);
                },
              );
            } else {
              void run(
                () => returnsApi.reverseAndReinvoice(h.id, reasonId, reasonNote),
                (r) => t('sales.cn.reinvoicedWith', { number: r.creditNoteNumber ?? '' }),
                (r) => {
                  markClean();
                  void navigate(`/vanzari/facturi/${r.newInvoiceId}`);
                },
              );
            }
          }}
        />
      )}
    </section>
  );
}

/** Diferenta de pret (v6-05): liniile facturii, cu cat scade pretul unitar si valoarea creditata; cantitatea ramane neschimbata. */
export function PriceDifferencePage() {
  const { id } = useParams();
  const invoiceId = Number(id) > 0 ? Number(id) : undefined;
  const invoice = useInvoice(invoiceId);
  const title = t('sales.cn.priceDifference');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/note-credit">{t('menu.salesCreditNotes')}</Link> › {title}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          <div className="sub2">{t('sales.cn.priceDifferenceHelp')}</div>
        </div>
      </div>
      {invoice.data === undefined ? <Loading query={invoice} /> : <PriceDifferenceForm invoice={invoice.data} />}
    </div>
  );
}

function PriceDifferenceForm({ invoice }: { readonly invoice: InvoiceDetail }) {
  const stopped = useErrorStop();
  const h = invoice.header;
  const navigate = useNavigate();
  const leave = useLeave();
  const reasons = useReasons(ReasonKind.reversal);
  const lines = invoice.lines.filter((l) => Number(l.qtyBase) > 0 && Number(l.unitPrice) > 0);
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [reasonNote, setReasonNote] = useState('');
  const [diffs, setDiffs] = useState<Record<number, string>>({});
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const bad = lines.filter((l) => priceDifferenceError(diffs[l.id] ?? '', Number(l.unitPrice))).map((l) => l.id);
  const chosen = lines.filter((l) => (diffs[l.id] ?? '').trim() !== '');
  const guard = useDraftGuard([reasonId, reasonNote, chosen.map((l) => [l.id, diffs[l.id]])]);
  const differences = chosen.map((l) => ({ invoiceLineId: l.id, priceDifference: decimalOf(parseNumber(diffs[l.id] ?? '')) }));
  const net = usePriceDifferencePreview(h.id, chosen.length === 0 || bad.length > 0 ? null : differences);
  const save = () => {
    setShow(true);
    if (stopped(bad.length > 0) || reasonId === undefined || chosen.length === 0) return;
    void run(
      () =>
        withShownRows(returnsApi.priceDifference(h.id, reasonId, reasonNote.trim() === '' ? null : reasonNote.trim(), differences), chosen, (l) => l.lineNo),
      t('sales.cn.created'),
      (r) => {
        guard.markClean();
        void navigate(`/vanzari/facturi/${r.id}`);
      },
    );
  };
  if (h.isReversal || (h.status !== 3 && h.status !== 4)) return <p className="banner warn">{t('sales.cn.notCreditable')}</p>;
  return (
    <section className="card">
      <p className="muted small">
        {t('sales.cn.forInvoice')} <Link to={`/vanzari/facturi/${h.id}`}>{invoiceLabel(h.number, h.id)}</Link> · {h.partnerName} · {dateText(h.docDate)}
      </p>
      <div className="form-grid">
        <label>
          {t('sales.ret.reason')} *
          <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}>
            <option value="">{t('sales.doc.chooseReason')}</option>
            {reasons.map((r) => (
              <option key={r.id} value={r.id}>
                {r.code} · {r.name}
              </option>
            ))}
          </select>
          {show && reasonId === undefined && (
            <span className="field-error" role="alert">
              {t('common.required')}
            </span>
          )}
        </label>
        <label>
          {t('sales.ret.reasonNote')}
          <input className="cell-input" value={reasonNote} maxLength={500} onChange={(e) => setReasonNote(e.target.value)} />
        </label>
      </div>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('sales.doc.col.item')}</th>
            <th scope="col" className="num">
              {t('sales.doc.col.qty')}
            </th>
            <th scope="col" className="num">
              {t('sales.cn.col.invoicedPrice')}
            </th>
            <th scope="col" className="num">
              {t('sales.cn.col.difference')}
            </th>
            <th scope="col" className="num">
              {t('sales.cn.col.newPrice')}
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => {
            const text = diffs[l.id] ?? '';
            const value = parseNumber(text);
            const invalid = bad.includes(l.id);
            return (
              <tr key={l.id}>
                <td>{l.lineNo}</td>
                <td>{l.variantCode != null ? `${l.variantCode} · ${l.description ?? ''}` : (l.description ?? l.serviceText ?? '—')}</td>
                <td className="num">
                  {numberText(l.qtyBase)} {l.uomCode}
                </td>
                <td className="num">{moneyText(l.unitPrice)}</td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={text}
                    aria-label={`${t('sales.cn.col.difference')} ${l.lineNo}`}
                    aria-invalid={show && invalid}
                    onChange={(e) => setDiffs({ ...diffs, [l.id]: e.target.value })}
                  />
                  {show && invalid && (
                    <span className="field-error" role="alert">
                      {t('sales.cn.err.difference')}
                    </span>
                  )}
                </td>
                <td className="num">{text.trim() === '' || invalid ? '—' : numberText(subtractDecimals(l.unitPrice, decimalOf(value)))}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="muted small">{t('sales.cn.previewNet', { amount: moneyText(net), currency: h.currencyCode })}</p>
      {show && chosen.length === 0 && (
        <p className="field-error" role="alert">
          {t('sales.cn.err.noLines')}
        </p>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={() => leave(`/vanzari/facturi/${h.id}`)}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={save}>
          {t('sales.cn.create')}
        </button>
      </div>
    </section>
  );
}

/** Reducerea pe valoare (FS-RED): clientul, valoarea neta, motivul si facturile de referinta ale clientului; valoarea se imparte pe cotele lor. */
export function ValueCreditPage() {
  const navigate = useNavigate();
  const leave = useLeave();
  const reasons = useReasons(ReasonKind.reversal);
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const [amount, setAmount] = useState('');
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [reasonNote, setReasonNote] = useState('');
  const [chosen, setChosen] = useState<number[]>([]);
  const stopped = useErrorStop();
  const guard = useDraftGuard([partner, amount, reasonId, reasonNote, new Set(chosen)]);
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const invoices = useInvoices(partner === undefined ? {} : { partnerId: partner.id }, partner !== undefined);
  const rows = (invoices.data ?? []).filter((r) => !r.isReversal && (r.status === 3 || r.status === 4));
  const value = parseNumber(amount);
  const badAmount = Number.isNaN(value) || value <= 0;
  const title = t('sales.cn.newValue');
  const save = () => {
    setShow(true);
    if (stopped(badAmount) || partner === undefined || reasonId === undefined || chosen.length === 0) return;
    void run(
      () =>
        returnsApi.valueCredit({
          partnerId: partner.id,
          netAmount: decimalOf(value),
          reasonId,
          reasonNote: reasonNote.trim() === '' ? null : reasonNote.trim(),
          invoiceIds: chosen,
        }),
      t('sales.cn.created'),
      (r) => {
        guard.markClean();
        void navigate(`/vanzari/facturi/${r.id}`);
      },
    );
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/note-credit">{t('menu.salesCreditNotes')}</Link> › {title}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          <div className="sub2">{t('sales.cn.valueHelp')}</div>
        </div>
      </div>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('sales.doc.customer')} *
            <PartnerPicker
              value={partner}
              placeholder={t('sales.doc.customer')}
              onChange={(p) => {
                const change = () => {
                  setPartner(p);
                  setChosen([]);
                };
                // Facturile bifate sunt ale clientului: alt client le pierde.
                if (chosen.length === 0) change();
                else unsavedChanges.whenDiscarded(change, 'form');
              }}
            />
            {show && partner === undefined && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.cn.netAmount')} *
            <input className="cell-input num" inputMode="decimal" value={amount} aria-invalid={show && badAmount} onChange={(e) => setAmount(e.target.value)} />
            {show && badAmount && (
              <span className="field-error" role="alert">
                {t('sales.cn.err.amount')}
              </span>
            )}
          </label>
          <label>
            {t('sales.ret.reason')} *
            <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}>
              <option value="">{t('sales.doc.chooseReason')}</option>
              {reasons.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.code} · {r.name}
                </option>
              ))}
            </select>
            {show && reasonId === undefined && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.ret.reasonNote')}
            <input className="cell-input" value={reasonNote} maxLength={500} onChange={(e) => setReasonNote(e.target.value)} />
          </label>
        </div>
        <h2>{t('sales.cn.referenceInvoices')}</h2>
        {partner === undefined && <p className="muted">{t('sales.dn.chooseCustomerFirst')}</p>}
        {partner !== undefined && invoices.data === undefined && <Loading query={invoices} />}
        {partner !== undefined && invoices.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.cn.noInvoices')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col" />
                <th scope="col">{t('sales.inv.col.invoice')}</th>
                <th scope="col">{t('sales.doc.docDate')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.net')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>
                    <input
                      type="checkbox"
                      aria-label={invoiceLabel(r.number, r.id)}
                      checked={chosen.includes(r.id)}
                      // Cat se citesc facturile altui client, lista le arata inca pe cele vechi.
                      disabled={invoices.isPlaceholderData}
                      onChange={(e) => setChosen(e.target.checked ? [...chosen, r.id] : chosen.filter((x) => x !== r.id))}
                    />
                  </td>
                  <td>{invoiceLabel(r.number, r.id)}</td>
                  <td>{dateText(r.docDate)}</td>
                  <td className="num">{moneyText(r.netAmount)}</td>
                  <td className="num">
                    {moneyText(r.totalAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {show && partner !== undefined && chosen.length === 0 && (
          <p className="field-error" role="alert">
            {t('sales.cn.err.noInvoices')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn" onClick={() => leave('/vanzari/note-credit')}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={save}>
            {t('sales.cn.create')}
          </button>
        </div>
      </section>
    </div>
  );
}
