import { useState, type SyntheticEvent } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { Controller, useForm, useWatch, type FieldValues, type UseFormSetError } from 'react-hook-form';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { ErrorBanner, SelectField, type Option } from '../components/Field';
import { applyServerErrors } from '../components/forms';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges, type ChangeScope } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useServerAction } from '../components/useServerAction';
import { useDebounced } from '../components/useDebounced';
import { settleList, useListPage } from '../components/useListPage';
import { sumAmounts } from '../format/money';
import { t, type TextKey } from '../i18n';
import { PAGE_SIZE } from '../partners/partnerApi';
import { isoToRo } from '../partners/partnerModel';
import { Pager } from '../partners/PartnersPage';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { moneyText } from './ordersApi';
import { fileToBase64, qtyText } from './pricesApi';
import { problemText } from './purchasingApi';
import { invoiceKeys } from './invoicesApi';
import { receiptKeys } from './receiptsApi';
import {
  COST_COMPONENTS,
  DEFAULT_COMPONENT,
  emptyImportCosts,
  emptyLandedCost,
  importCostsSchema,
  landedCostSchema,
  type ImportCostsForm as ImportCostsValues,
  type LandedCostForm as LandedCostValues,
} from './costForms';
import { CostInvoiceField, CostLinesPicker, DeclarationField, ReceiptsPicker, toggled, useTakenCostLines } from './CostPickers';
import { CustomsEditForm, InvoiceTradeForm } from './ImportForms';
import {
  BASIS_LABEL,
  CHANGE_LABEL,
  COMPONENT_LABEL,
  CUSTOMS_STATUS_LABEL,
  CUSTOMS_STATUS_PILL,
  CustomsStatus,
  DECISION_LABEL,
  REVIEW_REASON_LABEL,
  SHIPMENT_STATUS_LABEL,
  VAT_MODE_LABEL,
  batchSummary,
  cnText,
  dutyGap,
  importApi,
  importKeys,
  useCnCodes,
  useCnHistory,
  useCnReview,
  useCustomsDeclaration,
  useCustomsDeclarations,
  useImportShipments,
  useInvoiceTrade,
  useNomenclatureBatch,
  useReceiptCosts,
  useTradeNomenclatures,
  type CustomsDetail,
  type InvoiceTrade,
} from './importApi';
import { typedNumber } from '../format/typedNumber';

/** O scriere din ecranele importului: recitește datele importului, facturile și nomenclatoarele din Nucleu, cu drumul documentelor. */
const useImportAction = () => useServerAction(importKeys.all, invoiceKeys.all, ['core']);

/**
 * Trimiterea unui formular de costuri. Erorile serverului ajung pe câmpurile lui, iar restul în banner. Refuzul poate veni de la o linie de
 * cost repartizată între timp de altcineva (53655): liniile facturii alese se recitesc, ca linia să apară marcată. Costurile schimbă și
 * NIR-ul, deci fișa lui se recitește; altfel salvarea liniilor ar pleca de la versiunea dinaintea lor.
 */
function useCostAction<T extends FieldValues>(setFieldError: UseFormSetError<T>, fields: readonly string[]) {
  const queryClient = useQueryClient();
  const { error, setError, busy, run } = useServerAction(importKeys.all, invoiceKeys.all, receiptKeys.all, ['core']);
  const send = <R,>(work: () => Promise<R>, done: TextKey, onDone: (result: R) => void) =>
    run(
      async () => {
        try {
          return await work();
        } catch (e) {
          setError(applyServerErrors(e, setFieldError, fields));
          void queryClient.invalidateQueries({ queryKey: importKeys.costLinesAll });
          return false;
        }
      },
      done,
      onDone,
    );
  return { error, busy, send };
}

