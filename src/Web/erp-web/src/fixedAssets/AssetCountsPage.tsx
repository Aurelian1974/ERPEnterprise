import { Fragment, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { downloadFile } from '../api/download';
import { CountDifferences } from './CountDifferences';
import { LabelRenewals } from './LabelRenewals';
import { problemMessage } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatDateTime, todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { quantityText } from '../format/money';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import { useAssetGroups } from './fixedAssetsApi';
import {
  committeeProblems,
  countApi,
  countKeys,
  draftFromCount,
  progressPercent,
  useAssetCount,
  useAssetCountLines,
  useAssetCounts,
  type AssetCount,
  type CommitteeDraft,
  type CountDraft,
} from './countApi';
import { useExclusive } from '../components/useExclusive';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useServerAction } from '../components/useServerAction';

const statusKey = (status: number) => `fa.inv.status.${String(status)}` as TextKey;
const kindKey = (kind: number) => `fa.inv.kind.${String(kind)}` as TextKey;

/**
 * Mijloace fixe › Inventariere › Inventarieri (m7-01, pasul M7.1): lista inventarelor, ciorna cu perimetrul (locațiile, ce se inventariază) și comisiile
 * (centrala și cele pe locații), pornirea cu instantaneul, progresul pe locații cu liniile, avertismentul „evidența s-a schimbat după instantaneu” cu
 * reîmprospătarea liniilor nescanate, listele de inventariere tipărite și anularea.
 */
