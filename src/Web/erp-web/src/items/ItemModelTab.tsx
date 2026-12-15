import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import type { components } from '../api/schema';
import { problemText } from '../purchasing/purchasingApi';
import {
  combinationCount,
  useItemModel,
  useItemModelActions,
  useItemVariants,
  useValueList,
  type ItemModel,
  type ModelAttribute,
  type SlotValue,
  type Variant,
  type VariantPage,
} from './modelApi';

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
          key={JSON.stringify(model.data.allowed) + JSON.stringify(model.data.attributes)}
          itemId={itemId}
          model={model.data}
          variants={variants.data}
          canManage={canManage}
        />
      )}
      <VariantsTable itemId={itemId} page={variants.data} canManage={canManage} />
    </div>
  );
}

function ModelEditor({
  itemId,
  model,
  variants,
  canManage,
}: {
  readonly itemId: number;
  readonly model: ItemModel;
  readonly variants: VariantPage;
  readonly canManage: boolean;
}) {
  const { saveModel, generate } = useItemModelActions(itemId);
  const { notify } = useNotifier();
  const locked = model.header.firstUsedAt != null;
  const [values, setValues] = useState<Record<number, { number: string; text: string; valueId: number | null }>>(() =>
    Object.fromEntries(
      model.attributes.map((a) => [
        a.attributeId,
        {
          number: a.numberValue == null ? '' : String(a.numberValue),
          text: a.textValue ?? '',
          valueId: a.valueId ?? null,
        },
      ]),
    ),
  );
  const [allowed, setAllowed] = useState<SlotValue[]>(() => (model.allowed.length > 0 ? model.allowed : model.palette).map((a) => ({ ...a })));
  const [error, setError] = useState<string | undefined>();
  const proposed = model.allowed.length === 0 && model.palette.length > 0;

  const body = (): SaveModel => ({
    itemId,
    attributes: model.attributes.flatMap((a): ModelValue[] => {
      const v = values[a.attributeId];
      if (v === undefined) {
        return [];
      }
      if (a.dataType === 1) {
        return v.number.trim() === ''
          ? []
          : [{ attributeId: a.attributeId, numberValue: Number(v.number.replace(',', '.')), textValue: null, valueId: null, measureSystemValueId: null }];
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
    setError(undefined);
    try {
      await saveModel.mutateAsync(body());
      notify(t('common.saved'));
    } catch (e) {
      setError(problemText(e));
    }
  };
  const create = async () => {
    setError(undefined);
    try {
      await saveModel.mutateAsync(body());
      const created = await generate.mutateAsync();
      notify(t('variant.generated', { count: created }));
    } catch (e) {
      setError(problemText(e));
    }
  };
  const count = combinationCount(model.slots, allowed, variants.variants.filter((v) => v.axis1ValueId != null).length);
  const toggle = (slot: number, valueId: number) =>
    setAllowed((current) =>
      current.some((a) => a.slot === slot && a.valueId === valueId)
        ? current.filter((a) => !(a.slot === slot && a.valueId === valueId))
        : [...current, { slot, valueId }],
    );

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
              value={values[a.attributeId] ?? { number: '', text: '', valueId: null }}
              disabled={!canManage || locked}
              onChange={(next) => setValues({ ...values, [a.attributeId]: next })}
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
          <button type="button" className="btn ghost" disabled={saveModel.isPending} onClick={() => void save()}>
            {t('common.save')}
          </button>
          {model.slots.length > 0 && (
            <button type="button" className="btn primary" disabled={saveModel.isPending || generate.isPending || count === 0} onClick={() => void create()}>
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
  readonly value: { number: string; text: string; valueId: number | null };
  readonly disabled: boolean;
  readonly onChange: (next: { number: string; text: string; valueId: number | null }) => void;
}) {
  const list = useValueList(attribute.valueListId ?? undefined);
  const label = `${attribute.name}${attribute.isRequired ? ' *' : ''}`;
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
          <VariantRow key={`${v.id}-${v.rowVersion}`} itemId={itemId} variant={v} canManage={canManage} />
        ))}
      </tbody>
    </table>
  );
}

function VariantRow({ itemId, variant, canManage }: { readonly itemId: number; readonly variant: Variant; readonly canManage: boolean }) {
  const { saveVariant } = useItemModelActions(itemId);
  const { notify } = useNotifier();
  const [code, setCode] = useState(variant.code);
  const [name, setName] = useState(variant.name);
  const [isActive, setIsActive] = useState(variant.isActive);
  const used = variant.firstUsedAt != null;
  const dirty = code !== variant.code || name !== variant.name || isActive !== variant.isActive;

  const save = async () => {
    try {
      await saveVariant.mutateAsync({ id: variant.id, itemId, code: code.trim(), name: name.trim(), isActive, rowVersion: variant.rowVersion });
      notify(t('common.saved'));
    } catch (e) {
      notify(problemText(e), 'error');
    }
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
          onChange={(e) => setCode(e.target.value)}
        />
      </td>
      <td>
        <input
          className="cell-input"
          value={name}
          maxLength={250}
          disabled={!canManage}
          aria-label={t('field.name')}
          onChange={(e) => setName(e.target.value)}
        />
      </td>
      <td>{variant.axisText ?? t('common.none')}</td>
      <td className="num">{variant.barcodeCount}</td>
      <td>
        <label className="check">
          <input type="checkbox" checked={isActive} disabled={!canManage} onChange={(e) => setIsActive(e.target.checked)} />
          {t('common.active')}
        </label>
      </td>
      {canManage && (
        <td>
          <button
            type="button"
            className="btn ghost small"
            disabled={saveVariant.isPending || !dirty || code.trim() === '' || name.trim() === ''}
            onClick={() => void save()}
          >
            {t('common.save')}
          </button>
        </td>
      )}
    </tr>
  );
}
