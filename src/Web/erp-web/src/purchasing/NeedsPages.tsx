import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { downloadFile, fileToBase64 } from '../api/download';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useErrorStop } from '../components/useErrorStop';
import { useDraftGuard } from '../components/useDraftGuard';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useAnnouncedAction, useDownload, useServerAction } from '../components/useServerAction';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { decimalOf, subtractDecimals } from '../format/money';
import { t, type TextKey } from '../i18n';
import { quantityForEdit, useWarehouses } from '../inventory/inventoryApi';
import { PartnerPicker, VariantPicker, WarehouseSelect } from '../inventory/LotPickers';
import { isoToRo } from '../partners/partnerModel';
import { moneyText, orderKeys } from './ordersApi';
import { priceKeys, qtyText } from './pricesApi';
import { problemText, decimalText, parseDecimal } from './purchasingApi';
import { trailKeys } from './trailApi';
import {
  NEED_ACTION_LABEL,
  NEED_ORIGIN_LABEL,
  NEED_STATUS_LABEL,
  QUOTE_STATUS_LABEL,
  REQUEST_STATUS_LABEL,
  RFQ_STATUS_LABEL,
  RFQ_SUPPLIER_LABEL,
  RequestStatus,
  RfqStatus,
  STATUS_PILL,
  bestSelection,
  needsApi,
  needsKeys,
  pick,
  savedSelection,
  useRequestValue,
  useApprovalRules,
  useApproverOptions,
  useComparison,
  useNeed,
  useNeeds,
  useQuotation,
  useQuotations,
  useRequest,
  useRequests,
  useRfq,
  useRfqs,
  type AwardInput,
  type ApprovalRule,
  type ApprovalRuleInput,
  type Comparison,
  type NeedDetail,
  type NeedLine,
  type RequestDetail,
  type RequestLine,
  type RfqDetail,
} from './needsApi';
import { APPROVER_KINDS, newRule, ruleProblems } from './needsForms';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { PendingReads } from '../components/PendingReads';
import { ambiguousNumberMessage, decimalForApi } from '../format/typedNumber';

/** O scriere din Necesar și oferte: ajutorul comun, cu recitirea datelor A2, a comenzilor generate din ele și a drumului documentului. */
const useNeedsAction = () => useServerAction(needsKeys.all, orderKeys.all, trailKeys.all);

const Pill = ({ status, labels }: { readonly status: number; readonly labels: Record<number, Parameters<typeof t>[0]> }) => (
  <span className={STATUS_PILL[status] ?? 'pill'}>{labels[status] === undefined ? String(status) : t(labels[status])}</span>
);

const validId = (id: string | undefined) => {
  const n = Number(id);
  return Number.isInteger(n) && n > 0 ? n : undefined;
};

// ---------- Referate (a2-01) ----------

