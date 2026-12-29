import { decimalOf } from '../format/money';
import { useMemo, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { unsavedChanges, type DiscardScope } from '../components/UnsavedChanges';
import { ACTION_FORM, useActionForm } from '../components/useActionForm';
import { useDocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { useKeptTabs } from '../components/useKeptTabs';
import { useLeave } from '../components/useLeave';
import { useConflictError } from '../components/useConflictError';
import { useErrorStop } from '../components/useErrorStop';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { useWarehouses } from '../inventory/inventoryApi';
import { isoToRo } from '../partners/partnerModel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { ReceiptCostsPanel } from './ImportPages';
import { importKeys } from './importApi';
import { trailKeys } from './trailApi';
import { transactionApi } from '../transactions/transactionsApi';
import { RETURN_STATUS_LABEL, RETURN_STATUS_PILL, returnApi, returnKeys, returnLabel, returnPicks, useReturns } from './returnsApi';
import { dateTimeText } from './OrderPage';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { invalidOptional, parseDecimal, problemText } from './purchasingApi';
import {
  DECISION_LABEL,
  DISCREPANCY_LABEL,
  Decision,
  ROLE_LABEL,
  ReceiptStatus,
  Role,
  STATUS_LABEL,
  STATUS_PILL,
  canPrint,
  hasDifference,
  isCounting,
  isEditable,
  acceptedOf,
  amountLine,
  useReceiptAmounts,
  qtyPatch,
  receiptApi,
  receiptKeys,
  receiptLabel,
  useReceipt,
  useReceiptCommittee,
  useReceiptReport,
  useReceiptRetail,
  type ReceiptRetailView,
  type DiscrepancyInput,
  type ReceiptDiscrepancy,
  type ReceiptDetail,
  type ReceiptLine,
  type ReceiptReportMember,
  type ReceiptTrackingInput,
  type SaveReceipt,
} from './receiptsApi';
import { LoadError } from '../components/LoadError';
import { ambiguousNumberMessage } from '../format/typedNumber';

type Tab = 'lines' | 'discrepancies' | 'report' | 'trail';
/** Taburile cu formulare raman montate dupa prima deschidere; liniile isi au schita in fisa, nu in tab. */
const FORM_TABS: readonly Tab[] = ['discrepancies', 'report'];
/** Raza formularelor de langa linii: deciziile, procesul-verbal si costurile de import. Liniile au raza `page`, fiindca validarea le salveaza. */
const RECEIPT_FORMS: DiscardScope = 'card:receipt';

/** Identificatorul NIR-ului din adresa (/achizitii/receptii/:id); numai numar intreg pozitiv. */
export function useReceiptId(): number | undefined {
  const { id } = useParams();
  const value = Number(id);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

/** Citeste NIR-ul din adresa si il da functiei de randare; aceeasi incarcare pentru fisa si pentru tipar. */
export function ReceiptScreen({ children }: { readonly children: (receipt: ReceiptDetail) => ReactNode }) {
  const id = useReceiptId();
  const receipt = useReceipt(id);
  if (id === undefined)
    return (
      <div className="page">
        <p className="muted">{t('purch.receipt.notFound')}</p>
      </div>
    );
  if (receipt.data === undefined)
    return (
      <div className="page">
        {receipt.isError ? (
          <LoadError message={problemText(receipt.error)} onRetry={() => void receipt.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  return <>{children(receipt.data)}</>;
}

/**
 * Fisa NIR-ului (02.04, A4 3.2–3.4, 4.2–4.6; machetele a4-02 NIR cu loturi, a4-03 receptie oarba, a4-04 diferente si PV): liniile cu cele patru cantitati si randurile de
 * urmarire (lot, termen, serie), diferentele cu decizia, comisia si procesul-verbal, drumul documentului si actiunile starii curente. In numarare (receptie oarba)
 * serverul nu trimite cantitatile de pe document, deci coloanele lipsesc.
 */
export function ReceiptPage() {
  return <ReceiptScreen>{(receipt) => <ReceiptBody key={receipt.header.id} receipt={receipt} />}</ReceiptScreen>;
}

interface TrackingDraft {
  readonly key: string;
  readonly seq: number | null;
  readonly qty: string;
  readonly lot: string;
  readonly production: string;
  readonly expiry: string;
  readonly serial: string;
  readonly gs1: string | null;
}
interface LineDraft {
  readonly counted: string;
  readonly refused: string;
  readonly price: string;
  readonly reason: string;
  readonly closeRest: boolean;
  readonly tracking: readonly TrackingDraft[];
}

let nextKey = 1;
const newKey = () => `n${nextKey++}`;
const nz = (text: string) => (text.trim() === '' ? null : text.trim());

function draftOfLine(receipt: ReceiptDetail, line: ReceiptLine): LineDraft {
  return {
    counted: line.countedQty.replace('.', ','),
    refused: line.refusedQty.replace('.', ','),
    price: line.unitPrice.replace('.', ','),
    reason: line.overToleranceReason ?? '',
    closeRest: line.closeSourceRemainder,
    tracking: receipt.tracking
      .filter((x) => x.lineId === line.id)
      .map((x) => ({
        key: `s${x.seq}`,
        seq: x.seq,
        qty: x.qty.replace('.', ','),
        lot: x.lotCode ?? '',
        production: x.productionDate ?? '',
        expiry: x.expiryDate ?? '',
        serial: x.serialNo ?? '',
        gs1: x.gs1Raw,
      })),
  };
}

type LineDrafts = Readonly<Record<number, LineDraft>>;
const draftsOf = (receipt: ReceiptDetail): LineDrafts => Object.fromEntries(receipt.lines.map((l) => [l.id, draftOfLine(receipt, l)]));

/** Textul dintr-un camp al liniei care nu se poate citi: opreste salvarea, altfel cantitatea ar pleca zero, iar pretul ar ramane cel vechi. */
const unreadableOf = (d: LineDraft) => [d.counted, d.refused, d.price, ...d.tracking.map((x) => x.qty)].find(invalidOptional);

/** Ce se trimite la salvare: cantitatile si urmarirea, cu pretul doar cand utilizatorul il poate modifica (altfel ramane cel al sursei). */
export function toSaveReceipt(receipt: ReceiptDetail, drafts: LineDrafts, canEditPrice: boolean, rowVersion: string): SaveReceipt {
  const h = receipt.header;
  return {
    id: h.id,
    transactionTypeId: h.transactionTypeId,
    partnerId: h.partnerId,
    depotId: h.depotId,
    warehouseId: h.warehouseId,
    receiptDate: h.receiptDate,
    currencyCode: h.currencyCode,
    docKind: h.supplierDocKind,
    supplierDocNo: h.supplierDocNo,
    supplierDocDate: h.supplierDocDate,
    notes: h.notes,
    rowVersion,
    lines: receipt.lines.map((l) => {
      const d = drafts[l.id] ?? draftOfLine(receipt, l);
      const counted = parseDecimal(d.counted);
      const refused = parseDecimal(d.refused);
      const price = parseDecimal(d.price);
      // Rândul nou primește un număr nefolosit: numărul după poziție l-ar repeta pe al unui rând păstrat, dacă altul s-a șters înaintea lui.
      let lastSeq = Math.max(0, ...d.tracking.map((x) => x.seq ?? 0));
      const tracking: ReceiptTrackingInput[] = d.tracking.map((x) => ({
        seq: x.seq ?? ++lastSeq,
        qty: decimalOf(Number.isNaN(parseDecimal(x.qty)) ? 0 : parseDecimal(x.qty)),
        lotCode: nz(x.lot),
        productionDate: nz(x.production),
        expiryDate: nz(x.expiry),
        serialNo: nz(x.serial),
        gs1Raw: x.gs1,
      }));
      return {
        id: l.id,
        itemVariantId: l.itemVariantId,
        uomId: l.uomId,
        countedQty: decimalOf(Number.isNaN(counted) ? 0 : counted),
        refusedQty: decimalOf(Number.isNaN(refused) ? 0 : refused),
        unitPrice: canEditPrice && !Number.isNaN(price) ? decimalOf(price) : null,
        discountPct: null,
        vatRateId: l.vatRateId,
        costCenterId: l.costCenterId,
        projectId: l.projectId,
        closeSourceRemainder: d.closeRest,
        overToleranceReason: nz(d.reason),
        notes: l.notes,
        tracking: tracking.length === 0 ? null : tracking,
      };
    }),
  };
}

function ReceiptBody({ receipt }: { readonly receipt: ReceiptDetail }) {
  const h = receipt.header;
  const leave = useLeave();
  const queryClient = useQueryClient();
  const user = useCurrentUser();
  const warehouses = useWarehouses('');
  const returns = useReturns(h.status === ReceiptStatus.validated ? h.id : -1);
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const editable = isEditable(h) && can('Purch.Receipt.Edit');
  const counting = isCounting(h);
  const retail = useReceiptRetail(counting ? undefined : h.id);
  const { version, tracked } = useDocumentVersion(h.rowVersion);
  const { busy, error, setError, run } = useServerAction(receiptKeys.all, returnKeys.all, importKeys.all, trailKeys.all);
  // Eroarea si confirmarea adaosului negativ tin de NIR-ul de pe ecran atunci: la alta versiune dispar.
  const [errorOn, setErrorOn] = useState(version);
  const [markupConfirmedOn, setMarkupConfirmedOn] = useState<string | undefined>();
  const confirmMarkup = markupConfirmedOn === version;
  const [tab, setTab] = useState<Tab>('lines');
  const isTabOpen = useKeptTabs(tab, FORM_TABS);
  const [round, setRound] = useState(0);
  const { form: action, open, close } = useActionForm<'reverse' | 'return'>();
  const [recount, setRecount] = useState<ReadonlySet<number>>(new Set());
  const readDrafts = useMemo(() => draftsOf(receipt), [receipt]);
  const lines = useMergedDraft(readDrafts, h.rowVersion, 'page', editable);
  const dirty = lines.isDirty;
  const draftOf = (l: ReceiptLine) => lines.draft[l.id] ?? draftOfLine(receipt, l);
  const setDraft = (l: ReceiptLine, patch: Partial<LineDraft>) => lines.set({ [l.id]: { ...draftOf(l), ...patch } });
  const warehouse = warehouses.data?.warehouses.find((w) => w.id === h.warehouseId);
  const hidePrices = receipt.lines.length > 0 && counting && receipt.lines.every((l) => Number(l.unitPrice) === 0);

  const act: typeof run = (work, done, onDone) => {
    setErrorOn(version);
    return run(work, done, onDone);
  };
  const fail = (text: string) => {
    setErrorOn(version);
    setError(text);
  };
  const save = tracked(async () => {
    const saved = await receiptApi.save(toSaveReceipt(receipt, lines.draft, can('Purch.Receipt.EditPrice'), lines.version ?? h.rowVersion));
    lines.saved(lines.draft, saved.rowVersion);
    return saved;
  });
  const stopped = useErrorStop();
  const isStopped = () => {
    for (const l of receipt.lines) {
      const text = unreadableOf(draftOf(l));
      if (text === undefined) continue;
      // Liniile nu sunt in pagina cat e deschis alt tab, deci mesajul spune si linia.
      setTab('lines');
      fail(t('purch.receipt.unreadable', { line: l.lineNumber, problem: ambiguousNumberMessage(text) ?? t('validation.number') }));
      return stopped(true);
    }
    return false;
  };
  /** Liniile scrise si actiunea de dupa ele, intr-o singura scriere. Daca numai actiunea e refuzata, liniile sunt deja salvate: NIR-ul se reciteste, cu diferentele recalculate. */
  const saveThen =
    <T,>(next: () => Promise<T>) =>
    async (): Promise<T | false> => {
      if (!dirty) return next();
      if (isStopped()) return false;
      const saved = await save();
      try {
        return await next();
      } catch (e) {
        await queryClient.invalidateQueries({ queryKey: receiptKeys.all });
        const read = queryClient.getQueryData<ReceiptDetail>(receiptKeys.detail(h.id))?.header.rowVersion;
        setErrorOn(read === undefined || read === h.rowVersion ? saved.rowVersion : read);
        throw e;
      }
    };
  /** Actiunile dupa care formularele de langa linii nu se mai pot salva: se pierd numai cu acordul utilizatorului (UI-18). */
  const leaveForms = (work: () => void, scope?: DiscardScope) =>
    unsavedChanges.whenDiscarded(() => {
      setRound((n) => n + 1);
      work();
    }, scope);

  const diffLines = receipt.lines.filter((l) => hasDifference(l));
  const returnable = receipt.lines.filter((l) => Number(l.acceptedQty) > 0 && !l.isReversed);
  const canRecount = !counting && h.isBlind && !h.recountUsed && h.status === ReceiptStatus.draft && diffLines.length > 0;
  const toRecount = editable && canRecount ? diffLines.filter((l) => recount.has(l.id)).map((l) => l.id) : [];
  const recountGuard = useDraftGuard(toRecount, 'card:recount');
  const isActive = h.status === ReceiptStatus.validated && !h.isReversal;
  const canReverse = isActive && can('Purch.Receipt.Reverse');
  const canReturn = isActive && can('Purch.Return.Edit');

  const validate = () => {
    setRecount(new Set());
    void act(saveThen(tracked(() => receiptApi.validate(h.id, confirmMarkup))), 'purch.receipt.validated');
  };
  const requestRecount = () =>
    void act(saveThen(tracked(() => receiptApi.recount(h.id, toRecount))), 'purch.receipt.recountRequested', () => {
      recountGuard.markClean();
      setRecount(new Set());
    });
  const cancel = async () => {
    lines.reset();
    setRecount(new Set());
    if (await act(() => receiptApi.cancel(h.id), 'purch.receipt.cancelled')) leave('/achizitii/receptii');
  };
  /** Deciziile se iau pe liniile salvate si le schimba cantitatea refuzata: liniile scrise se pierd numai cu acordul utilizatorului (UI-18). */
  const decide = (work: () => void) => {
    if (!dirty) {
      work();
      return;
    }
    unsavedChanges.whenDiscarded(() => {
      lines.reset();
      work();
    });
  };

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/receptii">{t('menu.receipts.purch')}</Link> › {receiptLabel(h.number, h.id)}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.receipt.heading', { number: receiptLabel(h.number, h.id) })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={STATUS_PILL[h.status] ?? 'pill'}>{t(STATUS_LABEL[h.status] ?? 'purch.receipt.status.1')}</span>
            {h.isReversal && (
              <>
                {' '}
                <span className="pill off">{t('purch.receipt.isReversal')}</span>
              </>
            )}
            {receipt.lines.length > 0 && receipt.lines.every((l) => !l.isStockable) && (
              <>
                {' '}
                <span className="pill info">{t('purch.receipt.serviceConfirmation')}</span>
              </>
            )}
          </div>
        </div>
      </div>

      <section className="card receipt-head">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.receipt.net')}</span>
            <span className="kpi-value">{counting ? '—' : `${moneyText(h.netAmount)} ${h.currencyCode}`}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.receipt.netRon')}</span>
            <span className="kpi-value">{counting ? '—' : moneyText(h.netAmountRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.receipt.vat')}</span>
            <span className="kpi-value">{counting ? '—' : moneyText(h.vatAmountRon)}</span>
          </div>
        </div>
        <p className="muted small">
          {t('purch.receipt.meta', {
            warehouse: warehouse?.code ?? `#${h.warehouseId}`,
            date: isoToRo(h.receiptDate),
            transaction: h.transactionCode,
            doc: h.supplierDocNo ?? t('purch.receipt.noDoc'),
          })}
          {h.validatedAt !== null && <> · {t('purch.receipt.validatedAt', { when: dateTimeText(h.validatedAt) })}</>}
        </p>
        {counting && <p className="banner info">{t('purch.receipt.blindBanner')}</p>}
        {h.recountUsed && <p className="muted small">{t('purch.receipt.recountUsed')}</p>}
        <ErrorBanner message={errorOn === version ? error : undefined} />
        <div className="actions">
          {editable && (
            <button type="button" className="btn" disabled={busy || !dirty} onClick={() => void act(async () => !isStopped() && save(), 'purch.receipt.saved')}>
              {t('purch.receipt.act.save')}
            </button>
          )}
          {editable && counting && (
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void act(saveThen(tracked(() => receiptApi.finishCount(h.id))), 'purch.receipt.countFinished')}
            >
              {t('purch.receipt.act.finishCount')}
            </button>
          )}
          {editable && canRecount && (
            <button type="button" className="btn" disabled={busy || toRecount.length === 0} onClick={() => leaveForms(requestRecount, RECEIPT_FORMS)}>
              {t('purch.receipt.act.recount', { count: toRecount.length })}
            </button>
          )}
          {h.status === ReceiptStatus.draft && can('Purch.Receipt.Validate') && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => leaveForms(validate, 'form')}>
              {t('purch.receipt.act.validate')}
            </button>
          )}
          {canPrint(h) && (
            <Link className="btn" to={`/achizitii/receptii/${h.id}/tipar`}>
              {t('purch.receipt.act.print')}
            </Link>
          )}
          {canReverse && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('reverse')}>
              {t('purch.receipt.act.reverse')}
            </button>
          )}
          {canReturn && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('return')}>
              {t('purch.receipt.act.return')}
            </button>
          )}
          {isEditable(h) && can('Purch.Receipt.Edit') && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => leaveForms(() => void cancel())}>
              {t('purch.receipt.act.cancel')}
            </button>
          )}
        </div>
        {action === 'reverse' && canReverse && <ReverseForm receiptId={h.id} act={act} busy={busy} onClose={close} />}
        {retail.data?.isRetail === true && (
          <RetailPanel
            view={retail.data}
            receipt={receipt}
            draft={h.status === ReceiptStatus.draft}
            confirm={confirmMarkup}
            onConfirm={(on) => setMarkupConfirmedOn(on ? version : undefined)}
          />
        )}
        {action === 'return' && canReturn && <ReturnForm receiptId={h.id} returnable={returnable} act={act} fail={fail} busy={busy} onClose={close} />}
        {returns.data !== undefined && returns.data.length > 0 && (
          <p className="small">
            {t('purch.return.linked')}:{' '}
            {returns.data.map((r, i) => (
              <span key={r.id}>
                {i > 0 && ', '}
                <Link to={`/achizitii/retururi/${r.id}`}>{returnLabel(r.number, r.id)}</Link>{' '}
                <span className={RETURN_STATUS_PILL[r.status] ?? 'pill'}>{t(RETURN_STATUS_LABEL[r.status] ?? 'purch.return.status.1')}</span>
              </span>
            ))}
          </p>
        )}
      </section>

      <section className="card">
        <div className="tabs" role="tablist">
          {(['lines', 'discrepancies', 'report', 'trail'] as const).map((id) => (
            <button key={id} type="button" role="tab" aria-selected={tab === id} className={tab === id ? 'tab on' : 'tab'} onClick={() => setTab(id)}>
              {t(`purch.receipt.tab.${id}`)}
              {id === 'lines' && <> ({receipt.lines.length})</>}
              {id === 'discrepancies' && (receipt.discrepancies?.length ?? 0) > 0 && <> ({receipt.discrepancies?.length})</>}
            </button>
          ))}
        </div>
        <div className="tab-body">
          {tab === 'lines' && (
            <LinesTable
              receipt={receipt}
              editable={editable}
              hidePrices={hidePrices}
              draftOf={draftOf}
              setDraft={setDraft}
              canEditPrice={can('Purch.Receipt.EditPrice')}
              canRecount={editable && canRecount}
              recount={recount}
              onRecount={(id, on) => setRecount(on ? new Set([...recount, id]) : new Set([...recount].filter((x) => x !== id)))}
            />
          )}
          {isTabOpen('discrepancies') && (
            <div key={`discrepancies-${round}`} hidden={tab !== 'discrepancies'}>
              <DiscrepanciesTab
                receipt={receipt}
                editable={editable && !counting}
                version={version}
                tracked={tracked}
                act={act}
                fail={fail}
                setError={setError}
                busy={busy}
                onDecide={decide}
              />
            </div>
          )}
          {isTabOpen('report') && (
            <div key={`report-${round}`} hidden={tab !== 'report'}>
              <ReportTab receipt={receipt} editable={can('Purch.Receipt.Edit')} act={act} fail={fail} setError={setError} busy={busy} />
            </div>
          )}
          {tab === 'trail' && <DocumentTrailPanel document={{ module: 'purch', documentType: 'Purchasing.GoodsReceipt', documentId: h.id }} />}
        </div>
      </section>
      <ReceiptCostsPanel key={round} receiptId={h.id} draft={editable} scope={RECEIPT_FORMS} />
    </div>
  );
}

