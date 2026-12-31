import { withShownRows } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction, useToastAction } from '../components/useServerAction';
import { addDecimals, decimalText } from '../format/money';
import { t } from '../i18n';
import type { components } from '../api/schema';
import { problemText } from '../purchasing/purchasingApi';
import {
  combinationCount,
  itemModelApi,
  itemModelKeys,
  MODEL_FORM,
  useItemModel,
  useItemVariants,
  useValueList,
  type ItemModel,
  type ModelAttribute,
  type SlotValue,
  type Variant,
  type VariantPage,
} from './modelApi';
import { decimalForApi, typedDecimal } from '../format/typedNumber';

type Schemas = components['schemas'];
type SaveModel = Schemas['SaveItemModel'];
type ModelValue = SaveModel['attributes'][number];

/**
 * Tab-ul „Variante” al articolului (02.01, 3.3.1; A3): valorile atributelor de identitate ale familiei, valorile permise pe fiecare axă (paleta grupei de articole sau
 * a familiei le propune), variantele create cu SKU și denumire din șabloanele familiei. După prima utilizare într-un document, modelul se blochează.
 */
export function ItemModelTab({ itemId, canManage, active }: { readonly itemId: number; readonly canManage: boolean; readonly active: boolean }) {
  const model = useItemModel(itemId, active);
  const variants = useItemVariants(itemId, active);
  if (model.data === undefined || variants.data === undefined) {
    const failed = model.error ?? variants.error;
    return failed !== null ? (
      <LoadError
        message={problemText(failed)}
        onRetry={() => {
          void model.refetch();
          void variants.refetch();
        }}
      />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body variants-tab">
      {model.data.header.itemFamilyId == null ? (
        <p className="muted">{t('model.noFamily')}</p>
      ) : (
        <ModelEditor
          key={model.data.header.itemFamilyId}
          itemId={itemId}
          model={model.data}
          readAt={model.dataUpdatedAt}
          variants={variants.data}
          canManage={canManage}
        />
      )}
      <VariantsTable itemId={itemId} page={variants.data} canManage={canManage} />
    </div>
  );
}

interface AttributeValue {
  readonly number: string;
  readonly text: string;
  readonly valueId: number | null;
}
const noValue: AttributeValue = { number: '', text: '', valueId: null };
type AttributeValues = Readonly<Record<string, AttributeValue>>;
/** Valorile permise, fiecare un camp („slot:valoare”): bifele puse intre timp de altcineva raman langa cele de aici, deci nu au ce contrazice. */
type AllowedValues = Readonly<Record<string, true | undefined>>;

/** Numarul scris cu zerouri la coada („2,50”), ca cel citit de pe server („2,5”). */
const cleanNumber = (value: string) => {
  const text = typedDecimal(value);
  return text === undefined ? value.trim() : decimalText(addDecimals(text));
};
const attributesOf = (model: ItemModel): AttributeValues =>
  Object.fromEntries(
    model.attributes.map((a) => [
      String(a.attributeId),
      { number: a.numberValue == null ? '' : decimalText(addDecimals(a.numberValue)), text: a.textValue ?? '', valueId: a.valueId ?? null },
    ]),
  );
const allowedKey = (slot: number, valueId: number) => `${String(slot)}:${String(valueId)}`;
const allowedOf = (model: ItemModel): AllowedValues =>
  Object.fromEntries((model.allowed.length > 0 ? model.allowed : model.palette).map((a) => [allowedKey(a.slot, a.valueId), true]));
const slotValues = (allowed: AllowedValues): SlotValue[] =>
  Object.keys(allowed)
    .filter((key) => allowed[key] === true)
    .map((key) => {
      const [slot, valueId] = key.split(':');
      return { slot: Number(slot), valueId: Number(valueId) };
    });

/**
 * Modelul ramane pe ecran dupa salvare: ce se scrie dupa ea se pastreaza peste recitire (UI-18). Serverul nu primeste o versiune la salvare,
 * deci acelasi atribut schimbat intre timp de altcineva se opreste aici.
 */
function ModelEditor({
  itemId,
  model,
  readAt,
  variants,
  canManage,
}: {
  readonly itemId: number;
  readonly model: ItemModel;
  readonly readAt: number;
  readonly variants: VariantPage;
  readonly canManage: boolean;
}) {
  const { busy, error, setError, run } = useServerAction(...itemModelKeys(itemId));
  const locked = model.header.firstUsedAt != null;
  // Dupa prima folosire atributele nu se mai schimba, dar valorile permise se mai adauga: schite separate.
  const attributes = useMergedDraft(attributesOf(model), null, MODEL_FORM, canManage && !locked, readAt);
  const permitted = useMergedDraft(allowedOf(model), null, MODEL_FORM, canManage, readAt);
  useConflictError(attributes.isChanged, setError);
  const values = attributes.draft;
  const allowed = slotValues(permitted.draft);
  const proposed = model.allowed.length === 0 && model.palette.length > 0;

  const body = (): SaveModel => ({
    itemId,
    attributes: model.attributes.flatMap((a): ModelValue[] => {
      const v = values[String(a.attributeId)];
      if (v === undefined) {
        return [];
      }
      if (a.dataType === 1) {
        return v.number.trim() === ''
          ? []
          : [{ attributeId: a.attributeId, numberValue: decimalForApi(v.number), textValue: null, valueId: null, measureSystemValueId: null }];
      }
      if (a.dataType === 2) {
        return v.text.trim() === ''
          ? []
          : [{ attributeId: a.attributeId, numberValue: null, textValue: v.text.trim(), valueId: null, measureSystemValueId: null }];
      }
      return v.valueId === null ? [] : [{ attributeId: a.attributeId, numberValue: null, textValue: null, valueId: v.valueId, measureSystemValueId: null }];
    }),
    allowed,
    applyDefaults: false,
  });

  const save = async () => {
    if (attributes.isChanged) {
      setError(t('app.changedByOther'));
      return false;
    }
    const sent = body();
    return run(
      // Pleaca numai atributele completate: refuzul numeste atributul. Valorile permise sunt bife, fara rand.
      () =>
        withShownRows(
          withShownRows(
            itemModelApi.saveModel(sent),
            sent.attributes,
            (v) => model.attributes.find((a) => a.attributeId === v.attributeId)?.name,
            'attributes',
          ),
          sent.allowed,
          () => undefined,
          'allowed',
        ),
      'common.saved',
      () => {
        const sent: AttributeValues = Object.fromEntries(
          Object.entries(values).map(([key, v]) => [key, { number: cleanNumber(v.number), text: v.text.trim(), valueId: v.valueId }]),
        );
        attributes.set(sent);
        attributes.saved(sent);
        permitted.saved(permitted.draft);
      },
    );
  };
  // Doua cereri, fiecare cu recitirea ei: daca generarea e refuzata, modelul ramane salvat, iar ecranul arata asta.
  const create = async () => {
    if ((await save()) === true) {
      await run(
        () => itemModelApi.generate(itemId),
        (created) => t('variant.generated', { count: created }),
      );
    }
  };
  const count = combinationCount(model.slots, allowed, variants.variants.filter((v) => v.axis1ValueId != null).length);
  const toggle = (slot: number, valueId: number) => {
    const key = allowedKey(slot, valueId);
    permitted.set({ [key]: permitted.draft[key] === true ? undefined : true });
  };

  return (
    <section className="card" aria-labelledby="model-title">
      <h3 id="model-title">{t('model.title')}</h3>
      <ErrorBanner message={error} />
      {locked && (
        <p className="muted" role="status">
          {t('model.locked')}
        </p>
      )}
      {proposed && (
        <p className="muted" role="status">
          {t('model.proposed')}
        </p>
      )}
      {model.attributes.length > 0 && (
        <div className="grid g3">
          {model.attributes.map((a) => (
            <AttributeInput
              key={a.attributeId}
              attribute={a}
              value={values[String(a.attributeId)] ?? noValue}
              disabled={!canManage || locked}
              onChange={(next) => attributes.set({ [String(a.attributeId)]: next })}
            />
          ))}
        </div>
      )}
      {model.slots.map((s) => (
        <SlotPicker key={s.slot} slot={s.slot} name={s.attributeName} valueListId={s.valueListId} allowed={allowed} disabled={!canManage} onToggle={toggle} />
      ))}
      {canManage && (
        <div className="form-footer">
          <span className="muted small">{model.header.variantCreationMode === 2 ? t('model.modeImmediate') : t('model.modeFirstUse')}</span>
          <button type="button" className="btn ghost" disabled={busy} onClick={() => void save()}>
            {t('common.save')}
          </button>
          {model.slots.length > 0 && (
            <button
              type="button"
              className="btn primary"
              disabled={busy || count === 0}
              onClick={() => unsavedChanges.whenDiscarded(() => void create(), DEFAULT_VARIANT)}
            >
              {t('variant.generateCount', { count })}
            </button>
          )}
        </div>
      )}
    </section>
  );
}

function AttributeInput({
  attribute,
  value,
  disabled,
  onChange,
}: {
  readonly attribute: ModelAttribute;
  readonly value: AttributeValue;
  readonly disabled: boolean;
  readonly onChange: (next: AttributeValue) => void;
}) {
  const list = useValueList(attribute.valueListId ?? undefined);
  const label = `${attribute.name}${attribute.isRequired ? ' *' : ''}`;
  if (list.isLoadingError) {
    return <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />;
  }
  return (
    <label className="field">
      <span className="label">{label}</span>
      {attribute.dataType === 3 ? (
        <select
          className="cell-input"
          value={value.valueId ?? ''}
          disabled={disabled}
          onChange={(e) => onChange({ ...value, valueId: e.target.value === '' ? null : Number(e.target.value) })}
        >
          <option value="">{t('common.none')}</option>
          {(list.data?.values ?? [])
            .filter((v) => v.isActive || v.id === value.valueId)
            .map((v) => (
              <option key={v.id} value={v.id}>
                {v.name}
              </option>
            ))}
        </select>
      ) : attribute.dataType === 1 ? (
        <input
          className="cell-input num"
          inputMode="decimal"
          value={value.number}
          disabled={disabled}
          onChange={(e) => onChange({ ...value, number: e.target.value })}
        />
      ) : (
        <input className="cell-input" value={value.text} maxLength={250} disabled={disabled} onChange={(e) => onChange({ ...value, text: e.target.value })} />
      )}
    </label>
  );
}

function SlotPicker({
  slot,
  name,
  valueListId,
  allowed,
  disabled,
  onToggle,
}: {
  readonly slot: number;
  readonly name: string;
  readonly valueListId: number;
  readonly allowed: readonly SlotValue[];
  readonly disabled: boolean;
  readonly onToggle: (slot: number, valueId: number) => void;
}) {
  const list = useValueList(valueListId);
  return (
    <fieldset>
      <legend>{t('model.allowed', { name })}</legend>
      {list.isLoadingError && <LoadError message={problemText(list.error)} onRetry={() => void list.refetch()} />}
      {(list.data?.values ?? [])
        .filter((v) => v.isActive)
        .map((v) => (
          <label key={v.id} className="check">
            <input
              type="checkbox"
              checked={allowed.some((a) => a.slot === slot && a.valueId === v.id)}
              disabled={disabled}
              onChange={() => onToggle(slot, v.id)}
            />
            {v.colorHex != null && <span className="swatch" style={{ backgroundColor: v.colorHex }} aria-hidden="true" />}
            {v.name} <span className="muted small">{v.code}</span>
          </label>
        ))}
    </fieldset>
  );
}

/** Varianta implicita, fara valori pe axe: generarea combinatiilor o inlocuieste, deci intreaba de ce e scris in randul ei. */
const DEFAULT_VARIANT = 'card:default-variant';

function VariantsTable({ itemId, page, canManage }: { readonly itemId: number; readonly page: VariantPage; readonly canManage: boolean }) {
  if (page.variants.length === 0) {
    return <p className="muted">{t('variant.empty')}</p>;
  }
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('variant.sku')}</th>
          <th scope="col">{t('field.name')}</th>
          <th scope="col">{t('variant.axes')}</th>
          <th scope="col">{t('variant.barcodes')}</th>
          <th scope="col">{t('dim.state')}</th>
          {canManage && <th scope="col" aria-label={t('common.save')} />}
        </tr>
      </thead>
      <tbody>
        {page.variants.map((v) => (
          <VariantRow key={v.id} itemId={itemId} variant={v} canManage={canManage} />
        ))}
      </tbody>
    </table>
  );
}

