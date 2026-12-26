import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { familyApi, familyWriteKeys, useItemFamilies } from './familyApi';
import type { ItemDetail } from './itemApi';
import { MODEL_FORM } from './modelApi';

/**
 * Tab-ul „Comerț exterior” al articolului (02.01, 3.3.1; A3): familia, codul NC8 (moștenit de la familie sau propriu, cu „Revino la codul familiei”) și țara de
 * origine, propusă pe facturile de import, DVI și Intrastat. Codul propriu se schimbă din fișa articolului (tab-ul General).
 */
export function ItemTradeTab({ item, canManage }: { readonly item: ItemDetail; readonly canManage: boolean }) {
  const families = useItemFamilies();
  const { busy, error, run } = useServerAction(...familyWriteKeys);
  const merged = useMergedDraft({ country: item.countryOfOriginCode ?? '' }, item.tradeInfoRowVersion ?? null, undefined, canManage);
  const { country } = merged.draft;
  // Modelul inceput in fila Variante tine de familia veche: cu alta familie nu mai are pe ce se salva.
  const setFamily = (familyId: number | null) =>
    unsavedChanges.whenDiscarded(() => void run(() => familyApi.setFamily(item.id, familyId, false), 'item.trade.familySaved'), MODEL_FORM);

  const options = (families.data ?? []).filter((f) => f.isActive || f.id === item.itemFamilyId);
  const normalized = country.trim().toUpperCase();
  const validCountry = normalized === '' || /^[A-Z]{2}$/.test(normalized);
  const saveCountry = () =>
    run(
      () => familyApi.saveTradeInfo(item.id, normalized === '' ? null : normalized, merged.version),
      'item.trade.saved',
      (saved) => merged.saved(merged.draft, saved.rowVersion),
    );

  return (
    <section className="tab-body item-trade" aria-label={t('item.trade.title')}>
      <ErrorBanner message={error} />
      {families.isLoadingError && <LoadError message={problemText(families.error)} onRetry={() => void families.refetch()} />}
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('item.trade.family')}</span>
          <select
            className="cell-input"
            value={item.itemFamilyId ?? ''}
            disabled={!canManage || busy}
            onChange={(e) => setFamily(e.target.value === '' ? null : Number(e.target.value))}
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
            onChange={(e) => merged.set({ country: e.target.value.toUpperCase() })}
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
              onClick={() => void run(() => familyApi.setFamily(item.id, item.itemFamilyId ?? null, true), 'item.trade.cnReset')}
            >
              {t('item.trade.resetCn')}
            </button>
          )}
          <button type="button" className="btn primary" disabled={busy || !validCountry || !merged.isDirty} onClick={() => void saveCountry()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}
