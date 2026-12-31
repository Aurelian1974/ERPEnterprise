import { decimalOrNull } from '../format/money';
import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { atShownRow, problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { t, type TextKey } from '../i18n';
import {
  fixedAssetApi,
  fixedAssetKeys,
  lifeRange,
  parseAmount,
  useAssetGroup,
  useAssetGroups,
  useClassifications,
  useDepreciationProfiles,
  useFixedAssetNomenclatures,
  useFixedAssetSettings,
  type AssetGroupBook,
  type AssetGroupEdit,
  type ClassificationNode,
  type DepreciationProfile,
} from './fixedAssetsApi';
import { useExclusive } from '../components/useExclusive';

const NATURES = [1, 2, 3, 4, 5] as const;
export const BOOK_BITS: Readonly<Record<string, number>> = { BOOK: 1, TAX: 2, IFRS: 4 };
const depreciable = (nature: number) => nature === 1 || nature === 2;
/** Grupele de obiecte de inventar si investitiile in curs nu au regimuri (M1 3.5). */
export const hasBooks = (nature: number) => nature !== 4 && nature !== 5;

/** Formularul grupei: valorile numerice raman text pana la trimitere, ca sa nu se piarda zecimalele scrise in format romanesc. */
export interface GroupDraft {
  readonly group: AssetGroupEdit;
  readonly classificationCode: string;
  readonly nonDeductible: string;
  readonly cap: string;
  readonly minCapitalization: string;
}

export const draftOfGroup = (g: AssetGroupEdit, classifications: readonly ClassificationNode[]): GroupDraft => ({
  group: g,
  classificationCode: classifications.find((c) => c.id === g.defaultClassificationId)?.code ?? '',
  nonDeductible: (g.nonDeductibleShare ?? '').replace('.', ','),
  cap: (g.fiscalDepreciationCap ?? '').replace('.', ','),
  minCapitalization: (g.minCapitalizationAmount ?? '').replace('.', ','),
});

const ACCOUNT = /^\d{3,4}(\.[A-Za-z0-9]+)*$/;

/** Erorile formularului pe camp (aceleasi reguli ca validatorul; conturile si clasa se verifica si pe server). */
export function groupErrors(d: GroupDraft, classifications: readonly ClassificationNode[]): Partial<Record<string, TextKey>> {
  const g = d.group;
  const errors: Partial<Record<string, TextKey>> = {};
  const optionalNumber = (text: string) => text.trim() === '' || parseAmount(text) !== undefined;
  if (!/^[A-Za-z0-9_.-]{1,20}$/.test(g.code.trim())) errors.code = 'fa.grp.codeInvalid';
  if (g.name.trim() === '') errors.name = 'fa.grp.nameRequired';
  if (!ACCOUNT.test(g.assetAccountCode.trim())) errors.assetAccountCode = 'fa.grp.accountInvalid';
  if (depreciable(g.nature)) {
    if (!ACCOUNT.test((g.depreciationAccountCode ?? '').trim())) errors.depreciationAccountCode = 'fa.grp.accountInvalid';
    if (!ACCOUNT.test((g.depreciationExpenseAccountCode ?? '').trim())) errors.depreciationExpenseAccountCode = 'fa.grp.accountInvalid';
  }
  if (g.nature === 1) {
    const node = classifications.find((c) => c.code === d.classificationCode.trim());
    if (node === undefined) errors.classification = 'fa.grp.classificationUnknown';
    else if (!node.isSelectable || node.validTo != null) errors.classification = 'fa.grp.classificationNotSelectable';
  }
  const share = parseAmount(d.nonDeductible);
  if (!optionalNumber(d.nonDeductible) || (share !== undefined && (share < 0 || share > 100))) errors.nonDeductible = 'fa.grp.shareInvalid';
  if (!optionalNumber(d.cap) || (parseAmount(d.cap) ?? 1) <= 0) errors.cap = 'fa.grp.capInvalid';
  if (!optionalNumber(d.minCapitalization) || (parseAmount(d.minCapitalization) ?? 0) < 0) errors.minCapitalization = 'fa.grp.amountInvalid';
  if (hasBooks(g.nature) && g.nature !== 5 && (!g.books.some((b) => b.bookCode === 'BOOK') || !g.books.some((b) => b.bookCode === 'TAX'))) {
    errors.books = 'fa.grp.booksRequired';
  }
  return errors;
}

/** Corpul trimis serverului: textele numerice convertite, clasa din cod, regimurile golite pentru naturile fara amortizare. */
export function groupBody(d: GroupDraft, classifications: readonly ClassificationNode[]): AssetGroupEdit {
  const g = d.group;
  const optional = (text: string) => (text.trim() === '' ? null : decimalOrNull(parseAmount(text)));
  const trimmed = (s: string | null) => (s == null || s.trim() === '' ? null : s.trim());
  return {
    ...g,
    code: g.code.trim(),
    name: g.name.trim(),
    assetAccountCode: g.assetAccountCode.trim(),
    depreciationAccountCode: trimmed(g.depreciationAccountCode),
    depreciationExpenseAccountCode: trimmed(g.depreciationExpenseAccountCode),
    impairmentAccountCode: trimmed(g.impairmentAccountCode),
    revaluationReserveAccountCode: trimmed(g.revaluationReserveAccountCode),
    defaultClassificationId: classifications.find((c) => c.code === d.classificationCode.trim())?.id ?? null,
    nonDeductibleShare: optional(d.nonDeductible),
    fiscalDepreciationCap: optional(d.cap),
    minCapitalizationAmount: optional(d.minCapitalization),
    books: hasBooks(g.nature) ? g.books : [],
    intangibleKind: g.nature === 2 ? g.intangibleKind : 0,
  };
}

const newGroup = (): AssetGroupEdit => ({
  id: null,
  code: '',
  name: '',
  nature: 1,
  defaultClassificationId: null,
  assetAccountCode: '',
  depreciationAccountCode: null,
  depreciationExpenseAccountCode: null,
  impairmentAccountCode: null,
  revaluationReserveAccountCode: null,
  revaluationAffectsTax: false,
  nonDeductibleShare: null,
  fiscalDepreciationCap: null,
  minCapitalizationAmount: null,
  allowBelowThreshold: false,
  componentPolicy: 0,
  trackSerialNumber: false,
  requireResponsible: true,
  requireLocation: true,
  labelFormatId: null,
  inventoryNumberSeriesId: null,
  isActive: true,
  books: [],
  rowVersion: null,
  intangibleKind: 0,
});

/** Mijloace fixe › Clasificare › Grupe (02.15 M1 3.5; macheta m1-03): lista grupelor firmei si fisa grupei cu conturile si regimurile. */
export function AssetGroupsPage() {
  const groups = useAssetGroups();
  const user = useCurrentUser();
  const canSave = user.data?.permissions.includes('FixedAssets.Configuration.Manage') === true;
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  const [search, setSearch] = useState('');
  const open = (next: number | 'new') => {
    if (next !== selected) unsavedChanges.whenDiscarded(() => setSelected(next), 'form');
  };
  const rows = useMemo(() => {
    const term = search.trim().toLowerCase();
    return (groups.data ?? []).filter((g) => term === '' || g.code.toLowerCase().includes(term) || g.name.toLowerCase().includes(term));
  }, [groups.data, search]);

  return (
    <div className="page wide fa-page">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.classification')} › {t('menu.faGroups')}
      </div>
      <div className="head">
        <h1>{t('menu.faGroups')}</h1>
        {canSave && (
          <button type="button" className="btn primary" onClick={() => open('new')}>
            {t('fa.grp.new')}
          </button>
        )}
      </div>
      <div className="sub2">{t('fa.grp.subtitle')}</div>
      {groups.isError && <LoadError message={groups.error.message} onRetry={() => void groups.refetch()} />}
      <div className="split">
        <section className="card list-card" aria-label={t('menu.faGroups')}>
          <div className="toolbar">
            <input
              className="cell-input"
              type="search"
              value={search}
              placeholder={t('fa.grp.search')}
              aria-label={t('fa.grp.search')}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>
          {groups.data === undefined && !groups.isError && (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )}
          <table className="simple pick-list" aria-busy={groups.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('fa.grp.group')}</th>
                <th scope="col">{t('fa.grp.accounts')}</th>
                <th scope="col">{t('fa.grp.tax')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((g) => (
                <tr key={g.id}>
                  <td>
                    <button type="button" className="link-button" aria-current={g.id === selected} onClick={() => open(g.id)}>
                      <span className="mono">{g.code}</span>
                    </button>
                    {!g.isActive && <span className="pill bad">{t('common.inactive')}</span>}
                    <div className="muted small">
                      {g.name} · {t(`fa.nature.${g.nature}` as TextKey)}
                    </div>
                  </td>
                  <td className="mono">
                    {g.assetAccountCode}
                    {g.depreciationAccountCode != null && ` / ${g.depreciationAccountCode}`}
                  </td>
                  <td className="small">
                    {g.classificationCode != null && <span className="mono">{g.classificationCode} </span>}
                    {g.taxProfileCode ?? ''}
                    {g.taxLifeMonths != null && ` · ${t('fa.grp.months', { n: g.taxLifeMonths })}`}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {groups.data !== undefined && <p className="muted small">{t('fa.grp.count', { count: rows.length })}</p>}
        </section>
        <section className="card">
          {selected === undefined && <p className="muted">{t('fa.grp.pick')}</p>}
          {selected === 'new' && <GroupLoader key="new" initial={newGroup()} canSave={canSave} onSaved={setSelected} />}
          {typeof selected === 'number' && <ExistingGroup key={selected} id={selected} canSave={canSave} onSaved={setSelected} />}
        </section>
      </div>
    </div>
  );
}

function ExistingGroup({ id, canSave, onSaved }: { readonly id: number; readonly canSave: boolean; readonly onSaved: (id: number) => void }) {
  const group = useAssetGroup(id);
  if (group.data === undefined) {
    return group.isError ? (
      <LoadError message={group.error.message} onRetry={() => void group.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <GroupLoader key={group.data.rowVersion ?? ''} initial={group.data} canSave={canSave} onSaved={onSaved} />;
}

/** Asteapta catalogul (pentru codul clasei) inainte de a initializa formularul, ca ciorna sa nu porneasca fara clasa. */
function GroupLoader(props: { readonly initial: AssetGroupEdit; readonly canSave: boolean; readonly onSaved: (id: number) => void }) {
  const catalog = useClassifications();
  if (catalog.data === undefined) {
    return catalog.isError ? (
      <LoadError message={catalog.error.message} onRetry={() => void catalog.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <GroupForm {...props} classifications={catalog.data} />;
}

function GroupForm({
  initial,
  canSave,
  onSaved,
  classifications,
}: {
  readonly initial: AssetGroupEdit;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
  readonly classifications: readonly ClassificationNode[];
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const profiles = useDepreciationProfiles();
  const nomenclatures = useFixedAssetNomenclatures();
  const settings = useFixedAssetSettings();
  const baseline = useMemo(() => draftOfGroup(initial, classifications), [initial, classifications]);
  const [draft, setDraft] = useState<GroupDraft>(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = groupErrors(draft, classifications);
  const invalid = Object.keys(errors).length > 0;
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useDraftGuard(canSave ? draft : null);
  const g = draft.group;
  const set = (patch: Partial<AssetGroupEdit>) => setDraft({ ...draft, group: { ...g, ...patch } });
  const node = classifications.find((c) => c.code === draft.classificationCode.trim());
  const bookCodes = settings.data?.ifrsBookEnabled === true ? ['BOOK', 'TAX', 'IFRS'] : ['BOOK', 'TAX'];

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    const body = groupBody(draft, classifications);
    try {
      const saved = await fixedAssetApi.saveGroup(body);
      markClean();
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: fixedAssetKeys.groups }),
        queryClient.invalidateQueries({ queryKey: fixedAssetKeys.group(saved.id) }),
      ]);
      notify(t('fa.grp.saved'));
      onSaved(saved.id);
    } catch (e) {
      // Pleaca numai regimurile bifate: refuzul numeste regimul, nu pozitia lui in cerere.
      setError(problemMessage(atShownRow(e, body.books, (b) => t(`fa.book.${b.bookCode}` as TextKey), 'books')));
    } finally {
      setSaving(false);
    }
  });

  const text = (
    label: TextKey,
    key:
      | 'code'
      | 'name'
      | 'assetAccountCode'
      | 'depreciationAccountCode'
      | 'depreciationExpenseAccountCode'
      | 'impairmentAccountCode'
      | 'revaluationReserveAccountCode',
    mono = true,
  ) => (
    <label className="stacked">
      {t(label)}
      <input
        className={mono ? 'cell-input mono' : 'cell-input'}
        value={g[key] ?? ''}
        maxLength={key === 'name' ? 100 : 20}
        aria-invalid={errors[key] !== undefined}
        onChange={(e) => set({ [key]: e.target.value })}
      />
      {errors[key] !== undefined && (
        <span className="field-error" role="alert">
          {t(errors[key])}
        </span>
      )}
    </label>
  );
  const numberField = (label: TextKey, key: 'nonDeductible' | 'cap' | 'minCapitalization', unit: string) => (
    <label className="stacked">
      {t(label)}
      <span className="with-unit">
        <input
          className="cell-input num"
          inputMode="decimal"
          value={draft[key]}
          aria-invalid={errors[key] !== undefined}
          onChange={(e) => setDraft({ ...draft, [key]: e.target.value })}
        />
        <span className="muted">{unit}</span>
      </span>
      {errors[key] !== undefined && (
        <span className="field-error" role="alert">
          {t(errors[key])}
        </span>
      )}
    </label>
  );
  const check = (
    label: TextKey,
    key: 'revaluationAffectsTax' | 'allowBelowThreshold' | 'trackSerialNumber' | 'requireResponsible' | 'requireLocation' | 'isActive',
  ) => (
    <label className="check inline">
      <input type="checkbox" checked={g[key]} onChange={(e) => set({ [key]: e.target.checked })} />
      {t(label)}
    </label>
  );

  return (
    <>
      <h2>
        {initial.id == null ? (
          t('fa.grp.newTitle')
        ) : (
          <>
            <span className="mono">{initial.code}</span> {initial.name}
          </>
        )}
      </h2>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.grp.general')}</legend>
        <div className="cols3">
          {text('fa.nom.code', 'code')}
          {text('fa.nom.name', 'name', false)}
          <label className="stacked">
            {t('fa.grp.nature')}
            <select className="cell-input" value={g.nature} onChange={(e) => set({ nature: Number(e.target.value) })}>
              {NATURES.map((n) => (
                <option key={n} value={n}>
                  {t(`fa.nature.${n}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
          {g.nature === 2 && (
            <label className="stacked">
              {t('fa.grp.intangibleKind')}
              <select className="cell-input" value={g.intangibleKind} onChange={(e) => set({ intangibleKind: Number(e.target.value) })}>
                {[0, 1, 2].map((k) => (
                  <option key={k} value={k}>
                    {t(`fa.grp.intangibleKind.${String(k)}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
          )}
          {g.nature === 1 && (
            <label className="stacked">
              {t('fa.grp.classification')}
              <input
                className="cell-input mono"
                list="fa-classes"
                value={draft.classificationCode}
                aria-invalid={errors.classification !== undefined}
                onChange={(e) => setDraft({ ...draft, classificationCode: e.target.value })}
              />
              <datalist id="fa-classes">
                {classifications
                  .filter((c) => c.isSelectable && c.validTo == null)
                  .map((c) => (
                    <option key={c.id} value={c.code}>
                      {c.name}
                    </option>
                  ))}
              </datalist>
              {node !== undefined && (
                <span className="muted small">
                  {node.name}
                  {lifeRange(node.minLifeYears, node.maxLifeYears) !== undefined && ` · ${lifeRange(node.minLifeYears, node.maxLifeYears)}`}
                </span>
              )}
              {errors.classification !== undefined && (
                <span className="field-error" role="alert">
                  {t(errors.classification)}
                </span>
              )}
            </label>
          )}
        </div>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.grp.accountsTitle')}</legend>
        <div className="cols3">
          {text('fa.grp.assetAccount', 'assetAccountCode')}
          {depreciable(g.nature) && text('fa.grp.depreciationAccount', 'depreciationAccountCode')}
          {depreciable(g.nature) && text('fa.grp.expenseAccount', 'depreciationExpenseAccountCode')}
          {g.nature !== 5 && text('fa.grp.impairmentAccount', 'impairmentAccountCode')}
          {g.nature !== 5 && text('fa.grp.reserveAccount', 'revaluationReserveAccountCode')}
        </div>
        <p className="muted small">{t('fa.grp.accountsHelp')}</p>
      </fieldset>
      {hasBooks(g.nature) && (
        <fieldset disabled={!canSave}>
          <legend>{t('fa.grp.books')}</legend>
          <BooksGrid
            books={g.books}
            bookCodes={bookCodes}
            profiles={profiles.data ?? []}
            node={g.nature === 1 ? node : undefined}
            onChange={(books) => set({ books })}
          />
          {errors.books !== undefined && (
            <p className="field-error" role="alert">
              {t(errors.books)}
            </p>
          )}
        </fieldset>
      )}
      <fieldset disabled={!canSave}>
        <legend>{t('fa.grp.fiscal')}</legend>
        <div className="cols3">
          {numberField('fa.grp.nonDeductible', 'nonDeductible', '%')}
          {numberField('fa.grp.cap', 'cap', t('fa.ron'))}
          {numberField('fa.grp.minCapitalization', 'minCapitalization', t('fa.ron'))}
        </div>
        {check('fa.grp.revaluationAffectsTax', 'revaluationAffectsTax')}
        {check('fa.grp.allowBelowThreshold', 'allowBelowThreshold')}
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.grp.records')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.grp.componentPolicy')}
            <select className="cell-input" value={g.componentPolicy} onChange={(e) => set({ componentPolicy: Number(e.target.value) })}>
              {[0, 1, 2].map((v) => (
                <option key={v} value={v}>
                  {t(`fa.component.${v}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.grp.label')}
            <select
              className="cell-input"
              value={g.labelFormatId ?? ''}
              onChange={(e) => set({ labelFormatId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('fa.grp.fromSettings')}</option>
              {(nomenclatures.data?.labelFormats ?? [])
                .filter((l) => l.isActive || l.id === g.labelFormatId)
                .map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.code} · {l.name}
                  </option>
                ))}
            </select>
          </label>
          <label className="stacked">
            {t('fa.grp.series')}
            <select
              className="cell-input"
              value={g.inventoryNumberSeriesId ?? ''}
              onChange={(e) => set({ inventoryNumberSeriesId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">{t('fa.grp.defaultSeries')}</option>
              {(nomenclatures.data?.inventoryNumberSeries ?? [])
                .filter((s) => s.kind === 1 && (s.isActive || s.id === g.inventoryNumberSeriesId))
                .map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.prefix}
                  </option>
                ))}
            </select>
          </label>
        </div>
        {check('fa.grp.trackSerial', 'trackSerialNumber')}
        {check('fa.grp.requireResponsible', 'requireResponsible')}
        {check('fa.grp.requireLocation', 'requireLocation')}
        {check('common.active', 'isActive')}
      </fieldset>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || saving} onClick={() => setDraft(baseline)}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || invalid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
    </>
  );
}

/** Durata propusa din clasa (M1 3.6), in luni, calculata de server: TAX = maximul intervalului, celelalte = media. */
export function proposedLife(book: string, node: ClassificationNode | undefined): number | undefined {
  return (book === 'TAX' ? node?.proposedTaxLifeMonths : node?.proposedLifeMonths) ?? undefined;
}

function BooksGrid({
  books,
  bookCodes,
  profiles,
  node,
  onChange,
}: {
  readonly books: readonly AssetGroupBook[];
  readonly bookCodes: readonly string[];
  readonly profiles: readonly DepreciationProfile[];
  readonly node: ClassificationNode | undefined;
  readonly onChange: (books: AssetGroupBook[]) => void;
}) {
  const update = (code: string, patch: Partial<AssetGroupBook> | null) => {
    const rest = books.filter((b) => b.bookCode !== code);
    const current = books.find((b) => b.bookCode === code);
    if (patch === null) {
      onChange(rest);
      return;
    }
    const firstProfile = profiles.find((p) => p.isActive && (p.allowedBooks & (BOOK_BITS[code] ?? 0)) !== 0);
    const base: AssetGroupBook = current ?? {
      bookCode: code,
      depreciationProfileId: firstProfile?.id ?? 0,
      defaultLifeMonths: proposedLife(code, node) ?? null,
      startConvention: null,
      allowedProfileIds: [],
    };
    onChange([...rest, { ...base, ...patch }].sort((a, b) => bookCodes.indexOf(a.bookCode) - bookCodes.indexOf(b.bookCode)));
  };

  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.grp.book')}</th>
          <th scope="col">{t('fa.grp.profile')}</th>
          <th scope="col" className="num">
            {t('fa.grp.life')}
          </th>
          <th scope="col">{t('fa.prof.start')}</th>
          <th scope="col">{t('fa.grp.allowedProfiles')}</th>
        </tr>
      </thead>
      <tbody>
        {bookCodes.map((code) => {
          const book = books.find((b) => b.bookCode === code);
          const fit = profiles.filter((p) => (p.isActive || p.id === book?.depreciationProfileId) && (p.allowedBooks & (BOOK_BITS[code] ?? 0)) !== 0);
          const proposed = proposedLife(code, node);
          return (
            <tr key={code}>
              <td>
                <label className="check inline">
                  <input type="checkbox" checked={book !== undefined} onChange={(e) => update(code, e.target.checked ? {} : null)} />
                  {t(`fa.book.${code}` as TextKey)}
                </label>
              </td>
              {book === undefined ? (
                <td colSpan={4} className="muted">
                  {t('fa.grp.bookOff')}
                </td>
              ) : (
                <>
                  <td>
                    <select
                      className="cell-input"
                      value={book.depreciationProfileId}
                      aria-label={t('fa.grp.profile')}
                      onChange={(e) => update(code, { depreciationProfileId: Number(e.target.value) })}
                    >
                      {fit.map((p) => (
                        <option key={p.id} value={p.id ?? 0}>
                          {p.code} · {t(`fa.method.${p.method}` as TextKey)}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td className="num">
                    <input
                      className="cell-input num"
                      inputMode="numeric"
                      value={book.defaultLifeMonths ?? ''}
                      aria-label={t('fa.grp.life')}
                      onChange={(e) => update(code, { defaultLifeMonths: /^\d{1,4}$/.test(e.target.value) ? Number(e.target.value) : null })}
                    />
                    {proposed !== undefined && <span className="muted small block">{t('fa.grp.proposed', { n: proposed })}</span>}
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={book.startConvention ?? ''}
                      aria-label={t('fa.prof.start')}
                      onChange={(e) => update(code, { startConvention: e.target.value === '' ? null : Number(e.target.value) })}
                    >
                      <option value="">{t('fa.grp.fromProfile')}</option>
                      {[1, 2, 3].map((v) => (
                        <option key={v} value={v}>
                          {t(`fa.start.${v}` as TextKey)}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <div className="check-grid">
                      {fit
                        .filter((p) => p.id !== book.depreciationProfileId)
                        .map((p) => (
                          <label key={p.id} className="check inline small">
                            <input
                              type="checkbox"
                              checked={book.allowedProfileIds.includes(p.id ?? 0)}
                              onChange={(e) =>
                                update(code, {
                                  allowedProfileIds: e.target.checked
                                    ? [...book.allowedProfileIds, p.id ?? 0]
                                    : book.allowedProfileIds.filter((i) => i !== p.id),
                                })
                              }
                            />
                            {p.code}
                          </label>
                        ))}
                    </div>
                  </td>
                </>
              )}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
