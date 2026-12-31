import { decimalOf, decimalOrNull } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { downloadFile } from '../api/download';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { ACTION_FORM, useActionForm } from '../components/useActionForm';
import { useDocumentVersion, type DocumentVersion } from '../components/useDocumentVersion';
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
import { CreditCard, type ReverseMode } from './CreditNotesPages';
import { SendForm, TotalsRow, useRunner } from './DocumentParts';
import { DraftPriceApproval } from './OrderPricingPanel';
import { ASSET_SALE_INVOICES, assetSaleInvoicesApi } from '../fixedAssets/AssetSaleInvoicesPage';
import {
  ASSET_SALE,
  EINV_PILL,
  EInvStatus,
  INVOICE_KINDS,
  INVOICE_PILL,
  INVOICE_STATUSES,
  InvoiceStatus,
  LineSource,
  cashReceiptPath,
  eInvStatusKey,
  invoiceActions,
  invoiceKindKey,
  invoiceLabel,
  invoiceStatusKey,
  invoicesApi,
  useInvoice,
  useInvoiceAssetPreview,
  useInvoiceAssets,
  useInvoices,
  useOpenAdvances,
  useSubmissions,
  vatSummary,
  type InvoiceDetail,
  type SaveInvoice,
} from './invoicesApi';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

const WITH_DELIVERY = 'Invoice.WithDelivery';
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
        {t('module.Sales')} › <Link to="/vanzari/facturi">{t('menu.salesInvoices')}</Link>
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

