import { decimalOf, decimalOrNull, sumAmounts } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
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
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useItemLookups } from '../items/itemApi';
import { TextForm, useRunner } from './DocumentParts';
import {
  EINV_PILL,
  FREQUENCIES,
  Frequency,
  INVOICE_PILL,
  InvoiceKind,
  MASS_PILL,
  PLAN_PILL,
  PLAN_STATUSES,
  PlanStatus,
  daysLeft,
  eInvStatusKey,
  frequencyKey,
  invoiceLabel,
  invoiceStatusKey,
  invoicesApi,
  massStatusKey,
  planStatusKey,
  runnable,
  useBillingPlan,
  useBillingPlanForecast,
  useBillingPlans,
  useConsumerPriceIndexes,
  useEInvoiceIssues,
  useInvoices,
  useMassRuns,
  useOpenAdvances,
  type MassFilter,
  type MassPreview,
  type PlanDetail,
  type SavePlan,
  usePlanAmount,
} from './invoicesApi';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

const Loading = ({ query }: { readonly query: { isError: boolean; error: unknown; refetch: () => unknown } }) =>
  query.isError ? (
    <LoadError message={errorText(query.error)} onRetry={() => void query.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

function Page({
  title,
  sub,
  crumbs,
  actions,
  children,
}: {
  readonly title: string;
  readonly sub?: ReactNode;
  readonly crumbs: readonly ReactNode[];
  readonly actions?: ReactNode;
  readonly children: ReactNode;
}) {
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Sales')}
        {crumbs.map((c, i) => (
          <span key={i}> › {c}</span>
        ))}
      </div>
      <div className="head">
        <div>
          <h1>{title}</h1>
          {sub !== undefined && <div className="sub2">{sub}</div>}
        </div>
        {actions !== undefined && <div className="actions">{actions}</div>}
      </div>
      {children}
    </div>
  );
}

// ---------- v5-03 Facturarea in masa ----------

/** Facturarea in masa (v5-03): previzualizarea gruparilor pana la o data, problemele, avizele care asteapta; rularea si istoricul rularilor. */
export function MassInvoicingPage() {
  const user = useCurrentUser();
  const canRun = user.data?.permissions.includes('Sales.Invoice.Mass') ?? false;
  const [upTo, setUpTo] = useState(todayIso());
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const [preview, setPreview] = useState<{ filter: MassFilter; data: MassPreview } | undefined>();
  const [chosen, setChosen] = useState<string[]>([]);
  const [autoValidate, setAutoValidate] = useState(false);
  // Punctul de pornire e propunerea previzualizata (toate grupurile fara probleme), pusa cu `markClean` in `doPreview`.
  const guard = useDraftGuard(canRun && preview !== undefined ? [new Set(chosen), autoValidate] : null);
  const { busy, error, run } = useRunner();
  const runs = useMassRuns();
  const filter: MassFilter = { upTo, partnerId: partner?.id ?? null };
  const doPreview = () =>
    void run(
      () => invoicesApi.preview(filter),
      (r) => t('sales.mass.previewed', { count: r.proposals.length }),
      (r) => {
        setPreview({ filter, data: r });
        setChosen(runnable(r.proposals));
        guard.markClean();
      },
    );
  const total = sumAmounts((preview?.data.proposals ?? []).filter((p) => chosen.includes(p.groupKey)).map((p) => p.amount));
  return (
    <Page
      title={t('sales.mass.title')}
      sub={t('sales.mass.subtitle')}
      crumbs={[
        <Link key="i" to="/vanzari/facturi">
          {t('menu.salesInvoices')}
        </Link>,
        t('menu.salesMassInvoicing'),
      ]}
    >
      <section className="card">
        <div className="toolbar-row">
          <label>
            {t('sales.mass.upTo')} <DateInput value={upTo} required onChange={setUpTo} aria-label={t('sales.mass.upTo')} />
          </label>
          <PartnerPicker
            value={partner}
            placeholder={t('sales.doc.customer')}
            onChange={(p) => setPartner(p === undefined ? undefined : { id: p.id, name: p.name })}
          />
          <button type="button" className="btn primary" disabled={busy || upTo === ''} onClick={() => unsavedChanges.whenDiscarded(doPreview, 'form')}>
            {t('sales.mass.preview')}
          </button>
        </div>
        <ErrorBanner message={error} />
        {preview !== undefined && (
          <>
            <h2>
              {t('sales.mass.proposals')} ({preview.data.proposals.length})
            </h2>
            {preview.data.proposals.length === 0 ? (
              <p className="muted">{t('sales.mass.noProposals')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col" />
                    <th scope="col">{t('sales.doc.customer')}</th>
                    <th scope="col">{t('sales.mass.period')}</th>
                    <th scope="col">{t('sales.mass.notes')}</th>
                    <th scope="col" className="num">
                      {t('sales.doc.total')}
                    </th>
                    <th scope="col">{t('sales.mass.issues')}</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.data.proposals.map((p) => (
                    <tr key={p.groupKey} className={p.issues.length > 0 ? 'row-warn' : ''}>
                      <td>
                        <input
                          type="checkbox"
                          aria-label={p.partnerName}
                          checked={chosen.includes(p.groupKey)}
                          onChange={(e) => setChosen(e.target.checked ? [...chosen, p.groupKey] : chosen.filter((k) => k !== p.groupKey))}
                        />
                      </td>
                      <td>{p.partnerName}</td>
                      <td>{dateText(p.periodEnd)}</td>
                      <td className="small">
                        {p.noteNumbers.map((n, i) => (
                          <span key={n}>
                            {i > 0 && ', '}
                            <Link to={`/vanzari/avize/${p.noteIds[i]}`}>{n}</Link>
                          </span>
                        ))}
                      </td>
                      <td className="num">
                        {moneyText(p.amount)} <span className="muted small">{p.currencyCode}</span>
                      </td>
                      <td className="small">{p.issues.length === 0 ? '—' : p.issues.join(' · ')}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            {preview.data.excluded.length > 0 && (
              <>
                <h3>
                  {t('sales.mass.excluded')} ({preview.data.excluded.length})
                </h3>
                <table className="simple">
                  <thead>
                    <tr>
                      <th scope="col">{t('sales.dn.col.note')}</th>
                      <th scope="col">{t('sales.doc.customer')}</th>
                      <th scope="col">{t('sales.mass.reason')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {preview.data.excluded.map((x) => (
                      <tr key={x.deliveryNoteId}>
                        <td>
                          <Link to={`/vanzari/avize/${x.deliveryNoteId}`}>{x.number ?? `#${x.deliveryNoteId}`}</Link>
                        </td>
                        <td>{x.partnerName}</td>
                        <td>{x.reason}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </>
            )}
            {canRun && preview.data.proposals.length > 0 && (
              <div className="actions">
                <span className="muted">{t('sales.mass.selected', { count: chosen.length, total: moneyText(total) })}</span>
                <label className="check">
                  <input type="checkbox" checked={autoValidate} onChange={(e) => setAutoValidate(e.target.checked)} />
                  {t('sales.mass.autoValidate')}
                </label>
                <button
                  type="button"
                  className="btn primary"
                  disabled={busy || chosen.length === 0}
                  onClick={() =>
                    void run(
                      () => invoicesApi.runMass(preview.filter, chosen, autoValidate),
                      (r) => t('sales.mass.ran', { invoices: r.invoiceCount, failed: r.failedCount }),
                      () => {
                        setPreview(undefined);
                        setChosen([]);
                        guard.markClean();
                      },
                    )
                  }
                >
                  {t('sales.mass.run')}
                </button>
              </div>
            )}
          </>
        )}
        <p className="muted small">{t('sales.mass.help')}</p>
      </section>
      <section className="card">
        <h2>{t('sales.mass.runs')}</h2>
        {runs.data === undefined ? (
          <Loading query={runs} />
        ) : runs.data.length === 0 ? (
          <p className="muted">{t('sales.mass.noRuns')}</p>
        ) : (
          runs.data.map((r) => (
            <details key={r.id} className="group-block">
              <summary>
                {dateText(r.startedAt, true)} · {t('sales.mass.upTo')} {dateText(r.upToDate)} · {r.startedByName}
                {r.isAutomatic && (
                  <>
                    {' '}
                    <span className="pill info">{t('sales.mass.automatic')}</span>
                  </>
                )}{' '}
                <span className="muted small">
                  {t('sales.mass.ran', { invoices: r.invoiceCount, failed: r.failedCount })} · {moneyText(r.totalAmountRon)} RON
                </span>
              </summary>
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">#</th>
                    <th scope="col">{t('sales.doc.customer')}</th>
                    <th scope="col" className="num">
                      {t('sales.mass.notes')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.doc.total')}
                    </th>
                    <th scope="col">{t('sales.doc.col.status')}</th>
                    <th scope="col">{t('sales.inv.col.invoice')}</th>
                  </tr>
                </thead>
                <tbody>
                  {r.items.map((x) => (
                    <tr key={x.id}>
                      <td>{x.seq}</td>
                      <td>{x.partnerName}</td>
                      <td className="num">{x.noteCount}</td>
                      <td className="num">
                        {moneyText(x.amount)} <span className="muted small">{x.currencyCode}</span>
                      </td>
                      <td>
                        <span className={MASS_PILL[x.status] ?? 'pill'}>{t(massStatusKey(x.status))}</span>
                        {x.errorMessage != null && <div className="field-error small">{x.errorMessage}</div>}
                      </td>
                      <td>{x.invoiceId == null ? '—' : <Link to={`/vanzari/facturi/${x.invoiceId}`}>{invoiceLabel(x.invoiceNumber, x.invoiceId)}</Link>}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </details>
          ))
        )}
      </section>
    </Page>
  );
}

// ---------- v5-05 Facturile de avans ----------

/** Facturile de avans (v5-05): avansurile emise, cele deschise ale clientului (neregularizate) si emiterea unui avans nou. */
export function AdvanceInvoicesPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const canIssue = user.data?.permissions.includes('Sales.Invoice.Advance') ?? false;
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const [form, setForm] = useState(false);
  const list = useInvoices({ kind: InvoiceKind.advance, ...(partner === undefined ? {} : { partnerId: partner.id }) });
  const open = useOpenAdvances(partner?.id);
  return (
    <Page
      title={t('sales.adv.title')}
      sub={t('sales.adv.subtitle')}
      crumbs={[
        <Link key="i" to="/vanzari/facturi">
          {t('menu.salesInvoices')}
        </Link>,
        t('menu.salesAdvances'),
      ]}
      actions={
        canIssue ? (
          <button type="button" className="btn primary" onClick={() => setForm(true)}>
            {t('sales.adv.new')}
          </button>
        ) : undefined
      }
    >
      {form && <AdvanceForm partner={partner} onCancel={() => setForm(false)} onSaved={(id) => void navigate(`/vanzari/facturi/${id}`)} />}
      <section className="card">
        <div className="toolbar-row">
          <PartnerPicker
            value={partner}
            placeholder={t('sales.doc.customer')}
            onChange={(p) => setPartner(p === undefined ? undefined : { id: p.id, name: p.name })}
          />
        </div>
        {partner !== undefined && (
          <>
            <h2>{t('sales.adv.open')}</h2>
            {open.data === undefined ? (
              <Loading query={open} />
            ) : open.data.length === 0 ? (
              <p className="muted">{t('sales.adv.none')}</p>
            ) : (
              <table className="simple">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.inv.col.invoice')}</th>
                    <th scope="col">{t('sales.adv.order')}</th>
                    <th scope="col" className="num">
                      {t('sales.inv.col.vatRate')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.adv.base')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.adv.settled')}
                    </th>
                    <th scope="col" className="num">
                      {t('sales.adv.openBase')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {open.data.map((a) => (
                    <tr key={`${a.advanceInvoiceId}|${a.vatPercent}`}>
                      <td>
                        <Link to={`/vanzari/facturi/${a.advanceInvoiceId}`}>{a.number}</Link>
                        <div className="muted small">{dateText(a.docDate)}</div>
                      </td>
                      <td>
                        {a.salesOrderId == null ? '—' : <Link to={`/vanzari/comenzi/${a.salesOrderId}`}>{a.salesOrderNumber ?? `#${a.salesOrderId}`}</Link>}
                      </td>
                      <td className="num">
                        {numberText(a.vatPercent)}% <span className="muted small">{a.vatCategoryCode}</span>
                      </td>
                      <td className="num">
                        {moneyText(a.base)} <span className="muted small">{a.currencyCode}</span>
                      </td>
                      <td className="num">{moneyText(a.settledBase)}</td>
                      <td className="num">{moneyText(a.openBase)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </>
        )}
        <h2>{t('sales.adv.issued')}</h2>
        {list.data === undefined ? (
          <Loading query={list} />
        ) : list.data.length === 0 ? (
          <p className="muted">{t('sales.inv.none')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.inv.col.invoice')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col" className="num">
                  {t('sales.doc.total')}
                </th>
              </tr>
            </thead>
            <tbody>
              {list.data.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/vanzari/facturi/${r.id}`}>{invoiceLabel(r.number, r.id)}</Link>
                    <div className="muted small">{dateText(r.docDate)}</div>
                  </td>
                  <td>{r.partnerName}</td>
                  <td>
                    <span className={INVOICE_PILL[r.status] ?? 'pill'}>{t(invoiceStatusKey(r.status))}</span>
                  </td>
                  <td className="num">
                    {moneyText(r.totalAmount)} <span className="muted small">{r.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.adv.help')}</p>
      </section>
    </Page>
  );
}

/** Emiterea avansului: clientul (sau comanda, care il da), suma cu TVA, data incasarii (faptul generator) si cota. */
function AdvanceForm({
  partner: initialPartner,
  onCancel,
  onSaved,
}: {
  readonly partner: { id: number; name: string } | undefined;
  readonly onCancel: () => void;
  readonly onSaved: (id: number) => void;
}) {
  const stopped = useErrorStop();
  const lookups = useItemLookups();
  const [partner, setPartner] = useState(initialPartner);
  const [orderId, setOrderId] = useState('');
  const [amount, setAmount] = useState('');
  const [docDate, setDocDate] = useState(todayIso());
  const [collectionDate, setCollectionDate] = useState(todayIso());
  const [vatRateId, setVatRateId] = useState<number | undefined>();
  const [notes, setNotes] = useState('');
  const guard = useDraftGuard([partner, orderId, amount, docDate, collectionDate, vatRateId, notes]);
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const value = parseNumber(amount);
  const order = optionalNumber(orderId);
  const errors = {
    who: partner === undefined && order === null,
    amount: Number.isNaN(value) || value <= 0,
    order: order !== null && (Number.isNaN(order) || order <= 0),
    vat: order === null && vatRateId === undefined,
  };
  const rates = (lookups.data?.vatRates ?? []).filter((r) => r.validTo == null);
  const save = () => {
    setShow(true);
    if (stopped(errors.who || errors.amount || errors.order || errors.vat)) return;
    void run(
      () =>
        invoicesApi.issueAdvance({
          invoiceId: null,
          transactionTypeId: null,
          salesOrderId: order,
          partnerId: partner?.id ?? null,
          amount: decimalOf(value),
          docDate,
          collectionDate,
          vatRateId: vatRateId ?? null,
          currencyCode: null,
          notes: notes.trim() === '' ? null : notes.trim(),
          rowVersion: null,
        }),
      t('common.saved'),
      (r) => {
        guard.markClean();
        onSaved(r.id);
      },
    );
  };
  return (
    <section className="card">
      <h2>{t('sales.adv.new')}</h2>
      <div className="form-grid">
        <label>
          {t('sales.doc.customer')}
          <PartnerPicker
            value={partner}
            placeholder={t('sales.doc.customer')}
            onChange={(p) => setPartner(p === undefined ? undefined : { id: p.id, name: p.name })}
          />
          {show && errors.who && (
            <span className="field-error" role="alert">
              {t('sales.adv.err.who')}
            </span>
          )}
        </label>
        <label>
          {t('sales.adv.orderId')}
          <input className="cell-input" inputMode="numeric" value={orderId} onChange={(e) => setOrderId(e.target.value)} />
          {show && errors.order && (
            <span className="field-error" role="alert">
              {t('sales.cfg.invalidNumber')}
            </span>
          )}
        </label>
        <label>
          {t('sales.adv.amount')} *
          <input className="cell-input num" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} aria-label={t('sales.adv.amount')} />
          {show && errors.amount && (
            <span className="field-error" role="alert">
              {t('sales.cfg.invalidNumber')}
            </span>
          )}
        </label>
        <label>
          {t('sales.doc.docDate')}
          <DateInput value={docDate} required onChange={setDocDate} aria-label={t('sales.doc.docDate')} />
        </label>
        <label>
          {t('sales.adv.collectionDate')}
          <DateInput value={collectionDate} required onChange={setCollectionDate} aria-label={t('sales.adv.collectionDate')} />
        </label>
        <label>
          {t('sales.inv.col.vatRate')}
          <select className="cell-input" value={vatRateId ?? ''} onChange={(e) => setVatRateId(e.target.value === '' ? undefined : Number(e.target.value))}>
            <option value="">{t('sales.adv.rateFromOrder')}</option>
            {rates.map((r) => (
              <option key={r.id} value={r.id}>{`${r.code} · ${r.name}`}</option>
            ))}
          </select>
          {show && errors.vat && (
            <span className="field-error" role="alert">
              {t('sales.adv.err.vat')}
            </span>
          )}
        </label>
      </div>
      <label className="stacked">
        {t('field.notes')}
        <textarea className="cell-input" rows={2} maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} />
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={save}>
          {t('sales.adv.issue')}
        </button>
      </div>
    </section>
  );
}

// ---------- v5-06 e-Factura emise ----------

/** e-Factura emise (v5-06): facturile de trimis, respinse, cu eroare sau intarziate, cu termenul si ultimul mesaj ANAF. */
export function EInvoicesPage() {
  const issues = useEInvoiceIssues();
  const today = todayIso();
  return (
    <Page
      title={t('sales.einv.pageTitle')}
      sub={t('sales.einv.pageSubtitle')}
      crumbs={[
        <Link key="i" to="/vanzari/facturi">
          {t('menu.salesInvoices')}
        </Link>,
        t('menu.salesEInvoices'),
      ]}
    >
      <section className="card">
        {issues.data === undefined ? (
          <Loading query={issues} />
        ) : issues.data.length === 0 ? (
          <p className="muted">{t('sales.einv.noIssues')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.inv.col.invoice')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.einv.deadlineCol')}</th>
                <th scope="col">{t('sales.einv.message')}</th>
              </tr>
            </thead>
            <tbody>
              {issues.data.map((x) => {
                const left = daysLeft(x.deadline, today);
                return (
                  <tr key={x.invoiceId} className={left !== null && left < 0 ? 'row-bad' : left !== null && left <= 1 ? 'row-warn' : ''}>
                    <td>
                      <Link to={`/vanzari/facturi/${x.invoiceId}`}>{invoiceLabel(x.number, x.invoiceId)}</Link>
                      <div className="muted small">{dateText(x.docDate)}</div>
                    </td>
                    <td>{x.partnerName}</td>
                    <td>
                      <span className={EINV_PILL[x.status] ?? 'pill'}>{t(eInvStatusKey(x.status))}</span>
                    </td>
                    <td>
                      {dateText(x.deadline) || '—'}
                      {left !== null && (
                        <div className="muted small">{left < 0 ? t('sales.einv.overdue', { count: -left }) : t('sales.doc.days', { count: left })}</div>
                      )}
                    </td>
                    <td className="small">{x.lastMessage ?? '—'}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
        <p className="muted small">{t('sales.einv.pageHelp')}</p>
      </section>
    </Page>
  );
}

// ---------- v5-08 Facturarea recurenta ----------

/** Facturarea recurenta (v5-08): planurile cu frecventa, valoarea pe perioada si urmatoarea factura; rularea planurilor scadente. */
export function BillingPlansPage() {
  const navigate = useNavigate();
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.BillingPlan.Manage') ?? false;
  const [status, setStatus] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const [dueOnly, setDueOnly] = useState(false);
  const list = useBillingPlans({ ...(status === undefined ? {} : { status }), ...(search.trim() === '' ? {} : { search: search.trim() }) });
  const { busy, error, run } = useRunner();
  const rows = (list.data ?? []).filter((p) => !dueOnly || p.indexationDue);
  return (
    <Page
      title={t('sales.bp.title')}
      sub={t('sales.bp.subtitle')}
      crumbs={[t('menu.salesBillingPlans')]}
      actions={
        canManage ? (
          <>
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() =>
                void run(
                  () => invoicesApi.runDue(null),
                  (r) =>
                    r.errors.length > 0
                      ? `${t('sales.bp.ran', { plans: r.plans, invoices: r.invoices })} ${r.errors.join(' ')}`
                      : t('sales.bp.ran', { plans: r.plans, invoices: r.invoices }),
                )
              }
            >
              {t('sales.bp.runDue')}
            </button>
            <Link className="btn primary" to="/vanzari/facturare-recurenta/nou">
              {t('sales.bp.new')}
            </Link>
          </>
        ) : undefined
      }
    >
      <section className="card">
        <ErrorBanner message={error} />
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            placeholder={t('sales.bp.search')}
            aria-label={t('sales.bp.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row" role="group" aria-label={t('sales.doc.views')}>
            <button
              type="button"
              className={status === undefined && !dueOnly ? 'chip on' : 'chip'}
              aria-pressed={status === undefined && !dueOnly}
              onClick={() => {
                setStatus(undefined);
                setDueOnly(false);
              }}
            >
              {t('sales.pf.all')}
            </button>
            {PLAN_STATUSES.map((s) => (
              <button
                key={s}
                type="button"
                className={status === s && !dueOnly ? 'chip on' : 'chip'}
                aria-pressed={status === s && !dueOnly}
                onClick={() => {
                  setStatus(s);
                  setDueOnly(false);
                }}
              >
                {t(planStatusKey(s))}
              </button>
            ))}
            <button
              type="button"
              className={dueOnly ? 'chip on' : 'chip'}
              aria-pressed={dueOnly}
              title={t('sales.bp.indexDueHint')}
              onClick={() => {
                setStatus(undefined);
                setDueOnly(true);
              }}
            >
              {t('sales.bp.indexDue')}
            </button>
          </div>
        </div>
        {list.data === undefined && <Loading query={list} />}
        {list.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.bp.none')}</p>}
        {rows.length > 0 && (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.bp.col.plan')}</th>
                <th scope="col">{t('sales.doc.customer')}</th>
                <th scope="col">{t('sales.bp.frequency')}</th>
                <th scope="col">{t('sales.doc.col.status')}</th>
                <th scope="col">{t('sales.bp.nextBilling')}</th>
                <th scope="col" className="num">
                  {t('sales.bp.periodAmount')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((p) => (
                <tr key={p.id} className="clickable" onClick={() => void navigate(`/vanzari/facturare-recurenta/${p.id}`)}>
                  <td>
                    <Link to={`/vanzari/facturare-recurenta/${p.id}`} onClick={(e) => e.stopPropagation()}>
                      {p.number ?? `#${p.id}`}
                    </Link>
                    {p.contractRef != null && <div className="muted small">{p.contractRef}</div>}
                  </td>
                  <td>{p.partnerName}</td>
                  <td>
                    {t(frequencyKey(p.frequency))}
                    {p.frequency === Frequency.everyN && ` (${p.intervalCount})`}
                  </td>
                  <td>
                    <span className={PLAN_PILL[p.status] ?? 'pill'}>{t(planStatusKey(p.status))}</span>
                    {p.indexationDue && (
                      <>
                        {' '}
                        <span className="pill warn" title={t('sales.bp.indexDueHint')}>
                          {t('sales.bp.indexDue')}
                        </span>
                      </>
                    )}
                  </td>
                  <td>{dateText(p.nextBillingDate) || '—'}</td>
                  <td className="num">
                    {moneyText(p.periodAmount)} <span className="muted small">{p.currencyCode}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      <div className="cols2">
        <UpcomingPlanInvoices />
        <ConsumerPriceIndexes canManage={canManage} />
      </div>
    </Page>
  );
}

/** Ziua ISO mutata cu un numar de zile (calendar, fara fus orar). */
export function plusDays(iso: string, days: number) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

const FORECAST_DAYS = 90;

/** Urmatoarele facturi ale planurilor active (prognoza pe 90 de zile): planul, perioada, data emiterii, incasarea asteptata si valoarea cu TVA. */
function UpcomingPlanInvoices() {
  const [from] = useState(todayIso);
  const forecast = useBillingPlanForecast(from, plusDays(from, FORECAST_DAYS));
  const rows = forecast.data ?? [];
  return (
    <section className="card">
      <h2>{t('sales.bp.upcoming')}</h2>
      <p className="muted small">{t('sales.bp.upcomingHint')}</p>
      {forecast.data === undefined && <Loading query={forecast} />}
      {forecast.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.bp.noUpcoming')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.bp.col.plan')}</th>
              <th scope="col">{t('sales.bp.period')}</th>
              <th scope="col">{t('sales.bp.col.billingDate')}</th>
              <th scope="col">{t('sales.bp.col.expectedReceipt')}</th>
              <th scope="col" className="num">
                {t('sales.doc.total')}
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={`${r.billingPlanId}|${r.periodFrom}`}>
                <td>
                  <Link to={`/vanzari/facturare-recurenta/${r.billingPlanId}`}>{r.number ?? `#${r.billingPlanId}`}</Link>
                </td>
                <td>
                  {dateText(r.periodFrom)} – {dateText(r.periodTo)}
                </td>
                <td>{dateText(r.billingDate)}</td>
                <td>{dateText(r.expectedReceiptDate)}</td>
                <td className="num">
                  {moneyText(r.amountWithVat)} <span className="muted small">{r.currencyCode}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

/** Erorile indicelui introdus: anul 2000–2100 si procentul peste -100. */
export function priceIndexErrors(year: string, pct: string) {
  const y = Number(year);
  const p = parseNumber(pct);
  return { year: !Number.isInteger(y) || y < 2000 || y > 2100, pct: pct.trim() === '' || Number.isNaN(p) || p <= -100 };
}

/** Indicii preturilor de consum (INS), introdusi o data pe an; un an existent se corecteaza prin aceeasi salvare. */
function ConsumerPriceIndexes({ canManage }: { readonly canManage: boolean }) {
  const stopped = useErrorStop();
  const indexes = useConsumerPriceIndexes();
  const { busy, error, run } = useRunner();
  const [year, setYear] = useState(() => String(Number(todayIso().slice(0, 4)) - 1));
  const [pct, setPct] = useState('');
  const guard = useDraftGuard([year, pct]);
  const [show, setShow] = useState(false);
  const errors = priceIndexErrors(year, pct);
  const rows = indexes.data ?? [];
  const save = () => {
    setShow(true);
    if (stopped(errors.year || errors.pct)) return;
    void run(
      () => invoicesApi.savePriceIndex(Number(year), parseNumber(pct)),
      t('sales.bp.cpiSaved'),
      () => {
        setPct('');
        setShow(false);
        guard.markClean();
      },
    );
  };
  return (
    <section className="card">
      <h2>{t('sales.bp.cpi')}</h2>
      <p className="muted small">{t('sales.bp.cpiHint')}</p>
      {indexes.data === undefined && <Loading query={indexes} />}
      {indexes.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.bp.cpiNone')}</p>}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.bp.cpiYear')}</th>
              <th scope="col" className="num">
                {t('sales.bp.cpiPct')}
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((x) => (
              <tr key={x.year}>
                <td>{x.year}</td>
                <td className="num">{numberText(x.pct)}%</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canManage && (
        <>
          <div className="form-grid">
            <label>
              {t('sales.bp.cpiYear')} *<input className="cell-input num" inputMode="numeric" value={year} onChange={(e) => setYear(e.target.value)} />
              {show && errors.year && (
                <span className="field-error" role="alert">
                  {t('sales.cfg.invalidNumber')}
                </span>
              )}
            </label>
            <label>
              {t('sales.bp.cpiPct')} *<input className="cell-input num" inputMode="decimal" value={pct} onChange={(e) => setPct(e.target.value)} />
              {show && errors.pct && (
                <span className="field-error" role="alert">
                  {t('sales.cfg.invalidNumber')}
                </span>
              )}
            </label>
          </div>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </section>
  );
}

interface PlanLineDraft {
  readonly key: number;
  readonly id: number | null;
  readonly variant: { id: number; label: string } | undefined;
  readonly text: string;
  readonly qty: string;
  readonly price: string;
  readonly vatRateId: number | undefined;
  readonly uomId: number | undefined;
  readonly validFrom: string;
  readonly validTo: string;
}
interface PlanDraft {
  readonly partner: { id: number; name: string } | undefined;
  readonly contractRef: string;
  readonly currencyCode: string;
  readonly frequency: number;
  readonly intervalCount: string;
  readonly billingDay: string;
  readonly billingMode: number;
  readonly startDate: string;
  readonly endDate: string;
  readonly indexation: number;
  readonly indexationPct: string;
  readonly indexationCurrency: string;
  readonly autoValidate: boolean;
  readonly paymentTermDays: string;
  readonly notes: string;
  readonly lines: readonly PlanLineDraft[];
}

let planLineKey = 1;
const emptyPlanLine = (): PlanLineDraft => ({
  key: planLineKey++,
  id: null,
  variant: undefined,
  text: '',
  qty: '1',
  price: '',
  vatRateId: undefined,
  uomId: undefined,
  validFrom: '',
  validTo: '',
});

function planDraft(detail: PlanDetail | undefined): PlanDraft {
  if (detail === undefined) {
    return {
      partner: undefined,
      contractRef: '',
      currencyCode: 'RON',
      frequency: Frequency.monthly,
      intervalCount: '1',
      billingDay: '1',
      billingMode: 1,
      startDate: todayIso(),
      endDate: '',
      indexation: 0,
      indexationPct: '',
      indexationCurrency: 'EUR',
      autoValidate: false,
      paymentTermDays: '',
      notes: '',
      lines: [emptyPlanLine()],
    };
  }
  const h = detail.header;
  return {
    partner: { id: h.partnerId, name: h.partnerName },
    contractRef: h.contractRef ?? '',
    currencyCode: h.currencyCode,
    frequency: h.frequency,
    intervalCount: String(h.intervalCount),
    billingDay: String(h.billingDay),
    billingMode: h.billingMode,
    startDate: h.startDate.slice(0, 10),
    endDate: h.endDate?.slice(0, 10) ?? '',
    indexation: h.indexation,
    indexationPct: h.indexationPct == null ? '' : numberText(h.indexationPct),
    indexationCurrency: h.indexationCurrency ?? 'EUR',
    autoValidate: h.autoValidate,
    paymentTermDays: h.paymentTermDays == null ? '' : String(h.paymentTermDays),
    notes: h.notes ?? '',
    lines: detail.lines.map((l) => ({
      key: planLineKey++,
      id: l.id,
      variant: l.itemVariantId == null ? undefined : { id: l.itemVariantId, label: `${l.variantCode ?? ''} · ${l.variantName ?? ''}` },
      text: l.lineText ?? '',
      qty: numberText(l.qty),
      price: numberText(l.unitPrice),
      vatRateId: l.vatRateId,
      uomId: l.uomId,
      validFrom: l.validFrom?.slice(0, 10) ?? '',
      validTo: l.validTo?.slice(0, 10) ?? '',
    })),
  };
}

const badPlanLine = (l: PlanLineDraft) => {
  const qty = parseNumber(l.qty);
  const price = parseNumber(l.price);
  return (
    (l.variant === undefined && (l.text.trim() === '' || l.uomId === undefined)) ||
    Number.isNaN(qty) ||
    qty <= 0 ||
    Number.isNaN(price) ||
    price < 0 ||
    l.vatRateId === undefined ||
    (l.validFrom !== '' && l.validTo !== '' && l.validTo < l.validFrom)
  );
};

/** Erorile planului: clientul, ziua de facturare 0–28 (0 = ultima zi), intervalul la „la N luni”, perioada in ordine, valuta indexarii dupa curs, liniile complete. */
export function planErrors(d: PlanDraft) {
  const day = Number(d.billingDay);
  const interval = Number(d.intervalCount);
  const pct = optionalNumber(d.indexationPct);
  const indexCurrency = d.indexationCurrency.trim().toUpperCase();
  return {
    partner: d.partner === undefined,
    billingDay: !Number.isInteger(day) || day < 0 || day > 28,
    interval: d.frequency === Frequency.everyN && (!Number.isInteger(interval) || interval < 1 || interval > 60),
    period: d.endDate !== '' && d.endDate < d.startDate,
    indexation: d.indexation === 1 && (pct === null || Number.isNaN(pct) || pct <= -100),
    indexationCurrency:
      d.indexation === 3 && (!/^[A-Z]{3}$/.test(indexCurrency) || indexCurrency === 'RON' || indexCurrency === d.currencyCode.trim().toUpperCase()),
    lines: d.lines.length === 0 || d.lines.some(badPlanLine),
  };
}

function toSavePlan(d: PlanDraft, id: number | null, rowVersion: string | null): SavePlan {
  const text = (v: string) => (v.trim() === '' ? null : v.trim());
  return {
    id,
    partnerId: d.partner?.id ?? 0,
    contractRef: text(d.contractRef),
    currencyCode: d.currencyCode.trim().toUpperCase(),
    frequency: d.frequency,
    intervalCount: d.frequency === Frequency.everyN ? Number(d.intervalCount) : 1,
    billingDay: Number(d.billingDay),
    billingMode: d.billingMode,
    startDate: d.startDate,
    endDate: d.endDate === '' ? null : d.endDate,
    indexation: d.indexation,
    indexationPct: decimalOrNull(d.indexation === 1 ? optionalNumber(d.indexationPct) : null),
    autoValidate: d.autoValidate,
    paymentTermDays: optionalNumber(d.paymentTermDays),
    paymentMethodId: null,
    costCenterId: null,
    projectId: null,
    notes: text(d.notes),
    lines: d.lines.map((l) => ({
      id: l.id,
      itemVariantId: l.variant?.id ?? null,
      lineText: text(l.text),
      uomId: l.variant === undefined ? (l.uomId ?? null) : null,
      qty: decimalOf(parseNumber(l.qty)),
      unitPrice: decimalOf(parseNumber(l.price)),
      vatRateId: l.vatRateId ?? 0,
      validFrom: l.validFrom === '' ? null : l.validFrom,
      validTo: l.validTo === '' ? null : l.validTo,
      costCenterId: null,
      projectId: null,
    })),
    rowVersion,
    indexationCurrency: d.indexation === 3 ? d.indexationCurrency.trim().toUpperCase() : null,
  };
}

/** Planul nou sau editat: clientul, contractul, frecventa, ziua si modul de facturare, perioada, indexarea si liniile (textul accepta {perioada}). */
export function BillingPlanFormPage() {
  const { id } = useParams();
  const planId = Number(id) || undefined;
  const plan = useBillingPlan(planId);
  if (planId !== undefined && plan.data === undefined) {
    return (
      <Page
        title={t('menu.salesBillingPlans')}
        crumbs={[
          <Link key="p" to="/vanzari/facturare-recurenta">
            {t('menu.salesBillingPlans')}
          </Link>,
        ]}
      >
        <Loading query={plan} />
      </Page>
    );
  }
  return <PlanForm key={plan.data?.header.rowVersion ?? 'new'} detail={plan.data} />;
}

function PlanForm({ detail }: { readonly detail: PlanDetail | undefined }) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const leave = useLeave();
  const lookups = useItemLookups();
  const [d, setD] = useState(() => planDraft(detail));
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const { markClean } = useDraftGuard(d);
  const errors = planErrors(d);
  const set = (patch: Partial<PlanDraft>) => setD({ ...d, ...patch });
  const setLine = (key: number, patch: Partial<PlanLineDraft>) => set({ lines: d.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) });
  const rates = (lookups.data?.vatRates ?? []).filter((r) => r.validTo == null);
  const units = (lookups.data?.units ?? []).filter((u) => u.isActive);
  const locked = detail !== undefined && detail.header.status !== PlanStatus.draft;
  const title = detail === undefined ? t('sales.bp.new') : t('sales.bp.edit', { number: detail.header.number ?? `#${detail.header.id}` });
  const amountDate = detail?.header.nextPeriodStart ?? d.startDate;
  const amountLines = d.lines
    .map((l) => ({ ...l, qtyValue: parseNumber(l.qty), priceValue: parseNumber(l.price) }))
    .filter((l) => l.qtyValue > 0 && l.priceValue > 0);
  const amount = usePlanAmount(
    amountDate === '' || amountLines.length === 0
      ? null
      : {
          onDate: amountDate,
          lines: amountLines.map((l) => ({
            qty: decimalOf(l.qtyValue),
            unitPrice: decimalOf(l.priceValue),
            validFrom: l.validFrom === '' ? null : l.validFrom,
            validTo: l.validTo === '' ? null : l.validTo,
          })),
        },
  );
  const save = () => {
    setShow(true);
    if (stopped(Object.values(errors).some(Boolean))) return;
    void run(
      () => invoicesApi.savePlan(toSavePlan(d, detail?.header.id ?? null, detail?.header.rowVersion ?? null)),
      t('common.saved'),
      (r) => {
        markClean();
        void navigate(`/vanzari/facturare-recurenta/${r.id}`);
      },
    );
  };
  return (
    <Page
      title={title}
      crumbs={[
        <Link key="p" to="/vanzari/facturare-recurenta">
          {t('menu.salesBillingPlans')}
        </Link>,
        title,
      ]}
    >
      <section className="card">
        <div className="form-grid">
          <label>
            {t('sales.doc.customer')} *
            {locked ? (
              <input className="cell-input" disabled value={d.partner?.name ?? ''} />
            ) : (
              <PartnerPicker
                value={d.partner}
                placeholder={t('sales.doc.customer')}
                onChange={(p) => set({ partner: p === undefined ? undefined : { id: p.id, name: p.name } })}
              />
            )}
            {show && errors.partner && (
              <span className="field-error" role="alert">
                {t('common.required')}
              </span>
            )}
          </label>
          <label>
            {t('sales.bp.contractRef')}
            <input className="cell-input" value={d.contractRef} maxLength={50} onChange={(e) => set({ contractRef: e.target.value })} />
          </label>
          <label>
            {t('sales.bp.currency')}
            <input className="cell-input" value={d.currencyCode} maxLength={3} disabled={locked} onChange={(e) => set({ currencyCode: e.target.value })} />
          </label>
          <label>
            {t('sales.bp.frequency')}
            <select className="cell-input" value={d.frequency} onChange={(e) => set({ frequency: Number(e.target.value) })}>
              {FREQUENCIES.map((f) => (
                <option key={f} value={f}>
                  {t(frequencyKey(f))}
                </option>
              ))}
            </select>
          </label>
          {d.frequency === Frequency.everyN && (
            <label>
              {t('sales.bp.intervalCount')} *
              <input className="cell-input num" inputMode="numeric" value={d.intervalCount} onChange={(e) => set({ intervalCount: e.target.value })} />
              {show && errors.interval && (
                <span className="field-error" role="alert">
                  {t('sales.cfg.invalidNumber')}
                </span>
              )}
            </label>
          )}
          <label>
            {t('sales.bp.billingMode')}
            <select className="cell-input" value={d.billingMode} onChange={(e) => set({ billingMode: Number(e.target.value) })}>
              {[1, 2].map((m) => (
                <option key={m} value={m}>
                  {t(`sales.bp.mode.${m}` as 'sales.bp.mode.1')}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('sales.bp.billingDay')} *
            <input className="cell-input num" inputMode="numeric" value={d.billingDay} onChange={(e) => set({ billingDay: e.target.value })} />
            {show && errors.billingDay && (
              <span className="field-error" role="alert">
                {t('sales.bp.err.billingDay')}
              </span>
            )}
          </label>
          <label>
            {t('sales.bp.startDate')}
            <DateInput value={d.startDate} required onChange={(v) => set({ startDate: v })} aria-label={t('sales.bp.startDate')} />
          </label>
          <label>
            {t('sales.bp.endDate')}
            <DateInput value={d.endDate} onChange={(v) => set({ endDate: v })} aria-label={t('sales.bp.endDate')} />
            {show && errors.period && (
              <span className="field-error" role="alert">
                {t('sales.bp.err.period')}
              </span>
            )}
          </label>
          <label>
            {t('sales.bp.indexation')}
            <select className="cell-input" value={d.indexation} onChange={(e) => set({ indexation: Number(e.target.value) })}>
              {[0, 1, 2, 3].map((m) => (
                <option key={m} value={m}>
                  {t(`sales.bp.index.${m}` as 'sales.bp.index.0')}
                </option>
              ))}
            </select>
          </label>
          {d.indexation === 1 && (
            <label>
              {t('sales.bp.indexationPct')} *
              <input className="cell-input num" inputMode="decimal" value={d.indexationPct} onChange={(e) => set({ indexationPct: e.target.value })} />
              {show && errors.indexation && (
                <span className="field-error" role="alert">
                  {t('sales.cfg.invalidNumber')}
                </span>
              )}
            </label>
          )}
          {d.indexation === 3 && (
            <label>
              {t('sales.bp.indexationCurrency')} *
              <input className="cell-input" value={d.indexationCurrency} maxLength={3} onChange={(e) => set({ indexationCurrency: e.target.value })} />
              {show && errors.indexationCurrency && (
                <span className="field-error" role="alert">
                  {t('sales.bp.err.indexationCurrency')}
                </span>
              )}
            </label>
          )}
          <label>
            {t('sales.terms.paymentTerm')}
            <input className="cell-input num" inputMode="numeric" value={d.paymentTermDays} onChange={(e) => set({ paymentTermDays: e.target.value })} />
          </label>
          <label className="check">
            <input type="checkbox" checked={d.autoValidate} onChange={(e) => set({ autoValidate: e.target.checked })} />
            {t('sales.bp.autoValidate')}
          </label>
        </div>
        <label className="stacked">
          {t('field.notes')}
          <textarea className="cell-input" rows={2} maxLength={500} value={d.notes} onChange={(e) => set({ notes: e.target.value })} />
        </label>
        <h2>
          {t('sales.doc.lines')} <span className="muted small">{t('sales.bp.periodAmountIs', { amount: moneyText(amount), currency: d.currencyCode })}</span>
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.bp.lineText')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              <th scope="col">{t('sales.bp.uom')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.price')}
              </th>
              <th scope="col">{t('sales.inv.col.vatRate')}</th>
              <th scope="col">{t('sales.bp.validFrom')}</th>
              <th scope="col">{t('sales.bp.validTo')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {d.lines.map((l) => (
              <tr key={l.key} className={show && badPlanLine(l) ? 'invalid' : ''}>
                <td>
                  <VariantPicker value={l.variant} onChange={(v) => setLine(l.key, { variant: v === undefined ? undefined : { id: v.id, label: v.label } })} />
                </td>
                <td>
                  <input
                    className="cell-input"
                    value={l.text}
                    maxLength={300}
                    placeholder={t('sales.bp.lineTextHint')}
                    aria-label={t('sales.bp.lineText')}
                    onChange={(e) => setLine(l.key, { text: e.target.value })}
                  />
                </td>
                <td>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.qty}
                    aria-label={t('sales.doc.col.qty')}
                    onChange={(e) => setLine(l.key, { qty: e.target.value })}
                  />
                </td>
                <td>
                  {l.variant === undefined ? (
                    <select
                      className="cell-input"
                      value={l.uomId ?? ''}
                      aria-label={t('sales.bp.uom')}
                      onChange={(e) => setLine(l.key, { uomId: e.target.value === '' ? undefined : Number(e.target.value) })}
                    >
                      <option value="">—</option>
                      {units.map((u) => (
                        <option key={u.id} value={u.id}>
                          {u.code}
                        </option>
                      ))}
                    </select>
                  ) : (
                    <span className="muted small">{t('sales.bp.uomFromItem')}</span>
                  )}
                </td>
                <td>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.price}
                    aria-label={t('sales.doc.col.price')}
                    onChange={(e) => setLine(l.key, { price: e.target.value })}
                  />
                </td>
                <td>
                  <select
                    className="cell-input"
                    value={l.vatRateId ?? ''}
                    aria-label={t('sales.inv.col.vatRate')}
                    onChange={(e) => setLine(l.key, { vatRateId: e.target.value === '' ? undefined : Number(e.target.value) })}
                  >
                    <option value="">—</option>
                    {rates.map((r) => (
                      <option key={r.id} value={r.id}>{`${r.code} · ${r.name}`}</option>
                    ))}
                  </select>
                </td>
                <td>
                  <DateInput value={l.validFrom} onChange={(v) => setLine(l.key, { validFrom: v })} aria-label={t('sales.bp.validFrom')} />
                </td>
                <td>
                  <DateInput value={l.validTo} onChange={(v) => setLine(l.key, { validTo: v })} aria-label={t('sales.bp.validTo')} />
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
        <button type="button" className="btn" onClick={() => set({ lines: [...d.lines, emptyPlanLine()] })}>
          {t('sales.doc.addLine')}
        </button>
        {show && errors.lines && (
          <p className="field-error" role="alert">
            {t('sales.bp.err.lines')}
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            onClick={() => leave(detail === undefined ? '/vanzari/facturare-recurenta' : `/vanzari/facturare-recurenta/${detail.header.id}`)}
          >
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      </section>
    </Page>
  );
}

type PlanAction = 'suspend' | 'index';

/** Indexarea manuala a planului: procentul si data de la care se aplica. */
function IndexForm({
  busy,
  onSave,
  onCancel,
}: {
  readonly busy: boolean;
  readonly onSave: (pct: number, from: string) => void;
  readonly onCancel: () => void;
}) {
  const [pct, setPct] = useState('');
  const [from, setFrom] = useState(todayIso());
  useDraftGuard([pct, from], ACTION_FORM);
  const pctValue = parseNumber(pct);
  return (
    <div className="banner info">
      <div className="form-grid">
        <label>
          {t('sales.bp.indexationPct')} *<input className="cell-input num" inputMode="decimal" value={pct} onChange={(e) => setPct(e.target.value)} />
        </label>
        <label>
          {t('sales.bp.effectiveFrom')}
          <DateInput value={from} required onChange={setFrom} aria-label={t('sales.bp.effectiveFrom')} />
        </label>
      </div>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || Number.isNaN(pctValue) || pctValue === 0 || from === ''}
          onClick={() => onSave(pctValue, from)}
        >
          {t('sales.bp.index')}
        </button>
      </div>
    </div>
  );
}

/** Fisa planului: calendarul (urmatoarea perioada si factura), liniile, indexarile, facturile emise; activarea, suspendarea, indexarea, inchiderea. */
export function BillingPlanPage() {
  const { id } = useParams();
  const planId = Number(id) || undefined;
  const plan = useBillingPlan(planId);
  const leave = useLeave();
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('Sales.BillingPlan.Manage') ?? false;
  const { version, tracked } = useDocumentVersion(plan.data?.header.rowVersion ?? '');
  const { busy, error, run } = useRunner(plan.data?.header.rowVersion);
  const { form: action, open: openForm, close: done } = useActionForm<PlanAction>();
  /** Acțiunile pe planul salvat: formularul început se închide, cu acordul utilizatorului (UI-18). */
  const actOnSaved = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      done();
      work();
    }, 'form');
  const crumbs = [
    <Link key="p" to="/vanzari/facturare-recurenta">
      {t('menu.salesBillingPlans')}
    </Link>,
  ];
  if (plan.data === undefined)
    return (
      <Page title={t('menu.salesBillingPlans')} crumbs={crumbs}>
        <Loading query={plan} />
      </Page>
    );
  const { header: h, lines, indexations, invoices } = plan.data;
  const label = h.number ?? `#${h.id}`;
  const s = h.status;
  return (
    <Page
      title={t('sales.bp.heading', { number: label })}
      crumbs={[...crumbs, label]}
      sub={
        <>
          {h.partnerName} <span className={PLAN_PILL[s] ?? 'pill'}>{t(planStatusKey(s))}</span> <span className="pill">{t(frequencyKey(h.frequency))}</span>
        </>
      }
      actions={
        canManage && s !== PlanStatus.closed ? (
          <Link className="btn" to={`/vanzari/facturare-recurenta/${h.id}/editeaza`}>
            {t('sales.doc.edit')}
          </Link>
        ) : undefined
      }
    >
      <section className="card">
        <dl className="facts">
          <dt>{t('sales.bp.contractRef')}</dt>
          <dd>{h.contractRef ?? '—'}</dd>
          <dt>{t('sales.bp.period')}</dt>
          <dd>
            {dateText(h.startDate)} – {h.endDate == null ? t('sales.bp.open') : dateText(h.endDate)}
          </dd>
          <dt>{t('sales.bp.billingMode')}</dt>
          <dd>
            {t(`sales.bp.mode.${h.billingMode}` as 'sales.bp.mode.1')} · {t('sales.bp.billingDay')} {h.billingDay === 0 ? t('sales.bp.lastDay') : h.billingDay}
          </dd>
          <dt>{t('sales.bp.nextBilling')}</dt>
          <dd>
            {dateText(h.nextBillingDate) || '—'}
            {h.nextPeriodStart != null && ` (${t('sales.bp.from')} ${dateText(h.nextPeriodStart)})`}
          </dd>
          <dt>{t('sales.bp.lastBilled')}</dt>
          <dd>{dateText(h.lastBilledPeriodEnd) || '—'}</dd>
          <dt>{t('sales.bp.indexation')}</dt>
          <dd>
            {t(`sales.bp.index.${h.indexation}` as 'sales.bp.index.0')}
            {h.indexationPct != null && ` · ${numberText(h.indexationPct)}%`}
            {h.indexationCurrency != null && ` · ${h.indexationCurrency}`}
            {h.indexationBaseRate != null && ` (${t('sales.bp.baseRate', { rate: numberText(h.indexationBaseRate) })})`}
            {h.nextIndexationDate != null && ` · ${dateText(h.nextIndexationDate)}`}
          </dd>
          <dt>{t('sales.bp.autoValidate')}</dt>
          <dd>{h.autoValidate ? t('common.yes') : t('common.no')}</dd>
          {h.suspendReason != null && (
            <>
              <dt>{t('sales.bp.suspendReason')}</dt>
              <dd>{h.suspendReason}</dd>
            </>
          )}
        </dl>
        <ErrorBanner message={error} />
        {canManage && (
          <div className="actions">
            {(s === PlanStatus.draft || s === PlanStatus.suspended) && (
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() =>
                  actOnSaved(
                    () =>
                      void run(
                        tracked(() => invoicesApi.planAction('activate', h.id, version)),
                        t('sales.bp.activated'),
                      ),
                  )
                }
              >
                {t('sales.bp.activate')}
              </button>
            )}
            {s === PlanStatus.active && (
              <button type="button" className="btn" disabled={busy} onClick={() => openForm('suspend')}>
                {t('sales.bp.suspend')}
              </button>
            )}
            {s !== PlanStatus.closed && (
              <button type="button" className="btn" disabled={busy} onClick={() => openForm('index')}>
                {t('sales.bp.index')}
              </button>
            )}
            {(s === PlanStatus.active || s === PlanStatus.suspended) && (
              <button
                type="button"
                className="btn danger"
                disabled={busy}
                onClick={() =>
                  actOnSaved(
                    () =>
                      void run(
                        tracked(() => invoicesApi.planAction('close', h.id, version)),
                        t('sales.bp.closed'),
                      ),
                  )
                }
              >
                {t('sales.bp.close')}
              </button>
            )}
            {s === PlanStatus.draft && (
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() =>
                  actOnSaved(
                    () =>
                      void run(
                        () => invoicesApi.deletePlan(h.id, version),
                        t('sales.doc.deleted'),
                        () => leave('/vanzari/facturare-recurenta'),
                      ),
                  )
                }
              >
                {t('sales.doc.delete')}
              </button>
            )}
          </div>
        )}
        {action === 'suspend' && (
          <TextForm
            label={t('sales.bp.suspendReason')}
            action={t('sales.bp.suspend')}
            required
            busy={busy}
            onCancel={done}
            onSubmit={(reason) =>
              void run(
                tracked(() => invoicesApi.suspendPlan(h.id, reason, version)),
                t('sales.bp.suspended'),
                done,
              )
            }
          />
        )}
        {action === 'index' && (
          <IndexForm
            key={h.id}
            busy={busy}
            onCancel={done}
            onSave={(pct, from) =>
              void run(
                tracked(() => invoicesApi.indexPlan(h.id, pct, from, version)),
                t('sales.bp.indexed'),
                done,
              )
            }
          />
        )}
      </section>
      <section className="card">
        <h2>
          {t('sales.doc.lines')}{' '}
          <span className="muted small">{t('sales.bp.periodAmountIs', { amount: moneyText(plan.data.periodAmount), currency: h.currencyCode })}</span>
        </h2>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('sales.doc.col.item')}</th>
              <th scope="col">{t('sales.bp.lineText')}</th>
              <th scope="col" className="num">
                {t('sales.doc.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('sales.doc.col.price')}
              </th>
              <th scope="col">{t('sales.bp.valid')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNo}</td>
                <td>{l.variantCode == null ? '—' : `${l.variantCode} · ${l.variantName ?? ''}`}</td>
                <td>{l.lineText ?? '—'}</td>
                <td className="num">
                  {numberText(l.qty)} {l.uomCode}
                </td>
                <td className="num">{moneyText(l.unitPrice)}</td>
                <td>{l.validFrom == null && l.validTo == null ? '—' : `${dateText(l.validFrom) || '…'} – ${dateText(l.validTo) || '…'}`}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <div className="cols2">
        <section className="card">
          <h2>{t('sales.bp.invoices')}</h2>
          {invoices.length === 0 ? (
            <p className="muted">{t('sales.bp.noInvoices')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('sales.inv.col.invoice')}</th>
                  <th scope="col">{t('sales.bp.period')}</th>
                  <th scope="col">{t('sales.doc.col.status')}</th>
                  <th scope="col" className="num">
                    {t('sales.doc.total')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {invoices.map((x) => (
                  <tr key={x.invoiceId}>
                    <td>
                      <Link to={`/vanzari/facturi/${x.invoiceId}`}>{invoiceLabel(x.number, x.invoiceId)}</Link>
                      <div className="muted small">{dateText(x.docDate)}</div>
                    </td>
                    <td>
                      {dateText(x.periodFrom)} – {dateText(x.periodTo)}
                    </td>
                    <td>
                      <span className={INVOICE_PILL[x.status] ?? 'pill'}>{t(invoiceStatusKey(x.status))}</span>
                    </td>
                    <td className="num">{moneyText(x.totalAmount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card">
          <h2>{t('sales.bp.indexations')}</h2>
          {indexations.length === 0 ? (
            <p className="muted">{t('sales.bp.noIndexations')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('sales.bp.effectiveFrom')}</th>
                  <th scope="col">{t('sales.bp.source')}</th>
                  <th scope="col" className="num">
                    %
                  </th>
                  <th scope="col" className="num">
                    {t('sales.bp.before')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.bp.after')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {indexations.map((x) => (
                  <tr key={`${x.effectiveFrom}|${x.createdAt}`}>
                    <td>{dateText(x.effectiveFrom)}</td>
                    <td>
                      {t(`sales.bp.source.${x.source}` as 'sales.bp.source.1')}
                      {x.reference != null && <div className="muted small">{x.reference}</div>}
                    </td>
                    <td className="num">{numberText(x.pct)}</td>
                    <td className="num">{moneyText(x.amountBefore)}</td>
                    <td className="num">{moneyText(x.amountAfter)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      </div>
    </Page>
  );
}
