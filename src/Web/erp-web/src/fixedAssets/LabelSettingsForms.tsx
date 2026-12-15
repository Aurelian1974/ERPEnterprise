import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { fixedAssetKeys } from './fixedAssetsApi';
import { PdfButton } from './PdfButton';

// Editarea formatelor de etichetă și a seriilor de numere de inventar (02.15 M1 3.8, 3.10; pasul M7.7b): aceleași reguli ca validatoarele serverului.

export type LabelFormat = components['schemas']['LabelFormatDto'];
export type InventoryNumberSeries = components['schemas']['InventoryNumberSeriesDto'];

export const SYMBOLOGIES = ['Code128', 'QR', 'DataMatrix'] as const;
export const LABEL_FIELDS = ['InventoryNumber', 'Name', 'Company', 'Location', 'CommissioningDate'] as const;
export const MATERIALS = [1, 2, 3] as const;
const CODE = /^[A-Za-z0-9_.-]{1,20}$/;

export const blankLabelFormat = (): LabelFormat => ({
  id: 0,
  code: '',
  name: '',
  symbology: 'Code128',
  widthMm: '50',
  heightMm: '25',
  fields: 'InventoryNumber,Name',
  material: 1,
  isSystem: false,
  isActive: true,
  rowVersion: null,
});

export const blankSeries = (kind: number): InventoryNumberSeries => ({
  id: 0,
  kind,
  prefix: '',
  nextNumber: 1,
  padding: 6,
  isDefault: false,
  isActive: true,
  rowVersion: null,
});

/** Câmpurile alese, în ordinea listei, ca text pentru server. */
export const fieldsText = (chosen: readonly string[]) => LABEL_FIELDS.filter((f) => chosen.includes(f)).join(',');

const splitFields = (fields: string) =>
  fields
    .split(',')
    .map((f) => f.trim())
    .filter((f) => f !== '');

/** Calea previzualizării formatului, și nesalvat (plan 5.1, E10): o etichetă de probă, ca PDF. */
export function labelPreviewPath(f: Pick<LabelFormat, 'symbology' | 'widthMm' | 'heightMm' | 'fields'>): string {
  const query = new URLSearchParams({ symbology: f.symbology, widthMm: String(f.widthMm), heightMm: String(f.heightMm), fields: f.fields });
  return `/api/fixed-assets/label-formats/preview?${query.toString()}`;
}

export function labelFormatErrors(f: LabelFormat): Partial<Record<'code' | 'name' | 'size' | 'fields', TextKey>> {
  const inRange = (text: string) => text.trim() !== '' && Number.isFinite(Number(text)) && Number(text) >= 10 && Number(text) <= 200;
  return {
    ...(CODE.test(f.code.trim()) ? {} : { code: 'fa.nom.codeInvalid' as const }),
    ...(f.name.trim() === '' || f.name.length > 100 ? { name: 'fa.nom.nameRequired' as const } : {}),
    ...(inRange(f.widthMm) && inRange(f.heightMm) ? {} : { size: 'fa.lbl.sizeInvalid' as const }),
    ...(splitFields(f.fields).length === 0 ? { fields: 'fa.lbl.fieldsRequired' as const } : {}),
  };
}

/** Numărul următor nu scade (serverul refuză cu FA_SERIES_NUMBER_BACKWARDS): numerele date rămân unice. */
export function seriesErrors(s: InventoryNumberSeries, savedNext: number | null): Partial<Record<'prefix' | 'nextNumber' | 'padding', TextKey>> {
  return {
    ...(s.prefix.trim() === '' || s.prefix.length > 20 ? { prefix: 'fa.lbl.prefixRequired' as const } : {}),
    ...(!Number.isInteger(s.nextNumber) || s.nextNumber < 1 || (savedNext !== null && s.nextNumber < savedNext)
      ? { nextNumber: 'fa.lbl.nextNumberInvalid' as const }
      : {}),
    ...(!Number.isInteger(s.padding) || s.padding < 1 || s.padding > 12 ? { padding: 'fa.lbl.paddingInvalid' as const } : {}),
  };
}

