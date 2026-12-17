import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { formatDate } from '../format/date';
import { t, type TextKey } from '../i18n';
import {
  blockApi,
  blockKeys,
  ITEM_BLOCK_FLAGS,
  maskOf,
  PARTNER_BLOCK_FLAGS,
  useItemBlock,
  usePartnerBlock,
  type ItemBlock,
  type PartnerBlock,
} from './blockApi';
import { partnerKeys } from './partnerApi';
import { moneyText, useCustomerTerms } from '../sales/salesApi';

function problem(error: unknown): string {
  if (!(error instanceof ApiError)) {
    return error instanceof Error ? error.message : t('app.loadError');
  }
  const messages = Object.values(error.fieldErrors).flat();
  return messages.length > 0 ? [...new Set(messages)].join(' · ') : error.message;
}

const flagLabel = (kind: 'partner' | 'item', flag: number) => t(`block.${kind}.${flag}` as TextKey);

/**
 * Tab-ul „Blocare și credit” al partenerului (02.01, 3.6 punctul 6): blocarea partiala (vanzare, achizitie, plati) cu motiv,
 * comuna tuturor firmelor, si limita de credit din conditiile clientului pe firma curenta (Vanzari), doar de citit.
 */
export function PartnerBlockTab({
  partnerId,
  active,
  canManage,
  credit,
  onOpenSales,
}: {
  readonly partnerId: number;
  readonly active: boolean;
  readonly canManage: boolean;
  /** Sectiunea limitei de credit apare la clienti, cu modulul Vanzari licentiat. */
  readonly credit: boolean;
  /** Deschide fila Vanzari; lipseste cand utilizatorul nu poate vedea conditiile clientului. */
  readonly onOpenSales: (() => void) | undefined;
}) {
  const query = usePartnerBlock(partnerId, active);
  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={problem(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body block-tab">
      <BlockForm
        key={`b-${query.data.blockRowVersion ?? 'nou'}`}
        kind="partner"
        id={partnerId}
        block={query.data}
        rowVersion={query.data.blockRowVersion}
        canManage={canManage}
      />
      {credit && <CreditSummary partnerId={partnerId} onOpenSales={onOpenSales} />}
    </div>
  );
}

/** Tab-ul „Blocare” al articolului: vanzare, achizitie, cu motiv. */
export function ItemBlockTab({ itemId, active, canManage }: { readonly itemId: number; readonly active: boolean; readonly canManage: boolean }) {
  const query = useItemBlock(itemId, active);
  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={problem(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body block-tab">
      <BlockForm key={query.data.rowVersion ?? 'nou'} kind="item" id={itemId} block={query.data} rowVersion={query.data.rowVersion} canManage={canManage} />
    </div>
  );
}

function BlockForm({
  kind,
  id,
  block,
  rowVersion,
  canManage,
}: {
  readonly kind: 'partner' | 'item';
  readonly id: number;
  readonly block: PartnerBlock | ItemBlock;
  readonly rowVersion: string | null | undefined;
  readonly canManage: boolean;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const flags = kind === 'partner' ? PARTNER_BLOCK_FLAGS : ITEM_BLOCK_FLAGS;
  const [mask, setMask] = useState(block.blockedFor);
  const [reason, setReason] = useState(block.reason ?? '');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const dirty = mask !== block.blockedFor || (mask > 0 && reason !== (block.reason ?? ''));
  const guard = useUnsavedChanges(dirty);
  const all = maskOf(flags);

  const save = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const value = mask === 0 ? null : reason.trim();
      if (kind === 'partner') {
        await blockApi.setPartner(id, mask, value, rowVersion ?? null);
      } else {
        await blockApi.setItem(id, mask, value, rowVersion ?? null);
      }
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: kind === 'partner' ? blockKeys.partner(id) : blockKeys.item(id) });
      if (kind === 'partner') {
        await queryClient.invalidateQueries({ queryKey: partnerKeys.all });
      }
      notify(mask === 0 ? t('block.unblocked') : t('block.saved'));
    } catch (e) {
      setError(problem(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="card block-card" aria-labelledby={`${kind}-block-title`}>
      <div className="role-editor-head">
        <h3 id={`${kind}-block-title`}>{t('block.title')}</h3>
        <span className={block.blockedFor > 0 ? 'pill bad' : 'pill ok'}>{block.blockedFor > 0 ? t('block.state.blocked') : t('block.state.free')}</span>
      </div>
      <ErrorBanner message={error} />
      <fieldset className="block-flags" disabled={!canManage || busy}>
        <legend className="label">{t(`block.${kind}.legend` as TextKey)}</legend>
        {flags.map((flag) => (
          <label key={flag} className="check">
            <input type="checkbox" checked={(mask & flag) !== 0} onChange={(e) => setMask(e.target.checked ? mask | flag : mask & ~flag)} />
            {flagLabel(kind, flag)}
          </label>
        ))}
        <label className="check">
          <input type="checkbox" checked={mask === all} onChange={(e) => setMask(e.target.checked ? all : 0)} />
          <strong>{t('block.all')}</strong>
        </label>
      </fieldset>
      {mask > 0 && (
        <label className="field">
          <span className="label">{t('block.reason')} *</span>
          <textarea className="cell-input" rows={2} maxLength={300} value={reason} disabled={!canManage || busy} onChange={(e) => setReason(e.target.value)} />
        </label>
      )}
      {block.blockedFor > 0 && block.blockedAt != null && (
        <p className="muted small">{t('block.since', { date: formatDate(new Date(block.blockedAt)), user: block.blockedByName ?? '—' })}</p>
      )}
      <p className="banner dashed small">{t(`block.${kind}.hint` as TextKey)}</p>
      {canManage && (
        <div className="form-footer">
          <span />
          <button type="button" className="btn primary" disabled={busy || !dirty || (mask > 0 && reason.trim() === '')} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

/** Limita de credit din conditiile clientului (Vanzari, V1 3.4), doar de citit; se modifica in fila Vanzari. */
function CreditSummary({ partnerId, onOpenSales }: { readonly partnerId: number; readonly onOpenSales: (() => void) | undefined }) {
  const terms = useCustomerTerms(onOpenSales === undefined ? undefined : partnerId);
  return (
    <section className="card block-card" aria-labelledby="credit-title">
      <div className="role-editor-head">
        <h3 id="credit-title">{t('credit.title')}</h3>
        <span className="muted">{t('credit.perCompany')}</span>
      </div>
      {onOpenSales === undefined ? (
        <p className="muted">{t('credit.noAccess')}</p>
      ) : terms.data === undefined ? (
        terms.isError ? (
          <LoadError message={problem(terms.error)} onRetry={() => void terms.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )
      ) : (
        <>
          <dl className="order-kv">
            <dt>{t('credit.limit')}</dt>
            <dd>{terms.data.creditLimitAmount == null ? t('credit.none') : moneyText(terms.data.creditLimitAmount)}</dd>
            <dt>{t('credit.action')}</dt>
            <dd>{t(`sales.mode.${terms.data.effectiveCreditCheckMode}` as TextKey)}</dd>
          </dl>
          <p className="banner dashed small">{t('credit.hint')}</p>
          <div className="form-footer">
            <span />
            <button type="button" className="btn" onClick={onOpenSales}>
              {t('credit.openSales')}
            </button>
          </div>
        </>
      )}
    </section>
  );
}