function VariantRow({ itemId, variant, canManage }: { readonly itemId: number; readonly variant: Variant; readonly canManage: boolean }) {
  const { busy, run } = useToastAction(...itemModelKeys(itemId));
  const isDefault = variant.axis1ValueId == null;
  const form = useMergedDraft(
    { code: variant.code, name: variant.name, isActive: variant.isActive },
    variant.rowVersion,
    isDefault ? DEFAULT_VARIANT : undefined,
    canManage,
  );
  const { code, name, isActive } = form.draft;
  const used = variant.firstUsedAt != null;
  if (used && code !== variant.code) {
    // Ajustare la randare (UI-19): SKU-ul unei variante folosite intre timp nu se mai schimba, iar campul lui nu se mai poate corecta.
    form.set({ code: variant.code });
  }

  const save = () => {
    const sent = { code: code.trim(), name: name.trim(), isActive };
    return run(
      () => itemModelApi.saveVariant({ id: variant.id, itemId, ...sent, rowVersion: form.version ?? variant.rowVersion }),
      'common.saved',
      (saved) => {
        form.set(sent);
        form.saved(sent, saved.rowVersion);
      },
    );
  };

  return (
    <tr className={variant.isActive ? '' : 'inactive'}>
      <td>
        <input
          className="cell-input"
          value={code}
          maxLength={50}
          disabled={!canManage || used}
          aria-label={t('variant.sku')}
          onChange={(e) => form.set({ code: e.target.value })}
        />
      </td>
      <td>
        <input
          className="cell-input"
          value={name}
          maxLength={250}
          disabled={!canManage}
          aria-label={t('field.name')}
          onChange={(e) => form.set({ name: e.target.value })}
        />
      </td>
      <td>{variant.axisText ?? t('common.none')}</td>
      <td className="num">{variant.barcodeCount}</td>
      <td>
        <label className="check">
          <input type="checkbox" checked={isActive} disabled={!canManage} onChange={(e) => form.set({ isActive: e.target.checked })} />
          {t('common.active')}
        </label>
      </td>
      {canManage && (
        <td>
          <button
            type="button"
            className="btn ghost small"
            disabled={busy || !form.isDirty || code.trim() === '' || name.trim() === ''}
            onClick={() => void save()}
          >
            {t('common.save')}
          </button>
        </td>
      )}
    </tr>
  );
}
