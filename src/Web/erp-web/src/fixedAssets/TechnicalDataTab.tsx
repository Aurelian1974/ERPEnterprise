import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { assetKeys, type AssetDetail } from './registerApi';
import { useExclusive } from '../components/useExclusive';
import { useMergedDraft } from '../components/useMergedDraft';
import { decimalForApi, typedDecimal } from '../format/typedNumber';

// Tab-ul „Date tehnice” al fisei (M2 3.1, pasul M2.7e): proprietatile configurabile ale Nucleului cu EntityType = Asset (Configurare › Proprietati),
// grupate pe sectiuni; regulile de tip si proprietatile obligatorii se verifica si pe server (02.01 3.2).

type TechnicalData = components['schemas']['EntityPropertiesDto'];
type Definition = components['schemas']['EntityPropertyDefinitionDto'];
type PropertyValue = components['schemas']['EntityPropertyValue'];

/** Valorile in formular, pe Id-ul definitiei: text pentru tipurile simple, lista de Id-uri pentru lista multipla. */
export type TechnicalDraft = Readonly<Record<string, string | readonly string[]>>;

const DataType = { Text: 1, Number: 2, Date: 3, Bool: 4, List: 5, MultiList: 6, User: 7 } as const;

/** Formularul din valorile salvate. Numarul vine ca text invariant si se afiseaza cu virgula zecimala. */
export function technicalDraftOf(data: TechnicalData): TechnicalDraft {
  const draft: Record<string, string | string[]> = {};
  for (const d of data.definitions) {
    const values = data.values.filter((v) => v.propertyDefinitionId === d.id);
    const first = values[0];
    switch (d.dataType) {
      case DataType.MultiList:
        draft[d.id] = values.map((v) => String(v.valueOptionId ?? ''));
        break;
      case DataType.Number:
        draft[d.id] = first?.valueNumber?.replace('.', ',') ?? '';
        break;
      case DataType.Date:
        draft[d.id] = first?.valueDate ?? '';
        break;
      case DataType.Bool:
        draft[d.id] = first?.valueBool == null ? '' : String(first.valueBool);
        break;
      case DataType.List:
        draft[d.id] = first?.valueOptionId == null ? '' : String(first.valueOptionId);
        break;
      case DataType.User:
        draft[d.id] = first?.valueUserId == null ? '' : String(first.valueUserId);
        break;
      default:
        draft[d.id] = first?.valueText ?? '';
    }
  }
  return draft;
}

/** Numarul scris romaneste („1.234,5”) sau cu punct („1234.5”), ca text invariant; undefined daca nu e numar cu cel mult 6 zecimale. */
export function invariantNumber(text: string): string | undefined {
  const value = typedDecimal(text);
  return value !== undefined && /^-?\d{1,13}(\.\d{1,6})?$/.test(value) ? value : undefined;
}

const scalar = (value: string | readonly string[] | undefined) => (typeof value === 'string' ? value.trim() : '');

/** Valorile pentru server: cele completate, cate una pe optiune la lista multipla. */
export function technicalValues(draft: TechnicalDraft, definitions: readonly Definition[]): PropertyValue[] {
  const values: PropertyValue[] = [];
  const base = { valueText: null, valueNumber: null, valueDate: null, valueBool: null, valueOptionId: null, valueUserId: null };
  for (const d of definitions) {
    const raw = draft[d.id];
    if (d.dataType === DataType.MultiList) {
      for (const option of Array.isArray(raw) ? raw : []) {
        values.push({ ...base, propertyDefinitionId: d.id, valueOptionId: Number(option) });
      }
      continue;
    }
    const text = scalar(raw);
    if (text === '') {
      continue;
    }
    const value = { ...base, propertyDefinitionId: d.id };
    switch (d.dataType) {
      case DataType.Number:
        values.push({ ...value, valueNumber: invariantNumber(text) ?? decimalForApi(text) });
        break;
      case DataType.Date:
        values.push({ ...value, valueDate: text });
        break;
      case DataType.Bool:
        values.push({ ...value, valueBool: text === 'true' });
        break;
      case DataType.List:
        values.push({ ...value, valueOptionId: Number(text) });
        break;
      case DataType.User:
        values.push({ ...value, valueUserId: Number(text) });
        break;
      default:
        values.push({ ...value, valueText: text });
    }
  }
  return values;
}

/** Erorile de forma: proprietatea obligatorie necompletata, numarul invalid, textul prea lung. */
export function technicalErrors(draft: TechnicalDraft, definitions: readonly Definition[]): Record<string, TextKey> {
  const errors: Record<string, TextKey> = {};
  for (const d of definitions) {
    const raw = draft[d.id];
    const empty = Array.isArray(raw) ? raw.length === 0 : scalar(raw) === '';
    if (empty) {
      if (d.isRequired) {
        errors[d.id] = 'fa.tech.required';
      }
    } else if (d.dataType === DataType.Number && invariantNumber(scalar(raw)) === undefined) {
      errors[d.id] = 'fa.tech.numberInvalid';
    } else if (d.dataType === DataType.Text && scalar(raw).length > 1000) {
      errors[d.id] = 'fa.tech.textTooLong';
    }
  }
  return errors;
}

