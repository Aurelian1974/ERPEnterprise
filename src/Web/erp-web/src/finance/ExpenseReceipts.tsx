import { useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { fileToBase64 } from './bankApi';
import { downloadFile } from './paymentOrderApi';

const receiptKeys = (id: number) => ['finance', 'expense-reports', id, 'receipts'] as const;

/**
 * Bonurile și facturile scanate atașate decontului (F1 7, macheta f1-06; RAMAS 2.2): lista cu amprenta fișierului, descărcarea și atașarea
 * (PDF, PNG, JPG, TIFF, cel mult 10 MB) cât timp decontul nu e validat. Atașamentele nu se șterg.
 */
export function ExpenseReceipts({ reportId, canAttach }: { readonly reportId: number; readonly canAttach: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const input = useRef<HTMLInputElement>(null);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const list = useQuery({
    queryKey: receiptKeys(reportId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/finance/expense-reports/{id}/receipts', { params: { path: { id: reportId } }, signal })),
  });

  const attach = exclusive(async (file: File) => {
    setError(undefined);
    setBusy(true);
    try {
      unwrap(
        await api.POST('/api/finance/expense-reports/{id}/receipts', {
          params: { path: { id: reportId } },
          body: { id: reportId, fileName: file.name, content: await fileToBase64(file) },
        }),
      );
      notify(t('receipt.attached'));
      await queryClient.invalidateQueries({ queryKey: receiptKeys(reportId) });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    } finally {
      setBusy(false);
      if (input.current !== null) input.current.value = '';
    }
  });

  const download = reading(async (attachmentId: number) => {
    setError(undefined);
    try {
      const file = unwrap(await api.GET('/api/finance/expense-reports/{id}/receipts/{attachmentId}', { params: { path: { id: reportId, attachmentId } } }));
      downloadFile({ fileName: file.fileName, contentType: file.contentType, contentBase64: file.content });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('app.loadError'));
    }
  });

  return (
    <fieldset className="lines">
      <legend>{t('receipt.title')}</legend>
      {error !== undefined && <ErrorBanner message={error} />}
      {list.isError && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
      {list.data !== undefined &&
        (list.data.length === 0 ? (
          <p className="muted small">{t('receipt.empty')}</p>
        ) : (
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th scope="col">{t('receipt.col.file')}</th>
                <th scope="col">{t('receipt.col.added')}</th>
                <th scope="col">{t('receipt.col.hash')}</th>
              </tr>
            </thead>
            <tbody>
              {list.data.map((r) => (
                <tr key={r.id}>
                  <td>
                    <button type="button" className="link" onClick={() => void download(r.id)}>
                      {r.fileName}
                    </button>
                  </td>
                  <td>
                    {r.createdByName ?? ''} · {new Date(r.createdAt).toLocaleString('ro-RO', { timeZone: 'Europe/Bucharest' })}
                  </td>
                  <td className="muted small" title={r.sha256}>
                    {r.sha256.slice(0, 12)}…
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
      {canAttach && (
        <label className="btn ghost">
          {t('receipt.attach')}
          <input
            ref={input}
            type="file"
            hidden
            disabled={busy}
            accept=".pdf,.png,.jpg,.jpeg,.tif,.tiff"
            onChange={(e) => {
              const file = e.target.files?.[0];
              if (file !== undefined) void attach(file);
            }}
          />
        </label>
      )}
    </fieldset>
  );
}
