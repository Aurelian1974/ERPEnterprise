import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import { dateText } from '../sales/salesApi';
import { quantityText } from '../format/money';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import {
  IN_USE_KIND_BY_BEHAVIOR,
  IN_USE_KIND_PERMISSION,
  IN_USE_OPERATION_TYPES,
  inUseKeys,
  inUseOperationApi,
  inUseOperationErrors,
  inUseOperationKeys,
  inUseOperationPdfUrl,
  useInUseOperation,
  useInUseOperations,
  useInUseRecords,
  type InUseOperation,
  type InUseOperationDraft,
  type InUseOperationLineDraft,
} from './inUseApi';
import { operationPill, operationStatusKey } from './transfersApi';
import { RunningCountWarning } from './RunningCountWarning';
import { RecoveryEditor } from './RecoveryParts';

type Lookups = NonNullable<ReturnType<typeof useDocumentLookups>['data']>;
const idOf = (value: string) => (value === '' ? null : Number(value));
const KINDS: readonly { readonly kind?: number; readonly label: TextKey }[] = [
  { label: 'fa.asset.scope.all' },
  { kind: 1, label: 'fa.inuse.op.kind.1' },
  { kind: 2, label: 'fa.inuse.op.kind.2' },
  { kind: 3, label: 'fa.inuse.op.kind.3' },
  { kind: 4, label: 'fa.inuse.op.kind.4' },
];
const kindKey = (kind: number) => `fa.inuse.op.kind.${kind}` as TextKey;
const conditionKey = (condition: number) => `fa.inuse.op.condition.${condition}` as TextKey;
const treatmentKey = (treatment: number) => `fa.inuse.op.treatment.${treatment}` as TextKey;

/**
 * Mijloace fixe › Mișcări în folosință (pasul M6.3): transferul între persoane sau locații (și parțial), restituirea în magazia obiectelor folosite,
 * casarea cu comisia și procesul-verbal de scoatere din folosință, lipsa (imputată, neimputabilă, asigurată). Validatul se stornează.
 */