export function AssetCountsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const list = useAssetCounts(undefined);
  const [draft, setDraft] = useState<CountDraft | undefined>();
  const [formKey, setFormKey] = useState(0);
  const [formAt, setFormAt] = useState(selected);
  if (formAt !== selected) {
    // Ajustare la randare (UI-19): alt inventar ales (dupa confirmare, daca era ceva nesalvat) inchide ciorna deschisa.
    setFormAt(selected);
    setDraft(undefined);
  }
  const open = (next: CountDraft) =>
    unsavedChanges.whenDiscarded(() => {
      setFormKey((k) => k + 1);
      setDraft(next);
    }, 'form');
  const lookups = useDocumentLookups();
  const transactions = (lookups.data?.transactions ?? []).filter((x) => x.documentType === 'FixedAssets.AssetCount');

  const newDraft = (): CountDraft => ({
    id: null,
    transactionTypeId: transactions[0]?.id ?? 0,
    countDate: todayIso(),
    dueDate: '',
    includeAssets: true,
    includeInUse: true,
    includeThirdParty: true,
    decisionReference: '',
    notes: '',
    locationIds: [],
    groupIds: [],
    committees: [{ committeeNo: 1, name: t('fa.inv.centralName'), isCentral: true, members: [], locationIds: [] }],
    rowVersion: null,
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.counting')} › {t('menu.faCounts')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faCounts')}</h1>
          <div className="sub2">{t('fa.inv.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" disabled={lookups.data === undefined} onClick={() => open(newDraft())}>
            {t('fa.inv.new')}
          </button>
        </div>
      </div>
      {draft !== undefined && (
        <CountForm
          key={formKey}
          draft={draft}
          onChange={setDraft}
          onClose={() => setDraft(undefined)}
          onSaved={(id) => {
            setDraft(undefined);
            setParams({ id: String(id) });
          }}
        />
      )}
      <section className="card">
        {lookups.isError && lookups.data === undefined && <LoadError message={lookups.error.message} onRetry={() => void lookups.refetch()} />}
        {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
        {list.data?.length === 0 && <p className="muted">{t('fa.inv.empty')}</p>}
        {list.data !== undefined && list.data.length > 0 && (
          <table className="simple" aria-busy={list.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('fa.asset.document')}</th>
                <th scope="col">{t('fa.inv.transaction')}</th>
                <th scope="col">{t('fa.inv.countDate')}</th>
                <th scope="col">{t('fa.inv.dueDate')}</th>
                <th scope="col" className="num">
                  {t('fa.inv.progress')}
                </th>
                <th scope="col">{t('fa.inv.state')}</th>
              </tr>
            </thead>
            <tbody>
              {list.data.map((c) => (
                <tr key={c.id} className={c.id === selected ? 'sel' : undefined}>
                  <td>
                    <Link to={`?id=${String(c.id)}`}>{c.number}</Link>
                  </td>
                  <td>{c.transactionCode}</td>
                  <td>{dateText(c.countDate)}</td>
                  <td>{c.dueDate === null ? '—' : dateText(c.dueDate)}</td>
                  <td className="num">{c.status === 1 ? '—' : `${String(c.checked)} / ${String(c.lines)}`}</td>
                  <td>{t(statusKey(c.status))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {selected !== undefined && draft === undefined && <CountPanel key={selected} id={selected} onEdit={(c) => open(draftFromCount(c))} />}
    </div>
  );
}

function CountForm({
  draft,
  onChange,
  onClose,
  onSaved,
}: {
  readonly draft: CountDraft;
  readonly onChange: (d: CountDraft) => void;
  readonly onClose: () => void;
  readonly onSaved: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const lookups = useDocumentLookups();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const guard = useDraftGuard(draft);
  const transactions = (lookups.data?.transactions ?? []).filter((x) => x.documentType === 'FixedAssets.AssetCount');
  const locations = lookups.data?.locations ?? [];
  const groups = useAssetGroups();
  const employees = lookups.data?.employees ?? [];
  const problems = committeeProblems(draft.committees, draft.locationIds);
  const toggle = (ids: readonly number[], id: number) => (ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]);
  const setCommittee = (no: number, change: (c: CommitteeDraft) => CommitteeDraft) =>
    onChange({ ...draft, committees: draft.committees.map((c) => (c.committeeNo === no ? change(c) : c)) });

  const save = exclusive(async () => {
    setBusy(true);
    setError(undefined);
    try {
      const saved = await countApi.save(draft);
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: countKeys.all });
      notify(t('fa.inv.saved'));
      onSaved(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  const nextNo = Math.max(0, ...draft.committees.map((c) => c.committeeNo)) + 1;
  return (
    <section className="card">
      <h2>{draft.id === null ? t('fa.inv.new') : t('fa.inv.edit')}</h2>
      <div className="cols3">
        <label className="stacked">
          {t('fa.inv.transaction')}
          <select className="cell-input" value={draft.transactionTypeId} onChange={(e) => onChange({ ...draft, transactionTypeId: Number(e.target.value) })}>
            {transactions.map((x) => (
              <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.inv.countDate')}
          <DateInput value={draft.countDate} onChange={(v) => onChange({ ...draft, countDate: v })} aria-label={t('fa.inv.countDate')} />
        </label>
        <label className="stacked">
          {t('fa.inv.dueDate')}
          <DateInput value={draft.dueDate} onChange={(v) => onChange({ ...draft, dueDate: v })} aria-label={t('fa.inv.dueDate')} />
        </label>
        <label className="stacked">
          {t('fa.inv.decision')}
          <input
            className="cell-input"
            value={draft.decisionReference}
            maxLength={100}
            onChange={(e) => onChange({ ...draft, decisionReference: e.target.value })}
          />
        </label>
        <label className="stacked span2">
          {t('fa.asset.notes')}
          <input className="cell-input" value={draft.notes} maxLength={1000} onChange={(e) => onChange({ ...draft, notes: e.target.value })} />
        </label>
      </div>
      <fieldset className="plain">
        <legend>{t('fa.inv.scope')}</legend>
        <label className="check">
          <input type="checkbox" checked={draft.includeAssets} onChange={(e) => onChange({ ...draft, includeAssets: e.target.checked })} />
          {t('fa.inv.kind.1')}
        </label>
        <label className="check">
          <input type="checkbox" checked={draft.includeInUse} onChange={(e) => onChange({ ...draft, includeInUse: e.target.checked })} />
          {t('fa.inv.kind.2')}
        </label>
        <label className="check">
          <input type="checkbox" checked={draft.includeThirdParty} onChange={(e) => onChange({ ...draft, includeThirdParty: e.target.checked })} />
          {t('fa.inv.kind.3')}
        </label>
      </fieldset>
      <fieldset className="plain">
        <legend>{t('fa.inv.locations')}</legend>
        <p className="muted small">{t('fa.inv.locationsHint')}</p>
        {locations.map((l) => (
          <label key={l.id} className="check">
            <input
              type="checkbox"
              checked={draft.locationIds.includes(l.id)}
              onChange={() => onChange({ ...draft, locationIds: toggle(draft.locationIds, l.id) })}
            />
            {l.name}
          </label>
        ))}
      </fieldset>
      {draft.includeAssets && (
        <fieldset className="plain">
          <legend>{t('fa.inv.groups')}</legend>
          <p className="muted small">{t('fa.inv.groupsHint')}</p>
          {(groups.data ?? [])
            .filter((g) => g.nature !== 5 && g.isActive)
            .map((g) => (
              <label key={g.id} className="check">
                <input
                  type="checkbox"
                  checked={draft.groupIds.includes(g.id)}
                  onChange={() => onChange({ ...draft, groupIds: toggle(draft.groupIds, g.id) })}
                />
                {`${g.code} · ${g.name}`}
              </label>
            ))}
        </fieldset>
      )}
      <h3>{t('fa.inv.committees')}</h3>
      {draft.committees.map((c) => (
        <fieldset key={c.committeeNo} className="plain">
          <legend>{c.isCentral ? t('fa.inv.central') : `${t('fa.inv.committee')} ${String(c.committeeNo)}`}</legend>
          <div className="toolbar-row">
            <input
              className="cell-input"
              style={{ width: 'auto' }}
              aria-label={t('fa.inv.committeeName')}
              value={c.name}
              maxLength={100}
              onChange={(e) => setCommittee(c.committeeNo, (x) => ({ ...x, name: e.target.value }))}
            />
            <select
              className="cell-input"
              style={{ width: 'auto' }}
              aria-label={t('fa.inv.addMember')}
              value={0}
              onChange={(e) => {
                const id = Number(e.target.value);
                if (id > 0 && !c.members.some((m) => m.employeeId === id)) {
                  setCommittee(c.committeeNo, (x) => ({ ...x, members: [...x.members, { employeeId: id, isChair: x.members.length === 0 }] }));
                }
              }}
            >
              <option value={0}>{t('fa.inv.addMember')}</option>
              {employees.map((e) => (
                <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
              ))}
            </select>
            {!c.isCentral && (
              <button
                type="button"
                className="btn ghost small"
                onClick={() => onChange({ ...draft, committees: draft.committees.filter((x) => x.committeeNo !== c.committeeNo) })}
              >
                {t('fa.inv.removeCommittee')}
              </button>
            )}
          </div>
          <ul className="plain-list">
            {c.members.map((m) => (
              <li key={m.employeeId}>
                <label className="check">
                  <input
                    type="radio"
                    name={`chair-${String(c.committeeNo)}`}
                    checked={m.isChair}
                    onChange={() =>
                      setCommittee(c.committeeNo, (x) => ({ ...x, members: x.members.map((y) => ({ ...y, isChair: y.employeeId === m.employeeId })) }))
                    }
                  />
                  {employees.find((e) => e.id === m.employeeId)?.name ?? String(m.employeeId)} {m.isChair && `(${t('fa.inv.chair')})`}
                </label>
                <button
                  type="button"
                  className="btn ghost small"
                  onClick={() => setCommittee(c.committeeNo, (x) => ({ ...x, members: x.members.filter((y) => y.employeeId !== m.employeeId) }))}
                >
                  ×
                </button>
              </li>
            ))}
          </ul>
          {!c.isCentral && (
            <div>
              {(draft.locationIds.length === 0 ? locations : locations.filter((l) => draft.locationIds.includes(l.id))).map((l) => (
                <label key={l.id} className="check">
                  <input
                    type="checkbox"
                    checked={c.locationIds.includes(l.id)}
                    onChange={() => setCommittee(c.committeeNo, (x) => ({ ...x, locationIds: toggle(x.locationIds, l.id) }))}
                  />
                  {l.name}
                </label>
              ))}
            </div>
          )}
        </fieldset>
      ))}
      <button
        type="button"
        className="btn ghost"
        onClick={() =>
          onChange({
            ...draft,
            committees: [
              ...draft.committees,
              { committeeNo: nextNo, name: `${t('fa.inv.committee')} ${String(nextNo)}`, isCentral: false, members: [], locationIds: [] },
            ],
          })
        }
      >
        {t('fa.inv.addCommittee')}
      </button>
      {problems.length > 0 && <p className="muted small">{t('fa.inv.committeeProblems')}</p>}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn primary" disabled={busy || problems.length > 0 || draft.transactionTypeId === 0} onClick={() => void save()}>
          {t('common.save')}
        </button>
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
      </div>
    </section>
  );
}

function CountPanel({ id, onEdit }: { readonly id: number; readonly onEdit: (c: AssetCount) => void }) {
  const count = useAssetCount(id);
  const { busy, error, run } = useServerAction(countKeys.all);
  const [location, setLocation] = useState<number | null | undefined>();
  const c = count.data;
  const lines = useAssetCountLines(id, location ?? undefined, location !== undefined && c !== undefined && c.status !== 1);
  if (c === undefined) {
    return count.isError ? <LoadError message={count.error.message} onRetry={() => void count.refetch()} /> : null;
  }
  const central = c.committees.find((m) => m.isCentral);
  const kinds = [c.includeAssets && t('fa.inv.kind.1'), c.includeInUse && t('fa.inv.kind.2'), c.includeThirdParty && t('fa.inv.kind.3')].filter(Boolean);
  const shown = (lines.data ?? []).filter((l) => (location === null ? l.expectedLocationId === null : true));
  return (
    <section className="card" aria-busy={count.isFetching}>
      <h2>{`${c.number} · ${t(statusKey(c.status))}`}</h2>
      <p className="muted small">
        {t('fa.inv.header', { transaction: c.transactionCode, date: dateText(c.countDate) })}
        {c.dueDate !== null && ` · ${t('fa.inv.dueDate')} ${dateText(c.dueDate)}`}
        {c.decisionReference !== null && ` · ${t('fa.inv.decision')} ${c.decisionReference}`}
      </p>
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('fa.inv.locations')}</div>
          <div className="kpi-value">{c.locations.length === 0 ? t('fa.inv.allLocations') : String(c.locations.length)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.inv.lines')}</div>
          <div className="kpi-value">{String(c.lines)}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.inv.checked')}</div>
          <div className="kpi-value">{`${String(progressPercent(c.checked, c.lines))}%`}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('fa.inv.bookValue')}</div>
          <div className="kpi-value">{money(c.bookValue)}</div>
        </div>
      </div>
      <p>
        {`${t('fa.inv.scope')}: ${kinds.join(', ')} · ${c.locations.length === 0 ? t('fa.inv.allLocations') : c.locations.map((l) => l.name).join(', ')}`}
        {c.groups.length > 0 && ` · ${t('fa.inv.groups')}: ${c.groups.map((g) => g.code).join(', ')}`}
      </p>
      {central !== undefined && (
        <p>{`${t('fa.inv.central')}: ${central.members.map((m) => (m.isChair ? `${m.employeeName} (${t('fa.inv.chair')})` : m.employeeName)).join(', ')}`}</p>
      )}
      {c.changedLines > 0 && (
        <div className="banner warn" role="status">
          {t('fa.inv.changed', { count: String(c.changedLines) })}
          <button
            type="button"
            className="btn ghost small"
            disabled={busy}
            onClick={() => void run(() => countApi.refresh(c.id, c.rowVersion), 'fa.inv.refreshed')}
          >
            {t('fa.inv.refresh')}
          </button>
        </div>
      )}
      <ErrorBanner message={error} />
      <div className="actions">
        {c.status === 1 && (
          <button type="button" className="btn ghost" onClick={() => onEdit(c)}>
            {t('common.edit')}
          </button>
        )}
        {c.status === 1 && (
          <button type="button" className="btn primary" disabled={busy} onClick={() => void run(() => countApi.start(c.id, c.rowVersion), 'fa.inv.started')}>
            {t('fa.inv.start')}
          </button>
        )}
        {c.status !== 1 && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => void downloadFile(`/api/fixed-assets/asset-counts/${String(c.id)}/lists`, {}, 'liste-inventariere.pdf')}
          >
            {t('fa.inv.printLists')}
          </button>
        )}
        <button
          type="button"
          className="btn ghost"
          onClick={() => void downloadFile(`/api/fixed-assets/asset-counts/${String(c.id)}/location-labels`, {}, 'etichete-locatii.pdf')}
        >
          {t('fa.inv.locationLabels')}
        </button>
        {c.decisionAttachmentId != null && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => void downloadFile(`/api/fixed-assets/asset-counts/${String(c.id)}/decision`, {}, c.decisionFileName ?? 'decizie.pdf')}
          >
            {t('fa.inv.decisionDownload', { name: c.decisionFileName ?? '' })}
          </button>
        )}
        {c.status !== 4 && c.status !== 9 && (
          <label className="btn ghost">
            {t(c.decisionAttachmentId == null ? 'fa.inv.decisionAttach' : 'fa.inv.decisionReplace')}
            <input
              type="file"
              accept=".pdf,image/*"
              hidden
              disabled={busy}
              onChange={(e) => {
                const file = e.target.files?.[0];
                e.target.value = '';
                if (file !== undefined) void run(() => countApi.attachDecision(c.id, file), 'fa.inv.decisionAttached');
              }}
            />
          </label>
        )}
        {(c.status === 1 || c.status === 2) && (
          <button
            type="button"
            className="btn danger"
            disabled={busy}
            onClick={() => unsavedChanges.whenDiscarded(() => void run(() => countApi.cancel(c.id, c.rowVersion), 'fa.inv.cancelled'), 'form')}
          >
            {t('fa.inv.cancel')}
          </button>
        )}
      </div>
      {c.status !== 1 && (
        <>
          <h3>{t('fa.inv.byLocation')}</h3>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.inv.location')}</th>
                <th scope="col">{t('fa.inv.committee')}</th>
                <th scope="col" className="num">
                  {t('fa.inv.kind.1')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inv.kind.2')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inv.kind.3')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inv.progress')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inv.bookValue')}
                </th>
              </tr>
            </thead>
            <tbody>
              {c.progress.map((p) => {
                const committee = c.committees.find((m) => p.locationId !== null && m.locations.some((l) => l.id === p.locationId)) ?? central;
                const chair = committee?.members.find((m) => m.isChair)?.employeeName;
                const key = p.locationId ?? null;
                return (
                  <tr key={p.locationId ?? 0} className={location === key ? 'sel' : undefined}>
                    <td>
                      <button type="button" className="link" onClick={() => setLocation(key)}>
                        {p.locationName ?? t('fa.inv.noLocation')}
                      </button>
                      {p.finishedAt != null && (
                        <span className="muted small">{` · ${t('fa.inv.locationFinished', { time: formatDateTime(p.finishedAt) })}`}</span>
                      )}
                    </td>
                    <td>{committee === undefined ? '—' : `${committee.name}${chair === undefined ? '' : ` · ${chair}`}`}</td>
                    <td className="num">{String(p.assets)}</td>
                    <td className="num">{String(p.inUseRecords)}</td>
                    <td className="num">{String(p.thirdParty)}</td>
                    <td className="num">{`${String(p.checked)} / ${String(p.lines)}`}</td>
                    <td className="num">{money(p.bookValue)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </>
      )}
      {location !== undefined && shown.length > 0 && (
        <table className="simple" aria-busy={lines.isFetching}>
          <thead>
            <tr>
              <th scope="col">{t('fa.inv.kind')}</th>
              <th scope="col">{t('fa.inv.code')}</th>
              <th scope="col">{t('fa.bt.name')}</th>
              <th scope="col">{t('fa.bt.person')}</th>
              <th scope="col" className="num">
                {t('fa.inv.expected')}
              </th>
              <th scope="col" className="num">
                {t('fa.inv.bookValue')}
              </th>
              <th scope="col">{t('fa.inv.check')}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((l) => (
              <Fragment key={l.id}>
                <tr>
                  <td>{t(kindKey(l.lineKind))}</td>
                  <td>{l.labelCode}</td>
                  <td>
                    {l.name}
                    {l.isConserved && <span className="muted small">{` · ${t('fa.inv.conserved')}`}</span>}
                  </td>
                  <td>{l.expectedEmployeeName ?? '—'}</td>
                  <td className="num">{`${quantityText(l.expectedQuantity)} ${l.uomCode}`}</td>
                  <td className="num">{money(l.bookValue)}</td>
                  <td>{l.checkMode === 2 ? t('fa.inv.documentary') : t('fa.inv.scan')}</td>
                </tr>
                {(l.components ?? []).map((k) => (
                  <tr key={`${l.id}-${k.assetId}`} className="muted">
                    <td />
                    <td>{k.inventoryNumber ?? '—'}</td>
                    <td>{t('fa.inv.componentOf', { label: l.labelCode, name: k.name })}</td>
                    <td />
                    <td />
                    <td className="num">{money(k.bookValue)}</td>
                    <td>{t('fa.inv.withPrincipal')}</td>
                  </tr>
                ))}
              </Fragment>
            ))}
          </tbody>
        </table>
      )}
      {c.status >= 2 && c.status <= 4 && <CountDifferences count={c} />}
      {c.status >= 2 && c.status <= 4 && <LabelRenewals countId={c.id} />}
    </section>
  );
}
