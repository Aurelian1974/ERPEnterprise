import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { formatDate, todayIso } from '../format/date';
import { decimalText, quantityText } from '../format/money';
import { t, type TextKey } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import { PdfButton } from './PdfButton';
import { RecoveryEditor } from './RecoveryParts';
import { useInUseItems } from './inUseApi';
import {
  bookOf,
  chargeDecisionPath,
  contractMismatches,
  DISPOSAL_DOCUMENT_TYPE,
  hasImputedCharge,
  TO_IN_USE_CAUSES,
  disposalApi,
  disposalErrors,
  disposalKeys,
  emptyCharge,
  hasCondition,
  isManualKind,
  MANUAL_KINDS,
  needsApproval,
  SHORTAGE_TREATMENTS,
  useDisposal,
  useDisposals,
  type ChargeDraft,
  type Disposal,
  type DisposalCharge,
  type DisposalDraft,
  type DisposalMemberDraft,
  type ManualKind,
} from './disposalsApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const kindKey = (kind: string) => `fa.imf.kind.${kind}` as TextKey;
const CREATE = 'FixedAssets.Disposal.Create';
const APPROVE = 'FixedAssets.Disposal.Approve';
const VALIDATE = 'FixedAssets.Disposal.Validate';
const REVERSE = 'FixedAssets.Disposal.Reverse';
const TRANSACTION_CODES: Record<ManualKind, string> = { SCRAP: 'IMF-CAS', DONATION: 'IMF-DON', CONTRIBUTION: 'IMF-APT', SHORTAGE: 'IMF-LIP', TO_OB: 'IMF-OB' };
const treatmentKey = (treatment: number) => `fa.imf.treatment.${String(treatment)}` as TextKey;

/**
 * Mijloace fixe › Ieșiri (m5-03, pașii M5.1, M5.2): casarea cu comisia și aprobarea șefului administrativ; la validare ieșirea scrie cota lunii, scoate fișele
 * din evidență (starea „Ieșită”) și dă nota „6811 = 28xx”, „28xx = 21x”, „6583 = 21x”, „105 = 1175”; materialele recuperate intră în stoc (NIR-REC, „3xx = 7588”).
 * Procesul-verbal de scoatere din funcțiune (14-2-3/aA) se tipărește din document. Vânzarea pornește din factură (M5.3). Donația („6582 = 21x”, marcată
 * eventual sponsorizare) și aportul (titlurile 26x la valoarea de aport, diferența pe 768 sau 668) au beneficiarul și contractul, fără comisie (M5.5).
 * Lipsa (m5-04, M5.6): fiecare fișă e imputată (angajatul sau terțul, cel puțin valoarea netă, fără TVA: „4282”/„461” = „7581”), neimputabilă sau
 * acoperită de asigurare; evenimentul semnalează ajustarea TVA dedus și cheltuiala nedeductibilă.
 */
