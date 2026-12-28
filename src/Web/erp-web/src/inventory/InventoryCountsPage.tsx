import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { fileToBase64 } from '../api/download';
import { DateInput } from '../components/DateInput';
import { formatDate } from '../format/date';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { EmployeePicker } from './CountPickers';
import {
  CommissionRole,
  commissionComplete,
  countKeys,
  countProgress,
  countsApi,
  CountStatus,
  countStatusLabel,
  countStatusTone,
  CountType,
  countTypeLabel,
  FreezeMode,
  freezeModeLabel,
  needsDecision,
  roleLabel,
  saveInventoryFile,
  useCount,
  useCounts,
  type CountDetail,
} from './countsApi';
import { VariantPicker, WarehouseSelect } from './LotPickers';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useNotifier } from '../components/Notifier';
import { useToastAction, useToastDocumentAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';
import { useWarehouses } from './inventoryApi';

/**
 * Stocuri › Inventar › Inventare (02.05, S6 3.1–3.4; macheta s6-01): inventarele pe gestiuni, fisa cu perimetrul, comisia, blocarea si progresul
 * listelor, inventarul nou, pornirea, inchiderea numararii si anularea. Serverul verifica drepturile, starea si RowVersion la fiecare actiune.
 */
export function InventoryCountsPage() {
  const [params, setParams] = useSearchParams();
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [openOnly, setOpenOnly] = useState(false);
  const [search, setSearch] = useState('');
  const [creating, setCreating] = useState(false);
  const [formNo, setFormNo] = useState(0);
  const list = useCounts(warehouse, openOnly);
  const warehouses = useWarehouses('');
  const needle = search.trim().toLocaleLowerCase('ro');
  const rows = (list.data ?? []).filter((c) => needle === '' || `${c.number} ${c.warehouseCode}`.toLocaleLowerCase('ro').includes(needle));
  const selected = params.get('id') === null ? undefined : Number(params.get('id'));
  const select = (id: number | undefined) => setParams(id === undefined ? {} : { id: String(id) }, { replace: true });
  const unfinished = rows.filter((c) => c.status < CountStatus.Finalized).length;
  const canManage = useStockRights()('Count.Manage');

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.counts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.counts')}</h1>
          <div className="sub2">{t('inv.count.subtitle')}</div>
        </div>
        <div className="actions">
          {canManage && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                unsavedChanges.whenDiscarded(() => {
                  setFormNo((n) => n + 1);
                  setCreating(true);
                  select(undefined);
                })
              }
            >
              {t('inv.count.new')}
            </button>
          )}
        </div>
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.counts')}>
          <input
            className="cell-input"
            placeholder={t('inv.count.search')}
            aria-label={t('inv.count.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="chips-row">
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
            <button type="button" className={`chip${openOnly ? ' on' : ''}`} aria-pressed={openOnly} onClick={() => setOpenOnly(!openOnly)}>
              {t('inv.count.openOnly')}
            </button>
          </div>
          {warehouses.isError && warehouses.data === undefined && <LoadError message={warehouses.error.message} onRetry={() => void warehouses.refetch()} />}
          {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {rows.length === 0 && !list.isFetching && !list.isError && <p className="muted">{t('inv.count.empty')}</p>}
          <table className="partner-list">
            <tbody>
              {rows.map((c) => (
                <tr
                  key={c.id}
                  className={selected === c.id ? 'selected' : undefined}
                  onClick={() => {
                    if (creating || c.id !== selected) {
                      unsavedChanges.whenDiscarded(() => {
                        setCreating(false);
                        select(c.id);
                      });
                    }
                  }}
                >
                  <td>
                    <strong>{c.number}</strong> <span className={`pill ${countStatusTone(c.status)}`}>{t(countStatusLabel(c.status))}</span>
                    <div className="muted small">
                      {[
                        c.warehouseCode,
                        t(countTypeLabel(c.countType)),
                        c.referenceAt == null ? null : `${t('inv.count.ref')} ${formatDate(new Date(c.referenceAt))}`,
                      ]
                        .filter(Boolean)
                        .join(' · ')}
                    </div>
                  </td>
                  <td className="num">{c.status >= CountStatus.Counting ? `${c.countedKeys}/${c.bookKeys}` : c.bookKeys}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="muted small">{t('inv.count.footer', { total: rows.length, open: unfinished })}</p>
        </section>
        <section className="card detail-card">
          {creating ? (
            <NewCountForm
              key={formNo}
              onCreated={(id) => {
                setCreating(false);
                select(id);
              }}
            />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('inv.count.select')}</p>
          ) : (
            <CountPanel key={selected} id={selected} />
          )}
        </section>
      </div>
    </div>
  );
}

function CountPanel({ id }: { readonly id: number }) {
  const count = useCount(id);
  if (count.data === undefined) {
    return count.isError ? <LoadError message={count.error.message} onRetry={() => void count.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }
  return <CountCard count={count.data} readAt={count.dataUpdatedAt} />;
}

function CountCard({ count, readAt }: { readonly count: CountDetail; readonly readAt: number }) {
  const { run } = useToastAction(countKeys.all);
  const canManage = useStockRights()('Count.Manage');
  const [reason, setReason] = useState('');
  const counted = count.lists.reduce((s, l) => s + l.countedKeys, 0);
  const total = count.lists.reduce((s, l) => s + l.bookKeys, 0);
  const president = count.commission.filter((m) => m.role === CommissionRole.President).map((m) => m.name);
  const members = count.commission.filter((m) => m.role === CommissionRole.Member).map((m) => m.name);
  const attends = count.commission.filter((m) => m.role === CommissionRole.Attends).map((m) => m.name);

  return (
    <div className="node-form">
      <h2 className="form-title">
        {count.number} <span className={`pill ${countStatusTone(count.status)}`}>{t(countStatusLabel(count.status))}</span>
      </h2>
      <p className="muted small">
        {[
          `${count.warehouseCode} ${count.warehouseName}`,
          count.decisionNo == null
            ? null
            : t('inv.count.decision', { no: count.decisionNo, date: count.decisionDate == null ? '' : isoToRo(count.decisionDate) }),
          count.referenceAt == null ? null : `${t('inv.count.ref')} ${formatDate(new Date(count.referenceAt))}`,
        ]
          .filter(Boolean)
          .join(' · ')}
      </p>
      <dl className="facts">
        <dt>{t('inv.count.type')}</dt>
        <dd>{t(countTypeLabel(count.countType))}</dd>
        <dt>{t('inv.count.scope')}</dt>
        <dd>{count.scope.length === 0 ? t('inv.count.scopeAll') : count.scope.map((s) => s.itemGroupName ?? s.variantCode ?? s.binPrefix).join(', ')}</dd>
        <dt>{t('inv.count.freeze')}</dt>
        <dd>{t(freezeModeLabel(count.freezeMode))}</dd>
        <dt>{t('inv.count.counting')}</dt>
        <dd>{t(count.isBlind ? 'inv.count.blind' : 'inv.count.open')}</dd>
        <dt>{t('inv.count.commission')}</dt>
        <dd>{[...president.map((n) => `${n} (${t('inv.count.role.presidentShort')})`), ...members].join(', ') || '—'}</dd>
        {attends.length > 0 && (
          <>
            <dt>{t('inv.count.role.attends')}</dt>
            <dd>{attends.join(', ')}</dd>
          </>
        )}
        {count.notes != null && (
          <>
            <dt>{t('inv.count.notes')}</dt>
            <dd>{count.notes}</dd>
          </>
        )}
      </dl>

      {count.status === CountStatus.Draft && canManage && <CommissionEditor count={count} readAt={readAt} />}

      {count.lists.length > 0 && (
        <>
          <h3>{t('inv.count.lists', { counted, total, pct: countProgress(counted, total) })}</h3>
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.count.list')}</th>
                <th scope="col">{t('inv.count.listName')}</th>
                <th scope="col" className="num">
                  {t('inv.count.keys')}
                </th>
                <th scope="col" className="num">
                  {t('inv.count.scans')}
                </th>
                <th scope="col">{t('inv.count.state')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {count.lists.map((l) => (
                <tr key={l.id}>
                  <td>
                    <Link to={`/stocuri/inventar/lista?count=${count.id}&list=${l.listNo}`}>{`L${String(l.listNo).padStart(2, '0')}`}</Link>
                  </td>
                  <td>{l.name}</td>
                  <td className="num">{`${l.countedKeys}/${l.bookKeys}`}</td>
                  <td className="num">{l.scans}</td>
                  <td>{t(l.status === 2 ? 'inv.count.listClosed' : l.scans === 0 ? 'inv.count.listNotStarted' : 'inv.count.listWorking')}</td>
                  <td>
                    <button
                      type="button"
                      className="btn ghost"
                      onClick={() => void run(async () => saveInventoryFile(await countsApi.printList(count.id, l.listNo)), 'inv.count.printed')}
                    >
                      {t('inv.count.print')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}

      {count.status === CountStatus.Draft && canManage && <StartForm count={count} />}
      {count.status === CountStatus.Counting && canManage && (
        <div className="chips-row">
          <button type="button" className="btn" onClick={() => void run(() => countsApi.closeCounting(count.id, count.rowVersion), 'inv.count.countingClosed')}>
            {t('inv.count.closeCounting')}
          </button>
        </div>
      )}
      {count.status >= CountStatus.CountingClosed && count.status <= CountStatus.Finalized && (
        <div className="chips-row">
          <Link className="btn ghost" to={`/stocuri/inventar/diferente?count=${count.id}`}>
            {t('menu.countDifferences')}
          </Link>
          {count.status >= CountStatus.Settled && (
            <Link className="btn ghost" to={`/stocuri/inventar/finalizare?count=${count.id}`}>
              {t('inv.count.finalizeTitle')}
            </Link>
          )}
          <button
            type="button"
            className="btn ghost"
            onClick={() => void run(async () => saveInventoryFile(await countsApi.printMinutes(count.id)), 'inv.count.printed')}
          >
            {t('inv.count.printMinutes')}
          </button>
        </div>
      )}
      {count.status <= CountStatus.Settled && canManage && (
        <label className="picker">
          <input
            className="cell-input"
            placeholder={t('inv.count.cancelReason')}
            aria-label={t('inv.count.cancelReason')}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
          <button
            type="button"
            className="btn danger"
            disabled={reason.trim() === ''}
            onClick={() =>
              // Anularea pierde și comisia, și declarația nesalvate: întreabă de amândouă.
              void run(() => countsApi.cancel(count.id, reason.trim(), count.rowVersion), 'inv.count.cancelled', undefined, 'screen')
            }
          >
            {t('inv.count.cancel')}
          </button>
        </label>
      )}
      {count.status === CountStatus.Counting && count.freezeMode !== FreezeMode.None && (
        <div className="banner">{t(count.freezeMode === FreezeMode.Warehouse ? 'inv.count.blockedHint' : 'inv.count.frozenHint')}</div>
      )}
      {count.status === CountStatus.Draft && canManage && <DecisionUpload count={count} />}
    </div>
  );
}

/** Pornirea inventarului ciornă; e pe ecran numai cât inventarul e ciornă, deci declarația neterminată se pierde odată cu ea. */
function StartForm({ count }: { readonly count: CountDetail }) {
  // Pornirea trimite declarația, dar pierde comisia nesalvată: întreabă numai de fișă (`form`), iar declarația stă în raza `page`.
  const { run } = useToastDocumentAction(countKeys.all);
  const [declaration, setDeclaration] = useState(t('inv.count.declarationDefault'));
  const guard = useDraftGuard(declaration, 'page');
  return (
    <div className="form-grid">
      <input
        className="cell-input"
        aria-label={t('inv.count.declaration')}
        placeholder={t('inv.count.declaration')}
        value={declaration}
        onChange={(e) => setDeclaration(e.target.value)}
      />
      <button
        type="button"
        className="btn"
        disabled={!commissionComplete(count.commission)}
        onClick={() =>
          void run(
            () => countsApi.start(count.id, declaration.trim() === '' ? null : declaration.trim(), count.rowVersion),
            'inv.count.started',
            guard.markClean,
          )
        }
      >
        {t('inv.count.start')}
      </button>
      {!commissionComplete(count.commission) && <p className="muted small">{t('inv.count.commissionHint')}</p>}
    </div>
  );
}

function CommissionEditor({ count, readAt }: { readonly count: CountDetail; readonly readAt: number }) {
  const { run } = useToastAction(countKeys.all);
  const { notify } = useNotifier();
  const commission = useMergedDraft(
    { members: count.commission.map((m) => ({ employeeId: m.employeeId, name: m.name, role: m.role })) },
    null,
    undefined,
    true,
    readAt,
  );
  const { members } = commission.draft;
  const setMembers = (next: typeof members) => commission.set({ members: next });
  const [person, setPerson] = useState<{ id: number; name: string } | undefined>();
  const [role, setRole] = useState<number>(CommissionRole.Member);
  // Persoana aleasă și neadăugată se pierde; rolul singur nu înseamnă nimic și rămâne ales după adăugare.
  useDraftGuard(person?.id);
  const save = async () => {
    if (commission.isChanged) {
      notify(t('app.changedByOther'), 'error');
      return;
    }
    await run(
      () =>
        countsApi.commission(
          count.id,
          members.map((m) => ({ employeeId: m.employeeId, role: m.role })),
        ),
      'inv.count.commissionSaved',
      () => commission.saved({ members }),
    );
  };

  return (
    <div className="form-grid">
      <h3>{t('inv.count.commission')}</h3>
      {members.map((m) => (
        <button key={m.employeeId} type="button" className="chip on" onClick={() => setMembers(members.filter((x) => x.employeeId !== m.employeeId))}>
          {`${m.name} · ${t(roleLabel(m.role))}`} ✕
        </button>
      ))}
      <EmployeePicker value={person} onChange={setPerson} placeholder={t('inv.count.addMember')} />
      <select className="chip" aria-label={t('inv.count.role')} value={role} onChange={(e) => setRole(Number(e.target.value))}>
        {[CommissionRole.President, CommissionRole.Member, CommissionRole.Attends].map((r) => (
          <option key={r} value={r}>
            {t(roleLabel(r))}
          </option>
        ))}
      </select>
      <button
        type="button"
        className="btn ghost"
        disabled={person === undefined || members.some((m) => m.employeeId === person.id)}
        onClick={() => {
          if (person !== undefined) {
            setMembers([...members, { employeeId: person.id, name: person.name, role }]);
            setPerson(undefined);
          }
        }}
      >
        {t('inv.count.add')}
      </button>
      <button type="button" className="btn" onClick={() => void save()}>
        {t('inv.count.saveCommission')}
      </button>
    </div>
  );
}

function DecisionUpload({ count }: { readonly count: CountDetail }) {
  const { run } = useToastAction(countKeys.all);
  const upload = async (file: File | undefined) => {
    if (file === undefined) return;
    await run(
      async () => countsApi.attach(count.id, 1, file.name, file.type === '' ? 'application/pdf' : file.type, await fileToBase64(file)),
      'inv.count.attached',
    );
  };
  return (
    <label className="picker">
      <span className="muted small">{t('inv.count.decisionFile')}</span>
      <input type="file" accept="application/pdf,image/*" aria-label={t('inv.count.decisionFile')} onChange={(e) => void upload(e.target.files?.[0])} />
    </label>
  );
}

function NewCountForm({ onCreated }: { readonly onCreated: (id: number) => void }) {
  const { run } = useToastAction(countKeys.all);
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [type, setType] = useState<number>(CountType.Periodic);
  const [freeze, setFreeze] = useState<number>(FreezeMode.Warehouse);
  const [blind, setBlind] = useState(true);
  const [decisionNo, setDecisionNo] = useState('');
  const [decisionDate, setDecisionDate] = useState('');
  const [notes, setNotes] = useState('');
  const [variants, setVariants] = useState<{ id: number; label: string }[]>([]);
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const guard = useDraftGuard([warehouse, type, freeze, blind, decisionNo, decisionDate, notes, variants.map((v) => v.id)]);
  const wholeOnly = type === CountType.Annual || type === CountType.Handover;
  const ready = warehouse !== undefined && (!needsDecision(type) || decisionNo.trim() !== '');

  const save = async () => {
    if (warehouse === undefined) return;
    const selection = wholeOnly ? [] : variants;
    await run(
      () =>
        countsApi.save({
          id: null,
          warehouseId: warehouse,
          depotId: null,
          countType: type,
          scopeKind: selection.length === 0 ? 1 : 2,
          freezeMode: type === CountType.Handover ? FreezeMode.Warehouse : freeze,
          isBlind: blind,
          decisionNo: decisionNo.trim() === '' ? null : decisionNo.trim(),
          decisionDate: decisionDate === '' ? null : decisionDate,
          handoverId: null,
          notes: notes.trim() === '' ? null : notes.trim(),
          scope: selection.map((v) => ({ itemGroupId: null, itemVariantId: v.id, binPrefix: null })),
          rowVersion: null,
        }),
      (saved) => t('inv.count.created', { number: saved.number }),
      (saved) => {
        guard.markClean();
        onCreated(saved.id);
      },
    );
  };

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.count.new')}</h2>
      <div className="form-grid">
        <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
        <select className="chip" aria-label={t('inv.count.type')} value={type} onChange={(e) => setType(Number(e.target.value))}>
          {[CountType.Annual, CountType.Periodic, CountType.Handover, CountType.Unannounced, CountType.Event].map((v) => (
            <option key={v} value={v}>
              {t(countTypeLabel(v))}
            </option>
          ))}
        </select>
        <select
          className="chip"
          aria-label={t('inv.count.freeze')}
          value={type === CountType.Handover ? FreezeMode.Warehouse : freeze}
          disabled={type === CountType.Handover}
          onChange={(e) => setFreeze(Number(e.target.value))}
        >
          {[FreezeMode.Warehouse, FreezeMode.ScopeItems, FreezeMode.None].map((v) => (
            <option key={v} value={v}>
              {t(freezeModeLabel(v))}
            </option>
          ))}
        </select>
        <label className="chip">
          <input type="checkbox" checked={blind} onChange={(e) => setBlind(e.target.checked)} /> {t('inv.count.blind')}
        </label>
        <input
          className="cell-input"
          placeholder={t(needsDecision(type) ? 'inv.count.decisionNoRequired' : 'inv.count.decisionNo')}
          aria-label={t('inv.count.decisionNo')}
          value={decisionNo}
          onChange={(e) => setDecisionNo(e.target.value)}
        />
        <label className="picker">
          <span className="muted small">{t('inv.count.decisionDate')}</span>
          <DateInput value={decisionDate} onChange={setDecisionDate} />
        </label>
        <input
          className="cell-input"
          placeholder={t('inv.count.notes')}
          aria-label={t('inv.count.notes')}
          value={notes}
          onChange={(e) => setNotes(e.target.value)}
        />
      </div>
      {!wholeOnly && (
        <div className="form-grid">
          <span className="muted small">{t('inv.count.scopeHint')}</span>
          {variants.map((v) => (
            <button key={v.id} type="button" className="chip on" onClick={() => setVariants(variants.filter((x) => x.id !== v.id))}>
              {v.label} ✕
            </button>
          ))}
          <VariantPicker
            value={variant}
            onChange={(v) => {
              if (v !== undefined && !variants.some((x) => x.id === v.id)) {
                setVariants([...variants, v]);
              }
              setVariant(undefined);
            }}
          />
        </div>
      )}
      <div className="chips-row">
        <button type="button" className="btn" disabled={!ready} onClick={() => void save()}>
          {t('inv.count.create')}
        </button>
      </div>
      <div className="banner dashed">{t('inv.count.newHint')}</div>
    </div>
  );
}
