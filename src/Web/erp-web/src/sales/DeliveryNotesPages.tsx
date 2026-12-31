import { decimalOf, decimalOrNull, sumAmounts } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { ACTION_FORM, useActionForm } from '../components/useActionForm';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useLeave } from '../components/useLeave';
import { useMergedDraft } from '../components/useMergedDraft';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { DocumentTrailPanel } from '../purchasing/DocumentTrailPanel';
import { UomReadError, UomSelect } from '../purchasing/UomSelect';
import { GenerationWizard } from '../transactions/GenerationWizard';
import { ReasonForm, TotalsRow, useReasons, useRunner } from './DocumentParts';
import {
  DeliveryReason,
  ET_PILL,
  EtStatus,
  NOTE_PILL,
  NOTE_STATUSES,
  NoteStatus,
  deliveryApi,
  etStatusKey,
  noteLabel,
  noteStatusKey,
  receiptIssues,
  reversalPicks,
  transactionFor,
  uninvoicedByCustomer,
  useDeclarations,
  useDeliveryNote,
  useDeliveryNotes,
  useUninvoiced,
  type NoteDetail,
  type NoteLine,
  type SaveNote,
} from './deliveryApi';
import { docLabel } from './documentsApi';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

const CONSIGNMENT = 'DeliveryNote.Consignment';
const AT_THIRD_PARTY = 5;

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
        {t('module.Sales')} › <Link to="/vanzari/avize">{t('menu.salesDeliveryNotes')}</Link>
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