export function DisposalsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const newKind = params.get('nou');
  const creating: ManualKind | undefined = newKind === '1' ? 'SCRAP' : newKind !== null && isManualKind(newKind) ? newKind : undefined;
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useDisposals(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canCreate = permissions.includes(CREATE);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faDisposals')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faDisposals')}</h1>
          <div className="sub2">{t('fa.imf.subtitle')}</div>
        </div>
        {canCreate && (
          <div className="actions">
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: 'SHORTAGE' })}>
              {t('fa.imf.newShortage')}
            </button>
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: 'DONATION' })}>
              {t('fa.imf.newDonation')}
            </button>
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: 'CONTRIBUTION' })}>
              {t('fa.imf.newContribution')}
            </button>
            <button type="button" className="btn ghost" onClick={() => setParams({ nou: 'TO_OB' })}>
              {t('fa.imf.newToInventoryObject')}
            </button>
            <button type="button" className="btn primary" onClick={() => setParams({ nou: 'SCRAP' })}>
              {t('fa.imf.newScrap')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faDisposals')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.imf.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col" className="num">
                    {t('fa.imf.net')}
                  </th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((x) => {
                  const current = x.id === selected;
                  return (
                    <tr key={x.id} className={current ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={current ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(x.id) });
                          }}
                        >
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {t(kindKey(x.disposalKind))} · {dateText(x.documentDate)} · {t('fa.pif.assets', { count: x.assetCount })}
                          {x.reasonName == null ? '' : ` · ${x.reasonName}`}
                          {x.status === 1 && needsApproval(x.disposalKind) ? ` · ${t(x.approvedAt == null ? 'fa.imf.unapproved' : 'fa.imf.approved')}` : ''}
                        </div>
                      </td>
                      <td className="num">{money(x.netValue)}</td>
                      <td>
                        <span className={operationPill(x.status)}>{t(operationStatusKey(x.status))}</span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {options.data === undefined ? (
            options.isError ? (
              <LoadError message={t('app.loadError')} onRetry={options.refetch} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : creating !== undefined && canCreate ? (
            <DisposalForm key={`new-${creating}`} kind={creating} options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <DisposalPanel key={selected} id={selected} options={options.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function DisposalPanel({ id, options, permissions }: { readonly id: number; readonly options: DocumentOptions; readonly permissions: readonly string[] }) {
  const doc = useDisposal(id);
  if (doc.data === undefined) {
    return doc.isError ? (
      <LoadError message={doc.error.message} onRetry={() => void doc.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = doc.data;
  const kind = isManualKind(data.disposalKind) ? data.disposalKind : undefined;
  const canSave = permissions.includes(CREATE) && kind !== undefined;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {t(kindKey(data.disposalKind))} · {dateText(data.documentDate)}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
            {data.partnerName == null ? '' : ` · ${data.partnerName}`}
            {data.contractRef == null ? '' : ` · ${data.contractRef}`}
            {data.toInUseCause == null ? '' : ` · ${t(`fa.imf.toInUseCause.${String(data.toInUseCause)}` as TextKey)}`}
            {data.inUseIssueId == null ? '' : ` · `}
            {data.inUseIssueId != null && (
              <Link to={`/mijloace-fixe/dare-folosinta?id=${data.inUseIssueId}`}>{data.inUseIssueNumber ?? t('fa.imf.inUseIssue')}</Link>
            )}
            {data.isSponsorship ? ` · ${t('fa.imf.sponsorship')}` : ''}
            {data.investmentAccountCode == null ? '' : ` · ${t('fa.imf.investmentAccount')} ${data.investmentAccountCode}`}
            {data.sourceDocumentType === 'Sales.Invoice' && data.sourceDocumentId != null && (
              <>
                {' '}
                · <Link to={`/vanzari/facturi/${data.sourceDocumentId}`}>{data.notes ?? t('fa.imf.fromInvoice')}</Link>
              </>
            )}
          </div>
          {needsApproval(data.disposalKind) && (
            <div className="muted small">
              {data.approvedAt == null
                ? t('fa.imf.unapproved')
                : t('fa.imf.approvedBy', { name: data.approvedByName ?? '—', date: formatDate(new Date(data.approvedAt)) })}
            </div>
          )}
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      <DisposalValues document={data} />
      {data.status !== 1 && <Charges document={data} />}
      {data.status === 1 && kind !== undefined ? (
        <DisposalForm key={data.rowVersion} kind={kind} document={data} options={options} canSave={canSave} onSaved={() => undefined} />
      ) : (
        <>
          <Committee document={data} />
          <Recoveries document={data} />
        </>
      )}
      <DisposalActions document={data} permissions={permissions} />
    </div>
  );
}

/** Tratamentul fișelor lipsă pe documentul validat: imputarea (persoana, suma, scadența, actul) sau tratamentul. */
function Charges({ document }: { readonly document: Disposal }) {
  const charges = document.charges ?? [];
  if (charges.length === 0) return null;
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.open.col.InventoryNumber')}</th>
          <th scope="col">{t('fa.imf.treatment')}</th>
          <th scope="col">{t('fa.imf.chargePerson')}</th>
          <th scope="col">{t('fa.imf.chargeAmount')}</th>
          <th scope="col">{t('fa.imf.chargeDue')}</th>
          <th scope="col">{t('fa.imf.chargeDecision')}</th>
        </tr>
      </thead>
      <tbody>
        {charges.map((c) => (
          <tr key={c.assetId}>
            <td className="mono">{document.lines.find((l) => l.assetId === c.assetId)?.inventoryNumber ?? ''}</td>
            <td>
              {t(treatmentKey(c.treatment))}
              {c.isCalamity === true ? ` · ${t('fa.imf.calamity')}` : ''}
            </td>
            <td>{c.employeeName ?? c.partnerName ?? '—'}</td>
            <td className="num">{c.amount == null ? '—' : money(c.amount)}</td>
            <td>{c.dueDate == null ? '—' : dateText(c.dueDate)}</td>
            <td>{c.decisionRef ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Valorile la ieșire pe fișă: brutul, amortizarea cumulată (din care cota lunii ieșirii), deprecierea, valoarea netă BOOK și TAX. */
function DisposalValues({ document }: { readonly document: Disposal }) {
  if (document.books.length === 0) {
    return null;
  }
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.asset.col.asset')}</th>
            <th scope="col" className="num">
              {t('fa.mvm.gross')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.accumulated')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.exitRate')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.impairment')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.netBook')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.netTax')}
            </th>
          </tr>
        </thead>
        <tbody>
          {document.lines.map((l) => {
            const book = bookOf(document.books, l.id, 'BOOK');
            const tax = bookOf(document.books, l.id, 'TAX');
            return (
              <tr key={l.id}>
                <td>
                  <Link to={`/mijloace-fixe/fise?id=${String(l.assetId)}`}>
                    <span className="mono">{l.inventoryNumber}</span> {l.assetName}
                  </Link>
                  {l.parentInventoryNumber != null && <div className="muted small">{t('fa.imf.componentOf', { number: l.parentInventoryNumber })}</div>}
                </td>
                <td className="num">{money(book?.grossValue)}</td>
                <td className="num">{money(book?.accumulatedDepreciation)}</td>
                <td className="num">{money(book?.exitDepreciation)}</td>
                <td className="num">{money(book?.impairment)}</td>
                <td className="num">{money(book?.netValue)}</td>
                <td className="num">{money(tax?.netValue)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="muted small">{t(document.status === 1 ? 'fa.imf.estimateHint' : 'fa.imf.postedHint', { net: money(document.bookNetValue) })}</p>
      {document.disposalKind === 'DONATION' &&
        ((numbers) =>
          numbers.length > 0 && (
            <p className="field-error" role="status">
              {t('fa.imf.contractValueDiffers', { numbers: numbers.join(', ') })}
            </p>
          ))(contractMismatches(document.lines, document.books))}
    </>
  );
}

function Committee({ document }: { readonly document: Disposal }) {
  if (document.members.length === 0) {
    return null;
  }
  return (
    <p className="muted small">
      {t('fa.pif.committee')}: {document.members.map((m) => `${m.employeeName}${m.isChairman ? ` (${t('fa.pif.chairman')})` : ''}`).join(', ')}
    </p>
  );
}

/** Materialele recuperate ale unei casări validate sau stornate, cu intrarea NIR-REC. */
function Recoveries({ document }: { readonly document: Disposal }) {
  if (document.recoveries.length === 0) {
    return null;
  }
  return (
    <>
      <h3>{t('fa.imf.recoveries')}</h3>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('fa.imf.material')}</th>
            <th scope="col" className="num">
              {t('fa.imf.qty')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.unitPrice')}
            </th>
            <th scope="col" className="num">
              {t('fa.imf.amount')}
            </th>
          </tr>
        </thead>
        <tbody>
          {document.recoveries.map((r) => (
            <tr key={r.id}>
              <td>
                <span className="mono">{r.variantCode}</span> {r.variantName}
              </td>
              <td className="num">
                {quantityText(r.qty)} {r.uomCode}
              </td>
              <td className="num">{quantityText(r.unitPrice)}</td>
              <td className="num">{money(r.amount)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {document.recoveryStockNumber != null && <p className="muted small">{t('fa.imf.recoveryDocument', { number: document.recoveryStockNumber })}</p>}
      {document.recoveryStockDocumentId != null && document.recoveryStockNumber == null && <p className="banner info small">{t('fa.imf.recoveryPending')}</p>}
    </>
  );
}

const chargeOf = (c: DisposalCharge | undefined): ChargeDraft =>
  c === undefined
    ? emptyCharge
    : {
        treatment: c.treatment,
        employeeId: c.employeeId ?? null,
        partner: c.partnerId == null ? null : { id: c.partnerId, name: c.partnerName ?? '' },
        amount: c.amount == null ? '' : decimalText(c.amount),
        dueDate: c.dueDate ?? '',
        decisionRef: c.decisionRef ?? '',
        isCalamity: c.isCalamity ?? false,
      };

const draftOf = (kind: ManualKind, document: Disposal | undefined): DisposalDraft => ({
  kind,
  transactionTypeId: document?.transactionTypeId ?? null,
  date: document?.documentDate ?? todayIso(),
  reasonId: document?.reasonId ?? null,
  notes: document?.notes ?? '',
  partner: document?.partnerId == null ? null : { id: document.partnerId, name: document.partnerName ?? '' },
  contractRef: document?.contractRef ?? '',
  isSponsorship: document?.isSponsorship ?? false,
  investmentAccountCode: document?.investmentAccountCode ?? '',
  toInUseCause: document?.toInUseCause ?? null,
  assets: (document?.lines ?? [])
    .filter((l) => l.parentLineId == null)
    .map((l) => ({
      id: l.assetId,
      inventoryNumber: l.inventoryNumber,
      name: l.assetName,
      incomeAmount: l.incomeAmount == null ? '' : decimalText(l.incomeAmount),
      conditionNote: l.conditionNote ?? '',
      contractValue: l.contractValue == null ? '' : decimalText(l.contractValue),
      charge: chargeOf(document?.charges?.find((c) => c.assetId === l.assetId)),
      inUseItem: ((x) => (x === undefined ? null : { id: x.itemId, label: `${x.itemCode} · ${x.itemName}` }))(
        document?.inUseItems?.find((i) => i.assetId === l.assetId),
      ),
    })),
  members: (document?.members ?? []).map((m) => ({ employeeId: m.employeeId, isChairman: m.isChairman, role: m.role ?? '' })),
  warehouseId: document?.recoveryWarehouseId ?? null,
  recoveries: (document?.recoveries ?? []).map((r) => ({
    itemVariantId: r.itemVariantId,
    label: `${r.variantCode} · ${r.variantName}`,
    uomCode: r.uomCode,
    qty: decimalText(r.qty),
    unitPrice: decimalText(r.unitPrice),
  })),
});

/**
 * Ciorna ieșirii manuale: data, motivul, fișele (componentele active se adaugă la salvare); la casare comisia și materialele recuperate, la donație și
 * aport beneficiarul și contractul, la aport contul titlurilor și valoarea de aport a fiecărei fișe.
 */
function DisposalForm({
  kind,
  document,
  options,
  canSave,
  onSaved,
}: {
  readonly kind: ManualKind;
  readonly document?: Disposal;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const scrap = kind === 'SCRAP';
  const withPartner = kind === 'DONATION' || kind === 'CONTRIBUTION';
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === DISPOSAL_DOCUMENT_TYPE && x.behavior === MANUAL_KINDS[kind]),
    [options, kind],
  );
  const reasons = useMemo(
    () => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === (scrap ? 4 : 3) && (r.isActive || r.id === document?.reasonId)),
    [options, document, scrap],
  );
  const baseline = useMemo(() => draftOf(kind, document), [kind, document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const errors = disposalErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);

  const guarded = async (work: () => Promise<void>) => {
    setError(undefined);
    setBusy(true);
    try {
      await work();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const addAsset = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(search.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      if (!draft.assets.some((a) => a.id === exact.id)) {
        setDraft({
          ...draft,
          assets: [
            ...draft.assets,
            { id: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name, incomeAmount: '', charge: emptyCharge, inUseItem: null },
          ],
        });
      }
      setSearch('');
    });

  const setCharge = (assetId: number, patch: Partial<ChargeDraft>) =>
    setDraft({ ...draft, assets: draft.assets.map((a) => (a.id === assetId ? { ...a, charge: { ...a.charge, ...patch } } : a)) });

  const setMember = (index: number, patch: Partial<DisposalMemberDraft>) =>
    setDraft({
      ...draft,
      members: draft.members.map((m, i) => (i === index ? { ...m, ...patch } : patch.isChairman === true ? { ...m, isChairman: false } : m)),
    });

  const save = () =>
    guarded(async () => {
      const saved =
        document === undefined
          ? await disposalApi.create({ ...draft, transactionTypeId: transaction?.id ?? null })
          : await disposalApi.save(document.id, draft, document.rowVersion);
      markClean();
      await queryClient.invalidateQueries({ queryKey: disposalKeys.all });
      notify(t('fa.doc.saved'));
      onSaved(saved.id);
    });

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.imf.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.imf.date')} />
          </label>
          <label className="stacked">
            {t('fa.mvm.reason')}
            <select className="cell-input" value={draft.reasonId ?? ''} onChange={(e) => setDraft({ ...draft, reasonId: idOf(e.target.value) })}>
              <option value="">—</option>
              {reasons.map((r) => (
                <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>
              ))}
            </select>
          </label>
        </div>
        {withPartner && (
          <div className="cols3">
            <div className="stacked">
              {t(kind === 'DONATION' ? 'fa.imf.beneficiary' : 'fa.imf.investee')}
              <PartnerPicker
                value={draft.partner ?? undefined}
                placeholder={t('fa.imf.partnerSearch')}
                onChange={(p) => setDraft({ ...draft, partner: p ?? null })}
              />
            </div>
            <label className="stacked">
              {t(kind === 'DONATION' ? 'fa.imf.contract' : 'fa.imf.contributionAct')}
              <input className="cell-input" value={draft.contractRef} maxLength={100} onChange={(e) => setDraft({ ...draft, contractRef: e.target.value })} />
            </label>
            {kind === 'DONATION' ? (
              <label className="check inline">
                <input type="checkbox" checked={draft.isSponsorship} onChange={(e) => setDraft({ ...draft, isSponsorship: e.target.checked })} />
                {t('fa.imf.sponsorship')}
              </label>
            ) : (
              <label className="stacked">
                {t('fa.imf.investmentAccount')}
                <input
                  className="cell-input mono"
                  value={draft.investmentAccountCode}
                  maxLength={20}
                  placeholder="265"
                  onChange={(e) => setDraft({ ...draft, investmentAccountCode: e.target.value })}
                />
              </label>
            )}
          </div>
        )}
        {withPartner && <p className="muted small">{t(kind === 'DONATION' ? 'fa.imf.donationHint' : 'fa.imf.contributionHint')}</p>}
        {kind === 'TO_OB' && (
          <div className="cols3">
            <label className="stacked">
              {t('fa.imf.toInUseCause')}
              <select
                className="cell-input"
                value={draft.toInUseCause ?? ''}
                onChange={(e) => setDraft({ ...draft, toInUseCause: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('fa.imf.toInUseCause.choose')}</option>
                {TO_IN_USE_CAUSES.map((c) => (
                  <option key={c} value={c}>
                    {t(`fa.imf.toInUseCause.${String(c)}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.imf.decision')}
              <input className="cell-input" value={draft.contractRef} maxLength={100} onChange={(e) => setDraft({ ...draft, contractRef: e.target.value })} />
            </label>
          </div>
        )}
        {kind === 'TO_OB' && <p className="muted small">{t('fa.imf.toInventoryObjectHint')}</p>}
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.est.lines')}</legend>
        {canSave && (
          <div className="cols3">
            <label className="stacked">
              {t('fa.bmf.byNumber')}
              <input
                className="cell-input mono"
                value={search}
                maxLength={30}
                onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && search.trim() !== '') {
                    e.preventDefault();
                    void addAsset();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addAsset()}>
                {t('fa.bmf.addAsset')}
              </button>
            </div>
          </div>
        )}
        {draft.assets.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.assets.length > 0 && (
          <table className="simple">
            <tbody>
              {draft.assets.map((a) => (
                <tr key={a.id}>
                  <td>
                    <span className="mono">{a.inventoryNumber}</span> {a.name}
                  </td>
                  {kind === 'TO_OB' && (
                    <td>
                      <InUseItemSelect
                        value={a.inUseItem}
                        label={`${t('fa.imf.inUseItem')} ${a.inventoryNumber}`}
                        onChange={(item) => setDraft({ ...draft, assets: draft.assets.map((x) => (x.id === a.id ? { ...x, inUseItem: item } : x)) })}
                      />
                    </td>
                  )}
                  {hasCondition(kind) && (
                    <td>
                      <input
                        className="cell-input"
                        value={a.conditionNote ?? ''}
                        maxLength={500}
                        disabled={!canSave}
                        aria-label={`${t('fa.imf.condition')} ${a.inventoryNumber}`}
                        placeholder={t('fa.imf.condition')}
                        onChange={(e) => setDraft({ ...draft, assets: draft.assets.map((x) => (x.id === a.id ? { ...x, conditionNote: e.target.value } : x)) })}
                      />
                    </td>
                  )}
                  {kind === 'DONATION' && (
                    <td>
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={a.contractValue ?? ''}
                        aria-label={`${t('fa.imf.contractValue')} ${a.inventoryNumber}`}
                        placeholder={t('fa.imf.contractValue')}
                        onChange={(e) => setDraft({ ...draft, assets: draft.assets.map((x) => (x.id === a.id ? { ...x, contractValue: e.target.value } : x)) })}
                      />
                    </td>
                  )}
                  {kind === 'CONTRIBUTION' && (
                    <td>
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={a.incomeAmount}
                        aria-label={`${t('fa.imf.contributionValue')} ${a.inventoryNumber}`}
                        placeholder={t('fa.imf.contributionValue')}
                        onChange={(e) => setDraft({ ...draft, assets: draft.assets.map((x) => (x.id === a.id ? { ...x, incomeAmount: e.target.value } : x)) })}
                      />
                    </td>
                  )}
                  <td>
                    <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, assets: draft.assets.filter((x) => x.id !== a.id) })}>
                      {t('fa.bmf.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {kind === 'SHORTAGE' &&
          draft.assets.map((a) => (
            <fieldset key={a.id} className="sub">
              <legend>
                <span className="mono">{a.inventoryNumber}</span> {a.name}
              </legend>
              <div className="cols3">
                <label className="stacked">
                  {t('fa.imf.treatment')}
                  <select className="cell-input" value={a.charge.treatment} onChange={(e) => setCharge(a.id, { treatment: Number(e.target.value) })}>
                    <option value={0}>{t('common.select')}</option>
                    {SHORTAGE_TREATMENTS.map((x) => (
                      <option key={x} value={x}>
                        {t(treatmentKey(x))}
                      </option>
                    ))}
                  </select>
                </label>
                {a.charge.treatment === 2 && (
                  <label className="check inline">
                    <input type="checkbox" checked={a.charge.isCalamity} onChange={(e) => setCharge(a.id, { isCalamity: e.target.checked })} />
                    {t('fa.imf.calamity')}
                  </label>
                )}
                {a.charge.treatment === 1 && (
                  <>
                    <label className="stacked">
                      {t('fa.imf.chargeEmployee')}
                      <select
                        className="cell-input"
                        value={a.charge.employeeId ?? ''}
                        onChange={(e) => setCharge(a.id, { employeeId: idOf(e.target.value), partner: e.target.value === '' ? a.charge.partner : null })}
                      >
                        <option value="">—</option>
                        {options.lookups.employees.map((e) => (
                          <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                        ))}
                      </select>
                    </label>
                    <div className="stacked">
                      {t('fa.imf.chargeThirdParty')}
                      <PartnerPicker
                        value={a.charge.partner ?? undefined}
                        placeholder={t('fa.imf.partnerSearch')}
                        onChange={(p) => setCharge(a.id, { partner: p ?? null, employeeId: p === undefined ? a.charge.employeeId : null })}
                      />
                    </div>
                    <label className="stacked">
                      {t('fa.imf.chargeAmount')}
                      <input
                        className="cell-input num"
                        inputMode="decimal"
                        value={a.charge.amount}
                        onChange={(e) => setCharge(a.id, { amount: e.target.value })}
                      />
                    </label>
                    <label className="stacked">
                      {t('fa.imf.chargeDue')}
                      <DateInput value={a.charge.dueDate} onChange={(value) => setCharge(a.id, { dueDate: value })} aria-label={t('fa.imf.chargeDue')} />
                    </label>
                    <label className="stacked">
                      {t('fa.imf.chargeDecision')}
                      <input
                        className="cell-input"
                        value={a.charge.decisionRef}
                        maxLength={100}
                        onChange={(e) => setCharge(a.id, { decisionRef: e.target.value })}
                      />
                    </label>
                  </>
                )}
              </div>
            </fieldset>
          ))}
        {kind === 'SHORTAGE' && <p className="muted small">{t('fa.imf.shortageHint')}</p>}
        <p className="muted small">{t('fa.imf.linesHint')}</p>
      </fieldset>
      {(scrap || kind === 'TO_OB') && (
        <>
          <fieldset disabled={!canSave}>
            <legend>{t('fa.pif.committee')}</legend>
            {draft.members.length === 0 && <p className="muted small">{t('fa.pif.noMembers')}</p>}
            {draft.members.map((m, i) => (
              <div key={i} className="cols3">
                <label className="stacked">
                  {t('fa.pif.member')}
                  <select
                    className="cell-input"
                    value={m.employeeId ?? ''}
                    onChange={(e) => setMember(i, { employeeId: e.target.value === '' ? null : Number(e.target.value) })}
                  >
                    <option value="">{t('common.select')}</option>
                    {options.lookups.employees.map((e) => (
                      <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                    ))}
                  </select>
                </label>
                <label className="stacked">
                  {t('fa.pif.role')}
                  <input className="cell-input" value={m.role} maxLength={100} onChange={(e) => setMember(i, { role: e.target.value })} />
                </label>
                <div className="stacked">
                  <label className="check inline">
                    <input type="radio" name="fa-imf-chairman" checked={m.isChairman} onChange={() => setMember(i, { isChairman: true })} />
                    {t('fa.pif.chairman')}
                  </label>
                  <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, members: draft.members.filter((_, j) => j !== i) })}>
                    {t('fa.pif.removeMember')}
                  </button>
                </div>
              </div>
            ))}
            {canSave && (
              <button
                type="button"
                className="btn ghost"
                onClick={() => setDraft({ ...draft, members: [...draft.members, { employeeId: null, isChairman: draft.members.length === 0, role: '' }] })}
              >
                {t('fa.pif.addMember')}
              </button>
            )}
          </fieldset>
          {scrap && (
            <RecoveryEditor
              canSave={canSave}
              value={draft}
              onChange={(next) => setDraft({ ...draft, warehouseId: next.warehouseId, recoveries: next.recoveries })}
            />
          )}
        </>
      )}
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.imf.noTransaction', { code: TRANSACTION_CODES[kind] })}
            </p>
          )}
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          {document?.approvedAt != null && dirty && <p className="muted small">{t('fa.imf.saveResetsApproval')}</p>}
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={!dirty || busy || errors.length > 0 || (transaction === undefined && document === undefined)}
              onClick={() => void save()}
            >
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function DisposalActions({ document, permissions }: { readonly document: Disposal; readonly permissions: readonly string[] }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: ['fixed-assets'] });
      notify(t(done));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const draft = document.status === 1;
  const manual = isManualKind(document.disposalKind);
  return (
    <>
      <ErrorBanner message={error} />
      {document.status === 3 && <p className="muted small">{t('fa.imf.done')}</p>}
      <div className="actions">
        {document.disposalKind === 'SCRAP' && (
          <PdfButton path={`/api/fixed-assets/disposals/${String(document.id)}/pdf`} fileName="pv-scoatere-din-functiune.pdf" label={t('fa.imf.record')} />
        )}
        {hasImputedCharge(document) && permissions.includes('FixedAssets.Asset.ViewValues') && (
          <PdfButton path={chargeDecisionPath(document.id)} fileName="decizie-imputare.pdf" label={t('fa.imf.chargeDecisionPdf')} />
        )}
        {draft && manual && permissions.includes(CREATE) && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => disposalApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        {draft && needsApproval(document.disposalKind) && permissions.includes(APPROVE) && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() =>
              void run(
                () => disposalApi.approve(document.id, document.approvedAt == null, document.rowVersion),
                document.approvedAt == null ? 'fa.imf.approvedDone' : 'fa.imf.retractedDone',
              )
            }
          >
            {t(document.approvedAt == null ? 'fa.imf.approve' : 'fa.imf.retract')}
          </button>
        )}
        {draft && manual && permissions.includes(VALIDATE) && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => disposalApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {document.status === 3 && manual && permissions.includes(REVERSE) && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => disposalApi.reverse(document.id, document.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}

/** Articolul obiect de inventar al fișei trecute în OB (pasul M6.4): căutare după cod sau denumire, apoi alegerea din listă. */
function InUseItemSelect({
  value,
  label,
  onChange,
}: {
  readonly value: { readonly id: number; readonly label: string } | null;
  readonly label: string;
  readonly onChange: (item: { readonly id: number; readonly label: string } | null) => void;
}) {
  const [search, setSearch] = useState('');
  const items = useInUseItems(search);
  const options = useMemo(() => {
    const found = (items.data ?? []).map((i) => ({ id: i.id, label: `${i.code} · ${i.name}` }));
    return value === null || found.some((i) => i.id === value.id) ? found : [value, ...found];
  }, [items.data, value]);
  return (
    <div className="stacked">
      <input
        className="cell-input"
        value={search}
        maxLength={100}
        placeholder={t('fa.inuse.findItem')}
        aria-label={`${label} — ${t('fa.inuse.findItem')}`}
        onChange={(e) => setSearch(e.target.value)}
      />
      <select
        className="cell-input"
        value={value?.id ?? ''}
        aria-label={label}
        onChange={(e) => onChange(options.find((o) => o.id === Number(e.target.value)) ?? null)}
      >
        <option value="">{t('fa.inuse.addItem')}</option>
        {options.map((o) => (
          <option key={o.id} value={o.id}>
            {o.label}
          </option>
        ))}
      </select>
    </div>
  );
}
