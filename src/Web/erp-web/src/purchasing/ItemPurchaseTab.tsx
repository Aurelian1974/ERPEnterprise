import { useQueryClient } from '@tanstack/react-query';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { purchasingKeys, saveItemPurchaseSettings, useItemPurchaseSettings, type ItemPurchaseSettings } from './purchasingApi';

/** Felurile de linie pe care le poate propune un serviciu nestocabil: serviciu obisnuit (fara marcaj), cost de achizitie (3), taxe vamale refacturate (6). */
const kinds = [0, 3, 6] as const;

/**
 * Tab-ul Achiziții pe fisa articolului (02.04, A5 regula 3, A6 4.3; decizia din 08.12.2026): felul liniei propus pe factura de furnizor pentru un serviciu
 * nestocabil. Pe factura in ciorna felul se poate schimba; taxele refacturate se propun doar pe linia fara TVA.
 */
export function ItemPurchaseTab({ itemId, active, canManage }: { readonly itemId: number; readonly active: boolean; readonly canManage: boolean }) {
  const settings = useItemPurchaseSettings(itemId, active);
  if (settings.data === undefined) {
    return settings.isError ? <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }
  return <ItemPurchaseForm key={itemId} itemId={itemId} data={settings.data} canManage={canManage} />;
}

function ItemPurchaseForm({ itemId, data, canManage }: { readonly itemId: number; readonly data: ItemPurchaseSettings; readonly canManage: boolean }) {
  const queryClient = useQueryClient();
  const server: { readonly kind: number } = { kind: data.invoiceLineKind ?? 0 };
  const { draft, isDirty, set, version, saved } = useMergedDraft(server, data.rowVersion ?? null, undefined, canManage);
  const { busy, error, run } = useServerAction();

  const save = () =>
    void run(async () => {
      const answer = await saveItemPurchaseSettings(itemId, draft.kind === 0 ? null : draft.kind, version);
      saved(draft, answer.rowVersion ?? undefined);
      // „Serviciu obișnuit” șterge marcajul, deci versiunea goală ajunge în formular numai prin datele puse aici.
      queryClient.setQueryData(purchasingKeys.itemSettings(itemId), answer);
    }, 'purch.item.saved');

  return (
    <section className="item-trade" aria-label={t('purch.item.title')}>
      <ErrorBanner message={error} />
      <p className="muted">{t('purch.item.hint')}</p>
      <fieldset disabled={!canManage || busy}>
        <legend>{t('purch.item.kind')}</legend>
        {kinds.map((k) => (
          <label key={k}>
            <input type="radio" name={`purch-item-kind-${itemId}`} value={k} checked={draft.kind === k} onChange={() => set({ kind: k })} />{' '}
            {t(k === 3 ? 'purch.item.kind.landed' : k === 6 ? 'purch.item.kind.reinvoice' : 'purch.item.kind.service')}
          </label>
        ))}
      </fieldset>
      {canManage && (
        <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={save}>
          {t('common.save')}
        </button>
      )}
    </section>
  );
}
