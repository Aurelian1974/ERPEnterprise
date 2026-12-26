import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useNotifier } from '../components/Notifier';
import { Link } from 'react-router';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { t } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import { printInUseLabels } from './labelsApi';
import { IN_USE_PAGE_SIZE, inUseApi, inUseKeys, useInUseRecords, type InUseFilters, type InUseRecordRow } from './inUseApi';
import { useExclusive } from '../components/useExclusive';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';

const idOf = (value: string) => (value === '' ? null : Number(value));

/**
 * Mijloace fixe › Obiecte în folosință (m6-01, pasul M6.1): pozițiile la data aleasă, pe persoană și locație, cu valoarea în afara bilanțului (8035).
 * Cantitatea și valoarea vin din jurnalul mișcărilor; lista e paginată pe server.
 */
export function InUsePage() {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canIssue = (user.data?.permissions ?? []).includes('FixedAssets.InUse.Issue');
  const canPrint = (user.data?.permissions ?? []).includes('FixedAssets.Label.Print');
  // Pozițiile alese pentru etichete (plan 5.1, E9b): rămân alese la reîncărcare și la schimbarea paginii.
  const [selected, setSelected] = useState<ReadonlyMap<number, string>>(new Map());
  const [printing, setPrinting] = useState(false);
  const { notify } = useNotifier();
  const toggle = (r: InUseRecordRow) => {
    const next = new Map(selected);
    if (next.has(r.id)) next.delete(r.id);
    else next.set(r.id, r.individualNumber ?? r.itemCode);
    setSelected(next);
  };
  const printSelected = exclusive(async () => {
    setPrinting(true);
    try {
      await printInUseLabels([...selected.keys()], [...selected.values()], 1, 1);
      notify(t('fa.inuse.labelsPrinted'));
      setSelected(new Map());
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setPrinting(false);
    }
  });
  const lookups = useDocumentLookups();
  const [filters, setFilters] = useState<InUseFilters>({ atDate: todayIso(), employeeId: null, locationId: null, search: '', skip: 0 });
  const records = useInUseRecords(filters);
  // Alt filtru sau alta pagina scoate randul din lista, cu seria scrisa si nesalvata in el (UI-18).
  const update = (patch: Partial<InUseFilters>) => unsavedChanges.whenDiscarded(() => setFilters({ ...filters, ...patch, skip: patch.skip ?? 0 }), 'form');
  const data = records.data;

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faInUse')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faInUse')}</h1>
          <div className="sub2">{t('fa.inuse.subtitle')}</div>
        </div>
        <div className="actions">
          {canPrint && (
            <button type="button" className="btn" disabled={selected.size === 0 || printing} onClick={() => void printSelected()}>
              {t('fa.inuse.printLabels', { count: selected.size })}
            </button>
          )}
          {canIssue && (
            <Link className="btn primary" to="/mijloace-fixe/dare-folosinta?nou=1">
              {t('fa.inuse.new')}
            </Link>
          )}
        </div>
      </div>
      {data !== undefined && (
        <div className="kpi-row">
          <div className="kpi">
            <div className="kpi-label">{t('fa.inuse.kpi.positions')}</div>
            <div className="kpi-value">{data.total}</div>
          </div>
          <div className="kpi">
            <div className="kpi-label">{t('fa.inuse.kpi.value')}</div>
            <div className="kpi-value">{money(data.value)}</div>
          </div>
        </div>
      )}
      <section className="card">
        <div className="cols3">
          <label className="stacked">
            {t('fa.inuse.search')}
            <input className="cell-input" value={filters.search} maxLength={100} onChange={(e) => update({ search: e.target.value })} />
          </label>
          <label className="stacked">
            {t('fa.inuse.atDate')}
            <DateInput value={filters.atDate} onChange={(value) => update({ atDate: value })} aria-label={t('fa.inuse.atDate')} />
          </label>
          <label className="stacked">
            {t('fa.inuse.person')}
            <select className="cell-input" value={filters.employeeId ?? ''} onChange={(e) => update({ employeeId: idOf(e.target.value) })}>
              <option value="">{t('fa.asset.scope.all')}</option>
              {(lookups.data?.employees ?? []).map((e) => (
                <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.inuse.location')}
            <select className="cell-input" value={filters.locationId ?? ''} onChange={(e) => update({ locationId: idOf(e.target.value) })}>
              <option value="">{t('fa.asset.scope.all')}</option>
              {(lookups.data?.locations ?? []).map((l) => (
                <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
              ))}
            </select>
          </label>
        </div>
        {records.isError && data === undefined && <LoadError message={records.error.message} onRetry={() => void records.refetch()} />}
        {data !== undefined && data.rows.length === 0 && <p className="muted">{t('fa.inuse.empty')}</p>}
        {data !== undefined && data.rows.length > 0 && (
          <table className="simple" aria-busy={records.isFetching}>
            <thead>
              <tr>
                {canPrint && (
                  <th scope="col">
                    <span className="sr-only">{t('fa.inuse.col.select')}</span>
                  </th>
                )}
                <th scope="col">{t('fa.inuse.col.number')}</th>
                <th scope="col">{t('fa.inuse.col.item')}</th>
                <th scope="col">{t('fa.inuse.col.serial')}</th>
                <th scope="col">{t('fa.inuse.person')}</th>
                <th scope="col">{t('fa.inuse.location')}</th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.quantity')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.unitValue')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.value')}
                </th>
                <th scope="col">{t('fa.inuse.col.issuedOn')}</th>
                <th scope="col">{t('fa.asset.document')}</th>
              </tr>
            </thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.id}>
                  {canPrint && (
                    <td>
                      <input
                        type="checkbox"
                        checked={selected.has(r.id)}
                        onChange={() => toggle(r)}
                        aria-label={t('fa.inuse.selectRow', { code: r.individualNumber ?? r.itemCode })}
                      />
                    </td>
                  )}
                  <td className="mono">{r.individualNumber ?? '—'}</td>
                  <td>
                    <span className="mono">{r.itemCode}</span> {r.itemName}
                  </td>
                  <td>
                    <SerialCell key={JSON.stringify(filters)} row={r} canEdit={canIssue} />
                  </td>
                  <td>{r.employeeName ?? '—'}</td>
                  <td>
                    {r.locationName ?? '—'}
                    {r.costCenterName == null ? '' : ` · ${r.costCenterName}`}
                  </td>
                  <td className="num">
                    {r.quantity} {r.uomCode}
                  </td>
                  <td className="num">{money(r.unitValue)}</td>
                  <td className="num">{money(r.value)}</td>
                  <td>{dateText(r.issuedOn)}</td>
                  <td>
                    <Link to={`/mijloace-fixe/dare-folosinta?id=${String(r.issueId)}`}>
                      {r.transactionCode} {r.issueNumber ?? ''}
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {data !== undefined && data.total > IN_USE_PAGE_SIZE && (
          <div className="actions">
            <button
              type="button"
              className="btn ghost"
              disabled={filters.skip === 0}
              onClick={() => update({ skip: Math.max(0, filters.skip - IN_USE_PAGE_SIZE) })}
            >
              {t('fa.inuse.prev')}
            </button>
            <span className="muted small">
              {t('fa.inuse.range', { from: filters.skip + 1, to: Math.min(filters.skip + IN_USE_PAGE_SIZE, data.total), total: data.total })}
            </span>
            <button
              type="button"
              className="btn ghost"
              disabled={filters.skip + IN_USE_PAGE_SIZE >= data.total}
              onClick={() => update({ skip: filters.skip + IN_USE_PAGE_SIZE })}
            >
              {t('fa.inuse.next')}
            </button>
          </div>
        )}
        <p className="muted small">{t('fa.inuse.offBalanceNote')}</p>
      </section>
    </div>
  );
}

/** Seria pozitiei (plan 5.1, E9): afișată; cu dreptul de dare în folosință se modifică pe loc. */
function SerialCell({ row, canEdit }: { readonly row: InUseRecordRow; readonly canEdit: boolean }) {
  const exclusive = useExclusive();
  const [editing, setEditing] = useState(false);
  const [value, setValue] = useState(row.serialNumber ?? '');
  useUnsavedChanges(editing && value !== (row.serialNumber ?? ''));
  const [busy, setBusy] = useState(false);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  const save = exclusive(async () => {
    setBusy(true);
    try {
      await inUseApi.setSerialNumber(row.id, value);
      notify(t('fa.inuse.serialSaved'));
      setEditing(false);
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setBusy(false);
    }
  });

  if (!editing) {
    return (
      <>
        <span className="mono">{row.serialNumber ?? '—'}</span>
        {canEdit && (
          <button
            type="button"
            className="link small"
            onClick={() => {
              setValue(row.serialNumber ?? '');
              setEditing(true);
            }}
          >
            {t('fa.inuse.serialEdit')}
          </button>
        )}
      </>
    );
  }
  return (
    <span className="toolbar-row">
      <input
        className="cell-input"
        value={value}
        maxLength={100}
        aria-label={t('fa.inuse.col.serial')}
        autoFocus
        onChange={(e) => setValue(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') void save();
          if (e.key === 'Escape') setEditing(false);
        }}
      />
      <button type="button" className="btn small" disabled={busy} onClick={() => void save()}>
        {t('fa.inuse.serialSave')}
      </button>
      <button type="button" className="btn ghost small" disabled={busy} onClick={() => setEditing(false)}>
        {t('fa.inuse.serialCancel')}
      </button>
    </span>
  );
}