/** Lista referatelor: ale mele sau toate (cu Purch.Request.ViewAll). */
export function PurchaseRequestsPage() {
  const permissions = useCurrentUser().data?.permissions ?? [];
  const [onlyMine, setOnlyMine] = useState(true);
  const list = useRequests(onlyMine);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.purchaseRequests')}
      </div>
      <div className="head">
        <h1>{t('menu.purchaseRequests')}</h1>
        {permissions.includes('Purch.Request.Create') && (
          <Link className="btn primary" to="/achizitii/referate/nou">
            {t('purch.form.newRequest')}
          </Link>
        )}
        {permissions.includes('Purch.Request.ViewAll') && (
          <label className="chip">
            <input type="checkbox" checked={!onlyMine} onChange={(e) => setOnlyMine(!e.target.checked)} /> {t('purch.req.all')}
          </label>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.req.number')}</th>
              <th>{t('purch.req.date')}</th>
              <th>{t('purch.req.requester')}</th>
              <th>{t('purch.req.neededBy')}</th>
              <th className="num">{t('purch.req.value')}</th>
              <th>{t('purch.req.level')}</th>
              <th>{t('purch.req.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/referate/${r.id}`}>{r.number ?? t('purch.req.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{r.requesterName}</td>
                <td>{isoToRo(r.neededBy)}</td>
                <td className="num">{moneyText(r.estimatedValueRon)}</td>
                <td>{r.requiredLevel === 0 ? '—' : `${String(r.currentLevel)} / ${String(r.requiredLevel)}`}</td>
                <td>
                  <Pill status={r.status} labels={REQUEST_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={7} className="muted">
                  {t('purch.req.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** Ce poate schimba aprobatorul pe o linie: cantitatea aprobată și respingerea ei. */
interface LineDecision {
  /** Cantitatea aprobată, cum e scrisă în câmp. */
  readonly qty: string;
  readonly reject: boolean;
}
/** Motivul liniei e mai scurt în bază decât comentariul deciziei, care se păstrează întreg. */
const LINE_REASON_LENGTH = 300;
const readDecision = (l: RequestLine): LineDecision => ({ qty: quantityForEdit(l.approvedQty ?? l.qty), reject: false });

/** a2-01: fișa referatului cu panoul de aprobare (micșorarea sau respingerea liniilor, returnarea, respingerea). */
export function PurchaseRequestPage() {
  const detail = useRequest(validId(useParams().id));
  if (detail.data === undefined)
    return (
      <div className="page">
        <PendingReads reads={[detail]} />
      </div>
    );
  return <RequestBody key={detail.data.header.id} detail={detail.data} readAt={detail.dataUpdatedAt} />;
}

function RequestBody({ detail, readAt }: { readonly detail: RequestDetail; readonly readAt: number }) {
  const stopped = useErrorStop();
  const { header: h, lines, approvals } = detail;
  const user = useCurrentUser().data;
  const { error, setError, busy, run } = useNeedsAction();
  const mine = user?.userId === h.requesterUserId;
  const canDecide = h.status === RequestStatus.pending && !mine;
  const canClose = h.status === RequestStatus.approved && (user?.permissions.includes('Purch.Need.Manage') ?? false);
  const [comment, setComment] = useState('');
  const read: Readonly<Record<string, LineDecision>> = Object.fromEntries(lines.map((l) => [l.id, readDecision(l)]));
  const { draft, isChanged, set, saved, reset } = useMergedDraft(read, null, undefined, canDecide, readAt);
  useConflictError(isChanged, setError);
  if (!canDecide && comment !== '') {
    // Ajustare la randare (UI-19): comentariul ține de decizia care nu se mai poate lua.
    setComment('');
  }
  const decisionOf = (l: RequestLine) => draft[l.id] ?? readDecision(l);
  const change = (l: RequestLine, patch: Partial<LineDecision>) => set({ [l.id]: { ...decisionOf(l), ...patch } });
  const lineChanges = lines.flatMap((l) => {
    const { qty, reject } = decisionOf(l);
    const isQtyChanged = parseDecimal(qty) !== Number(l.approvedQty ?? l.qty);
    if (!isQtyChanged && !reject) return [];
    const reason = comment.trim() === '' && reject ? t('purch.req.rejectedLine') : comment.trim().slice(0, LINE_REASON_LENGTH);
    return [{ lineId: l.id, approvedQty: isQtyChanged ? decimalForApi(qty) : null, reject, reason }];
  });
  const changed = lines.map((l) => {
    const c = lineChanges.find((x) => x.lineId === l.id);
    return { ...l, approvedQty: c?.approvedQty ?? l.approvedQty, lineStatus: c?.reject === true ? 2 : l.lineStatus };
  });
  const isUnreadable = lines.some((l) => Number.isNaN(parseDecimal(decisionOf(l).qty)));
  const valueAfter = useRequestValue(lineChanges.length > 0 && !isUnreadable ? changed : null);
  const closeLine = (lineId: number) => {
    const reason = window.prompt(t('purch.req.closeReason'));
    if (reason !== null && reason.trim() !== '') void run(() => needsApi.closeRequestLine(h.id, lineId, reason.trim()), 'purch.req.lineClosed');
  };
  const approve = () => {
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    if (stopped(isUnreadable)) {
      setError(t('validation.number'));
      return;
    }
    // Linia schimbată de aprobator are motiv (A2 3.1): la cantitate e comentariul deciziei.
    if (lineChanges.some((l) => l.reason === '')) {
      setError(t('purch.req.qtyReason'));
      return;
    }
    void run(
      () =>
        withShownRows(
          needsApi.decideRequest(h.id, 1, comment === '' ? null : comment, lineChanges.length > 0 ? lineChanges : null),
          lineChanges,
          (c) => lines.find((l) => l.id === c.lineId)?.lineNumber,
        ),
      'purch.req.approvedDone',
      () => {
        saved(draft);
        setComment('');
      },
    );
  };
  /** Returnarea și respingerea nu trimit cantitățile schimbate pe linii: se pierd numai cu acordul utilizatorului (UI-18). */
  const refuse = (decision: 2 | 3, done: TextKey) =>
    unsavedChanges.whenDiscarded(() => {
      reset();
      void run(
        () => needsApi.decideRequest(h.id, decision, comment, null),
        done,
        () => setComment(''),
      );
    }, 'form');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/referate">{t('menu.purchaseRequests')}</Link> › {h.number ?? t('purch.req.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.req.heading', { number: h.number ?? t('purch.req.draft') })}</h1>
          <div className="sub2">
            {h.requesterName} · {t('purch.req.neededBy')} {isoToRo(h.neededBy)} <Pill status={h.status} labels={REQUEST_STATUS_LABEL} />
          </div>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.value')}</span>
            <span className="kpi-value">{moneyText(h.estimatedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.valueAfter')}</span>
            <span className="kpi-value">{valueAfter === null ? '—' : moneyText(valueAfter ?? h.estimatedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.req.level')}</span>
            <span className="kpi-value">{h.requiredLevel === 0 ? '—' : `${String(h.currentLevel)} / ${String(h.requiredLevel)}`}</span>
          </div>
        </div>
        {h.justification !== null && h.justification !== undefined && <p className="muted small">{h.justification}</p>}
        <div className="actions">
          {h.status === RequestStatus.draft && mine && (
            <Link className="btn" to={`/achizitii/referate/${String(h.id)}/modifica`}>
              {t('purch.form.edit')}
            </Link>
          )}
          {h.status === RequestStatus.draft && mine && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => void run(() => needsApi.submitRequest(h.id), 'purch.req.submitted')}>
              {t('purch.req.act.submit')}
            </button>
          )}
          {h.status === RequestStatus.pending && mine && (
            <button type="button" className="btn" disabled={busy} onClick={() => void run(() => needsApi.withdrawRequest(h.id), 'purch.req.withdrawn')}>
              {t('purch.req.act.withdraw')}
            </button>
          )}
          {h.status === RequestStatus.draft && mine && (
            <button
              type="button"
              className="btn danger"
              disabled={busy}
              onClick={() => void run(() => needsApi.cancelRequest(h.id, t('purch.req.cancelled')), 'purch.req.cancelled')}
            >
              {t('purch.req.act.cancel')}
            </button>
          )}
        </div>
      </section>
      <section className="card">
        <h2>{t('purch.req.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.req.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.req.qty')}</th>
              <th className="num">{t('purch.req.approved')}</th>
              <th className="num">{t('purch.req.price')}</th>
              <th>{t('purch.req.priceSource')}</th>
              <th>{t('purch.req.lineStatus')}</th>
              {canClose && <th />}
            </tr>
          </thead>
          <tbody>
            {changed.map((l) => (
              <tr key={l.id} className={l.lineStatus === 2 ? 'muted' : undefined}>
                <td>{l.lineNumber}</td>
                <td>{l.variantCode === null || l.variantCode === undefined ? l.description : `${l.variantCode} · ${l.variantName ?? ''}`}</td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td className="num">
                  {canDecide ? (
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      aria-label={t('purch.req.approved')}
                      aria-invalid={Number.isNaN(parseDecimal(decisionOf(l).qty))}
                      value={decisionOf(l).qty}
                      onChange={(e) => change(l, { qty: e.target.value })}
                    />
                  ) : (
                    qtyText(l.approvedQty ?? l.qty)
                  )}
                </td>
                <td className="num">{moneyText(l.estimatedUnitPrice)}</td>
                <td>{t(`purch.req.source.${String(l.estimatedPriceSource)}` as Parameters<typeof t>[0])}</td>
                <td>
                  {canDecide ? (
                    <label>
                      <input type="checkbox" checked={decisionOf(l).reject} onChange={(e) => change(l, { reject: e.target.checked })} /> {t('purch.req.reject')}
                    </label>
                  ) : l.lineStatus === 2 ? (
                    `${t('purch.req.rejectedLine')}: ${l.rejectReason ?? ''}`
                  ) : (
                    t('purch.req.activeLine')
                  )}
                </td>
                {canClose && (
                  <td>
                    {l.lineStatus === 1 && (
                      <button type="button" className="btn small" disabled={busy} onClick={() => closeLine(l.id)}>
                        {t('purch.req.act.closeLine')}
                      </button>
                    )}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {canDecide && (
        <section className="card">
          <h2>{t('purch.req.decision')}</h2>
          <label className="field">
            <span>{t('purch.req.comment')}</span>
            <textarea value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy} onClick={approve}>
              {t('purch.req.act.approve')}
            </button>
            <button type="button" className="btn" disabled={busy || comment === ''} onClick={() => refuse(2, 'purch.req.returnedDone')}>
              {t('purch.req.act.return')}
            </button>
            <button type="button" className="btn danger" disabled={busy || comment === ''} onClick={() => refuse(3, 'purch.req.rejectedDone')}>
              {t('purch.req.act.reject')}
            </button>
          </div>
        </section>
      )}
      <section className="card">
        <h2>{t('purch.req.history')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.req.level')}</th>
              <th>{t('purch.req.approver')}</th>
              <th>{t('purch.req.decision')}</th>
              <th>{t('purch.req.when')}</th>
              <th>{t('purch.req.comment')}</th>
            </tr>
          </thead>
          <tbody>
            {approvals.map((a) => (
              <tr key={a.id}>
                <td>{a.level}</td>
                <td>{a.userName}</td>
                <td>{t(`purch.req.decision.${String(a.decision)}` as Parameters<typeof t>[0])}</td>
                <td>{new Date(a.decidedAt).toLocaleString('ro-RO')}</td>
                <td>{a.comment}</td>
              </tr>
            ))}
            {approvals.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.req.noHistory')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

// ---------- Necesar (a2-02) ----------

/** Lista necesarelor și calculul unui necesar nou pe o gestiune. */
export function PurchaseNeedsPage() {
  const list = useNeeds();
  const navigate = useNavigate();
  const { error, busy, run } = useNeedsAction();
  // Aceeași citire ca în lista gestiunilor: fără ele calculul nu se poate porni.
  const warehouses = useWarehouses('');
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const guard = useDraftGuard(warehouse);
  const calculate = async () => {
    let needId = 0;
    const done = await run(
      () => needsApi.calculateNeed([warehouse ?? 0]),
      'purch.need.calculated',
      (id) => {
        needId = id;
        guard.markClean();
      },
    );
    if (done === true) void navigate(`/achizitii/necesar/${String(needId)}`);
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.purchaseNeeds')}
      </div>
      <div className="head">
        <h1>{t('menu.purchaseNeeds')}</h1>
        <div className="actions">
          <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
          <button type="button" className="btn primary" disabled={busy || warehouse === undefined} onClick={() => void calculate()}>
            {t('purch.need.act.calculate')}
          </button>
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {warehouses.isLoadingError && <LoadError message={problemText(warehouses.error)} onRetry={() => void warehouses.refetch()} />}
      <section className="card">
        {list.isLoadingError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.need.number')}</th>
              <th>{t('purch.need.date')}</th>
              <th>{t('purch.need.horizon')}</th>
              <th className="num">{t('purch.need.lines')}</th>
              <th className="num">{t('purch.need.value')}</th>
              <th>{t('purch.need.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/necesar/${r.id}`}>{r.number ?? t('purch.need.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{isoToRo(r.horizonDate)}</td>
                <td className="num">{r.lineCount}</td>
                <td className="num">{moneyText(r.estimatedValue)}</td>
                <td>
                  <Pill status={r.status} labels={NEED_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={6} className="muted">
                  {t('purch.need.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** Garda alegerii unei variante pentru linia necodificată: alt rând întreabă numai de ea, nu și de cantitățile din listă. */
const CODE_FORM = 'card:code';

/**
 * Cantitatea unei linii, salvată la ieșirea din câmp. Cât se scrie sau după un refuz rămâne în câmp și e păzită; o nouă ieșire din câmp o
 * trimite din nou, iar câmpul golit revine la cantitatea salvată. Cantitatea schimbată între timp și de altcineva nu se trimite: serverul
 * nu primește o versiune, deci ar suprascrie-o. Cât se salvează nu e o modificare nesalvată: clicul în meniu, care a scos focusul din câmp, nu întreabă de ea, iar un
 * refuz sosit după plecare se vede ca notificare.
 */
function NeedQty({
  line,
  onSave,
  onRefused,
}: {
  readonly line: NeedLine;
  readonly onSave: (qty: number) => Promise<boolean | undefined>;
  readonly onRefused: (reason: TextKey) => void;
}) {
  const [typed, setTyped] = useState<{ readonly text: string; readonly from: string } | undefined>();
  const [isSaving, setIsSaving] = useState(false);
  useUnsavedChanges(typed !== undefined && !isSaving, 'card:qty');
  const leave = async () => {
    if (typed === undefined) return;
    if (typed.text.trim() === '' || parseDecimal(typed.text) === Number(line.qtyBase)) {
      setTyped(undefined);
      return;
    }
    if (Number(typed.from) !== Number(line.qtyBase)) {
      onRefused('app.changedByOther');
      return;
    }
    const qty = parseDecimal(typed.text);
    // Textul care nu se poate citi rămâne în câmp, păzit și marcat; scrierea ambiguă e explicată la ieșirea din orice câmp (WorkArea).
    if (Number.isNaN(qty)) {
      if (ambiguousNumberMessage(typed.text) === undefined) onRefused('purch.need.qtyInvalid');
      return;
    }
    setIsSaving(true);
    const done = await onSave(qty);
    setIsSaving(false);
    if (done === true) setTyped(undefined);
  };
  return (
    <input
      className="cell-input num"
      inputMode="decimal"
      aria-label={t('purch.need.qty')}
      aria-invalid={typed !== undefined && typed.text.trim() !== '' && Number.isNaN(parseDecimal(typed.text))}
      value={typed?.text ?? quantityForEdit(line.qtyBase)}
      onChange={(e) => setTyped({ text: e.target.value, from: typed?.from ?? line.qtyBase })}
      onBlur={() => void leave()}
    />
  );
}

/** a2-02: necesarul cu liniile pe origini, instantaneul calculului și acțiunea fiecărei linii; validarea, comenzile CF-NC și cererile CO-NC. */
export function PurchaseNeedPage() {
  const detail = useNeed(validId(useParams().id));
  if (detail.data === undefined)
    return (
      <div className="page">
        <PendingReads reads={[detail]} />
      </div>
    );
  return <NeedBody key={detail.data.header.id} need={detail.data} readAt={detail.dataUpdatedAt} />;
}

function NeedBody({ need, readAt }: { readonly need: NeedDetail; readonly readAt: number }) {
  const { header: h } = need;
  const { error, busy, run } = useAnnouncedAction(needsKeys.all, orderKeys.all, trailKeys.all);
  const [selected, setSelected] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [round, setRound] = useState(0);
  // Ce s-a salvat de la ultima citire: linia se trimite întreagă, deci după o recitire eșuată salvarea următoare ar pune la loc valorile vechi.
  const [own, setOwn] = useState<{ readonly readAt: number; readonly lines: Readonly<Record<number, Partial<NeedLine>>> }>({ readAt, lines: {} });
  if (own.readAt !== readAt) {
    // Ajustare la randare (UI-19): liniile recitite le cuprind deja.
    setOwn({ readAt, lines: {} });
  }
  const guard = useDraftGuard(variant?.id, CODE_FORM);
  const lines = need.lines.map((l) => ({ ...l, ...own.lines[l.id] }));
  const draft = h.status === 1;
  const line = lines.find((l) => l.id === selected);
  const canCode = line !== undefined && line.itemVariantId == null && line.isOpen && (h.status === 1 || h.status === 3);
  if (!canCode && variant !== undefined) {
    // Ajustare la randare (UI-19): linia a fost codificată sau închisă de altcineva.
    setVariant(undefined);
  }
  /** Pe calea erorilor de scriere: în pagină și ca notificare, fiindcă linia poate fi departe de antet. */
  const refuse = (reason: TextKey) => void run(() => Promise.reject(new Error(t(reason))), 'purch.need.lineSaved');
  const save = (l: NeedLine, changes: Parameters<typeof needsApi.saveNeedLine>[1], shown: Partial<NeedLine>) =>
    run(
      () => needsApi.saveNeedLine(l, changes),
      'purch.need.lineSaved',
      () => setOwn((o) => ({ ...o, lines: { ...o.lines, [l.id]: { ...o.lines[l.id], ...shown } } })),
    );
  const select = (id: number) => {
    if (id === selected) return;
    unsavedChanges.whenDiscarded(() => {
      setSelected(id);
      setVariant(undefined);
    }, CODE_FORM);
  };
  /** Acțiunile pe necesarul salvat: cantitatea nesalvată și varianta aleasă se pierd numai cu acordul utilizatorului (UI-18). */
  const act = (work: () => Promise<unknown>, done: TextKey) =>
    unsavedChanges.whenDiscarded(() => {
      setVariant(undefined);
      setRound((n) => n + 1);
      void run(work, done);
    }, 'form');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/necesar">{t('menu.purchaseNeeds')}</Link> › {h.number ?? t('purch.need.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.need.heading', { number: h.number ?? t('purch.need.draft') })}</h1>
          <div className="sub2">
            {isoToRo(h.docDate)} · {t('purch.need.horizon')} {isoToRo(h.horizonDate)} <Pill status={h.status} labels={NEED_STATUS_LABEL} />
          </div>
        </div>
        <div className="actions">
          {draft && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => act(() => needsApi.validateNeed(h.id), 'purch.need.validated')}>
              {t('purch.need.act.validate')}
            </button>
          )}
          {h.status === 3 && (
            <button type="button" className="btn" disabled={busy} onClick={() => act(() => needsApi.ordersFromNeed(h.id), 'purch.need.ordersDone')}>
              {t('purch.need.act.orders')}
            </button>
          )}
          {h.status === 3 && (
            <button type="button" className="btn" disabled={busy} onClick={() => act(() => needsApi.rfqsFromNeed(h.id), 'purch.need.rfqsDone')}>
              {t('purch.need.act.rfqs')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.need.origin')}</th>
              <th>{t('purch.need.item')}</th>
              <th className="num">{t('purch.need.qty')}</th>
              <th>{t('purch.need.supplier')}</th>
              <th className="num">{t('purch.need.price')}</th>
              <th>{t('purch.need.neededBy')}</th>
              <th>{t('purch.need.action')}</th>
              <th>{t('purch.need.open')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id} className={l.id === selected ? 'selected' : undefined} onClick={() => select(l.id)}>
                <td>{l.lineNumber}</td>
                <td>{t(NEED_ORIGIN_LABEL[l.origin] ?? 'purch.need.origin.1')}</td>
                <td>
                  {l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}
                  {l.variantInactive && (
                    <span className="pill warn" title={t('purch.need.variantInactiveHint')}>
                      {' '}
                      {t('purch.need.variantInactive')}
                    </span>
                  )}
                </td>
                <td className="num">
                  {draft ? (
                    <NeedQty key={round} line={l} onSave={(qty) => save(l, { qtyBase: qty }, { qtyBase: decimalOf(qty) })} onRefused={refuse} />
                  ) : (
                    qtyText(l.qtyBase)
                  )}
                </td>
                <td>{l.partnerName ?? '—'}</td>
                <td className="num">{l.unitPrice === null || l.unitPrice === undefined ? '—' : `${moneyText(l.unitPrice)} ${l.currencyCode ?? ''}`}</td>
                <td>{isoToRo(l.neededBy)}</td>
                <td>
                  {draft ? (
                    <select
                      aria-label={t('purch.need.action')}
                      value={l.action}
                      onChange={(e) => void save(l, { action: Number(e.target.value) }, { action: Number(e.target.value) })}
                    >
                      {[1, 2, 3].map((a) => (
                        <option key={a} value={a}>
                          {t(NEED_ACTION_LABEL[a] ?? 'purch.need.action.1')}
                        </option>
                      ))}
                    </select>
                  ) : (
                    t(NEED_ACTION_LABEL[l.action] ?? 'purch.need.action.1')
                  )}
                </td>
                <td>{l.isOpen ? t('purch.need.openYes') : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {line !== undefined && (
        <section className="card">
          <h2>{t('purch.need.why', { line: String(line.lineNumber) })}</h2>
          {line.origin === 2 ? (
            <p>
              {t('purch.need.whyMin', {
                min: qtyText(line.projectedMinQty ?? 0),
                horizon: qtyText(line.projectedAtHorizonQty ?? 0),
                onOrder: qtyText(line.onOrderQty ?? 0),
                threshold: qtyText(line.minQty ?? 0),
                max: line.maxQty === null || line.maxQty === undefined ? '—' : qtyText(line.maxQty),
              })}
            </p>
          ) : (
            <p>{t(line.origin === 3 ? 'purch.need.whyMrp' : 'purch.need.whyRequest')}</p>
          )}
          {draft && (
            <div className="actions">
              <PartnerPicker
                value={line.partnerId === null || line.partnerId === undefined ? undefined : { id: line.partnerId, name: line.partnerName ?? '' }}
                placeholder={t('purch.need.supplier')}
                onChange={(p) =>
                  void save(line, { partnerId: p?.id ?? null, unitPrice: null }, { partnerId: p?.id ?? null, partnerName: p?.name ?? null, unitPrice: null })
                }
              />
            </div>
          )}
          {canCode && (
            <div className="actions">
              <span className="muted small">{t('purch.need.codeHint')}</span>
              <VariantPicker value={variant} onChange={setVariant} />
              <button
                type="button"
                className="btn primary"
                disabled={busy || variant === undefined}
                onClick={() =>
                  void run(
                    () => needsApi.codeNeedLine(line.id, variant?.id ?? 0),
                    'purch.need.coded',
                    () => {
                      setVariant(undefined);
                      guard.markClean();
                    },
                  )
                }
              >
                {t('purch.need.act.code')}
              </button>
            </div>
          )}
          {line.notes !== null && line.notes !== undefined && <p className="muted small">{line.notes}</p>}
        </section>
      )}
    </div>
  );
}

// ---------- Cereri de ofertă (a2-03) ----------

export function RfqsPage() {
  const list = useRfqs();
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Rfq.Manage') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.rfqs')}
      </div>
      <div className="head">
        <h1>{t('menu.rfqs')}</h1>
        {canManage && (
          <Link className="btn primary" to="/achizitii/cereri-oferta/noua">
            {t('purch.form.newRfq')}
          </Link>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rfq.number')}</th>
              <th>{t('purch.rfq.date')}</th>
              <th>{t('purch.rfq.buyer')}</th>
              <th>{t('purch.rfq.due')}</th>
              <th className="num">{t('purch.rfq.lines')}</th>
              <th className="num">{t('purch.rfq.suppliers')}</th>
              <th className="num">{t('purch.rfq.quotes')}</th>
              <th className="num">{t('purch.rfq.value')}</th>
              <th>{t('purch.rfq.status')}</th>
            </tr>
          </thead>
          <tbody>
            {(list.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/achizitii/cereri-oferta/${r.id}`}>{r.number ?? t('purch.rfq.draft')}</Link>
                </td>
                <td>{isoToRo(r.docDate)}</td>
                <td>{r.buyerName}</td>
                <td>{isoToRo(r.responseDueAt)}</td>
                <td className="num">{r.lineCount}</td>
                <td className="num">{r.supplierCount}</td>
                <td className="num">{r.quotationCount}</td>
                <td className="num">{moneyText(r.estimatedValueRon)}</td>
                <td>
                  <Pill status={r.status} labels={RFQ_STATUS_LABEL} />
                </td>
              </tr>
            ))}
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={9} className="muted">
                  {t('purch.rfq.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

/** a2-03: cererea cu liniile, furnizorii invitați și starea fiecăruia, Excelul de răspuns, trimiterea și refuzurile. */
export function RfqPage() {
  const detail = useRfq(validId(useParams().id));
  if (detail.data === undefined)
    return (
      <div className="page">
        <PendingReads reads={[detail]} />
      </div>
    );
  return <RfqBody key={detail.data.header.id} rfq={detail.data} />;
}

function RfqBody({ rfq }: { readonly rfq: RfqDetail }) {
  const { header: h, lines, suppliers } = rfq;
  const quotes = useQuotations(h.id);
  const { error, setError, busy, run: write } = useNeedsAction();
  const file = useDownload();
  const [invite, setInvite] = useState<{ id: number; name: string } | undefined>();
  const guard = useDraftGuard(invite?.id);
  const open = h.status === RfqStatus.draft || h.status === RfqStatus.sent;
  if (!open && invite !== undefined) {
    // Ajustare la randare (UI-19): cererea închisă de altcineva nu mai primește furnizori.
    setInvite(undefined);
  }
  const run: typeof write = (work, done, onDone) => {
    file.setError(undefined);
    return write(work, done, onDone);
  };
  const download = (path: string) => {
    setError(undefined);
    void file.run(() => downloadFile(path), 'purch.rfq.downloaded');
  };
  /** Acțiunile pe cererea salvată: furnizorul ales și neinvitat se pierde numai cu acordul utilizatorului (UI-18). */
  const send = () =>
    unsavedChanges.whenDiscarded(() => {
      setInvite(undefined);
      void run(() => needsApi.sendRfq(h.id), 'purch.rfq.sent');
    }, 'form');
  const cancel = () =>
    unsavedChanges.whenDiscarded(() => {
      const reason = window.prompt(t('purch.rfq.cancelReason'));
      if (reason === null || reason.trim() === '') return;
      const notify = h.status !== RfqStatus.draft && window.confirm(t('purch.rfq.notifySuppliers'));
      setInvite(undefined);
      void run(() => needsApi.cancelRfq(h.id, reason, notify), 'purch.rfq.cancelled');
    }, 'form');
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/cereri-oferta">{t('menu.rfqs')}</Link> › {h.number ?? t('purch.rfq.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.rfq.heading', { number: h.number ?? t('purch.rfq.draft') })}</h1>
          <div className="sub2">
            {h.buyerName} · {t('purch.rfq.due')} {isoToRo(h.responseDueAt)} · {h.transactionCode} <Pill status={h.status} labels={RFQ_STATUS_LABEL} />
          </div>
        </div>
        <div className="actions">
          {open && (
            <button type="button" className="btn primary" disabled={busy} onClick={send}>
              {t('purch.rfq.act.send')}
            </button>
          )}
          {h.status !== RfqStatus.draft && (
            <Link className="btn" to={`/achizitii/cereri-oferta/${String(h.id)}/comparare`}>
              {t('purch.rfq.act.compare')}
            </Link>
          )}
          {open && (
            <button type="button" className="btn danger" disabled={busy} onClick={cancel}>
              {t('purch.rfq.act.cancel')}
            </button>
          )}
        </div>
      </div>
      <ErrorBanner message={error ?? file.error} />
      <section className="card">
        <h2>{t('purch.rfq.lines')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.rfq.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.rfq.qty')}</th>
              <th>{t('purch.rfq.neededBy')}</th>
              <th>{t('purch.rfq.spec')}</th>
              <th className="num">{t('purch.rfq.estimate')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>{l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}</td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td>{l.neededBy === null || l.neededBy === undefined ? '—' : isoToRo(l.neededBy)}</td>
                <td>{l.specification}</td>
                <td className="num">{l.estimatedUnitPriceRon === null || l.estimatedUnitPriceRon === undefined ? '—' : moneyText(l.estimatedUnitPriceRon)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="card">
        <h2>{t('purch.rfq.suppliers')}</h2>
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rfq.supplier')}</th>
              <th>{t('purch.rfq.email')}</th>
              <th>{t('purch.rfq.status')}</th>
              <th>{t('purch.rfq.sentAt')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {suppliers.map((s) => (
              <tr key={s.id}>
                <td>
                  {s.partnerName}
                  {s.isBlocked && <span className="pill bad"> {t('purch.rfq.blocked')}</span>}
                </td>
                <td>{s.contactEmail ?? '—'}</td>
                <td>
                  <span className={s.status === 3 ? 'pill ok' : s.status >= 4 ? 'pill bad' : 'pill warn'}>
                    {t(RFQ_SUPPLIER_LABEL[s.status] ?? 'purch.rfq.supplier.1')}
                  </span>
                  {s.declineReason !== null && s.declineReason !== undefined && <span className="muted small"> {s.declineReason}</span>}
                </td>
                <td>{s.sentAt === null || s.sentAt === undefined ? '—' : new Date(s.sentAt).toLocaleString('ro-RO')}</td>
                <td className="actions">
                  <button
                    type="button"
                    className="btn small"
                    disabled={file.busy}
                    onClick={() => download(`/api/purchasing/rfqs/${String(h.id)}/response-file/${String(s.partnerId)}`)}
                  >
                    {t('purch.rfq.act.excel')}
                  </button>
                  <button
                    type="button"
                    className="btn small"
                    disabled={file.busy}
                    onClick={() => download(`/api/purchasing/rfqs/${String(h.id)}/pdf/${String(s.partnerId)}`)}
                  >
                    {t('purch.rfq.act.pdf')}
                  </button>
                  {h.status === RfqStatus.sent && (s.status === 2 || s.status === 5) && (
                    <button
                      type="button"
                      className="btn small"
                      disabled={busy}
                      onClick={() => {
                        const reason = window.prompt(t('purch.rfq.declineReason'));
                        if (reason !== null && reason.trim() !== '') void run(() => needsApi.declineRfq(h.id, s.partnerId, reason), 'purch.rfq.declined');
                      }}
                    >
                      {t('purch.rfq.act.decline')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {open && (
          <div className="actions">
            <PartnerPicker value={invite} placeholder={t('purch.rfq.invite')} onChange={setInvite} />
            <button
              type="button"
              className="btn"
              disabled={busy || invite === undefined}
              onClick={() =>
                void run(
                  () => needsApi.inviteSupplier(h.id, invite?.id ?? 0, null),
                  'purch.rfq.invited',
                  () => {
                    setInvite(undefined);
                    guard.markClean();
                  },
                )
              }
            >
              {t('purch.rfq.act.invite')}
            </button>
          </div>
        )}
      </section>
      <section className="card">
        <h2>{t('purch.rfq.quotations')}</h2>
        {quotes.isLoadingError && <LoadError message={problemText(quotes.error)} onRetry={() => void quotes.refetch()} />}
        <QuotationTable rows={quotes.data ?? []} />
        {h.status === RfqStatus.sent && <ImportQuotation />}
      </section>
    </div>
  );
}

function QuotationTable({
  rows,
}: {
  readonly rows: readonly {
    id: number;
    number?: string | null;
    partnerName: string;
    version: number;
    quoteDate: string;
    validUntil: string;
    currencyCode: string;
    status: number;
    netAmount: string;
    rfqNumber?: string | null;
  }[];
}) {
  return (
    <table className="simple">
      <thead>
        <tr>
          <th>{t('purch.quote.number')}</th>
          <th>{t('purch.quote.supplier')}</th>
          <th>{t('purch.quote.rfq')}</th>
          <th>{t('purch.quote.version')}</th>
          <th>{t('purch.quote.date')}</th>
          <th>{t('purch.quote.validUntil')}</th>
          <th className="num">{t('purch.quote.net')}</th>
          <th>{t('purch.quote.status')}</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((q) => (
          <tr key={q.id}>
            <td>
              <Link to={`/achizitii/oferte/${String(q.id)}`}>{q.number ?? t('purch.quote.draft')}</Link>
            </td>
            <td>{q.partnerName}</td>
            <td>{q.rfqNumber ?? '—'}</td>
            <td>{q.version}</td>
            <td>{isoToRo(q.quoteDate)}</td>
            <td>{isoToRo(q.validUntil)}</td>
            <td className="num">
              {moneyText(q.netAmount)} {q.currencyCode}
            </td>
            <td>
              <Pill status={q.status} labels={QUOTE_STATUS_LABEL} />
            </td>
          </tr>
        ))}
        {rows.length === 0 && (
          <tr>
            <td colSpan={8} className="muted">
              {t('purch.quote.empty')}
            </td>
          </tr>
        )}
      </tbody>
    </table>
  );
}

/** Importul Excelului de răspuns (A2 4.4 pasul 4): foaia semnată identifică cererea și furnizorul. */
function ImportQuotation() {
  const { error, busy, run } = useNeedsAction();
  const navigate = useNavigate();
  const [replace, setReplace] = useState(false);
  // Raza ecranului: acțiunile cererii de deasupra nu ating importul, deci nu întreabă de el.
  const guard = useDraftGuard(replace, 'page');
  const importFile = async (file: File) => {
    let quotationId = 0;
    const done = await run(
      async () => needsApi.importQuotation(await fileToBase64(file), replace),
      'purch.quote.imported',
      (saved) => {
        quotationId = saved.id;
        guard.markClean();
      },
    );
    if (done === true) void navigate(`/achizitii/oferte/${String(quotationId)}`);
  };
  return (
    <div className="actions">
      {error !== undefined && <ErrorBanner message={error} />}
      <label className="btn">
        {t('purch.quote.act.import')}
        <input
          type="file"
          accept=".xlsx"
          hidden
          disabled={busy}
          onChange={(e) => {
            const file = e.target.files?.[0];
            // Altfel același fișier, corectat și ales din nou după un refuz, nu mai pornește importul.
            e.target.value = '';
            if (file !== undefined) void importFile(file);
          }}
        />
      </label>
      <label className="chip">
        <input type="checkbox" checked={replace} onChange={(e) => setReplace(e.target.checked)} /> {t('purch.quote.replace')}
      </label>
    </div>
  );
}

// ---------- Oferte (a2-04) ----------

export function QuotationsPage() {
  const list = useQuotations(undefined);
  const canManage = useCurrentUser().data?.permissions.includes('Purch.Rfq.Manage') ?? false;
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.quotations')}
      </div>
      <div className="head">
        <h1>{t('menu.quotations')}</h1>
        {canManage && (
          <Link className="btn primary" to="/achizitii/oferte/noua">
            {t('purch.form.newQuotation')}
          </Link>
        )}
      </div>
      <section className="card">
        {list.isError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
        <QuotationTable rows={list.data ?? []} />
        <ImportQuotation />
      </section>
    </div>
  );
}

/** a2-04: oferta furnizorului cu antetul (valabilitate, Incoterm, minim de comandă), liniile legate de cerere și prelungirea valabilității. */
export function QuotationPage() {
  const quotationId = validId(useParams().id);
  const detail = useQuotation(quotationId);
  const { error, busy, run } = useServerAction(needsKeys.all, orderKeys.all, priceKeys.all, trailKeys.all);
  const navigate = useNavigate();
  const canPriceList = useCurrentUser().data?.permissions.includes('Purch.PriceList.Manage') ?? false;
  if (detail.data === undefined)
    return (
      <div className="page">
        <PendingReads reads={[detail]} />
      </div>
    );
  const { header: h, lines } = detail.data;
  const expired = h.validUntil < todayIso();
  const createPriceList = async () => {
    const code = window.prompt(t('purch.quote.priceListCode'));
    if (code === null || code.trim() === '') return;
    const name = t('purch.quote.priceListName', { number: h.number ?? String(h.id), supplier: h.partnerName });
    let listId = 0;
    const done = await run(
      () => needsApi.priceListFromQuotation(h.id, code.trim(), name.slice(0, 200)),
      'purch.quote.priceListCreated',
      (saved) => {
        listId = saved.id;
      },
    );
    if (done === true) void navigate(`/achizitii/furnizori/preturi?lista=${String(listId)}`);
  };
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/oferte">{t('menu.quotations')}</Link> › {h.number ?? t('purch.quote.draft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.quote.heading', { number: h.number ?? t('purch.quote.draft'), supplier: h.partnerName })}</h1>
          <div className="sub2">
            {h.rfqId === null || h.rfqId === undefined ? (
              t('purch.quote.manual')
            ) : (
              <Link to={`/achizitii/cereri-oferta/${String(h.rfqId)}`}>{h.rfqNumber}</Link>
            )}
            {' · '}
            {t('purch.quote.version')} {h.version} · {h.supplierReference ?? '—'} <Pill status={h.status} labels={QUOTE_STATUS_LABEL} />
            {expired && <span className="pill bad"> {t('purch.quote.expired')}</span>}
          </div>
        </div>
        <div className="actions">
          {(h.status === 3 || h.status === 5 || h.status === 6) && (
            <button
              type="button"
              className="btn"
              disabled={busy}
              onClick={() => {
                const until = window.prompt(t('purch.quote.extendUntil'), h.validUntil);
                const reason = until === null ? null : window.prompt(t('purch.quote.extendReason'));
                if (until !== null && reason !== null && reason.trim() !== '')
                  void run(() => needsApi.extendQuotation(h.id, until, reason), 'purch.quote.extended');
              }}
            >
              {t('purch.quote.act.extend')}
            </button>
          )}
          {canPriceList && (h.status === 4 || h.status === 5) && (
            <button type="button" className="btn" disabled={busy} onClick={() => void createPriceList()}>
              {t('purch.quote.act.priceList')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.date')}</span>
            <span className="kpi-value">{isoToRo(h.quoteDate)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.validUntil')}</span>
            <span className="kpi-value">{isoToRo(h.validUntil)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.terms')}</span>
            <span className="kpi-value">
              {h.leadTimeDays ?? '—'} / {h.paymentTermDays ?? '—'} {t('purch.quote.days')}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.freight')}</span>
            <span className="kpi-value">
              {moneyText(h.freightAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.quote.minOrder')}</span>
            <span className="kpi-value">
              {h.minOrderAmount === null || h.minOrderAmount === undefined ? '—' : `${moneyText(h.minOrderAmount)} ${h.currencyCode}`}
            </span>
          </div>
        </div>
        <p className="muted small">
          {[h.incoterm, h.incotermPlace].filter((x) => x !== null && x !== undefined).join(' ')} {h.notes}
        </p>
      </section>
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>#</th>
              <th>{t('purch.quote.item')}</th>
              <th>UM</th>
              <th className="num">{t('purch.quote.qty')}</th>
              <th className="num">{t('purch.quote.minQty')}</th>
              <th className="num">{t('purch.quote.price')}</th>
              <th className="num">{t('purch.quote.discount')}</th>
              <th>{t('purch.quote.lead')}</th>
              <th>{t('purch.quote.decision')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  {l.variantCode === null || l.variantCode === undefined ? <em>{l.description}</em> : `${l.variantCode} · ${l.variantName ?? ''}`}
                  {l.isAlternative && <span className="pill warn"> {t('purch.quote.alternative')}</span>}
                </td>
                <td>{l.uomCode}</td>
                <td className="num">{qtyText(l.qty)}</td>
                <td className="num">{qtyText(l.minQty)}</td>
                <td className="num">
                  {moneyText(l.unitPrice)} {h.currencyCode}
                </td>
                <td className="num">{l.discountPct}%</td>
                <td>{l.leadTimeDays ?? '—'}</td>
                <td>{t(`purch.quote.decision.${String(l.decision)}` as Parameters<typeof t>[0])}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}

// ---------- Comparare și atribuire (a2-05) ----------

/** a2-05: un rând pe linia cererii, o coloană pe ofertă, prețul comparabil în lei; bifarea recalculează transportul, salvarea atribuie, apoi CF-OF. */
export function QuotationComparisonPage() {
  const rfqId = validId(useParams().id);
  const saved = useComparison(rfqId, undefined);
  if (saved.data === undefined)
    return (
      <div className="page">
        <PendingReads reads={[saved]} />
      </div>
    );
  return <ComparisonBody key={saved.data.rfqId} base={saved.data} />;
}

/** Ofertele alese pe fiecare linie a cererii: un câmp pe linie, ca liniile neatinse să ia atribuirea recitită. */
const byRfqLine = (comparison: Comparison, awards: readonly AwardInput[]): Readonly<Record<string, readonly AwardInput[]>> =>
  Object.fromEntries(comparison.lines.map((l) => [l.rfqLineId, awards.filter((a) => a.rfqLineId === l.rfqLineId)]));

function ComparisonBody({ base }: { readonly base: Comparison }) {
  const queryClient = useQueryClient();
  const rfq = useRfq(base.rfqId);
  const status = rfq.data?.header.status;
  const awarded = status === RfqStatus.awarded;
  const editable = status === undefined || status === RfqStatus.sent || awarded;
  const savedAwards = savedSelection(base);
  const { draft, isDirty, isChanged, set, saved, reset } = useMergedDraft(byRfqLine(base, savedAwards), null, undefined, editable);
  // Cât nu e nimic atribuit, se propune cea mai bună ofertă; propunerea nu e o alegere, deci o ofertă nouă o poate schimba.
  const proposed = byRfqLine(base, savedAwards.length === 0 ? bestSelection(base) : []);
  const chosenOn = (rfqLineId: number) => {
    const own = draft[rfqLineId] ?? [];
    return own.length > 0 ? own : (proposed[rfqLineId] ?? []);
  };
  const choose = (rfqLineId: number, next: readonly AwardInput[]) =>
    set({ [rfqLineId]: JSON.stringify(next) === JSON.stringify(proposed[rfqLineId]) ? [] : next });
  const [thank, setThank] = useState(false);
  const guard = useDraftGuard(thank && !awarded);
  const chosen = base.lines.flatMap((l) => chosenOn(l.rfqLineId));
  const shown = useComparison(base.rfqId, isDirty ? chosen : undefined);
  const { error, setError, busy, run } = useNeedsAction();
  useConflictError(isChanged, setError);
  // Recalcularea eșuată lasă pe ecran compararea salvată, cu alegerile făcute.
  const data = shown.data ?? base;
  const save = () => {
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () => needsApi.saveAward(base.rfqId, chosen, thank && !awarded),
      'purch.cmp.saved',
      (answer) => {
        saved(draft);
        setThank(false);
        guard.markClean();
        // Răspunsul e compararea cu atribuirea salvată: dacă recitirea eșuează, totalurile sunt totuși cele noi.
        queryClient.setQueryData([...needsKeys.comparison(base.rfqId), null], answer);
      },
    );
  };
  /** Comenzile pleacă din atribuirea salvată: alegerile nesalvate se pierd numai cu acordul utilizatorului (UI-18). */
  const createOrders = () =>
    unsavedChanges.whenDiscarded(() => {
      reset();
      void run(() => needsApi.ordersFromAward(base.rfqId), 'purch.cmp.ordersDone');
    }, 'form');
  const savings =
    data.incumbentValueRon === null || data.incumbentValueRon === undefined ? null : subtractDecimals(data.incumbentValueRon, data.awardedValueRon);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/cereri-oferta">{t('menu.rfqs')}</Link> ›{' '}
        <Link to={`/achizitii/cereri-oferta/${String(data.rfqId)}`}>{data.number}</Link> › {t('purch.cmp.title')}
      </div>
      <div className="head">
        <h1>{t('purch.cmp.heading', { number: data.number ?? '' })}</h1>
        <div className="actions">
          {!awarded && (
            <label className="check">
              <input type="checkbox" checked={thank} onChange={(e) => setThank(e.target.checked)} /> {t('purch.cmp.thankRejected')}
            </label>
          )}
          <button type="button" className="btn primary" disabled={busy || !editable || chosen.length === 0} onClick={save}>
            {t('purch.cmp.act.save')}
          </button>
          {awarded && (
            <button type="button" className="btn" disabled={busy} onClick={createOrders}>
              {t('purch.cmp.act.orders')}
            </button>
          )}
        </div>
      </div>
      {error !== undefined && <ErrorBanner message={error} />}
      {rfq.isLoadingError && <LoadError message={problemText(rfq.error)} onRetry={() => void rfq.refetch()} />}
      {shown.isLoadingError && <LoadError message={problemText(shown.error)} onRetry={() => void shown.refetch()} />}
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.total')}</span>
            <span className="kpi-value">{moneyText(data.awardedValueRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.incumbent')}</span>
            <span className="kpi-value">
              {data.incumbentValueRon === null || data.incumbentValueRon === undefined ? '—' : moneyText(data.incumbentValueRon)}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.savings')}</span>
            <span className="kpi-value">{savings === null ? '—' : moneyText(savings)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.cmp.basis')}</span>
            <span className="kpi-value">{t(data.basis === 2 ? 'purch.cmp.basis.2' : 'purch.cmp.basis.1')}</span>
          </div>
        </div>
        <table className="simple compare">
          <thead>
            <tr>
              <th>{t('purch.cmp.line')}</th>
              {data.suppliers.map((s) => (
                <th key={s.quotationId} className={s.isExpired ? 'muted' : undefined}>
                  {s.partnerName}
                  <div className="muted small">
                    {s.number} · {s.currencyCode}
                    {Number(s.rate) === 1 ? '' : ` × ${s.rate}`} · {s.leadTimeDays ?? '—'}/{s.paymentTermDays ?? '—'} {t('purch.quote.days')} ·{' '}
                    {t('purch.cmp.rating')} {s.ratingScore}
                  </div>
                </th>
              ))}
              <th>{t('purch.cmp.reason')}</th>
            </tr>
          </thead>
          <tbody>
            {data.lines.map((l) => {
              const pickRow = chosen.find((c) => c.rfqLineId === l.rfqLineId);
              return (
                <tr key={l.rfqLineId}>
                  <td>
                    {l.lineNumber}. {l.label}
                    <div className="muted small">
                      {qtyText(l.qty)} · {t('purch.cmp.quotes', { count: String(l.quotesReceived) })}
                    </div>
                  </td>
                  {data.suppliers.map((s) => {
                    const c = l.candidates.filter((x) => x.quotationId === s.quotationId);
                    return (
                      <td key={s.quotationId} className="num">
                        {c.map((x) => (
                          <label key={x.quotationLineId} className={x.isBest ? 'best' : x.isExpired ? 'muted' : undefined}>
                            <input
                              type="radio"
                              name={`line-${String(l.rfqLineId)}`}
                              disabled={x.isExpired || !editable}
                              checked={pickRow?.quotationLineId === x.quotationLineId}
                              onChange={() => choose(l.rfqLineId, pick(chosenOn(l.rfqLineId), l, x.quotationLineId))}
                            />{' '}
                            {moneyText(x.comparablePriceRon)}
                            {x.isAlternative && ` (${t('purch.quote.alternative')})`}
                            {x.score !== null && x.score !== undefined && <span className="muted small"> · {x.score}</span>}
                          </label>
                        ))}
                        {c.length === 0 && '—'}
                      </td>
                    );
                  })}
                  <td>
                    <input
                      type="text"
                      aria-label={t('purch.cmp.reason')}
                      value={pickRow?.reason ?? ''}
                      disabled={pickRow === undefined || !editable}
                      onChange={(e) =>
                        choose(
                          l.rfqLineId,
                          chosenOn(l.rfqLineId).map((s) => ({ ...s, reason: e.target.value === '' ? null : e.target.value })),
                        )
                      }
                    />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        <p className="muted small">{t('purch.cmp.hint')}</p>
      </section>
    </div>
  );
}

// ---------- Reguli de aprobare (a2-06) ----------

const DOCUMENT_TYPES = [
  { code: 'PurchaseRequest', label: 'purch.rules.requests' },
  { code: 'PurchaseOrder', label: 'purch.rules.orders' },
] as const;

/** a2-06: regulile de aprobare pe niveluri, pentru referate și comenzi (pragul, baza, aprobatorul, minimul de aprobatori). */
export function ApprovalRulesPage() {
  const [documentType, setDocumentType] = useState<string>('PurchaseRequest');
  const rules = useApprovalRules(documentType);
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.approvalRules')}
      </div>
      <div className="head">
        <h1>{t('menu.approvalRules')}</h1>
        <div className="actions">
          {DOCUMENT_TYPES.map((d) => (
            <button
              key={d.code}
              type="button"
              className={d.code === documentType ? 'btn primary' : 'btn'}
              onClick={() => {
                if (d.code !== documentType) unsavedChanges.whenDiscarded(() => setDocumentType(d.code), 'form');
              }}
            >
              {t(d.label)}
            </button>
          ))}
        </div>
      </div>
      {/* Salvarea înlocuiește tot setul: fără regulile citite nu se poate adăuga sau salva nimic. */}
      {rules.data === undefined ? (
        rules.isError ? (
          <LoadError message={problemText(rules.error)} onRetry={() => void rules.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )
      ) : (
        <RulesForm key={documentType} documentType={documentType} rules={rules.data} readAt={rules.dataUpdatedAt} />
      )}
    </div>
  );
}

function RulesForm({ documentType, rules, readAt }: { readonly documentType: string; readonly rules: readonly ApprovalRule[]; readonly readAt: number }) {
  const options = useApproverOptions();
  const { error, setError, busy, run } = useNeedsAction();
  const read: readonly ApprovalRuleInput[] = rules.map((r) => ({
    level: r.level,
    thresholdRon: decimalText(r.thresholdRon),
    basis: r.basis,
    costCenterId: r.costCenterId ?? null,
    approverKind: r.approverKind,
    approverRoleId: r.approverRoleId ?? null,
    minApprovers: r.minApprovers,
    userIds: r.users.map((u) => u.userId),
  }));
  const { draft, isDirty, isChanged, set, saved } = useMergedDraft({ rows: read }, null, undefined, true, readAt);
  useConflictError(isChanged, setError);
  const { rows } = draft;
  const setRows = (next: readonly ApprovalRuleInput[]) => set({ rows: next });
  const problems = ruleProblems(rows);
  /** Salvarea înlocuiește tot setul, deci regulile schimbate între timp de altcineva s-ar șterge. */
  const save = () => {
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () =>
        needsApi.saveRules(
          documentType,
          rows.map((r) => ({ ...r, thresholdRon: decimalForApi(r.thresholdRon) })),
        ),
      'purch.rules.saved',
      () => saved(draft),
    );
  };
  const update = (i: number, change: Partial<ApprovalRuleInput>) => setRows(rows.map((r, k) => (k === i ? { ...r, ...change } : r)));
  const userName = (id: number) =>
    options.data?.users.find((u) => u.userId === id)?.userName ?? rules.flatMap((r) => r.users).find((u) => u.userId === id)?.userName ?? `#${String(id)}`;
  return (
    <>
      {error !== undefined && <ErrorBanner message={error} />}
      {options.isError && <LoadError message={problemText(options.error)} onRetry={() => void options.refetch()} />}
      <section className="card">
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.rules.level')}</th>
              <th className="num">{t('purch.rules.threshold')}</th>
              <th>{t('purch.rules.kind')}</th>
              <th>{t('purch.rules.approver')}</th>
              <th className="num">{t('purch.rules.min')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => {
              const p = problems.get(i);
              const users = r.userIds ?? [];
              return (
                <tr key={`${String(i)}-${String(r.costCenterId ?? 0)}`} className={p === undefined ? '' : 'invalid'}>
                  <td>
                    <input
                      type="number"
                      className="num"
                      min={1}
                      max={3}
                      aria-label={t('purch.rules.level')}
                      aria-invalid={p?.has('level') === true}
                      value={r.level}
                      onChange={(e) => update(i, { level: Number(e.target.value) })}
                    />
                    {r.costCenterId !== null && r.costCenterId !== undefined && <span className="muted small"> · {t('purch.rules.costCenter')}</span>}
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      aria-label={t('purch.rules.threshold')}
                      aria-invalid={p?.has('threshold') === true}
                      value={r.thresholdRon}
                      onChange={(e) => update(i, { thresholdRon: e.target.value })}
                    />
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      aria-label={t('purch.rules.kind')}
                      value={r.approverKind}
                      onChange={(e) => update(i, { approverKind: Number(e.target.value), approverRoleId: null, userIds: [] })}
                    >
                      {APPROVER_KINDS.map((k) => (
                        <option key={k} value={k}>
                          {t(`purch.rules.kind.${String(k)}` as TextKey)}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td>
                    {r.approverKind === 1 && (
                      <select
                        className="cell-input"
                        aria-label={t('purch.rules.role')}
                        aria-invalid={p?.has('role') === true}
                        value={r.approverRoleId ?? ''}
                        onChange={(e) => update(i, { approverRoleId: e.target.value === '' ? null : Number(e.target.value) })}
                      >
                        <option value="">—</option>
                        {(options.data?.roles ?? []).map((o) => (
                          <option key={o.id} value={o.id}>
                            {o.name}
                          </option>
                        ))}
                      </select>
                    )}
                    {r.approverKind === 2 && (
                      <div className="chips">
                        {users.map((id) => (
                          <span key={id} className="chip">
                            {userName(id)}{' '}
                            <button
                              type="button"
                              className="icon-btn"
                              aria-label={t('purch.rules.removeUser', { name: userName(id) })}
                              onClick={() => update(i, { userIds: users.filter((x) => x !== id) })}
                            >
                              ×
                            </button>
                          </span>
                        ))}
                        <select
                          className="cell-input"
                          aria-label={t('purch.rules.addUser')}
                          aria-invalid={p?.has('users') === true}
                          value=""
                          onChange={(e) => {
                            if (e.target.value !== '') update(i, { userIds: [...users, Number(e.target.value)] });
                          }}
                        >
                          <option value="">{t('purch.rules.addUser')}</option>
                          {(options.data?.users ?? [])
                            .filter((u) => !users.includes(u.userId))
                            .map((u) => (
                              <option key={u.userId} value={u.userId}>
                                {u.userName}
                              </option>
                            ))}
                        </select>
                      </div>
                    )}
                    {r.approverKind === 3 && <span className="muted small">{t('purch.rules.costCenterHint')}</span>}
                  </td>
                  <td className="num">
                    <input
                      type="number"
                      className="num"
                      min={1}
                      aria-label={t('purch.rules.min')}
                      aria-invalid={p?.has('min') === true || p?.has('users') === true}
                      value={r.minApprovers}
                      onChange={(e) => update(i, { minApprovers: Number(e.target.value) })}
                    />
                  </td>
                  <td>
                    <button type="button" className="btn small" onClick={() => setRows(rows.filter((_, k) => k !== i))}>
                      {t('purch.rules.remove')}
                    </button>
                  </td>
                </tr>
              );
            })}
            {rows.length === 0 && (
              <tr>
                <td colSpan={6} className="muted">
                  {t('purch.rules.empty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
        {problems.size > 0 && (
          <p className="field-error" role="alert">
            {t('purch.rules.invalid')}
          </p>
        )}
        <div className="actions">
          <button type="button" className="btn" onClick={() => setRows([...rows, newRule(rows)])}>
            {t('purch.rules.add')}
          </button>
          <button type="button" className="btn primary" disabled={busy || !isDirty || problems.size > 0} onClick={save}>
            {t('purch.rules.save')}
          </button>
        </div>
        <p className="muted small">{t('purch.rules.hint')}</p>
      </section>
    </>
  );
}
