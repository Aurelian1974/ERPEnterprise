import { useState } from 'react';
import { X } from 'lucide-react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { LoadError } from '../components/LoadError';
import { useDimensions } from '../dimensions/dimensionsApi';
import { useItemGroups } from '../inventory/countsApi';
import { t, type TextKey } from '../i18n';

/** Cheile de cont care se pot seta pe grupa de articole (C2 3.3). */
export const groupKeys = ['Revenue', 'Expense', 'Stock', 'CostOfSales'] as const;

const keys = { groups: ['finance', 'item-group-accounts'] as const, warehouses: ['finance', 'warehouse-accounts'] as const };

/**
 * Conturile pe grupe de articole si pe gestiuni ale firmei (02.02, C2 3.3; macheta c2-05): venitul, cheltuiala, stocul si costul vanzarilor pe
 * grupa (cautate in sus pe arborele grupelor, inaintea rolului) si contul de stoc al gestiunii, prioritar (357, 354, 8033) sau dupa grupa (371, 378).
 */
export function GroupAccountsSection({
  canManage,
  companyId,
  accountsList,
}: {
  readonly canManage: boolean;
  readonly companyId: number;
  readonly accountsList: string;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const groupAccounts = useQuery({ queryKey: keys.groups, queryFn: async () => unwrap(await api.GET('/api/finance/item-group-accounts')) });
  const warehouseAccounts = useQuery({ queryKey: keys.warehouses, queryFn: async () => unwrap(await api.GET('/api/finance/warehouse-accounts')) });
  const lookups = useItemGroups();
  const warehouses = useDimensions({ type: 'WAREHOUSE', companyId, search: '', includeInactive: false });
  const [group, setGroup] = useState('');
  const [groupKey, setGroupKey] = useState<string>(groupKeys[0]);
  const [groupAccount, setGroupAccount] = useState('');
  const [warehouse, setWarehouse] = useState('');
  const [warehouseAccount, setWarehouseAccount] = useState('');
  const [isOverride, setIsOverride] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const groupGuard = useDraftGuard([group, groupKey, groupAccount]);
  const warehouseGuard = useDraftGuard([warehouse, warehouseAccount, isOverride]);

  const saveGroup = exclusive(async (itemGroupId: number, accountKey: string, accountCode: string | null) => {
    setError(undefined);
    try {
      unwrap(await api.PUT('/api/finance/item-group-accounts', { body: { itemGroupId, accountKey, accountCode } }));
      // Ștergerea unui rând nu atinge atribuirea începută dedesubt.
      if (accountCode !== null) {
        setGroupAccount('');
        groupGuard.markClean();
      }
      notify(accountCode === null ? t('roles.groupRemoved') : t('roles.groupSaved'));
      await queryClient.invalidateQueries({ queryKey: keys.groups });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  const saveWarehouse = exclusive(async (warehouseId: number, accountCode: string | null, override: boolean) => {
    setError(undefined);
    try {
      unwrap(await api.PUT('/api/finance/warehouse-accounts', { body: { warehouseId, accountCode, isOverride: override } }));
      if (accountCode !== null) {
        setWarehouseAccount('');
        warehouseGuard.markClean();
      }
      notify(accountCode === null ? t('roles.warehouseRemoved') : t('roles.warehouseSaved'));
      await queryClient.invalidateQueries({ queryKey: keys.warehouses });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });

  const groups = lookups.data?.groups ?? [];
  const warehouseValues = warehouses.data?.values ?? [];
  return (
    <div className="split">
      <section className="card" aria-label={t('roles.groups')}>
        <h2>{t('roles.groups')}</h2>
        <p className="muted small">{t('roles.groupsHint')}</p>
        {groupAccounts.isError && <LoadError message={groupAccounts.error.message} onRetry={() => void groupAccounts.refetch()} />}
        {lookups.isError && <LoadError message={lookups.error.message} onRetry={() => void lookups.refetch()} />}
        <ErrorBanner message={error} />
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('roles.group')}</th>
              <th scope="col">{t('roles.key')}</th>
              <th scope="col">{t('entry.account')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {(groupAccounts.data ?? []).map((a) => (
              <tr key={a.id}>
                <td>
                  <span className="mono">{a.itemGroupCode}</span> {a.itemGroupName}
                </td>
                <td>{t(`roles.key.${a.accountKey}` as TextKey)}</td>
                <td className="mono strong" title={a.accountName}>
                  {a.accountCode}
                </td>
                <td>
                  {canManage && (
                    <button
                      type="button"
                      className="btn small"
                      aria-label={t('entry.delete')}
                      onClick={() => void saveGroup(a.itemGroupId, a.accountKey, null)}
                    >
                      <X size={14} aria-hidden="true" />
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {canManage && (
          <div className="actions">
            <select className="cell-input" aria-label={t('roles.group')} value={group} onChange={(e) => setGroup(e.target.value)}>
              <option value="">{t('roles.pickGroup')}</option>
              {groups.map((g) => (
                <option key={g.id} value={String(g.id)}>{`${g.code} · ${g.name}`}</option>
              ))}
            </select>
            <select className="cell-input" aria-label={t('roles.key')} value={groupKey} onChange={(e) => setGroupKey(e.target.value)}>
              {groupKeys.map((k) => (
                <option key={k} value={k}>
                  {t(`roles.key.${k}` as TextKey)}
                </option>
              ))}
            </select>
            <input
              className="cell-input mono"
              list={accountsList}
              aria-label={t('entry.account')}
              value={groupAccount}
              maxLength={20}
              onChange={(e) => setGroupAccount(e.target.value)}
            />
            <button
              type="button"
              className="btn primary"
              disabled={group === '' || groupAccount.trim() === ''}
              onClick={() => void saveGroup(Number(group), groupKey, groupAccount.trim())}
            >
              {t('common.save')}
            </button>
          </div>
        )}
      </section>
      <section className="card" aria-label={t('roles.warehouses')}>
        <h2>{t('roles.warehouses')}</h2>
        <p className="muted small">{t('roles.warehousesHint')}</p>
        {warehouseAccounts.isError && <LoadError message={warehouseAccounts.error.message} onRetry={() => void warehouseAccounts.refetch()} />}
        {warehouses.isError && <LoadError message={warehouses.error.message} onRetry={() => void warehouses.refetch()} />}
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('roles.warehouse')}</th>
              <th scope="col">{t('entry.account')}</th>
              <th scope="col">{t('roles.override')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {(warehouseAccounts.data ?? []).map((a) => (
              <tr key={a.id}>
                <td>
                  <span className="mono">{a.warehouseCode}</span> {a.warehouseName}
                </td>
                <td className="mono strong" title={a.accountName}>
                  {a.accountCode}
                </td>
                <td>{a.isOverride ? t('common.yes') : t('common.no')}</td>
                <td>
                  {canManage && (
                    <button type="button" className="btn small" aria-label={t('entry.delete')} onClick={() => void saveWarehouse(a.warehouseId, null, false)}>
                      <X size={14} aria-hidden="true" />
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {canManage && (
          <div className="actions">
            <select className="cell-input" aria-label={t('roles.warehouse')} value={warehouse} onChange={(e) => setWarehouse(e.target.value)}>
              <option value="">{t('roles.pickWarehouse')}</option>
              {warehouseValues.map((w) => (
                <option key={w.id} value={String(w.id)}>{`${w.code} · ${w.name}`}</option>
              ))}
            </select>
            <input
              className="cell-input mono"
              list={accountsList}
              aria-label={t('entry.account')}
              value={warehouseAccount}
              maxLength={20}
              onChange={(e) => setWarehouseAccount(e.target.value)}
            />
            <label className="small">
              <input type="checkbox" checked={isOverride} onChange={(e) => setIsOverride(e.target.checked)} /> {t('roles.override')}
            </label>
            <button
              type="button"
              className="btn primary"
              disabled={warehouse === '' || warehouseAccount.trim() === ''}
              onClick={() => void saveWarehouse(Number(warehouse), warehouseAccount.trim(), isOverride)}
            >
              {t('common.save')}
            </button>
          </div>
        )}
      </section>
    </div>
  );
}
