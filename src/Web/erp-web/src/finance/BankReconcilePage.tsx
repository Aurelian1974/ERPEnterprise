import { useCallback, useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { useOutletContext, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap, withoutRows } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useDraftGuard } from '../components/useDraftGuard';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import {
  bankApi,
  bankKeys,
  filterLines,
  LineStatus,
  lineStatusLabel,
  lineStatusPill,
  remainder,
  useBankAccounts,
  useBankLine,
  useBankReconciliation,
  type BankLineDetail,
  type BankReconciliation,
  type LineFilter,
} from './bankApi';
import { formatAmount } from './cashApi';
import { InvoiceSelect, invoiceRef } from './InvoicePicker';
import { Role, settlementKeys, useOpenItems } from './settlementApi';
import { orderConfirmations, orderWarnings } from './paymentWarnings';
import { confirmingWarnings } from '../components/confirmingWarnings';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';
import { useRereadOnRefusal } from '../components/useRereadOnRefusal';
import { decimalForApi } from '../format/typedNumber';
import { decimalText } from '../format/money';

const lineFilters: readonly { readonly value: LineFilter; readonly label: Parameters<typeof t>[0] }[] = [
  { value: 'all', label: 'bank.filter.all' },
  { value: 'in', label: 'bank.filter.in' },
  { value: 'out', label: 'bank.filter.out' },
  { value: 'proposed', label: 'bank.filter.proposed' },
  { value: 'unmatched', label: 'bank.filter.unmatched' },
  { value: 'explained', label: 'bank.filter.explained' },
];

/** „OP nou” creeaza ordinul, il valideaza si valideaza linia, deci cere toate drepturile lor (UI-07). */
const newOrderRights = ['Fin.PaymentOrder.Create', 'Fin.PaymentOrder.Validate', 'Fin.BankStatement.Validate'];

interface PartDraft {
  readonly operationTypeId: number;
  readonly amount: string;
  readonly counterTreasuryAccountId: number | null;
  readonly note: string;
  readonly paymentOrderId: number | null;
  readonly settlementRef: string | null;
}

/** O parte din tabel: cheia ei rămâne la ștergerea alteia, ca factura aleasă pe rând să nu treacă la alt câmp. */
interface PartRow extends PartDraft {
  readonly key: number;
}

/**
 * Bancă › Extras de cont (02.02, F2 4.4; macheta f2-02): în antet soldul din extras, OP-urile neconfirmate și soldul scriptic; în stânga
 * liniile nevalidate ale contului (filtre, bifare) și OP-urile de confirmat; în dreapta linia aleasă: datele băncii, propunerile, editorul
 * de părți cu restul de explicat, „De clarificat (473)”, „Ține minte”; jos „Validează selecția” (F9). Space bifează, ↑↓ linia următoare.
 */