type Act = ReturnType<typeof useServerAction>['run'];

/** Stornarea are numai motivul: inchiderea formularului nu intreaba (UI-18). */
function ReverseForm({
  receiptId,
  act,
  busy,
  onClose,
}: {
  readonly receiptId: number;
  readonly act: Act;
  readonly busy: boolean;
  readonly onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  return (
    <div className="banner warn reason-form">
      <label className="stacked">
        {t('purch.receipt.reverse.reason')}
        <textarea className="cell-input" rows={2} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn danger"
          disabled={busy || reason.trim() === ''}
          onClick={() => void act(() => receiptApi.reverse(receiptId, null, reason), 'purch.receipt.reversed', onClose)}
        >
          {t('purch.receipt.act.reverse')}
        </button>
      </div>
      <p className="muted small">{t('purch.receipt.reverse.note')}</p>
    </div>
  );
}

/** Returul din NIR (A4 4.11): tranzactia din surse a utilizatorului (implicita lui, altfel prima RT-NIR), cantitatile alese pe linii si motivul. */
function ReturnForm({
  receiptId,
  returnable,
  act,
  fail,
  busy,
  onClose,
}: {
  readonly receiptId: number;
  readonly returnable: readonly ReceiptLine[];
  readonly act: Act;
  readonly fail: (text: string) => void;
  readonly busy: boolean;
  readonly onClose: () => void;
}) {
  const navigate = useNavigate();
  const [quantities, setQuantities] = useState<Record<number, string>>({});
  const [reason, setReason] = useState('');
  const guard = useDraftGuard([returnable.map((l) => quantities[l.id] ?? '').filter((q) => q !== ''), reason], ACTION_FORM);
  const picks = returnPicks(receiptId, returnable, quantities);
  const stopped = useErrorStop();
  const isWrong = (l: ReceiptLine) => invalidOptional(quantities[l.id] ?? '');
  const hasWrong = returnable.some(isWrong);
  const create = async () => {
    // O cantitate scrisă greșit oprește crearea; altfel returul ar pleca fără linia ei.
    if (stopped(hasWrong)) {
      fail(t('purch.return.qtyInvalid'));
      return;
    }
    let returnId = 0;
    const done = await act(
      async () => {
        const transactions = await transactionApi.forDocument('Purchasing.SupplierReturn', new AbortController().signal);
        const fromReceipt = transactions.filter((x) => x.mode === 2);
        const transaction = fromReceipt.find((x) => x.isDefault) ?? fromReceipt[0];
        if (transaction === undefined) {
          fail(t('purch.return.noTransaction'));
          return false;
        }
        return returnApi.generate(transaction.id, picks, reason);
      },
      'purch.return.created',
      (saved) => {
        returnId = saved.id;
        guard.markClean();
      },
    );
    if (done) void navigate(`/achizitii/retururi/${returnId}`);
  };
  return (
    <div className="banner warn reason-form">
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.receipt.col.item')}</th>
            <th scope="col">{t('purch.receipt.col.uom')}</th>
            <th scope="col" className="num">
              {t('purch.return.col.received')}
            </th>
            <th scope="col" className="num">
              {t('purch.return.col.qty')}
            </th>
          </tr>
        </thead>
        <tbody>
          {returnable.map((l) => (
            <tr key={l.id}>
              <td>
                <strong>{l.variantCode}</strong> {l.variantName}
              </td>
              <td>{l.uomCode}</td>
              <td className="num">{qtyText(l.acceptedQty)}</td>
              <td className="num">
                <input
                  className="cell-input num"
                  inputMode="decimal"
                  aria-label={t('purch.return.qtyOf', { item: l.variantCode })}
                  aria-invalid={isWrong(l)}
                  value={quantities[l.id] ?? ''}
                  onChange={(e) => setQuantities({ ...quantities, [l.id]: e.target.value })}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <label className="stacked">
        {t('purch.return.reasonLabel')}
        <textarea className="cell-input" rows={2} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || (picks.length === 0 && !hasWrong) || reason.trim() === ''}
          onClick={() => void create()}
        >
          {t('purch.return.act.create')}
        </button>
      </div>
    </div>
  );
}

function LinesTable({
  receipt,
  editable,
  hidePrices,
  draftOf,
  setDraft,
  canEditPrice,
  canRecount,
  recount,
  onRecount,
}: {
  readonly receipt: ReceiptDetail;
  readonly editable: boolean;
  readonly hidePrices: boolean;
  readonly canEditPrice: boolean;
  readonly draftOf: (l: ReceiptLine) => LineDraft;
  readonly setDraft: (l: ReceiptLine, patch: Partial<LineDraft>) => void;
  readonly canRecount: boolean;
  readonly recount: ReadonlySet<number>;
  readonly onRecount: (id: number, on: boolean) => void;
}) {
  const blind = isCounting(receipt.header);
  const corrected =
    !editable || blind || hidePrices
      ? []
      : receipt.lines.flatMap((l) => {
          const amount = amountLine(l, draftOf(l), canEditPrice);
          return amount === null ? [] : [{ id: l.id, ...amount }];
        });
  const amounts = useReceiptAmounts(corrected);
  // Cat se calculeaza o corectura ramane ultima valoare a liniei (UI-12); o estimare esuata nu arata o valoare veche.
  const valueOf = (l: ReceiptLine) => (!corrected.some((c) => c.id === l.id) ? l.netAmount : amounts === null ? null : (amounts?.[l.id] ?? l.netAmount));
  return (
    <table className="simple receipt-lines order-lines">
      <thead>
        <tr>
          {canRecount && <th scope="col" />}
          <th scope="col">#</th>
          <th scope="col" className="c-item">
            {t('purch.receipt.col.item')}
          </th>
          <th scope="col" className="c-uom">
            {t('purch.receipt.col.uom')}
          </th>
          {!blind && (
            <th scope="col" className="num c-q">
              {t('purch.receipt.col.doc')}
            </th>
          )}
          {!blind && (
            <th scope="col" className="num c-q">
              {t('purch.receipt.col.expected')}
            </th>
          )}
          <th scope="col" className="num c-q">
            {t('purch.receipt.col.counted')}
          </th>
          {!blind && (
            <th scope="col" className="num c-q">
              {t('purch.receipt.col.refused')}
            </th>
          )}
          {!blind && (
            <th scope="col" className="num c-q">
              {t('purch.receipt.col.accepted')}
            </th>
          )}
          {!hidePrices && (
            <th scope="col" className="num c-p">
              {t('purch.receipt.col.price')}
            </th>
          )}
          {!hidePrices && (
            <th scope="col" className="num c-p">
              {t('purch.receipt.col.value')}
            </th>
          )}
        </tr>
      </thead>
      <tbody>
        {receipt.lines.map((l) => (
          <LineRows
            key={l.id}
            line={l}
            value={valueOf(l)}
            receipt={receipt}
            editable={editable}
            blind={blind}
            hidePrices={hidePrices}
            draft={draftOf(l)}
            canEditPrice={canEditPrice}
            onChange={(patch) => setDraft(l, patch)}
            canRecount={canRecount}
            recounted={recount.has(l.id)}
            onRecount={(on) => onRecount(l.id, on)}
          />
        ))}
      </tbody>
    </table>
  );
}

function LineRows({
  line,
  value,
  receipt,
  editable,
  blind,
  hidePrices,
  draft,
  canEditPrice,
  onChange,
  canRecount,
  recounted,
  onRecount,
}: {
  readonly line: ReceiptLine;
  /** Valoarea fara TVA a liniei, cu corecturile din formular; null cand nu s-a putut estima. */
  readonly value: string | null;
  readonly receipt: ReceiptDetail;
  readonly editable: boolean;
  readonly blind: boolean;
  readonly hidePrices: boolean;
  readonly canEditPrice: boolean;
  readonly draft: LineDraft;
  readonly onChange: (patch: Partial<LineDraft>) => void;
  readonly canRecount: boolean;
  readonly recounted: boolean;
  readonly onRecount: (on: boolean) => void;
}) {
  const different = hasDifference(line);
  // Cat se editeaza, acceptatul urmeaza pe loc numaratul si refuzatul; serverul il recalculeaza oricum la salvare.
  const accepted = (editable && !blind ? acceptedOf(draft.counted, draft.refused) : null) ?? line.acceptedQty;
  const colSpan = 3 + (canRecount ? 1 : 0) + (blind ? 1 : 5) + (hidePrices ? 0 : 2);
  const setTracking = (index: number, patch: Partial<TrackingDraft>) =>
    onChange({ tracking: draft.tracking.map((x, i) => (i === index ? { ...x, ...patch } : x)) });
  return (
    <>
      <tr className={line.isReversed ? 'muted' : different ? 'row-warn' : ''}>
        {canRecount && (
          <td>
            {different && (
              <input type="checkbox" checked={recounted} aria-label={t('purch.receipt.recountLine')} onChange={(e) => onRecount(e.target.checked)} />
            )}
          </td>
        )}
        <td>{line.lineNumber}</td>
        <td>
          <strong>{line.variantCode}</strong> {line.variantName}
          {line.isReversed && <span className="pill off">{t('purch.receipt.lineReversed')}</span>}
        </td>
        <td>{line.uomCode}</td>
        {!blind && <td className="num">{line.docQty === null ? '—' : qtyText(line.docQty)}</td>}
        {!blind && <td className="num">{line.expectedQty === null ? '—' : qtyText(line.expectedQty)}</td>}
        <td className="num">
          {editable ? (
            <input
              className="cell-input num"
              inputMode="decimal"
              value={draft.counted}
              aria-label={t('purch.receipt.col.counted')}
              onChange={(e) => onChange(qtyPatch(draft, { counted: e.target.value }))}
            />
          ) : (
            qtyText(line.countedQty)
          )}
          {line.previousCountedQty !== null && line.previousCountedQty !== undefined && (
            <div className="muted small">{t('purch.receipt.firstCount', { qty: qtyText(line.previousCountedQty) })}</div>
          )}
        </td>
        {!blind && (
          <td className="num">
            {editable ? (
              <input
                className="cell-input num"
                inputMode="decimal"
                value={draft.refused}
                aria-label={t('purch.receipt.col.refused')}
                onChange={(e) => onChange(qtyPatch(draft, { refused: e.target.value }))}
              />
            ) : (
              qtyText(line.refusedQty)
            )}
          </td>
        )}
        {!blind && (
          <td className="num">
            <strong>{qtyText(accepted)}</strong>
          </td>
        )}
        {!hidePrices && (
          <td className="num">
            {editable && canEditPrice ? (
              <input
                className="cell-input num"
                inputMode="decimal"
                value={draft.price}
                aria-label={t('purch.receipt.col.price')}
                onChange={(e) => onChange({ price: e.target.value })}
              />
            ) : (
              priceText(line.unitPrice)
            )}
          </td>
        )}
        {!hidePrices && <td className="num">{value === null ? '—' : moneyText(value)}</td>}
      </tr>
      {(draft.tracking.length > 0 || editable) && !blind && (
        <tr className="tracking-row">
          <td colSpan={colSpan}>
            <div className="tracking-panel">
              <div className="small muted tracking-title">{t('purch.receipt.tracking')}</div>
              {draft.tracking.length > 0 && (
                <div className="tracking-grid tracking-head" aria-hidden="true">
                  <span>{t('purch.receipt.tr.lot')}</span>
                  <span>{t('purch.receipt.tr.production')}</span>
                  <span>{t('purch.receipt.tr.expiry')}</span>
                  <span>{t('purch.receipt.tr.serial')}</span>
                  <span className="num">{t('purch.receipt.tr.qty')}</span>
                  <span />
                </div>
              )}
              {draft.tracking.map((x, i) => (
                <div className="tracking-grid" key={x.key}>
                  {editable ? (
                    <>
                      <input
                        className="cell-input"
                        value={x.lot}
                        maxLength={60}
                        aria-label={t('purch.receipt.tr.lot')}
                        onChange={(e) => setTracking(i, { lot: e.target.value })}
                      />
                      <DateInput value={x.production} aria-label={t('purch.receipt.tr.production')} onChange={(v) => setTracking(i, { production: v })} />
                      <DateInput value={x.expiry} aria-label={t('purch.receipt.tr.expiry')} onChange={(v) => setTracking(i, { expiry: v })} />
                      <input
                        className="cell-input"
                        value={x.serial}
                        maxLength={60}
                        aria-label={t('purch.receipt.tr.serial')}
                        onChange={(e) => setTracking(i, { serial: e.target.value })}
                      />
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={x.qty}
                        aria-label={t('purch.receipt.tr.qty')}
                        onChange={(e) => setTracking(i, { qty: e.target.value })}
                      />
                      <button
                        type="button"
                        className="icon-btn"
                        aria-label={t('purch.receipt.tr.remove')}
                        onClick={() => onChange({ tracking: draft.tracking.filter((_, k) => k !== i) })}
                      >
                        <Trash2 size={16} aria-hidden="true" />
                      </button>
                    </>
                  ) : (
                    <>
                      <span>{x.lot || '—'}</span>
                      <span>{x.production === '' ? '—' : isoToRo(x.production)}</span>
                      <span>{x.expiry === '' ? '—' : isoToRo(x.expiry)}</span>
                      <span>{x.serial || '—'}</span>
                      <span className="num">{x.qty}</span>
                      <span />
                    </>
                  )}
                </div>
              ))}
              {editable && (
                <button
                  type="button"
                  className="link-button"
                  onClick={() =>
                    onChange({
                      tracking: [
                        ...draft.tracking,
                        { key: newKey(), seq: null, qty: draft.counted, lot: '', production: '', expiry: '', serial: '', gs1: null },
                      ],
                    })
                  }
                >
                  <Plus size={14} /> {t('purch.receipt.tr.add')}
                </button>
              )}
              {editable && receipt.sources.some((s) => s.lineId === line.id) && (
                <div className="muted small">
                  {t('purch.receipt.sources', {
                    sources: receipt.sources
                      .filter((s) => s.lineId === line.id)
                      .map((s) => s.sourceNumber ?? `#${s.sourceDocumentId}`)
                      .join(', '),
                  })}
                </div>
              )}
            </div>
          </td>
        </tr>
      )}
      {editable && line.expectedQty !== null && line.expectedQty !== undefined && parseDecimal(draft.counted) > Number(line.expectedQty) && (
        <tr className="tracking-row">
          <td colSpan={colSpan}>
            <label className="stacked">
              {t('purch.receipt.overReason')}
              <input className="cell-input" value={draft.reason} maxLength={200} onChange={(e) => onChange({ reason: e.target.value })} />
            </label>
          </td>
        </tr>
      )}
    </>
  );
}

interface Choice {
  readonly decision: number;
  readonly notes: string;
}
/**
 * Cheia unei diferente in schita: linia si felul, nu `id`-ul. Serverul rescrie diferentele la fiecare salvare a NIR-ului, deci dupa recitire
 * au alte `id`-uri. Doua diferente de acelasi fel pe linie se deosebesc prin ordine.
 */
function choiceKeys(items: readonly ReceiptDiscrepancy[]): ReadonlyMap<number, string> {
  const seen = new Map<string, number>();
  return new Map(
    items.map((d) => {
      const same = `${d.lineId}:${d.kind}`;
      const order = (seen.get(same) ?? 0) + 1;
      seen.set(same, order);
      return [d.id, `${same}:${order}`];
    }),
  );
}

function DiscrepanciesTab({
  receipt,
  editable,
  version,
  tracked,
  act,
  fail,
  setError,
  busy,
  onDecide,
}: {
  readonly receipt: ReceiptDetail;
  readonly editable: boolean;
  /** Versiunea NIR-ului din fisa: ultima citita sau cea intoarsa de propria scriere. */
  readonly version: string;
  readonly tracked: ReturnType<typeof useDocumentVersion>['tracked'];
  readonly act: Act;
  readonly fail: (text: string) => void;
  readonly setError: Parameters<typeof useConflictError>[1];
  readonly busy: boolean;
  readonly onDecide: (work: () => void) => void;
}) {
  const items = receipt.discrepancies ?? [];
  const keys = choiceKeys(items);
  const keyOf = (d: ReceiptDiscrepancy) => keys.get(d.id) ?? '';
  const read: Readonly<Record<string, Choice | undefined>> = Object.fromEntries(items.map((d) => [keyOf(d), { decision: d.decision, notes: d.notes ?? '' }]));
  const form = useMergedDraft(read, receipt.header.rowVersion, RECEIPT_FORMS, editable);
  // Ajustare la randare (UI-19): decizia unei diferente disparute (liniile s-au salvat cu alte cantitati) nu mai are pe ce se lua.
  const gone = Object.keys(form.draft).filter((key) => form.draft[key] !== undefined && !(key in read));
  if (gone.length > 0) form.set(Object.fromEntries(gone.map((key) => [key, undefined])));
  const lineOf = (id: number) => receipt.lines.find((l) => l.id === id);
  const current = (d: ReceiptDiscrepancy): Choice => form.draft[keyOf(d)] ?? { decision: d.decision, notes: d.notes ?? '' };
  const choose = (d: ReceiptDiscrepancy, patch: Partial<Choice>) => form.set({ [keyOf(d)]: { ...current(d), ...patch } });
  // Serverul nu primeste versiunea la decizii, deci aceeasi decizie schimbata intre timp de altcineva se opreste aici, nu se suprascrie.
  const isChanged = form.version !== receipt.header.rowVersion && form.version !== version;
  useConflictError(isChanged, setError);
  if (items.length === 0) return <p className="muted">{t('purch.receipt.diff.none')}</p>;
  const submit = () => {
    if (isChanged) {
      fail(t('app.changedByOther'));
      return;
    }
    onDecide(
      () =>
        void act(
          tracked(() =>
            receiptApi.decide(
              receipt.header.id,
              items.map<DiscrepancyInput>((d) => ({
                lineId: d.lineId,
                kind: d.kind,
                qty: d.qty,
                decision: current(d).decision,
                reasonId: d.reasonId,
                notes: nz(current(d).notes),
              })),
            ),
          ),
          'purch.receipt.diff.saved',
          (saved) => form.saved(form.draft, saved.rowVersion),
        ),
    );
  };
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.receipt.col.item')}</th>
            <th scope="col">{t('purch.receipt.diff.kind')}</th>
            <th scope="col" className="num">
              {t('purch.receipt.diff.qty')}
            </th>
            <th scope="col">{t('purch.receipt.diff.decision')}</th>
            <th scope="col">{t('purch.receipt.diff.notes')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((d) => {
            const line = lineOf(d.lineId);
            const c = current(d);
            return (
              <tr key={d.id}>
                <td>
                  <strong>{line?.variantCode}</strong> {line?.variantName}
                </td>
                <td>
                  {t(DISCREPANCY_LABEL[d.kind] ?? 'purch.receipt.diff.1')}
                  {d.isAuto && <span className="muted small"> · {t('purch.receipt.diff.auto')}</span>}
                </td>
                <td className="num">{qtyText(d.qty)}</td>
                <td>
                  {editable ? (
                    <select
                      className="cell-input"
                      value={c.decision}
                      aria-label={t('purch.receipt.diff.decision')}
                      onChange={(e) => choose(d, { decision: Number(e.target.value) })}
                    >
                      {[Decision.accepted, Decision.refused, ...(d.kind === 1 ? [Decision.claimed] : [])].map((x) => (
                        <option key={x} value={x}>
                          {t(DECISION_LABEL[x] ?? 'purch.receipt.decision.1')}
                        </option>
                      ))}
                    </select>
                  ) : (
                    <span className={d.decision === Decision.accepted ? 'pill ok' : d.decision === Decision.refused ? 'pill bad' : 'pill warn'}>
                      {t(DECISION_LABEL[d.decision] ?? 'purch.receipt.decision.1')}
                    </span>
                  )}
                </td>
                <td>
                  {editable ? (
                    <input
                      className="cell-input"
                      value={c.notes}
                      maxLength={300}
                      aria-label={t('purch.receipt.diff.notes')}
                      onChange={(e) => choose(d, { notes: e.target.value })}
                    />
                  ) : (
                    (d.notes ?? '')
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {editable && (
        <div className="actions">
          <button type="button" className="btn primary" disabled={busy || !form.isDirty} onClick={submit}>
            {t('purch.receipt.diff.save')}
          </button>
        </div>
      )}
      <p className="muted small">{t('purch.receipt.diff.note')}</p>
    </>
  );
}

const memberLabel = (m: ReceiptReportMember) =>
  m.userId === null || m.userId === undefined ? (m.externalName ?? '—') : t('purch.receipt.report.user', { id: m.userId });

interface ReportDraft {
  readonly conclusion: string;
  readonly members: readonly ReceiptReportMember[];
}
const NO_DELEGATE = { name: '', document: '', capacity: '' };

function ReportTab({
  receipt,
  editable,
  act,
  fail,
  setError,
  busy,
}: {
  readonly receipt: ReceiptDetail;
  readonly editable: boolean;
  readonly act: Act;
  readonly fail: (text: string) => void;
  readonly setError: Parameters<typeof useConflictError>[1];
  readonly busy: boolean;
}) {
  const h = receipt.header;
  const report = useReceiptReport(h.id, true);
  const committee = useReceiptCommittee(h.warehouseId);
  const saved = report.data;
  // Serverul primeste procesul-verbal numai pe ciorna; dupa validare el doar se trimite.
  const locked = h.status !== ReceiptStatus.draft;
  const readVersion = saved?.rowVersion ?? null;
  const { version, tracked } = useDocumentVersion(readVersion ?? '');
  const form = useMergedDraft<ReportDraft>(
    {
      conclusion: saved?.conclusion ?? '',
      members:
        saved?.members ??
        (committee.data ?? []).map((m) => ({
          userId: m.userId,
          externalName: null,
          externalDocument: null,
          externalCapacity: null,
          role: m.role,
          signed: false,
        })),
    },
    readVersion,
    RECEIPT_FORMS,
    editable && !locked,
  );
  const { conclusion, members: shown } = form.draft;
  // Delegatul extern scris, inca neadaugat la membri, are garda lui: salvarea procesului-verbal nu il cuprinde.
  const [external, setExternal] = useState(NO_DELEGATE);
  const externalTexts = [external.name, external.document, external.capacity];
  useDraftGuard(externalTexts, RECEIPT_FORMS);
  // Ajustare la randare (UI-19): cand altcineva scoate NIR-ul din ciorna, delegatul nu mai are unde se adauga.
  if ((!editable || locked) && externalTexts.some((x) => x !== '')) setExternal(NO_DELEGATE);
  const setMembers = (members: readonly ReceiptReportMember[]) => form.set({ members });
  const chair = shown.some((m) => m.role === Role.chairperson);
  const internal = shown.filter((m) => m.role !== Role.external).length;

  // Serverul nu primeste versiunea procesului-verbal, deci acelasi camp schimbat intre timp de altcineva se opreste aici, nu se suprascrie.
  const isChanged = form.version !== readVersion && form.version !== version;
  useConflictError(isChanged, setError);

  if (report.isLoadingError) return <LoadError message={problemText(report.error)} onRetry={() => void report.refetch()} />;
  if (report.isLoading || (saved === null && committee.isLoading))
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  const save = () => {
    if (isChanged) {
      fail(t('app.changedByOther'));
      return;
    }
    void act(
      tracked(async () => ({ rowVersion: await receiptApi.saveReport(h.id, conclusion, [...shown]) })),
      'purch.receipt.report.saved',
      ({ rowVersion }) => form.saved(form.draft, rowVersion),
    );
  };
  return (
    <>
      <p className="muted small">
        {saved?.number !== null && saved?.number !== undefined
          ? t('purch.receipt.report.number', { number: saved.number })
          : t('purch.receipt.report.noNumber')}
        {saved?.sentToSupplierAt !== null && saved?.sentToSupplierAt !== undefined && (
          <> · {t('purch.receipt.report.sent', { when: dateTimeText(saved.sentToSupplierAt) })}</>
        )}
      </p>
      {saved === null && committee.isLoadingError && <LoadError message={problemText(committee.error)} onRetry={() => void committee.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.receipt.report.member')}</th>
            <th scope="col">{t('purch.receipt.report.role')}</th>
            <th scope="col">{t('purch.receipt.report.signed')}</th>
            {editable && <th scope="col" />}
          </tr>
        </thead>
        <tbody>
          {shown.map((m, i) => (
            <tr key={`${m.userId ?? 'x'}-${m.externalName ?? ''}-${i}`}>
              <td>
                {memberLabel(m)}
                {m.externalDocument !== null && m.externalDocument !== undefined && <span className="muted small"> · {m.externalDocument}</span>}
                {m.externalCapacity !== null && m.externalCapacity !== undefined && <span className="muted small"> · {m.externalCapacity}</span>}
              </td>
              <td>{t(ROLE_LABEL[m.role] ?? 'purch.receipt.role.2')}</td>
              <td>
                <input
                  type="checkbox"
                  checked={m.signed}
                  disabled={!editable || locked}
                  aria-label={t('purch.receipt.report.signed')}
                  onChange={(e) => setMembers(shown.map((x, k) => (k === i ? { ...x, signed: e.target.checked } : x)))}
                />
              </td>
              {editable && (
                <td>
                  <button
                    type="button"
                    className="icon-button"
                    aria-label={t('purch.receipt.tr.remove')}
                    disabled={locked}
                    onClick={() => setMembers(shown.filter((_, k) => k !== i))}
                  >
                    <Trash2 size={16} />
                  </button>
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
      {shown.length === 0 && <p className="muted">{t('purch.receipt.report.noMembers')}</p>}
      {shown.length > 0 && (!chair || internal < 2) && <p className="banner warn">{t('purch.receipt.report.rule')}</p>}
      {editable && !locked && (
        <div className="form-row">
          <label className="stacked">
            {t('purch.receipt.report.extName')}
            <input className="cell-input" value={external.name} maxLength={100} onChange={(e) => setExternal({ ...external, name: e.target.value })} />
          </label>
          <label className="stacked">
            {t('purch.receipt.report.extDoc')}
            <input className="cell-input" value={external.document} maxLength={60} onChange={(e) => setExternal({ ...external, document: e.target.value })} />
          </label>
          <label className="stacked">
            {t('purch.receipt.report.extCapacity')}
            <input className="cell-input" value={external.capacity} maxLength={60} onChange={(e) => setExternal({ ...external, capacity: e.target.value })} />
          </label>
          <button
            type="button"
            className="btn"
            disabled={external.name.trim() === ''}
            onClick={() => {
              setMembers([
                ...shown,
                {
                  userId: null,
                  externalName: external.name.trim(),
                  externalDocument: nz(external.document),
                  externalCapacity: nz(external.capacity),
                  role: Role.external,
                  signed: false,
                },
              ]);
              setExternal(NO_DELEGATE);
            }}
          >
            {t('purch.receipt.report.addExternal')}
          </button>
        </div>
      )}
      <label className="stacked">
        {t('purch.receipt.report.conclusion')}
        <textarea
          className="cell-input"
          rows={3}
          value={conclusion}
          maxLength={2000}
          disabled={!editable || locked}
          onChange={(e) => form.set({ conclusion: e.target.value })}
        />
      </label>
      {editable && h.status !== ReceiptStatus.cancelled && (
        <div className="actions">
          {!locked && (
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('purch.receipt.report.save')}
            </button>
          )}
          {saved !== null && saved !== undefined && (
            <button
              type="button"
              className="btn"
              disabled={busy || form.isDirty}
              onClick={() => void act(() => receiptApi.sendReport(h.id), 'purch.receipt.report.sentOk')}
            >
              {t('purch.receipt.report.send')}
            </button>
          )}
        </div>
      )}
      <p className="muted small">{t('purch.receipt.report.note')}</p>
    </>
  );
}

/** Gestiunea la preț cu amănuntul (A4 4.8): prețul de vânzare cu TVA, valoarea, TVA-ul inclus și adaosul pe linie; adaosul negativ cere confirmarea la validare. */
function RetailPanel({
  view,
  receipt,
  draft,
  confirm,
  onConfirm,
}: {
  readonly view: ReceiptRetailView;
  readonly receipt: ReceiptDetail;
  readonly draft: boolean;
  readonly confirm: boolean;
  readonly onConfirm: (value: boolean) => void;
}) {
  const negative = view.lines.some((l) => !l.missingPrice && Number(l.markup) < 0);
  const line = (id: number) => receipt.lines.find((l) => l.id === id);
  return (
    <div className="retail-panel">
      <h2 className="section-title">{t('purch.receipt.retail.title')}</h2>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('purch.receipt.col.item')}</th>
            <th scope="col" className="num">
              {t('purch.receipt.retail.price')}
            </th>
            <th scope="col" className="num">
              {t('purch.receipt.retail.amount')}
            </th>
            <th scope="col" className="num">
              {t('purch.receipt.retail.vat')}
            </th>
            <th scope="col" className="num">
              {t('purch.receipt.retail.markup')}
            </th>
            <th scope="col" className="num">
              %
            </th>
          </tr>
        </thead>
        <tbody>
          {view.lines.map((l) => (
            <tr key={l.lineId} className={l.missingPrice || Number(l.markup) < 0 ? 'row-warn' : ''}>
              <td>
                <strong>{line(l.lineId)?.variantCode}</strong> {line(l.lineId)?.variantName}
              </td>
              {l.missingPrice ? (
                <td colSpan={5}>{t('purch.receipt.retail.missing')}</td>
              ) : (
                <>
                  <td className="num">{priceText(l.retailPrice ?? 0)}</td>
                  <td className="num">{moneyText(l.retailAmount)}</td>
                  <td className="num">{moneyText(l.retailVatAmount)}</td>
                  <td className="num">{moneyText(l.markup)}</td>
                  <td className="num">{l.markupPct === null ? '—' : moneyText(l.markupPct)}</td>
                </>
              )}
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row">{t('purch.receipt.retail.total')}</th>
            <td />
            <td className="num">{moneyText(view.retailAmount)}</td>
            <td className="num">{moneyText(view.retailVatAmount)}</td>
            <td className="num">{moneyText(view.markup)}</td>
            <td className="num">{view.markupPct === null ? '—' : moneyText(view.markupPct)}</td>
          </tr>
        </tfoot>
      </table>
      {draft && negative && (
        <label className="check banner warn">
          <input type="checkbox" checked={confirm} onChange={(e) => onConfirm(e.target.checked)} /> {t('purch.receipt.retail.confirm')}
        </label>
      )}
    </div>
  );
}
