import { useState } from 'react';
import { errorMessage } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t } from '../i18n';
import { shortDay } from '../rates/ratesModel';
import { DimensionCombinations, DimensionTypeForm, TYPE_FORM } from './DimensionSettings';
import { dimensionKeys, dimensionsApi, parentOptions, useDimensions, type DimensionPage, type DimensionValue } from './dimensionsApi';
import { DateInput } from '../components/DateInput';

/** Raza garzii fisei unei valori: alta valoare sau alt tip intreaba numai de ea, nu si de formularul de tip de alaturi (UI-18). */
const VALUE_FORM = 'card:value';

/**
 * Configurare › Dimensiuni (02.01, 3.5; macheta 07k): tipurile fixe in stanga, valorile tipului ales (cautare, firma, inactive) si
 * fisa valorii (cod, denumire, firma, parinte, responsabil, valabilitate). Dezactivarea inlocuieste stergerea.
 */
export function DimensionsTab({ user }: { readonly user: CurrentUser }) {
  const [type, setType] = useState('COST_CENTER');
  const [companyId, setCompanyId] = useState<number | undefined>();
  const [search, setSearch] = useState('');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  const query = useDimensions({ type, companyId, search, includeInactive });
  const data = query.data;
  // La un filtru citit fara succes lista ramane fara date; formularele incepute stau pe ecran, cu alegerile deja citite (UI-18).
  const [page, setPage] = useState(data);
  if (data !== undefined && data !== page) {
    setPage(data);
  }
  // Valoarea deschisa ramane deschisa si cand filtrul listei n-o mai cuprinde.
  const listed = typeof selected === 'number' ? data?.values.find((v) => v.id === selected) : undefined;
  const [opened, setOpened] = useState<DimensionValue | undefined>();
  if (listed !== undefined && listed !== opened) {
    setOpened(listed);
  }
  const current = listed ?? (opened?.id === selected ? opened : undefined);
  const typeName = page?.types.find((x) => x.code === type)?.name ?? '';
  const [typeForm, setTypeForm] = useState<string | undefined>();
  const editedType = typeForm === 'new' ? undefined : page?.types.find((x) => x.code === typeForm);
  const select = (next: number | 'new') => {
    if (next !== selected) {
      unsavedChanges.whenDiscarded(() => setSelected(next), VALUE_FORM);
    }
  };
  const openType = (code: string) => {
    if (code !== type) {
      unsavedChanges.whenDiscarded(() => {
        setType(code);
        setSelected(undefined);
      }, VALUE_FORM);
    }
  };
  /** Cat se incarca valorile altui tip, lista le arata inca pe cele dinainte. */
  const openValue = (v: DimensionValue) => {
    if (v.dimensionType === type) {
      select(v.id);
    }
  };
  const openTypeForm = (next: string) => {
    if (next !== typeForm) {
      unsavedChanges.whenDiscarded(() => setTypeForm(next), TYPE_FORM);
    }
  };

  return (
    <div className="dimensions-layout">
      <section className="card dimension-types" aria-label={t('dim.types')}>
        <div className="card-head">
          <span className="eyebrow">{t('dim.types')}</span>
          <button type="button" className="btn ghost small" onClick={() => openTypeForm('new')}>
            {t('dimType.add')}
          </button>
        </div>
        <ul>
          {(page?.types ?? []).map((x) => (
            <li key={x.code}>
              <button
                type="button"
                className={x.code === type ? 'current' : ''}
                aria-current={x.code === type ? 'true' : undefined}
                onClick={() => openType(x.code)}
              >
                <span>
                  {x.name}
                  {x.isActive ? '' : ` · ${t('dim.inactiveOne')}`}
                </span>
                <span className="muted small">{x.valueCount}</span>
              </button>
            </li>
          ))}
        </ul>
        {typeForm === undefined && page?.types.some((x) => x.code === type) === true && (
          <button type="button" className="btn ghost small" onClick={() => openTypeForm(type)}>
            {t('dimType.editCurrent')}
          </button>
        )}
        {typeForm !== undefined && (typeForm === 'new' || editedType !== undefined) && (
          <DimensionTypeForm
            key={typeForm}
            type={editedType}
            onDone={(code) => {
              setTypeForm(undefined);
              if (code !== undefined) {
                openType(code);
              }
            }}
          />
        )}
        <p className="muted small">{t('dim.typesHint')}</p>
      </section>

      <section className="card dimension-values" aria-labelledby="dim-values-title">
        <div className="card-head">
          <h2 id="dim-values-title">{typeName}</h2>
          <button type="button" className="btn primary" onClick={() => select('new')}>
            {t('dim.new')}
          </button>
        </div>
        <div className="role-filter">
          <input
            className="search"
            type="search"
            placeholder={t('dim.search')}
            aria-label={t('dim.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <select
            className={companyId === undefined ? 'chip' : 'chip on'}
            aria-label={t('dim.company')}
            value={companyId ?? ''}
            onChange={(e) => setCompanyId(e.target.value === '' ? undefined : Number(e.target.value))}
          >
            <option value="">{t('dim.allCompanies')}</option>
            {(page?.companies ?? []).map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
          <button type="button" className={includeInactive ? 'chip on' : 'chip'} aria-pressed={includeInactive} onClick={() => setIncludeInactive((v) => !v)}>
            {t('dim.inactive')}
          </button>
        </div>
        {query.isError && data === undefined && <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />}
        <div className="matrix-scroll">
          <table className="simple dim-table">
            <thead>
              <tr>
                <th scope="col">{t('field.code')}</th>
                <th scope="col">{t('field.name')}</th>
                <th scope="col">{t('dim.company')}</th>
                <th scope="col">{t('dim.parent')}</th>
                <th scope="col">{t('dim.state')}</th>
              </tr>
            </thead>
            <tbody>
              {data !== undefined && data.values.length === 0 && (
                <tr>
                  <td colSpan={5} className="muted">
                    {t('dim.empty')}
                  </td>
                </tr>
              )}
              {(data?.values ?? []).map((v) => (
                <tr key={v.id} className={v.id === selected ? 'current' : ''} onClick={() => openValue(v)}>
                  <td>
                    <button
                      type="button"
                      className="row-link"
                      aria-current={v.id === selected ? 'true' : undefined}
                      onClick={(e) => {
                        e.stopPropagation();
                        openValue(v);
                      }}
                    >
                      {v.code}
                    </button>
                  </td>
                  <td>{v.name}</td>
                  <td>{v.companyName}</td>
                  <td className="muted">{v.parentCode ?? '—'}</td>
                  <td>
                    <span className={v.isActive ? 'pill ok' : 'pill off'}>{v.isActive ? t('common.active') : t('dim.inactiveOne')}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="muted small">{t('dim.count', { count: data?.values.length ?? 0 })}</p>
      </section>

      <section className="card dimension-detail">
        {page !== undefined && (selected === 'new' || current !== undefined) ? (
          <DimensionForm
            key={selected === 'new' ? `new-${type}` : current?.id}
            page={page}
            type={type}
            value={selected === 'new' ? undefined : current}
            defaultCompany={companyId ?? (user.companyId > 0 ? user.companyId : page.companies[0]?.id)}
            onDone={(id) => {
              // Dupa salvarea proprie hotaraste lista recitita: o valoare iesita din filtru (dezactivata) se inchide.
              setOpened(undefined);
              setSelected(id);
            }}
          />
        ) : (
          <p className="muted empty-detail">{t('dim.select')}</p>
        )}
      </section>
      {page !== undefined && user.companyId > 0 && <DimensionCombinations page={page} companyId={user.companyId} />}
    </div>
  );
}

/** Valorile formularului; cele goale raman text sau null pana la trimitere. */
const draftOf = (value: DimensionValue | undefined, defaultCompany: number | undefined) => ({
  companyId: value?.companyId ?? defaultCompany ?? 0,
  code: value?.code ?? '',
  name: value?.name ?? '',
  parentId: value?.parentId ?? null,
  responsible: value?.responsibleUserId ?? null,
  validFrom: value?.validFrom ?? '',
  validTo: value?.validTo ?? '',
  isActive: value?.isActive ?? true,
});

function DimensionForm({
  page,
  type,
  value,
  defaultCompany,
  onDone,
}: {
  readonly page: DimensionPage;
  readonly type: string;
  readonly value: DimensionValue | undefined;
  readonly defaultCompany: number | undefined;
  readonly onDone: (id: number | undefined) => void;
}) {
  // O valoare noua porneste de la firma aleasa la deschidere: filtrul schimbat dupa aceea nu o muta la alta firma.
  const [blank] = useState(() => draftOf(undefined, defaultCompany));
  const { draft, isDirty, set, version, saved, reset } = useMergedDraft(
    value === undefined ? blank : draftOf(value, undefined),
    value?.rowVersion ?? null,
    VALUE_FORM,
  );
  const { companyId, code, name, parentId, responsible, validFrom, validTo, isActive } = draft;
  const { busy, error, setError, run } = useServerAction(dimensionKeys.all);
  // Parintii vin din toate valorile active ale tipului, nu din lista filtrata de alaturi, care se poate schimba cat formularul e deschis.
  const siblings = useDimensions({ type: value?.dimensionType ?? type, companyId, search: '', includeInactive: false });

  const save = async (active: boolean) => {
    const sent = { ...draft, isActive: active };
    const answers: number[] = [];
    await run(
      () =>
        dimensionsApi.save({
          id: value?.id ?? null,
          companyId,
          dimensionType: value?.dimensionType ?? type,
          code: code.trim(),
          name: name.trim(),
          parentId,
          responsibleUserId: responsible,
          validFrom: validFrom === '' ? null : validFrom,
          validTo: validTo === '' ? null : validTo,
          isActive: active,
          rowVersion: version,
        }),
      active ? 'common.saved' : 'dim.deactivated',
      (answer) => {
        set({ isActive: active });
        saved(sent, answer.rowVersion);
        answers.push(answer.id);
      },
    );
    answers.forEach(onDone);
  };

  return (
    <div className="role-editor">
      <div className="role-editor-head">
        <h2>{value?.code ?? t('dim.newTitle')}</h2>
        {value !== undefined && <span className={isActive ? 'pill ok' : 'pill off'}>{isActive ? t('common.active') : t('dim.inactiveOne')}</span>}
      </div>
      <ErrorBanner message={error} />
      <label className="field">
        <span className="label">{t('field.code')}</span>
        <input className="cell-input" value={code} maxLength={30} onChange={(e) => set({ code: e.target.value.toUpperCase() })} />
      </label>
      <label className="field">
        <span className="label">{t('field.name')}</span>
        <input className="cell-input" value={name} maxLength={200} onChange={(e) => set({ name: e.target.value })} />
      </label>
      <label className="field">
        <span className="label">{t('dim.company')}</span>
        <select
          className="cell-input"
          value={companyId}
          disabled={value !== undefined}
          title={value === undefined ? undefined : t('dim.companyLocked')}
          onChange={(e) => set({ companyId: Number(e.target.value), parentId: null })}
        >
          {value !== undefined && !page.companies.some((c) => c.id === value.companyId) && <option value={value.companyId}>{value.companyName}</option>}
          {page.companies.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="label">{t('dim.parentLong')}</span>
        <select className="cell-input" value={parentId ?? ''} onChange={(e) => set({ parentId: e.target.value === '' ? null : Number(e.target.value) })}>
          <option value="">{t('dim.noParent')}</option>
          {parentOptions(siblings.data?.values ?? page.values, companyId, value?.id).map((v) => (
            <option key={v.id} value={v.id}>
              {v.code} · {v.name}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="label">{t('dim.responsible')}</span>
        <select className="cell-input" value={responsible ?? ''} onChange={(e) => set({ responsible: e.target.value === '' ? null : Number(e.target.value) })}>
          <option value="">{t('dim.noResponsible')}</option>
          {page.users.map((u) => (
            <option key={u.id} value={u.id}>
              {u.displayName}
            </option>
          ))}
        </select>
      </label>
      <div className="grid g2">
        <label className="field">
          <span className="label">{t('dim.validFrom')}</span>
          <DateInput value={validFrom} onChange={(day) => set({ validFrom: day })} />
        </label>
        <label className="field">
          <span className="label">{t('dim.validTo')}</span>
          <DateInput value={validTo} onChange={(day) => set({ validTo: day })} />
        </label>
      </div>
      {value?.validFrom != null && (
        <p className="muted small">
          {t('dim.validity', { from: shortDay(value.validFrom), to: value.validTo == null ? t('dim.noEnd') : shortDay(value.validTo) })}
        </p>
      )}
      <p className="banner dashed small">{t('dim.hint')}</p>
      <div className="form-footer">
        <span className="muted small">{value !== undefined && value.activeChildren > 0 ? t('dim.children', { count: value.activeChildren }) : ''}</span>
        <div className="actions">
          {isDirty && (
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() => {
                reset();
                setError(undefined);
              }}
            >
              {t('common.cancel')}
            </button>
          )}
          {value !== undefined && (
            <button type="button" className="btn ghost" disabled={busy} onClick={() => void save(!isActive)}>
              {isActive ? t('dim.deactivate') : t('dim.activate')}
            </button>
          )}
          <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={() => void save(isActive)}>
            {t('common.save')}
          </button>
        </div>
      </div>
    </div>
  );
}
