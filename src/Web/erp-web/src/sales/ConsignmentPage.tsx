import { decimalOf } from '../format/money';
import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { useErrorStop } from '../components/useErrorStop';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { useRunner } from './DocumentParts';
import {
  NOTE_PILL,
  REPORT_PILL,
  ReportStatus,
  deliveryApi,
  noteLabel,
  noteStatusKey,
  reportStatusKey,
  useConsignmentReport,
  useConsignmentReports,
  useConsignmentStock,
  useDeliveryNotes,
  type ConsignmentStock,
} from './deliveryApi';
import { dateText, errorText, numberText, parseNumber } from './salesApi';

const AT_THIRD_PARTY = 5;

/** Cantitatile raportului de consum: doar cele completate, pozitive si cel mult disponibilul la client. */
export function reportLines(stock: readonly ConsignmentStock[], qty: Readonly<Record<number, string>>) {
  const lines: { itemVariantId: number; qtyBase: number }[] = [];
  const bad: number[] = [];
  for (const s of stock) {
    const text = qty[s.itemVariantId]?.trim() ?? '';
    if (text === '') continue;
    const value = parseNumber(text);
    if (Number.isNaN(value) || value <= 0 || value > Number(s.availableQtyBase)) bad.push(s.itemVariantId);
    else lines.push({ itemVariantId: s.itemVariantId, qtyBase: value });
  }
  return { lines, bad };
}

const thisMonth = () => ({ from: todayIso().slice(0, 8) + '01', to: todayIso() });

