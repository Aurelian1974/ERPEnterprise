import { Link } from 'react-router';
import { DateInput } from '../components/DateInput';
import { problemMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { formatAmount } from '../finance/cashApi';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useDocumentLookups } from './documentsApi';
import { useAssetGroups } from './fixedAssetsApi';
import {
  useActiveImpairments,
  useAssetMovements,
  useAssetsByResponsible,
  useConservedAssets,
  useValueChangeReport,
  valueChangeKindKey,
} from './operationReportsApi';

// Panourile rapoartelor M4 (pasul M4.9) din pagina Mijloace fixe › Rapoarte; filtrele rămân în pagină, ca exportul să le folosească.

const money = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));
const assetLink = (id: number, number: string, name: string) => (
  <Link to={`/mijloace-fixe/fise?id=${id}`}>
    <span className="mono">{number}</span> {name}
  </Link>
);
const monthText = (iso: string | null | undefined) => (iso != null && iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const idOf = (value: string) => (value === '' ? null : Number(value));

export function ByResponsibleReport({
  employeeId,
  atDate,
  onEmployee,
  onDate,
}: {
  readonly employeeId: number | null;
  readonly atDate: string;
  readonly onEmployee: (value: number | null) => void;
  readonly onDate: (value: string) => void;
}) {
  const lookups = useDocumentLookups();
  const rows = useAssetsByResponsible(employeeId, atDate);
  const values = (rows.data ?? []).some((r) => r.bookGross != null);
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.responsible')}{' '}
          <select value={employeeId ?? ''} onChange={(e) => onEmployee(idOf(e.target.value))}>
            <option value="">—</option>
            {(lookups.data?.employees ?? []).map((x) => (
              <option key={x.id} value={x.id}>{`${x.name} (${x.employeeNo})`}</option>
            ))}
          </select>
        </label>
        <label>
          {t('fa.report.atDate')} <DateInput value={atDate} onChange={onDate} aria-label={t('fa.report.atDate')} />
        </label>
      </div>
      {employeeId === null && <p className="muted">{t('fa.report.chooseResponsible')}</p>}
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      {employeeId !== null && (
        <table className="simple">
          <thead>
            <tr>
              <th>{t('fa.report.asset')}</th>
              <th>{t('fa.report.group')}</th>
              <th>{t('fa.report.serial')}</th>
              <th>{t('fa.report.location')}</th>
              <th>{t('fa.report.since')}</th>
              <th className="num">{t('fa.inuse.col.quantity')}</th>
              {values && <th className="num">{t('fa.report.bookValue')}</th>}
            </tr>
          </thead>
          <tbody>
            {(rows.data ?? []).map((r) => (
              <tr key={`${r.kind}-${String(r.id)}`}>
                <td>
                  {r.kind === 'OB' ? (
                    <>
                      <span className="mono">{r.inventoryNumber}</span> {r.name} <span className="pill">{t('fa.report.inUseObject')}</span>
                    </>
                  ) : (
                    assetLink(r.id, r.inventoryNumber, r.name)
                  )}
                </td>
                <td className="mono">{r.assetGroupCode}</td>
                <td>{r.serialNumber ?? '—'}</td>
                <td>{r.locationName ?? '—'}</td>
                <td>{dateText(r.since)}</td>
                <td className="num">{r.quantity}</td>
                {values && <td className="num">{money(r.bookGross)}</td>}
              </tr>
            ))}
            {rows.data?.length === 0 && (
              <tr>
                <td colSpan={values ? 7 : 6} className="muted">
                  {t('fa.report.emptyByResponsible')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      )}
    </>
  );
}

export function MovementsReport({
  from,
  to,
  onFrom,
  onTo,
}: {
  readonly from: string;
  readonly to: string;
  readonly onFrom: (v: string) => void;
  readonly onTo: (v: string) => void;
}) {
  const rows = useAssetMovements(from, to);
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.from')} <DateInput value={from} onChange={onFrom} aria-label={t('fa.report.from')} />
        </label>
        <label>
          {t('fa.report.to')} <DateInput value={to} onChange={onTo} aria-label={t('fa.report.to')} />
        </label>
      </div>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.transfer')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.fromPlace')}</th>
            <th>{t('fa.report.toPlace')}</th>
            <th>{t('fa.report.receipt')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={`${r.transferId}-${r.assetId}`}>
              <td>
                <Link to={`/mijloace-fixe/bonuri-miscare?id=${r.transferId}`}>
                  {r.transactionCode} {r.number ?? ''}
                </Link>
              </td>
              <td>{dateText(r.documentDate)}</td>
              <td>{assetLink(r.assetId, r.inventoryNumber, r.name)}</td>
              <td>{[r.fromLocationName, r.fromResponsibleName].filter(Boolean).join(' · ') || '—'}</td>
              <td>{[r.toLocationName, r.toResponsibleName].filter(Boolean).join(' · ') || '—'}</td>
              <td>{r.awaitingReceipt ? <span className="pill warn">{t('fa.report.awaiting')}</span> : '—'}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={6} className="muted">
                {t('fa.report.emptyMovements')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

export function ValueChangesReport({
  year,
  groupId,
  onYear,
  onGroup,
}: {
  readonly year: number;
  readonly groupId: number | null;
  readonly onYear: (v: number) => void;
  readonly onGroup: (v: number | null) => void;
}) {
  const groups = useAssetGroups();
  const rows = useValueChangeReport(year, groupId);
  return (
    <>
      <div className="toolbar">
        <label>
          {t('fa.report.year')}{' '}
          <input
            type="number"
            min={2000}
            max={2100}
            value={year}
            onChange={(e) => {
              const v = Number(e.target.value);
              if (v >= 2000 && v <= 2100) onYear(v);
            }}
          />
        </label>
        <label>
          {t('fa.report.group')}{' '}
          <select value={groupId ?? ''} onChange={(e) => onGroup(idOf(e.target.value))}>
            <option value="">{t('fa.asset.scope.all')}</option>
            {(groups.data ?? []).map((g) => (
              <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
            ))}
          </select>
        </label>
      </div>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th className="num">{t('fa.mvm.gross')}</th>
            <th className="num">{t('fa.mvm.depreciation')}</th>
            <th className="num">{t('fa.report.reserve')}</th>
            <th className="num">{t('fa.report.reserveRemaining')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={`${r.documentId}-${r.assetId}`}>
              <td>
                {r.transactionCode} {r.number ?? ''} <span className="muted small">{t(valueChangeKindKey(r.changeKind))}</span>
              </td>
              <td>{dateText(r.documentDate)}</td>
              <td>{assetLink(r.assetId, r.inventoryNumber, r.name)}</td>
              <td className="mono">{r.assetGroupCode}</td>
              <td className="num">{money(r.grossDelta)}</td>
              <td className="num">{money(r.depreciationDelta)}</td>
              <td className="num">{money(r.reserveDelta)}</td>
              <td className="num">{money(r.reserveRemaining)}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={8} className="muted">
                {t('fa.report.emptyValueChanges')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

export function ImpairmentsReport() {
  const rows = useActiveImpairments();
  return (
    <>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th className="num">{t('fa.mvm.gross')}</th>
            <th className="num">{t('fa.mvm.depreciation')}</th>
            <th className="num">{t('fa.report.impairment')}</th>
            <th className="num">{t('fa.report.net')}</th>
            <th>{t('fa.report.lastEvaluation')}</th>
            <th className="num">{t('fa.report.recoverable')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={r.id}>
              <td>{assetLink(r.id, r.inventoryNumber, r.name)}</td>
              <td className="mono">{r.assetGroupCode}</td>
              <td className="num">{money(r.grossValue)}</td>
              <td className="num">{money(r.accumulatedDepreciation)}</td>
              <td className="num">{money(r.impairment)}</td>
              <td className="num">{money(r.netValue)}</td>
              <td>{r.lastNumber == null ? '—' : `${r.lastTransactionCode ?? ''} ${r.lastNumber} · ${dateText(r.lastDate)}`}</td>
              <td className="num">{money(r.lastRecoverableValue)}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={8} className="muted">
                {t('fa.report.emptyImpairments')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

export function ConservationsReport() {
  const rows = useConservedAssets();
  const values = (rows.data ?? []).some((r) => r.bookGross != null);
  return (
    <>
      <p className="muted small">{t('fa.report.conservationsNote')}</p>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.suspendedFrom')}</th>
            <th>{t('fa.report.suspendedBooks')}</th>
            <th className="num">{t('fa.report.suspendedMonths')}</th>
            <th>{t('fa.report.expectedEnd')}</th>
            {values && <th className="num">{t('fa.report.bookValue')}</th>}
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={`${r.conservationId}-${r.id}`}>
              <td>{assetLink(r.id, r.inventoryNumber, r.name)}</td>
              <td>
                <Link to={`/mijloace-fixe/conservare?id=${r.conservationId}`}>{r.number ?? '—'}</Link>
                {r.reasonName == null ? '' : ` · ${r.reasonName}`}
              </td>
              <td>{monthText(r.suspendedFrom)}</td>
              <td>{r.suspendedBooks.map((b) => t(`fa.book.${b}` as TextKey)).join(', ') || '—'}</td>
              <td className="num">{r.suspendedMonths}</td>
              <td>{r.expectedEndDate == null ? '—' : dateText(r.expectedEndDate)}</td>
              {values && <td className="num">{money(r.bookGross)}</td>}
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={values ? 7 : 6} className="muted">
                {t('fa.report.emptyConservations')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
