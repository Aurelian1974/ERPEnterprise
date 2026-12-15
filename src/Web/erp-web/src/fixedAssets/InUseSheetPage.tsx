import { useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router';
import { problemMessage } from '../api/problem';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { formatAmount } from '../finance/cashApi';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useDocumentLookups } from './documentsApi';
import { inUseSheetApi, sheetQuery, useInUseSheet, useUnconfirmedReceipts, type InUseSheet, type InUseSheetFilters } from './inUseApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const money = (value: string) => formatAmount(value);

/**
 * Mijloace fixe › Fișa pe persoană (m6-03, pasul M6.5): obiectele de inventar ale persoanei sau ale locației la data aleasă (din jurnal, M6-A7),
 * mișcările perioadei, opțional mijloacele fixe ale persoanei, ultima confirmare a primirii și tipărirea PDF cu semnăturile.
 */
export function InUseSheetPage() {
  const lookups = useDocumentLookups();
  const today = todayIso();
  const [filters, setFilters] = useState<InUseSheetFilters>({
    mode: 'person',
    employeeId: null,
    locationId: null,
    date: today,
    from: `${today.slice(0, 4)}-01-01`,
    includeAssets: true,
    includeThirdParty: false,
    showValues: true,
  });
  const sheet = useInUseSheet(filters);
  // Din tabloul de bord (plan 5.1, E9): ?neconfirmate=1 pune lista persoanelor neconfirmate deasupra fișei.
  const [params] = useSearchParams();
  const unconfirmedFirst = params.get('neconfirmate') === '1';
  const [error, setError] = useState<string | undefined>();
  const [printing, setPrinting] = useState(false);
  const update = (patch: Partial<InUseSheetFilters>) => setFilters({ ...filters, ...patch });
  const query = sheetQuery(filters);
  const print = async () => {
    if (query === undefined) return;
    setPrinting(true);
    setError(undefined);
    try {
      await inUseSheetApi.print(query);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setPrinting(false);
    }
  };

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faInUseSheet')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faInUseSheet')}</h1>
          <div className="sub2">{t('fa.sheet.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" disabled={query === undefined || printing} onClick={() => void print()}>
            {t('fa.sheet.print')}
          </button>
        </div>
      </div>
      {unconfirmedFirst && <UnconfirmedSection onPick={(employeeId) => update({ mode: 'person', employeeId })} />}
      <section className="card">
        <div className="chips-row" role="tablist" aria-label={t('fa.sheet.mode')}>
          {(['person', 'location'] as const).map((m) => (
            <button
              key={m}
              type="button"
              role="tab"
              aria-selected={filters.mode === m}
              className={filters.mode === m ? 'chip on' : 'chip'}
              onClick={() => update({ mode: m })}
            >
              {t(`fa.sheet.mode.${m}` as TextKey)}
            </button>
          ))}
        </div>
        <div className="cols3">
          {filters.mode === 'person' ? (
            <label className="stacked">
              {t('fa.inuse.person')}
              <select className="cell-input" value={filters.employeeId ?? ''} onChange={(e) => update({ employeeId: idOf(e.target.value) })}>
                <option value="">{t('fa.sheet.choose')}</option>
                {(lookups.data?.employees ?? []).map((e) => (
                  <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                ))}
              </select>
            </label>
          ) : (
            <label className="stacked">
              {t('fa.inuse.location')}
              <select className="cell-input" value={filters.locationId ?? ''} onChange={(e) => update({ locationId: idOf(e.target.value) })}>
                <option value="">{t('fa.sheet.choose')}</option>
                {(lookups.data?.locations ?? []).map((l) => (
                  <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
                ))}
              </select>
            </label>
          )}
          <label className="stacked">
            {t('fa.sheet.date')}
            <DateInput value={filters.date} onChange={(value) => update({ date: value })} aria-label={t('fa.sheet.date')} />
          </label>
          <label className="stacked">
            {t('fa.sheet.from')}
            <DateInput value={filters.from} onChange={(value) => update({ from: value })} aria-label={t('fa.sheet.from')} />
          </label>
          {filters.mode === 'person' && (
            <label className="check">
              <input type="checkbox" checked={filters.includeAssets} onChange={(e) => update({ includeAssets: e.target.checked })} />
              {t('fa.sheet.includeAssets')}
            </label>
          )}
          <label className="check">
            <input type="checkbox" checked={filters.includeThirdParty} onChange={(e) => update({ includeThirdParty: e.target.checked })} />
            {t('fa.sheet.includeThirdParty')}
          </label>
          <label className="check">
            <input type="checkbox" checked={filters.showValues} onChange={(e) => update({ showValues: e.target.checked })} />
            {t('fa.sheet.showValues')}
          </label>
        </div>
        <ErrorBanner message={error} />
        {query === undefined && <p className="muted">{t('fa.sheet.pick')}</p>}
        {sheet.isError && sheet.data === undefined && <LoadError message={sheet.error.message} onRetry={() => void sheet.refetch()} />}
      </section>
      {query !== undefined && sheet.data !== undefined && <SheetBody sheet={sheet.data} busy={sheet.isFetching} />}
      {!unconfirmedFirst && <UnconfirmedSection onPick={(employeeId) => update({ mode: 'person', employeeId })} />}
    </div>
  );
}

