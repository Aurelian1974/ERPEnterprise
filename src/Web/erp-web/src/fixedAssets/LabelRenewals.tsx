import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { useNotifier } from '../components/Notifier';
import { formatDateTime } from '../format/date';
import { t } from '../i18n';
import { printInUseLabels, printLabels } from './labelsApi';
import { useExclusive } from '../components/useExclusive';

// Coada etichetelor de reînnoit a unui inventar (M7 4.3, pasul M7.7a): mijloacele fixe și obiectele de inventar (plan 5.1, E9b) găsite cu eticheta
// deteriorată (marcate pe telefon), până la tipărirea etichetei; tipărirea din coadă (PDF, cu dreptul de etichetare) le scoate din ea.

export const renewalKeys = { of: (countId: number) => ['fixed-assets', 'asset-counts', 'label-renewals', countId] as const };

export function useLabelRenewals(countId: number) {
  return useQuery({
    queryKey: renewalKeys.of(countId),
    queryFn: async () => unwrap(await api.GET('/api/fixed-assets/asset-counts/label-renewals', { params: { query: { assetCountId: countId } } })),
  });
}

export function LabelRenewals({ countId }: { readonly countId: number }) {
  const exclusive = useExclusive();
  const renewals = useLabelRenewals(countId);
  const user = useCurrentUser();
  const canPrint = user.data?.permissions.includes('FixedAssets.Label.Print') ?? false;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const rows = renewals.data ?? [];
  if (renewals.data === undefined) return null;

  const print = exclusive(async () => {
    setBusy(true);
    try {
      const assets = rows.flatMap((r) => (r.assetId == null ? [] : [{ id: r.assetId, code: r.inventoryNumber }]));
      const records = rows.flatMap((r) => (r.inUseRecordId == null ? [] : [{ id: r.inUseRecordId, code: r.inventoryNumber }]));
      if (assets.length > 0)
        await printLabels(
          assets.map((a) => a.id),
          assets.map((a) => a.code),
          1,
          1,
        );
      if (records.length > 0)
        await printInUseLabels(
          records.map((r) => r.id),
          records.map((r) => r.code),
          1,
          1,
        );
      notify(t('fa.inv.renewalsPrinted'));
      await queryClient.invalidateQueries({ queryKey: renewalKeys.of(countId) });
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setBusy(false);
    }
  });

  return (
    <>
      <h3>{`${t('fa.inv.renewals')} (${String(rows.length)})`}</h3>
      <p className="muted small">{t('fa.inv.renewalsHint')}</p>
      {rows.length === 0 ? (
        <p className="muted">{t('fa.inv.renewalsEmpty')}</p>
      ) : (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.inv.code')}</th>
                <th scope="col">{t('fa.bt.name')}</th>
                <th scope="col">{t('fa.inv.location')}</th>
                <th scope="col">{t('fa.inv.scannedAt')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.lineId}>
                  <td>{r.inventoryNumber}</td>
                  <td>{r.name}</td>
                  <td>{r.locationName ?? '—'}</td>
                  <td>{formatDateTime(r.scannedAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {canPrint && (
            <div className="actions">
              <button type="button" className="btn" disabled={busy} onClick={() => void print()}>
                {t('fa.inv.renewalsPrint')}
              </button>
            </div>
          )}
        </>
      )}
    </>
  );
}
