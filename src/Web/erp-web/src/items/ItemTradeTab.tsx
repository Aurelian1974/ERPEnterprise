import { useQueryClient } from '@tanstack/react-query';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useMergedDraft } from '../components/useMergedDraft';
import { useRereadOnRefusal } from '../components/useRereadOnRefusal';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { familyApi, familyWriteKeys, useItemFamilies } from './familyApi';
import { itemKeys, type ItemDetail } from './itemApi';
import { MODEL_FORM } from './modelApi';

/**
 * Tab-ul „Comerț exterior” al articolului (02.01, 3.3.1; A3): familia, codul NC8 (moștenit de la familie sau propriu, cu „Revino la codul familiei”) și țara de
 * origine, propusă pe facturile de import, DVI și Intrastat. Codul propriu se schimbă din fișa articolului (tab-ul General).
 */
export function ItemTradeTab({
  item,
  canManage,
  onFamilySaved,
}: {
  readonly item: ItemDetail;
  readonly canManage: boolean;
  /** Versiunea noua a articolului: codul NC8 scris si nesalvat in fisa ramane si se poate salva peste cel al familiei. */
  readonly onFamilySaved: (version: string) => void;
}) {
  const families = useItemFamilies();
  const queryClient = useQueryClient();
  const { busy, error, run } = useServerAction(...familyWriteKeys);
  // Versiunea citita poate fi in urma celei salvate din fisa, daca recitirea ei a esuat: dupa refuz, a doua incercare pleaca de la cea noua.
  const write = useRereadOnRefusal(itemKeys.detail(item.id));
  const merged = useMergedDraft({ country: item.countryOfOriginCode ?? '' }, item.tradeInfoRowVersion ?? null, undefined, canManage);
  const { country } = merged.draft;
  const changeFamily = (familyId: number | null, resetCnCode: boolean) =>
    void run(
      () => write(() => familyApi.setFamily(item.id, familyId, resetCnCode, item.rowVersion)),
      resetCnCode ? 'item.trade.cnReset' : 'item.trade.familySaved',
      (changed) => {
        onFamilySaved(changed.rowVersion);
        // Daca recitirea esueaza, fisa are totusi codul NC8 de acum, cu versiunea lui: altfel salvarea ei ar pune la loc codul vechi.
        queryClient.setQueryData<ItemDetail>(itemKeys.detail(item.id), (read) => read && { ...read, ...changed });
      },
    );
  // Modelul inceput in fila Variante tine de familia veche: cu alta familie nu mai are pe ce se salva.
  const setFamily = (familyId: number | null) => unsavedChanges.whenDiscarded(() => changeFamily(familyId, false), MODEL_FORM);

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
            <button type="button" className="btn ghost" disabled={busy} onClick={() => changeFamily(item.itemFamilyId ?? null, true)}>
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