/** Vanzari › Avize (v4-06): starea, valoarea, codul UIT, confirmarea; avizul nou din comenzi (asistentul) sau fara comanda. */
export function DeliveryNotesPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const [wizard, setWizard] = useState(false);
  const list = useDeliveryNotes({ ...(status === undefined ? {} : { status }), ...(search.trim() === '' ? {} : { search: search.trim() }) });
  const rows = list.data ?? [];
  const canEdit = user.data?.permissions.includes('Sales.DeliveryNote.Edit') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesDeliveryNotes')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.dn.title')}</h1>
          <div className="sub2">{t('sales.dn.subtitle')}</div>
        </div>
        <div className="actions">
          <Link className="btn" to="/vanzari/avize/nefacturate">
            {t('menu.salesUninvoiced')}
          </Link>
          {canEdit && (
            <button type="button" className="btn primary" onClick={() => setWizard(true)}>
              {t('sales.dn.new')}
            </button>
          )}
        </div>
      </div>
      {wizard && (
        <section className="card">
          <GenerationWizard
            documentType="Sales.DeliveryNote"
            onManual={(tx) => void navigate(`/vanzari/avize/nou?tx=${tx.id}${tx.behavior === CONSIGNMENT ? '&consignatie=1' : ''}`)}
            onGenerate={(tx, picks) => deliveryApi.generateNote(tx.id, picks)}
            onGenerated={(saved) => void navigate(`/vanzari/avize/${saved.id}`)}
            onClose={() => setWizard(false)}
          />
        </section>
      )}
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.dn.search')}
            aria-label={t('sales.dn.search')}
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
            {NOTE_STATUSES.map((s) => (
              <button key={s} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(noteStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.dn.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.dn.col.note')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.dn.col.kind')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.et.uit')}</th>
                <th scope="col">{t('sales.dn.deliveredAt')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((n) => (
                <tr key={n.id} className="clickable" onClick={() => void navigate(`/vanzari/avize/${n.id}`)}>
                  <td>
                    <Link to={`/vanzari/avize/${n.id}`} onClick={(e) => e.stopPropagation()}>
                      {noteLabel(n.number, n.id)}
                    </Link>
                    <div className="muted small">{dateText(n.docDate)}</div>
                  </td>
                  <td>{n.partnerName}</td>
                  <td>
                    {n.transactionCode}
                    {n.isConsignment && (
                      <>
                        {' '}
                        <span className="pill info">{t('sales.dn.consignment')}</span>
                      </>
                    )}
                    {n.isReversal && (
                      <>
                        {' '}
                        <span className="pill off">{t('sales.dn.reversal')}</span>
                      </>
                    )}
                  </td>
                  <td>
                    <span className={NOTE_PILL[n.status] ?? 'pill'}>{t(noteStatusKey(n.status))}</span>
                  </td>
                  <td>
                    {n.uit ??
                      (n.eTransportStatus === EtStatus.none ? (
                        '—'
                      ) : (
                        <span className={ET_PILL[n.eTransportStatus] ?? 'pill'}>{t(etStatusKey(n.eTransportStatus))}</span>
                      ))}
                  </td>
                  <td>{dateText(n.deliveredAt, true) || '—'}</td>
                  <td className="num">
                    {n.isConsignment ? (
                      '—'
                    ) : (
                      <>
                        {moneyText(n.totalAmount)} <span className="muted small">{n.currencyCode}</span>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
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
  readonly discount: string;
}
interface NoteDraft {
  readonly partner: { id: number; name: string } | undefined;
  readonly warehouseId: number | undefined;
  readonly consignmentWarehouseId: number | undefined;
  readonly docDate: string;
  readonly vehicleNo: string;
  readonly driverName: string;
  readonly printValues: boolean;
  readonly note: string;
  readonly lines: readonly LineDraft[];
}

let lineKey = 1;
const emptyLine = (): LineDraft => ({ key: lineKey++, variant: undefined, uomId: null, qty: '', price: '', discount: '' });
const badQty = (text: string) => {
  const v = parseNumber(text);
  return Number.isNaN(v) || v <= 0;
};
const badOptional = (text: string, max?: number) => {
  if (text.trim() === '') return false;
  const v = parseNumber(text);
  return Number.isNaN(v) || v < 0 || (max !== undefined && v > max);
};
const badLine = (l: LineDraft) => l.variant === undefined || l.uomId === null || badQty(l.qty) || badOptional(l.price) || badOptional(l.discount, 100);

/** Erorile avizului fara comanda: clientul, gestiunea, gestiunea de consignatie (la AV-CSG) si liniile (cantitate pozitiva, pret si discount optionale). */
export function manualNoteErrors(d: NoteDraft, consignment: boolean) {
  return {
    partner: d.partner === undefined,
    warehouse: d.warehouseId === undefined,
    consignment: consignment && (d.consignmentWarehouseId === undefined || d.consignmentWarehouseId === d.warehouseId),
    lines: d.lines.length === 0 || d.lines.some(badLine),
  };
}

function toSave(d: NoteDraft, transactionTypeId: number, consignment: boolean): SaveNote {
  const text = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    id: null,
    transactionTypeId,
    docDate: d.docDate,
    partnerId: d.partner?.id ?? 0,
    deliveryPointId: null,
    warehouseId: d.warehouseId ?? null,
    currencyCode: null,
    customerOrderRef: null,
    shippingMethodId: null,
    carrierPartnerId: null,
    vehicleNo: text(d.vehicleNo),
    trailerNo: null,
    driverName: text(d.driverName),
    delegateName: null,
    delegateIdDocument: null,
    packagesCount: null,
    netWeightKg: null,
    grossWeightKg: null,
    printValues: !consignment && d.printValues,
    noteToCustomer: text(d.note),
    lines: d.lines.map((l) => ({
      salesOrderLineId: null,
      itemVariantId: l.variant?.id ?? 0,
      uomId: l.uomId,
      qty: decimalOf(parseNumber(l.qty)),
      unitPrice: consignment ? null : decimalOrNull(optionalNumber(l.price)),
      discountPct: consignment ? null : decimalOrNull(optionalNumber(l.discount)),
      customerItemCode: null,
      lots: null,
    })),
    rowVersion: null,
    consignmentWarehouseId: consignment ? (d.consignmentWarehouseId ?? null) : null,
  };
}

/** Avizul fara comanda (AV-MAN, pretul din motorul de pret daca nu e scris) sau de consignatie (AV-CSG, catre gestiunea „La terti” a clientului, fara valori). */
export function NewDeliveryNotePage() {
  const stopped = useErrorStop();
  const [params] = useSearchParams();
  const tx = Number(params.get('tx')) || undefined;
  const consignment = params.get('consignatie') === '1';
  const navigate = useNavigate();
  const leave = useLeave();
  const [d, setD] = useState<NoteDraft>(() => ({
    partner: undefined,
    warehouseId: undefined,
    consignmentWarehouseId: undefined,
    docDate: todayIso(),
    vehicleNo: '',
    driverName: '',
    printValues: true,
    note: '',
    lines: [emptyLine()],
  }));
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const { markClean } = useDraftGuard(d);
  const warehouses = useWarehouses('');
  const all = (warehouses.data?.warehouses ?? []).filter((w) => w.isActive && !w.isBlocked);
  const atCustomer = all.filter((w) => w.kind === AT_THIRD_PARTY && w.thirdPartyId === d.partner?.id);
  const errors = manualNoteErrors(d, consignment);
  const set = (patch: Partial<NoteDraft>) => setD({ ...d, ...patch });
  const setLine = (key: number, patch: Partial<LineDraft>) => set({ lines: d.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const title = t(consignment ? 'sales.dn.newConsignment' : 'sales.dn.newManual');
  if (tx === undefined)
    return (
      <Shell title={title}>
        <p className="banner warn">{t('sales.dn.noTransaction')}</p>
      </Shell>
    );
  const save = () => {
    setShow(true);
    if (stopped(errors.partner || errors.warehouse || errors.consignment || errors.lines)) return;
    void run(
      () => deliveryApi.saveNote(toSave(d, tx, consignment)),
      t('common.saved'),
      (r) => {
        markClean();
        void navigate(`/vanzari/avize/${r.id}`);
      },
    );
  };
  return (
    <Shell title={title} crumb={title} sub={t(consignment ? 'sales.dn.consignmentHelp' : 'sales.dn.manualHelp')}>
      <section className="card">
        {warehouses.isLoadingError && <LoadError message={errorText(warehouses.error)} onRetry={() => void warehouses.refetch()} />}
        <div className="form-grid">
          <label>
            {t('sales.doc.customer')} *
            <PartnerPicker
              value={d.partner}
              placeholder={t('sales.doc.customer')}
              onChange={(p) => set({ partner: p === undefined ? undefined : { id: p.id, name: p.name }, consignmentWarehouseId: undefined })}
            />
            {show && errors.partner && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.doc.warehouse')} *
            <select
              className="cell-input"
              value={d.warehouseId ?? ''}
              onChange={(e) => set({ warehouseId: e.target.value === '' ? undefined : Number(e.target.value) })}
            >
              <option value="">{t('inv.lot.chooseWarehouse')}</option>
              {all
                .filter((w) => w.kind !== AT_THIRD_PARTY)
                .map((w) => (
                  <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
                ))}
            </select>
            {show && errors.warehouse && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          {consignment && (
            <label>
              {t('sales.dn.consignmentWarehouse')} *
              <select
                className="cell-input"
                value={d.consignmentWarehouseId ?? ''}
                onChange={(e) => set({ consignmentWarehouseId: e.target.value === '' ? undefined : Number(e.target.value) })}
              >
                <option value="">
                  {t(
                    d.partner === undefined
                      ? 'sales.dn.chooseCustomerFirst'
                      : atCustomer.length === 0
                        ? 'sales.dn.noConsignmentWarehouse'
                        : 'inv.lot.chooseWarehouse',
                  )}
                </option>
                {atCustomer.map((w) => (
                  <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
                ))}
              </select>
              {show && errors.consignment && (
                <span className="field-error" role="alert">
                  {t('sales.dn.err.consignmentWarehouse')}
                </span>
              )}
            </label>
          )}
          <label>
            {t('sales.doc.docDate')}
            <DateInput value={d.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('sales.doc.docDate')} />
          </label>
          <label>
            {t('sales.dn.vehicleNo')}
            <input className="cell-input" value={d.vehicleNo} maxLength={20} onChange={(e) => set({ vehicleNo: e.target.value })} />
          </label>
          <label>
            {t('sales.dn.driverName')}
            <input className="cell-input" value={d.driverName} maxLength={100} onChange={(e) => set({ driverName: e.target.value })} />
          </label>
          {!consignment && (
            <label className="check">
              <input type="checkbox" checked={d.printValues} onChange={(e) => set({ printValues: e.target.checked })} />
              {t('sales.dn.printValues')}
            </label>
          )}
        </div>
        <label className="stacked">
          {t('sales.dn.noteToCustomer')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={d.note} onChange={(e) => set({ note: e.target.value })} />
        </label>
        <h2>{t('sales.doc.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.doc.col.uom')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              {!consignment && (
                <>
                  <th scope="col" className="num">
                    {t('sales.doc.col.price')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.dn.discount')}
                  </th>
                </>
              )}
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
                {!consignment && (
                  <>
                    <td>
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.price}
                        placeholder={t('sales.dn.priceFromList')}
                        onChange={(e) => setLine(l.key, { price: e.target.value })}
                        aria-label={t('sales.doc.col.price')}
                      />
                    </td>
                    <td>
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={l.discount}
                        onChange={(e) => setLine(l.key, { discount: e.target.value })}
                        aria-label={t('sales.dn.discount')}
                      />
                    </td>
                  </>
                )}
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
            {t('sales.dn.err.lines')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => leave('/vanzari/avize')}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      </section>
    </Shell>
  );
}

/** Fisa avizului (v4-03): antetul cu transportul si UIT-ul, liniile cu loturile, valorile, e-Transport, plecarea, confirmarea, stornarea, drumul documentului. */
export function DeliveryNotePage() {
  const id = useId();
  const note = useDeliveryNote(id);
  if (note.data === undefined)
    return (
      <Shell title={t('menu.salesDeliveryNotes')}>
        <Loading query={note} />
      </Shell>
    );
  const h = note.data.header;
  const label = noteLabel(h.number, h.id);
  return (
    <Shell
      title={t('sales.dn.heading', { number: label })}
      crumb={label}
      sub={
        <>
          {h.partnerName} <span className={NOTE_PILL[h.status] ?? 'pill'}>{t(noteStatusKey(h.status))}</span> <span className="pill">{h.transactionCode}</span>
          {h.isConsignment === true && (
            <>
              {' '}
              <span className="pill info">{t('sales.dn.consignment')}</span>
            </>
          )}
          {h.eTransportStatus !== EtStatus.none && (
            <>
              {' '}
              <span className={ET_PILL[h.eTransportStatus] ?? 'pill'}>{t(etStatusKey(h.eTransportStatus))}</span>
            </>
          )}
        </>
      }
    >
      <NoteBody key={h.id} note={note.data} />
    </Shell>
  );
}

type Action = 'transport' | 'confirm' | 'reverse' | 'uit';

function NoteBody({ note }: { readonly note: NoteDetail }) {
  const h = note.header;
  const navigate = useNavigate();
  const leave = useLeave();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run } = useRunner(h.rowVersion);
  const { form: action, open: openAction, close: done } = useActionForm<Action>();
  /** Actiunile pe avizul salvat: ce e scris in formularul deschis se pierde numai cu acordul utilizatorului. */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      done();
      work();
    }, 'form');
  const s = h.status;
  const consignment = h.isConsignment === true;
  const shipped = s === NoteStatus.validated || s === NoteStatus.dispatched;
  return (
    <>
      <section className="card">
        {!consignment && (
          <TotalsRow
            items={[
              { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
              { label: t('sales.doc.vat'), value: h.vatAmount },
              { label: t('sales.doc.total'), value: h.totalAmount },
              { label: t('sales.dn.cost'), value: h.costAmountRon, currency: 'RON' },
            ]}
          />
        )}
        {consignment && <p className="banner info">{t('sales.dn.consignmentValues', { cost: moneyText(h.costAmountRon) })}</p>}
        <p className="muted small">
          {t('sales.dn.meta', { transaction: h.transactionCode, date: dateText(h.docDate), by: h.createdByName })}
          {h.deliveryOrderId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/dispozitii/${h.deliveryOrderId}`}>{h.deliveryOrderNumber ?? `#${h.deliveryOrderId}`}</Link>
            </>
          )}
          {h.deliveryPlanId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/livrari/${h.deliveryPlanId}`}>{h.deliveryPlanNumber ?? `#${h.deliveryPlanId}`}</Link>
            </>
          )}
          {h.reversalOfId != null && (
            <>
              {' '}
              · {t('sales.dn.reversalOf')} <Link to={`/vanzari/avize/${h.reversalOfId}`}>{noteLabel(h.reversalOfNumber, h.reversalOfId)}</Link>
            </>
          )}
        </p>
        <dl className="facts">
          <dt>{t('sales.dn.vehicleNo')}</dt>
          <dd>
            {h.vehicleNo ?? '—'}
            {h.trailerNo != null && ` / ${h.trailerNo}`}
          </dd>
          <dt>{t('sales.dn.driverName')}</dt>
          <dd>{h.driverName ?? '—'}</dd>
          <dt>{t('sales.dn.delegate')}</dt>
          <dd>
            {h.delegateName ?? '—'}
            {h.delegateIdDocument != null && ` (${h.delegateIdDocument})`}
          </dd>
          <dt>{t('sales.et.uit')}</dt>
          <dd>
            {h.uit ?? '—'}
            {h.uitValidUntil != null && ` · ${t('sales.et.validUntil')} ${dateText(h.uitValidUntil)}`}
          </dd>
          <dt>{t('sales.dn.dispatchAt')}</dt>
          <dd>{dateText(h.dispatchAt, true) || '—'}</dd>
          <dt>{t('sales.dn.deliveredAt')}</dt>
          <dd>
            {dateText(h.deliveredAt, true) || '—'}
            {h.receivedByName != null && ` · ${h.receivedByName}`}
          </dd>
        </dl>
        {h.noteToCustomer != null && <p className="muted small">{h.noteToCustomer}</p>}
        <ErrorBanner message={error} />
        <div className="actions">
          {s === NoteStatus.draft && can('Sales.DeliveryNote.Validate') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      tracked(() => deliveryApi.validateNote(h.id, version)),
                      (r) => (r.warnings.length > 0 ? `${t('sales.dn.validated')} ${r.warnings.join(' ')}` : t('sales.dn.validated')),
                    ),
                )
              }
            >
              {t('sales.dn.validate')}
            </button>
          )}
          {s === NoteStatus.draft && h.deliveryOrderId == null && can('Sales.DeliveryNote.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      () => deliveryApi.deleteNote(h.id, version),
                      t('sales.doc.deleted'),
                      () => leave('/vanzari/avize'),
                    ),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          )}
          {(s === NoteStatus.draft || s === NoteStatus.validated) && can('Sales.DeliveryNote.Edit') && (
            <button type="button" className="btn" disabled={busy} onClick={() => openAction('transport')}>
              {t('sales.dn.transport')}
            </button>
          )}
          {s === NoteStatus.validated && can('Sales.DeliveryNote.Validate') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      tracked(() => deliveryApi.dispatchNote(h.id)),
                      t('sales.dn.dispatched'),
                    ),
                )
              }
            >
              {t('sales.dn.dispatch')}
            </button>
          )}
          {shipped && !h.isReversal && can('Sales.DeliveryNote.Confirm') && (
            <button type="button" className="btn" disabled={busy} onClick={() => openAction('confirm')}>
              {t('sales.dn.confirm')}
            </button>
          )}
          {(shipped || s === NoteStatus.delivered) && !h.isReversal && can('Sales.DeliveryNote.Reverse') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => openAction('reverse')}>
              {t('sales.dn.reverse')}
            </button>
          )}
        </div>
        {action === 'transport' && (
          <TransportForm
            note={note}
            busy={busy}
            onCancel={done}
            onSave={(body, rowVersion) =>
              void run(
                tracked(() => deliveryApi.setTransport(h.id, body, rowVersion)),
                t('common.saved'),
                done,
              )
            }
          />
        )}
        {action === 'confirm' && (
          <ConfirmForm
            note={note}
            busy={busy}
            onCancel={done}
            onConfirm={(at, by, lines) =>
              void run(
                tracked(() =>
                  withShownRows(deliveryApi.confirmNote(h.id, at, by, lines, version), lines, (x) => note.lines.find((l) => l.id === x.lineId)?.variantCode),
                ),
                t('sales.dn.confirmed'),
                done,
              )
            }
          />
        )}
        {action === 'reverse' && (
          <ReverseForm
            note={note}
            busy={busy}
            onCancel={done}
            onReverse={(qty, reasonId, reasonNote, markClean) =>
              void run(
                async () => {
                  const tx = await transactionFor('Sales.DeliveryNote', 'AV-STO');
                  return deliveryApi.reverseNote(tx, reversalPicks(h.id, note.lines, qty), reasonId, reasonNote);
                },
                t('sales.dn.reversed'),
                (r) => {
                  markClean();
                  done();
                  void navigate(`/vanzari/avize/${r.id}`);
                },
              )
            }
          />
        )}
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({note.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.dn.col.order')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              {!consignment && (
                <th scope="col" className="num">
                  {t('sales.doc.col.price')}
                </th>
              )}
              {!consignment && (
                <th scope="col" className="num">
                  {t('sales.doc.col.value')}
                </th>
              )}
              <th scope="col" className="num">
                {t('sales.dn.col.reversed')}
              </th>
              <th scope="col" className="num">
                {t('sales.dn.col.invoiced')}
              </th>
              <th scope="col" className="num">
                {t('sales.dn.col.received')}
              </th>
            </tr>
          </thead>
          <tbody>
            {note.lines.map((l) => (
              <LineRows key={l.id} line={l} lots={note.lots.filter((x) => x.lineId === l.id)} consignment={consignment} />
            ))}
          </tbody>
        </table>
      </section>
      {!h.isReversal && s !== NoteStatus.draft && (
        <ETransportCard note={note} manual={action === 'uit'} onManual={() => openAction('uit')} onManualClose={done} actOnSaved={actOnSaved} />
      )}
      <section className="card">
        <h2>{t('sales.doc.tab.trail')}</h2>
        <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.DeliveryNote', documentId: h.id }} />
      </section>
    </>
  );
}