/** Vanzari › Facturi (v5-01): felul, valoarea, scadenta, starea si e-Factura; factura noua din avize sau comenzi (asistentul), manuala sau cu livrare. */
export function InvoicesPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [kind, setKind] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const [wizard, setWizard] = useState(false);
  const list = useInvoices({
    ...(status === undefined ? {} : { status }),
    ...(kind === undefined ? {} : { kind }),
    ...(search.trim() === '' ? {} : { search: search.trim() }),
  });
  const rows = list.data ?? [];
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesInvoices')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.inv.title')}</h1>
          <div className="sub2">{t('sales.inv.subtitle')}</div>
        </div>
        <div className="actions">
          {can('Sales.Invoice.Mass') && (
            <Link className="btn" to="/vanzari/facturare-masa">
              {t('menu.salesMassInvoicing')}
            </Link>
          )}
          {can('Sales.Invoice.Edit') && (
            <button type="button" className="btn primary" onClick={() => setWizard(true)}>
              {t('sales.inv.new')}
            </button>
          )}
        </div>
      </div>
      {wizard && (
        <section className="card">
          <GenerationWizard
            documentType="Sales.Invoice"
            onManual={(tx) => {
              if (tx.behavior === 'Invoice.Advance') void navigate('/vanzari/facturi-avans');
              else if (tx.behavior === 'Invoice.FromBillingPlan') void navigate('/vanzari/facturare-recurenta');
              else if (tx.behavior === 'Invoice.FromConsignment') void navigate('/vanzari/consignatie');
              else
                void navigate(
                  `/vanzari/facturi/nou?tx=${tx.id}${tx.behavior === WITH_DELIVERY ? '&livrare=1' : ''}${tx.behavior === ASSET_SALE ? '&mf=1' : ''}`,
                );
            }}
            onGenerate={(tx, picks) => invoicesApi.generate(tx.id, picks)}
            onGenerated={(saved) => void navigate(`/vanzari/facturi/${saved.id}`)}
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
            placeholder={t('sales.inv.search')}
            aria-label={t('sales.inv.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <select
            className="cell-input"
            value={kind ?? ''}
            aria-label={t('sales.inv.kind')}
            onChange={(e) => setKind(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('sales.inv.allKinds')}</option>
            {INVOICE_KINDS.map((k) => (
              <option key={k} value={k}>
                {t(invoiceKindKey(k))}
              </option>
            ))}
          </select>
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined ? 'chip on' : 'chip'}
              aria-pressed={status === undefined}
              onClick={() => setStatus(undefined)}
            >
              {t('sales.pf.all')}
            </button>
            {INVOICE_STATUSES.map((s) => (
              <button key={s} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(invoiceStatusKey(s))}
              </button>
            ))}
          </div>
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.inv.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.inv.col.invoice')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.inv.kind')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.einv.title')}</th>
                <th scope="col">{t('sales.inv.dueDate')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
                <th scope="col" className="num">
                  {t('sales.inv.amountDue')}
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
                  <td>{t(invoiceKindKey(r.invoiceKind))}</td>
                  <td>
                    <span className={INVOICE_PILL[r.status] ?? 'pill'}>{t(invoiceStatusKey(r.status))}</span>
                  </td>
                  <td>
                    {r.eInvoiceStatus === EInvStatus.notSent ? (
                      '—'
                    ) : (
                      <span className={EINV_PILL[r.eInvoiceStatus] ?? 'pill'}>{t(eInvStatusKey(r.eInvoiceStatus))}</span>
                    )}
                  </td>
                  <td>{dateText(r.dueDate) || '—'}</td>
                  <td className="num">
                    {moneyText(r.totalAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                  <td className="num">{moneyText(r.amountDue)}</td>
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
  /**
   * UM-ul arătat pe linie, obligatoriu: `UomSelect` propune UM de bază. Trimis gol, serverul ar lua UM-ul de comandă din catalogul clientului.
   * Linia mijlocului fix nu are UM.
   */
  readonly uomId: number | null;
  readonly asset?: { id: number; label: string } | undefined;
  readonly qty: string;
  readonly price: string;
  readonly discount: string;
}
interface InvoiceDraft {
  readonly partner: { id: number; name: string } | undefined;
  readonly warehouseId: number | undefined;
  readonly docDate: string;
  readonly customerOrderRef: string;
  readonly buyerReference: string;
  readonly notes: string;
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
/** Linia FV-MF: fisa aleasa, pretul fara TVA obligatoriu (cantitatea e 1), discountul optional sub 100%. */
const badAssetLine = (l: LineDraft) => l.asset === undefined || l.price.trim() === '' || badOptional(l.price) || badOptional(l.discount, 99.99);

/** Erorile facturii manuale: clientul, gestiunea (doar la factura cu livrare) si liniile (cantitate pozitiva, pret si discount optionale; la FV-MF fisa si pretul, fara fise repetate). */
export function manualInvoiceErrors(d: InvoiceDraft, withDelivery: boolean, assetSale = false) {
  const assets = d.lines.map((l) => l.asset?.id).filter((id) => id !== undefined);
  return {
    partner: d.partner === undefined,
    warehouse: withDelivery && d.warehouseId === undefined,
    lines: d.lines.length === 0 || d.lines.some(assetSale ? badAssetLine : badLine) || new Set(assets).size !== assets.length,
  };
}

function toSave(d: InvoiceDraft, transactionTypeId: number | null, withDelivery: boolean, assetSale = false): SaveInvoice {
  const text = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    id: null,
    transactionTypeId,
    docDate: d.docDate,
    partnerId: d.partner?.id ?? 0,
    currencyCode: null,
    paymentTermDays: null,
    paymentMethodId: null,
    paymentScheduleTemplateId: null,
    customerOrderRef: text(d.customerOrderRef),
    contractRef: null,
    buyerReference: text(d.buyerReference),
    notes: text(d.notes),
    warehouseId: withDelivery ? (d.warehouseId ?? null) : null,
    deliveryPointId: null,
    removeLineIds: null,
    rowVersion: null,
    lines: d.lines.map((l) => ({
      salesOrderLineId: null,
      itemVariantId: assetSale ? null : (l.variant?.id ?? 0),
      serviceText: null,
      uomId: l.uomId,
      qty: decimalOf(assetSale ? 1 : parseNumber(l.qty)),
      unitPrice: decimalOrNull(optionalNumber(l.price)),
      discountPct: decimalOrNull(optionalNumber(l.discount)),
      vatRateId: null,
      customerItemCode: null,
      lots: null,
      assetId: assetSale ? (l.asset?.id ?? null) : null,
    })),
  };
}

/**
 * Factura fara sursa (FV-MAN, pretul din motorul de pret daca nu e scris) sau cu livrare (FV-LIV, v5-07: avizul intern iese din gestiunea aleasa la validare).
 * Cu `narrow`, factura FV-MF a contabilului de mijloace fixe (dreptul ingust Sales.Invoice.AssetSale, Precizare D3): tranzactia FV-MF implicita, adresele
 * /api/sales/asset-sale-invoices si lista din Mijloace fixe.
 */
export function NewInvoicePage({ narrow = false }: { readonly narrow?: boolean }) {
  const stopped = useErrorStop();
  const [params] = useSearchParams();
  const tx = Number(params.get('tx')) || undefined;
  const withDelivery = !narrow && params.get('livrare') === '1';
  const assetSale = narrow || params.get('mf') === '1';
  const listPath = narrow ? ASSET_SALE_INVOICES : '/vanzari/facturi';
  const navigate = useNavigate();
  const leave = useLeave();
  const [d, setD] = useState<InvoiceDraft>(() => ({
    partner: undefined,
    warehouseId: undefined,
    docDate: todayIso(),
    customerOrderRef: '',
    buyerReference: '',
    notes: '',
    lines: [emptyLine()],
  }));
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const { markClean } = useDraftGuard(d);
  const warehouses = useWarehouses('');
  const own = (warehouses.data?.warehouses ?? []).filter((w) => w.isActive && !w.isBlocked && w.kind !== AT_THIRD_PARTY);
  const errors = manualInvoiceErrors(d, withDelivery, assetSale);
  const set = (patch: Partial<InvoiceDraft>) => setD({ ...d, ...patch });
  const setLine = (key: number, patch: Partial<LineDraft>) => set({ lines: d.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const title = t(assetSale ? 'sales.inv.newAssetSale' : withDelivery ? 'sales.inv.newWithDelivery' : 'sales.inv.newManual');
  if (tx === undefined && !narrow)
    return (
      <Shell title={title}>
        <p className="banner warn">{t('sales.dn.noTransaction')}</p>
      </Shell>
    );
  const save = () => {
    setShow(true);
    if (stopped(errors.partner || errors.warehouse || errors.lines)) return;
    const body = toSave(d, tx ?? null, withDelivery, assetSale);
    void run(
      () => (narrow ? assetSaleInvoicesApi.save(body) : invoicesApi.save(body)),
      t('common.saved'),
      (r) => {
        markClean();
        void navigate(`${listPath}/${r.id}`);
      },
    );
  };
  return (
    <Shell title={title} crumb={title} sub={t(assetSale ? 'sales.inv.assetSaleHelp' : withDelivery ? 'sales.inv.withDeliveryHelp' : 'sales.inv.manualHelp')}>
      <section className="card">
        <div className="form-grid">
          <label>
            {t('sales.doc.customer')} *
            <PartnerPicker
              value={d.partner}
              placeholder={t('sales.doc.customer')}
              onChange={(p) => set({ partner: p === undefined ? undefined : { id: p.id, name: p.name } })}
            />
            {show && errors.partner && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          {withDelivery && (
            <label>
              {t('sales.doc.warehouse')} *
              <select
                className="cell-input"
                value={d.warehouseId ?? ''}
                onChange={(e) => set({ warehouseId: e.target.value === '' ? undefined : Number(e.target.value) })}
              >
                <option value="">{t('inv.lot.chooseWarehouse')}</option>
                {own.map((w) => (
                  <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
                ))}
              </select>
              {show && errors.warehouse && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </label>
          )}
          <label>
            {t('sales.doc.docDate')}
            <DateInput value={d.docDate} required onChange={(v) => set({ docDate: v })} aria-label={t('sales.doc.docDate')} />
          </label>
          <label>
            {t('sales.inv.customerOrderRef')}
            <input className="cell-input" value={d.customerOrderRef} maxLength={50} onChange={(e) => set({ customerOrderRef: e.target.value })} />
          </label>
          <label>
            {t('sales.inv.buyerReference')}
            <input className="cell-input" value={d.buyerReference} maxLength={200} onChange={(e) => set({ buyerReference: e.target.value })} />
          </label>
        </div>
        <label className="stacked">
          {t('field.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={d.notes} onChange={(e) => set({ notes: e.target.value })} />
        </label>
        <h2>{t('sales.doc.lines')}</h2>
        {assetSale ? (
          <AssetLines
            lines={d.lines}
            docDate={d.docDate}
            show={show}
            onChange={setLine}
            onRemove={(key) => set({ lines: d.lines.filter((x) => x.key !== key) })}
          />
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.doc.col.item')}</th>
                <th scope="col">{t('sales.doc.col.uom')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.col.qty')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.col.price')}
                </th>
                <th scope="col" className="num">
                  {t('sales.dn.discount')}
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
                  <td>
                    <button type="button" className="btn ghost small" onClick={() => set({ lines: d.lines.filter((x) => x.key !== l.key) })}>
                      {t('sales.doc.removeLine')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {!assetSale && <UomReadError itemIds={d.lines.map((l) => l.variant?.itemId)} />}
        <AddLines
          // Factura fără aviz primește numai articole nestocabile (52509), iar grila oferă modele stocabile.
          onGrid={
            !withDelivery
              ? undefined
              : (added) =>
                  set({
                    lines: withGridLines(
                      d.lines,
                      added.map((g) => ({
                        ...emptyLine(),
                        variant: { id: g.itemVariantId, label: g.variantLabel, itemId: g.itemId },
                        uomId: g.uomId,
                        qty: g.qty,
                      })),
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
            {t(assetSale ? 'sales.inv.err.assetLines' : 'sales.dn.err.lines')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button type="button" className="btn ghost" onClick={() => leave(listPath)}>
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

/** Liniile facturii FV-MF (m5-01): fisa cautata dupa numarul de inventar, pretul fara TVA si previzualizarea iesirii (valoarea ramasa, rezultatul estimat). */
function AssetLines({
  lines,
  docDate,
  show,
  onChange,
  onRemove,
}: {
  readonly lines: readonly LineDraft[];
  readonly docDate: string;
  readonly show: boolean;
  readonly onChange: (key: number, patch: Partial<LineDraft>) => void;
  readonly onRemove: (key: number) => void;
}) {
  const [search, setSearch] = useState('');
  const assets = useInvoiceAssets(search.trim());
  const taken = new Set(lines.map((l) => l.asset?.id));
  const options = (assets.data ?? []).filter((a) => !taken.has(a.assetId));
  return (
    <>
      <input
        className="cell-input search"
        type="search"
        value={search}
        placeholder={t('sales.inv.asset.search')}
        aria-label={t('sales.inv.asset.search')}
        onChange={(e) => setSearch(e.target.value)}
      />
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('sales.inv.asset.col')}</th>
            <th scope="col" className="num">
              {t('sales.inv.asset.netPrice')}
            </th>
            <th scope="col" className="num">
              {t('sales.dn.discount')}
            </th>
            <th scope="col" className="num">
              {t('sales.inv.asset.netBook')}
            </th>
            <th scope="col" className="num">
              {t('sales.inv.asset.gainLoss')}
            </th>
            <th scope="col" />
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.key} className={show && badAssetLine(l) ? 'invalid' : ''}>
              <td>
                <select
                  className="cell-input"
                  value={l.asset?.id ?? ''}
                  aria-label={t('sales.inv.asset.col')}
                  onChange={(e) => {
                    const chosen = options.find((a) => a.assetId === Number(e.target.value));
                    onChange(l.key, { asset: chosen === undefined ? undefined : { id: chosen.assetId, label: `${chosen.inventoryNumber} · ${chosen.name}` } });
                  }}
                >
                  <option value="">{t('sales.inv.asset.choose')}</option>
                  {l.asset !== undefined && <option value={l.asset.id}>{l.asset.label}</option>}
                  {options.map((a) => (
                    <option key={a.assetId} value={a.assetId}>{`${a.inventoryNumber} · ${a.name}`}</option>
                  ))}
                </select>
              </td>
              <td>
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  value={l.price}
                  onChange={(e) => onChange(l.key, { price: e.target.value })}
                  aria-label={t('sales.inv.asset.netPrice')}
                />
              </td>
              <td>
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  value={l.discount}
                  onChange={(e) => onChange(l.key, { discount: e.target.value })}
                  aria-label={t('sales.dn.discount')}
                />
              </td>
              <AssetPreviewCells assetId={l.asset?.id} docDate={docDate} price={l.price} discount={l.discount} />
              <td>
                <button type="button" className="btn ghost small" onClick={() => onRemove(l.key)}>
                  {t('sales.doc.removeLine')}
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

/** Regimul TVA propus pentru un imobil clasificat pe fisa (raspunsul 13 al contabilului); cota o alege utilizatorul pe linie. */
export function propertyVatRegimeKey(regime: string): TextKey {
  switch (regime) {
    case 'TAXABLE_BY_LAW':
      return 'sales.inv.asset.vat.byLaw';
    case 'TAXABLE_BY_OPTION':
      return 'sales.inv.asset.vat.byOption';
    case 'EXEMPT_292':
      return 'sales.inv.asset.vat.exempt';
    default:
      return 'sales.inv.asset.vat.unknown';
  }
}

/** Valoarea ramasa si rezultatul estimat ale iesirii; pretul net (dupa discount) il calculeaza serverul, aici se trimite pretul si se afiseaza raspunsul. */
function AssetPreviewCells({
  assetId,
  docDate,
  price,
  discount,
}: {
  readonly assetId: number | undefined;
  readonly docDate: string;
  readonly price: string;
  readonly discount: string;
}) {
  const value = optionalNumber(price);
  const off = optionalNumber(discount);
  // Discountul gresit (nenumeric sau de cel putin 100%) opreste previzualizarea; cel valid merge la server, care da pretul net ca la salvare (E14).
  const badDiscount = off !== null && (Number.isNaN(off) || off < 0 || off >= 100);
  const preview = useInvoiceAssetPreview(assetId, docDate, value === null || Number.isNaN(value) || badDiscount ? undefined : value, off ?? 0);
  if (assetId === undefined)
    return (
      <>
        <td className="num">—</td>
        <td className="num">—</td>
      </>
    );
  return (
    <>
      <td className="num">{preview.data === undefined ? '—' : moneyText(preview.data.netBook)}</td>
      <td className={preview.data !== undefined && Number(preview.data.estimatedGainLoss) < 0 ? 'num negative' : 'num'}>
        {preview.data === undefined ? '—' : moneyText(preview.data.estimatedGainLoss)}
        {preview.data?.propertyVatRegime != null && <div className="muted small">{t(propertyVatRegimeKey(preview.data.propertyVatRegime))}</div>}
      </td>
    </>
  );
}

/** Fisa facturii (v5-02, v5-04, v5-07): antetul, liniile cu sursa, regularizarea avansului, rezumatul TVA, scadentele, e-Factura si drumul documentului. */
export function InvoicePage() {
  const id = useId();
  const invoice = useInvoice(id);
  if (invoice.data === undefined)
    return (
      <Shell title={t('menu.salesInvoices')}>
        <Loading query={invoice} />
      </Shell>
    );
  const h = invoice.data.header;
  const label = invoiceLabel(h.number, h.id);
  return (
    <Shell
      title={t('sales.inv.heading', { number: label })}
      crumb={label}
      sub={
        <>
          {h.partnerName} <span className={INVOICE_PILL[h.status] ?? 'pill'}>{t(invoiceStatusKey(h.status))}</span>{' '}
          <span className="pill">{h.transactionCode}</span> <span className="pill info">{t(invoiceKindKey(h.invoiceKind))}</span>
          {h.isReversal && (
            <>
              {' '}
              <span className="pill warn">{t('sales.cn.pill')}</span>
            </>
          )}
          {h.eInvoiceStatus !== EInvStatus.notSent && (
            <>
              {' '}
              <span className={EINV_PILL[h.eInvoiceStatus] ?? 'pill'}>{t(eInvStatusKey(h.eInvoiceStatus))}</span>
            </>
          )}
        </>
      }
    >
      <InvoiceBody key={h.id} invoice={invoice.data} />
    </Shell>
  );
}

type EAction = 'response' | 'correct';
/** Formularele de actiune ale facturii emise. */
type InvoiceForm = 'send' | ReverseMode | EAction;

function InvoiceBody({ invoice }: { readonly invoice: InvoiceDetail }) {
  const h = invoice.header;
  const leave = useLeave();
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, run, download } = useRunner(h.rowVersion);
  const { form, open: openForm, close: closeForm } = useActionForm<InvoiceForm>();
  /** Avansurile bifate in formularul de regularizare; undefined cat formularul e inchis. */
  const [advances, setAdvances] = useState<readonly number[] | undefined>();
  const [round, setRound] = useState(0);
  /** Validarea si stergerea pleaca de la factura salvata: ce e inceput pe fisa se goleste, cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      setAdvances(undefined);
      setRound((n) => n + 1);
      work();
    });
  const actions = invoiceActions(h);
  const vat =
    invoice.vat.length > 0
      ? invoice.vat.map((v) => ({ category: v.vatCategoryCode, percent: v.vatRate, base: v.taxableAmount, vat: v.vatAmount, reason: v.exemptionReasonCode }))
      : vatSummary(invoice.lines).map((v) => ({ ...v, reason: null }));
  return (
    <>
      <section className="card">
        <TotalsRow
          items={[
            { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
            { label: t('sales.doc.vat'), value: h.vatAmount },
            { label: t('sales.doc.total'), value: h.totalAmount },
            ...(Number(h.advanceSettledAmount) === 0 ? [] : [{ label: t('sales.inv.advanceSettled'), value: h.advanceSettledAmount }]),
            { label: t('sales.inv.amountDue'), value: h.amountDue },
            ...(h.currencyCode === 'RON' ? [] : [{ label: t('sales.inv.totalRon'), value: h.totalAmountRon, currency: 'RON' }]),
          ]}
        />
        <p className="muted small">
          {t('sales.inv.meta', { transaction: h.transactionCode, date: dateText(h.docDate), by: h.createdByName })}
          {h.internalDeliveryNoteId != null && (
            <>
              {' '}
              · {t('sales.inv.internalNote')} <Link to={`/vanzari/avize/${h.internalDeliveryNoteId}`}>#{h.internalDeliveryNoteId}</Link>
            </>
          )}
          {h.billingPlanId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/facturare-recurenta/${h.billingPlanId}`}>{t('sales.inv.fromPlan')}</Link>
              {h.billingPeriodFrom != null && ` ${dateText(h.billingPeriodFrom)} – ${dateText(h.billingPeriodTo)}`}
            </>
          )}
          {h.consignmentReportId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/consignatie/rapoarte/${h.consignmentReportId}`}>{t('sales.inv.fromConsignment')}</Link>
            </>
          )}
          {h.advanceOrderId != null && (
            <>
              {' '}
              · <Link to={`/vanzari/comenzi/${h.advanceOrderId}`}>{t('sales.inv.advanceOrder')}</Link>
            </>
          )}
        </p>
        <dl className="facts">
          <dt>{t('sales.inv.partnerFiscalCode')}</dt>
          <dd>{h.partnerFiscalCode ?? '—'}</dd>
          <dt>{t('sales.inv.taxPoint')}</dt>
          <dd>
            {dateText(h.taxPointDate)}
            {h.vatOnCollection && ` · ${t('sales.inv.vatOnCollection')}`}
          </dd>
          <dt>{t('sales.inv.dueDate')}</dt>
          <dd>
            {dateText(h.dueDate) || '—'}
            {h.paymentTermDays != null && ` (${t('sales.doc.days', { count: h.paymentTermDays })})`}
          </dd>
          <dt>{t('sales.inv.customerOrderRef')}</dt>
          <dd>{h.customerOrderRef ?? '—'}</dd>
          <dt>{t('sales.inv.buyerReference')}</dt>
          <dd>{h.buyerReference ?? '—'}</dd>
          {h.emailedAt != null && (
            <>
              <dt>{t('sales.inv.emailed')}</dt>
              <dd>
                {h.emailTo} · {dateText(h.emailedAt, true)}
              </dd>
            </>
          )}
          {h.currencyCode !== 'RON' && (
            <>
              <dt>{t('sales.inv.rate')}</dt>
              <dd>
                {numberText(h.exchangeRate)} ({dateText(h.exchangeRateDate)})
              </dd>
            </>
          )}
          {can('Sales.Invoice.ViewCost') && (
            <>
              <dt>{t('sales.dn.cost')}</dt>
              <dd>{moneyText(h.costAmountRon)} RON</dd>
            </>
          )}
        </dl>
        {h.legalMentions != null && <p className="muted small">{h.legalMentions}</p>}
        {h.notes != null && <p className="muted small">{h.notes}</p>}
        <ErrorBanner message={error} />
        <div className="actions">
          {actions.validate && can('Sales.Invoice.Validate') && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      tracked(() => invoicesApi.validate(h.id, version)),
                      (r) => (r.warnings.length > 0 ? `${t('sales.inv.validated')} ${r.warnings.join(' ')}` : t('sales.inv.validated')),
                    ),
                )
              }
            >
              {t('sales.inv.validate')}
            </button>
          )}
          {actions.settle && !h.isReversal && can('Sales.Invoice.Edit') && (
            <button type="button" className="btn" disabled={busy} onClick={() => setAdvances(advances ?? [])}>
              {t('sales.inv.settle')}
            </button>
          )}
          {actions.remove && can('Sales.Invoice.Edit') && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                actOnSaved(
                  () =>
                    void run(
                      () => invoicesApi.remove(h.id, version),
                      t('sales.doc.deleted'),
                      () => leave('/vanzari/facturi'),
                    ),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          )}
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() =>
              void download(
                () => downloadFile(`/api/sales/invoices/${h.id}/pdf`, {}, `Factura ${(h.number ?? 'ciorna').replaceAll('/', '-')}.pdf`),
                t('sales.doc.pdfDone'),
              )
            }
          >
            {t('sales.doc.pdf')}
          </button>
          {actions.send && can('Sales.Invoice.Validate') && (
            <button type="button" className="btn" disabled={busy} onClick={() => openForm('send')}>
              {t('sales.inv.sendEmail')}
            </button>
          )}
          {actions.cash && can('Fin.Cash.Create') && (
            <Link className="btn" to={cashReceiptPath(h)}>
              {t('sales.inv.cashReceipt')}
            </Link>
          )}
        </div>
        {form === 'send' && (
          <SendForm
            defaultRecipient={h.emailTo ?? ''}
            busy={busy}
            onCancel={closeForm}
            onSend={(channel, recipient) =>
              void run(
                tracked(() => invoicesApi.send(h.id, channel, recipient)),
                t('sales.doc.sent'),
                closeForm,
              )
            }
          />
        )}
        {actions.settle && advances !== undefined && (
          <SettleForm
            invoice={invoice}
            chosen={advances}
            onChoose={setAdvances}
            busy={busy}
            onCancel={() => setAdvances(undefined)}
            onSettle={(ids) =>
              void run(
                tracked(() => invoicesApi.settleAdvances(h.id, ids, version)),
                t('sales.inv.settled'),
                () => setAdvances(undefined),
              )
            }
          />
        )}
      </section>
      {!h.isReversal && invoice.lines.some((l) => l.sourceKind === LineSource.manual && l.itemVariantId != null) && (
        <DraftPriceApproval
          kind="invoice"
          id={h.id}
          partnerId={h.partnerId}
          isDraft={h.status === InvoiceStatus.draft}
          canEdit={can('Sales.Invoice.Edit')}
          sheetRound={round}
          version={version}
          tracked={tracked}
        />
      )}
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({invoice.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.inv.col.source')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.col.price')}
              </th>
              <th scope="col" className="num">
                {t('sales.inv.col.vatRate')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.col.value')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.vat')}
              </th>
            </tr>
          </thead>
          <tbody>
            {invoice.lines.map((l) => (
              <tr key={l.id} className={l.sourceKind === LineSource.advanceSettlement ? 'row-warn' : ''}>
                <td>{l.lineNo}</td>
                <td>
                  {l.variantCode != null ? `${l.variantCode} · ${l.description ?? ''}` : (l.description ?? l.serviceText ?? '—')}
                  {l.serviceText != null && l.variantCode != null && <div className="muted small">{l.serviceText}</div>}
                  {l.customerItemCode != null && (
                    <div className="muted small">
                      {t('sales.dn.customerCode')}: {l.customerItemCode}
                    </div>
                  )}
                  {l.assetInventoryNumber != null && (
                    <div className="muted small">
                      {t('sales.inv.asset.col')}: {l.assetInventoryNumber}
                    </div>
                  )}
                </td>
                <td>
                  {l.deliveryNoteId != null && <Link to={`/vanzari/avize/${l.deliveryNoteId}`}>{l.deliveryNoteNumber ?? `#${l.deliveryNoteId}`}</Link>}
                  {l.deliveryNoteId == null && l.salesOrderId != null && (
                    <Link to={`/vanzari/comenzi/${l.salesOrderId}`}>{l.salesOrderNumber ?? `#${l.salesOrderId}`}</Link>
                  )}
                  {l.advanceInvoiceId != null && (
                    <>
                      {t('sales.inv.settlementOf')}{' '}
                      <Link to={`/vanzari/facturi/${l.advanceInvoiceId}`}>{l.advanceInvoiceNumber ?? `#${l.advanceInvoiceId}`}</Link>
                    </>
                  )}
                  {l.deliveryNoteId == null &&
                    l.salesOrderId == null &&
                    l.advanceInvoiceId == null &&
                    t(`sales.inv.source.${l.sourceKind}` as 'sales.inv.source.5')}
                </td>
                <td className="num">
                  {numberText(l.qty)} {l.uomCode}
                </td>
                <td className="num">
                  {moneyText(l.unitPrice)}
                  {Number(l.discountPct) > 0 && <div className="muted small">−{numberText(l.discountPct)}%</div>}
                </td>
                <td className="num">
                  {numberText(l.vatPercent)}% <span className="muted small">{l.vatCategoryCode}</span>
                </td>
                <td className="num">{moneyText(l.netAmount)}</td>
                <td className="num">{moneyText(l.vatAmount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <div className="cols2">
        <section className="card">
          <h2>{t('sales.inv.vatSummary')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.inv.col.vatCategory')}</th>
                <th scope="col" className="num">
                  {t('sales.inv.col.vatRate')}
                </th>
                <th scope="col" className="num">
                  {t('sales.inv.col.base')}
                </th>
                <th scope="col" className="num">
                  {t('sales.doc.vat')}
                </th>
              </tr>
            </thead>
            <tbody>
              {vat.map((v) => (
                <tr key={`${v.category}|${v.percent}`}>
                  <td>
                    {v.category}
                    {v.reason != null && <span className="muted small"> · {v.reason}</span>}
                  </td>
                  <td className="num">{numberText(v.percent)}%</td>
                  <td className="num">{moneyText(v.base)}</td>
                  <td className="num">{moneyText(v.vat)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="card">
          <h2>{t('sales.inv.dueDates')}</h2>
          {invoice.dueDates.length === 0 ? (
            <p className="muted">{dateText(h.dueDate) || '—'}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">#</th>
                  <th scope="col">{t('sales.inv.dueDate')}</th>
                  <th scope="col" className="num">
                    {t('sales.inv.col.amount')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {invoice.dueDates.map((x) => (
                  <tr key={x.seq}>
                    <td>{x.seq}</td>
                    <td>{dateText(x.dueDate)}</td>
                    <td className="num">{moneyText(x.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      </div>
      <CreditCard
        invoice={invoice}
        version={version}
        tracked={tracked}
        mode={form === 'reverse' || form === 'reinvoice' ? form : undefined}
        onOpen={openForm}
        onClose={closeForm}
      />
      {h.status !== 1 && (
        <EInvoiceCard
          invoice={invoice}
          tracked={tracked}
          action={form === 'response' || form === 'correct' ? form : undefined}
          onOpen={openForm}
          onClose={closeForm}
        />
      )}
      <section className="card">
        <h2>{t('sales.doc.tab.trail')}</h2>
        <DocumentTrailPanel document={{ module: 'sales', documentType: 'Sales.Invoice', documentId: h.id }} />
      </section>
    </>
  );
}

/** Regularizarea avansurilor pe factura in ciorna (v5-04): avansurile deschise ale clientului; fara bifa se iau toate, in ordinea emiterii. */
function SettleForm({
  invoice,
  chosen,
  onChoose,
  busy,
  onSettle,
  onCancel,
}: {
  readonly invoice: InvoiceDetail;
  readonly chosen: readonly number[];
  readonly onChoose: (chosen: readonly number[]) => void;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onSettle: (ids: number[] | null) => void;
}) {
  const h = invoice.header;
  const open = useOpenAdvances(h.partnerId);
  const rows = (open.data ?? []).filter((a) => a.currencyCode === h.currencyCode && Number(a.openBase) > 0);
  // Un avans inchis intre timp de altcineva iese din lista, deci si din alegere.
  const ticked = chosen.filter((id) => rows.some((a) => a.advanceInvoiceId === id));
  // Fara nicio bifa se regularizeaza toate; bifele disparute nu inseamna acelasi lucru, deci se cere alta alegere.
  const gone = chosen.length > 0 && ticked.length === 0;
  // Raza `page`: cererea de aprobare si decizia pe preturi golesc numai justificarea, deci nu intreaba de bife.
  useUnsavedChanges(ticked.length > 0, 'page');
  return (
    <div className="banner info">
      <h3>{t('sales.adv.open')}</h3>
      {open.data === undefined ? (
        <Loading query={open} />
      ) : rows.length === 0 ? (
        <p className="muted">{t('sales.adv.none')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" />
              <th scope="col">{t('sales.inv.col.invoice')}</th>
              <th scope="col">{t('sales.adv.order')}</th>
              <th scope="col" className="num">
                {t('sales.inv.col.vatRate')}
              </th>
              <th scope="col" className="num">
                {t('sales.adv.base')}
              </th>
              <th scope="col" className="num">
                {t('sales.adv.openBase')}
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((a) => (
              <tr key={a.advanceInvoiceId}>
                <td>
                  <input
                    type="checkbox"
                    aria-label={a.number}
                    checked={ticked.includes(a.advanceInvoiceId)}
                    onChange={(e) => onChoose(e.target.checked ? [...ticked, a.advanceInvoiceId] : ticked.filter((x) => x !== a.advanceInvoiceId))}
                  />
                </td>
                <td>
                  {a.number}
                  <div className="muted small">{dateText(a.docDate)}</div>
                </td>
                <td>{a.salesOrderNumber ?? '—'}</td>
                <td className="num">{numberText(a.vatPercent)}%</td>
                <td className="num">{moneyText(a.base)}</td>
                <td className="num">{moneyText(a.openBase)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.inv.settleHelp')}</p>
      {gone && rows.length > 0 && <p className="field-error">{t('sales.adv.gone')}</p>}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || rows.length === 0 || gone}
          onClick={() => onSettle(ticked.length === 0 ? null : ticked)}
        >
          {t('sales.inv.settle')}
        </button>
      </div>
    </div>
  );
}

function saveXml(fileName: string, text: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/xml' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  URL.revokeObjectURL(url);
}

/** Raspunsul ANAF inregistrat manual: starea, indexul de incarcare sau mesajul. */
function EInvoiceResponseForm({
  busy,
  onSave,
  onCancel,
}: {
  readonly busy: boolean;
  readonly onSave: (status: number, uploadIndex: number | null, messages: string[] | null) => void;
  readonly onCancel: () => void;
}) {
  const [status, setStatus] = useState<number>(EInvStatus.valid);
  const [index, setIndex] = useState('');
  const [message, setMessage] = useState('');
  useDraftGuard([status, index, message], ACTION_FORM);
  const needsIndex = status === EInvStatus.sent;
  const needsMessage = status === EInvStatus.rejected || status === EInvStatus.error;
  const responseInvalid = (needsIndex && !(Number(index) > 0)) || (needsMessage && message.trim() === '');
  return (
    <div className="banner info">
      <div className="form-grid">
        <label>
          {t('sales.einv.responseStatus')}
          <select className="cell-input" value={status} onChange={(e) => setStatus(Number(e.target.value))}>
            {[EInvStatus.sent, EInvStatus.valid, EInvStatus.rejected, EInvStatus.error].map((s) => (
              <option key={s} value={s}>
                {t(eInvStatusKey(s))}
              </option>
            ))}
          </select>
        </label>
        {needsIndex && (
          <label>
            {t('sales.einv.uploadIndex')} *<input className="cell-input" inputMode="numeric" value={index} onChange={(e) => setIndex(e.target.value)} />
          </label>
        )}
      </div>
      {needsMessage && (
        <label className="stacked">
          {t('sales.einv.message')} *
          <textarea className="cell-input" rows={2} maxLength={2000} value={message} onChange={(e) => setMessage(e.target.value)} />
        </label>
      )}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || responseInvalid}
          onClick={() => onSave(status, needsIndex ? Number(index) : null, needsMessage ? [message.trim()] : null)}
        >
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

/** Corectia dupa respingere: referinta cumparatorului, pornind de la cea de pe factura, deci si cu versiunea ei (`useMergedDraft`). */
function EInvoiceCorrectForm({
  buyerReference,
  rowVersion,
  busy,
  onSave,
  onCancel,
}: {
  readonly buyerReference: string | null;
  readonly rowVersion: string;
  readonly busy: boolean;
  readonly onSave: (buyerReference: string | null, rowVersion: string) => void;
  readonly onCancel: () => void;
}) {
  const { draft, set, version } = useMergedDraft({ buyerRef: buyerReference ?? '' }, rowVersion, ACTION_FORM);
  const { buyerRef } = draft;
  return (
    <div className="banner warn">
      <p className="small">{t('sales.einv.correctHelp')}</p>
      <label className="stacked">
        {t('sales.inv.buyerReference')}
        <input className="cell-input" value={buyerRef} maxLength={200} onChange={(e) => set({ buyerRef: e.target.value })} />
      </label>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy}
          onClick={() => onSave(buyerRef.trim() === '' ? null : buyerRef.trim(), version ?? rowVersion)}
        >
          {t('sales.einv.correct')}
        </button>
      </div>
    </div>
  );
}

/** e-Factura pe factura (v5-06): starea, XML-ul UBL CIUS-RO, trimiterea, raspunsul ANAF inregistrat manual, corectia dupa respingere si istoricul incercarilor. */
function EInvoiceCard({
  invoice,
  tracked,
  action,
  onOpen,
  onClose,
}: {
  readonly invoice: InvoiceDetail;
  readonly tracked: DocumentVersion['tracked'];
  readonly action: EAction | undefined;
  readonly onOpen: (action: EAction) => void;
  readonly onClose: () => void;
}) {
  const h = invoice.header;
  const user = useCurrentUser();
  const can = (p: string) => user.data?.permissions.includes(p) ?? false;
  const submissions = useSubmissions(h.id, h.eInvoiceStatus !== EInvStatus.notSent);
  const { busy, error, run, download } = useRunner(h.rowVersion);
  // Raspunsul verificarii ANAF e al versiunii verificate: dispare dupa o corectie.
  const [checked, setChecked] = useState<{ readonly rowVersion: string; readonly messages: readonly string[] } | undefined>();
  const anafMessages = checked?.rowVersion === h.rowVersion ? checked.messages : [];
  const last = submissions.data?.[0];
  const actions = invoiceActions(h, last !== undefined && (last.status === EInvStatus.toSend || last.status === EInvStatus.sent));
  if (h.eInvoiceStatus === EInvStatus.notSent) {
    return (
      <section className="card">
        <h2>{t('sales.einv.title')}</h2>
        <p className="muted">{t('sales.einv.notRequired')}</p>
      </section>
    );
  }
  return (
    <section className="card">
      <h2>
        {t('sales.einv.title')} <span className={EINV_PILL[h.eInvoiceStatus] ?? 'pill'}>{t(eInvStatusKey(h.eInvoiceStatus))}</span>
      </h2>
      {h.eInvoiceDeadline != null && <p className="muted small">{t('sales.einv.deadline', { date: dateText(h.eInvoiceDeadline) })}</p>}
      <ErrorBanner message={error} />
      <div className="actions">
        {can('Sales.EInvoice.View') && (
          <button
            type="button"
            className="btn"
            disabled={busy}
            onClick={() =>
              void download(
                async () => {
                  const r = await invoicesApi.eInvoiceXml(h.id);
                  if (r.errors.length === 0) saveXml(r.fileName, r.xml);
                  return r;
                },
                (r) => (r.errors.length > 0 ? `${t('sales.einv.xmlErrors')} ${r.errors.join(' ')}` : t('sales.einv.xmlReady')),
              )
            }
          >
            {t('sales.einv.xml')}
          </button>
        )}
        {can('Sales.EInvoice.View') && (user.data?.modules.includes('Integrations') ?? false) && (
          <button
            type="button"
            className="btn"
            disabled={busy}
            title={t('sales.einv.anafValidateHint')}
            onClick={() =>
              void run(
                () => invoicesApi.validateAtAnaf(h.id),
                (r) => (r.isValid ? t('sales.einv.anafValid') : t('sales.einv.anafInvalid', { count: r.messages.length })),
                (r) => setChecked({ rowVersion: h.rowVersion, messages: r.isValid ? [] : r.messages }),
              )
            }
          >
            {t('sales.einv.anafValidate')}
          </button>
        )}
        {actions.submit && can('Sales.EInvoice.Resubmit') && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() =>
              unsavedChanges.whenDiscarded(() => {
                onClose();
                void run(
                  () => invoicesApi.submitEInvoice(h.id),
                  (r) => t(eInvStatusKey(r.status)),
                );
              }, 'form')
            }
          >
            {t('sales.einv.submit')}
          </button>
        )}
        {actions.response && can('Sales.EInvoice.Resubmit') && (
          <button type="button" className="btn" disabled={busy} onClick={() => onOpen('response')}>
            {t('sales.einv.response')}
          </button>
        )}
        {actions.correct && can('Sales.EInvoice.Correct') && (
          <button type="button" className="btn" disabled={busy} onClick={() => onOpen('correct')}>
            {t('sales.einv.correct')}
          </button>
        )}
      </div>
      {anafMessages.length > 0 && (
        <div className="banner warn" aria-live="polite">
          <ul className="small">
            {anafMessages.map((m, i) => (
              <li key={i}>{m}</li>
            ))}
          </ul>
        </div>
      )}
      {action === 'response' && (
        <EInvoiceResponseForm
          busy={busy}
          onCancel={onClose}
          onSave={(status, uploadIndex, messages) =>
            void run(
              () => invoicesApi.recordResponse(h.id, status, uploadIndex, messages),
              (r) => t(eInvStatusKey(r.status)),
              onClose,
            )
          }
        />
      )}
      {action === 'correct' && (
        <EInvoiceCorrectForm
          buyerReference={h.buyerReference}
          rowVersion={h.rowVersion}
          busy={busy}
          onCancel={onClose}
          onSave={(buyerReference, rowVersion) =>
            void run(
              tracked(() => invoicesApi.correctEInvoice(h.id, buyerReference, rowVersion)),
              t('sales.einv.corrected'),
              onClose,
            )
          }
        />
      )}
      <h3>{t('sales.einv.history')}</h3>
      {submissions.data === undefined ? (
        <Loading query={submissions} />
      ) : submissions.data.length === 0 ? (
        <p className="muted">{t('sales.einv.noSubmissions')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.status')}</th>
              <th scope="col">{t('sales.einv.uploadIndex')}</th>
              <th scope="col">{t('sales.einv.sentAt')}</th>
              <th scope="col">{t('sales.einv.respondedAt')}</th>
              <th scope="col">{t('sales.einv.message')}</th>
            </tr>
          </thead>
          <tbody>
            {submissions.data.map((x) => (
              <tr key={x.id}>
                <td>{x.attempt}</td>
                <td>
                  <span className={EINV_PILL[x.status] ?? 'pill'}>{t(eInvStatusKey(x.status))}</span>
                </td>
                <td>{x.uploadIndex ?? '—'}</td>
                <td>{dateText(x.sentAt, true) || '—'}</td>
                <td>{dateText(x.respondedAt, true) || '—'}</td>
                <td className="small">{x.messages.length === 0 ? '—' : x.messages.join(' · ')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.einv.help')}</p>
    </section>
  );
}