/** Tab-ul „Date tehnice”: editabil cu dreptul FixedAssets.Asset.EditDescriptive cat fisa nu e anulata. */
export function TechnicalDataTab({ asset }: { readonly asset: AssetDetail }) {
  const exclusive = useExclusive();
  const data = asset.technicalData;
  const user = useCurrentUser();
  const canEdit = (user.data?.permissions.includes('FixedAssets.Asset.EditDescriptive') ?? false) && asset.status !== 9 && asset.status !== 0;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo(() => (data == null ? {} : technicalDraftOf(data)), [data]);
  const { draft, isDirty, set: setDraft, version, saved } = useMergedDraft<TechnicalDraft>(baseline, asset.rowVersion);
  const [serverErrors, setServerErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const definitions = useMemo(() => data?.definitions ?? [], [data]);
  const errors = technicalErrors(draft, definitions);

  if (data == null || definitions.length === 0) {
    return <p className="muted">{t('fa.tech.empty')}</p>;
  }

  const save = exclusive(async () => {
    setError(undefined);
    setServerErrors({});
    setSaving(true);
    try {
      const newVersion = unwrap(
        await api.PUT('/api/fixed-assets/assets/{id}/technical-data', {
          params: { path: { id: asset.id } },
          body: { id: asset.id, values: technicalValues(draft, definitions), rowVersion: version ?? asset.rowVersion },
        }),
      );
      saved(draft, newVersion);
      await queryClient.invalidateQueries({ queryKey: assetKeys.all });
      notify(t('fa.tech.saved'));
    } catch (e) {
      const fields =
        e instanceof ApiError
          ? Object.fromEntries(
              Object.entries(e.fieldErrors)
                .filter(([key]) => key.startsWith('properties.'))
                .map(([key, messages]) => [key.slice('properties.'.length), messages.join(' ')]),
            )
          : {};
      setServerErrors(fields);
      if (Object.keys(fields).length === 0) {
        setError(problemMessage(e));
      }
    } finally {
      setSaving(false);
    }
  });

  const set = (id: number, value: string | readonly string[]) => setDraft({ [id]: value });
  const input = (d: Definition) => {
    const raw = draft[d.id];
    const value = scalar(raw);
    const invalid = errors[d.id] !== undefined || serverErrors[d.id] !== undefined;
    const options = data.options.filter(
      (o) => o.propertyDefinitionId === d.id && (o.isActive || String(o.id) === value || (Array.isArray(raw) && raw.includes(String(o.id)))),
    );
    switch (d.dataType) {
      case DataType.Number:
        return (
          <input
            className="cell-input num"
            inputMode="decimal"
            value={typeof raw === 'string' ? raw : ''}
            aria-invalid={invalid}
            onChange={(e) => set(d.id, e.target.value)}
          />
        );
      case DataType.Date:
        return <DateInput value={value} onChange={(next) => set(d.id, next)} aria-label={d.name} />;
      case DataType.Bool:
        return (
          <select className="cell-input" value={value} aria-invalid={invalid} onChange={(e) => set(d.id, e.target.value)}>
            <option value="">—</option>
            <option value="true">{t('common.yes')}</option>
            <option value="false">{t('common.no')}</option>
          </select>
        );
      case DataType.List:
      case DataType.User:
        return (
          <select className="cell-input" value={value} aria-invalid={invalid} onChange={(e) => set(d.id, e.target.value)}>
            <option value="">—</option>
            {d.dataType === DataType.List
              ? options.map((o) => (
                  <option key={o.id} value={o.id}>
                    {o.label}
                  </option>
                ))
              : data.users.map((u) => (
                  <option key={u.id} value={u.id}>
                    {u.displayName}
                  </option>
                ))}
          </select>
        );
      case DataType.MultiList: {
        const chosen = raw === undefined || typeof raw === 'string' ? [] : raw;
        return (
          <span className="chips-row">
            {options.map((o) => (
              <label key={o.id} className="check inline">
                <input
                  type="checkbox"
                  checked={chosen.includes(String(o.id))}
                  onChange={(e) => set(d.id, e.target.checked ? [...chosen, String(o.id)] : chosen.filter((x) => x !== String(o.id)))}
                />
                {o.label}
              </label>
            ))}
          </span>
        );
      }
      default:
        return (
          <input
            className="cell-input"
            value={typeof raw === 'string' ? raw : ''}
            maxLength={1000}
            aria-invalid={invalid}
            onChange={(e) => set(d.id, e.target.value)}
          />
        );
    }
  };

  const sections = [...new Set(definitions.map((d) => d.section))];
  return (
    <>
      <fieldset disabled={!canEdit}>
        {sections.map((section) => (
          <section key={section} aria-label={section}>
            <h3 className="section">{section}</h3>
            <div className="cols3">
              {definitions
                .filter((d) => d.section === section)
                .map((d) => {
                  const local = errors[d.id];
                  const message = serverErrors[d.id] ?? (local === undefined ? undefined : t(local));
                  return (
                    <label key={d.id} className="stacked">
                      {d.isRequired ? `${d.name} *` : d.name}
                      {input(d)}
                      {message !== undefined && (
                        <span className="field-error" role="alert">
                          {message}
                        </span>
                      )}
                    </label>
                  );
                })}
            </div>
          </section>
        ))}
      </fieldset>
      <ErrorBanner message={error} />
      {canEdit && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={!isDirty || saving} onClick={() => setDraft(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!isDirty || saving || Object.keys(errors).length > 0} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </>
  );
}