/** a6-01: registrul DVI, pe pagini, citit de pe server, cu căutare după număr, MRN sau furnizor. */
export function CustomsDeclarationsPage() {
  const [search, setSearch] = useState('');
  const debounced = useDebounced(search);
  const paging = useListPage(debounced);
  const list = useCustomsDeclarations(debounced, paging.page);
  const empty = settleList(list, paging, PAGE_SIZE);
  const rows = list.data?.rows ?? [];
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.customs')}
      </div>
      <div className="head">
        <h1>{t('menu.customs')}</h1>
      </div>
      <section className="card">
        <div className="toolbar-row">
          <input
            className="cell-input search"
            type="search"
            value={search}
            maxLength={100}
            placeholder={t('purch.customs.search')}
            aria-label={t('purch.customs.search')}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        {list.data === undefined && !list.isError && (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
        <table className="simple" aria-busy={list.isFetching}>
          <thead>
            <tr>
              <th scope="col">{t('purch.customs.number')}</th>
              <th scope="col">MRN</th>
              <th scope="col">{t('purch.customs.date')}</th>
              <th scope="col">{t('purch.customs.partner')}</th>
              <th scope="col" className="num">
                {t('purch.customs.value')}
              </th>
              <th scope="col" className="num">
                {t('purch.customs.duty')}
              </th>
              <th scope="col" className="num">
                {t('purch.customs.vat')}
              </th>
              <th scope="col">{t('purch.customs.vatMode')}</th>
              <th scope="col">{t('purch.customs.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/dvi/${r.id}`}>{r.number ?? t('purch.customs.draft')}</Link>
                </td>
                <td className="mono">{r.mrn}</td>
                <td>{isoToRo(r.declarationDate)}</td>
                <td>{r.partnerName}</td>
                <td className="num">{moneyText(r.customsValueRon)}</td>
                <td className="num">{moneyText(r.dutyRon)}</td>
                <td className="num">{moneyText(r.vatRon)}</td>
                <td>{t(VAT_MODE_LABEL[r.vatPaymentMode] ?? 'purch.customs.vatMode.1')}</td>
                <td>
                  <span className={CUSTOMS_STATUS_PILL[r.status] ?? 'pill'}>{t(CUSTOMS_STATUS_LABEL[r.status] ?? 'purch.customs.status.1')}</span>
                </td>
              </tr>
            ))}
            {empty && (
              <tr>
                <td colSpan={9} className="muted">
                  {t(debounced.trim() === '' ? 'purch.customs.empty' : 'purch.customs.none')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
        {list.data !== undefined && list.data.total > 0 && <Pager page={paging.page} total={list.data.total} onPage={paging.setPage} />}
      </section>
    </div>
  );
}

/** a6-01: fișa DVI-ului, cu taxa din DVI lângă cea propusă, validarea, stornarea și drumul documentului. */
export function CustomsDeclarationPage() {
  const { id } = useParams();
  const declarationId = Number(id);
  const detail = useCustomsDeclaration(Number.isInteger(declarationId) && declarationId > 0 ? declarationId : undefined);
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
  return <CustomsBody key={detail.data.header.id} detail={detail.data} />;
}

function CustomsBody({ detail }: { readonly detail: CustomsDetail }) {
  const { header: h, lines } = detail;
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, setError, busy, run } = useImportAction();
  const [warnings, setWarnings] = useState<readonly string[]>([]);
  const [isEditOpen, setEditing] = useState(false);
  const canEdit = h.status === CustomsStatus.draft && permissions.includes('Purch.Customs.Edit');
  // DVI-ul validat sau stornat între timp de altcineva nu se mai editează: rămân la vedere liniile lui.
  const editing = isEditOpen && canEdit;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/dvi">{t('menu.customs')}</Link> › {h.number ?? h.mrn}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.customs.heading', { number: h.number ?? t('purch.customs.draft') })}</h1>
          <div className="sub2">
            {h.partnerName} · MRN <span className="mono">{h.mrn}</span>{' '}
            <span className={CUSTOMS_STATUS_PILL[h.status] ?? 'pill'}>{t(CUSTOMS_STATUS_LABEL[h.status] ?? 'purch.customs.status.1')}</span>
          </div>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {warnings.length > 0 && (
        <div className="banner warn" role="status">
          {warnings.map((w) => (
            <div key={w}>{w}</div>
          ))}
        </div>
      )}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.customs.value')}</span>
            <span className="kpi-value">{moneyText(h.customsValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.customs.duty')}</span>
            <span className="kpi-value">{moneyText(h.dutyRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.customs.vatBase')}</span>
            <span className="kpi-value">{moneyText(h.vatBaseRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.customs.vat')}</span>
            <span className="kpi-value">{moneyText(h.vatRon)}</span>
          </div>
        </div>
        <p className="muted small">
          {t('purch.customs.meta', {
            date: isoToRo(h.declarationDate),
            rate: h.customsExchangeRate,
            currency: h.customsCurrencyCode,
            dispatch: h.dispatchCountryCode ?? '—',
            origin: h.originCountryCode ?? '—',
            regime: h.customsRegime,
          })}
          {' · '}
          {t(VAT_MODE_LABEL[h.vatPaymentMode] ?? 'purch.customs.vatMode.1')}
        </p>
        <div className="actions">
          {canEdit && !editing && (
            <button type="button" className="btn" onClick={() => setEditing(true)}>
              {t('purch.imp.customsEdit')}
            </button>
          )}
          {h.status === CustomsStatus.draft && permissions.includes('Purch.Customs.Validate') && !editing && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => importApi.validateCustoms(h.id),
                  'purch.customs.validated',
                  (r) => setWarnings(r.warnings),
                )
              }
            >
              {t('purch.customs.act.validate')}
            </button>
          )}
          {h.status === CustomsStatus.validated && permissions.includes('Purch.Customs.Reverse') && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() =>
                void run(
                  () => importApi.reverseCustoms(h.id),
                  'purch.customs.reversed',
                  // Avertismentele erau ale validării: pe declarația stornată nu mai spun nimic.
                  () => setWarnings([]),
                )
              }
            >
              {t('purch.customs.act.reverse')}
            </button>
          )}
        </div>
      </section>
      {/* Refuzul validării rămâne la vedere cât se corectează liniile de care vorbește. */}
      {editing && <CustomsEditForm detail={detail} onSaved={() => setError(undefined)} onClose={() => setEditing(false)} />}
      {!editing && (
        <section className="card">
          <h2>{t('purch.customs.lines')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th>#</th>
                <th>{t('purch.customs.cn')}</th>
                <th>{t('purch.customs.origin')}</th>
                <th>{t('purch.customs.preference')}</th>
                <th className="num">{t('purch.customs.mass')}</th>
                <th className="num">{t('purch.customs.value')}</th>
                <th className="num">{t('purch.customs.proposed')}</th>
                <th className="num">{t('purch.customs.duty')}</th>
                <th className="num">{t('purch.customs.vatBase')}</th>
                <th className="num">{t('purch.customs.vat')}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => {
                const gap = dutyGap(l);
                return (
                  <tr key={l.id}>
                    <td>{l.itemNo}</td>
                    <td className="mono">{cnText(l.ncCode)}</td>
                    <td>{l.originCountryCode ?? '—'}</td>
                    <td>{l.preferenceCode}</td>
                    <td className="num">{qtyText(l.netMassKg)}</td>
                    <td className="num">{moneyText(l.customsValueRon)}</td>
                    <td className="num">
                      {l.proposedDutyRon === null || l.proposedDutyRon === undefined
                        ? '—'
                        : `${moneyText(l.proposedDutyRon)} (${String(l.proposedDutyRatePct ?? 0)}%)`}
                    </td>
                    <td className="num">
                      {moneyText(sumAmounts([l.dutyRon, l.additionalDutyRon]))}
                      {gap !== null && (
                        <span className="pill warn" title={t('purch.customs.gap')}>
                          {' '}
                          Δ {moneyText(gap)}
                        </span>
                      )}
                    </td>
                    <td className="num">{moneyText(l.vatBaseRon)}</td>
                    <td className="num">{moneyText(l.vatRon)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </section>
      )}
      <section className="card">
        <DocumentTrailPanel document={{ module: 'purch', documentType: 'Purchasing.ImportCustomsDeclaration', documentId: h.id }} />
      </section>
    </div>
  );
}

/** a6-04 / a6-07: datele de comerț exterior ale facturii, VIES, taxarea inversă păstrată și DVI-ul generat din factura de import. */
export function InvoiceTradePanel({ invoiceId, draft, validatedImport }: { invoiceId: number; draft: boolean; validatedImport: boolean }) {
  const trade = useInvoiceTrade(invoiceId);
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, busy, run } = useImportAction();
  const [reason, setReason] = useState('');
  const [isEditOpen, setEditing] = useState(false);
  // Citirea eșuată vine ca `null` (importApi): datele citite înainte rămân pe ecran, cu formularul început pe ele, iar eroarea se arată deasupra.
  const [known, setKnown] = useState<InvoiceTrade | undefined>();
  if (trade.data !== undefined && trade.data !== null && trade.data !== known) setKnown(trade.data);
  const data = trade.data ?? (known?.invoiceId === invoiceId ? known : undefined);
  const failed = (trade.data === null || trade.isLoadingError) && <LoadError message={t('app.loadError')} onRetry={() => void trade.refetch()} />;
  if (data === undefined) return failed === false ? null : <section className="card">{failed}</section>;
  const vies = data.viesCheck;
  const canEdit = draft && permissions.includes('Purch.Invoice.Edit');
  // Factura ieșită între timp din ciornă nu mai primește date de comerț exterior: formularul se închide.
  const editing = isEditOpen && canEdit;
  return (
    <section className="card" aria-label={t('purch.trade.title')}>
      <h2>{t('purch.trade.title')}</h2>
      {failed}
      {error !== undefined && <ErrorBanner message={error} />}
      {editing && <InvoiceTradeForm invoiceId={invoiceId} trade={data} onClose={() => setEditing(false)} />}
      {!editing && (
        <>
          <p className="small">
            {t('purch.trade.meta', {
              incoterm: data.incoterm ?? '—',
              place: data.incotermPlace ?? '',
              transport: data.transportModeCode ?? '—',
              nature: data.transactionNatureCode ?? '—',
              dispatch: data.dispatchCountryCode ?? '—',
            })}
            {data.containerOrVehicleNo !== null && data.containerOrVehicleNo !== undefined && (
              <> · {t('purch.trade.container', { value: data.containerOrVehicleNo })}</>
            )}
            {data.vatExigibilityDate !== null && data.vatExigibilityDate !== undefined && (
              <> · {t('purch.trade.exigibility', { date: isoToRo(data.vatExigibilityDate) })}</>
            )}
          </p>
          {data.partnerIsEu && (
            <p className="small">
              {vies === null || vies === undefined
                ? t('purch.trade.vies.none')
                : t(vies.isValid === true ? 'purch.trade.vies.valid' : vies.isValid === false ? 'purch.trade.vies.invalid' : 'purch.trade.vies.unknown', {
                    number: `${vies.countryCode}${vies.vatNumber}`,
                    date: isoToRo(vies.requestDate),
                  })}
              {data.reverseChargeReason !== null && data.reverseChargeReason !== undefined && (
                <> · {t('purch.trade.kept', { reason: data.reverseChargeReason })}</>
              )}
            </p>
          )}
          <table className="simple compact">
            <thead>
              <tr>
                <th>#</th>
                <th>{t('purch.trade.vatType')}</th>
                <th>{t('purch.customs.cn')}</th>
                <th>{t('purch.customs.origin')}</th>
                <th className="num">{t('purch.customs.mass')}</th>
              </tr>
            </thead>
            <tbody>
              {data.lines.map((l) => (
                <tr key={l.lineId}>
                  <td>{l.lineNumber}</td>
                  <td>{l.vatOperationType}</td>
                  <td className="mono">{cnText(l.cnCode)}</td>
                  <td>{l.originCountryCode ?? '—'}</td>
                  <td className="num">{l.netMassKg === null || l.netMassKg === undefined ? '—' : qtyText(l.netMassKg)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      <div className="actions">
        {canEdit && !editing && (
          <button type="button" className="btn" onClick={() => setEditing(true)}>
            {t('purch.imp.edit')}
          </button>
        )}
        {draft && data.partnerIsEu && (
          <button type="button" className="btn" disabled={busy} onClick={() => void run(() => importApi.checkVies(invoiceId), 'purch.trade.vies.checked')}>
            {t('purch.trade.vies.check')}
          </button>
        )}
        {draft && vies?.isValid === false && permissions.includes('Purch.Invoice.EditVat') && (
          <>
            <input
              aria-label={t('purch.trade.keepReason')}
              placeholder={t('purch.trade.keepReason')}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
            />
            <button
              type="button"
              className="btn"
              disabled={busy || reason.trim() === ''}
              onClick={() =>
                void run(
                  () => importApi.keepReverseCharge(invoiceId, reason),
                  'purch.trade.keptDone',
                  () => setReason(''),
                )
              }
            >
              {t('purch.trade.keep')}
            </button>
          </>
        )}
      </div>
      {validatedImport && permissions.includes('Purch.Customs.Edit') && <GenerateCustomsForm invoiceId={invoiceId} busy={busy} run={run} />}
    </section>
  );
}

/** a6-01: datele de pe DVI cerute la generarea lui din factura de import validată; rămân cât factura e validată. */
function GenerateCustomsForm({
  invoiceId,
  busy,
  run,
}: {
  readonly invoiceId: number;
  readonly busy: boolean;
  readonly run: ReturnType<typeof useImportAction>['run'];
}) {
  const navigate = useNavigate();
  const [mrn, setMrn] = useState('');
  const [date, setDate] = useState('');
  const [rate, setRate] = useState('');
  const [mode, setMode] = useState(2);
  const guard = useDraftGuard([mrn, date, rate, mode], 'card:customs');
  const generate = async () => {
    let declarationId = 0;
    const done = await run(
      () => importApi.generateCustoms(invoiceId, mrn, date, typedNumber(rate), mode),
      'purch.customs.generated',
      (saved) => {
        declarationId = saved.id;
        guard.markClean();
      },
    );
    if (done) void navigate(`/achizitii/dvi/${declarationId}`);
  };
  return (
    <div className="actions">
      <input aria-label="MRN" placeholder="MRN" value={mrn} maxLength={18} onChange={(e) => setMrn(e.target.value.toUpperCase())} />
      <input aria-label={t('purch.customs.date')} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
      <input
        inputMode="decimal"
        aria-label={t('purch.customs.rate')}
        placeholder={t('purch.customs.rate')}
        value={rate}
        onChange={(e) => setRate(e.target.value)}
      />
      <select aria-label={t('purch.customs.vatMode')} value={mode} onChange={(e) => setMode(Number(e.target.value))}>
        <option value={1}>{t('purch.customs.vatMode.1')}</option>
        <option value={2}>{t('purch.customs.vatMode.2')}</option>
      </select>
      <button
        type="button"
        className="btn primary"
        disabled={busy || mrn.length !== 18 || date === '' || !(typedNumber(rate) > 0)}
        onClick={() => void generate()}
      >
        {t('purch.customs.act.generate')}
      </button>
    </div>
  );
}

const IMPORT_COSTS_FIELDS = ['declarationId', 'costLines'] as const;

/** a6-02: alegerea DVI-ului și a liniilor de cost, aplicate pe ciorna NIR-ului. */
function ImportCostsForm({ receiptId, scope }: { receiptId: number; scope: ChangeScope }) {
  const form = useForm<ImportCostsValues>({ resolver: zodResolver(importCostsSchema), defaultValues: emptyImportCosts });
  const { error, busy, send: apply } = useCostAction(form.setError, IMPORT_COSTS_FIELDS);
  const { control, trigger, formState } = form;
  const { isSubmitted } = formState;
  const invoiceId = useWatch({ control, name: 'invoiceId' });
  // Liniile facturii afișate repartizate între timp pe alt document ies din alegere, la afișare și la trimitere.
  const taken = useTakenCostLines(invoiceId, receiptId);
  const declarationId = useWatch({ control, name: 'declarationId' });
  const costLines = useWatch({ control, name: 'costLines' });
  // Factura numai arată liniile din care se alege, deci alegerea ei singură nu e o modificare; ordinea bifării nu contează.
  const guard = useDraftGuard(
    [
      declarationId,
      costLines
        .filter((x) => !taken.has(x.invoiceLineId))
        .map((x) => `${x.invoiceLineId}:${x.component}`)
        .sort(),
    ],
    scope,
  );
  // Alegerile rămân pe formular după aplicare: ele sunt costurile NIR-ului și se pot completa.
  const send = form.handleSubmit((values) =>
    apply(() => importApi.applyImportCosts(receiptId, values.declarationId, values.costLines), 'purch.cost.applied', guard.markClean),
  );
  const submit = (e: SyntheticEvent) => {
    const chosen = form.getValues('costLines');
    if (chosen.some((x) => taken.has(x.invoiceLineId))) {
      form.setValue(
        'costLines',
        chosen.filter((x) => !taken.has(x.invoiceLineId)),
      );
    }
    return send(e);
  };
  return (
    <form noValidate onSubmit={(e) => void submit(e)}>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="form-grid cost-sources">
        <DeclarationField
          control={form.control}
          name="declarationId"
          onPicked={() => {
            // „Alege DVI-ul sau o linie” ține de ambele câmpuri: alegerea DVI-ului o stinge pe loc, după o încercare de trimitere.
            if (isSubmitted) void trigger('costLines');
          }}
        />
        <CostInvoiceField control={form.control} name="invoiceId" />
      </div>
      <Controller
        control={form.control}
        name="costLines"
        render={({ field, fieldState }) => {
          // Linia aleasă și componenta ei rămân și la schimbarea facturii (costurile pot veni din mai multe facturi).
          const chosen = field.value.filter((x) => !taken.has(x.invoiceLineId));
          const setPick = (lineId: number, component: number | undefined) =>
            field.onChange(
              component === undefined
                ? chosen.filter((x) => x.invoiceLineId !== lineId)
                : chosen.some((x) => x.invoiceLineId === lineId)
                  ? chosen.map((x) => (x.invoiceLineId === lineId ? { ...x, component } : x))
                  : [...chosen, { invoiceLineId: lineId, component }],
            );
          const componentOf = (lineId: number) => chosen.find((x) => x.invoiceLineId === lineId)?.component;
          return (
            <>
              <CostLinesPicker
                invoiceId={invoiceId}
                receiptId={receiptId}
                picked={chosen.map((x) => x.invoiceLineId)}
                onToggle={(lineId) => setPick(lineId, componentOf(lineId) === undefined ? DEFAULT_COMPONENT : undefined)}
                error={fieldState.error?.message}
                extra={(line) => (
                  <select
                    className="cell-input"
                    aria-label={t('purch.cost.componentOf', { line: line.lineNumber })}
                    value={componentOf(line.id) ?? DEFAULT_COMPONENT}
                    onChange={(e) => setPick(line.id, Number(e.target.value))}
                  >
                    {COST_COMPONENTS.map((c) => (
                      <option key={c} value={c}>
                        {t(COMPONENT_LABEL[c] ?? 'purch.cost.component.9')}
                      </option>
                    ))}
                  </select>
                )}
              />
              {chosen.length > 0 && <p className="muted">{t('purch.cost.pick.count', { count: chosen.length })}</p>}
            </>
          );
        }}
      />
      <div className="actions">
        <button type="submit" className="btn" disabled={busy}>
          {t('purch.cost.apply')}
        </button>
      </div>
    </form>
  );
}

/** a6-02: structura costului NIR-ului (componentele pe linii) și aplicarea costurilor de import pe ciornă. */
export function ReceiptCostsPanel({ receiptId, draft, scope = 'form' }: { receiptId: number; draft: boolean; scope?: ChangeScope }) {
  const costs = useReceiptCosts(receiptId);
  const permissions = useCurrentUser().data?.permissions ?? [];
  const rows = costs.data ?? [];
  const byComponent = new Map<number, string>();
  for (const r of rows) byComponent.set(r.component, sumAmounts([byComponent.get(r.component), r.amountRon]));
  if (rows.length === 0 && !costs.isLoadingError && !(draft && permissions.includes('Purch.Receipt.Edit'))) return null;
  return (
    <section className="card" aria-label={t('purch.cost.title')}>
      <h2>{t('purch.cost.title')}</h2>
      {costs.isLoadingError && <LoadError message={problemText(costs.error)} onRetry={() => void costs.refetch()} />}
      {rows.length > 0 && (
        <table className="simple compact">
          <thead>
            <tr>
              <th>{t('purch.cost.component')}</th>
              <th className="num">{t('purch.cost.amount')}</th>
            </tr>
          </thead>
          <tbody>
            {[...byComponent.entries()]
              .sort((a, b) => a[0] - b[0])
              .map(([component, amount]) => (
                <tr key={component}>
                  <td>{t(COMPONENT_LABEL[component] ?? 'purch.cost.component.9')}</td>
                  <td className="num">{moneyText(amount)}</td>
                </tr>
              ))}
            <tr className="total">
              <td>{t('purch.cost.total')}</td>
              <td className="num">{moneyText(sumAmounts(rows.map((r) => r.amountRon)))}</td>
            </tr>
          </tbody>
        </table>
      )}
      {draft && permissions.includes('Purch.Receipt.Edit') && <ImportCostsForm receiptId={receiptId} scope={scope} />}
    </section>
  );
}

const COMPONENT_OPTIONS: readonly Option[] = COST_COMPONENTS.map((c) => ({ value: String(c), text: t(COMPONENT_LABEL[c] ?? 'purch.cost.component.9') }));
const BASIS_OPTIONS: readonly Option[] = [1, 2, 3, 4].map((b) => ({ value: String(b), text: t(BASIS_LABEL[b] ?? 'purch.cost.basis.1') }));
const LANDED_COST_FIELDS = ['invoiceId', 'invoiceLineIds', 'receiptIds', 'component', 'basis'] as const;

/** a6-03: repartizarea unei facturi de cost pe NIR-uri validate (CA-NIR). */
export function LandedCostPage() {
  const navigate = useNavigate();
  const form = useForm<LandedCostValues>({ resolver: zodResolver(landedCostSchema), defaultValues: emptyLandedCost });
  const { error, busy, send: allocate } = useCostAction(form.setError, LANDED_COST_FIELDS);
  const guard = useUnsavedChanges(form.formState.isDirty);
  const { control, setValue } = form;
  const invoiceId = useWatch({ control, name: 'invoiceId' });
  const [result, setResult] = useState<Awaited<ReturnType<typeof importApi.allocate>> | undefined>();
  // Liniile repartizate între timp pe alt document ies din alegere, la afișare și la trimitere.
  const taken = useTakenCostLines(invoiceId);
  const send = form.handleSubmit((values) =>
    allocate(
      () => importApi.allocate(values.invoiceId ?? 0, values.invoiceLineIds, values.receiptIds, values.component ?? DEFAULT_COMPONENT, values.basis),
      'purch.cost.allocated',
      (saved) => {
        setResult(saved);
        // Liniile repartizate nu se mai pot repartiza o dată: formularul pornește de la capăt.
        form.reset(emptyLandedCost);
        guard.markClean();
      },
    ),
  );
  const submit = (e: SyntheticEvent) => {
    const chosen = form.getValues('invoiceLineIds');
    if (chosen.some((id) => taken.has(id))) {
      setValue(
        'invoiceLineIds',
        chosen.filter((id) => !taken.has(id)),
      );
    }
    return send(e);
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.landedCosts.purch')}
      </div>
      <div className="head">
        <h1>{t('menu.landedCosts.purch')}</h1>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <form noValidate onSubmit={(e) => void submit(e)}>
          <div className="form-grid cost-sources">
            {/* Liniile sunt ale facturii alese: la altă factură se aleg din nou. */}
            <CostInvoiceField control={control} name="invoiceId" onPicked={() => setValue('invoiceLineIds', [])} />
            <SelectField control={control} name="component" label={t('purch.cost.component')} options={COMPONENT_OPTIONS} numeric />
            <SelectField
              control={control}
              name="basis"
              label={t('purch.cost.basis')}
              options={BASIS_OPTIONS}
              allowEmpty={t('purch.cost.basis.proposed')}
              numeric
            />
          </div>
          <Controller
            control={control}
            name="invoiceLineIds"
            render={({ field, fieldState }) => (
              <CostLinesPicker
                invoiceId={invoiceId}
                picked={field.value}
                onToggle={(lineId) =>
                  field.onChange(
                    toggled(
                      field.value.filter((id) => !taken.has(id)),
                      lineId,
                    ),
                  )
                }
                error={fieldState.error?.message}
              />
            )}
          />
          <Controller
            control={control}
            name="receiptIds"
            render={({ field, fieldState }) => (
              <ReceiptsPicker
                picked={field.value}
                onToggle={(receiptId) => field.onChange(toggled(field.value, receiptId))}
                error={fieldState.error?.message}
              />
            )}
          />
          <div className="actions">
            <button type="submit" className="btn primary" disabled={busy}>
              {t('purch.cost.allocate')}
            </button>
          </div>
        </form>
      </section>
      {result !== undefined && (
        <section className="card">
          <h2>{t('purch.cost.result', { basis: t(BASIS_LABEL[result.basis] ?? 'purch.cost.basis.1'), amount: moneyText(result.amountRon) })}</h2>
          <table className="simple compact">
            <thead>
              <tr>
                <th>{t('purch.cost.receipt')}</th>
                <th className="num">{t('purch.cost.basisValue')}</th>
                <th className="num">{t('purch.cost.amount')}</th>
              </tr>
            </thead>
            <tbody>
              {result.targets.map((x) => (
                <tr key={x.receiptLineId}>
                  <td>
                    <button type="button" className="link" onClick={() => void navigate(`/achizitii/receptii/${x.receiptId}`)}>
                      #{x.receiptId}
                    </button>
                  </td>
                  <td className="num">{qtyText(x.basisValue)}</td>
                  <td className="num">{moneyText(x.amountRon)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </div>
  );
}

/** a6-05: importurile deschise, cu etapa, ETA și documentele dosarului. */
export function ImportShipmentsPage() {
  const [openOnly, setOpenOnly] = useState(true);
  const list = useImportShipments(openOnly);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.importShipments')}
      </div>
      <div className="head">
        <h1>{t('menu.importShipments')}</h1>
        <label className="check">
          <input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> {t('purch.shipment.openOnly')}
        </label>
        <Link className="btn primary" to="/achizitii/importuri/nou">
          {t('purch.imp.shipmentNewAct')}
        </Link>
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.shipment.number')}</th>
              <th>{t('purch.customs.partner')}</th>
              <th>Incoterm</th>
              <th>{t('purch.shipment.container')}</th>
              <th>ETA</th>
              <th>{t('purch.shipment.status')}</th>
              <th>{t('purch.shipment.documents')}</th>
              <th>{t('purch.shipment.expected')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((s) => (
              <tr key={s.id}>
                <td>
                  <Link to={`/achizitii/importuri/${String(s.id)}`}>{s.number}</Link>
                </td>
                <td>{s.partnerName}</td>
                <td>
                  {s.incoterm ?? '—'} {s.incotermPlace ?? ''}
                </td>
                <td className="mono">{s.containerOrVehicleNo ?? '—'}</td>
                <td>{s.eta === null || s.eta === undefined ? '—' : isoToRo(s.eta)}</td>
                <td>
                  <span className="pill info">{t(SHIPMENT_STATUS_LABEL[s.status] ?? 'purch.shipment.status.1')}</span>
                </td>
                <td>{s.documents.map((d) => d.number ?? `#${d.documentId}`).join(', ')}</td>
                <td>
                  {s.expectedCosts
                    .filter((c) => c.invoiceId === null || c.invoiceId === undefined)
                    .map((c) => c.description)
                    .join(', ')}
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={8} className="muted">
                  {t('purch.shipment.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a6-06: nomenclatorul NC8 (căutare și ramuri) și „Coduri NC8 de revizuit”. */
export function CnCodesPage() {
  const [query, setQuery] = useState('');
  const [parent, setParent] = useState('');
  const codes = useCnCodes(query.trim(), parent);
  const review = useCnReview();
  const [historyKey, setHistoryKey] = useState('');
  const history = useCnHistory(historyKey);
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.config')} › {t('menu.cnCodes')}
      </div>
      <div className="head">
        <h1>{t('menu.cnCodes')}</h1>
      </div>
      <section className="card">
        <div className="actions">
          <input
            aria-label={t('nomen.cn.search')}
            placeholder={t('nomen.cn.search')}
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setParent('');
            }}
          />
          {parent !== '' && (
            <button type="button" className="btn" onClick={() => setParent('')}>
              {t('nomen.cn.root')}
            </button>
          )}
        </div>
        {codes.isError && <LoadError message={problemText(codes.error)} onRetry={() => void codes.refetch()} />}
        <table className="simple compact">
          <thead>
            <tr>
              <th scope="col">{t('nomen.cn.code')}</th>
              <th scope="col">{t('nomen.cn.name')}</th>
              <th scope="col">{t('nomen.cn.su')}</th>
            </tr>
          </thead>
          <tbody>
            {(codes.data ?? []).map((c) => (
              <tr key={c.key}>
                <td className="mono">
                  {c.hasChildren ? (
                    <button
                      type="button"
                      className="link"
                      onClick={() => {
                        setQuery('');
                        setParent(c.key);
                      }}
                    >
                      {c.code === null || c.code === undefined ? '—' : cnText(c.code)}
                    </button>
                  ) : (
                    <button type="button" className="link" aria-label={t('nomen.cn.historyOf', { code: cnText(c.code) })} onClick={() => setHistoryKey(c.key)}>
                      {cnText(c.code)}
                    </button>
                  )}
                </td>
                <td style={{ paddingLeft: `${(c.dashLevel ?? 0) * 12}px` }}>{c.nameRo}</td>
                <td>{c.supplementaryUom ?? ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {historyKey !== '' && (
        <section className="card">
          <h2>{t('nomen.cn.history')}</h2>
          {history.isError && <LoadError message={problemText(history.error)} onRetry={() => void history.refetch()} />}
          <table className="simple compact">
            <thead>
              <tr>
                <th scope="col">{t('nomen.cn.validFrom')}</th>
                <th scope="col">{t('nomen.cn.validTo')}</th>
                <th scope="col">{t('nomen.cn.code')}</th>
                <th scope="col">{t('nomen.cn.name')}</th>
                <th scope="col">{t('nomen.cn.su')}</th>
                <th scope="col">{t('nomen.cn.version')}</th>
              </tr>
            </thead>
            <tbody>
              {(history.data ?? []).map((v) => (
                <tr key={v.validFrom}>
                  <td>{isoToRo(v.validFrom)}</td>
                  <td>{v.validTo === null || v.validTo === undefined ? t('nomen.cn.current') : isoToRo(v.validTo)}</td>
                  <td className="mono">{cnText(v.code)}</td>
                  <td>{v.nameRo}</td>
                  <td>{v.supplementaryUom ?? ''}</td>
                  <td>{v.sourceVersion}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
      <section className="card">
        <h2>{t('nomen.cn.review')}</h2>
        {review.isError && <LoadError message={problemText(review.error)} onRetry={() => void review.refetch()} />}
        <table className="simple compact">
          <thead>
            <tr>
              <th scope="col">{t('nomen.cn.item')}</th>
              <th scope="col">{t('nomen.cn.code')}</th>
              <th scope="col">{t('nomen.cn.reason')}</th>
              <th scope="col">{t('nomen.cn.proposed')}</th>
            </tr>
          </thead>
          <tbody>
            {(review.data ?? []).map((r) => (
              <tr key={`${r.itemId}-${r.variantId ?? 0}`}>
                <td>
                  <Link to="/nomenclatoare/articole">
                    {r.itemCode}
                    {r.variantCode === null || r.variantCode === undefined ? '' : ` / ${r.variantCode}`}
                  </Link>{' '}
                  {r.name}
                </td>
                <td className="mono">{cnText(r.cnCode)}</td>
                <td>{t(REVIEW_REASON_LABEL[r.reason] ?? 'nomen.cn.review.1')}</td>
                <td>{r.proposedCodes ?? ''}</td>
              </tr>
            ))}
            {review.data?.length === 0 && (
              <tr>
                <td colSpan={4} className="muted">
                  {t('nomen.cn.reviewEmpty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a6-08: importul nomenclatoarelor INS — sursa, analiza cu propuneri, deciziile și aplicarea. */
export function NomenclatureImportPage() {
  const { error, setError, busy, run } = useImportAction();
  const [year, setYear] = useState(new Date().getFullYear());
  const [selected, setSelected] = useState<string[]>(['CN', 'DT', 'TN', 'TM']);
  const [batchId, setBatchId] = useState<number | undefined>();
  // Fișierul ales pleacă pe loc; anul și nomenclatoarele, alese înaintea lui, sunt ale aceleiași analize.
  const guard = useDraftGuard([year, new Set(selected)]);
  const batch = useNomenclatureBatch(batchId);
  const lines = batch.data?.lines ?? [];
  const toggle = (code: string) => setSelected((s) => (s.includes(code) ? s.filter((x) => x !== code) : [...s, code]));
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.config')} › {t('menu.insImport')}
      </div>
      <div className="head">
        <h1>{t('menu.insImport')}</h1>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="actions">
          <label>
            {t('nomen.ins.year')} <input type="number" value={year} onChange={(e) => setYear(Number(e.target.value))} />
          </label>
          {['CN', 'DT', 'TN', 'TM'].map((code) => (
            <label key={code} className="check">
              <input type="checkbox" checked={selected.includes(code)} onChange={() => toggle(code)} />{' '}
              {t(`nomen.ins.nomenclature.${code}` as 'nomen.ins.nomenclature.CN')}
            </label>
          ))}
          <input
            type="file"
            accept=".xls,.xml"
            aria-label={t('nomen.ins.file')}
            disabled={busy || selected.length === 0}
            onChange={(e) => {
              const file = e.target.files?.[0];
              // Altfel același fișier, corectat și ales din nou după un refuz, nu mai pornește analiza.
              e.target.value = '';
              if (file !== undefined) {
                void run(
                  async () => {
                    let content: string;
                    try {
                      content = await fileToBase64(file);
                    } catch {
                      setError(t('purch.import.unreadable'));
                      return false;
                    }
                    return importApi.analyzeNomenclatures(year, file.name, content, selected);
                  },
                  'nomen.ins.analyzed',
                  (b) => {
                    guard.markClean();
                    setBatchId(b.id);
                  },
                );
              }
            }}
          />
        </div>
      </section>
      {batch.isError && <LoadError message={problemText(batch.error)} onRetry={() => void batch.refetch()} />}
      {batch.data !== undefined && (
        <section className="card">
          <h2>{t('nomen.ins.batch', { file: batch.data.fileName, year: String(batch.data.year) })}</h2>
          <table className="simple compact">
            <thead>
              <tr>
                <th>{t('nomen.ins.nomenclature')}</th>
                <th>{t('nomen.ins.change')}</th>
                <th className="num">{t('nomen.ins.count')}</th>
                <th className="num">NC8</th>
                <th className="num">{t('nomen.ins.decided')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {batchSummary(lines).map((g) => (
                <tr key={`${g.nomenclature}-${g.changeKind}`}>
                  <td>{t(`nomen.ins.nomenclature.${g.nomenclature}` as 'nomen.ins.nomenclature.CN')}</td>
                  <td>{t(CHANGE_LABEL[g.changeKind] ?? 'nomen.ins.change.1')}</td>
                  <td className="num">{g.total}</td>
                  <td className="num">{g.nc8}</td>
                  <td className="num">{g.decided}</td>
                  <td>
                    {batch.data.status === 1 && (
                      <button
                        type="button"
                        className="btn"
                        disabled={busy}
                        onClick={() =>
                          void run(
                            () => importApi.decideNomenclature(batch.data.id, null, g.nomenclature, g.changeKind, 1, null, null, false),
                            'nomen.ins.acceptedAll',
                          )
                        }
                      >
                        {t('nomen.ins.acceptAll')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <table className="simple compact">
            <thead>
              <tr>
                <th>{t('nomen.cn.code')}</th>
                <th>{t('nomen.ins.change')}</th>
                <th>{t('nomen.ins.old')}</th>
                <th>{t('nomen.ins.new')}</th>
                <th>{t('nomen.ins.replacements')}</th>
                <th className="num">{t('nomen.ins.usage')}</th>
                <th>{t('nomen.ins.decision')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {lines
                .filter((l) => l.nomenclature !== 'CN' || l.kind === 5 || l.changeKind !== 1)
                .slice(0, 500)
                .map((l) => (
                  <tr key={l.id}>
                    <td className="mono">{l.code === null || l.code === undefined ? l.key : cnText(l.code)}</td>
                    <td>{t(CHANGE_LABEL[l.changeKind] ?? 'nomen.ins.change.1')}</td>
                    <td>{l.oldNameRo ?? ''}</td>
                    <td>{l.newNameRo ?? ''}</td>
                    <td>
                      {l.replacements ?? ''}
                      {l.replacementCode !== null && l.replacementCode !== undefined && ` → ${l.replacementCode}`}
                    </td>
                    <td className="num">{l.usageCount}</td>
                    <td>{t(DECISION_LABEL[l.decision] ?? 'nomen.ins.decision.0')}</td>
                    <td>
                      {batch.data.status === 1 && l.decision !== 2 && (
                        <button
                          type="button"
                          className="btn"
                          disabled={busy}
                          onClick={() =>
                            void run(
                              () => importApi.decideNomenclature(batch.data.id, l.id, null, null, 2, t('nomen.ins.rejectReason'), null, false),
                              'nomen.ins.rejected',
                            )
                          }
                        >
                          {t('nomen.ins.reject')}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
            </tbody>
          </table>
          {batch.data.status === 1 && (
            <div className="actions">
              <button
                type="button"
                className="btn primary"
                disabled={busy}
                onClick={() => {
                  if (window.confirm(t('nomen.ins.applyConfirm'))) {
                    void run(() => importApi.applyNomenclatures(batch.data.id), 'nomen.ins.applied');
                  }
                }}
              >
                {t('nomen.ins.apply')}
              </button>
            </div>
          )}
        </section>
      )}
    </div>
  );
}

/** a6-09: nomenclatoarele de comerț exterior — termenii de livrare cu marcajele ERP-ului, natura tranzacției, modurile de transport. */
export function TradeNomenclaturesPage() {
  const data = useTradeNomenclatures();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const { error, busy, run } = useImportAction();
  const canEdit = permissions.includes('Core.CnNomenclature.Manage');
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.config')} › {t('menu.tradeNomenclatures')}
      </div>
      <div className="head">
        <h1>{t('menu.tradeNomenclatures')}</h1>
        <Link className="btn" to="/configurare/nomenclatoare/import-ins">
          {t('menu.insImport')}
        </Link>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {data.isError && <LoadError message={problemText(data.error)} onRetry={() => void data.refetch()} />}
      {data.isLoading && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      <section className="card">
        <h2>{t('nomen.trade.deliveryTerms')}</h2>
        <table className="simple compact">
          <thead>
            <tr>
              <th scope="col">{t('nomen.cn.code')}</th>
              <th scope="col">{t('nomen.cn.name')}</th>
              <th scope="col">{t('nomen.trade.carriage')}</th>
              <th scope="col">{t('nomen.trade.insurance')}</th>
            </tr>
          </thead>
          <tbody>
            {(data.data?.deliveryTerms ?? []).map((d) => (
              <tr key={d.code}>
                <td className="mono">{d.code}</td>
                <td>{d.nameRo}</td>
                <td>
                  <input
                    type="checkbox"
                    aria-label={t('nomen.trade.carriage')}
                    checked={d.mainCarriagePaidBySeller}
                    disabled={!canEdit || busy}
                    onChange={(e) =>
                      void run(
                        () => importApi.saveDeliveryTermFlags(d.code, e.target.checked, e.target.checked && d.insurancePaidBySeller),
                        'nomen.trade.saved',
                      )
                    }
                  />
                </td>
                <td>
                  <input
                    type="checkbox"
                    aria-label={t('nomen.trade.insurance')}
                    checked={d.insurancePaidBySeller}
                    disabled={!canEdit || busy || !d.mainCarriagePaidBySeller}
                    onChange={(e) => void run(() => importApi.saveDeliveryTermFlags(d.code, d.mainCarriagePaidBySeller, e.target.checked), 'nomen.trade.saved')}
                  />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('nomen.trade.natures')}</h2>
        <table className="simple compact">
          <tbody>
            {(data.data?.transactionNatures ?? []).map((n) => (
              <tr key={n.code}>
                <td className="mono">{n.code}</td>
                <td style={{ paddingLeft: n.parentCode === null || n.parentCode === undefined ? 0 : 16 }}>{n.nameRo}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('nomen.trade.transport')}</h2>
        <table className="simple compact">
          <tbody>
            {(data.data?.transportModes ?? []).map((m) => (
              <tr key={m.code}>
                <td className="mono">{m.code}</td>
                <td>{m.nameRo}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}