/** Consignatie (v4-08): stocul la client in gestiunea „La terti”, avizele de consignatie, rapoartele de consum (sursa facturii FV-CSG). */
export function ConsignmentPage() {
  const stopped = useErrorStop();
  const user = useCurrentUser();
  const can = user.data?.permissions.includes('Sales.Consignment.Manage') ?? false;
  const warehouses = useWarehouses('');
  const sites = (warehouses.data?.warehouses ?? []).filter((w) => w.kind === AT_THIRD_PARTY && w.isActive && w.thirdPartyId != null);
  const [chosen, setChosen] = useState<number | undefined>();
  const site = sites.find((w) => w.id === chosen) ?? sites[0];
  const partnerId = site?.thirdPartyId ?? undefined;
  const stock = useConsignmentStock(site?.id);
  const notes = useDeliveryNotes(partnerId === undefined ? {} : { partnerId }, partnerId !== undefined);
  const reports = useConsignmentReports(partnerId === undefined ? {} : { partnerId });
  const { busy, error, run } = useRunner();
  const navigate = useNavigate();
  const [report, setReport] = useState(false);
  const [qty, setQty] = useState<Record<number, string>>({});
  const [period, setPeriod] = useState(thisMonth);
  const [show, setShow] = useState(false);
  const guard = useDraftGuard([qty, period]);
  const clear = () => {
    setQty({});
    setPeriod(thisMonth());
    setShow(false);
    guard.markClean();
  };
  const rows = stock.data ?? [];
  const draft = reportLines(rows, qty);
  const consignmentNotes = (notes.data ?? []).filter((n) => n.isConsignment);
  const saveReport = () => {
    setShow(true);
    if (stopped(draft.bad.length > 0) || site === undefined || partnerId === undefined || draft.lines.length === 0) return;
    void run(
      () =>
        withShownRows(
          deliveryApi.saveReport({
            id: null,
            docDate: todayIso(),
            partnerId,
            consignmentWarehouseId: site.id,
            periodFrom: period.from,
            periodTo: period.to,
            source: 1,
            note: null,
            lines: draft.lines.map((l) => ({ ...l, qtyBase: decimalOf(l.qtyBase) })),
            rowVersion: null,
          }),
          draft.lines,
          (l) => rows.find((r) => r.itemVariantId === l.itemVariantId)?.variantCode,
        ),
      t('common.saved'),
      (r) => {
        setReport(false);
        clear();
        void navigate(`/vanzari/consignatie/rapoarte/${r.id}`);
      },
    );
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesConsignment')}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.csg.title')}</h1>
          <div className="sub2">{t('sales.csg.subtitle')}</div>
        </div>
      </div>
      {warehouses.isLoadingError && <LoadError message={errorText(warehouses.error)} onRetry={() => void warehouses.refetch()} />}
      {warehouses.data !== undefined && sites.length === 0 && (
        <section className="card">
          <p className="muted">{t('sales.csg.noSites')}</p>
        </section>
      )}
      {sites.length > 0 && (
        <section className="card">
          <div className="toolbar-row">
            <select
              className="chip"
              aria-label={t('sales.dn.consignmentWarehouse')}
              value={site?.id ?? ''}
              onChange={(e) => {
                const next = Number(e.target.value);
                unsavedChanges.whenDiscarded(() => {
                  setChosen(next);
                  clear();
                }, 'form');
              }}
            >
              {sites.map((w) => (
                <option key={w.id} value={w.id}>{`${w.code} · ${w.name}${w.thirdPartyName == null ? '' : ` (${w.thirdPartyName})`}`}</option>
              ))}
            </select>
            {can && !report && rows.length > 0 && (
              <button
                type="button"
                className="btn primary"
                onClick={() => {
                  // Gestiunea deschisa implicit devine alegere: raportul inceput nu trece pe alta daca lista se schimba.
                  setChosen(site?.id);
                  setReport(true);
                }}
              >
                {t('sales.csg.newReport')}
              </button>
            )}
          </div>
          <h2>{t('sales.csg.stock')}</h2>
          {stock.data === undefined ? (
            stock.isError ? (
              <LoadError message={errorText(stock.error)} onRetry={() => void stock.refetch()} />
            ) : (
              <p className="muted">{t('app.loading')}</p>
            )
          ) : rows.length === 0 ? (
            <p className="muted">{t('sales.csg.noStock')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('sales.doc.col.item')}</th>
                  <th scope="col" className="num">
                    {t('sales.csg.onHand')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.csg.reported')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.csg.available')}
                  </th>
                  {report && (
                    <th scope="col" className="num">
                      {t('sales.csg.consumed')}
                    </th>
                  )}
                </tr>
              </thead>
              <tbody>
                {rows.map((s) => (
                  <tr key={s.itemVariantId} className={show && draft.bad.includes(s.itemVariantId) ? 'invalid' : ''}>
                    <td>
                      {s.variantCode} · {s.variantName}
                    </td>
                    <td className="num">
                      {numberText(s.onHandQtyBase)} {s.uomCode}
                    </td>
                    <td className="num">{numberText(s.reportedQtyBase)}</td>
                    <td className="num">{numberText(s.availableQtyBase)}</td>
                    {report && (
                      <td>
                        <input
                          className="cell-input num"
                          inputMode="decimal"
                          value={qty[s.itemVariantId] ?? ''}
                          aria-label={t('sales.csg.consumed')}
                          onChange={(e) => setQty({ ...qty, [s.itemVariantId]: e.target.value })}
                        />
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {report && (
            <div className="banner info">
              <div className="form-grid">
                <label>
                  {t('sales.csg.periodFrom')}
                  <DateInput value={period.from} onChange={(v) => setPeriod({ ...period, from: v })} aria-label={t('sales.csg.periodFrom')} />
                </label>
                <label>
                  {t('sales.csg.periodTo')}
                  <DateInput value={period.to} onChange={(v) => setPeriod({ ...period, to: v })} aria-label={t('sales.csg.periodTo')} />
                </label>
              </div>
              {show && draft.bad.length > 0 && (
                <p className="field-error" role="alert">
                  {t('sales.csg.err.over')}
                </p>
              )}
              {show && draft.lines.length === 0 && draft.bad.length === 0 && (
                <p className="field-error" role="alert">
                  {t('sales.csg.err.empty')}
                </p>
              )}
              <ErrorBanner message={error} />
              <div className="actions">
                <button
                  type="button"
                  className="btn"
                  disabled={busy}
                  onClick={() => {
                    setReport(false);
                    clear();
                  }}
                >
                  {t('common.cancel')}
                </button>
                <button type="button" className="btn primary" disabled={busy} onClick={saveReport}>
                  {t('common.save')}
                </button>
              </div>
            </div>
          )}
        </section>
      )}
      {site !== undefined && (
        <>
          <section className="card">
            <h2>{t('sales.csg.reports')}</h2>
            {reports.data === undefined ? (
              reports.isError ? (
                <LoadError message={errorText(reports.error)} onRetry={() => void reports.refetch()} />
              ) : (
                <p className="muted">{t('app.loading')}</p>
              )
            ) : reports.data.length === 0 ? (
              <p className="muted">{t('sales.csg.noReports')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.csg.col.report')}</th>
                    <th scope="col">{t('sales.csg.period')}</th>
                    <th scope="col" className="num">
                      {t('sales.do.col.lines')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.doc.col.qty')}
                    </th>
                    <th scope="col">{t('sales.doc.col.status')}</th>
                  </tr>
                </thead>
                <tbody>
                  {reports.data
                    .filter((r) => r.consignmentWarehouseId === site.id)
                    .map((r) => (
                      <tr key={r.id} className="clickable" onClick={() => void navigate(`/vanzari/consignatie/rapoarte/${r.id}`)}>
                        <td>
                          <Link to={`/vanzari/consignatie/rapoarte/${r.id}`}>{r.number ?? `#${r.id}`}</Link>
                          <div className="muted small">{dateText(r.docDate)}</div>
                        </td>
                        <td>
                          {dateText(r.periodFrom)} – {dateText(r.periodTo)}
                        </td>
                        <td className="num">{r.lineCount}</td>
                        <td className="num">{numberText(r.totalQtyBase)}</td>
                        <td>
                          <span className={REPORT_PILL[r.status] ?? 'pill'}>{t(reportStatusKey(r.status))}</span>
                        </td>
                      </tr>
                    ))}
                </tbody>
              </table>
            )}
          </section>
          <section className="card">
            <h2>{t('sales.csg.notes')}</h2>
            {notes.data === undefined ? (
              notes.isError ? (
                <LoadError message={errorText(notes.error)} onRetry={() => void notes.refetch()} />
              ) : (
                <p className="muted">{t('app.loading')}</p>
              )
            ) : consignmentNotes.length === 0 ? (
              <p className="muted">{t('sales.csg.noNotes')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.dn.col.note')}</th>
                    <th scope="col">{t('sales.doc.col.status')}</th>
                    <th scope="col">{t('sales.dn.deliveredAt')}</th>
                  </tr>
                </thead>
                <tbody>
                  {consignmentNotes.map((n) => (
                    <tr key={n.id}>
                      <td>
                        <Link to={`/vanzari/avize/${n.id}`}>{noteLabel(n.number, n.id)}</Link>
                        <div className="muted small">{dateText(n.docDate)}</div>
                      </td>
                      <td>
                        <span className={NOTE_PILL[n.status] ?? 'pill'}>{t(noteStatusKey(n.status))}</span>
                      </td>
                      <td>{dateText(n.deliveredAt, true) || '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <p className="muted small">{t('sales.csg.help')}</p>
          </section>
        </>
      )}
    </div>
  );
}

/** Fisa raportului de consum: liniile, validarea (numarul RCS, verificarea stocului ramas la client) si stergerea ciornei. */
export function ConsignmentReportPage() {
  const { id } = useParams();
  const reportId = Number(id) || undefined;
  const report = useConsignmentReport(reportId);
  const user = useCurrentUser();
  const can = user.data?.permissions.includes('Sales.Consignment.Manage') ?? false;
  const { version, tracked } = useDocumentVersion(report.data?.header.rowVersion ?? '');
  const { busy, error, run } = useRunner(report.data?.header.rowVersion);
  const navigate = useNavigate();
  const crumb = (
    <>
      {t('module.Sales')} › <Link to="/vanzari/consignatie">{t('menu.salesConsignment')}</Link>
    </>
  );
  if (report.data === undefined) {
    return (
      <div className="page wide purchasing-page">
        <div className="crumb">{crumb}</div>
        {report.isError ? (
          <LoadError message={errorText(report.error)} onRetry={() => void report.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  }
  const h = report.data.header;
  const label = h.number ?? `#${h.id}`;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {crumb} › {label}
      </div>
      <div className="head">
        <div>
          <h1>{t('sales.csg.heading', { number: label })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={REPORT_PILL[h.status] ?? 'pill'}>{t(reportStatusKey(h.status))}</span>{' '}
            <span className="pill">{t(`sales.csg.source.${h.source}` as TextKey)}</span>
          </div>
        </div>
      </div>
      <section className="card">
        <p className="muted small">{t('sales.csg.meta', { from: dateText(h.periodFrom), to: dateText(h.periodTo), date: dateText(h.docDate) })}</p>
        {h.note != null && <p className="muted small">{h.note}</p>}
        <ErrorBanner message={error} />
        {can && h.status === ReportStatus.draft && (
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  tracked(() => deliveryApi.validateReport(h.id, version)),
                  t('sales.csg.validated'),
                )
              }
            >
              {t('sales.dn.validate')}
            </button>
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                void run(
                  () => deliveryApi.deleteReport(h.id, version),
                  t('sales.doc.deleted'),
                  () => void navigate('/vanzari/consignatie'),
                )
              }
            >
              {t('sales.doc.delete')}
            </button>
          </div>
        )}
        {h.status === ReportStatus.validated && <p className="muted small">{t('sales.csg.invoiceHelp')}</p>}
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')} ({report.data.lines.length})
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col" className="num">
                {t('sales.csg.consumed')}
              </th>
            </tr>
          </thead>
          <tbody>
            {report.data.lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNo}</td>
                <td>
                  {l.variantCode} · {l.variantName}
                </td>
                <td className="num">
                  {numberText(l.qtyBase)} {l.uomCode}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}