function LineRows({ line: l, lots, consignment }: { readonly line: NoteLine; readonly lots: NoteDetail['lots']; readonly consignment: boolean }) {
  return (
    <>
      <tr>
        <td>{l.lineNo}</td>
        <td>
          {l.variantCode} · {l.variantName}
          {l.customerItemCode != null && (
            <div className="muted small">
              {t('sales.dn.customerCode')}: {l.customerItemCode}
            </div>
          )}
        </td>
        <td>{l.salesOrderId == null ? '—' : <Link to={`/vanzari/comenzi/${l.salesOrderId}`}>{docLabel('CV', l.salesOrderNumber, l.salesOrderId)}</Link>}</td>
        <td className="num">
          {numberText(l.qty)} {l.uomCode}
        </td>
        {!consignment && (
          <td className="num">
            {moneyText(l.unitPrice)}
            {Number(l.discountPct) > 0 && <div className="muted small">−{numberText(l.discountPct)}%</div>}
          </td>
        )}
        {!consignment && <td className="num">{moneyText(l.netAmount)}</td>}
        <td className="num">{Number(l.reversedQtyBase) > 0 ? numberText(l.reversedQtyBase) : '—'}</td>
        <td className="num">{Number(l.invoicedQtyBase) > 0 ? numberText(l.invoicedQtyBase) : '—'}</td>
        <td className="num">{l.receivedQtyBase == null ? '—' : numberText(l.receivedQtyBase)}</td>
      </tr>
      {lots.length > 0 && (
        <tr className="sub-row">
          <td />
          <td colSpan={consignment ? 6 : 8} className="muted small">
            {lots.map((x) => `${x.lotCode ?? '—'}${x.expiryDate == null ? '' : ` (${dateText(x.expiryDate)})`}: ${numberText(x.qtyBase)}`).join(' · ')}
          </td>
        </tr>
      )}
    </>
  );
}

