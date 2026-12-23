import { decimalOf } from '../format/money';
import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { formatAmount } from '../finance/cashApi';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { parseAmount } from './fixedAssetsApi';
import { assetKeys, type AssetDetail } from './registerApi';

// Tab-ul „Subvenții” al fisei (M7, raspunsul 14 al contabilului): subventiile pentru investitii 4751/4752/4758 urmarite pe fisa;
// incasarea o inregistreaza Finantele, iar rularea de amortizare le reia pe venituri (7584) proportional cu amortizarea.

export const SUBSIDY_ACCOUNTS = ['4751', '4752', '4758'] as const;

export interface SubsidyDraft {
  readonly subsidyAccount: string;
  readonly amount: string;
  readonly grantDate: string;
  readonly documentRef: string;
  readonly notes: string;
}

export const emptySubsidy: SubsidyDraft = { subsidyAccount: '4751', amount: '', grantDate: '', documentRef: '', notes: '' };

/** Erorile formularului; serverul verifica si plafonul (valoarea neta minus subventiile ramase) si rularile validate. */
export function subsidyErrors(draft: SubsidyDraft): TextKey[] {
  const errors: TextKey[] = [];
  const amount = parseAmount(draft.amount);
  if (amount === undefined || amount <= 0) {
    errors.push('fa.subsidy.amountInvalid');
  }
  if (draft.grantDate === '') {
    errors.push('fa.subsidy.dateRequired');
  }
  if (draft.documentRef.trim() === '') {
    errors.push('fa.subsidy.documentRequired');
  }
  return errors;
}

export function subsidyBody(assetId: number, draft: SubsidyDraft) {
  return {
    assetId,
    subsidyAccount: draft.subsidyAccount,
    amount: decimalOf(parseAmount(draft.amount) ?? 0),
    grantDate: draft.grantDate,
    documentRef: draft.documentRef.trim(),
    notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
  };
}

const subsidyKey = (assetId: number) => [...assetKeys.detail(assetId), 'subsidies'] as const;

export function SubsidiesTab({ asset }: { readonly asset: AssetDetail }) {
  const user = useCurrentUser();
  const canEdit = (user.data?.permissions.includes('FixedAssets.Intake.Validate') ?? false) && asset.status >= 1 && asset.status <= 3;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const query = useQuery({
    queryKey: subsidyKey(asset.id),
    queryFn: async () => unwrap(await api.GET('/api/fixed-assets/assets/{id}/subsidies', { params: { path: { id: asset.id } } })),
  });
  const [draft, setDraft] = useState<SubsidyDraft>(emptySubsidy);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const errors = subsidyErrors(draft);

  const run = async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    setBusy(true);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: subsidyKey(asset.id) });
      notify(t(message));
      return true;
    } catch (e) {
      setError(problemMessage(e));
      return false;
    } finally {
      setBusy(false);
    }
  };
  const add = async () => {
    const ok = await run(
      async () =>
        unwrap(
          await api.POST('/api/fixed-assets/assets/{id}/subsidies', {
            params: { path: { id: asset.id } },
            body: subsidyBody(asset.id, draft),
          }),
        ),
      'fa.subsidy.added',
    );
    if (ok) {
      setDraft(emptySubsidy);
    }
  };
  const remove = (id: number) =>
    run(
      async () =>
        unwrap(
          await api.DELETE('/api/fixed-assets/asset-subsidies/{id}', {
            params: { path: { id } },
          }),
        ),
      'fa.subsidy.deleted',
    );

  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={query.error.message} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = query.data;
  const set = (patch: Partial<SubsidyDraft>) => setDraft({ ...draft, ...patch });

  return (
    <>
      <p className="muted">{t('fa.subsidy.hint')}</p>
      {data.items.length === 0 ? (
        <p className="muted">{t('fa.subsidy.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th>{t('fa.subsidy.account')}</th>
              <th>{t('fa.subsidy.grantDate')}</th>
              <th>{t('fa.subsidy.document')}</th>
              <th className="num">{t('fa.subsidy.amount')}</th>
              <th>{t('fa.subsidy.notes')}</th>
              {canEdit && <th aria-label={t('common.actions')} />}
            </tr>
          </thead>
          <tbody>
            {data.items.map((s) => (
              <tr key={s.id}>
                <td className="mono">{s.subsidyAccount}</td>
                <td>{dateText(s.grantDate)}</td>
                <td>{s.documentRef}</td>
                <td className="num">{formatAmount(s.amount)}</td>
                <td>{s.notes ?? ''}</td>
                {canEdit && (
                  <td>
                    <button type="button" className="btn ghost" disabled={busy} onClick={() => void remove(s.id)}>
                      {t('common.delete')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p>
        <strong>{t('fa.subsidy.remaining')}:</strong> {formatAmount(data.remaining)}
      </p>
      <ErrorBanner message={error} />
      {canEdit && (
        <fieldset className="form-grid">
          <legend>{t('fa.subsidy.new')}</legend>
          <label>
            {t('fa.subsidy.account')}
            <select value={draft.subsidyAccount} onChange={(e) => set({ subsidyAccount: e.target.value })}>
              {SUBSIDY_ACCOUNTS.map((a) => (
                <option key={a} value={a}>
                  {t(`fa.subsidy.account.${a}`)}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('fa.subsidy.grantDate')}
            <DateInput value={draft.grantDate} onChange={(value) => set({ grantDate: value })} />
          </label>
          <label>
            {t('fa.subsidy.document')}
            <input value={draft.documentRef} maxLength={100} onChange={(e) => set({ documentRef: e.target.value })} />
          </label>
          <label>
            {t('fa.subsidy.amount')}
            <input className="num" inputMode="decimal" value={draft.amount} onChange={(e) => set({ amount: e.target.value })} />
          </label>
          <label>
            {t('fa.subsidy.notes')}
            <input value={draft.notes} maxLength={400} onChange={(e) => set({ notes: e.target.value })} />
          </label>
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy || errors.length > 0} onClick={() => void add()}>
              {t('fa.subsidy.add')}
            </button>
          </div>
        </fieldset>
      )}
    </>
  );
}
