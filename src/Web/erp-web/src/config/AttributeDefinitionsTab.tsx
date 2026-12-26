import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { useItemLookups } from '../items/itemApi';
import { useAttributeDefinitions, useValueLists, valueListApi, valueListKeys, type AttributeDefinition } from '../items/modelApi';
import { problemText } from '../purchasing/purchasingApi';

const DATA_TYPES = [1, 2, 3] as const;
const TYPE_LABEL = { 1: 'attr.type.1', 2: 'attr.type.2', 3: 'attr.type.3' } as const;
const typeLabel = (type: number) => t(TYPE_LABEL[type === 1 || type === 2 ? type : 3]);

/**
 * Configurare › Atribute (02.01, 3.3.1; A3): definițiile atributelor de identitate și de axă. Tipul: număr (cu UM și sistem de măsură opțional), text sau listă de
 * valori. O axă a familiei este un atribut de tip listă. Tipul și lista nu se mai schimbă după prima utilizare.
 */
export function AttributeDefinitionsTab() {
  const attributes = useAttributeDefinitions();
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  const open = (next: number | 'new') =>
    openRecord(selected === undefined ? undefined : { id: selected === 'new' ? null : selected }, { id: next === 'new' ? null : next }, () =>
      setSelected(next),
    );
  if (attributes.data === undefined) {
    return attributes.isError ? (
      <LoadError message={problemText(attributes.error)} onRetry={() => void attributes.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  // Un atribut nou, inca nerecitit dupa salvare, se deschide cand soseste.
  const current = attributes.data.find((a) => a.id === selected);
  return (
    <div className="split attributes">
      <section className="card dimension-types" aria-labelledby="ad-title">
        <div className="card-head">
          <h2 id="ad-title">{t('attr.title')}</h2>
          <button type="button" className="btn ghost small" onClick={() => open('new')}>
            {t('attr.add')}
          </button>
        </div>
        <ul>
          {attributes.data.map((a) => (
            <li key={a.id}>
              <button type="button" className={a.id === selected ? 'current' : ''} onClick={() => open(a.id)}>
                <span>
                  {a.name}
                  {a.isActive ? '' : ` · ${t('dim.inactiveOne')}`}
                </span>
                <span className="muted small">{typeLabel(a.dataType)}</span>
              </button>
            </li>
          ))}
        </ul>
        <p className="muted small">{t('attr.hint')}</p>
      </section>
      <section className="card detail-card">
        {selected !== 'new' && current === undefined ? (
          <p className="muted empty-detail">{t('attr.select')}</p>
        ) : (
          <AttributeForm key={selected} attribute={current} onSaved={setSelected} />
        )}
      </section>
    </div>
  );
}

function AttributeForm({ attribute, onSaved }: { readonly attribute: AttributeDefinition | undefined; readonly onSaved: (id: number) => void }) {
  const { busy, error, run } = useServerAction(...valueListKeys);
  const lists = useValueLists();
  const lookups = useItemLookups();
  const { draft, set, version, saved } = useMergedDraft(
    {
      code: attribute?.code ?? '',
      name: attribute?.name ?? '',
      dataType: attribute?.dataType ?? 3,
      valueListId: attribute?.valueListId ?? null,
      systemListId: attribute?.measureSystemListId ?? null,
      uomId: attribute?.uomId ?? null,
      order: String(attribute?.sortOrder ?? 10),
      isActive: attribute?.isActive ?? true,
    },
    attribute?.rowVersion ?? null,
  );
  const { code, name, dataType, valueListId, systemListId, uomId, order, isActive } = draft;
  const valid = code.trim() !== '' && name.trim() !== '' && (dataType !== 3 || valueListId !== null);

  const submit = async () => {
    let id: number | undefined;
    const isSaved = await run(
      () =>
        valueListApi.saveAttribute({
          id: attribute?.id ?? null,
          code: code.trim(),
          name: name.trim(),
          dataType,
          valueListId: dataType === 3 ? valueListId : null,
          measureSystemListId: dataType === 1 ? systemListId : null,
          uomId: dataType === 1 ? uomId : null,
          sortOrder: Number(order),
          isActive,
          rowVersion: version,
        }),
      'common.saved',
      (answer) => {
        saved(draft, answer.rowVersion);
        id = answer.id;
      },
    );
    // Dupa recitire: atributul nou se deschide odata cu datele lui.
    if (isSaved && id !== undefined) {
      onSaved(id);
    }
  };

  return (
    <form
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void submit();
      }}
      aria-label={t('attr.edit')}
    >
      <ErrorBanner message={error} />
      {lists.isLoadingError && <LoadError message={problemText(lists.error)} onRetry={() => void lists.refetch()} />}
      {lookups.isLoadingError && <LoadError message={problemText(lookups.error)} onRetry={() => void lookups.refetch()} />}
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('field.code')}</span>
          <input className="cell-input" value={code} maxLength={30} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="field">
          <span className="label">{t('field.name')}</span>
          <input className="cell-input" value={name} maxLength={120} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="field">
          <span className="label">{t('attr.dataType')}</span>
          <select className="cell-input" value={dataType} onChange={(e) => set({ dataType: Number(e.target.value) })}>
            {DATA_TYPES.map((d) => (
              <option key={d} value={d}>
                {typeLabel(d)}
              </option>
            ))}
          </select>
        </label>
        {dataType === 3 && (
          <label className="field">
            <span className="label">{t('attr.valueList')}</span>
            <select
              className="cell-input"
              value={valueListId ?? ''}
              onChange={(e) => set({ valueListId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('common.none')}</option>
              {(lists.data ?? [])
                .filter((l) => l.isActive || l.id === attribute?.valueListId)
                .map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
            </select>
          </label>
        )}
        {dataType === 1 && (
          <>
            <label className="field">
              <span className="label">{t('attr.uom')}</span>
              <select className="cell-input" value={uomId ?? ''} onChange={(e) => set({ uomId: e.target.value === '' ? null : Number(e.target.value) })}>
                <option value="">{t('common.none')}</option>
                {(lookups.data?.units ?? []).map((u) => (
                  <option key={u.id} value={u.id}>
                    {u.code}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span className="label">{t('attr.systems')}</span>
              <select
                className="cell-input"
                value={systemListId ?? ''}
                onChange={(e) => set({ systemListId: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('common.none')}</option>
                {(lists.data ?? [])
                  .filter((l) => l.isActive || l.id === attribute?.measureSystemListId)
                  .map((l) => (
                    <option key={l.id} value={l.id}>
                      {l.name}
                    </option>
                  ))}
              </select>
            </label>
          </>
        )}
        <label className="field">
          <span className="label">{t('dimType.order')}</span>
          <input className="cell-input num" type="number" value={order} onChange={(e) => set({ order: e.target.value })} />
        </label>
        <label className="check">
          <input type="checkbox" checked={isActive} onChange={(e) => set({ isActive: e.target.checked })} />
          {t('field.isActive')}
        </label>
      </div>
      {attribute !== undefined && attribute.axisFamilies > 0 && <p className="muted small">{t('attr.axisUsed', { count: attribute.axisFamilies })}</p>}
      <div className="form-footer">
        <button type="submit" className="btn primary" disabled={busy || !valid}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}
