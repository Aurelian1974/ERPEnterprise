import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { PageHelp } from '../components/PageHelp';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { useItemLookups } from '../items/itemApi';
import {
  useGroupPalette,
  useModelActions,
  useValueList,
  useValueLists,
  type ValueListDetail,
  type ValueListGroup,
  type ValueListValue,
} from '../items/modelApi';
import { problemText } from '../purchasing/purchasingApi';

/**
 * Configurare › Liste de valori (02.01, 3.3.1; A3): listele (mărimi, culori, sisteme de măsură), grupele lor în arbore de cel mult 3 niveluri și valorile
 * (cu culoare opțională). Valorile și grupele nu se șterg, se dezactivează. Paleta grupelor de articole alege valorile implicite ale modelelor din grupă.
 */
export function ValueListsTab() {
  const lists = useValueLists();
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  if (lists.data === undefined) {
    return lists.isError ? (
      <LoadError message={problemText(lists.error)} onRetry={() => void lists.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <>
      <div className="split attributes">
        <section className="card dimension-types" aria-labelledby="vl-title">
          <div className="card-head">
            <h2 id="vl-title">{t('vl.title')}</h2>
            <span className="actions">
              <PageHelp chapter="liste-valori" small />
              <button type="button" className="btn ghost small" onClick={() => setSelected('new')}>
                {t('vl.add')}
              </button>
            </span>
          </div>
          <ul>
            {lists.data.map((l) => (
              <li key={l.id}>
                <button type="button" className={l.id === selected ? 'current' : ''} onClick={() => setSelected(l.id)}>
                  <span>
                    {l.name}
                    {l.isActive ? '' : ` · ${t('dim.inactiveOne')}`}
                  </span>
                  <span className="muted small">{l.vals}</span>
                </button>
              </li>
            ))}
          </ul>
          <p className="muted small">{t('vl.hint')}</p>
        </section>
        <section className="card detail-card">
          {selected === undefined ? (
            <p className="muted empty-detail">{t('vl.select')}</p>
          ) : (
            <ListEditor key={String(selected)} id={selected} onSaved={setSelected} />
          )}
          <PalettePanel />
        </section>
      </div>
    </>
  );
}

function ListEditor({ id, onSaved }: { readonly id: number | 'new'; readonly onSaved: (id: number) => void }) {
  const detail = useValueList(id === 'new' ? undefined : id);
  if (id !== 'new' && detail.data === undefined) {
    return detail.isError ? (
      <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <ListForm detail={id === 'new' ? undefined : detail.data} onSaved={onSaved} />;
}

function ListForm({ detail, onSaved }: { readonly detail: ValueListDetail | undefined; readonly onSaved: (id: number) => void }) {
  const { saveList } = useModelActions();
  const { notify } = useNotifier();
  const list = detail?.list;
  const [code, setCode] = useState(list?.code ?? '');
  const [name, setName] = useState(list?.name ?? '');
  const [isActive, setIsActive] = useState(list?.isActive ?? true);
  const [error, setError] = useState<string | undefined>();

  const submit = async () => {
    setError(undefined);
    try {
      const saved = await saveList.mutateAsync({
        id: list?.id ?? null,
        code,
        name,
        producerPartnerId: list?.producerPartnerId ?? null,
        isActive,
        rowVersion: list?.rowVersion ?? null,
      });
      notify(t('common.saved'));
      onSaved(saved.id);
    } catch (e) {
      setError(problemText(e));
    }
  };

  return (
    <>
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          void submit();
        }}
        aria-label={t('vl.edit')}
      >
        <ErrorBanner message={error} />
        <div className="grid g3">
          <label className="field">
            <span className="label">{t('field.code')}</span>
            <input className="cell-input" value={code} maxLength={30} onChange={(e) => setCode(e.target.value)} />
          </label>
          <label className="field">
            <span className="label">{t('field.name')}</span>
            <input className="cell-input" value={name} maxLength={120} onChange={(e) => setName(e.target.value)} />
          </label>
          <label className="check">
            <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
            {t('field.isActive')}
          </label>
        </div>
        <div className="form-footer">
          <button type="submit" className="btn primary" disabled={saveList.isPending || code.trim() === '' || name.trim() === ''}>
            {t('common.save')}
          </button>
        </div>
      </form>
      {detail !== undefined && <GroupsAndValues detail={detail} />}
    </>
  );
}

function GroupsAndValues({ detail }: { readonly detail: ValueListDetail }) {
  const [newGroup, setNewGroup] = useState(false);
  const [newValue, setNewValue] = useState(false);
  return (
    <>
      <h3 className="section">{t('vl.groups')}</h3>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('field.code')}</th>
            <th scope="col">{t('field.name')}</th>
            <th scope="col">{t('vl.parent')}</th>
            <th scope="col">{t('dimType.order')}</th>
            <th scope="col">{t('common.active')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {detail.groups.map((g) => (
            <GroupRow key={`${g.id}-${g.rowVersion}`} listId={detail.list.id} group={g} groups={detail.groups} />
          ))}
          {newGroup && <GroupRow listId={detail.list.id} group={undefined} groups={detail.groups} onDone={() => setNewGroup(false)} />}
        </tbody>
      </table>
      <button type="button" className="btn ghost small" onClick={() => setNewGroup(true)} disabled={newGroup}>
        {t('vl.addGroup')}
      </button>

      <h3 className="section">{t('attr.values')}</h3>
      <p className="muted small">{t('vl.valuesHint')}</p>
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('field.code')}</th>
            <th scope="col">{t('field.name')}</th>
            <th scope="col">{t('vl.group')}</th>
            <th scope="col">{t('vl.color')}</th>
            <th scope="col">{t('dimType.order')}</th>
            <th scope="col">{t('common.active')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {detail.values.map((v) => (
            <ValueRow key={`${v.id}-${v.rowVersion}`} listId={detail.list.id} value={v} groups={detail.groups} />
          ))}
          {newValue && <ValueRow listId={detail.list.id} value={undefined} groups={detail.groups} onDone={() => setNewValue(false)} />}
        </tbody>
      </table>
      <button type="button" className="btn ghost small" onClick={() => setNewValue(true)} disabled={newValue}>
        {t('attr.addValue')}
      </button>
    </>
  );
}

function indent(group: ValueListGroup): string {
  return `${'— '.repeat(Math.max(0, group.depth - 1))}${group.name}`;
}

function GroupRow({
  listId,
  group,
  groups,
  onDone,
}: {
  readonly listId: number;
  readonly group: ValueListGroup | undefined;
  readonly groups: readonly ValueListGroup[];
  readonly onDone?: () => void;
}) {
  const { saveGroup } = useModelActions();
  const { notify } = useNotifier();
  const [code, setCode] = useState(group?.code ?? '');
  const [name, setName] = useState(group?.name ?? '');
  const [parentId, setParentId] = useState<number | null>(group?.parentId ?? null);
  const [sortOrder, setSortOrder] = useState(group?.sortOrder ?? 100);
  const [isActive, setIsActive] = useState(group?.isActive ?? true);
  const dirty =
    group === undefined ||
    code !== group.code ||
    name !== group.name ||
    parentId !== (group.parentId ?? null) ||
    sortOrder !== group.sortOrder ||
    isActive !== group.isActive;

  const save = async () => {
    try {
      await saveGroup.mutateAsync({
        id: group?.id ?? null,
        valueListId: listId,
        parentId,
        code: code.trim(),
        name: name.trim(),
        sortOrder,
        isActive,
        rowVersion: group?.rowVersion ?? null,
      });
      notify(t('common.saved'));
      onDone?.();
    } catch (e) {
      notify(problemText(e), 'error');
    }
  };

  return (
    <tr className={isActive ? '' : 'inactive'}>
      <td>
        <input className="cell-input" value={code} maxLength={30} aria-label={t('field.code')} onChange={(e) => setCode(e.target.value)} />
      </td>
      <td>
        <input className="cell-input" value={name} maxLength={120} aria-label={t('field.name')} onChange={(e) => setName(e.target.value)} />
      </td>
      <td>
        <select
          className="cell-input"
          value={parentId ?? ''}
          aria-label={t('vl.parent')}
          onChange={(e) => setParentId(e.target.value === '' ? null : Number(e.target.value))}
        >
          <option value="">{t('common.none')}</option>
          {groups
            .filter((g) => g.id !== group?.id && g.depth < 3)
            .map((g) => (
              <option key={g.id} value={g.id}>
                {indent(g)}
              </option>
            ))}
        </select>
      </td>
      <td>
        <input
          className="cell-input num"
          type="number"
          value={sortOrder}
          aria-label={t('dimType.order')}
          onChange={(e) => setSortOrder(Number(e.target.value))}
        />
      </td>
      <td>
        <input type="checkbox" checked={isActive} aria-label={t('common.active')} onChange={(e) => setIsActive(e.target.checked)} />
      </td>
      <td>
        <button
          type="button"
          className="btn ghost small"
          disabled={saveGroup.isPending || !dirty || code.trim() === '' || name.trim() === ''}
          onClick={() => void save()}
        >
          {t('common.save')}
        </button>
      </td>
    </tr>
  );
}

function ValueRow({
  listId,
  value,
  groups,
  onDone,
}: {
  readonly listId: number;
  readonly value: ValueListValue | undefined;
  readonly groups: readonly ValueListGroup[];
  readonly onDone?: () => void;
}) {
  const { saveValue } = useModelActions();
  const { notify } = useNotifier();
  const [code, setCode] = useState(value?.code ?? '');
  const [name, setName] = useState(value?.name ?? '');
  const [groupId, setGroupId] = useState<number | null>(value?.groupId ?? null);
  const [color, setColor] = useState(value?.colorHex ?? '');
  const [sortOrder, setSortOrder] = useState(value?.sortOrder ?? 100);
  const [isActive, setIsActive] = useState(value?.isActive ?? true);
  const dirty =
    value === undefined ||
    code !== value.code ||
    name !== value.name ||
    groupId !== (value.groupId ?? null) ||
    color !== (value.colorHex ?? '') ||
    sortOrder !== value.sortOrder ||
    isActive !== value.isActive;

  const save = async () => {
    try {
      await saveValue.mutateAsync({
        id: value?.id ?? null,
        valueListId: listId,
        groupId,
        code: code.trim(),
        name: name.trim(),
        colorHex: color.trim() === '' ? null : color.trim(),
        sortOrder,
        isActive,
        rowVersion: value?.rowVersion ?? null,
      });
      notify(t('common.saved'));
      onDone?.();
    } catch (e) {
      notify(problemText(e), 'error');
    }
  };

  return (
    <tr className={isActive ? '' : 'inactive'}>
      <td>
        <input className="cell-input" value={code} maxLength={30} aria-label={t('field.code')} onChange={(e) => setCode(e.target.value)} />
      </td>
      <td>
        <input className="cell-input" value={name} maxLength={120} aria-label={t('field.name')} onChange={(e) => setName(e.target.value)} />
      </td>
      <td>
        <select
          className="cell-input"
          value={groupId ?? ''}
          aria-label={t('vl.group')}
          onChange={(e) => setGroupId(e.target.value === '' ? null : Number(e.target.value))}
        >
          <option value="">{t('common.none')}</option>
          {groups
            .filter((g) => g.isActive || g.id === value?.groupId)
            .map((g) => (
              <option key={g.id} value={g.id}>
                {indent(g)}
              </option>
            ))}
        </select>
      </td>
      <td>
        <span className="color-cell">
          <input
            className="cell-input"
            value={color}
            maxLength={7}
            placeholder="#RRGGBB"
            aria-label={t('vl.color')}
            onChange={(e) => setColor(e.target.value)}
          />
          {/^#[0-9A-Fa-f]{6}$/.test(color) && <span className="color-swatch" style={{ background: color }} aria-hidden="true" />}
        </span>
      </td>
      <td>
        <input
          className="cell-input num"
          type="number"
          value={sortOrder}
          aria-label={t('dimType.order')}
          onChange={(e) => setSortOrder(Number(e.target.value))}
        />
      </td>
      <td>
        <input type="checkbox" checked={isActive} aria-label={t('common.active')} onChange={(e) => setIsActive(e.target.checked)} />
      </td>
      <td>
        <button
          type="button"
          className="btn ghost small"
          disabled={saveValue.isPending || !dirty || code.trim() === '' || name.trim() === ''}
          onClick={() => void save()}
        >
          {t('common.save')}
        </button>
      </td>
    </tr>
  );
}

/** Paleta unei grupe de articole: valorile implicite (din orice listă) ale modelelor din grupă. */
function PalettePanel() {
  const lookups = useItemLookups();
  const lists = useValueLists();
  const [groupId, setGroupId] = useState<number | undefined>();
  const palette = useGroupPalette(groupId);
  const { savePalette } = useModelActions();
  const { notify } = useNotifier();
  const [chosen, setChosen] = useState<ReadonlySet<number> | undefined>();
  const current = chosen ?? new Set((palette.data ?? []).map((p) => p.valueId));

  const toggle = (id: number) => {
    const next = new Set(current);
    if (!next.delete(id)) {
      next.add(id);
    }
    setChosen(next);
  };
  const save = async () => {
    if (groupId === undefined) {
      return;
    }
    try {
      await savePalette.mutateAsync({ groupId, valueIds: [...current] });
      setChosen(undefined);
      notify(t('common.saved'));
    } catch (e) {
      notify(problemText(e), 'error');
    }
  };

  return (
    <section aria-labelledby="palette-title">
      <h3 className="section" id="palette-title">
        {t('vl.palette')}
      </h3>
      <p className="muted small">{t('vl.paletteHint')}</p>
      <label className="field">
        <span className="label">{t('vl.paletteGroup')}</span>
        <select
          className="cell-input"
          value={groupId ?? ''}
          onChange={(e) => {
            setGroupId(e.target.value === '' ? undefined : Number(e.target.value));
            setChosen(undefined);
          }}
        >
          <option value="">{t('common.none')}</option>
          {(lookups.data?.groups ?? []).map((g) => (
            <option key={g.id} value={g.id}>
              {g.name}
            </option>
          ))}
        </select>
      </label>
      {groupId !== undefined &&
        (lists.data ?? []).filter((l) => l.isActive).map((l) => <PaletteList key={l.id} listId={l.id} name={l.name} current={current} onToggle={toggle} />)}
      {groupId !== undefined && (
        <button type="button" className="btn primary" disabled={savePalette.isPending || chosen === undefined} onClick={() => void save()}>
          {t('common.save')}
        </button>
      )}
    </section>
  );
}

function PaletteList({
  listId,
  name,
  current,
  onToggle,
}: {
  readonly listId: number;
  readonly name: string;
  readonly current: ReadonlySet<number>;
  readonly onToggle: (id: number) => void;
}) {
  const detail = useValueList(listId);
  return (
    <fieldset>
      <legend>{name}</legend>
      {(detail.data?.values ?? [])
        .filter((v) => v.isActive)
        .map((v) => (
          <label key={v.id} className="check">
            <input type="checkbox" checked={current.has(v.id)} onChange={() => onToggle(v.id)} />
            {v.name} <span className="muted small">{v.code}</span>
          </label>
        ))}
    </fieldset>
  );
}
