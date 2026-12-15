import { Link } from 'react-router';
import { DateInput } from '../components/DateInput';
import { problemMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { formatAmount } from '../finance/cashApi';
import { t } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useDocumentLookups } from './documentsApi';
import { useAssetGroups } from './fixedAssetsApi';
import { useDisposalCharges, useDisposalRegister, useDisposalResults, useRecoveredMaterials } from './disposalReportsApi';

// Panourile rapoartelor M5 (pasul M5.7) din pagina Mijloace fixe › Rapoarte; filtrele rămân în pagină, ca exportul să le folosească.

const money = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value));
const assetLink = (id: number, number: string, name: string) => (
  <Link to={`/mijloace-fixe/fise?id=${id}`}>
    <span className="mono">{number}</span> {name}
  </Link>
);
const disposalLink = (id: number, code: string, number: string | null | undefined) => (
  <Link to={`/mijloace-fixe/iesiri?id=${id}`}>
    {code} {number ?? ''}
  </Link>
);
const idOf = (value: string) => (value === '' ? null : Number(value));

function Period({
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
  return (
    <>
      <label>
        {t('fa.report.from')} <DateInput value={from} onChange={onFrom} aria-label={t('fa.report.from')} />
      </label>
      <label>
        {t('fa.report.to')} <DateInput value={to} onChange={onTo} aria-label={t('fa.report.to')} />
      </label>
    </>
  );
}

export function DisposalRegisterReport({
  from,
  to,
  groupId,
  transactionTypeId,
  onFrom,
  onTo,
  onGroup,
  onTransaction,
}: {
  readonly from: string;
  readonly to: string;
  readonly groupId: number | null;
  readonly transactionTypeId: number | null;
  readonly onFrom: (v: string) => void;
  readonly onTo: (v: string) => void;
  readonly onGroup: (v: number | null) => void;
  readonly onTransaction: (v: number | null) => void;
}) {
  const groups = useAssetGroups();
  const lookups = useDocumentLookups();
  const transactions = (lookups.data?.transactions ?? []).filter((x) => x.documentType === 'FixedAssets.AssetDisposal');
  const report = useDisposalRegister(from, to, groupId, transactionTypeId);
  const data = report.data;
  return (
    <>
      <div className="toolbar">
        <Period from={from} to={to} onFrom={onFrom} onTo={onTo} />
        <label>
          {t('fa.report.group')}{' '}
          <select value={groupId ?? ''} onChange={(e) => onGroup(idOf(e.target.value))}>
            <option value="">{t('fa.asset.scope.all')}</option>
            {(groups.data ?? []).map((g) => (
              <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
            ))}
          </select>
        </label>
        <label>
          {t('fa.report.document')}{' '}
          <select value={transactionTypeId ?? ''} onChange={(e) => onTransaction(idOf(e.target.value))}>
            <option value="">{t('fa.asset.scope.all')}</option>
            {transactions.map((x) => (
              <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
            ))}
          </select>
        </label>
      </div>
      <p className="muted small">{t('fa.report.disposalsNote')}</p>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.group')}</th>
            <th>{t('fa.report.partner')}</th>
            <th className="num">{t('fa.mvm.gross')}</th>
            <th className="num">{t('fa.mvm.depreciation')}</th>
            <th className="num">{t('fa.report.impairment')}</th>
            <th className="num">{t('fa.mvm.net')}</th>
            <th className="num">{t('fa.report.taxNet')}</th>
            <th className="num">{t('fa.report.income')}</th>
            <th className="num">{t('fa.report.result')}</th>
          </tr>
        </thead>
        <tbody>
          {(data?.rows ?? []).map((r) => (
            <tr key={`${r.disposalId}-${r.assetId}`}>
              <td>{disposalLink(r.disposalId, r.transactionCode, r.number)}</td>
              <td>{dateText(r.documentDate)}</td>
              <td>
                {assetLink(r.assetId, r.inventoryNumber, r.name)}
                {r.isComponent && <span className="muted small"> ({t('fa.report.component')})</span>}
              </td>
              <td className="mono">{r.assetGroupCode}</td>
              <td>{r.partnerName ?? '—'}</td>
              <td className="num">{money(r.grossValue)}</td>
              <td className="num">{money(r.accumulatedDepreciation)}</td>
              <td className="num">{money(r.impairment)}</td>
              <td className="num">{money(r.netValue)}</td>
              <td className="num">{money(r.taxNetValue)}</td>
              <td className="num">{money(r.incomeAmount)}</td>
              <td className="num">{money(r.result)}</td>
            </tr>
          ))}
          {data?.rows.length === 0 && (
            <tr>
              <td colSpan={12} className="muted">
                {t('fa.report.emptyDisposals')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {data !== undefined && data.totals.length > 0 && (
        <>
          <h3>{t('fa.report.totalsByTransaction')}</h3>
          <table className="simple">
            <thead>
              <tr>
                <th>{t('fa.report.document')}</th>
                <th className="num">{t('fa.report.assets')}</th>
                <th className="num">{t('fa.mvm.gross')}</th>
                <th className="num">{t('fa.mvm.net')}</th>
                <th className="num">{t('fa.report.income')}</th>
                <th className="num">{t('fa.report.result')}</th>
              </tr>
            </thead>
            <tbody>
              {data.totals.map((x) => (
                <tr key={x.transactionCode}>
                  <td className="mono">{x.transactionCode}</td>
                  <td className="num">{x.assets}</td>
                  <td className="num">{money(x.grossValue)}</td>
                  <td className="num">{money(x.netValue)}</td>
                  <td className="num">{money(x.incomeAmount)}</td>
                  <td className="num">{money(x.result)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </>
  );
}

export function DisposalResultsReport({ year, onYear }: { readonly year: number; readonly onYear: (v: number) => void }) {
  const report = useDisposalResults(year);
  const data = report.data;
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
        <span className="muted small">{t('fa.report.disposalResultsNote')}</span>
      </div>
      {report.isError && <LoadError message={problemMessage(report.error)} onRetry={() => void report.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.asset')}</th>
            <th className="num">{t('fa.report.income')}</th>
            <th className="num">{t('fa.mvm.net')}</th>
            <th className="num">{t('fa.report.result')}</th>
          </tr>
        </thead>
        <tbody>
          {(data?.rows ?? []).map((r) => (
            <tr key={`${r.disposalId}-${r.assetId}`}>
              <td>{disposalLink(r.disposalId, r.transactionCode, r.number)}</td>
              <td>{dateText(r.documentDate)}</td>
              <td>{assetLink(r.assetId, r.inventoryNumber, r.name)}</td>
              <td className="num">{money(r.income)}</td>
              <td className="num">{money(r.netValue)}</td>
              <td className="num">{money(r.result)}</td>
            </tr>
          ))}
          {data?.rows.length === 0 && (
            <tr>
              <td colSpan={6} className="muted">
                {t('fa.report.emptyDisposalResults')}
              </td>
            </tr>
          )}
        </tbody>
        {data !== undefined && data.rows.length > 0 && (
          <tfoot>
            <tr>
              <th colSpan={3}>{t('fa.report.total')}</th>
              <th className="num">{money(data.income)}</th>
              <th className="num">{money(data.netValue)}</th>
              <th className="num">{money(data.result)}</th>
            </tr>
          </tfoot>
        )}
      </table>
    </>
  );
}

export function DisposalChargesReport({
  from,
  to,
  employeeId,
  onFrom,
  onTo,
  onEmployee,
}: {
  readonly from: string;
  readonly to: string;
  readonly employeeId: number | null;
  readonly onFrom: (v: string) => void;
  readonly onTo: (v: string) => void;
  readonly onEmployee: (v: number | null) => void;
}) {
  const lookups = useDocumentLookups();
  const rows = useDisposalCharges(from, to, employeeId);
  return (
    <>
      <div className="toolbar">
        <Period from={from} to={to} onFrom={onFrom} onTo={onTo} />
        <label>
          {t('fa.imf.chargeEmployee')}{' '}
          <select value={employeeId ?? ''} onChange={(e) => onEmployee(idOf(e.target.value))}>
            <option value="">—</option>
            {(lookups.data?.employees ?? []).map((x) => (
              <option key={x.id} value={x.id}>{`${x.name} (${x.employeeNo})`}</option>
            ))}
          </select>
        </label>
      </div>
      <p className="muted small">{t('fa.report.chargesNote')}</p>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.asset')}</th>
            <th>{t('fa.report.person')}</th>
            <th className="num">{t('fa.report.amount')}</th>
            <th>{t('fa.report.dueDate')}</th>
            <th>{t('fa.report.decision')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r) => (
            <tr key={`${r.disposalId}-${r.assetId}`}>
              <td>{disposalLink(r.disposalId, 'IMF-LIP', r.number)}</td>
              <td>{dateText(r.documentDate)}</td>
              <td>{assetLink(r.assetId, r.inventoryNumber, r.name)}</td>
              <td>
                {r.personName ?? '—'} <span className="muted small">{t(r.isEmployee ? 'fa.report.employee' : 'fa.report.thirdParty')}</span>
              </td>
              <td className="num">{money(r.amount)}</td>
              <td>{r.dueDate == null ? '—' : dateText(r.dueDate)}</td>
              <td>{r.decisionRef ?? '—'}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={7} className="muted">
                {t('fa.report.emptyCharges')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}

export function RecoveredMaterialsReport({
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
  const rows = useRecoveredMaterials(from, to);
  return (
    <>
      <div className="toolbar">
        <Period from={from} to={to} onFrom={onFrom} onTo={onTo} />
      </div>
      {rows.isError && <LoadError message={problemMessage(rows.error)} onRetry={() => void rows.refetch()} />}
      <table className="simple">
        <thead>
          <tr>
            <th>{t('fa.report.document')}</th>
            <th>{t('fa.report.date')}</th>
            <th>{t('fa.report.material')}</th>
            <th className="num">{t('fa.report.qty')}</th>
            <th className="num">{t('fa.report.unitPrice')}</th>
            <th className="num">{t('fa.report.amount')}</th>
            <th>{t('fa.report.stockIntake')}</th>
          </tr>
        </thead>
        <tbody>
          {(rows.data ?? []).map((r, index) => (
            <tr key={`${r.disposalId}-${r.variantCode}-${index}`}>
              <td>{disposalLink(r.disposalId, 'IMF-CAS', r.number)}</td>
              <td>{dateText(r.documentDate)}</td>
              <td>
                <span className="mono">{r.variantCode}</span> {r.variantName}
              </td>
              <td className="num">{`${r.qty.replace('.', ',')} ${r.uomCode}`}</td>
              <td className="num">{money(r.unitPrice)}</td>
              <td className="num">{money(r.amount)}</td>
              <td>{r.recoveryStockNumber ?? '—'}</td>
            </tr>
          ))}
          {rows.data?.length === 0 && (
            <tr>
              <td colSpan={7} className="muted">
                {t('fa.report.emptyRecoveredMaterials')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </>
  );
}
