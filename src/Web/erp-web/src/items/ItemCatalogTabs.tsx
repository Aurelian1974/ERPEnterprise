import { useMemo, useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { errorMessage, withShownRows } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useDebounced } from '../components/useDebounced';
import { useDraftGuard } from '../components/useDraftGuard';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import { useOpenRow } from '../components/recordForms';
import {
  catalogApi,
  catalogKeys,
  cleanTranslations,
  LANGUAGES,
  searchPartnersByRole,
  useItemReferences,
  useItemTranslations,
  type ItemReference,
  type ItemTranslation,
} from './catalogApi';
import type { ItemDetail, ItemLookups } from './itemApi';
import { itemKeys } from './itemApi';
import { effectiveLines } from './ItemForm';

const REFERENCE_FORM = 'card:reference';

/**
 * Tab-ul „Coduri la parteneri” al articolului (02.01, 3.6 punctul 11): codul, denumirea si UM la fiecare client sau furnizor.
 * Receptiile si facturile primite gasesc articolul dupa codul furnizorului; facturile emise pot tipari codul clientului.
 */
export function ItemReferencesTab({
  item,
  lookups,
  canManage,
  active,
}: {
  readonly item: ItemDetail;
  readonly lookups: ItemLookups;
  readonly canManage: boolean;
  readonly active: boolean;
}) {
  const query = useItemReferences(item.id, active);
  const { selected, row, open, close } = useOpenRow<ItemReference>(REFERENCE_FORM);
  const units = new Map(lookups.units.map((u) => [u.id, u.code]));
  const set = lookups.uomSets.find((s) => s.id === item.uomSetId);
  const uoms = effectiveLines(set?.lines ?? [], item.uoms).map((l) => ({ id: l.uomId, code: units.get(l.uomId) ?? '' }));

  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return (
    <div className="tab-body">
      <div className="toolbar">
        {canManage && (
          <button type="button" className="btn ghost" onClick={() => open('new')}>
            {t('itemRef.add')}
          </button>
        )}
      </div>
      {query.data.length === 0 ? (
        <p className="muted">{t('itemRef.empty')}</p>
      ) : (
        <table className="simple dim-table">
          <thead>
            <tr>
              <th scope="col">{t('itemRef.type')}</th>
              <th scope="col">{t('itemRef.partner')}</th>
              <th scope="col">{t('itemRef.code')}</th>
              <th scope="col">{t('itemRef.description')}</th>
              <th scope="col">{t('itemRef.uom')}</th>
              <th scope="col">{t('dim.state')}</th>
            </tr>
          </thead>
          <tbody>
            {query.data.map((r) => (
              <tr key={r.id} className={row?.id === r.id ? 'current' : ''} onClick={() => canManage && open(r)}>
                <td>{t(`itemRef.type.${r.referenceType as 1 | 2}`)}</td>
                <td>
                  {r.partnerName} <span className="muted small">{r.partnerCode}</span>
                </td>
                <td className="strong">{r.code}</td>
                <td>{r.description ?? '—'}</td>
                <td>{r.uomId == null ? t('item.barcode.baseUom') : (units.get(r.uomId) ?? '')}</td>
                <td>
                  <span className={r.isActive ? 'pill ok' : 'pill off'}>{r.isActive ? t('common.active') : t('dim.inactiveOne')}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {selected !== undefined && (
        <ReferenceForm key={row === undefined ? 'new' : `${row.id}-${row.rowVersion}`} itemId={item.id} reference={row} uoms={uoms} onDone={close} />
      )}
    </div>
  );
}

interface PartnerChoice {
  readonly id: number;
  readonly name: string;
  readonly code: string;
}

function ReferenceForm({
  itemId,
  reference,
  uoms,
  onDone,
}: {
  readonly itemId: number;
  readonly reference: ItemReference | undefined;
  readonly uoms: readonly { id: number; code: string }[];
  readonly onDone: () => void;
}) {
  const { busy, error, run } = useServerAction(catalogKeys.references(itemId), itemKeys.history(itemId));
  const [type, setType] = useState<1 | 2>((reference?.referenceType ?? 2) as 1 | 2);
  const [partnerId, setPartnerId] = useState<number | null>(reference?.partnerId ?? null);
  const [search, setSearch] = useState('');
  // Partenerul ales se tine minte cu nume si cod, ca sa ramana in lista si cand cautarea nu-l mai aduce.
  const [chosen, setChosen] = useState<PartnerChoice | undefined>(
    reference === undefined ? undefined : { id: reference.partnerId, name: reference.partnerName, code: reference.partnerCode },
  );
  const [code, setCode] = useState(reference?.code ?? '');
  const [description, setDescription] = useState(reference?.description ?? '');
  const [uomId, setUomId] = useState<number | null>(reference?.uomId ?? null);
  const [isActive, setIsActive] = useState(reference?.isActive ?? true);
  const guard = useDraftGuard([type, partnerId, code, description, uomId, isActive], REFERENCE_FORM);

  // Partenerii cu rolul ales care incep cu textul cautat (UI-03a); cel deja ales ramane in lista.
  const text = useDebounced(search).trim();
  const lookup = useQuery({
    queryKey: catalogKeys.partnersByRole(type, text),
    queryFn: () => searchPartnersByRole(text, type),
    placeholderData: keepPreviousData,
    retry: false,
  });
  const found = lookup.data;
  const partners = useMemo<PartnerChoice[]>(() => {
    const list = (found ?? []).map((p) => ({ id: p.id, name: p.name, code: p.code }));
    const kept = partnerId === null || chosen?.id !== partnerId ? undefined : chosen;
    return kept === undefined || list.some((p) => p.id === kept.id) ? list : [kept, ...list];
  }, [found, chosen, partnerId]);
  const choosePartner = (id: number | null) => {
    setPartnerId(id);
    setChosen(id === null ? undefined : partners.find((p) => p.id === id));
  };

  const save = () =>
    run(
      () =>
        catalogApi.saveReference(itemId, {
          id: reference?.id ?? null,
          itemId,
          partnerId: partnerId ?? 0,
          referenceType: type,
          code: code.trim(),
          description: description.trim() === '' ? null : description.trim(),
          uomId,
          isActive,
          rowVersion: reference?.rowVersion ?? null,
        }),
      'common.saved',
      () => {
        guard.markClean();
        onDone();
      },
    );

  return (
    <form
      className="subform"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
      aria-label={t('itemRef.edit')}
    >
      <ErrorBanner message={error} />
      {lookup.isLoadingError && <LoadError message={errorMessage(lookup.error)} onRetry={() => void lookup.refetch()} />}
      <div className="grid g3">
        <label className="field">
          <span className="label">{t('itemRef.type')}</span>
          <select
            className="cell-input"
            value={type}
            onChange={(e) => {
              setType(Number(e.target.value) as 1 | 2);
              setPartnerId(null);
            }}
          >
            <option value={2}>{t('itemRef.type.2')}</option>
            <option value={1}>{t('itemRef.type.1')}</option>
          </select>
        </label>
        <label className="field">
          <span className="label">{t('itemRef.findPartner')}</span>
          <input className="cell-input" type="search" value={search} placeholder={t('itemRef.findPartnerHint')} onChange={(e) => setSearch(e.target.value)} />
        </label>
        <label className="field">
          <span className="label">{t('itemRef.partner')} *</span>
          <select className="cell-input" value={partnerId ?? ''} onChange={(e) => choosePartner(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('itemRef.choosePartner')}</option>
            {partners.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name} · {p.code}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span className="label">{t('itemRef.code')} *</span>
          <input className="cell-input" value={code} maxLength={50} onChange={(e) => setCode(e.target.value)} />
        </label>
        <label className="field span2">
          <span className="label">{t('itemRef.description')}</span>
          <input className="cell-input" value={description} maxLength={250} onChange={(e) => setDescription(e.target.value)} />
        </label>
        <label className="field">
          <span className="label">{t('itemRef.uom')}</span>
          <select className="cell-input" value={uomId ?? ''} onChange={(e) => setUomId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">{t('item.barcode.baseUom')}</option>
            {uoms.map((u) => (
              <option key={u.id} value={u.id}>
                {u.code}
              </option>
            ))}
          </select>
        </label>
        <label className="check">
          <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
          {t('field.isActive')}
        </label>
      </div>
      <div className="form-footer">
        <span className="muted small">{t('itemRef.hint')}</span>
        <div className="actions">
          <button type="button" className="btn ghost" onClick={onDone}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="btn primary" disabled={busy || partnerId === null || code.trim() === ''}>
            {t('common.save')}
          </button>
        </div>
      </div>
    </form>
  );
}

/** Tab-ul „Traduceri” (3.6 punctul 12): denumirea articolului in alte limbi, folosita dupa limba documentelor partenerului. */
export function ItemTranslationsTab({
  itemId,
  itemName,
  canManage,
  active,
}: {
  readonly itemId: number;
  readonly itemName: string;
  readonly canManage: boolean;
  readonly active: boolean;
}) {
  const query = useItemTranslations(itemId, active);
  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <TranslationsForm key={itemId} itemId={itemId} itemName={itemName} initial={query.data} readAt={query.dataUpdatedAt} canManage={canManage} />;
}

/** Traducerile pe limba; o limba fara valoare e scoasa din lista. */
type Translations = Readonly<Record<string, string | undefined>>;
const byLanguage = (list: readonly ItemTranslation[]): Translations => Object.fromEntries(list.map((r) => [r.languageCode, r.name]));

function TranslationsForm({
  itemId,
  itemName,
  initial,
  readAt,
  canManage,
}: {
  readonly itemId: number;
  readonly itemName: string;
  readonly initial: readonly ItemTranslation[];
  readonly readAt: number;
  readonly canManage: boolean;
}) {
  const { busy, error, setError, run } = useServerAction(catalogKeys.translations(itemId), itemKeys.history(itemId));
  // Fiecare limba e un camp: traducerea adaugata intre timp de altcineva intra in lista, altfel salvarea (lista intreaga) ar sterge-o.
  const form = useMergedDraft(byLanguage(initial), null, undefined, canManage, readAt);
  useConflictError(form.isChanged, setError);
  const { draft, isDirty: dirty, set } = form;
  const rows: readonly ItemTranslation[] = Object.entries(draft).flatMap(([languageCode, name]) => (name === undefined ? [] : [{ languageCode, name }]));
  const free = LANGUAGES.filter((l) => !rows.some((r) => r.languageCode === l));

  const save = () => {
    const list = cleanTranslations(rows);
    if (list === 'duplicate') {
      setError(t('itemTr.duplicate'));
      return;
    }
    if (form.isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () => withShownRows(catalogApi.saveTranslations(itemId, list), list, (r) => t(`lang.${r.languageCode}` as TextKey)),
      'common.saved',
      () => {
        // Randurile goale nu s-au trimis: ies si din formular, ca numele curatat sa fie punctul de pornire al modificarilor urmatoare.
        const sent: Translations = { ...Object.fromEntries(rows.map((r) => [r.languageCode, undefined])), ...byLanguage(list) };
        set(sent);
        form.saved(sent);
      },
    );
  };

  return (
    <div className="tab-body">
      <ErrorBanner message={error} />
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('itemTr.language')}</th>
            <th scope="col">{t('itemTr.name')}</th>
            <th scope="col" aria-label={t('itemTr.remove')} />
          </tr>
        </thead>
        <tbody>
          <tr className="muted">
            <td>{t('lang.ro')}</td>
            <td>{itemName}</td>
            <td />
          </tr>
          {rows.map((r) => (
            <tr key={r.languageCode}>
              <td>{t(`lang.${r.languageCode}` as TextKey)}</td>
              <td>
                <input
                  className="cell-input"
                  value={r.name}
                  maxLength={250}
                  disabled={!canManage}
                  aria-label={t('itemTr.name')}
                  onChange={(e) => set({ [r.languageCode]: e.target.value })}
                />
              </td>
              <td>
                {canManage && (
                  <button type="button" className="btn ghost small" onClick={() => set({ [r.languageCode]: undefined })}>
                    {t('itemTr.remove')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {canManage && (
        <div className="form-footer">
          <select
            className="chip"
            aria-label={t('itemTr.add')}
            value=""
            disabled={free.length === 0}
            onChange={(e) => e.target.value !== '' && set({ [e.target.value]: '' })}
          >
            <option value="">{t('itemTr.add')}</option>
            {free.map((l) => (
              <option key={l} value={l}>
                {t(`lang.${l}` as TextKey)}
              </option>
            ))}
          </select>
          <button type="button" className="btn primary" disabled={busy || !dirty} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
      <p className="banner dashed small">{t('itemTr.hint')}</p>
    </div>
  );
}
