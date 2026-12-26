import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { PageHelp } from '../components/PageHelp';
import { openRecord } from '../components/openRecord';
import { unsavedChanges, type DiscardScope } from '../components/UnsavedChanges';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction, useToastAction } from '../components/useServerAction';
import { t } from '../i18n';
import { useItemLookups } from '../items/itemApi';
import {
  modelKeys,
  useGroupPalette,
  useValueList,
  useValueLists,
  valueListApi,
  valueListKeys,
  type PaletteValue,
  type ValueListDetail,
  type ValueListGroup,
  type ValueListValue,
} from '../items/modelApi';
import { problemText } from '../purchasing/purchasingApi';

/** Paleta sta sub fisa listei si ramane deschisa la alegerea altei liste: fiecare intreaba numai de ce se pierde din ea. */
const LIST_FORM: DiscardScope = 'card:valueList';
const PALETTE_FORM: DiscardScope = 'card:palette';

/**
 * Configurare › Liste de valori (02.01, 3.3.1; A3): listele (mărimi, culori, sisteme de măsură), grupele lor în arbore de cel mult 3 niveluri și valorile
 * (cu culoare opțională). Valorile și grupele nu se șterg, se dezactivează. Paleta grupelor de articole alege valorile implicite ale modelelor din grupă.
 */
