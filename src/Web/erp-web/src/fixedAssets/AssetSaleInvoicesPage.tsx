import { useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router';
import { api } from '../api/client';
import { downloadFile } from '../api/download';
import { unwrap } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { t } from '../i18n';
import { TotalsRow, useRunner } from '../sales/DocumentParts';
import {
  EINV_PILL,
  EInvStatus,
  INVOICE_PILL,
  INVOICE_STATUSES,
  InvoiceStatus,
  eInvStatusKey,
  invoiceLabel,
  invoiceStatusKey,
  type SaveInvoice,
} from '../sales/invoicesApi';
import { dateText, errorText, moneyText, numberText } from '../sales/salesApi';

// Facturile FV-MF emise de contabilul de mijloace fixe cu dreptul ingust Sales.Invoice.AssetSale (02.15 M5, Precizare D3): lista, fisa (validarea,
// stergerea ciornei, PDF-ul); ciorna se completeaza in formularul facturii (NewInvoicePage, modul ingust). Restul facturilor raman ale Vanzarilor.

export const ASSET_SALE_INVOICES = '/mijloace-fixe/facturi-vanzare';

const keys = {
  list: (status: number | undefined, search: string) => ['sales', 'docs', 'asset-sale-invoices', status ?? 0, search] as const,
  one: (id: number) => ['sales', 'docs', 'asset-sale-invoice', id] as const,
};

const byId = (id: number) => ({ params: { path: { id } } });

export const assetSaleInvoicesApi = {
  async save(body: SaveInvoice) {
    return body.id == null
      ? unwrap(await api.POST('/api/sales/asset-sale-invoices', { body }))
      : unwrap(await api.PUT('/api/sales/asset-sale-invoices/{id}', { ...byId(body.id), body }));
  },
  async validate(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/asset-sale-invoices/{id}/validate', { ...byId(id), body: { id, rowVersion } }));
  },
  async remove(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/sales/asset-sale-invoices/{id}/delete', { ...byId(id), body: { id, rowVersion } }));
  },
};

function useAssetSaleInvoices(status: number | undefined, search: string) {
  return useQuery({
    queryKey: keys.list(status, search),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/sales/asset-sale-invoices', {
          params: { query: { ...(status === undefined ? {} : { status }), ...(search === '' ? {} : { search }) } },
          signal,
        }),
      ),
  });
}

function useAssetSaleInvoice(id: number | undefined) {
  return useQuery({
    queryKey: keys.one(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/sales/asset-sale-invoices/{id}', { ...byId(id ?? 0), signal })),
  });
}

/** Lista facturilor FV-MF (dreptul ingust). */
export function AssetSaleInvoicesPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const [status, setStatus] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const list = useAssetSaleInvoices(status, search.trim());
  const rows = list.data ?? [];
  const canIssue = user.data?.permissions.includes('Sales.Invoice.AssetSale') ?? false;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faAssetSaleInvoices')}
      </div>
      <div className="head">
        <div>
          <h1>{t('fa.fvmf.title')}</h1>
          <div className="sub2">{t('fa.fvmf.subtitle')}</div>
        </div>
        <div className="actions">
          {canIssue && (
            <Link className="btn primary" to={`${ASSET_SALE_INVOICES}/nou`}>
              {t('sales.inv.newAssetSale')}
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
        {list.isError && <LoadError message={errorText(list.error)} onRetry={() => void list.refetch()} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.inv.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.inv.col.invoice')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.einv.title')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => void navigate(`${ASSET_SALE_INVOICES}/${r.id}`)}>
                  <td>
                    <Link to={`${ASSET_SALE_INVOICES}/${r.id}`} onClick={(e) => e.stopPropagation()}>
                      {invoiceLabel(r.number, r.id)}
                    </Link>
                    <div className="muted small">
                      {dateText(r.docDate)} · {r.transactionCode}
                    </div>
                  </td>
                  <td>{r.partnerName}</td>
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
                  <td className="num">
                    {moneyText(r.totalAmount)} <span className="muted small">{r.currencyCode}</span>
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

/** Fisa facturii FV-MF (dreptul ingust): totalurile, liniile cu fisele, validarea, stergerea ciornei si PDF-ul. */
export function AssetSaleInvoicePage() {
  const { id: raw } = useParams();
  const id = Number(raw);
  const invoice = useAssetSaleInvoice(Number.isInteger(id) && id > 0 ? id : undefined);
  const navigate = useNavigate();
  const user = useCurrentUser();
  const { busy, error, run, download } = useRunner();
  const canIssue = user.data?.permissions.includes('Sales.Invoice.AssetSale') ?? false;
  if (invoice.data === undefined) {
    return (
      <div className="page wide">
        {invoice.isError ? (
          <LoadError message={errorText(invoice.error)} onRetry={() => void invoice.refetch()} />
        ) : (
          <p className="muted">{t('app.loading')}</p>
        )}
      </div>
    );
  }
  const h = invoice.data.header;
  const label = invoiceLabel(h.number, h.id);
  const draft = h.status === InvoiceStatus.draft;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › <Link to={ASSET_SALE_INVOICES}>{t('menu.faAssetSaleInvoices')}</Link> › {label}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.inv.heading', { number: label })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={INVOICE_PILL[h.status] ?? 'pill'}>{t(invoiceStatusKey(h.status))}</span>{' '}
            <span className="pill">{h.transactionCode}</span>
            {h.eInvoiceStatus !== EInvStatus.notSent && (
              <>
                {' '}
                <span className={EINV_PILL[h.eInvoiceStatus] ?? 'pill'}>{t(eInvStatusKey(h.eInvoiceStatus))}</span>
              </>
            )}
          </div>
        </div>
      </div>
      <section className="card">
        <TotalsRow
          items={[
            { label: t('sales.doc.net'), value: h.netAmount, currency: h.currencyCode },
            { label: t('sales.doc.vat'), value: h.vatAmount },
            { label: t('sales.doc.total'), value: h.totalAmount },
          ]}
        />
        <p className="muted small">{t('sales.inv.meta', { transaction: h.transactionCode, date: dateText(h.docDate), by: h.createdByName })}</p>
        <ErrorBanner message={error} />
        <div className="actions">
          {draft && canIssue && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => assetSaleInvoicesApi.validate(h.id, h.rowVersion),
                  (r) => (r.warnings.length > 0 ? `${t('sales.inv.validated')} ${r.warnings.join(' ')}` : t('sales.inv.validated')),
                )
              }
            >
              {t('sales.inv.validate')}
            </button>
          )}
          {draft && canIssue && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                void run(
                  () => assetSaleInvoicesApi.remove(h.id, h.rowVersion),
                  t('sales.doc.deleted'),
                  () => void navigate(ASSET_SALE_INVOICES),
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
                () => downloadFile(`/api/sales/asset-sale-invoices/${h.id}/pdf`, {}, `Factura ${(h.number ?? 'ciorna').replaceAll('/', '-')}.pdf`),
                t('sales.doc.pdfDone'),
              )
            }
          >
            {t('sales.doc.pdf')}
          </button>
        </div>
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({invoice.data.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.inv.asset.col')}</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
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
            {invoice.data.lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNo}</td>
                <td>{l.assetInventoryNumber ?? '—'}</td>
                <td>{l.description ?? '—'}</td>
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
    </div>
  );
}