const saveLabelFormat = async (body: LabelFormat) =>
  body.id === 0
    ? unwrap(await api.POST('/api/fixed-assets/label-formats', { body }))
    : unwrap(await api.PUT('/api/fixed-assets/label-formats/{id}', { params: { path: { id: body.id } }, body }));

const saveSeries = async (body: InventoryNumberSeries) =>
  body.id === 0
    ? unwrap(await api.POST('/api/fixed-assets/inventory-number-series', { body }))
    : unwrap(await api.PUT('/api/fixed-assets/inventory-number-series/{id}', { params: { path: { id: body.id } }, body }));

function useSave<T>(save: (body: T) => Promise<unknown>, onDone: () => void) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const run = async (body: T) => {
    setError(undefined);
    setSaving(true);
    try {
      await save(body);
      await queryClient.invalidateQueries({ queryKey: fixedAssetKeys.nomenclatures });
      notify(t('fa.nom.saved'));
      onDone();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };
  return { error, saving, run };
}

const numberOf = (text: string) => (text.trim() === '' ? Number.NaN : Number(text.replace(',', '.')));

export function LabelFormatForm({ initial, onDone }: { readonly initial: LabelFormat; readonly onDone: () => void }) {
  const [draft, setDraft] = useState(initial);
  const { error, saving, run } = useSave(saveLabelFormat, onDone);
  const errors = labelFormatErrors(draft);
  const set = (patch: Partial<LabelFormat>) => setDraft({ ...draft, ...patch });
  const chosen = splitFields(draft.fields);
  const toggle = (field: string, on: boolean) => set({ fields: fieldsText(on ? [...chosen, field] : chosen.filter((f) => f !== field)) });
  // Formatele livrate sunt doar de citit (M1 3.10): se poate schimba numai starea.
  const locked = initial.isSystem;
  return (
    <fieldset className="inline-form">
      <legend>{t(initial.id === 0 ? 'fa.lbl.newFormat' : 'fa.lbl.editFormat')}</legend>
      <label className="stacked">
        {t('fa.nom.code')}
        <input
          className="cell-input mono"
          value={draft.code}
          maxLength={20}
          disabled={locked}
          aria-invalid={errors.code !== undefined}
          onChange={(e) => set({ code: e.target.value })}
        />
        {errors.code !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.code)}
          </span>
        )}
      </label>
      <label className="stacked grow">
        {t('fa.nom.name')}
        <input
          className="cell-input"
          value={draft.name}
          maxLength={100}
          disabled={locked}
          aria-invalid={errors.name !== undefined}
          onChange={(e) => set({ name: e.target.value })}
        />
        {errors.name !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.name)}
          </span>
        )}
      </label>
      <label className="stacked">
        {t('fa.nom.symbology')}
        <select className="cell-input" value={draft.symbology} disabled={locked} onChange={(e) => set({ symbology: e.target.value })}>
          {SYMBOLOGIES.map((s) => (
            <option key={s} value={s}>
              {s}
            </option>
          ))}
        </select>
      </label>
      <label className="stacked">
        {t('fa.lbl.width')}
        <input
          className="cell-input num"
          inputMode="decimal"
          defaultValue={String(draft.widthMm).replace('.', ',')}
          disabled={locked}
          aria-invalid={errors.size !== undefined}
          onChange={(e) => set({ widthMm: e.target.value.trim().replace(',', '.') })}
        />
      </label>
      <label className="stacked">
        {t('fa.lbl.height')}
        <input
          className="cell-input num"
          inputMode="decimal"
          defaultValue={String(draft.heightMm).replace('.', ',')}
          disabled={locked}
          aria-invalid={errors.size !== undefined}
          onChange={(e) => set({ heightMm: e.target.value.trim().replace(',', '.') })}
        />
        {errors.size !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.size)}
          </span>
        )}
      </label>
      <label className="stacked">
        {t('fa.lbl.material')}
        <select className="cell-input" value={draft.material} disabled={locked} onChange={(e) => set({ material: Number(e.target.value) })}>
          {MATERIALS.map((m) => (
            <option key={m} value={m}>
              {t(`fa.lbl.material.${String(m)}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <div className="stacked grow" role="group" aria-label={t('fa.nom.fields')}>
        {t('fa.nom.fields')}
        <div className="row-actions">
          {LABEL_FIELDS.map((f) => (
            <label key={f} className="check inline">
              <input type="checkbox" checked={chosen.includes(f)} disabled={locked} onChange={(e) => toggle(f, e.target.checked)} />
              {t(`fa.lbl.field.${f}` as TextKey)}
            </label>
          ))}
        </div>
        {errors.fields !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.fields)}
          </span>
        )}
      </div>
      <label className="check inline">
        <input type="checkbox" checked={draft.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('common.active')}
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        {errors.size === undefined && errors.fields === undefined && (
          <PdfButton path={labelPreviewPath(draft)} fileName="previzualizare-eticheta.pdf" label={t('fa.lbl.preview')} />
        )}
        <button type="button" className="btn" disabled={saving} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={saving || Object.keys(errors).length > 0}
          onClick={() => void run({ ...draft, code: draft.code.trim(), name: draft.name.trim() })}
        >
          {t('common.save')}
        </button>
      </div>
    </fieldset>
  );
}

export function SeriesForm({ initial, onDone }: { readonly initial: InventoryNumberSeries; readonly onDone: () => void }) {
  const [draft, setDraft] = useState(initial);
  const { error, saving, run } = useSave(saveSeries, onDone);
  const errors = seriesErrors(draft, initial.id === 0 ? null : initial.nextNumber);
  const set = (patch: Partial<InventoryNumberSeries>) => setDraft({ ...draft, ...patch });
  const preview =
    Number.isInteger(draft.nextNumber) && Number.isInteger(draft.padding) && draft.padding > 0
      ? `${draft.prefix} ${String(draft.nextNumber).padStart(draft.padding, '0')}`
      : '—';
  return (
    <fieldset className="inline-form">
      <legend>{t(initial.id === 0 ? 'fa.lbl.newSeries' : 'fa.lbl.editSeries')}</legend>
      <label className="stacked">
        {t('fa.nom.seriesKind')}
        <select className="cell-input" value={draft.kind} disabled={initial.id !== 0} onChange={(e) => set({ kind: Number(e.target.value) })}>
          {[1, 2].map((k) => (
            <option key={k} value={k}>
              {t(`fa.seriesKind.${String(k)}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <label className="stacked">
        {t('fa.nom.prefix')}
        <input
          className="cell-input mono"
          value={draft.prefix}
          maxLength={20}
          aria-invalid={errors.prefix !== undefined}
          onChange={(e) => set({ prefix: e.target.value })}
        />
        {errors.prefix !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.prefix)}
          </span>
        )}
      </label>
      <label className="stacked">
        {t('fa.lbl.nextNumber')}
        <input
          className="cell-input num"
          inputMode="numeric"
          value={Number.isNaN(draft.nextNumber) ? '' : String(draft.nextNumber)}
          aria-invalid={errors.nextNumber !== undefined}
          onChange={(e) => set({ nextNumber: numberOf(e.target.value) })}
        />
        {errors.nextNumber !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.nextNumber)}
          </span>
        )}
      </label>
      <label className="stacked">
        {t('fa.lbl.padding')}
        <input
          className="cell-input num"
          inputMode="numeric"
          value={Number.isNaN(draft.padding) ? '' : String(draft.padding)}
          aria-invalid={errors.padding !== undefined}
          onChange={(e) => set({ padding: numberOf(e.target.value) })}
        />
        {errors.padding !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.padding)}
          </span>
        )}
      </label>
      <span className="stacked">
        {t('fa.nom.nextNumber')}
        <span className="mono">{preview}</span>
      </span>
      <label className="check inline">
        <input type="checkbox" checked={draft.isDefault} onChange={(e) => set({ isDefault: e.target.checked })} />
        {t('fa.nom.default')}
      </label>
      <label className="check inline">
        <input type="checkbox" checked={draft.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('common.active')}
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" disabled={saving} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={saving || Object.keys(errors).length > 0}
          onClick={() => void run({ ...draft, prefix: draft.prefix.trimStart() })}
        >
          {t('common.save')}
        </button>
      </div>
    </fieldset>
  );
}