function TransportForm({
  note,
  busy,
  onSave,
  onCancel,
}: {
  readonly note: NoteDetail;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onSave: (
    body: {
      carrierPartnerId: number | null;
      vehicleNo: string | null;
      trailerNo: string | null;
      driverName: string | null;
      delegateName: string | null;
      delegateIdDocument: string | null;
    },
    rowVersion: string,
  ) => void;
}) {
  const h = note.header;
  // Porneste de la datele de pe aviz, deci si de la versiunea lor citita, nu de la cea intoarsa de ultima salvare.
  const {
    draft: v,
    set,
    version,
  } = useMergedDraft(
    {
      vehicleNo: h.vehicleNo ?? '',
      trailerNo: h.trailerNo ?? '',
      driverName: h.driverName ?? '',
      delegateName: h.delegateName ?? '',
      delegateIdDocument: h.delegateIdDocument ?? '',
    },
    h.rowVersion,
    ACTION_FORM,
  );
  const text = (s: string) => (s.trim() === '' ? null : s.trim());
  const field = (key: keyof typeof v, label: TextKey, max: number) => (
    <label>
      {t(label)}
      <input className="cell-input" value={v[key]} maxLength={max} onChange={(e) => set({ [key]: e.target.value })} />
    </label>
  );
  return (
    <div className="banner info">
      <div className="form-grid">
        {field('vehicleNo', 'sales.dn.vehicleNo', 20)}
        {field('trailerNo', 'sales.dn.trailerNo', 20)}
        {field('driverName', 'sales.dn.driverName', 100)}
        {field('delegateName', 'sales.dn.delegate', 100)}
        {field('delegateIdDocument', 'sales.dn.delegateId', 50)}
      </div>
      {h.uit != null && <p className="muted small">{t('sales.dn.transportUit')}</p>}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy}
          onClick={() =>
            onSave(
              {
                carrierPartnerId: h.carrierPartnerId ?? null,
                vehicleNo: text(v.vehicleNo)?.toUpperCase() ?? null,
                trailerNo: text(v.trailerNo)?.toUpperCase() ?? null,
                driverName: text(v.driverName),
                delegateName: text(v.delegateName),
                delegateIdDocument: text(v.delegateIdDocument),
              },
              version ?? h.rowVersion,
            )
          }
        >
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

/** Confirmarea livrarii (v4-07): data si ora, cine a primit, cantitatile primite; o lipsa cere motiv si devine stornare in ciorna. */
function ConfirmForm({
  note,
  busy,
  onConfirm,
  onCancel,
}: {
  readonly note: NoteDetail;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (deliveredAt: string, receivedBy: string | null, lines: { lineId: number; receivedQtyBase: number; reasonId: number | null }[]) => void;
}) {
  const stopped = useErrorStop();
  const reasons = useReasons(DeliveryReason.difference);
  const [at, setAt] = useState(() => new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 16));
  const [by, setBy] = useState('');
  const [qty, setQty] = useState<Record<number, string>>({});
  const [reason, setReason] = useState<Record<number, number | undefined>>({});
  const [show, setShow] = useState(false);
  useDraftGuard([at, by, qty, reason], ACTION_FORM);
  const received = Object.fromEntries(
    note.lines.map((l) => [l.id, qty[l.id] === undefined || qty[l.id]?.trim() === '' ? Number(l.qtyBase) : parseNumber(qty[l.id] ?? '')]),
  );
  const invalid = note.lines.filter((l) => Number.isNaN(received[l.id]) || (received[l.id] ?? 0) < 0).map((l) => l.id);
  const issues = receiptIssues(note.lines, received, reason);
  const refused = note.lines.some((l) => (received[l.id] ?? Number(l.qtyBase)) < Number(l.qtyBase));
  const submit = () => {
    setShow(true);
    if (stopped(invalid.length > 0 || issues.over.length > 0 || issues.missingReason.length > 0) || at === '') return;
    onConfirm(
      new Date(at).toISOString(),
      by.trim() === '' ? null : by.trim(),
      note.lines.map((l) => ({
        lineId: l.id,
        receivedQtyBase: received[l.id] ?? Number(l.qtyBase),
        reasonId: (received[l.id] ?? Number(l.qtyBase)) < Number(l.qtyBase) ? (reason[l.id] ?? null) : null,
      })),
    );
  };
  return (
    <div className="banner info">
      <div className="form-grid">
        <label>
          {t('sales.dn.deliveredAt')} *<input className="cell-input" type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} />
        </label>
        <label>
          {t('sales.dn.receivedBy')}
          <input className="cell-input" value={by} maxLength={100} onChange={(e) => setBy(e.target.value)} />
        </label>
      </div>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('sales.doc.col.item')}</th>
            <th scope="col" className="num">
              {t('sales.dn.col.delivered')}
            </th>
            <th scope="col" className="num">
              {t('sales.dn.col.received')}
            </th>
            <th scope="col">{t('sales.dn.col.reason')}</th>
          </tr>
        </thead>
        <tbody>
          {note.lines.map((l) => {
            const short = (received[l.id] ?? Number(l.qtyBase)) < Number(l.qtyBase);
            const bad = show && (invalid.includes(l.id) || issues.over.includes(l.id) || issues.missingReason.includes(l.id));
            return (
              <tr key={l.id} className={bad ? 'invalid' : ''}>
                <td>
                  {l.variantCode} · {l.variantName}
                </td>
                <td className="num">
                  {numberText(l.qtyBase)} {l.uomCode}
                </td>
                <td>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={qty[l.id] ?? ''}
                    placeholder={numberText(l.qtyBase)}
                    aria-label={t('sales.dn.col.received')}
                    onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })}
                  />
                </td>
                <td>
                  {short && (
                    <select
                      className="cell-input"
                      value={reason[l.id] ?? ''}
                      aria-label={t('sales.dn.col.reason')}
                      onChange={(e) => setReason({ ...reason, [l.id]: e.target.value === '' ? undefined : Number(e.target.value) })}
                    >
                      <option value="">{t('sales.doc.chooseReason')}</option>
                      {reasons.map((r) => (
                        <option key={r.id} value={r.id}>
                          {r.code} · {r.name}
                        </option>
                      ))}
                    </select>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {show && issues.over.length > 0 && (
        <p className="field-error" role="alert">
          {t('sales.dn.err.overDelivered')}
        </p>
      )}
      {show && issues.missingReason.length > 0 && (
        <p className="field-error" role="alert">
          {t('sales.dn.err.reason')}
        </p>
      )}
      {refused && <p className="muted small">{t('sales.dn.refusalHelp')}</p>}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={submit}>
          {t('sales.dn.confirm')}
        </button>
      </div>
    </div>
  );
}

/** Stornarea avizului nefacturat (AV-STO): cantitatea pe linii (cel mult cat se mai poate storna) si motivul. */
function ReverseForm({
  note,
  busy,
  onReverse,
  onCancel,
}: {
  readonly note: NoteDetail;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onReverse: (qty: Record<number, number>, reasonId: number, note: string | null, markClean: () => void) => void;
}) {
  const [qty, setQty] = useState<Record<number, string>>(() => Object.fromEntries(note.lines.map((l) => [l.id, numberText(l.reversibleQtyBase ?? 0)])));
  const guard = useDraftGuard(qty, ACTION_FORM);
  const values = Object.fromEntries(note.lines.map((l) => [l.id, qty[l.id]?.trim() === '' ? 0 : parseNumber(qty[l.id] ?? '0')]));
  const bad = note.lines
    .filter((l) => {
      const v = values[l.id] ?? 0;
      return Number.isNaN(v) || v < 0 || v > Number(l.reversibleQtyBase ?? 0);
    })
    .map((l) => l.id);
  const nothing = Object.values(values).every((v) => !(v > 0));
  return (
    <ReasonForm
      kind={DeliveryReason.reversal}
      title={t('sales.dn.reverseReason')}
      action={t('sales.dn.reverse')}
      danger
      busy={busy || bad.length > 0 || nothing}
      onCancel={onCancel}
      onSubmit={(reasonId, text, markClean) =>
        onReverse(values, reasonId, text.trim() === '' ? null : text.trim(), () => {
          markClean();
          guard.markClean();
        })
      }
      extra={(text, setText) => (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.doc.col.item')}</th>
                <th scope="col" className="num">
                  {t('sales.dn.col.reversible')}
                </th>
                <th scope="col" className="num">
                  {t('sales.dn.col.toReverse')}
                </th>
              </tr>
            </thead>
            <tbody>
              {note.lines.map((l) => (
                <tr key={l.id} className={bad.includes(l.id) ? 'invalid' : ''}>
                  <td>
                    {l.variantCode} · {l.variantName}
                  </td>
                  <td className="num">
                    {numberText(l.reversibleQtyBase ?? 0)} {l.uomCode}
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={qty[l.id] ?? ''}
                      aria-label={t('sales.dn.col.toReverse')}
                      onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <label className="stacked">
            {t('field.notes')}
            <textarea className="cell-input" rows={2} maxLength={500} value={text} onChange={(e) => setText(e.target.value)} />
          </label>
        </>
      )}
    />
  );
}

/** e-Transport pe aviz (v4-05): starea, declaratiile cu regula, tipul si scopul, masa si valoarea; cererea UIT sau codul obtinut manual din SPV. */
function ETransportCard({
  note,
  manual,
  onManual,
  onManualClose,
  actOnSaved,
}: {
  readonly note: NoteDetail;
  readonly manual: boolean;
  readonly onManual: () => void;
  readonly onManualClose: () => void;
  readonly actOnSaved: (work: () => void) => void;
}) {
  const h = note.header;
  const user = useCurrentUser();
  const can = user.data?.permissions.includes('Sales.ETransport.Manage') ?? false;
  const declarations = useDeclarations(h.id);
  const { busy, error, run } = useRunner(h.rowVersion);
  const open = h.eTransportStatus === EtStatus.needed || h.eTransportStatus === EtStatus.rejected;
  return (
    <section className="card">
      <h2>
        {t('sales.et.title')} <span className={ET_PILL[h.eTransportStatus] ?? 'pill'}>{t(etStatusKey(h.eTransportStatus))}</span>
      </h2>
      {declarations.data === undefined ? (
        <Loading query={declarations} />
      ) : declarations.data.length === 0 ? (
        <p className="muted">{t('sales.et.none')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.et.rule')}</th>
              <th scope="col">{t('sales.et.operation')}</th>
              <th scope="col">{t('sales.et.purpose')}</th>
              <th scope="col">{t('sales.dn.vehicleNo')}</th>
              <th scope="col" className="num">
                {t('sales.et.grossKg')}
              </th>
              <th scope="col" className="num">
                {t('sales.et.valueRon')}
              </th>
              <th scope="col">{t('sales.doc.col.status')}</th>
              <th scope="col">{t('sales.et.uit')}</th>
            </tr>
          </thead>
          <tbody>
            {declarations.data.map((x) => (
              <tr key={x.id}>
                <td>{x.ruleCode ?? '—'}</td>
                <td>
                  {x.operationTypeCode} · {x.operationTypeName}
                </td>
                <td>
                  {x.purposeCode} · {x.purposeName}
                </td>
                <td>
                  {x.vehicleNo ?? '—'}
                  {x.trailerNo != null && ` / ${x.trailerNo}`}
                </td>
                <td className="num">{numberText(x.grossWeightKg)}</td>
                <td className="num">{moneyText(x.valueRon)}</td>
                <td>
                  <span className={ET_PILL[x.status] ?? 'pill'}>{t(etStatusKey(x.status))}</span>
                  {x.errors != null && <div className="field-error small">{x.errors}</div>}
                </td>
                <td>
                  {x.uit ?? '—'}
                  {x.uitValidUntil != null && (
                    <div className="muted small">
                      {t('sales.et.validUntil')} {dateText(x.uitValidUntil)}
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <ErrorBanner message={error} />
      {can && open && (
        <div className="actions">
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => actOnSaved(() => void run(() => deliveryApi.requestUit(h.id), t('sales.et.requested')))}
          >
            {t('sales.et.request')}
          </button>
          <button type="button" className="btn" disabled={busy} onClick={onManual}>
            {t('sales.et.manual')}
          </button>
        </div>
      )}
      {manual && (
        <ManualUitForm
          busy={busy}
          onCancel={onManualClose}
          onSave={(uit, validUntil) => void run(() => deliveryApi.recordUit(h.id, uit, validUntil), t('common.saved'), onManualClose)}
        />
      )}
      <p className="muted small">{t('sales.et.help')}</p>
    </section>
  );
}

/** Codul UIT obtinut manual din SPV, cu valabilitatea lui. */
function ManualUitForm({
  busy,
  onSave,
  onCancel,
}: {
  readonly busy: boolean;
  readonly onSave: (uit: string, validUntil: string) => void;
  readonly onCancel: () => void;
}) {
  const [uit, setUit] = useState('');
  const [validUntil, setValidUntil] = useState(todayIso());
  useDraftGuard([uit, validUntil], ACTION_FORM);
  return (
    <div className="banner info">
      <div className="form-grid">
        <label>
          {t('sales.et.uit')} *<input className="cell-input" value={uit} maxLength={20} onChange={(e) => setUit(e.target.value)} />
        </label>
        <label>
          {t('sales.et.validUntil')} *<DateInput value={validUntil} required onChange={setValidUntil} aria-label={t('sales.et.validUntil')} />
        </label>
      </div>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || uit.trim() === '' || validUntil === ''}
          onClick={() => onSave(uit.trim().toUpperCase(), validUntil)}
        >
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

/** Avize nefacturate (v4-09): pe client, cu vechimea, valoarea cu TVA, alerta si termenul legal de facturare. */
export function UninvoicedNotesPage() {
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const list = useUninvoiced(partner?.id);
  const groups = uninvoicedByCustomer(list.data ?? []);
  const total = sumAmounts(groups.map((g) => g.totalRon));
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › <Link to="/vanzari/avize">{t('menu.salesDeliveryNotes')}</Link> › {t('menu.salesUninvoiced')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.uninv.title')}</h1>
          <div className="sub2">{t('sales.uninv.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="toolbar-row">
          <PartnerPicker
            value={partner}
            placeholder={t('sales.doc.customer')}
            onChange={(p) => setPartner(p === undefined ? undefined : { id: p.id, name: p.name })}
          />
          {list.data !== undefined && <span className="muted">{t('sales.uninv.total', { total: moneyText(total) })}</span>}
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && groups.length === 0 && <p className="muted">{t('sales.uninv.none')}</p>}
        {groups.map((g) => (
          <div key={g.partnerId} className="group-block">
            <h2>
              {g.partnerName} {g.alert > 0 && <span className={g.alert === 2 ? 'pill bad' : 'pill warn'}>{t(`sales.uninv.alert.${g.alert}` as TextKey)}</span>}
              <span className="muted small"> · {moneyText(g.totalRon)} RON</span>
            </h2>
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('sales.dn.col.note')}</th>
                  <th scope="col">{t('sales.doc.col.status')}</th>
                  <th scope="col" className="num">
                    {t('sales.uninv.age')}
                  </th>
                  <th scope="col">{t('sales.uninv.deadline')}</th>
                  <th scope="col" className="num">
                    {t('sales.doc.net')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.doc.total')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {g.rows.map((r) => (
                  <tr key={r.deliveryNoteId} className={r.alertKind === 2 ? 'row-bad' : r.alertKind === 1 ? 'row-warn' : ''}>
                    <td>
                      <Link to={`/vanzari/avize/${r.deliveryNoteId}`}>{r.number}</Link>
                      <div className="muted small">{dateText(r.docDate)}</div>
                    </td>
                    <td>
                      <span className={NOTE_PILL[r.status] ?? 'pill'}>{t(noteStatusKey(r.status))}</span>
                    </td>
                    <td className="num">{t('sales.doc.days', { count: r.ageDays })}</td>
                    <td>{dateText(r.legalDeadline)}</td>
                    <td className="num">{moneyText(r.netAmountRon)}</td>
                    <td className="num">{moneyText(r.totalAmountRon)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ))}
        <p className="muted small">{t('sales.uninv.help')}</p>
      </section>
    </div>
  );
}