/** Persoanele care nu au confirmat primirea în anul curent (pasul 5.1); alegerea persoanei îi deschide fișa. */
function UnconfirmedSection({ onPick }: { readonly onPick: (employeeId: number) => void }) {
  const list = useUnconfirmedReceipts();
  return (
    <section className="card" aria-busy={list.isFetching}>
      <h2>{t('fa.sheet.unconfirmed', { year: todayIso().slice(0, 4) })}</h2>
      {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
      {list.data?.length === 0 && <p className="muted">{t('fa.sheet.unconfirmedNone')}</p>}
      {list.data !== undefined && list.data.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.inuse.person')}</th>
              <th scope="col" className="num">
                {t('fa.sheet.unconfirmedCount')}
              </th>
              <th scope="col" className="num">
                {t('fa.sheet.positionsCount')}
              </th>
              <th scope="col">{t('fa.sheet.lastConfirmedCol')}</th>
            </tr>
          </thead>
          <tbody>
            {list.data.map((u) => (
              <tr key={u.employeeId}>
                <td>
                  <button type="button" className="link" onClick={() => onPick(u.employeeId)}>{`${u.employeeName} (${u.employeeNo})`}</button>
                </td>
                <td className="num">{u.unconfirmed}</td>
                <td className="num">{u.positions}</td>
                <td>{u.lastConfirmedOn == null ? '—' : dateText(u.lastConfirmedOn)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

/** Corpul fișei (comun cu „Bunurile mele”): pozițiile, mișcările și mijloacele fixe. */
export function SheetBody({
  sheet,
  busy,
  actions,
}: {
  readonly sheet: InUseSheet;
  readonly busy: boolean;
  readonly actions?: (id: number, confirmed: string | null) => ReactNode;
}) {
  return (
    <>
      <section className="card" aria-busy={busy}>
        <h2>{t('fa.sheet.positions')}</h2>
        <p className="muted small">
          {[sheet.employeeName, sheet.locationName].filter((s) => s != null).join(' · ')} · {t('fa.sheet.atDate', { date: dateText(sheet.date) })}
          {sheet.value != null && ` · ${t('fa.sheet.total', { value: money(sheet.value) })}`}
          {' · '}
          {sheet.lastConfirmedOn == null ? t('fa.sheet.notConfirmed') : t('fa.sheet.lastConfirmed', { date: dateText(sheet.lastConfirmedOn) })}
        </p>
        {sheet.positions.length === 0 ? (
          <p className="muted">{t('fa.inuse.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.inuse.col.item')}</th>
                <th scope="col">{t('fa.inuse.col.number')}</th>
                {sheet.employeeId == null && <th scope="col">{t('fa.inuse.person')}</th>}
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
                <th scope="col">{t('fa.sheet.confirmed')}</th>
                {actions !== undefined && <th scope="col" />}
              </tr>
            </thead>
            <tbody>
              {sheet.positions.map((p) => (
                <tr key={p.id}>
                  <td>
                    <span className="mono">{p.itemCode}</span> {p.itemName}
                  </td>
                  <td className="mono">{p.individualNumber ?? '—'}</td>
                  {sheet.employeeId == null && <td>{p.employeeName ?? '—'}</td>}
                  <td className="num">
                    {p.quantity} {p.uomCode}
                  </td>
                  <td className="num">{p.unitValue == null ? '—' : money(p.unitValue)}</td>
                  <td className="num">{p.value == null ? '—' : money(p.value)}</td>
                  <td>{dateText(p.issuedOn)}</td>
                  <td>
                    {p.transactionCode} {p.issueNumber ?? ''}
                  </td>
                  <td>{p.lastConfirmedOn == null ? '—' : dateText(p.lastConfirmedOn)}</td>
                  {actions !== undefined && <td>{actions(p.id, p.lastConfirmedOn)}</td>}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {sheet.assets != null && (
        <section className="card">
          <h2>{t('fa.sheet.assets')}</h2>
          {sheet.assets.length === 0 ? (
            <p className="muted">{t('fa.sheet.noAssets')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('fa.sheet.inventoryNumber')}</th>
                  <th scope="col">{t('fa.inuse.col.item')}</th>
                  <th scope="col">{t('fa.inuse.location')}</th>
                  <th scope="col">{t('fa.sheet.since')}</th>
                  <th scope="col" className="num">
                    {t('fa.inuse.col.value')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {sheet.assets.map((a) => (
                  <tr key={a.id}>
                    <td className="mono">{a.inventoryNumber}</td>
                    <td>{a.name}</td>
                    <td>{a.locationName ?? '—'}</td>
                    <td>{dateText(a.since)}</td>
                    <td className="num">{a.bookGross == null ? '—' : money(a.bookGross)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      )}
      {sheet.thirdParty != null && (
        <section className="card">
          <h2>{t('fa.sheet.thirdParty')}</h2>
          {sheet.thirdParty.length === 0 ? (
            <p className="muted">{t('fa.sheet.noThirdParty')}</p>
          ) : (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('fa.sheet.inventoryNumber')}</th>
                  <th scope="col">{t('fa.inuse.col.item')}</th>
                  <th scope="col">{t('fa.sheet.owner')}</th>
                  <th scope="col">{t('fa.sheet.contract')}</th>
                  <th scope="col">{t('fa.inuse.location')}</th>
                  <th scope="col">{t('fa.sheet.since')}</th>
                  <th scope="col" className="num">
                    {t('fa.sheet.declaredValue')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {sheet.thirdParty.map((a) => (
                  <tr key={a.id}>
                    <td className="mono">{a.inventoryNumber ?? '—'}</td>
                    <td>
                      {a.name} <span className="muted small">{a.offBalanceAccountCode}</span>
                    </td>
                    <td>{a.ownerName}</td>
                    <td>
                      {a.contractNumber ?? '—'}
                      {a.contractEnd == null ? '' : ` · ${dateText(a.contractEnd)}`}
                    </td>
                    <td>{a.locationName}</td>
                    <td>{dateText(a.receivedOn)}</td>
                    <td className="num">{a.declaredValue == null ? '—' : money(a.declaredValue)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      )}
      {sheet.thirdPartyMovements != null && sheet.thirdPartyMovements.length > 0 && (
        <section className="card">
          <h2>{t('fa.sheet.thirdPartyMoves')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.sheet.moveDate')}</th>
                <th scope="col">{t('fa.sheet.moveKind')}</th>
                <th scope="col">{t('fa.sheet.inventoryNumber')}</th>
                <th scope="col">{t('fa.inuse.col.item')}</th>
                <th scope="col">{t('fa.sheet.owner')}</th>
                <th scope="col" className="num">
                  {t('fa.sheet.declaredValue')}
                </th>
              </tr>
            </thead>
            <tbody>
              {sheet.thirdPartyMovements.map((m) => (
                <tr key={`${String(m.id)}-${m.received ? 'in' : 'out'}`}>
                  <td>{dateText(m.date)}</td>
                  <td>{t(m.received ? 'fa.sheet.moveReceived' : 'fa.sheet.moveReturned')}</td>
                  <td className="mono">{m.inventoryNumber ?? '—'}</td>
                  <td>{m.name}</td>
                  <td>{m.ownerName}</td>
                  <td className="num">{m.declaredValue == null ? '—' : money(m.declaredValue)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
      {sheet.movements.length > 0 && (
        <section className="card">
          <h2>{t('fa.sheet.movements')}</h2>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.sheet.date')}</th>
                <th scope="col">{t('fa.sheet.movement')}</th>
                <th scope="col">{t('fa.inuse.col.item')}</th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.quantity')}
                </th>
                <th scope="col" className="num">
                  {t('fa.inuse.col.value')}
                </th>
                <th scope="col">{t('fa.asset.document')}</th>
              </tr>
            </thead>
            <tbody>
              {sheet.movements.map((m, i) => (
                <tr key={`${String(m.inUseRecordId)}-${String(i)}`}>
                  <td>{dateText(m.movementDate)}</td>
                  <td>{t(`fa.sheet.mv.${m.movementType}` as TextKey)}</td>
                  <td>
                    {m.itemName}
                    {m.individualNumber == null ? '' : ` (${m.individualNumber})`}
                  </td>
                  <td className="num">{m.quantity}</td>
                  <td className="num">{m.value == null ? '—' : money(m.value)}</td>
                  <td>
                    {m.transactionCode ?? ''} {m.documentNumber ?? ''}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </>
  );
}
