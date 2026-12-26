import { useState } from 'react';
import { errorMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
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
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body block-tab">
      <BlockForm key={partnerId} kind="partner" id={partnerId} block={query.data} rowVersion={query.data.blockRowVersion} canManage={canManage} />
      {credit && <CreditSummary partnerId={partnerId} onOpenSales={onOpenSales} />}
    </div>
  );
}

/** Tab-ul „Blocare” al articolului: vanzare, achizitie, cu motiv. */
export function ItemBlockTab({ itemId, active, canManage }: { readonly itemId: number; readonly active: boolean; readonly canManage: boolean }) {
  const query = useItemBlock(itemId, active);
  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body block-tab">
      <BlockForm key={itemId} kind="item" id={itemId} block={query.data} rowVersion={query.data.rowVersion} canManage={canManage} />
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
  readonly rowVersion: string | null;
  readonly canManage: boolean;
}) {
  const { busy, error, run } = useServerAction(...(kind === 'partner' ? [blockKeys.partner(id), partnerKeys.all] : [blockKeys.item(id)]));
  const flags = kind === 'partner' ? PARTNER_BLOCK_FLAGS : ITEM_BLOCK_FLAGS;
  const { draft, base, isDirty, isChanged, set, version, saved } = useMergedDraft(
    { mask: block.blockedFor, reason: block.reason ?? '' },
    rowVersion,
    undefined,
    canManage,
  );
  const { mask, reason } = draft;
  /** Motivul scris inainte de scoaterea ultimei bife si cel citit peste care s-a scris: fara blocare nu se salveaza, dar revine la bifa urmatoare. */
  const [setAside, setSetAside] = useState<{ readonly reason: string; readonly over: string } | undefined>();
  const all = maskOf(flags);
  const choose = (next: number) => {
    if (next === 0) {
      // Peste schimbarea unui coleg nu se mai pune la loc: conflictul dispare odata cu motivul scris, deci serverul nu ar mai refuza.
      setSetAside(isChanged || reason === base.reason ? undefined : { reason, over: base.reason });
      // Salvarea goleste si motivul, deci si el e scris aici: daca un coleg il schimba intre timp, serverul refuza salvarea.
      set({ mask: next, reason: '' });
    } else {
      set({ mask: next, ...(mask === 0 ? { reason: setAside?.over === base.reason ? setAside.reason : base.reason } : {}) });
    }
  };

  const save = () => {
    const value = mask === 0 ? null : reason.trim();
    return run(
      () => (kind === 'partner' ? blockApi.setPartner(id, mask, value, version) : blockApi.setItem(id, mask, value, version)),
      mask === 0 ? 'block.unblocked' : 'block.saved',
      (result) => {
        const sent = { mask, reason: value ?? '' };
        set(sent);
        saved(sent, result.rowVersion);
        setSetAside(undefined);
      },
    );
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
            <input type="checkbox" checked={(mask & flag) !== 0} onChange={(e) => choose(e.target.checked ? mask | flag : mask & ~flag)} />
            {flagLabel(kind, flag)}
          </label>
        ))}
        <label className="check">
          <input type="checkbox" checked={mask === all} onChange={(e) => choose(e.target.checked ? all : 0)} />
          <strong>{t('block.all')}</strong>
        </label>
      </fieldset>
      {mask > 0 && (
        <label className="field">
          <span className="label">{t('block.reason')} *</span>
          <textarea
            className="cell-input"
            rows={2}
            maxLength={300}
            value={reason}
            disabled={!canManage || busy}
            onChange={(e) => set({ reason: e.target.value })}
          />
        </label>
      )}
      {block.blockedFor > 0 && block.blockedAt != null && (
        <p className="muted small">{t('block.since', { date: formatDate(new Date(block.blockedAt)), user: block.blockedByName ?? '—' })}</p>
      )}
      <p className="banner dashed small">{t(`block.${kind}.hint` as TextKey)}</p>
      {canManage && (
        <div className="form-footer">
          <span />
          <button type="button" className="btn primary" disabled={busy || !isDirty || (mask > 0 && reason.trim() === '')} onClick={() => void save()}>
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
          <LoadError message={errorMessage(terms.error)} onRetry={() => void terms.refetch()} />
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