export function ValueListsTab() {
  const lists = useValueLists();
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  const open = (next: number | 'new') =>
    openRecord(
      selected === undefined ? undefined : { id: selected === 'new' ? null : selected },
      { id: next === 'new' ? null : next },
      () => setSelected(next),
      LIST_FORM,
    );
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
              <button type="button" className="btn ghost small" onClick={() => open('new')}>
                {t('vl.add')}
              </button>
            </span>
          </div>
          <ul>
            {lists.data.map((l) => (
              <li key={l.id}>
                <button type="button" className={l.id === selected ? 'current' : ''} onClick={() => open(l.id)}>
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
  const { busy, error, run } = useServerAction(...valueListKeys);
  const list = detail?.list;
  const { draft, set, version, saved } = useMergedDraft(
    { code: list?.code ?? '', name: list?.name ?? '', isActive: list?.isActive ?? true },
    list?.rowVersion ?? null,
    LIST_FORM,
  );
  const { code, name, isActive } = draft;

  const submit = async () => {
    let id: number | undefined;
    const isSaved = await run(
      () => valueListApi.saveList({ id: list?.id ?? null, code, name, producerPartnerId: list?.producerPartnerId ?? null, isActive, rowVersion: version }),
      'common.saved',
      (answer) => {
        saved(draft, answer.rowVersion);
        id = answer.id;
      },
    );
    if (isSaved && id !== undefined) {
      onSaved(id);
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
            <input className="cell-input" value={code} maxLength={30} onChange={(e) => set({ code: e.target.value })} />
          </label>
          <label className="field">
            <span className="label">{t('field.name')}</span>
            <input className="cell-input" value={name} maxLength={120} onChange={(e) => set({ name: e.target.value })} />
          </label>
          <label className="check">
            <input type="checkbox" checked={isActive} onChange={(e) => set({ isActive: e.target.checked })} />
            {t('field.isActive')}
          </label>
        </div>
        <div className="form-footer">
          <button type="submit" className="btn primary" disabled={busy || code.trim() === '' || name.trim() === ''}>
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
            <GroupRow key={g.id} listId={detail.list.id} group={g} groups={detail.groups} />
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
            <ValueRow key={v.id} listId={detail.list.id} value={v} groups={detail.groups} />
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
  const { busy, run } = useToastAction(...valueListKeys);
  const { draft, isDirty, set, version, saved } = useMergedDraft(
    {
      code: group?.code ?? '',
      name: group?.name ?? '',
      parentId: group?.parentId ?? null,
      sortOrder: group?.sortOrder ?? 100,
      isActive: group?.isActive ?? true,
    },
    group?.rowVersion ?? null,
    LIST_FORM,
  );
  const { code, name, parentId, sortOrder, isActive } = draft;

  const save = async () => {
    const isSaved = await run(
      () =>
        valueListApi.saveGroup({
          id: group?.id ?? null,
          valueListId: listId,
          parentId,
          code: code.trim(),
          name: name.trim(),
          sortOrder,
          isActive,
          rowVersion: version,
        }),
      'common.saved',
      (answer) => saved(draft, answer.rowVersion),
    );
    if (isSaved) {
      onDone?.();
    }
  };

  return (
    <tr className={isActive ? '' : 'inactive'}>
      <td>
        <input className="cell-input" value={code} maxLength={30} aria-label={t('field.code')} onChange={(e) => set({ code: e.target.value })} />
      </td>
      <td>
        <input className="cell-input" value={name} maxLength={120} aria-label={t('field.name')} onChange={(e) => set({ name: e.target.value })} />
      </td>
      <td>
        <select
          className="cell-input"
          value={parentId ?? ''}
          aria-label={t('vl.parent')}
          onChange={(e) => set({ parentId: e.target.value === '' ? null : Number(e.target.value) })}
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
          onChange={(e) => set({ sortOrder: Number(e.target.value) })}
        />
      </td>
      <td>
        <input type="checkbox" checked={isActive} aria-label={t('common.active')} onChange={(e) => set({ isActive: e.target.checked })} />
      </td>
      <td>
        <button type="button" className="btn ghost small" disabled={busy || !isDirty || code.trim() === '' || name.trim() === ''} onClick={() => void save()}>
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
  const { busy, run } = useToastAction(...valueListKeys);
  const { draft, isDirty, set, version, saved } = useMergedDraft(
    {
      code: value?.code ?? '',
      name: value?.name ?? '',
      groupId: value?.groupId ?? null,
      color: value?.colorHex ?? '',
      sortOrder: value?.sortOrder ?? 100,
      isActive: value?.isActive ?? true,
    },
    value?.rowVersion ?? null,
    LIST_FORM,
  );
  const { code, name, groupId, color, sortOrder, isActive } = draft;

  const save = async () => {
    const isSaved = await run(
      () =>
        valueListApi.saveValue({
          id: value?.id ?? null,
          valueListId: listId,
          groupId,
          code: code.trim(),
          name: name.trim(),
          colorHex: color.trim() === '' ? null : color.trim(),
          sortOrder,
          isActive,
          rowVersion: version,
        }),
      'common.saved',
      (answer) => saved(draft, answer.rowVersion),
    );
    if (isSaved) {
      onDone?.();
    }
  };

  return (
    <tr className={isActive ? '' : 'inactive'}>
      <td>
        <input className="cell-input" value={code} maxLength={30} aria-label={t('field.code')} onChange={(e) => set({ code: e.target.value })} />
      </td>
      <td>
        <input className="cell-input" value={name} maxLength={120} aria-label={t('field.name')} onChange={(e) => set({ name: e.target.value })} />
      </td>
      <td>
        <select
          className="cell-input"
          value={groupId ?? ''}
          aria-label={t('vl.group')}
          onChange={(e) => set({ groupId: e.target.value === '' ? null : Number(e.target.value) })}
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
            onChange={(e) => set({ color: e.target.value })}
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
          onChange={(e) => set({ sortOrder: Number(e.target.value) })}
        />
      </td>
      <td>
        <input type="checkbox" checked={isActive} aria-label={t('common.active')} onChange={(e) => set({ isActive: e.target.checked })} />
      </td>
      <td>
        <button type="button" className="btn ghost small" disabled={busy || !isDirty || code.trim() === '' || name.trim() === ''} onClick={() => void save()}>
          {t('common.save')}
        </button>
      </td>
    </tr>
  );
}

/** Paleta unei grupe de articole: valorile implicite (din orice listă) ale modelelor din grupă. */
function PalettePanel() {
  const lookups = useItemLookups();
  const [groupId, setGroupId] = useState<number | undefined>();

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
            const next = e.target.value === '' ? undefined : Number(e.target.value);
            unsavedChanges.whenDiscarded(() => setGroupId(next), PALETTE_FORM);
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
      {lookups.isLoadingError && <LoadError message={problemText(lookups.error)} onRetry={() => void lookups.refetch()} />}
      {groupId !== undefined && <PaletteEditor key={groupId} groupId={groupId} />}
    </section>
  );
}

/** Salvarea inlocuieste toata paleta: fara cea citita, a grupei alese, nu se poate bifa nimic (altfel s-ar sterge valorile necitite). */
function PaletteEditor({ groupId }: { readonly groupId: number }) {
  const palette = useGroupPalette(groupId);
  if (palette.data === undefined) {
    return palette.isError ? (
      <LoadError message={problemText(palette.error)} onRetry={() => void palette.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <PaletteForm groupId={groupId} values={palette.data} readAt={palette.dataUpdatedAt} />;
}

/** Bifele, cate un camp pe valoare: cele ale altcuiva, recitite, raman langa cele de aici. */
type PaletteDraft = Readonly<Record<string, true | undefined>>;

function PaletteForm({ groupId, values, readAt }: { readonly groupId: number; readonly values: readonly PaletteValue[]; readonly readAt: number }) {
  const lists = useValueLists();
  const { busy, run } = useToastAction(modelKeys.palette(groupId));
  const server: PaletteDraft = Object.fromEntries(values.map((p) => [String(p.valueId), true as const]));
  const { draft, isDirty, set, saved } = useMergedDraft<PaletteDraft>(server, null, PALETTE_FORM, true, readAt);
  const current = new Set(
    Object.entries(draft)
      .filter(([, on]) => on === true)
      .map(([id]) => Number(id)),
  );
  const toggle = (id: number) => set({ [String(id)]: current.has(id) ? undefined : true });
  const save = () =>
    run(
      () => valueListApi.savePalette(groupId, [...current]),
      'common.saved',
      () => saved(draft),
    );

  return (
    <>
      {(lists.data ?? [])
        .filter((l) => l.isActive)
        .map((l) => (
          <PaletteList key={l.id} listId={l.id} name={l.name} current={current} onToggle={toggle} />
        ))}
      <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={() => void save()}>
        {t('common.save')}
      </button>
    </>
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
      {detail.isLoadingError && <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />}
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
