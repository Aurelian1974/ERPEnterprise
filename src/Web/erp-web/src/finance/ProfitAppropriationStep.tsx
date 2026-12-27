import { useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { PartnerPicker } from '../inventory/LotPickers';
import { isoToRo } from '../partners/partnerModel';
import { fileToBase64 } from './bankApi';
import { formatAmount } from './cashApi';
import { downloadFile } from './paymentOrderApi';
import { decimalForApi } from '../format/typedNumber';

type Line = { readonly key: number; accountCode: string; amountRon: string; partner: { id: number; name: string } | undefined };

/** Conturile creditate permise de sablon (C3 3.6 pasul 6): dividende 457, rezerve 106x, capital 1012; aceleasi ca pe server. */
export const appropriationPrefixes = ['457', '106', '1012'] as const;
export const isAppropriationAccount = (code: string) => appropriationPrefixes.some((p) => code.startsWith(p));

let lineKey = 0;
const emptyLine = (): Line => ({ key: ++lineKey, accountCode: '', amountRon: '', partner: undefined });

const download = (file: components['schemas']['DownloadedFile']) =>
  downloadFile({ fileName: file.fileName, contentType: file.contentType, contentBase64: file.content });

/**
 * Pasul „Repartizarea profitului” al inchiderii anului (C3 3.6 pasul 6; macheta c3-05): repartizarile anului cu hotararea AGA si nota lor, apoi
 * sablonul pentru o hotarare noua (1171 = 457, 106x, 1012), care scrie nota manuala ciorna, validata apoi din Note contabile.
 */
export function ProfitAppropriationStep({ year, canDraft }: { readonly year: number; readonly canDraft: boolean }) {
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [journalId, setJournalId] = useState<number | undefined>();
  const [decisionDate, setDecisionDate] = useState('');
  const [decisionNumber, setDecisionNumber] = useState('');
  const [lines, setLines] = useState<Line[]>(() => [emptyLine()]);
  const [file, setFile] = useState<File | undefined>();
  const fileInput = useRef<HTMLInputElement>(null);
  const guard = useDraftGuard(canDraft ? [journalId, decisionDate, decisionNumber, lines.map((l) => [l.accountCode, l.amountRon, l.partner?.id])] : null);
  const key = ['finance', 'profit-appropriations', year] as const;
  const list = useQuery({
    queryKey: key,
    queryFn: async () => unwrap(await api.GET('/api/finance/fiscal-years/{year}/profit-appropriations', { params: { path: { year } } })),
  });
  const journals = useQuery({ queryKey: ['finance', 'journals'], enabled: canDraft, queryFn: async () => unwrap(await api.GET('/api/finance/journals')) });
  const accounts = useQuery({
    queryKey: ['finance', 'gl-accounts'],
    enabled: canDraft,
    queryFn: async () => unwrap(await api.GET('/api/finance/gl-accounts')),
  });
  const allowed = useMemo(
    () => new Map((accounts.data ?? []).filter((a) => a.isPostable && a.isActive && isAppropriationAccount(a.code)).map((a) => [a.code, a])),
    [accounts.data],
  );
  const journal = journalId ?? journals.data?.[0]?.id;

  const perform = async (action: () => Promise<unknown>, message: Parameters<typeof t>[0], after?: () => void) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      after?.();
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const run = exclusive(perform);
  const read = reading(perform);

  const update = (k: number, patch: Partial<Line>) => setLines((all) => all.map((l) => (l.key === k ? { ...l, ...patch } : l)));
  const ready =
    journal !== undefined &&
    decisionDate !== '' &&
    decisionNumber.trim() !== '' &&
    file !== undefined &&
    lines.every((l) => allowed.has(l.accountCode.trim()) && l.amountRon.trim() !== '');

  const submit = () =>
    void run(
      async () => {
        if (journal === undefined || file === undefined) return;
        unwrap(
          await api.POST('/api/finance/fiscal-years/{year}/profit-appropriations', {
            params: { path: { year } },
            body: {
              year,
              journalId: journal,
              decisionDate,
              decisionNumber: decisionNumber.trim(),
              fileName: file.name,
              content: await fileToBase64(file),
              lines: lines.map((l) => ({
                accountId: allowed.get(l.accountCode.trim())?.id ?? 0,
                amountRon: decimalForApi(l.amountRon),
                partnerId: l.partner?.id ?? null,
              })),
            },
          }),
        );
      },
      'appropriation.saved',
      () => {
        guard.markClean();
        setDecisionNumber('');
        setLines([emptyLine()]);
        setFile(undefined);
        if (fileInput.current !== null) fileInput.current.value = '';
      },
    );

  return (
    <div>
      <div className="small">{t('appropriation.hint')}</div>
      {[list, journals, accounts].map((q, i) => q.isError && <LoadError key={i} message={q.error.message} onRetry={() => void q.refetch()} />)}
      {(list.data ?? []).length > 0 && (
        <table className="partner-list cash-list">
          <tbody>
            {(list.data ?? []).map((p) => (
              <tr key={p.id}>
                <td>{t('appropriation.decision', { number: p.decisionNumber, date: isoToRo(p.decisionDate) })}</td>
                <td className="num">{formatAmount(p.amountRon)}</td>
                <td className="small">{p.entryStatus === 1 ? t('appropriation.draft') : t('appropriation.posted', { number: String(p.entryNumber ?? '') })}</td>
                <td>
                  {p.attachmentId != null && (
                    <button
                      type="button"
                      className="btn ghost small"
                      onClick={() =>
                        void read(
                          async () =>
                            download(
                              unwrap(
                                await api.GET('/api/finance/fiscal-years/{year}/profit-appropriations/{id}/decision', { params: { path: { year, id: p.id } } }),
                              ),
                            ),
                          'appropriation.downloaded',
                        )
                      }
                    >
                      {t('appropriation.openDecision')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canDraft && (
        <div className="settings-form">
          <select className="cell-input" aria-label={t('appropriation.journal')} value={journal ?? ''} onChange={(e) => setJournalId(Number(e.target.value))}>
            {(journals.data ?? []).map((j) => (
              <option key={j.id} value={j.id}>
                {j.code} · {j.name}
              </option>
            ))}
          </select>
          <label>
            {t('appropriation.decisionDate')}
            <input type="date" className="cell-input" value={decisionDate} onChange={(e) => setDecisionDate(e.target.value)} />
          </label>
          <label>
            {t('appropriation.decisionNumber')}
            <input className="cell-input" maxLength={50} value={decisionNumber} onChange={(e) => setDecisionNumber(e.target.value)} />
          </label>
          <datalist id="appropriation-accounts">
            {[...allowed.values()].map((a) => (
              <option key={a.id} value={a.code}>
                {a.name}
              </option>
            ))}
          </datalist>
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th scope="col">{t('entry.account')}</th>
                <th scope="col">{t('appropriation.amount')}</th>
                <th scope="col">{t('manual.partner')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => (
                <tr key={l.key}>
                  <td>
                    <input
                      className="cell-input mono"
                      list="appropriation-accounts"
                      aria-label={t('entry.account')}
                      value={l.accountCode}
                      onChange={(e) => update(l.key, { accountCode: e.target.value })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      aria-label={t('appropriation.amount')}
                      value={l.amountRon}
                      onChange={(e) => update(l.key, { amountRon: e.target.value })}
                    />
                  </td>
                  <td>
                    <PartnerPicker value={l.partner} placeholder={t('manual.partner')} onChange={(p) => update(l.key, { partner: p })} />
                  </td>
                  <td>
                    {lines.length > 1 && (
                      <button type="button" className="btn ghost small" onClick={() => setLines((all) => all.filter((x) => x.key !== l.key))}>
                        {t('appropriation.removeLine')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="actions">
            <button type="button" className="btn ghost small" onClick={() => setLines((all) => [...all, emptyLine()])}>
              {t('appropriation.addLine')}
            </button>
            <label>
              {t('appropriation.file')}
              <input ref={fileInput} type="file" accept=".pdf,.png,.jpg,.jpeg,.tif,.tiff" onChange={(e) => setFile(e.target.files?.[0])} />
            </label>
            <button type="button" className="btn primary" disabled={!ready} onClick={submit}>
              {t('appropriation.draftEntry')}
            </button>
          </div>
        </div>
      )}
      <ErrorBanner message={error} />
    </div>
  );
}
