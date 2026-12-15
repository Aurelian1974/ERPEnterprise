import { useState } from 'react';
import { useOutletContext } from 'react-router';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { PageHelp } from '../components/PageHelp';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { CnCodePicker } from './CnCodePicker';
import { previewFamilyCn, useFamilyActions, useItemFamilies, type ItemFamily } from './familyApi';
import { useAttributeDefinitions, useFamilyDetail, useValueList, type AttributeDefinition, type FamilyDetail } from './modelApi';

const isCn = (value: string) => value === '' || /^\d{8}$/.test(value);

type AttributeRow = { attributeId: number; sortOrder: number; isRequired: boolean; templateCode: string };
type LevelRow = { slot: number; source: number; groupDepth: number | null };
type DefaultRow = { slot: number; valueId: number };

/**
 * Familiile de articole (02.01, 3.3.1; A3): codul NC8 implicit mostenit de articole (A6 3.6), axele (cel mult 3 atribute de tip listă), atributele de identitate cu
 * codul de șablon, modul de creare a variantelor, șabloanele de denumire și SKU, nivelurile arborelui de stoc și valorile implicite. După prima utilizare a unei
 * variante, axele și atributele existente se blochează.
 */
export function ItemFamiliesPage() {
  const user = useOutletContext<CurrentUser>();
  const canManage = user.permissions.includes('Core.ItemFamily.Manage');
  const families = useItemFamilies();
  const [editing, setEditing] = useState<number | 'new' | undefined>();

  if (families.data === undefined) {
    return families.isError ? <LoadError message={families.error.message} onRetry={() => void families.refetch()} /> : <p role="status">{t('app.loading')}</p>;
  }

  return (
    <div className="item-families">
      <div className="page-title-row">
        <h1>{t('item.family.title')}</h1>
        <PageHelp chapter="familii-articole" />
      </div>
      <p className="muted">{t('item.family.note')}</p>
      {canManage && editing === undefined && (
        <button type="button" className="btn primary" onClick={() => setEditing('new')}>
          {t('item.family.add')}
        </button>
      )}
      <table className="partner-list" aria-busy={families.isFetching}>
        <thead>
          <tr>
            <th>{t('item.family.code')}</th>
            <th>{t('item.family.name')}</th>
            <th>{t('item.family.axes')}</th>
            <th>{t('item.family.cn')}</th>
            <th>{t('item.family.items')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {families.data.length === 0 && (
            <tr>
              <td colSpan={6} className="muted">
                {t('item.family.none')}
              </td>
            </tr>
          )}
          {families.data.map((f: ItemFamily) => (
            <tr key={f.id} className={f.isActive ? '' : 'muted'}>
              <td>{f.code}</td>
              <td>{f.name}</td>
              <td>{f.axes ?? t('common.none')}</td>
              <td>{f.cnCode ?? t('common.none')}</td>
              <td>{t('item.family.itemsCount', { total: f.activeItems, following: f.followingItems })}</td>
              <td>
                {canManage && (
                  <button type="button" className="btn small ghost" onClick={() => setEditing(f.id)}>
                    {t('common.edit')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {editing !== undefined && <FamilyLoader key={String(editing)} id={editing} onClose={() => setEditing(undefined)} />}
    </div>
  );
}

function FamilyLoader({ id, onClose }: { readonly id: number | 'new'; readonly onClose: () => void }) {
  const detail = useFamilyDetail(id === 'new' ? undefined : id);
  const attributes = useAttributeDefinitions();
  if (attributes.data === undefined || (id !== 'new' && detail.data === undefined)) {
    return (
      <p role="status" className="muted">
        {t('app.loading')}
      </p>
    );
  }
  return <FamilyForm family={id === 'new' ? undefined : detail.data} attributes={attributes.data} onClose={onClose} />;
}

function FamilyForm({
  family,
  attributes,
  onClose,
}: {
  readonly family: FamilyDetail | undefined;
  readonly attributes: readonly AttributeDefinition[];
  readonly onClose: () => void;
}) {
  const { save } = useFamilyActions();
  const { notify } = useNotifier();
  const locked = family?.lockedAt != null;
  const [code, setCode] = useState(family?.code ?? '');
  const [name, setName] = useState(family?.name ?? '');
  const [cn, setCn] = useState(family?.cnCode ?? '');
  const [active, setActive] = useState(family?.isActive ?? true);
  const [axes, setAxes] = useState<(number | null)[]>([family?.axis1AttributeId ?? null, family?.axis2AttributeId ?? null, family?.axis3AttributeId ?? null]);
  const [mode, setMode] = useState<number>(family?.variantCreationMode ?? 1);
  const [collapse, setCollapse] = useState(family?.collapseSingleGroup ?? false);
  const [nameTemplate, setNameTemplate] = useState(family?.nameTemplate ?? '');
  const [skuTemplate, setSkuTemplate] = useState(family?.skuTemplate ?? '');
  const [rows, setRows] = useState<AttributeRow[]>((family?.attributes ?? []).map((a) => ({ ...a })));
  const [levels, setLevels] = useState<LevelRow[]>(
    (family?.stockLevels ?? []).map((l) => ({ slot: l.slot, source: l.source, groupDepth: l.groupDepth ?? null })),
  );
  const [defaults, setDefaults] = useState<DefaultRow[]>((family?.defaults ?? []).map((d) => ({ ...d })));
  const [error, setError] = useState<string | undefined>();
  const [preview, setPreview] = useState<string | undefined>();

  const listAttributes = attributes.filter((a) => a.dataType === 3 && (a.isActive || axes.includes(a.id)));
  const axisIds = axes.filter((a): a is number => a !== null);
  const normalizedCn = cn.replace(/ /g, '');
  const setAxis = (index: number, value: number | null) => {
    const next = [...axes];
    next[index] = value;
    // Un slot gol nu poate precede unul completat: golul muta axele urmatoare in sus.
    const filled = next.filter((a) => a !== null);
    setAxes([filled[0] ?? null, filled[1] ?? null, filled[2] ?? null]);
    setLevels(levels.filter((l) => l.slot <= filled.length));
    setDefaults([]);
  };

  const submit = async () => {
    setError(undefined);
    try {
      // La un cod NC8 schimbat pe o familie existenta, utilizatorul vede intai efectul; a doua apasare il aplica.
      if (family !== undefined && (family.cnCode ?? '') !== normalizedCn && preview === undefined) {
        const result = await previewFamilyCn(family.id, normalizedCn === '' ? null : normalizedCn);
        setPreview(t('item.family.preview', { change: result.willChange, keep: result.keepOwn }));
        return;
      }
      const saved = await save.mutateAsync({
        id: family?.id ?? null,
        code: code.trim(),
        name: name.trim(),
        cnCode: normalizedCn === '' ? null : normalizedCn,
        isActive: active,
        rowVersion: family?.rowVersion ?? null,
        axis1AttributeId: axes[0] ?? null,
        axis2AttributeId: axes[1] ?? null,
        axis3AttributeId: axes[2] ?? null,
        variantCreationMode: mode,
        collapseSingleGroup: collapse,
        nameTemplate: nameTemplate.trim() === '' ? null : nameTemplate.trim(),
        skuTemplate: skuTemplate.trim() === '' ? null : skuTemplate.trim(),
        attributes: rows.map((r, i) => ({
          attributeId: r.attributeId,
          sortOrder: (i + 1) * 10,
          isRequired: r.isRequired,
          templateCode: r.templateCode.trim(),
        })),
        stockLevels: levels.map((l, i) => ({ level: i + 1, slot: l.slot, source: l.source, groupDepth: l.source === 1 ? (l.groupDepth ?? 1) : null })),
        defaults,
      });
      notify(saved.updatedItems > 0 ? t('item.family.savedWith', { count: saved.updatedItems }) : t('item.family.saved'));
      onClose();
    } catch (e) {
      setError(problemText(e));
    }
  };

  const usedAttributes = new Set([...axisIds, ...rows.map((r) => r.attributeId)]);
  const addable = attributes.filter((a) => a.isActive && !usedAttributes.has(a.id));
  const valid = code.trim() !== '' && name.trim() !== '' && isCn(normalizedCn) && rows.every((r) => /^[A-Za-z][A-Za-z0-9_]{0,29}$/.test(r.templateCode.trim()));

  return (
    <form
      className="item-family-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void submit();
      }}
      aria-label={t('item.family.edit')}
    >
      <ErrorBanner message={error} />
      {locked && (
        <p className="muted" role="status">
          {t('item.family.locked')}
        </p>
      )}
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('item.family.code')}</span>
          <input className="cell-input" value={code} maxLength={30} onChange={(e) => setCode(e.target.value)} />
        </label>
        <label className="field">
          <span className="label">{t('item.family.name')}</span>
          <input className="cell-input" value={name} maxLength={120} onChange={(e) => setName(e.target.value)} />
        </label>
        <div className="field">
          <span className="label">{t('item.family.cn')}</span>
          <CnCodePicker
            value={normalizedCn === '' ? null : normalizedCn}
            onChange={(code) => {
              setCn(code ?? '');
              setPreview(undefined);
            }}
          />
        </div>
        <label className="check">
          <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
          {t('common.active')}
        </label>
      </div>

      <h3 className="section">{t('item.family.axesTitle')}</h3>
      <div className="grid g3">
        {[0, 1, 2].map((i) => (
          <label key={i} className="field">
            <span className="label">{t('item.family.axis', { n: i + 1 })}</span>
            <select
              className="cell-input"
              value={axes[i] ?? ''}
              disabled={locked || (i > 0 && axes[i - 1] === null)}
              onChange={(e) => setAxis(i, e.target.value === '' ? null : Number(e.target.value))}
            >
              <option value="">{t('common.none')}</option>
              {listAttributes
                .filter((a) => a.id === axes[i] || !axisIds.includes(a.id))
                .map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
            </select>
          </label>
        ))}
      </div>
      <fieldset className="field">
        <legend className="label">{t('item.family.mode')}</legend>
        <label className="check">
          <input type="radio" name="mode" checked={mode === 1} onChange={() => setMode(1)} />
          {t('item.family.mode1')}
        </label>
        <label className="check">
          <input type="radio" name="mode" checked={mode === 2} onChange={() => setMode(2)} />
          {t('item.family.mode2')}
        </label>
      </fieldset>
      <label className="check">
        <input type="checkbox" checked={collapse} onChange={(e) => setCollapse(e.target.checked)} />
        {t('item.family.collapse')}
      </label>
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('item.family.nameTemplate')}</span>
          <input
            className="cell-input"
            value={nameTemplate}
            maxLength={250}
            placeholder="{ITEM} {AX1} {AX2}"
            onChange={(e) => setNameTemplate(e.target.value)}
          />
        </label>
        <label className="field">
          <span className="label">{t('item.family.skuTemplate')}</span>
          <input className="cell-input" value={skuTemplate} maxLength={100} placeholder="{ITEM}-{AX1}-{AX2}" onChange={(e) => setSkuTemplate(e.target.value)} />
        </label>
      </div>
      <p className="muted small">{t('item.family.templateHint', { codes: rows.map((r) => `{${r.templateCode}}`).join(' ') })}</p>

      <h3 className="section">{t('item.family.attributes')}</h3>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('field.name')}</th>
            <th scope="col">{t('item.family.templateCode')}</th>
            <th scope="col">{t('item.family.required')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => {
            const existing = family?.attributes.some((a) => a.attributeId === r.attributeId) ?? false;
            return (
              <tr key={r.attributeId}>
                <td>{attributes.find((a) => a.id === r.attributeId)?.name ?? r.attributeId}</td>
                <td>
                  <input
                    className="cell-input"
                    value={r.templateCode}
                    maxLength={30}
                    disabled={locked && existing}
                    aria-label={t('item.family.templateCode')}
                    onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, templateCode: e.target.value } : x)))}
                  />
                </td>
                <td>
                  <input
                    type="checkbox"
                    checked={r.isRequired}
                    aria-label={t('item.family.required')}
                    onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, isRequired: e.target.checked } : x)))}
                  />
                </td>
                <td>
                  <button type="button" className="btn ghost small" disabled={locked && existing} onClick={() => setRows(rows.filter((_, j) => j !== i))}>
                    {t('common.remove')}
                  </button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {addable.length > 0 && (
        <label className="field">
          <span className="label">{t('item.family.addAttribute')}</span>
          <select
            className="cell-input"
            value=""
            onChange={(e) => {
              const picked = attributes.find((a) => a.id === Number(e.target.value));
              if (picked !== undefined) {
                setRows([
                  ...rows,
                  {
                    attributeId: picked.id,
                    sortOrder: (rows.length + 1) * 10,
                    isRequired: false,
                    templateCode: picked.code.replace(/[^A-Za-z0-9_]/g, '_').replace(/^[^A-Za-z]+/, 'A'),
                  },
                ]);
              }
            }}
          >
            <option value="">{t('common.none')}</option>
            {addable.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name}
              </option>
            ))}
          </select>
        </label>
      )}

      {axisIds.length > 0 && (
        <>
          <h3 className="section">{t('item.family.stock')}</h3>
          <p className="muted small">{t('item.family.stockHint')}</p>
          {levels.map((l, i) => (
            <div key={i} className="grid g3">
              <label className="field">
                <span className="label">{t('item.family.level', { n: i + 1 })}</span>
                <select
                  className="cell-input"
                  value={l.slot}
                  onChange={(e) => setLevels(levels.map((x, j) => (j === i ? { ...x, slot: Number(e.target.value) } : x)))}
                >
                  {axisIds.map((id, k) => (
                    <option key={id} value={k + 1}>
                      {attributes.find((a) => a.id === id)?.name}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span className="label">{t('item.family.source')}</span>
                <select
                  className="cell-input"
                  value={l.source}
                  onChange={(e) =>
                    setLevels(
                      levels.map((x, j) => (j === i ? { ...x, source: Number(e.target.value), groupDepth: Number(e.target.value) === 1 ? 1 : null } : x)),
                    )
                  }
                >
                  <option value={1}>{t('item.family.sourceGroup')}</option>
                  <option value={2}>{t('item.family.sourceValue')}</option>
                </select>
              </label>
              {l.source === 1 && (
                <label className="field">
                  <span className="label">{t('item.family.depth')}</span>
                  <select
                    className="cell-input"
                    value={l.groupDepth ?? 1}
                    onChange={(e) => setLevels(levels.map((x, j) => (j === i ? { ...x, groupDepth: Number(e.target.value) } : x)))}
                  >
                    {[1, 2, 3].map((d) => (
                      <option key={d} value={d}>
                        {d}
                      </option>
                    ))}
                  </select>
                </label>
              )}
              <button type="button" className="btn ghost small" onClick={() => setLevels(levels.filter((_, j) => j !== i))}>
                {t('common.remove')}
              </button>
            </div>
          ))}
          {levels.length < 3 && (
            <button type="button" className="btn ghost small" onClick={() => setLevels([...levels, { slot: 1, source: 2, groupDepth: null }])}>
              {t('item.family.addLevel')}
            </button>
          )}

          <h3 className="section">{t('item.family.defaults')}</h3>
          {axisIds.map((id, k) => (
            <DefaultsPicker key={id} slot={k + 1} attribute={attributes.find((a) => a.id === id)} defaults={defaults} onChange={setDefaults} />
          ))}
        </>
      )}

      {preview !== undefined && <p role="status">{preview}</p>}
      <div className="form-footer">
        <button type="submit" className="btn primary" disabled={save.isPending || !valid}>
          {preview === undefined ? t('common.save') : t('item.family.confirm')}
        </button>
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
      </div>
    </form>
  );
}

function DefaultsPicker({
  slot,
  attribute,
  defaults,
  onChange,
}: {
  readonly slot: number;
  readonly attribute: AttributeDefinition | undefined;
  readonly defaults: readonly DefaultRow[];
  readonly onChange: (next: DefaultRow[]) => void;
}) {
  const list = useValueList(attribute?.valueListId ?? undefined);
  const chosen = new Set(defaults.filter((d) => d.slot === slot).map((d) => d.valueId));
  const toggle = (valueId: number) => {
    onChange(chosen.has(valueId) ? defaults.filter((d) => !(d.slot === slot && d.valueId === valueId)) : [...defaults, { slot, valueId }]);
  };
  return (
    <fieldset>
      <legend>{attribute?.name}</legend>
      {(list.data?.values ?? [])
        .filter((v) => v.isActive)
        .map((v) => (
          <label key={v.id} className="check">
            <input type="checkbox" checked={chosen.has(v.id)} onChange={() => toggle(v.id)} />
            {v.name}
          </label>
        ))}
    </fieldset>
  );
}
