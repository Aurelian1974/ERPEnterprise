import { useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { fileToBase64 } from './bankApi';
import { formatAmount } from './cashApi';
import { downloadFile } from './paymentOrderApi';

const download = (file: components['schemas']['DownloadedFile']) =>
  downloadFile({ fileName: file.fileName, contentType: file.contentType, contentBase64: file.content });

/** Prima zi a lunii alese (aaaa-ll) pentru luna de start. */
export const monthStart = (month: string) => `${month}-01`;

/**
 * Soldurile initiale la punerea in functiune (C3 3.7; macheta c3-05; Fin 1.28): importul curent cu randurile lui, sablonul Excel, citirea
 * fisierului (luna de start, ciorna), validarea si anularea. Fara dreptul de import, doar starea.
 */
export function OpeningBalancesSection({ canImport }: { readonly canImport: boolean }) {
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [month, setMonth] = useState('');
  const file = useRef<HTMLInputElement>(null);
  const data = useQuery({ queryKey: ['finance', 'opening-balances'], queryFn: async () => unwrap(await api.GET('/api/finance/gl-opening-balances')) });
  const o = data.data;

  const perform = async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const run = exclusive(perform);
  const read = reading(perform);

  const upload = (picked: File | undefined) => {
    if (picked === undefined || month === '') return;
    void run(async () => {
      unwrap(
        await api.POST('/api/finance/gl-opening-balances/excel', {
          body: { startDate: monthStart(month), fileName: picked.name, fileBase64: await fileToBase64(picked) },
        }),
      );
      if (file.current !== null) file.current.value = '';
    }, 'opening.read');
  };

  if (o == null && !canImport) {
    return null;
  }

  return (
    <div className="opening-balances">
      <h3>{t('opening.title')}</h3>
      {o != null && (
        <p className="muted small">
          {t('year.openingImport', { start: isoToRo(o.startDate), state: t(`year.import.${String(o.status)}` as TextKey), rows: o.rows.length })}
          {o.fileName != null && ` · ${o.fileName}`}
        </p>
      )}
      {o != null && o.status === 1 && o.rows.length > 0 && (
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">{t('entry.account')}</th>
              <th scope="col">{t('manual.partner')}</th>
              <th scope="col" className="num">
                {t('opening.openingDebit')}
              </th>
              <th scope="col" className="num">
                {t('opening.openingCredit')}
              </th>
              <th scope="col" className="num">
                {t('opening.closingDebit')}
              </th>
              <th scope="col" className="num">
                {t('opening.closingCredit')}
              </th>
            </tr>
          </thead>
          <tbody>
            {o.rows.slice(0, 200).map((r) => (
              <tr key={r.rowNumber}>
                <td className="mono">{r.accountCode}</td>
                <td>{r.partnerName ?? ''}</td>
                <td className="num">{formatAmount(r.openingDebit)}</td>
                <td className="num">{formatAmount(r.openingCredit)}</td>
                <td className="num">{formatAmount(r.closingDebit)}</td>
                <td className="num">{formatAmount(r.closingCredit)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canImport && (
        <div className="actions">
          <button
            type="button"
            className="btn ghost small"
            onClick={() => void read(async () => download(unwrap(await api.GET('/api/finance/gl-opening-balances/template'))), 'opening.templateDone')}
          >
            {t('opening.template')}
          </button>
          {(o == null || o.status !== 2) && (
            <>
              <label>
                {t('opening.startMonth')}
                <input type="month" className="cell-input" value={month} onChange={(e) => setMonth(e.target.value)} />
              </label>
              <label>
                {t('opening.file')}
                <input ref={file} type="file" accept=".xlsx" disabled={month === ''} onChange={(e) => upload(e.target.files?.[0])} />
              </label>
            </>
          )}
          {o != null && o.status === 1 && (
            <button
              type="button"
              className="btn primary"
              onClick={() =>
                void run(
                  async () => unwrap(await api.POST('/api/finance/gl-opening-balances/{id}/validate', { params: { path: { id: o.id } } })),
                  'opening.validated',
                )
              }
            >
              {t('opening.validate')}
            </button>
          )}
          {o != null && o.status === 2 && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                void run(
                  async () => unwrap(await api.POST('/api/finance/gl-opening-balances/{id}/cancel', { params: { path: { id: o.id } } })),
                  'opening.cancelled',
                )
              }
            >
              {t('opening.cancel')}
            </button>
          )}
        </div>
      )}
      <ErrorBanner message={error} />
    </div>
  );
}