export function InUseOperationsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [kind, setKind] = useState<number | undefined>();
  const list = useInUseOperations(kind);
  const lookups = useDocumentLookups();
  const user = useCurrentUser();
  const permissions = useMemo(() => new Set(user.data?.permissions ?? []), [user.data]);
  const canAny = Object.values(IN_USE_KIND_PERMISSION).some((p) => permissions.has(p));

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faInUseOperations')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faInUseOperations')}</h1>
          <div className="sub2">{t('fa.inuse.op.subtitle')}</div>
        </div>
        {canAny && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.inuse.op.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faInUseOperations')}>
          <div className="chips-row">
            {KINDS.map((k) => (
              <button
                key={k.label}
                type="button"
                className={kind === k.kind ? 'chip on' : 'chip'}
                aria-pressed={kind === k.kind}
                onClick={() => setKind(k.kind)}
              >
                {t(k.label)}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.inuse.op.none')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((x) => {
                  const isCurrent = x.id === selected;
                  return (
                    <tr key={x.id} className={isCurrent ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={isCurrent ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(x.id) });
                          }}
                        >
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {dateText(x.documentDate)} · {t(kindKey(x.kind))} · {t('fa.inuse.lineCount', { count: x.lineCount })}
                          {x.status === 3 || x.status === 8 ? ` · ${money(x.value)}` : ''}
                        </div>
                      </td>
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
          {lookups.data === undefined ? (
            lookups.isError ? (
              <LoadError message={t('app.loadError')} onRetry={() => void lookups.refetch()} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : creating && canAny ? (
            <OperationForm key="new" lookups={lookups.data} permissions={permissions} onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <OperationPanel key={selected} id={selected} lookups={lookups.data} permissions={permissions} />
          )}
        </section>
      </div>
    </div>
  );
}

function OperationPanel({ id, lookups, permissions }: { readonly id: number; readonly lookups: Lookups; readonly permissions: ReadonlySet<string> }) {
  const doc = useInUseOperation(id);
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
  const allowed = permissions.has(IN_USE_KIND_PERMISSION[data.kind] ?? '');
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {dateText(data.documentDate)} · {t(kindKey(data.kind))}
            {data.status === 3 || data.status === 8 ? ` · ${money(data.value)}` : ''}
            {data.reason == null ? '' : ` · ${data.reason}`}
          </div>
          {data.reversalDate != null && (
            <div className="muted small">{t('fa.inuse.op.reversed', { date: dateText(data.reversalDate), reason: data.reversalReason ?? '' })}</div>
          )}
        </div>
        {(data.kind === 3 || data.kind === 4) && (
          <a className="btn ghost" href={inUseOperationPdfUrl(data.id)}>
            {t('fa.inuse.op.print')}
          </a>
        )}
      </div>
      {data.status === 1 ? (
        <OperationForm key={data.rowVersion} document={data} lookups={lookups} permissions={permissions} onSaved={() => undefined} />
      ) : (
        <OperationLines document={data} />
      )}
      {allowed && <OperationActions document={data} />}
    </div>
  );
}

function OperationLines({ document }: { readonly document: InUseOperation }) {
  return (
    <>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('fa.inuse.col.item')}</th>
            <th scope="col">{t('fa.inuse.op.from')}</th>
            <th scope="col" className="num">
              {t('fa.inuse.col.quantity')}
            </th>
            <th scope="col" className="num">
              {t('fa.inuse.col.value')}
            </th>
            <th scope="col">{document.kind <= 2 ? t('fa.inuse.op.to') : t('fa.inuse.op.treatment')}</th>
          </tr>
        </thead>
        <tbody>
          {document.lines.map((l) => (
            <tr key={l.id}>
              <td>{l.lineNumber}</td>
              <td>
                <span className="mono">{l.itemCode}</span> {l.itemName}
                {l.individualNumber == null ? '' : ` (${l.individualNumber})`}
              </td>
              <td>{[l.fromEmployeeName, l.fromLocationName].filter((s) => s != null).join(' · ') || '—'}</td>
              <td className="num">
                {quantityText(l.quantity)} {l.uomCode}
              </td>
              <td className="num">{l.value == null ? '—' : money(l.value)}</td>
              <td>
                {document.kind <= 2
                  ? [l.toEmployeeName, l.toLocationName, l.condition == null ? null : t(conditionKey(l.condition))].filter((s) => s != null).join(' · ') || '—'
                  : l.treatment == null
                    ? '—'
                    : `${t(treatmentKey(l.treatment))}${l.chargeAmount == null ? '' : ` · ${l.chargeEmployeeName ?? l.chargePartnerName ?? ''} ${money(l.chargeAmount)}`}`}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {document.recoveries.length > 0 && (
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
                <tr key={r.lineNumber}>
                  <td>
                    <span className="mono">{r.variantCode}</span> {r.itemName}
                  </td>
                  <td className="num">{String(r.qty).replace('.', ',')}</td>
                  <td className="num">{String(r.unitPrice).replace('.', ',')}</td>
                  <td className="num">{money(r.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {document.recoveryStockNumber != null && <p className="muted small">{t('fa.imf.recoveryDocument', { number: document.recoveryStockNumber })}</p>}
          {document.recoveryStockDocumentId != null && document.recoveryStockNumber == null && (
            <p className="banner info small">{t('fa.imf.recoveryPending')}</p>
          )}
        </>
      )}
    </>
  );
}

const draftOf = (document: InUseOperation | undefined): InUseOperationDraft => ({
  transactionTypeId: document?.transactionTypeId ?? null,
  kind: document?.kind ?? 1,
  date: document?.documentDate ?? todayIso(),
  reason: document?.reason ?? '',
  notes: document?.notes ?? '',
  lines: (document?.lines ?? []).map((l) => ({
    lineNumber: l.lineNumber,
    recordId: l.inUseRecordId,
    label: `${l.itemCode} · ${l.itemName}${l.individualNumber == null ? '' : ` (${l.individualNumber})`}`,
    available: String(l.recordQuantity),
    quantity: String(l.quantity),
    toEmployeeId: l.toEmployeeId ?? null,
    toLocationId: l.toLocationId ?? null,
    fromLocationId: l.fromLocationId,
    toCostCenterId: l.toCostCenterId ?? null,
    condition: l.condition ?? null,
    treatment: l.treatment ?? null,
    chargeEmployeeId: l.chargeEmployeeId ?? null,
    chargePartner: l.chargePartnerId == null ? null : { id: l.chargePartnerId, name: l.chargePartnerName ?? '' },
    chargeAmount: l.chargeAmount == null ? '' : String(l.chargeAmount),
    dueDate: l.dueDate ?? '',
    decisionRef: l.decisionRef ?? '',
  })),
  members: (document?.members ?? []).map((m) => ({ employeeId: m.employeeId, isChairman: m.isChairman })),
  warehouseId: document?.recoveryWarehouseId ?? null,
  recoveries: (document?.recoveries ?? []).map((r) => ({
    itemVariantId: r.itemVariantId,
    label: `${r.variantCode} · ${r.itemName}`,
    uomCode: '',
    qty: String(r.qty).replace('.', ','),
    unitPrice: String(r.unitPrice).replace('.', ','),
  })),
});

/** Ciorna: tranzacția dă felul; pozițiile se aleg din obiectele în folosință la data documentului. */
function OperationForm({
  document,
  lookups,
  permissions,
  onSaved,
}: {
  readonly document?: InUseOperation;
  readonly lookups: Lookups;
  readonly permissions: ReadonlySet<string>;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transactions = useMemo(
    () =>
      lookups.transactions.filter(
        (x) =>
          (IN_USE_OPERATION_TYPES as readonly string[]).includes(x.documentType) &&
          permissions.has(IN_USE_KIND_PERMISSION[IN_USE_KIND_BY_BEHAVIOR[x.behavior] ?? 0] ?? ''),
      ),
    [lookups, permissions],
  );
  const costCenters = useMemo(() => lookups.dimensions.filter((d) => d.dimensionType === 'COST_CENTER'), [lookups]);
  const baseline = useMemo(() => draftOf(document), [document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  // Căutarea pozițiilor și după persoană sau locație (M6.3; plan 5.1, E16).
  const [byEmployee, setByEmployee] = useState<number | null>(null);
  const [byLocation, setByLocation] = useState<number | null>(null);
  const records = useInUseRecords({ atDate: draft.date, employeeId: byEmployee, locationId: byLocation, search, skip: 0 });
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const canSave = permissions.has(IN_USE_KIND_PERMISSION[draft.kind] ?? '') || document === undefined;
  const errors = inUseOperationErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const setLine = (lineNumber: number, patch: Partial<InUseOperationLineDraft>) =>
    setDraft({ ...draft, lines: draft.lines.map((l) => (l.lineNumber === lineNumber ? { ...l, ...patch } : l)) });

  const addRecord = (recordId: number) => {
    const r = records.data?.rows.find((x) => x.id === recordId);
    if (r === undefined || draft.lines.some((l) => l.recordId === recordId)) return;
    const next = draft.lines.length === 0 ? 1 : Math.max(...draft.lines.map((l) => l.lineNumber)) + 1;
    setDraft({
      ...draft,
      lines: [
        ...draft.lines,
        {
          lineNumber: next,
          recordId: r.id,
          label: `${r.itemCode} · ${r.itemName}${r.individualNumber == null ? '' : ` (${r.individualNumber})`}`,
          available: String(r.quantity),
          quantity: String(r.quantity),
          toEmployeeId: null,
          toLocationId: null,
          fromLocationId: r.locationId,
          // La lipsa, centrul de cost propus pentru venitul din imputare e al pozitiei.
          toCostCenterId: draft.kind === 4 ? r.costCenterId : null,
          condition: null,
          treatment: null,
          chargeEmployeeId: null,
          chargePartner: null,
          chargeAmount: '',
          dueDate: '',
          decisionRef: '',
        },
      ],
    });
    setSearch('');
  };

  const save = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const saved = document === undefined ? await inUseOperationApi.create(draft) : await inUseOperationApi.save(document.id, draft, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: inUseOperationKeys.all });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.inuse.op.transaction')}
            <select
              className="cell-input"
              value={draft.transactionTypeId ?? ''}
              disabled={document !== undefined}
              onChange={(e) => {
                const tx = transactions.find((x) => x.id === Number(e.target.value));
                setDraft({ ...draft, transactionTypeId: tx?.id ?? null, kind: IN_USE_KIND_BY_BEHAVIOR[tx?.behavior ?? ''] ?? 1 });
              }}
            >
              <option value="">—</option>
              {transactions.map((x) => (
                <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.mvm.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.mvm.date')} />
          </label>
          <label className="stacked">
            {t('fa.inuse.op.reason')}
            <input className="cell-input" value={draft.reason} maxLength={500} onChange={(e) => setDraft({ ...draft, reason: e.target.value })} />
          </label>
        </div>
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
              {t('fa.inuse.search')}
              <input className="cell-input" value={search} maxLength={100} onChange={(e) => setSearch(e.target.value)} />
            </label>
            <label className="stacked">
              {t('fa.inuse.person')}
              <select className="cell-input" value={byEmployee ?? ''} onChange={(e) => setByEmployee(idOf(e.target.value))}>
                <option value="">{t('fa.inuse.op.anyPerson')}</option>
                {lookups.employees.map((e) => (
                  <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.inuse.location')}
              <select className="cell-input" value={byLocation ?? ''} onChange={(e) => setByLocation(idOf(e.target.value))}>
                <option value="">{t('fa.inuse.op.anyLocation')}</option>
                {lookups.locations.map((x) => (
                  <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.inuse.op.position')}
              <select className="cell-input" value="" onChange={(e) => addRecord(Number(e.target.value))}>
                <option value="">{t('fa.inuse.op.addPosition')}</option>
                {(records.data?.rows ?? []).map((r) => (
                  <option key={r.id} value={r.id}>
                    {`${r.itemCode} · ${r.itemName}${r.individualNumber == null ? '' : ` (${r.individualNumber})`} · ${[r.employeeName, r.locationName].filter((s) => s != null).join(' · ')} · ${r.quantity}`}
                  </option>
                ))}
              </select>
            </label>
          </div>
        )}
        {draft.lines.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.lines.map((l) => (
          <div key={l.lineNumber} className="cols3 bordered">
            <div className="stacked">
              <strong>{l.label}</strong>
              <span className="muted small">{t('fa.inuse.op.available', { quantity: l.available })}</span>
            </div>
            <label className="stacked">
              {t('fa.inuse.col.quantity')}
              <input className="cell-input num" inputMode="decimal" value={l.quantity} onChange={(e) => setLine(l.lineNumber, { quantity: e.target.value })} />
            </label>
            {draft.kind === 1 && (
              <>
                <label className="stacked">
                  {t('fa.inuse.person')}
                  <select className="cell-input" value={l.toEmployeeId ?? ''} onChange={(e) => setLine(l.lineNumber, { toEmployeeId: idOf(e.target.value) })}>
                    <option value="">—</option>
                    {lookups.employees.map((e) => (
                      <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                    ))}
                  </select>
                </label>
                <label className="stacked">
                  {t('fa.inuse.costCenter')}
                  <select
                    className="cell-input"
                    value={l.toCostCenterId ?? ''}
                    onChange={(e) => setLine(l.lineNumber, { toCostCenterId: idOf(e.target.value) })}
                  >
                    <option value="">—</option>
                    {costCenters.map((d) => (
                      <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
                    ))}
                  </select>
                </label>
              </>
            )}
            {draft.kind <= 2 && (
              <label className="stacked">
                {t(draft.kind === 2 ? 'fa.inuse.op.storage' : 'fa.inuse.location')}
                <select className="cell-input" value={l.toLocationId ?? ''} onChange={(e) => setLine(l.lineNumber, { toLocationId: idOf(e.target.value) })}>
                  <option value="">—</option>
                  {(draft.kind === 2 ? lookups.locations.filter((x) => x.isInUseStorage === true) : lookups.locations).map((x) => (
                    <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
                  ))}
                </select>
              </label>
            )}
            {draft.kind === 2 && (
              <label className="stacked">
                {t('fa.inuse.op.condition')}
                <select className="cell-input" value={l.condition ?? ''} onChange={(e) => setLine(l.lineNumber, { condition: idOf(e.target.value) })}>
                  <option value="">—</option>
                  {[1, 2, 3].map((c) => (
                    <option key={c} value={c}>
                      {t(conditionKey(c))}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {draft.kind === 4 && (
              <label className="stacked">
                {t('fa.inuse.op.treatment')}
                <select className="cell-input" value={l.treatment ?? ''} onChange={(e) => setLine(l.lineNumber, { treatment: idOf(e.target.value) })}>
                  <option value="">—</option>
                  {[1, 2, 3].map((c) => (
                    <option key={c} value={c}>
                      {t(treatmentKey(c))}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {draft.kind === 4 && l.treatment === 1 && (
              <>
                <label className="stacked">
                  {t('fa.imf.chargeEmployee')}
                  <select
                    className="cell-input"
                    value={l.chargeEmployeeId ?? ''}
                    onChange={(e) =>
                      setLine(l.lineNumber, { chargeEmployeeId: idOf(e.target.value), chargePartner: e.target.value === '' ? l.chargePartner : null })
                    }
                  >
                    <option value="">—</option>
                    {lookups.employees.map((e) => (
                      <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                    ))}
                  </select>
                </label>
                <div className="stacked">
                  {t('fa.imf.chargeThirdParty')}
                  <PartnerPicker
                    value={l.chargePartner ?? undefined}
                    placeholder={t('fa.imf.partnerSearch')}
                    onChange={(p) => setLine(l.lineNumber, { chargePartner: p ?? null, chargeEmployeeId: p === undefined ? l.chargeEmployeeId : null })}
                  />
                </div>
                <label className="stacked">
                  {t('fa.imf.chargeAmount')}
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.chargeAmount}
                    onChange={(e) => setLine(l.lineNumber, { chargeAmount: e.target.value })}
                  />
                </label>
                <label className="stacked">
                  {t('fa.inuse.op.chargeCostCenter')}
                  <select
                    className="cell-input"
                    value={l.toCostCenterId ?? ''}
                    onChange={(e) => setLine(l.lineNumber, { toCostCenterId: idOf(e.target.value) })}
                  >
                    <option value="">—</option>
                    {costCenters.map((d) => (
                      <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
                    ))}
                  </select>
                </label>
                <label className="stacked">
                  {t('fa.imf.chargeDue')}
                  <DateInput value={l.dueDate} onChange={(value) => setLine(l.lineNumber, { dueDate: value })} aria-label={t('fa.imf.chargeDue')} />
                </label>
                <label className="stacked">
                  {t('fa.inuse.op.decision')}
                  <input
                    className="cell-input"
                    value={l.decisionRef}
                    maxLength={100}
                    onChange={(e) => setLine(l.lineNumber, { decisionRef: e.target.value })}
                  />
                </label>
              </>
            )}
            <div className="stacked">
              <button
                type="button"
                className="btn ghost"
                onClick={() => setDraft({ ...draft, lines: draft.lines.filter((x) => x.lineNumber !== l.lineNumber) })}
              >
                {t('fa.bmf.remove')}
              </button>
            </div>
          </div>
        ))}
        {draft.kind === 2 && <p className="muted small">{t('fa.inuse.op.returnHint')}</p>}
        {draft.kind === 4 && <p className="muted small">{t('fa.inuse.op.shortageHint')}</p>}
      </fieldset>
      {draft.kind === 3 && (
        <fieldset disabled={!canSave}>
          <legend>{t('fa.inuse.op.committee')}</legend>
          <select
            className="cell-input"
            value=""
            aria-label={t('fa.inuse.op.addMember')}
            onChange={(e) => {
              const id = Number(e.target.value);
              if (id > 0 && !draft.members.some((m) => m.employeeId === id)) {
                setDraft({ ...draft, members: [...draft.members, { employeeId: id, isChairman: draft.members.length === 0 }] });
              }
            }}
          >
            <option value="">{t('fa.inuse.op.addMember')}</option>
            {lookups.employees.map((e) => (
              <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
            ))}
          </select>
          <ul className="plain">
            {draft.members.map((m) => (
              <li key={m.employeeId}>
                {lookups.employees.find((e) => e.id === m.employeeId)?.name ?? m.employeeId}
                {m.isChairman ? ` · ${t('fa.inuse.op.chairman')}` : ''}
                <button
                  type="button"
                  className="btn ghost"
                  onClick={() => {
                    const rest = draft.members.filter((x) => x.employeeId !== m.employeeId);
                    setDraft({ ...draft, members: rest.map((x, i) => ({ ...x, isChairman: m.isChairman ? i === 0 : x.isChairman })) });
                  }}
                >
                  {t('fa.bmf.remove')}
                </button>
              </li>
            ))}
          </ul>
        </fieldset>
      )}
      {draft.kind === 3 && (
        <RecoveryEditor
          canSave={canSave}
          value={{ warehouseId: draft.warehouseId ?? null, recoveries: draft.recoveries ?? [] }}
          onChange={(next) => setDraft({ ...draft, warehouseId: next.warehouseId, recoveries: next.recoveries })}
        />
      )}
      {canSave && (
        <>
          {transactions.length === 0 && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.inuse.op.noTransaction')}
            </p>
          )}
          <RunningCountWarning locationIds={draft.lines.flatMap((l) => [l.toLocationId, l.fromLocationId])} />
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={!dirty || busy || errors.length > 0} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function OperationActions({ document }: { readonly document: InUseOperation }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: inUseOperationKeys.all });
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
      notify(t(done));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  if (document.status !== 1 && document.status !== 3) {
    return null;
  }
  return (
    <>
      <ErrorBanner message={error} />
      <div className="actions">
        {document.status === 1 && (
          <>
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() => {
                if (window.confirm(t('fa.doc.cancelConfirm'))) {
                  void run(() => inUseOperationApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
                }
              }}
            >
              {t('fa.doc.cancelDraft')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => inUseOperationApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}
            >
              {t('fa.doc.validate')}
            </button>
          </>
        )}
        {document.status === 3 && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              const reason = window.prompt(t('fa.inuse.op.reverseReason'));
              if (reason != null && reason.trim() !== '') {
                void run(() => inUseOperationApi.reverse(document.id, reason.trim(), document.rowVersion), 'fa.inuse.op.reversedDone');
              }
            }}
          >
            {t('fa.inuse.op.reverse')}
          </button>
        )}
      </div>
    </>
  );
}
