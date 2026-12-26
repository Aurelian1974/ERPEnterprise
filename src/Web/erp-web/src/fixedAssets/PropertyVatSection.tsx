import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { assetKeys, type AssetDetail } from './registerApi';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';

// Clasificarea imobilului pentru TVA (02.15 M5.3, raspunsul 13 al contabilului): pe terenuri si cladiri, felul imobilului si optiunea de taxare;
// factura FV-MF propune din ele regimul TVA (taxabil prin efectul legii, scutit art. 292 sau taxabil prin optiune).

export const PROPERTY_VAT_CLASSES: readonly [number, TextKey][] = [
  [1, 'fa.propertyVat.class.1'],
  [2, 'fa.propertyVat.class.2'],
  [3, 'fa.propertyVat.class.3'],
  [4, 'fa.propertyVat.class.4'],
];

/** Optiunea de taxare are sens numai pentru constructia veche (3) si terenul neconstruibil (4). */
export const optionAllowed = (propertyClass: number | null) => propertyClass === 3 || propertyClass === 4;

export function propertyVatBody(id: number, rowVersion: string, propertyClass: number | null, option: boolean) {
  return { id, propertyVatClass: propertyClass, propertyVatOption: optionAllowed(propertyClass) && option, rowVersion };
}

export function PropertyVatSection({ asset }: { readonly asset: AssetDetail }) {
  const exclusive = useExclusive();
  const user = useCurrentUser();
  const canEdit = (user.data?.permissions.includes('FixedAssets.Asset.EditDescriptive') ?? false) && asset.status !== 9 && asset.status !== 0;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const { draft, isDirty, set, version, saved } = useMergedDraft(
    { propertyClass: asset.propertyVatClass ?? null, option: asset.propertyVatOption ?? false },
    asset.rowVersion,
    undefined,
    canEdit,
  );
  const { propertyClass, option } = draft;
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);

  // Optiunea nu are sens la celelalte feluri de imobil: se scoate odata cu alegerea lor, cum o salveaza si serverul.
  const choose = (next: number | null) => set({ propertyClass: next, option: optionAllowed(next) && option });

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    try {
      const newVersion = unwrap(
        await api.PUT('/api/fixed-assets/assets/{id}/property-vat', {
          params: { path: { id: asset.id } },
          body: propertyVatBody(asset.id, version ?? asset.rowVersion, propertyClass, option),
        }),
      );
      saved(draft, newVersion);
      await queryClient.invalidateQueries({ queryKey: assetKeys.all });
      notify(t('fa.propertyVat.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  });

  return (
    <fieldset disabled={!canEdit}>
      <legend>{t('fa.propertyVat.title')}</legend>
      <p className="muted small">{t('fa.propertyVat.hint')}</p>
      <div className="cols3">
        <label className="stacked">
          {t('fa.propertyVat.class')}
          <select className="cell-input" value={propertyClass ?? ''} onChange={(e) => choose(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('fa.propertyVat.class.none')}</option>
            {PROPERTY_VAT_CLASSES.map(([value, label]) => (
              <option key={value} value={value}>
                {t(label)}
              </option>
            ))}
          </select>
        </label>
        {optionAllowed(propertyClass) && (
          <label className="check inline">
            <input type="checkbox" checked={option} onChange={(e) => set({ option: e.target.checked })} /> {t('fa.propertyVat.option')}
          </label>
        )}
      </div>
      <ErrorBanner message={error} />
      {canEdit && (
        <div className="actions">
          <button type="button" className="btn primary" disabled={!isDirty || saving} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </fieldset>
  );
}