export function BankReconcilePage() {
  const user = useOutletContext<CurrentUser>();
  const [params, setParams] = useSearchParams();
  const accounts = useBankAccounts();
  const bankAccounts = useMemo(() => (accounts.data ?? []).filter((a) => a.kind === 1), [accounts.data]);
  const fromUrl = Number(params.get('cont'));
  const account = Number.isInteger(fromUrl) && fromUrl > 0 ? fromUrl : bankAccounts[0]?.id;
  const screen = useBankReconciliation(account);
  const [filter, setFilter] = useState<LineFilter>('all');
  const [marked, setChecked] = useState<ReadonlySet<number>>(new Set());
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const data = screen.data;
  // Contează numai bifele care se văd și se pot scoate: linia între timp validată sau rămasă fără explicație nu mai e bifată.
  const checked = useMemo<ReadonlySet<number>>(
    () => new Set((data?.lines ?? []).filter((l) => marked.has(l.id) && l.matchStatus === LineStatus.Explained).map((l) => l.id)),
    [data, marked],
  );
  // Bifele țin de tot ecranul: trecerea la altă linie nu întreabă de ele, plecarea de pe ecran da (UI-18).
  useDraftGuard(checked, 'page');
  const lines = useMemo(() => (data === undefined ? [] : filterLines(data.lines, filter)), [data, filter]);
  const {
    current,
    select,
    set: setSelected,
  } = useGuardedSelection(
    // Cât se încarcă alt cont, liniile celui dinainte rămân pe ecran, dar fișa lor nu.
    useMemo(() => (screen.isPlaceholderData ? [] : lines.map((l) => l.id)), [lines, screen.isPlaceholderData]),
  );
  // Contul se schimbă și din adresă („Înapoi”, link din meniu): bifele și linia aleasă sunt ale contului dinainte (UI-19).
  const [openAccount, setOpenAccount] = useState(account);
  if (openAccount !== account) {
    setOpenAccount(account);
    setChecked(new Set());
    setSelected(undefined);
  }

  const exclusive = useExclusive();
  const refresh = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: bankKeys.all });
  }, [queryClient]);

  const validate = useMemo(
    () =>
      exclusive(
        async () => {
          if (data === undefined) return;
          const chosen = data.lines.filter((l) => checked.has(l.id));
          if (chosen.length === 0) return;
          try {
            const results = await bankApi.validate(chosen.map((l) => ({ id: l.id, rowVersion: l.rowVersion })));
            const refused = results.filter((r) => !r.validated);
            notify(t('bank.validated', { count: results.length - refused.length }));
            if (refused.length > 0) {
              const name = (id: number) => {
                const l = data.lines.find((x) => x.id === id);
                return l === undefined ? String(id) : `${isoToRo(l.bookingDate)} ${formatAmount(l.amount)}`;
              };
              notify(t('bank.refusedLines', { count: refused.length, details: refused.map((r) => `${name(r.id)}: ${r.message ?? ''}`).join('; ') }), 'error');
            }
            setChecked(new Set());
            await refresh();
          } catch (e) {
            notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
          }
        },
        // Linia deschisă se validează cum e salvată: explicația ei nesalvată s-ar pierde (UI-18).
        () => (current !== undefined && checked.has(current) ? 'form' : undefined),
      ),
    [checked, current, data, exclusive, notify, refresh],
  );

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'F9') {
        e.preventDefault();
        void validate();
        return;
      }
      const target = e.target as HTMLElement | null;
      if (target !== null && ['INPUT', 'SELECT', 'TEXTAREA', 'BUTTON'].includes(target.tagName)) return;
      const index = lines.findIndex((l) => l.id === current);
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        const next = lines[Math.min(Math.max(index + (e.key === 'ArrowDown' ? 1 : -1), 0), lines.length - 1)];
        if (next !== undefined) void select(next.id);
      } else if (e.key === ' ' && current !== undefined) {
        e.preventDefault();
        setChecked((set) => toggle(set, current));
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [current, lines, select, validate]);

  // Potrivirea rescrie liniile neexplicate, deci și pe cea deschisă.
  const match = exclusive(async () => {
    if (account === undefined) return;
    try {
      const result = await bankApi.autoMatch(account);
      notify(t('bank.matched', { explained: result.explained, validated: result.autoValidated }));
      await refresh();
    } catch (e) {
      notify(e instanceof Error ? e.message : t('common.notSaved'), 'error');
    }
  }, 'form');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.finance')} › {t('menu.bank')} › {t('menu.bankReconcile')}
      </div>
      <div className="head">
        <div>
          <h1>{t('bank.reconcile.title')}</h1>
          <div className="sub2">{t('bank.reconcile.subtitle')}</div>
        </div>
        <div className="actions">
          {user.permissions.includes('Fin.BankStatement.Reconcile') && (
            <button type="button" className="btn ghost" onClick={() => void match()}>
              <RefreshCw size={14} aria-hidden="true" /> {t('bank.runMatching')}
            </button>
          )}
        </div>
      </div>
      {bankAccounts.length === 0 && accounts.data !== undefined ? (
        <p className="muted">{t('bank.noAccounts')}</p>
      ) : (
        <>
          <section className="card cash-summary bank-summary" aria-label={t('bank.reconcile.title')}>
            <label className="cash-pick">
              {t('bank.account')}
              <select
                className="cell-input"
                value={account ?? ''}
                onChange={(e) => {
                  const cont = e.target.value;
                  void unsavedChanges.confirmDiscard().then((discard) => {
                    if (discard) setParams({ cont });
                  });
                }}
              >
                {bankAccounts.map((a) => (
                  <option key={a.id} value={a.id}>{`${a.code} · ${a.name}`}</option>
                ))}
              </select>
            </label>
            {data !== undefined && <Summary data={data} />}
          </section>
          {screen.isError && <LoadError message={screen.error.message} onRetry={() => void screen.refetch()} />}
          {data !== undefined && (
            <div className="split cash-document bank-split">
              <section className="card" aria-label={t('bank.openLines')}>
                <div className="chips-row" role="group" aria-label={t('bank.filter.label')}>
                  {lineFilters.map((f) => (
                    <button
                      key={f.value}
                      type="button"
                      className={filter === f.value ? 'chip on' : 'chip'}
                      aria-pressed={filter === f.value}
                      onClick={() => setFilter(f.value)}
                    >
                      {t(f.label)}
                    </button>
                  ))}
                </div>
                {lines.length === 0 ? (
                  <p className="muted">{t('bank.noOpenLines')}</p>
                ) : (
                  <table className="partner-list cash-list" aria-busy={screen.isFetching}>
                    <thead>
                      <tr>
                        <th scope="col">
                          <span className="sr-only">{t('bank.select')}</span>
                        </th>
                        <th scope="col">{t('bank.col.date')}</th>
                        <th scope="col">{t('bank.col.counterparty')}</th>
                        <th scope="col" className="num">
                          {t('bank.col.amount')}
                        </th>
                        <th scope="col">{t('bank.col.status')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {lines.map((l) => (
                        <tr
                          key={l.id}
                          className={l.id === current ? 'selected' : undefined}
                          onClick={() => !screen.isPlaceholderData && void select(l.id)}
                          aria-selected={l.id === current}
                        >
                          <td>
                            <input
                              type="checkbox"
                              checked={checked.has(l.id)}
                              aria-label={t('bank.select')}
                              disabled={l.matchStatus !== LineStatus.Explained}
                              onChange={() => setChecked((set) => toggle(set, l.id))}
                            />
                          </td>
                          <td className="small">{isoToRo(l.bookingDate)}</td>
                          <td>
                            <strong>{l.partnerName ?? l.counterpartyName ?? '—'}</strong>
                            <div className="mono small">{l.remittanceInfo}</div>
                          </td>
                          <td className={l.amount.startsWith('-') ? 'num neg' : 'num pos'}>{formatAmount(l.amount)}</td>
                          <td>
                            <span className={lineStatusPill(l.matchStatus)}>{t(lineStatusLabel(l.matchStatus))}</span>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
                <h2 className="section-title">{t('bank.unconfirmedOrders')}</h2>
                {data.unconfirmedOrders.length === 0 ? (
                  <p className="muted">{t('bank.noUnconfirmed')}</p>
                ) : (
                  <table className="partner-list cash-list">
                    <tbody>
                      {data.unconfirmedOrders.map((o) => (
                        <tr key={o.id}>
                          <td className="small">{isoToRo(o.documentDate)}</td>
                          <td>
                            <strong>{o.number}</strong> · {o.beneficiaryName}
                            <div className="muted small">
                              {o.batchNumber == null
                                ? t(o.isApproved ? 'bank.order.approved' : 'bank.order.awaitingApproval')
                                : t('bank.order.inBatch', { batch: o.batchNumber })}
                            </div>
                          </td>
                          <td className="num neg">{formatAmount(o.amount)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
                <div className="muted small footer-hint">
                  {t('bank.keys')} · {t('bank.selectedCount', { count: checked.size })}
                </div>
              </section>
              <aside className="card cash-side">
                {current === undefined ? (
                  <p className="muted">{t('bank.pickLine')}</p>
                ) : (
                  <LinePanel
                    key={`${account ?? 0}-${current}`}
                    id={current}
                    data={data}
                    canReconcile={user.permissions.includes('Fin.BankStatement.Reconcile')}
                    canOrder={newOrderRights.every((right) => user.permissions.includes(right))}
                    onChanged={refresh}
                  />
                )}
                <div className="actions">
                  <button
                    type="button"
                    className="btn primary"
                    disabled={checked.size === 0 || !user.permissions.includes('Fin.BankStatement.Validate')}
                    onClick={() => void validate()}
                  >
                    {t('bank.validateSelection')} <kbd>F9</kbd>
                  </button>
                </div>
              </aside>
            </div>
          )}
        </>
      )}
    </div>
  );
}

function toggle(set: ReadonlySet<number>, id: number): ReadonlySet<number> {
  const next = new Set(set);
  if (next.has(id)) next.delete(id);
  else next.add(id);
  return next;
}

function Summary({ data }: { readonly data: BankReconciliation }) {
  return (
    <>
      <div className="cash-stat">
        <span className="label">{t('bank.statement')}</span>
        <strong>{data.statementNo == null ? '—' : `nr. ${data.statementNo} · ${data.statementDate == null ? '' : isoToRo(data.statementDate)}`}</strong>
      </div>
      <div className="cash-stat">
        <span className="label">{t('bank.statementBalance')}</span>
        <strong>{formatAmount(data.statementBalance)}</strong>
      </div>
      <div className="cash-stat out">
        <span className="label">{t('bank.unconfirmed')}</span>
        <strong>{formatAmount(data.unconfirmedAmount)}</strong>
      </div>
      <div className="cash-stat current">
        <span className="label">{t('bank.bookBalance')}</span>
        <strong>{formatAmount(data.bookBalance)}</strong>
      </div>
      <div className="muted small">{t('bank.openLineCount', { count: data.openLineCount })}</div>
    </>
  );
}

function LinePanel({
  id,
  data,
  canReconcile,
  canOrder,
  onChanged,
}: {
  readonly id: number;
  readonly data: BankReconciliation;
  readonly canReconcile: boolean;
  readonly canOrder: boolean;
  readonly onChanged: () => Promise<void>;
}) {
  const line = useBankLine(id);
  const [isOrdering, setIsOrdering] = useState(false);
  // Refuzul ordinului nou se tine aici: cand linia a fost explicata intre timp de altcineva, formularul lui nu mai ramane pe ecran.
  const [orderError, setOrderError] = useState<string | undefined>();
  const detail = line.data;
  if (detail === undefined) {
    return line.isError ? (
      <LoadError message={line.error.message} onRetry={() => void line.refetch()} />
    ) : (
      <p role="status" className="muted">
        {t('app.loading')}
      </p>
    );
  }
  const supplierType = data.operationTypes.find((ty) => ty.code === 'PLATA-FURNIZOR');
  const isOrderable =
    canReconcile &&
    canOrder &&
    detail.amount.startsWith('-') &&
    detail.matchStatus !== LineStatus.Explained &&
    detail.matchStatus !== LineStatus.Validated &&
    detail.partnerId != null;
  // Linia explicata intre timp inchide formularul de tot: daca redevine nepotrivita, el nu se redeschide singur.
  if (isOrdering && !isOrderable) {
    setIsOrdering(false);
  }
  if (isOrdering && isOrderable && supplierType !== undefined && detail.partnerId != null) {
    return (
      <NewOrderForm
        key={detail.partnerId}
        line={detail}
        partnerId={detail.partnerId}
        typeId={supplierType.id}
        accountId={data.treasuryAccountId}
        error={orderError}
        onError={setOrderError}
        onDone={onChanged}
        onClose={() => {
          setOrderError(undefined);
          setIsOrdering(false);
        }}
      />
    );
  }
  return (
    <>
      <ErrorBanner message={orderError} />
      <LineEditor
        key={detail.rowVersion}
        line={detail}
        data={data}
        canReconcile={canReconcile}
        // Refuzul ordinului tine pana la urmatoarea scriere reusita sau pana la un alt ordin.
        onChanged={async () => {
          setOrderError(undefined);
          await onChanged();
        }}
        // Ordinul nou inlocuieste explicatia liniei, deci si pe cea nesalvata.
        onNewOrder={
          isOrderable
            ? () =>
                unsavedChanges.whenDiscarded(() => {
                  setOrderError(undefined);
                  setIsOrdering(true);
                }, 'form')
            : undefined
        }
      />
    </>
  );
}

/** Linia de extras cum a venit de la banca: suma, contrapartida, starea si detaliile platii. */
function LineHead({ line }: { readonly line: BankLineDetail }) {
  return (
    <>
      <h2>
        {`${formatAmount(line.amount)} ${line.currencyCode}`} · {line.partnerName ?? line.counterpartyName ?? '—'}{' '}
        <span className={lineStatusPill(line.matchStatus)}>{t(lineStatusLabel(line.matchStatus))}</span>
      </h2>
      <p className="muted small">
        {t('bank.bankData', { date: isoToRo(line.bookingDate), reference: line.bankReference })}
        {line.counterpartyIban == null ? '' : ` · IBAN ${line.counterpartyIban}`}
      </p>
      <p className="mono small">{line.remittanceInfo}</p>
    </>
  );
}

function LineEditor({
  line,
  data,
  canReconcile,
  onChanged,
  onNewOrder,
}: {
  readonly line: BankLineDetail;
  readonly data: BankReconciliation;
  readonly canReconcile: boolean;
  readonly onChanged: () => Promise<void>;
  /** Deschide „OP nou”; lipseste cand din linie nu se poate face un ordin. */
  readonly onNewOrder: (() => void) | undefined;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [parts, setParts] = useState<PartRow[]>(() =>
    line.parts.map((p, index) => ({
      key: index,
      operationTypeId: p.operationTypeId,
      amount: decimalText(p.amount),
      counterTreasuryAccountId: p.counterTreasuryAccountId ?? null,
      note: p.note ?? '',
      paymentOrderId: p.paymentOrderId ?? null,
      settlementRef: p.settlementRef ?? null,
    })),
  );
  const [remember, setRemember] = useState(false);
  const guard = useDraftGuard([parts, remember]);
  const [error, setError] = useState<string | undefined>();
  const incoming = !line.amount.startsWith('-');
  const types = data.operationTypes.filter((ty) => ty.direction === 3 || ty.direction === (incoming ? 1 : 2));
  const typeById = new Map(data.operationTypes.map((ty) => [ty.id, ty]));
  const rest = remainder(line.amount, parts);
  const locked = line.matchStatus === LineStatus.Validated || !canReconcile;

  const save = exclusive(async (draft: readonly PartDraft[]) => {
    setError(undefined);
    try {
      await bankApi.explain(
        line.id,
        draft.map((p) => ({
          operationTypeId: p.operationTypeId,
          amount: decimalForApi(p.amount),
          partnerId: typeById.get(p.operationTypeId)?.requiresPartner ? (line.partnerId ?? null) : null,
          employeeId: null,
          settlementRef: p.settlementRef,
          cashDocumentId: null,
          counterTreasuryAccountId: p.counterTreasuryAccountId,
          budgetObligationRef: null,
          costCenterId: null,
          projectId: null,
          note: p.note.trim() === '' ? null : p.note.trim(),
          paymentOrderId: p.paymentOrderId,
          cardSettlementExpectedId: null,
        })),
        line.rowVersion,
      );
      guard.markClean();
      if (remember && draft.length === 1) {
        await bankApi.remember(line.id);
      }
      notify(t('common.saved'));
      await queryClient.invalidateQueries({ queryKey: bankKeys.line(line.id) });
      await onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : t('common.notSaved'));
    }
  });

  const unknownType = data.operationTypes.find((ty) => ty.code === 'BANK-NEIDENTIFICAT');
  const supplierType = data.operationTypes.find((ty) => ty.code === 'PLATA-FURNIZOR');
  const update = (index: number, patch: Partial<PartDraft>) => setParts(parts.map((p, i) => (i === index ? { ...p, ...patch } : p)));

  return (
    <div className="bank-line">
      <LineHead line={line} />

      {(line.suggestions ?? []).length > 0 && (
        <>
          <h3 className="section-title">{t('bank.suggestions')}</h3>
          {(line.suggestions ?? []).map((s, index) => (
            <div key={`${s.paymentOrderId ?? index}`} className="suggestion">
              <span className="pill info">{`${s.score}%`}</span>
              <span>
                {s.description} · {formatAmount(s.amount)}
              </span>
              {!locked && supplierType !== undefined && s.paymentOrderId != null && (
                <button
                  type="button"
                  className="btn ghost small"
                  onClick={() =>
                    void save([
                      {
                        operationTypeId: supplierType.id,
                        amount: decimalText(line.amount),
                        counterTreasuryAccountId: null,
                        note: '',
                        paymentOrderId: s.paymentOrderId ?? null,
                        settlementRef: null,
                      },
                    ])
                  }
                >
                  {t('bank.accept')}
                </button>
              )}
            </div>
          ))}
        </>
      )}

      <h3 className="section-title">{t('bank.parts')}</h3>
      <table className="partner-list">
        <thead>
          <tr>
            <th scope="col">{t('bank.col.type')}</th>
            <th scope="col">{t('bank.col.detail')}</th>
            <th scope="col" className="num">
              {t('bank.col.amount')}
            </th>
            <th scope="col">
              <span className="sr-only">{t('bank.removePart')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {parts.map((p, index) => {
            const type = typeById.get(p.operationTypeId);
            return (
              <tr key={p.key}>
                <td>
                  <select
                    className="cell-input"
                    value={p.operationTypeId}
                    disabled={locked}
                    aria-label={t('bank.col.type')}
                    onChange={(e) => update(index, { operationTypeId: Number(e.target.value) })}
                  >
                    {(type === undefined || types.includes(type) ? types : [type, ...types]).map((ty) => (
                      <option key={ty.id} value={ty.id}>
                        {ty.name}
                      </option>
                    ))}
                  </select>
                </td>
                <td>
                  {type?.requiresCounterAccount ? (
                    <select
                      className="cell-input"
                      value={p.counterTreasuryAccountId ?? ''}
                      disabled={locked}
                      aria-label={t('bank.counterAccount')}
                      onChange={(e) => update(index, { counterTreasuryAccountId: e.target.value === '' ? null : Number(e.target.value) })}
                    >
                      <option value="">{t('bank.counterAccount')}</option>
                      {data.accounts
                        .filter((a) => a.id !== data.treasuryAccountId)
                        .map((a) => (
                          <option key={a.id} value={a.id}>
                            {a.code}
                          </option>
                        ))}
                    </select>
                  ) : type?.requiresPartner ? (
                    <>
                      <span className="small">{line.partnerName ?? t('bank.noPartner')}</span>
                      {incoming && p.settlementRef?.startsWith('EF:') === true && (
                        <span className="muted small">{t('bank.collectsPaper', { id: p.settlementRef?.slice(3) ?? '' })}</span>
                      )}
                      {incoming && line.partnerId != null && p.settlementRef?.startsWith('EF:') !== true && (
                        <InvoiceSelect
                          value={p.settlementRef}
                          partnerId={line.partnerId}
                          role={Role.Customer}
                          label={t('order.col.invoice')}
                          disabled={locked}
                          saved={line.parts}
                          onChange={(value) => update(index, { settlementRef: value })}
                        />
                      )}
                    </>
                  ) : (
                    <input
                      className="cell-input"
                      value={p.note}
                      disabled={locked}
                      aria-label={t('bank.note')}
                      placeholder={t('bank.note')}
                      onChange={(e) => update(index, { note: e.target.value })}
                    />
                  )}
                  {p.paymentOrderId != null && <div className="muted small">{t('bank.confirmsOrder', { id: p.paymentOrderId })}</div>}
                </td>
                <td>
                  <input
                    className="cell-input num"
                    value={p.amount}
                    disabled={locked}
                    aria-label={t('bank.col.amount')}
                    onChange={(e) => update(index, { amount: e.target.value })}
                  />
                </td>
                <td>
                  {!locked && (
                    <button
                      type="button"
                      className="btn ghost small"
                      aria-label={t('bank.removePart')}
                      onClick={() => setParts(parts.filter((_, i) => i !== index))}
                    >
                      ×
                    </button>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {!locked && (
        <div className="row-between">
          <button
            type="button"
            className="btn ghost small"
            disabled={types.length === 0}
            onClick={() =>
              setParts([
                ...parts,
                {
                  key: Math.max(-1, ...parts.map((p) => p.key)) + 1,
                  operationTypeId: types[0]?.id ?? 0,
                  amount: decimalText(rest),
                  counterTreasuryAccountId: null,
                  note: '',
                  paymentOrderId: null,
                  settlementRef: null,
                },
              ])
            }
          >
            {t('bank.newPart')}
          </button>
          <span className="small">
            {t('bank.remainder')} <strong className={rest === '0.00' ? 'pos' : 'neg'}>{formatAmount(rest)}</strong>
          </span>
        </div>
      )}
      {!locked && (
        <label className="check">
          <input type="checkbox" checked={remember} disabled={parts.length !== 1} onChange={(e) => setRemember(e.target.checked)} />
          {t('bank.remember')}
        </label>
      )}
      <ErrorBanner message={error} />
      {!locked && (
        <div className="actions">
          {unknownType !== undefined && (
            <button
              type="button"
              className="btn ghost"
              onClick={() =>
                void save([
                  {
                    operationTypeId: unknownType.id,
                    amount: decimalText(line.amount),
                    counterTreasuryAccountId: null,
                    note: t('bank.toClarify'),
                    paymentOrderId: null,
                    settlementRef: null,
                  },
                ])
              }
            >
              {t('bank.toClarifyButton')}
            </button>
          )}
          {supplierType !== undefined && onNewOrder !== undefined && (
            <button type="button" className="btn ghost" onClick={onNewOrder}>
              {t('bank.newOrder')}
            </button>
          )}
          <button type="button" className="btn primary" disabled={parts.length > 0 && rest !== '0.00'} onClick={() => void save(parts)}>
            {t('bank.saveExplanation')}
          </button>
        </div>
      )}
    </div>
  );
}

/** Cat tine referinta unei linii de ordin (`SettlementRef`); si numerele recunoscute, scrise ca „OI:id”, trebuie sa incapa. */
const refLength = 100;

/**
 * „OP nou” din linie (F2 4.2a): ordinul precompletat din linie, legat de factura platita, validat si confirmat in acelasi pas. Factura se alege din cele
 * deschise ale furnizorului, ca plata s-o stinga si ca o factura aflata pe un ordin in ciorna sa fie refuzata (R245); una inca neinregistrata se scrie.
 */
function NewOrderForm({
  line,
  partnerId,
  typeId,
  accountId,
  error,
  onError,
  onDone,
  onClose,
}: {
  readonly line: BankLineDetail;
  readonly partnerId: number;
  readonly typeId: number;
  readonly accountId: number;
  readonly error: string | undefined;
  readonly onError: (message: string | undefined) => void;
  readonly onDone: () => Promise<void>;
  readonly onClose: () => void;
}) {
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const invoices = useOpenItems(partnerId, true, Role.Supplier);
  // Lista reconcilierii se reciteste cu linia: altfel stanga ar arata-o nepotrivita, iar dreapta explicata.
  const rereadOnRefusal = useRereadOnRefusal(bankKeys.line(line.id), bankKeys.reconciliation(accountId), settlementKeys.partner(partnerId));
  const [invoice, setInvoice] = useState<string | null>(null);
  const [number, setNumber] = useState('');
  const guard = useDraftGuard([invoice, number.trim()]);
  const create = exclusive(async () => {
    const typed = invoice === null ? invoiceRef(number, invoices.data ?? []) : { ref: invoice };
    if ('ambiguous' in typed) {
      onError(t('bank.newOrder.ambiguous', { number: typed.ambiguous }));
      return;
    }
    const settlementRef = typed.ref;
    if (settlementRef === '' || settlementRef.length > refLength) {
      onError(settlementRef === '' ? t('bank.newOrder.missing') : t('bank.newOrder.tooMany'));
      return;
    }
    onError(undefined);
    try {
      await rereadOnRefusal(() =>
        confirmingWarnings(orderWarnings(), async (confirmed) =>
          unwrap(
            await api.POST('/api/finance/bank-statement-lines/{id}/payment-order', {
              params: { path: { id: line.id } },
              body: {
                bankStatementLineId: line.id,
                lineRowVersion: line.rowVersion,
                purpose: 1,
                partnerId,
                employeeId: null,
                partnerBankAccountId: null,
                beneficiaryFiscalCode: null,
                budgetObligationRef: null,
                lines: [{ operationTypeId: typeId, amount: line.amount.slice(1), settlementRef, costCenterId: null, projectId: null }],
                ...orderConfirmations(confirmed),
              },
            }),
          ),
        ),
      );
      guard.markClean();
      notify(t('bank.newOrder.done'));
      await onDone();
      onClose();
    } catch (e) {
      // Ordinul are o singură linie, făcută din linia de extras: pe ecran nu e niciun rând cu număr.
      const shown = withoutRows(e);
      onError(shown instanceof Error ? shown.message : t('common.notSaved'));
    }
  });
  return (
    <div className="bank-line">
      <LineHead line={line} />
      <h3 className="section-title">{t('bank.newOrder')}</h3>
      {invoices.isError && <LoadError message={invoices.error.message} onRetry={() => void invoices.refetch()} />}
      <div className="order-from-invoices">
        <label>
          {t('bank.newOrder.invoice')}
          <InvoiceSelect
            value={invoice}
            partnerId={partnerId}
            role={Role.Supplier}
            label={t('bank.newOrder.invoice')}
            emptyText={t('bank.newOrder.notListed')}
            onChange={setInvoice}
          />
        </label>
        {invoice === null && (
          <label>
            {t('bank.newOrder.number')}
            <input className="cell-input" value={number} maxLength={refLength} onChange={(e) => setNumber(e.target.value)} />
          </label>
        )}
      </div>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
        {/* Pana nu se citesc facturile deschise, un numar scris nu se poate recunoaste. */}
        <button type="button" className="btn primary" disabled={invoices.data === undefined} onClick={() => void create()}>
          {t('bank.newOrder.create')}
        </button>
      </div>
    </div>
  );
}
