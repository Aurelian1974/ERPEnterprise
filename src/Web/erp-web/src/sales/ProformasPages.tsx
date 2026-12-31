import { decimalOf, decimalOrNull } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { useCurrentUser } from '../api/session';
import { downloadFile } from '../api/download';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useActionForm } from '../components/useActionForm';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { UomReadError, UomSelect } from '../purchasing/UomSelect';
import { SendForm, TextForm, TotalsRow, useRunner } from './DocumentParts';
import { DraftPriceApproval } from './OrderPricingPanel';
import {
  PROFORMA_PILL,
  PROFORMA_STATUSES,
  ProformaKind,
  ProformaStatus,
  docLabel,
  docsApi,
  proformaStatusKey,
  useProforma,
  useProformas,
  useQuote,
  useSalesOrder,
  type ProformaDetail,
  type SaveProforma,
} from './documentsApi';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

const pfLabel = (number: string | null | undefined, id: number) => docLabel('PF', number, id);

/** Vanzari › Proforme (v3-10): proformele integrale si de avans, cu starea, scadenta si suma incasata. */
export function ProformasPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const list = useProformas({ ...(status === undefined ? {} : { status }), ...(search.trim() === '' ? {} : { search: search.trim() }) });
  const rows = list.data ?? [];
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesProformas')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.pf.title')}</h1>
          <div className="sub2">{t('sales.pf.subtitle')}</div>
        </div>
        {(user.data?.permissions.includes('Sales.Proforma.Edit') ?? false) && (
          <div className="actions">
            <Link className="btn primary" to="/vanzari/proforme/nou">
              {t('sales.pf.new')}
            </Link>
          </div>
        )}
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.pf.search')}
            aria-label={t('sales.pf.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined ? 'chip on' : 'chip'}
              aria-pressed={status === undefined}
              onClick={() => setStatus(undefined)}
            >
              {t('sales.pf.all')}
            </button>
            {PROFORMA_STATUSES.map((s) => (
              <button key={s} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(proformaStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined &&
          (list.isError ? (
            <LoadError message={errorText(list.error)} onRetry={() => void list.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          ))}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.pf.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.pf.col.proforma')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.pf.kind')}</th>
                <th scope="col">{t('sales.pf.col.source')}</th>
                <th scope="col">{t('sales.pf.dueDate')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
                <th scope="col" className="num">
                  {t('sales.pf.paid')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((p) => (
                <tr key={p.id} className="clickable" onClick={() => void navigate(`/vanzari/proforme/${p.id}`)}>
                  <td>
                    <Link to={`/vanzari/proforme/${p.id}`} onClick={(e) => e.stopPropagation()}>
                      {pfLabel(p.number, p.id)}
                    </Link>
                    <div className="muted small">{dateText(p.docDate)}</div>
                  </td>
                  <td>{p.partnerName}</td>
                  <td>{t(`sales.pf.kind.${p.kind}` as TextKey)}</td>
                  <td>{p.salesOrderId == null ? '—' : docLabel('CV', p.salesOrderNumber, p.salesOrderId)}</td>
                  <td>{dateText(p.dueDate)}</td>
                  <td>
                    <span className={PROFORMA_PILL[p.status] ?? 'pill'}>{t(proformaStatusKey(p.status))}</span>
                  </td>
                  <td className="num">
                    {moneyText(p.totalAmount)} <span className="muted small">{p.currencyCode}</span>
                  </td>
                  <td className="num">{moneyText(p.paidAmount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}

function useId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

function Shell({
  title,
  sub,
  crumb,
  children,
}: {
  readonly title: string;
  readonly sub?: ReactNode;
  readonly crumb?: ReactNode;
  readonly children: ReactNode;
}) {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/proforme">{t('menu.salesProformas')}</Link> › {crumb ?? title}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          {sub !== undefined && <div className="sub2">{sub}</div>}
        </div>
      </div>
      {children}
    </div>
  );
}

interface LineDraft {
  readonly key: number;
  /** `itemId` spune din ce set se alege UM-ul. */
  readonly variant: { readonly id: number; readonly label: string; readonly itemId?: number | null | undefined } | undefined;
  /** UM-ul arătat pe linie, obligatoriu: `UomSelect` propune UM de bază. Trimis gol, serverul ar lua UM-ul de comandă din catalogul clientului. */
  readonly uomId: number | null;
  readonly qty: string;
  readonly price: string;
  readonly description: string;
}
export interface Draft {
  readonly id: number | null;
  readonly kind: number;
  readonly docDate: string;
  readonly dueDate: string | null;
  readonly partner: { id: number; name: string } | undefined;
  readonly salesOrderId: number | null;
  readonly salesQuoteId: number | null;
  readonly sourceLabel: string | null;
  readonly basis: 'pct' | 'amount';
  readonly advancePct: string;
  readonly advanceAmount: string;
  readonly email: string;
  readonly note: string;
  readonly lines: readonly LineDraft[];
  readonly rowVersion: string | null;
}

let lineKey = 1;
const emptyLine = (): LineDraft => ({ key: lineKey++, variant: undefined, uomId: null, qty: '', price: '', description: '' });
const bad = (text: string, min = 0) => {
  const v = parseNumber(text);
  return Number.isNaN(v) || v <= min;
};
/** Prețul e obligatoriu, poate fi zero; unul care nu se poate citi („abc”) ar pleca drept „NaN”. */
const badPrice = (text: string) => {
  const v = parseNumber(text);
  return text.trim() === '' || Number.isNaN(v) || v < 0;
};
const badLine = (l: LineDraft) => l.variant === undefined || l.uomId === null || bad(l.qty) || badPrice(l.price);

/** Erorile formularului proformei: avansul ca procent (0–100] sau suma pozitiva; proforma fara sursa cere clientul si liniile. */
export function proformaErrors(d: Draft) {
  const advance = d.kind === ProformaKind.advance;
  const manual = d.salesOrderId === null && d.salesQuoteId === null;
  return {
    partner: d.partner === undefined,
    advance: advance && (d.basis === 'pct' ? bad(d.advancePct) || parseNumber(d.advancePct) > 100 : bad(d.advanceAmount)),
    lines: manual && (d.lines.length === 0 || d.lines.some(badLine)),
  };
}

function toSave(d: Draft): SaveProforma {
  const advance = d.kind === ProformaKind.advance;
  const manual = d.salesOrderId === null && d.salesQuoteId === null;
  return {
    id: d.id,
    transactionTypeId: null,
    docDate: d.docDate,
    kind: d.kind,
    partnerId: d.partner?.id ?? 0,
    salesOrderId: d.salesOrderId,
    salesQuoteId: d.salesQuoteId,
    advancePct: decimalOrNull(advance && d.basis === 'pct' ? optionalNumber(d.advancePct) : null),
    advanceAmount: decimalOrNull(advance && d.basis === 'amount' ? optionalNumber(d.advanceAmount) : null),
    currencyCode: null,
    dueDate: d.dueDate,
    email: d.email.trim() === '' ? null : d.email.trim(),
    note: d.note.trim() === '' ? null : d.note.trim(),
    lines: manual
      ? d.lines.map((l) => ({
          itemVariantId: l.variant?.id ?? 0,
          uomId: l.uomId,
          qty: decimalOf(parseNumber(l.qty)),
          unitPrice: decimalOf(parseNumber(l.price)),
          description: l.description.trim() === '' ? null : l.description.trim(),
        }))
      : null,
    rowVersion: d.rowVersion,
  };
}

/** Proforma noua: din comanda (?comanda=) sau oferta (?oferta=), ori fara sursa (PF-MAN, cu liniile scrise). */
export function NewProformaPage() {
  const [params] = useSearchParams();
  const orderId = Number(params.get('comanda')) || undefined;
  const quoteId = Number(params.get('oferta')) || undefined;
  const order = useSalesOrder(orderId);
  const quote = useQuote(quoteId);
  const source = orderId !== undefined ? order : quoteId !== undefined ? quote : undefined;
  if (source !== undefined && source.data === undefined) {
    return (
      <Shell title={t('sales.pf.new')}>
        {source.isError ? <LoadError message={errorText(source.error)} onRetry={() => void source.refetch()} /> : <p className="muted">{t('app.loading')}</p>}
      </Shell>
    );
  }
  const h = order.data?.header ?? quote.data?.header;
  const fromOrder = order.data !== undefined;
  const draft: Draft = {
    id: null,
    kind: fromOrder && Number(order.data?.header.advancePct ?? 0) > 0 ? ProformaKind.advance : ProformaKind.full,
    docDate: todayIso(),
    dueDate: null,
    partner: h === undefined ? undefined : { id: h.partnerId, name: h.partnerName },
    salesOrderId: orderId ?? null,
    salesQuoteId: quoteId ?? null,
    sourceLabel: h === undefined ? null : fromOrder ? docLabel('CV', h.number, h.id) : docLabel('OV', h.number, h.id),
    basis: 'pct',
    advancePct: fromOrder ? numberText(order.data?.header.advancePct ?? null) : '',
    advanceAmount: '',
    email: '',
    note: '',
    lines: h === undefined ? [emptyLine()] : [],
    rowVersion: null,
  };
  return (
    <Shell title={t('sales.pf.new')} sub={t('sales.pf.newSubtitle')}>
      <ProformaForm initial={draft} />
    </Shell>
  );
}

export function EditProformaPage() {
  const id = useId();
  const pf = useProforma(id);
  if (pf.data === undefined)
    return (
      <Shell title={t('sales.doc.edit')}>
        {pf.isError ? <LoadError message={errorText(pf.error)} onRetry={() => void pf.refetch()} /> : <p className="muted">{t('app.loading')}</p>}
      </Shell>
    );
  const h = pf.data.header;
  const draft: Draft = {
    id: h.id,
    kind: h.kind,
    docDate: h.docDate,
    dueDate: h.dueDate,
    partner: { id: h.partnerId, name: h.partnerName },
    salesOrderId: h.salesOrderId,
    salesQuoteId: h.salesQuoteId,
    sourceLabel:
      h.salesOrderId != null
        ? docLabel('CV', h.salesOrderNumber, h.salesOrderId)
        : h.salesQuoteId != null
          ? docLabel('OV', h.salesQuoteNumber, h.salesQuoteId)
          : null,
    basis: h.advanceAmount != null && h.advancePct == null ? 'amount' : 'pct',
    advancePct: numberText(h.advancePct),
    advanceAmount: numberText(h.advanceAmount),
    email: h.email ?? '',
    note: h.note ?? '',
    rowVersion: h.rowVersion,
    lines:
      h.salesOrderId == null && h.salesQuoteId == null
        ? pf.data.lines.map((l) => ({
            key: lineKey++,
            variant: l.itemVariantId == null ? undefined : { id: l.itemVariantId, label: l.variantCode ?? l.description, itemId: l.itemId },
            uomId: l.uomId,
            qty: numberText(l.qty),
            price: numberText(l.unitPrice),
            description: l.description,
          }))
        : [],
  };
  return (
    <Shell
      title={t('sales.doc.edit')}
      crumb={
        <>
          <Link to={`/vanzari/proforme/${h.id}`}>{pfLabel(h.number, h.id)}</Link> › {t('sales.doc.edit')}
        </>
      }
    >
      {h.status === ProformaStatus.draft ? <ProformaForm key={h.rowVersion} initial={draft} /> : <p className="banner warn">{t('sales.pf.editLocked')}</p>}
    </Shell>
  );
}

function ProformaForm({ initial }: { readonly initial: Draft }) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const leave = useLeave();
  // Schita de pornire: `initial` se reface la fiecare randare a paginii, cu alte chei de linie.
  const [start] = useState(initial);
  const [d, setD] = useState(start);
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const dirty = JSON.stringify(d) !== JSON.stringify(start);
  const { markClean } = useDraftGuard(d);
  const errors = proformaErrors(d);
  const set = (patch: Partial<Draft>) => setD({ ...d, ...patch });
  const setLine = (key: number, patch: Partial<LineDraft>) => set({ lines: d.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const manual = d.salesOrderId === null && d.salesQuoteId === null;
  const invalid = errors.partner || errors.advance || errors.lines;
  const save = () => {
    setShow(true);
    if (stopped(invalid)) return;
    void run(
      () => docsApi.saveProforma(toSave(d)),
      t('common.saved'),
      (r) => {
        markClean();
        void navigate(`/vanzari/proforme/${r.id}`);
      },
    );
  };
  return (
    <section className="card">
      <div className="form-grid">
        <label>
          {t('sales.doc.customer')} *
          {d.id === null && manual ? (
            <PartnerPicker
              value={d.partner}
              placeholder={t('sales.doc.customer')}
              onChange={(p) => set({ partner: p === undefined ? undefined : { id: p.id, name: p.name } })}
            />
          ) : (
            <input className="cell-input" value={d.partner?.name ?? ''} disabled readOnly />
          )}
          {show && errors.partner && (
            <span className="field-error" role="alert">
              {t('common.required')}
            </span>
          )}
        </label>
        <label>
          {t('sales.pf.col.source')}
          <input className="cell-input" value={d.sourceLabel ?? t('sales.pf.noSource')} disabled readOnly />
        </label>
        <label>
          {t('sales.pf.kind')}
          <select className="cell-input" value={d.kind} disabled={manual} onChange={(e) => set({ kind: Number(e.target.value) })}>
            <option value={ProformaKind.full}>{t('sales.pf.kind.1')}</option>
            <option value={ProformaKind.advance}>{t('sales.pf.kind.2')}</option>
          </select>
        </label>
        <label>
          {t('sales.doc.docDate')}
          <DateInput value={d.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('sales.doc.docDate')} />
        </label>
        <label>
          {t('sales.pf.dueDate')}
          <DateInput value={d.dueDate} onChange={(v) => set({ dueDate: v === '' ? null : v })} aria-label={t('sales.pf.dueDate')} />
        </label>
        {d.kind === ProformaKind.advance && (
          <>
            <label>
              {t('sales.pf.basis')}
              <select className="cell-input" value={d.basis} onChange={(e) => set({ basis: e.target.value === 'amount' ? 'amount' : 'pct' })}>
                <option value="pct">{t('sales.pf.basis.pct')}</option>
                <option value="amount">{t('sales.pf.basis.amount')}</option>
              </select>
            </label>
            <label>
              {t(d.basis === 'pct' ? 'sales.pf.advancePct' : 'sales.pf.advanceAmount')} *
              <input
                className="cell-input num"
                inputMode="decimal"
                value={d.basis === 'pct' ? d.advancePct : d.advanceAmount}
                aria-invalid={show && errors.advance}
                onChange={(e) => set(d.basis === 'pct' ? { advancePct: e.target.value } : { advanceAmount: e.target.value })}
              />
              {show && errors.advance && (
                <span className="field-error" role="alert">
                  {t('sales.doc.err.invalid')}
                </span>
              )}
            </label>
          </>
        )}
        <label>
          {t('sales.pf.email')}
          <input
            className="cell-input"
            type="email"
            value={d.email}
            placeholder={t('sales.doc.fromPartner')}
            onChange={(e) => set({ email: e.target.value })}
          />
        </label>
      </div>
      <label className="stacked">
        {t('sales.pf.note')}
        <textarea className="cell-input" rows={2} maxLength={1000} value={d.note} onChange={(e) => set({ note: e.target.value })} />
      </label>
      {manual ? (
        <>
          <h2>{t('sales.doc.lines')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.doc.col.item')}</th>
                <th scope="col">{t('sales.pf.lineText')}</th>
                <th scope="col">{t('sales.doc.col.uom')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.col.qty')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.col.price')}
                </th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {d.lines.map((l) => (
                <tr key={l.key} className={show && badLine(l) ? 'invalid' : ''}>
                  <td>
                    <VariantPicker value={l.variant} onChange={(v) => setLine(l.key, { variant: v, uomId: null })} />
                  </td>
                  <td>
                    <input
                      className="cell-input"
                      value={l.description}
                      maxLength={300}
                      onChange={(e) => setLine(l.key, { description: e.target.value })}
                      aria-label={t('sales.pf.lineText')}
                    />
                  </td>
                  <td>
                    <UomSelect
                      itemId={l.variant?.itemId ?? null}
                      value={l.uomId}
                      invalid={show && l.variant !== undefined && l.uomId === null}
                      label={t('sales.doc.col.uom')}
                      onChange={(id) => setLine(l.key, { uomId: id })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.qty}
                      onChange={(e) => setLine(l.key, { qty: e.target.value })}
                      aria-label={t('sales.doc.col.qty')}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.price}
                      onChange={(e) => setLine(l.key, { price: e.target.value })}
                      aria-label={t('sales.doc.col.price')}
                    />
                  </td>
                  <td>
                    <button type="button" className="btn ghost small" onClick={() => set({ lines: d.lines.filter((x) => x.key !== l.key) })}>
                      {t('sales.doc.removeLine')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <UomReadError itemIds={d.lines.map((l) => l.variant?.itemId)} />
          <AddLines
            onGrid={(added) =>
              set({
                lines: withGridLines(
                  d.lines,
                  added.map((g) => ({ ...emptyLine(), variant: { id: g.itemVariantId, label: g.variantLabel, itemId: g.itemId }, uomId: g.uomId, qty: g.qty })),
                  emptyLine(),
                ),
              })
            }
          >
            <button type="button" className="btn" onClick={() => set({ lines: [...d.lines, emptyLine()] })}>
              {t('sales.doc.addLine')}
            </button>
          </AddLines>
          {show && errors.lines && (
            <p className="field-error" role="alert">
              {t('sales.pf.err.lines')}
            </p>
          )}
        </>
      ) : (
        <p className="muted small">{t(d.kind === ProformaKind.advance ? 'sales.pf.advanceHelp' : 'sales.pf.fullHelp')}</p>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" onClick={() => leave(d.id === null ? '/vanzari/proforme' : `/vanzari/proforme/${d.id}`)}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy || (!dirty && d.id !== null)} onClick={save}>
          {t('common.save')}
        </button>
      </div>
    </section>
  );
}

type Action = 'send' | 'cancel';

/** Fisa proformei: valorile, liniile, incasarile legate (cu dezlegarea), emiterea, trimiterea, anularea si PDF-ul. */
export function ProformaPage() {
  const id = useId();
  const pf = useProforma(id);
  if (pf.data === undefined) {
    return (
      <Shell title={t('menu.salesProformas')}>
        {pf.isError ? (
          <LoadError message={errorText(pf.error)} onRetry={() => void pf.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </Shell>
    );
  }
  const h = pf.data.header;
  return (
    <Shell
      title={t('sales.pf.heading', { number: pfLabel(h.number, h.id) })}
      crumb={pfLabel(h.number, h.id)}
      sub={
        <>
          {h.partnerName} <span className={PROFORMA_PILL[h.status] ?? 'pill'}>{t(proformaStatusKey(h.status))}</span>{' '}
          <span className="pill">{t(`sales.pf.kind.${h.kind}` as TextKey)}</span>
        </>
      }
    >
      <ProformaBody key={h.id} pf={pf.data} />
    </Shell>
  );
}

function ProformaBody({ pf }: { readonly pf: ProformaDetail }) {
  const h = pf.header;
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run, download } = useRunner(h.rowVersion);
  const { form: action, open: openForm, close: done } = useActionForm<Action>();
  const [round, setRound] = useState(0);
  /** Acțiunile pe proforma salvată: justificarea începută se golește, cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      setRound((n) => n + 1);
      work();
    }, 'form');
  const s = h.status;
  return (
    <>
      <section className="card">
        <TotalsRow
          items={[
            { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
            { label: t('sales.doc.vat'), value: h.vatAmount },
            { label: t('sales.doc.total'), value: h.totalAmount },
            { label: t('sales.pf.paid'), value: h.paidAmount },
          ]}
        />
        <p className="muted small">
          {t('sales.pf.meta', { transaction: h.transactionCode, date: dateText(h.docDate), due: dateText(h.dueDate), by: h.createdByName })}
          {h.salesOrderId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/comenzi/${h.salesOrderId}`}>{docLabel('CV', h.salesOrderNumber, h.salesOrderId)}</Link>
            </>
          )}
          {h.salesQuoteId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/oferte/${h.salesQuoteId}`}>{docLabel('OV', h.salesQuoteNumber, h.salesQuoteId)}</Link>
            </>
          )}
          {h.advancePct != null && ` · ${t('sales.pf.advanceOf', { pct: numberText(h.advancePct) })}`}
        </p>
        {h.issuedAt != null && <p className="muted small">{t('sales.pf.issuedAt', { at: dateText(h.issuedAt, true) })}</p>}
        {h.cancelledAt != null && (
          <p className="banner error">{t('sales.order.cancelledAt', { at: dateText(h.cancelledAt, true), note: h.cancelNote ?? '' })}</p>
        )}
        {h.note != null && <p className="muted small">{h.note}</p>}
        <ErrorBanner message={error} />
        <div className="actions">
          {s === ProformaStatus.draft && can('Sales.Proforma.Edit') && (
            <Link className="btn" to={`/vanzari/proforme/${h.id}/editeaza`}>
              {t('sales.doc.edit')}
            </Link>
          )}
          {s === ProformaStatus.draft && can('Sales.Proforma.Issue') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                actOnSaved(() => {
                  done();
                  void run(
                    tracked(() => docsApi.issueProforma(h.id, version)),
                    t('sales.pf.issued'),
                  );
                })
              }
            >
              {t('sales.pf.issue')}
            </button>
          )}
          {s === ProformaStatus.issued && can('Sales.Proforma.Issue') && (
            <button type="button" className="btn" disabled={busy} onClick={() => openForm('send')}>
              {t('sales.doc.send')}
            </button>
          )}
          {(s === ProformaStatus.draft || s === ProformaStatus.issued) && can('Sales.Proforma.Cancel') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => openForm('cancel')}>
              {t('sales.doc.cancel')}
            </button>
          )}
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() =>
              void download(() => downloadFile(`/api/sales/proformas/${h.id}/pdf`, {}, `Proforma ${h.number ?? h.id}.pdf`), t('sales.doc.pdfDone'))
            }
          >
            {t('sales.doc.pdf')}
          </button>
        </div>
        {action === 'send' && (
          <SendForm
            defaultRecipient={h.email}
            busy={busy}
            onCancel={done}
            onSend={(channel, recipient) =>
              void run(
                tracked(() => docsApi.sendProforma(h.id, channel, recipient)),
                t('sales.doc.sent'),
                done,
              )
            }
          />
        )}
        {action === 'cancel' && (
          <TextForm
            label={t('sales.pf.cancelNote')}
            action={t('sales.doc.cancel')}
            required={false}
            busy={busy}
            onCancel={done}
            onSubmit={(note) =>
              actOnSaved(
                () =>
                  void run(
                    tracked(() => docsApi.cancelProforma(h.id, note.trim() === '' ? null : note.trim(), version)),
                    t('sales.doc.cancelledDone'),
                    () => {
                      done();
                      void navigate(`/vanzari/proforme/${h.id}`);
                    },
                  ),
              )
            }
          />
        )}
      </section>
      {h.salesOrderId == null && h.salesQuoteId == null && (
        <DraftPriceApproval
          kind="proforma"
          id={h.id}
          partnerId={h.partnerId}
          isDraft={s === ProformaStatus.draft}
          canEdit={can('Sales.Proforma.Edit')}
          sheetRound={round}
          version={version}
          tracked={tracked}
        />
      )}
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({pf.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.col.price')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.vat')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.col.value')}
              </th>
            </tr>
          </thead>
          <tbody>
            {pf.lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNo}</td>
                <td>{l.variantCode == null ? l.description : `${l.variantCode} · ${l.description}`}</td>
                <td className="num">{l.qty == null ? '—' : `${numberText(l.qty)} ${l.uomCode ?? ''}`}</td>
                <td className="num">{moneyText(l.unitPrice)}</td>
                <td className="num">{numberText(l.vatPercent)}%</td>
                <td className="num">{moneyText(l.netAmount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('sales.pf.payments')}</h2>
        {pf.payments.length === 0 ? (
          <p className="muted">{t('sales.pf.noPayments')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.pf.payment')}</th>
                <th scope="col">{t('sales.pf.paymentDate')}</th>
                <th scope="col" className="num">
                  {t('sales.pf.amount')}
                </th>
                <th scope="col">{t('sales.pf.matchedBy')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {pf.payments.map((p) => (
                <tr key={p.id}>
                  <td>
                    {p.number ?? `#${p.sourceDocumentId}`} <span className="muted small">{p.sourceModule}</span>
                  </td>
                  <td>{dateText(p.paymentDate)}</td>
                  <td className="num">
                    {moneyText(p.amount)} {h.currencyCode}
                  </td>
                  <td>{t(`sales.pf.matchedBy.${p.matchedBy}` as TextKey)}</td>
                  <td>
                    {can('Sales.Proforma.LinkPayment') && (
                      <button
                        type="button"
                        className="btn ghost small"
                        disabled={busy}
                        onClick={() =>
                          void run(
                            tracked(() => docsApi.unlinkPayment(h.id, p.id)),
                            t('sales.pf.unlinked'),
                          )
                        }
                      >
                        {t('sales.pf.unlink')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.pf.paymentsHelp')}</p>
      </section>
      <section className="card">
        <h2>{t('sales.doc.tab.trail')}</h2>
        <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.Proforma', documentId: h.id }} />
      </section>
    </>
  );
}
