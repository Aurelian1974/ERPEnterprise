import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { useFamilyActions, useItemFamilies } from './familyApi';
import type { ItemDetail } from './itemApi';

/**
 * Tab-ul „Comerț exterior” al articolului (02.01, 3.3.1; A3): familia, codul NC8 (moștenit de la familie sau propriu, cu „Revino la codul familiei”) și țara de
 * origine, propusă pe facturile de import, DVI și Intrastat. Codul propriu se schimbă din fișa articolului (tab-ul General).
 */
export function ItemTradeTab({ item, canManage }: { readonly item: ItemDetail; readonly canManage: boolean }) {
  const families = useItemFamilies();
  const { setFamily, saveTradeInfo } = useFamilyActions(item.id);
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [country, setCountry] = useState(item.countryOfOriginCode ?? '');
  const busy = setFamily.isPending || saveTradeInfo.isPending;

  const run = async (work: () => Promise<unknown>, done: string) => {
    setError(undefined);
    try {
      await work();
      notify(done);
    } catch (e) {
      setError(problemText(e));
    }
  };

  const options = (families.data ?? []).filter((f) => f.isActive || f.id === item.itemFamilyId);
  const normalized = country.trim().toUpperCase();
  const validCountry = normalized === '' || /^[A-Z]{2}$/.test(normalized);
  const countryChanged = normalized !== (item.countryOfOriginCode ?? '');

  return (
    <section className="tab-body item-trade" aria-label={t('item.trade.title')}>
      <ErrorBanner message={error} />
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('item.trade.family')}</span>
          <select
            className="cell-input"
            value={item.itemFamilyId ?? ''}
            disabled={!canManage || busy}
            onChange={(e) =>
              void run(
                () => setFamily.mutateAsync({ itemId: item.id, familyId: e.target.value === '' ? null : Number(e.target.value), resetCnCode: false }),
                t('item.trade.familySaved'),
              )
            }
          >
            <option value="">{t('item.trade.noFamily')}</option>
            {options.map((f) => (
              <option key={f.id} value={f.id}>
                {f.name}
                {f.cnCode === null ? '' : ` · ${f.cnCode}`}
              </option>
            ))}
          </select>
        </label>
        <div className="field">
          <span className="label">{t('item.trade.cnCode')}</span>
          <span className="item-trade-value">
            <strong>{item.cnCode ?? t('common.none')}</strong>
            {item.itemFamilyId !== null && item.itemFamilyId !== undefined && (
              <span className="muted small">
                {' '}
                · {item.cnCodeOverridden ? t('item.trade.cnOwn') : t('item.trade.cnInherited', { family: item.itemFamilyName ?? '' })}
              </span>
            )}
          </span>
        </div>
        <label className="field">
          <span className="label">{t('item.trade.origin')}</span>
          <input
            type="text"
            className="cell-input"
            maxLength={2}
            value={country}
            disabled={!canManage || busy}
            aria-invalid={!validCountry}
            onChange={(e) => setCountry(e.target.value.toUpperCase())}
            placeholder="CN"
          />
          {!validCountry && (
            <span role="alert" className="field-error">
              {t('item.trade.originInvalid')}
            </span>
          )}
        </label>
      </div>
      {canManage && (
        <div className="actions item-trade-actions">
          {item.cnCodeOverridden && item.itemFamilyId !== null && item.itemFamilyId !== undefined && (
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() =>
                void run(() => setFamily.mutateAsync({ itemId: item.id, familyId: item.itemFamilyId ?? null, resetCnCode: true }), t('item.trade.cnReset'))
              }
            >
              {t('item.trade.resetCn')}
            </button>
          )}
          <button
            type="button"
            className="btn primary"
            disabled={busy || !validCountry || !countryChanged}
            onClick={() =>
              void run(
                () =>
                  saveTradeInfo.mutateAsync({ itemId: item.id, country: normalized === '' ? null : normalized, rowVersion: item.tradeInfoRowVersion ?? null }),
                t('item.trade.saved'),
              )
            }
          >
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
