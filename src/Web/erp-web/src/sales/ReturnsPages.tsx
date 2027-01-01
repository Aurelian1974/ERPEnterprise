import { compareDecimals, decimalOf, positiveDecimal, subtractDecimals } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { positionIn, withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { useDeliveryNote, useDeliveryNotes } from './deliveryApi';
import { useReasons, useRunner } from './DocumentParts';
import {
  DISPOSITIONS,
  Disposition,
  RETURN_PILL,
  RETURN_STATUSES,
  ReasonKind,
  ReturnStatus,
  dispositionKey,
  returnActions,
  returnLineErrors,
  returnStatusKey,
  returnsApi,
  useReturn,
  useReturns,
  type ReturnDetail,
} from './returnsApi';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';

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
        {t('module.Sales')} › <Link to="/vanzari/retururi">{t('menu.salesReturns')}</Link>
        {crumb !== undefined && <> › {crumb}</>}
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

const Loading = ({ query }: { readonly query: { isError: boolean; error: unknown; refetch: () => unknown } }) =>
  query.isError ? (
    <LoadError message={errorText(query.error)} onRetry={() => void query.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

/** Alegerea avizului sursa al unui retur nou: clientul, apoi unul dintre avizele lui validate. */
function SourcePicker({ onClose, canManual }: { readonly onClose: () => void; readonly canManual: boolean }) {
  const navigate = useNavigate();
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const notes = useDeliveryNotes(partner === undefined ? {} : { partnerId: partner.id }, partner !== undefined);
  const rows = (notes.data ?? []).filter((n) => n.number != null && n.status !== 1 && n.status !== 9);
  return (
    <section className="card" aria-label={t('sales.ret.new')}>
      <h2>{t('sales.ret.new')}</h2>
      <p className="muted small">{t('sales.ret.sourceHelp')}</p>
      <div className="form-grid">
        <label>
          {t('sales.doc.customer')} *
          <PartnerPicker value={partner} placeholder={t('sales.doc.customer')} onChange={setPartner} />
        </label>
      </div>
      {partner !== undefined && notes.data === undefined && <Loading query={notes} />}
      {partner !== undefined && notes.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.ret.noNotes')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.ret.col.note')}</th>
              <th scope="col">{t('sales.doc.docDate')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rows.map((n) => (
              <tr key={n.id}>
                <td>{n.number}</td>
                <td>{dateText(n.docDate)}</td>
                <td className="num">
                  <button type="button" className="btn" onClick={() => void navigate(`/vanzari/retururi/nou?aviz=${n.id}`)}>
                    {t('sales.ret.choose')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <div className="actions">
        <button type="button" className="btn" onClick={onClose}>
          {t('common.cancel')}
        </button>
        {canManual && partner !== undefined && (
          <button
            type="button"
            className="btn ghost"
            title={t('sales.ret.manualHelp')}
            onClick={() => void navigate(`/vanzari/retururi/nou?manual=1&client=${partner.id}&nume=${encodeURIComponent(partner.name)}`)}
          >
            {t('sales.ret.manual')}
          </button>
        )}
        {partner !== undefined && (
          <button
            type="button"
            className="btn ghost"
            title={t('sales.ret.depositHelp')}
            onClick={() => void navigate(`/vanzari/retururi/nou?sgr=1&client=${partner.id}&nume=${encodeURIComponent(partner.name)}`)}
          >
            {t('sales.ret.deposit')}
          </button>
        )}
      </div>
    </section>
  );
}

/** Vanzari › Retururi de la clienti (v6-01): sursa, motivul, starea, liniile fara decizie si nota de credit. */
export function ReturnsPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [pending, setPending] = useState(false);
  const [search, setSearch] = useState('');
  const [picking, setPicking] = useState(false);
  const list = useReturns({
    ...(status === undefined ? {} : { status }),
    ...(pending ? { pending } : {}),
    ...(search.trim() === '' ? {} : { search: search.trim() }),
  });
  const rows = list.data ?? [];
  const canEdit = user.data?.permissions.includes('Sales.Return.Edit') ?? false;
  const canManual = user.data?.permissions.includes('Sales.Return.WithoutSource') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesReturns')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.ret.title')}</h1>
          <div className="sub2">{t('sales.ret.subtitle')}</div>
        </div>
        <div className="actions">
          {canEdit && (
            <button type="button" className="btn primary" onClick={() => setPicking(true)}>
              {t('sales.ret.new')}
            </button>
          )}
        </div>
      </div>
      {picking && <SourcePicker canManual={canManual} onClose={() => setPicking(false)} />}
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.ret.search')}
            aria-label={t('sales.ret.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined && !pending ? 'chip on' : 'chip'}
              aria-pressed={status === undefined && !pending}
              onClick={() => {
                setStatus(undefined);
                setPending(false);
              }}
            >
              {t('sales.pf.all')}
            </button>
            <button
              type="button"
              className={pending ? 'chip on' : 'chip'}
              aria-pressed={pending}
              onClick={() => {
                setStatus(undefined);
                setPending(true);
              }}
            >
              {t('sales.ret.pendingDecision')}
            </button>
            {RETURN_STATUSES.map((s) => (
              <button
                key={s}
                type="button"
                className={status === s ? 'chip on' : 'chip'}
                aria-pressed={status === s}
                onClick={() => {
                  setStatus(s);
                  setPending(false);
                }}
              >
                {t(returnStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.ret.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.ret.col.return')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.ret.col.note')}</th>
                <th scope="col">{t('sales.ret.reason')}</th>
                <th scope="col" className="num">
                  {t('sales.ret.col.announced')}
                </th>
                <th scope="col" className="num">
                  {t('sales.ret.col.received')}
                </th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.ret.col.credit')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/retururi/${r.id}`)}>
                  <td>
                    <Link to={`/vanzari/retururi/${r.id}`} onClick={(e) => e.stopPropagation()}>
                      {r.number}
                    </Link>
                    <div className="muted small">
                      {dateText(r.docDate)} · {r.transactionCode}
                    </div>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>
                    {r.deliveryNoteId == null ? (
                      '—'
                    ) : (
                      <Link to={`/vanzari/avize/${r.deliveryNoteId}`} onClick={(e) => e.stopPropagation()}>
                        {r.deliveryNoteNumber ?? `#${r.deliveryNoteId}`}
                      </Link>
                    )}
                  </td>
                  <td>{r.reasonName}</td>
                  <td className="num">{numberText(r.qtyAnnounced)}</td>
                  <td className="num">{numberText(r.qtyReceived)}</td>
                  <td>
                    <span className={RETURN_PILL[r.status] ?? 'pill'}>{t(returnStatusKey(r.status))}</span>
                    {r.pendingLines > 0 && <div className="muted small">{t('sales.ret.pendingLines', { count: r.pendingLines })}</div>}
                  </td>
                  <td>
                    {r.creditNoteId == null ? (
                      '—'
                    ) : (
                      <Link to={`/vanzari/facturi/${r.creditNoteId}`} onClick={(e) => e.stopPropagation()}>
                        {r.creditNoteNumber ?? t('sales.cn.draft')}
                      </Link>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.ret.listHelp')}</p>
      </section>
    </div>
  );
}

interface LineDraft {
  readonly qty: string;
}

/** Returul nou din aviz (RC-AV): liniile avizului cu ce a ramas de returnat, motivul si documentul clientului. */
export function NewReturnPage() {
  const [params] = useSearchParams();
  const noteId = Number(params.get('aviz')) || undefined;
  const note = useDeliveryNote(noteId);
  const title = t('sales.ret.new');
  const customerId = Number(params.get('client')) || undefined;
  const deposit = params.get('sgr') === '1';
  if ((params.get('manual') === '1' || deposit) && customerId !== undefined) {
    const heading = deposit ? t('sales.ret.deposit') : t('sales.ret.manual');
    return (
      <Shell title={heading} crumb={heading} sub={t('sales.ret.manualSub', { customer: params.get('nume') ?? `#${customerId}` })}>
        <ManualReturnForm key={`${deposit ? 'sgr' : 'man'}-${customerId}`} partnerId={customerId} deposit={deposit} />
      </Shell>
    );
  }
  if (noteId === undefined)
    return (
      <Shell title={title}>
        <p className="banner warn">{t('sales.ret.noSource')}</p>
      </Shell>
    );
  if (note.data === undefined)
    return (
      <Shell title={title}>
        <Loading query={note} />
      </Shell>
    );
  return (
    <Shell title={title} crumb={title} sub={t('sales.ret.newHelp', { note: note.data.header.number ?? `#${noteId}`, customer: note.data.header.partnerName })}>
      <NewReturnForm key={noteId} note={note.data} />
    </Shell>
  );
}

function NewReturnForm({ note }: { readonly note: NonNullable<ReturnType<typeof useDeliveryNote>['data']> }) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const leave = useLeave();
  const h = note.header;
  const reasons = useReasons(ReasonKind.customerReturn);
  const lines = note.lines.filter((l) => l.isStockable);
  const [docDate, setDocDate] = useState(todayIso());
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [reasonNote, setReasonNote] = useState('');
  const [customerDocRef, setCustomerDocRef] = useState('');
  const [requiresPickup, setRequiresPickup] = useState(false);
  const [drafts, setDrafts] = useState<Record<number, LineDraft>>({});
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const { markClean } = useDraftGuard([
    docDate,
    reasonId,
    reasonNote,
    customerDocRef,
    requiresPickup,
    Object.entries(drafts).filter(([, line]) => line.qty !== ''),
  ]);
  const left = (l: (typeof lines)[number]) => positiveDecimal(subtractDecimals(l.qtyBase, l.reversedQtyBase));
  const errors = returnLineErrors(lines.map((l) => ({ lineId: l.id, qty: drafts[l.id]?.qty ?? '', max: left(l) })));
  const save = () => {
    setShow(true);
    if (stopped(errors.none || errors.bad.length > 0) || reasonId === undefined) return;
    const filled = lines.filter((l) => (drafts[l.id]?.qty ?? '').trim() !== '');
    void run(
      () =>
        withShownRows(
          returnsApi.save({
            id: null,
            docDate,
            partnerId: h.partnerId,
            deliveryNoteId: h.id,
            isDeposit: false,
            reasonId,
            reasonNote: reasonNote.trim() === '' ? null : reasonNote.trim(),
            customerDocRef: customerDocRef.trim() === '' ? null : customerDocRef.trim(),
            customerDocDate: null,
            complaintRef: null,
            requiresPickup,
            warehouseId: null,
            notes: null,
            lines: filled.map((l) => ({ deliveryNoteLineId: l.id, itemVariantId: null, qty: decimalOf(parseNumber(drafts[l.id]?.qty ?? '')) })),
            rowVersion: null,
          }),
          filled,
          (l) => l.lineNo,
        ),
      (r) => (r.warnings.length > 0 ? `${t('common.saved')} ${r.warnings.join(' ')}` : t('common.saved')),
      (r) => {
        markClean();
        void navigate(`/vanzari/retururi/${r.id}`);
      },
    );
  };
  return (
    <>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('sales.doc.docDate')}
            <DateInput value={docDate} required onChange={setDocDate} aria-label={t('sales.doc.docDate')} />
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
            {t('sales.ret.customerDocRef')}
            <input className="cell-input" value={customerDocRef} maxLength={50} onChange={(e) => setCustomerDocRef(e.target.value)} />
          </label>
          <label className="check">
            <input type="checkbox" checked={requiresPickup} onChange={(e) => setRequiresPickup(e.target.checked)} />
            {t('sales.ret.requiresPickup')}
          </label>
        </div>
        <label className="stacked">
          {t('sales.ret.reasonNote')}
          <textarea className="cell-input" rows={2} maxLength={500} value={reasonNote} onChange={(e) => setReasonNote(e.target.value)} />
        </label>
      </section>
      <section className="card">
        <h2>{t('sales.doc.lines')}</h2>
        {lines.length === 0 ? (
          <p className="muted">{t('sales.ret.noStockLines')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">{t('sales.doc.col.item')}</th>
                <th scope="col" className="num">
                  {t('sales.ret.col.delivered')}
                </th>
                <th scope="col" className="num">
                  {t('sales.ret.col.left')}
                </th>
                <th scope="col" className="num">
                  {t('sales.ret.col.qty')}
                </th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => (
                <tr key={l.id}>
                  <td>{l.lineNo}</td>
                  <td>
                    {l.variantCode} · {l.variantName}
                  </td>
                  <td className="num">
                    {numberText(l.qtyBase)} {l.uomCode}
                  </td>
                  <td className="num">{numberText(left(l))}</td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={drafts[l.id]?.qty ?? ''}
                      disabled={compareDecimals(left(l)) <= 0}
                      aria-label={`${t('sales.ret.col.qty')} ${l.variantCode}`}
                      aria-invalid={show && errors.bad.includes(l.id)}
                      onChange={(e) => setDrafts({ ...drafts, [l.id]: { qty: e.target.value } })}
                    />
                    {show && errors.bad.includes(l.id) && (
                      <span className="field-error" role="alert">
                        {t('sales.ret.err.qty', { max: numberText(left(l)) })}
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {show && errors.none && (
          <p className="field-error" role="alert">
            {t('sales.ret.err.noLines')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn" onClick={() => leave('/vanzari/retururi')}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      </section>
    </>
  );
}

interface ManualLine {
  readonly key: number;
  readonly variant?: { id: number; label: string } | undefined;
  readonly qty: string;
  readonly cost: string;
}

/**
 * Returul fara aviz (RC-MAN, V6 3.1; dreptul Sales.Return.WithoutSource): clientul, gestiunea in care revine marfa, motivul scris (52702) si liniile
 * cu articolul stocabil, cantitatea si, optional, costul unitar in lei (gol = costul curent al articolului). Nu se crediteaza pe retur: nota de credit se
 * face pe valoare (decizia V6.1).
 */
/**
 * Returul fara aviz (RC-MAN: gestiunea de livrare, explicatia scrisa, costul optional) sau returul ambalajelor SGR goale (RC-SGR, V6 3.7: gestiunea de
 * ambalaje SGR, garantia din lista de preturi a clientului, fara cost introdus; serverul refuza ce trece de ambalajele livrate).
 */
function ManualReturnForm({ partnerId, deposit }: { readonly partnerId: number; readonly deposit: boolean }) {
  const navigate = useNavigate();
  const leave = useLeave();
  const reasons = useReasons(ReasonKind.customerReturn);
  const [docDate, setDocDate] = useState(todayIso());
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [reasonNote, setReasonNote] = useState('');
  const [customerDocRef, setCustomerDocRef] = useState('');
  const [warehouseId, setWarehouseId] = useState<number | undefined>();
  const stopped = useErrorStop();
  const [lines, setLines] = useState<readonly ManualLine[]>([{ key: 1, qty: '', cost: '' }]);
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const { markClean } = useDraftGuard([
    docDate,
    reasonId,
    reasonNote,
    customerDocRef,
    warehouseId,
    lines.filter((l) => l.variant !== undefined || l.qty !== '' || l.cost !== ''),
  ]);
  const filled = lines.filter((l) => l.variant !== undefined);
  const badQty = (l: ManualLine) => !(parseNumber(l.qty) > 0);
  const badCost = (l: ManualLine) => l.cost.trim() !== '' && !(parseNumber(l.cost) >= 0);
  const update = (key: number, patch: Partial<ManualLine>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const save = () => {
    setShow(true);
    if (stopped(filled.some((l) => badQty(l) || badCost(l)))) return;
    if (reasonId === undefined || (!deposit && reasonNote.trim() === '') || warehouseId === undefined || filled.length === 0) return;
    void run(
      () =>
        withShownRows(
          returnsApi.save({
            id: null,
            docDate,
            partnerId,
            deliveryNoteId: null,
            reasonId,
            reasonNote: reasonNote.trim() === '' ? null : reasonNote.trim(),
            isDeposit: deposit,
            customerDocRef: customerDocRef.trim() === '' ? null : customerDocRef.trim(),
            customerDocDate: null,
            complaintRef: null,
            requiresPickup: false,
            warehouseId,
            notes: null,
            lines: filled.map((l) => ({
              deliveryNoteLineId: null,
              itemVariantId: l.variant?.id ?? null,
              qty: decimalOf(parseNumber(l.qty)),
              ...(deposit || l.cost.trim() === '' ? {} : { unitCostRon: decimalOf(parseNumber(l.cost)) }),
            })),
            rowVersion: null,
          }),
          filled,
          positionIn(lines),
        ),
      (r) => (r.warnings.length > 0 ? `${t('common.saved')} ${r.warnings.join(' ')}` : t('common.saved')),
      (r) => {
        markClean();
        void navigate(`/vanzari/retururi/${r.id}`);
      },
    );
  };
  return (
    <>
      <section className="card">
        <p className="banner info">{deposit ? t('sales.ret.depositHelp') : t('sales.ret.manualHelp')}</p>
        <div className="form-grid">
          <label>
            {t('sales.doc.docDate')}
            <DateInput value={docDate} required onChange={setDocDate} aria-label={t('sales.doc.docDate')} />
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
            {deposit ? t('sales.ret.depositWarehouse') : t('sales.ret.warehouse')} *
            <WarehouseSelect
              value={warehouseId}
              allowAll={false}
              onChange={setWarehouseId}
              label={deposit ? t('sales.ret.depositWarehouse') : t('sales.ret.warehouse')}
            />
            {show && warehouseId === undefined && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.ret.customerDocRef')}
            <input className="cell-input" value={customerDocRef} maxLength={50} onChange={(e) => setCustomerDocRef(e.target.value)} />
          </label>
        </div>
        <label className="stacked">
          {t('sales.ret.reasonNote')}
          {deposit ? '' : ' *'}
          <textarea className="cell-input" rows={2} maxLength={500} value={reasonNote} onChange={(e) => setReasonNote(e.target.value)} />
        </label>
        {show && !deposit && reasonNote.trim() === '' && (
          <span className="field-error" role="alert">
            {t('sales.ret.err.manualReason')}
          </span>
        )}
      </section>
      <section className="card">
        <h2>{t('sales.doc.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col" className="num">
                {t('sales.ret.col.qty')}
              </th>
              {!deposit && (
                <th scope="col" className="num">
                  {t('sales.ret.col.unitCost')}
                </th>
              )}
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={l.key}>
                <td>{i + 1}</td>
                <td>
                  <VariantPicker value={l.variant} onChange={(v) => update(l.key, { variant: v === undefined ? undefined : { id: v.id, label: v.label } })} />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.qty}
                    aria-label={`${t('sales.ret.col.qty')} ${i + 1}`}
                    aria-invalid={show && l.variant !== undefined && badQty(l)}
                    onChange={(e) => update(l.key, { qty: e.target.value })}
                  />
                  {show && l.variant !== undefined && badQty(l) && (
                    <span className="field-error" role="alert">
                      {t('sales.ret.err.positive')}
                    </span>
                  )}
                </td>
                {!deposit && (
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.cost}
                      placeholder={t('sales.ret.currentCost')}
                      aria-label={`${t('sales.ret.col.unitCost')} ${i + 1}`}
                      aria-invalid={show && badCost(l)}
                      onChange={(e) => update(l.key, { cost: e.target.value })}
                    />
                  </td>
                )}
                <td className="num">
                  {lines.length > 1 && (
                    <button type="button" className="btn ghost" aria-label={t('common.remove')} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}>
                      ×
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <button type="button" className="btn ghost" onClick={() => setLines([...lines, { key: Math.max(...lines.map((l) => l.key)) + 1, qty: '', cost: '' }])}>
          {t('sales.doc.addLine')}
        </button>
        {show && filled.length === 0 && (
          <p className="field-error" role="alert">
            {t('sales.ret.err.noLines')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn" onClick={() => leave('/vanzari/retururi')}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      </section>
    </>
  );
}

/** Returul (v6-02): sursa, liniile cu loturile si costul iesirii, receptia, decizia de calitate si nota de credit. */
export function ReturnPage() {
  const id = useId();
  const ret = useReturn(id);
  if (ret.data === undefined)
    return (
      <Shell title={t('menu.salesReturns')}>
        <Loading query={ret} />
      </Shell>
    );
  const h = ret.data.header;
  return (
    <Shell
      title={t('sales.ret.heading', { number: h.number })}
      crumb={h.number}
      sub={
        <>
          {h.partnerName} <span className={RETURN_PILL[h.status] ?? 'pill'}>{t(returnStatusKey(h.status))}</span>{' '}
          <span className="pill">{h.transactionCode}</span>
          {h.policyOverride && (
            <>
              {' '}
              <span className="pill warn">{t('sales.ret.policyOverride')}</span>
            </>
          )}
        </>
      }
    >
      <ReturnBody key={h.id} detail={ret.data} />
    </Shell>
  );
}

function ReturnBody({ detail }: { readonly detail: ReturnDetail }) {
  const stopped = useErrorStop();
  const h = detail.header;
  const navigate = useNavigate();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run } = useRunner(h.rowVersion);
  const actions = returnActions(h, detail.lines);
  const [received, setReceived] = useState<Record<number, string>>({});
  const [decisions, setDecisions] = useState<Record<number, { disposition: number; note: string }>>({});
  const [show, setShow] = useState(false);
  // Numai campurile starii curente: ce s-a scris inainte ca recitirea sa schimbe starea nu mai e pe ecran si nu se mai poate salva.
  const guard = useDraftGuard([actions.receive ? received : {}, actions.decide ? decisions : {}]);
  const clear = () => {
    setReceived({});
    setDecisions({});
    setShow(false);
    guard.markClean();
  };
  /** Actiunile pe returul salvat: cantitatile si deciziile nesalvate se pierd numai cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      clear();
      work();
    }, 'form');
  const waiting = detail.lines.filter((l) => l.disposition === Disposition.pending && Number(l.qtyReceived) > 0);
  const badReceived = detail.lines
    .filter((l) => {
      const text = received[l.id];
      if (text === undefined || text.trim() === '') return false;
      const v = parseNumber(text);
      return Number.isNaN(v) || v < 0 || v > Number(l.qtyAnnounced);
    })
    .map((l) => l.id);
  const receive = () => {
    setShow(true);
    if (stopped(badReceived.length > 0)) return;
    const filled = detail.lines.filter((l) => (received[l.id] ?? '').trim() !== '');
    const changed = filled.map((l) => ({ lineId: l.id, qtyReceived: parseNumber(received[l.id] ?? '') }));
    void run(
      tracked(() => withShownRows(returnsApi.receive(h.id, changed.length === 0 ? null : changed, version), filled, (l) => l.lineNo)),
      (r) => t(returnStatusKey(r.status)),
      clear,
    );
  };
  const decide = () => {
    setShow(true);
    if (waiting.some((l) => decisions[l.id] === undefined)) return;
    void run(
      tracked(() =>
        withShownRows(
          returnsApi.decide(
            h.id,
            waiting.map((l) => ({
              lineId: l.id,
              disposition: decisions[l.id]?.disposition ?? Disposition.restock,
              note: (decisions[l.id]?.note ?? '').trim() === '' ? null : (decisions[l.id]?.note ?? '').trim(),
            })),
            version,
          ),
          waiting,
          (l) => l.lineNo,
        ),
      ),
      (r) => (r.creditNoteId == null ? t('sales.ret.decided') : t('sales.ret.decidedWithCredit')),
      clear,
    );
  };
  return (
    <>
      <section className="card">
        <dl className="facts">
          <dt>{t('sales.ret.col.note')}</dt>
          <dd>
            {h.deliveryNoteId == null ? (
              h.isDeposit ? (
                t('sales.ret.depositSource')
              ) : (
                t('sales.ret.withoutSource')
              )
            ) : (
              <>
                <Link to={`/vanzari/avize/${h.deliveryNoteId}`}>{h.deliveryNoteNumber ?? `#${h.deliveryNoteId}`}</Link> · {dateText(h.deliveryNoteDate)}
              </>
            )}
          </dd>
          <dt>{t('sales.doc.docDate')}</dt>
          <dd>
            {dateText(h.docDate)} · {h.createdByName}
          </dd>
          <dt>{t('sales.ret.reason')}</dt>
          <dd>
            {h.reasonCode} · {h.reasonName}
            {h.reasonNote != null && <span className="muted small"> · {h.reasonNote}</span>}
          </dd>
          <dt>{t('sales.ret.customerDocRef')}</dt>
          <dd>{h.customerDocRef ?? '—'}</dd>
          <dt>{t('sales.ret.quality')}</dt>
          <dd>
            {t(h.qualityCheck ? 'sales.ret.quality.check' : 'sales.ret.quality.direct')}
            {h.requiresPickup && ` · ${t('sales.ret.requiresPickup')}`}
          </dd>
          {h.approvalValidUntil != null && (
            <>
              <dt>{t('sales.ret.approvalValidUntil')}</dt>
              <dd>{dateText(h.approvalValidUntil)}</dd>
            </>
          )}
          {h.receivedAt != null && (
            <>
              <dt>{t('sales.ret.receivedAt')}</dt>
              <dd>{dateText(h.receivedAt, true)}</dd>
            </>
          )}
          <dt>{t('sales.ret.cost')}</dt>
          <dd>{moneyText(h.costAmountRon)} RON</dd>
          <dt>{t('sales.ret.col.credit')}</dt>
          <dd>{h.creditNoteId == null ? '—' : <Link to={`/vanzari/facturi/${h.creditNoteId}`}>{h.creditNoteNumber ?? t('sales.cn.draft')}</Link>}</dd>
        </dl>
        <ErrorBanner message={error} />
        <div className="actions">
          {actions.approve && can('Sales.Return.Approve') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      tracked(() => returnsApi.approve(h.id, version)),
                      t('sales.ret.approved'),
                    ),
                )
              }
            >
              {t('sales.ret.approve')}
            </button>
          )}
          {actions.receive && can('Sales.Return.Receive') && (
            <button type="button" className="btn primary" disabled={busy} onClick={receive}>
              {t('sales.ret.receive')}
            </button>
          )}
          {actions.credit && can('Sales.Credit.Edit') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => returnsApi.creditNote(h.id),
                  t('sales.ret.creditCreated'),
                  (r) => void navigate(`/vanzari/facturi/${r.id}`),
                )
              }
            >
              {t('sales.ret.createCredit')}
            </button>
          )}
          {actions.cancel && can('Sales.Return.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      tracked(() => returnsApi.cancel(h.id, version)),
                      t('sales.ret.cancelled'),
                    ),
                )
              }
            >
              {t('sales.ret.cancel')}
            </button>
          )}
        </div>
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({detail.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.ret.col.lot')}</th>
              <th scope="col" className="num">
                {t('sales.ret.col.announced')}
              </th>
              <th scope="col" className="num">
                {t('sales.ret.col.received')}
              </th>
              <th scope="col" className="num">
                {t('sales.ret.col.unitCost')}
              </th>
              <th scope="col" className="num">
                {t('sales.ret.col.toCredit')}
              </th>
              <th scope="col">{t('sales.ret.col.disposition')}</th>
            </tr>
          </thead>
          <tbody>
            {detail.lines.map((l) => {
              const lots = detail.lots
                .filter((x) => x.lineId === l.id && x.lotCode != null)
                .map((x) => `${x.lotCode} (${numberText(x.qtyBase)})`)
                .join(', ');
              return (
                <tr key={l.id}>
                  <td>{l.lineNo}</td>
                  <td>
                    {l.variantCode} · {l.variantName}
                    <div className="muted small">
                      {moneyText(l.unitPrice)} · {numberText(l.vatPercent)}%
                    </div>
                  </td>
                  <td>{lots === '' ? '—' : lots}</td>
                  <td className="num">
                    {numberText(l.qtyAnnounced)} {l.uomCode}
                  </td>
                  <td className="num">
                    {actions.receive && can('Sales.Return.Receive') ? (
                      <>
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={received[l.id] ?? ''}
                          placeholder={numberText(l.qtyAnnounced)}
                          aria-label={`${t('sales.ret.col.received')} ${l.variantCode}`}
                          aria-invalid={show && badReceived.includes(l.id)}
                          onChange={(e) => setReceived({ ...received, [l.id]: e.target.value })}
                        />
                        {show && badReceived.includes(l.id) && (
                          <span className="field-error" role="alert">
                            {t('sales.ret.err.qty', { max: numberText(l.qtyAnnounced) })}
                          </span>
                        )}
                      </>
                    ) : (
                      numberText(l.qtyReceived)
                    )}
                  </td>
                  <td className="num">{l.unitCostRon == null ? '—' : numberText(l.unitCostRon)}</td>
                  <td className="num">
                    {numberText(l.creditQty)}
                    {Number(l.uninvoicedQty) > 0 && <div className="muted small">{t('sales.ret.uninvoiced', { qty: numberText(l.uninvoicedQty) })}</div>}
                  </td>
                  <td>
                    {actions.decide && can('Sales.Return.Disposition') && l.disposition === Disposition.pending && Number(l.qtyReceived) > 0 ? (
                      <>
                        <select
                          className="cell-input"
                          value={decisions[l.id]?.disposition ?? ''}
                          aria-label={`${t('sales.ret.col.disposition')} ${l.variantCode}`}
                          onChange={(e) => {
                            const rest = Object.fromEntries(Object.entries(decisions).filter(([key]) => Number(key) !== l.id));
                            setDecisions(
                              e.target.value === '' ? rest : { ...rest, [l.id]: { disposition: Number(e.target.value), note: decisions[l.id]?.note ?? '' } },
                            );
                          }}
                        >
                          <option value="">{t('sales.ret.chooseDisposition')}</option>
                          {DISPOSITIONS.map((d) => (
                            <option key={d} value={d}>
                              {t(dispositionKey(d))}
                            </option>
                          ))}
                        </select>
                        {decisions[l.id] !== undefined && (
                          <input
                            className="cell-input"
                            value={decisions[l.id]?.note ?? ''}
                            maxLength={300}
                            placeholder={t('field.notes')}
                            aria-label={`${t('field.notes')} ${l.variantCode}`}
                            onChange={(e) =>
                              setDecisions({ ...decisions, [l.id]: { disposition: decisions[l.id]?.disposition ?? Disposition.restock, note: e.target.value } })
                            }
                          />
                        )}
                        {show && decisions[l.id] === undefined && (
                          <span className="field-error" role="alert">
                            {t('common.required')}
                          </span>
                        )}
                      </>
                    ) : (
                      <>
                        {l.disposition === Disposition.pending
                          ? h.status === ReturnStatus.received
                            ? t(dispositionKey(l.disposition))
                            : '—'
                          : t(dispositionKey(l.disposition))}
                        {l.dispositionByName != null && (
                          <div className="muted small">
                            {l.dispositionByName} · {dateText(l.dispositionAt, true)}
                            {l.dispositionNote != null && ` · ${l.dispositionNote}`}
                          </div>
                        )}
                      </>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {actions.decide && can('Sales.Return.Disposition') && waiting.length > 0 && (
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy} onClick={decide}>
              {t('sales.ret.decide')}
            </button>
          </div>
        )}
        <p className="muted small">{t('sales.ret.lockedHelp')}</p>
      </section>
      <section className="card">
        <h2>{t('sales.doc.tab.trail')}</h2>
        <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.CustomerReturn', documentId: h.id }} />
      </section>
    </>
  );
}
