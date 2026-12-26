import { useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, Check } from 'lucide-react';
import { useFieldArray, useForm, useWatch, type Resolver } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { useCurrentUser } from '../api/session';
import { LoadError } from '../components/LoadError';
import { ErrorBanner, NumberField, SelectField, SwitchField, TextField, type Option } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { openRecord } from '../components/openRecord';
import { useExclusive } from '../components/useExclusive';
import { applyServerErrors, required } from '../components/forms';
import { t, type TextKey } from '../i18n';
import { partnerKeys, usePartnerLookups } from '../partners/partnerApi';
import { useMergedForm } from '../components/recordForms';

type Definition = components['schemas']['PropertyDefinitionAdminDto'];

type Entity = 'Partner' | 'Item' | 'Asset';

/** Entitatile cu proprietati: partenerii si articolele; fisele de mijloace fixe (datele tehnice, M2.7e) doar cu modulul licentiat. */
export const propertyEntities = (modules: readonly string[]): Entity[] =>
  modules.includes('FixedAssets') ? ['Partner', 'Item', 'Asset'] : ['Partner', 'Item'];
const definitionsKey = (entity: Entity) => ['core', 'property-definitions', entity] as const;

/** Tipurile care pot fi filtru in lista de parteneri (o optiune sau da/nu, ca pe server). */
export const filterableTypes: readonly number[] = [4, 5, 6];
export const listTypes: readonly number[] = [5, 6];

const optionSchema = z.object({
  id: z.number().nullable(),
  code: z
    .string()
    .trim()
    .regex(/^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$/, t('property.option.required')),
  label: required.max(100, t('validation.maxLength', { max: 100 })),
  isActive: z.boolean(),
});

const schema = z
  .object({
    code: required.regex(/^[A-Za-z][A-Za-z0-9_]{0,29}$/, t('property.codeInvalid')),
    name: required.max(100, t('validation.maxLength', { max: 100 })),
    dataType: z.number().int().min(1).max(7),
    appliesTo: z.number().int().min(1).max(3),
    section: required.max(50, t('validation.maxLength', { max: 50 })),
    sortOrder: z.number().int().min(0).max(9999),
    isRequired: z.boolean(),
    isFilterable: z.boolean(),
    companyId: z.number().nullable(),
    isActive: z.boolean(),
    options: z.array(optionSchema),
  })
  .superRefine((v, ctx) => {
    if (listTypes.includes(v.dataType) && !v.options.some((o) => o.isActive)) {
      ctx.addIssue({ code: 'custom', path: ['options'], message: t('property.listNeedsOption') });
    }
  });
type Values = z.infer<typeof schema>;

const typeKey = (type: number) => `property.type.${type}` as TextKey;
const appliesKey = (applies: number) => `property.applies.${applies}` as TextKey;

/**
 * Configurare › Proprietati (macheta 07l; 02.01, 3.2): definitiile campurilor suplimentare ale partenerilor, grupate pe sectiuni,
 * cu optiunile listelor; tab-ul Articole pentru proprietatile articolelor (aceleasi tipuri, se aplica tuturor articolelor).
 */
export function PropertiesTab() {
  const [entity, setEntity] = useState<Entity>('Partner');
  const entities = propertyEntities(useCurrentUser().data?.modules ?? []);
  const all = useQueries({
    queries: entities.map((key) => ({
      queryKey: definitionsKey(key),
      queryFn: async ({ signal }: { signal: AbortSignal }) =>
        unwrap(await api.GET('/api/core/property-definitions', { params: { query: { entityType: key } }, signal })),
    })),
  });
  const definitions = useQuery({
    queryKey: definitionsKey(entity),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/property-definitions', { params: { query: { entityType: entity } }, signal })),
  });
  const lookups = usePartnerLookups();
  const [selected, setSelected] = useState<number | 'new' | undefined>();
  const open = (next: number | 'new') =>
    openRecord(selected === undefined ? undefined : { id: selected === 'new' ? null : selected }, { id: next === 'new' ? null : next }, () =>
      setSelected(next),
    );
  // Fisa ramane pe ecran dupa salvare, cu datele recitite; una noua, inca nerecitita, se deschide cand soseste.
  const opened = definitions.data?.find((d) => d.id === selected);
  const [search, setSearch] = useState('');
  const [showInactive, setShowInactive] = useState(false);
  const companies = useMemo(() => new Map((lookups.data?.companies ?? []).map((c) => [c.id, c.name])), [lookups.data]);

  const visible = (definitions.data ?? []).filter(
    (d) =>
      (showInactive || d.isActive) &&
      (search.trim() === '' || `${d.code} ${d.name}`.toLocaleLowerCase('ro-RO').includes(search.trim().toLocaleLowerCase('ro-RO'))),
  );
  const sections = [...new Set(visible.map((d) => d.section))];

  return (
    <div className="split series">
      <section className="card" aria-labelledby="properties-title">
        <div className="card-head">
          <div className={entities.length === 3 ? 'segmented three' : 'segmented two'} role="tablist" aria-label={t('property.title')}>
            {entities.map((key, index) => (
              <button
                key={key}
                type="button"
                role="tab"
                aria-selected={entity === key}
                className={entity === key ? 'on' : ''}
                onClick={() => {
                  if (key !== entity) {
                    unsavedChanges.whenDiscarded(() => {
                      setEntity(key);
                      setSelected(undefined);
                    }, 'form');
                  }
                }}
              >
                {t(`property.entity.${key}`, { count: all[index]?.data?.length ?? 0 })}
              </button>
            ))}
          </div>
          <div className="chips-row">
            <input
              className="search"
              type="search"
              placeholder={t('property.search')}
              aria-label={t('property.search')}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <button type="button" className={showInactive ? 'chip on' : 'chip'} aria-pressed={showInactive} onClick={() => setShowInactive(!showInactive)}>
              {t('property.showInactive')}
            </button>
            <button type="button" className="btn primary" onClick={() => open('new')}>
              {t('property.new')}
            </button>
          </div>
        </div>
        <h2 id="properties-title" className="sr-only">
          {t('property.title')}
        </h2>
        {definitions.isLoadingError ? (
          <LoadError onRetry={() => void definitions.refetch()} />
        ) : visible.length === 0 ? (
          <p className="muted">{definitions.isPending ? t('app.loading') : t('property.empty')}</p>
        ) : (
          <table className="simple properties-table">
            <thead>
              <tr>
                <th scope="col">{t('property.col.code')}</th>
                <th scope="col">{t('property.col.name')}</th>
                <th scope="col">{t('property.col.type')}</th>
                <th scope="col">{t('property.col.appliesTo')}</th>
                <th scope="col">{t('property.col.rule')}</th>
                <th scope="col">{t('property.col.filter')}</th>
                <th scope="col">{t('property.col.scope')}</th>
              </tr>
            </thead>
            {sections.map((section) => (
              <tbody key={section}>
                <tr className="section-row">
                  <th colSpan={7} scope="colgroup">
                    {section}
                  </th>
                </tr>
                {visible
                  .filter((d) => d.section === section)
                  .map((d) => {
                    const current = selected === d.id;
                    return (
                      <tr key={d.id} className={[current ? 'current' : '', d.isActive ? '' : 'inactive'].join(' ').trim()} onClick={() => open(d.id)}>
                        <td className="mono">
                          <button
                            type="button"
                            className="row-link"
                            aria-current={current ? 'true' : undefined}
                            onClick={(e) => {
                              e.stopPropagation();
                              open(d.id);
                            }}
                          >
                            {d.code}
                          </button>
                        </td>
                        <td>{d.name}</td>
                        <td>
                          <span className="tag type">{t(typeKey(d.dataType))}</span>
                        </td>
                        <td>{t(appliesKey(d.appliesTo))}</td>
                        <td>{d.isRequired && <span className="pill warn">{t('property.required')}</span>}</td>
                        <td>{d.isFilterable && <Check size={16} aria-label={t('property.col.filter')} />}</td>
                        <td>{d.companyId == null ? t('property.scope.groupShort') : (companies.get(d.companyId) ?? String(d.companyId))}</td>
                      </tr>
                    );
                  })}
              </tbody>
            ))}
          </table>
        )}
        <p className="muted small">{t('property.footer')}</p>
      </section>
      <section className="card detail-card">
        {selected !== 'new' && opened === undefined ? (
          <p className="muted empty-detail">{t('org.selectNode')}</p>
        ) : (
          <DefinitionForm
            key={`${entity}-${selected}`}
            entity={entity}
            read={opened}
            sections={[...new Set((definitions.data ?? []).map((d) => d.section))]}
            companies={(lookups.data?.companies ?? []).map((c) => ({ value: String(c.id), text: c.name }))}
            onSaved={setSelected}
            onReread={async () => {
              const answer = await definitions.refetch();
              return answer.isError ? undefined : answer.data?.find((d) => d.id === selected);
            }}
          />
        )}
      </section>
    </div>
  );
}

/** Definitia de la care porneste formularul: cea citita sau cea salvata, ale carei optiuni noi nu au inca id-ul de pe server. */
type Source = Omit<Definition, 'options'> & { readonly options: Values['options'] };

const toValues =
  (sections: readonly string[]) =>
  (definition: Source | undefined): Values =>
    definition === undefined
      ? {
          code: '',
          name: '',
          dataType: 1,
          appliesTo: 3,
          section: sections[0] ?? '',
          sortOrder: 100,
          isRequired: false,
          isFilterable: false,
          companyId: null,
          isActive: true,
          options: [],
        }
      : {
          code: definition.code,
          name: definition.name,
          dataType: definition.dataType,
          appliesTo: definition.appliesTo,
          section: definition.section,
          sortOrder: definition.sortOrder,
          isRequired: definition.isRequired,
          isFilterable: definition.isFilterable,
          companyId: definition.companyId ?? null,
          isActive: definition.isActive,
          options: definition.options.map((o) => ({ id: o.id, code: o.code, label: o.label, isActive: o.isActive })),
        };

function DefinitionForm({
  entity,
  read,
  sections,
  companies,
  onSaved,
  onReread,
}: {
  readonly entity: Entity;
  readonly read: Definition | undefined;
  readonly sections: readonly string[];
  readonly companies: readonly Option[];
  readonly onSaved: (id: number) => void;
  /** Proprietatea citită din nou; lipsește când citirea eșuează. */
  readonly onReread: () => Promise<Definition | undefined>;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const [error, setError] = useState<string | undefined>();
  // Sectiunea propusa la o proprietate noua e cea de la deschidere: lista recitita nu o schimba sub mana.
  const [valuesOf] = useState(() => toValues(sections));
  const form = useForm<Values>({ resolver: zodResolver(schema) as Resolver<Values>, defaultValues: valuesOf(read) });
  const merged = useMergedForm(form, valuesOf(read), read?.rowVersion ?? null, true);
  const options = useFieldArray({ control: form.control, name: 'options' });
  const dataType = useWatch({ control: form.control, name: 'dataType' });
  const used = (read?.usageCount ?? 0) > 0;
  const isList = listTypes.includes(dataType);
  const canFilter = filterableTypes.includes(dataType);

  // Filtrul si optiunile urmeaza tipul: o proprietate care nu poate fi filtru nu ramane marcata, una care nu e lista nu are optiuni.
  useEffect(() => {
    if (!canFilter && form.getValues('isFilterable')) {
      form.setValue('isFilterable', false, { shouldDirty: true });
    }
  }, [form, canFilter]);

  const typeOptions = useMemo<Option[]>(() => [1, 2, 3, 4, 5, 6, 7].map((type) => ({ value: String(type), text: t(typeKey(type)) })), []);
  const appliesOptions = useMemo<Option[]>(() => [1, 2, 3].map((value) => ({ value: String(value), text: t(appliesKey(value)) })), []);

  const submit = form.handleSubmit(
    exclusive(async (values) => {
      setError(undefined);
      // O optiune adaugata la salvarea dinainte are deja id pe server, dar formularul nu il stie: il ia din recitirea sosita dupa ce s-a scris
      // din nou in el sau, daca aceea a esuat, dintr-una facuta acum.
      let now = read;
      const version = merged.version();
      if (merged.base().options.some((o) => o.id === null) && read?.rowVersion !== version) {
        now = await onReread();
        if (now === undefined) {
          setError(t('app.reloadError'));
          notify(t('app.reloadError'), 'error');
          return;
        }
      }
      const savedOptions = now !== undefined && now.rowVersion === version ? now.options : [];
      const idOf = (code: string) => savedOptions.find((o) => o.code.toUpperCase() === code.toUpperCase())?.id ?? null;
      const body = {
        ...values,
        id: read?.id ?? null,
        entityType: entity,
        appliesTo: entity === 'Partner' ? values.appliesTo : 3,
        isFilterable: entity === 'Asset' ? false : values.isFilterable,
        rowVersion: version,
        options: isList ? values.options.map((o, index) => ({ ...o, id: o.id ?? idOf(o.code), sortOrder: (index + 1) * 10 })) : [],
      };
      try {
        const saved =
          read === undefined
            ? unwrap(await api.POST('/api/core/property-definitions', { body }))
            : unwrap(await api.PUT('/api/core/property-definitions/{id}', { params: { path: { id: read.id } }, body }));
        merged.saved(saved.rowVersion);
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: definitionsKey(entity) }),
          queryClient.invalidateQueries({ queryKey: partnerKeys.lookups }),
          queryClient.invalidateQueries({ queryKey: ['core', 'items', 'lookups'] }),
        ]);
        notify(t('common.saved'));
        onSaved(saved.id);
      } catch (e) {
        const message = applyServerErrors(e, form.setError, Object.keys(form.getValues()));
        setError(message);
        notify(message ?? t('common.notSaved'), 'error');
      }
    }),
    () => notify(t('common.notSaved'), 'error'),
  );

  return (
    <form className="node-form" noValidate onSubmit={(e) => void submit(e)}>
      <h2 className="form-title">
        {read === undefined ? t('property.newTitle') : read.name}{' '}
        {read !== undefined && (
          <>
            <span className="tag type">{t(typeKey(read.dataType))}</span>{' '}
            <span className={read.isActive ? 'pill ok' : 'pill off'}>{read.isActive ? t('common.activeF') : t('common.inactiveF')}</span>
          </>
        )}
      </h2>
      <ErrorBanner message={error} />
      <div className="form-body">
        <div className="grid g2">
          <TextField
            control={form.control}
            name="code"
            label={read === undefined ? t('property.field.code') : t('property.field.code')}
            upper
            disabled={read !== undefined}
          />
          <SelectField
            control={form.control}
            name="dataType"
            label={used ? `${t('property.field.dataType')} · ${t('property.locked')}` : t('property.field.dataType')}
            options={typeOptions}
            numeric
            disabled={used}
          />
          <TextField control={form.control} name="name" label={t('property.field.name')} className="span2" />
          <TextField control={form.control} name="section" label={t('property.field.section')} />
          {entity === 'Partner' && (
            <SelectField control={form.control} name="appliesTo" label={t('property.field.appliesTo')} options={appliesOptions} numeric />
          )}
          <NumberField control={form.control} name="sortOrder" label={t('property.field.sortOrder')} min={0} max={9999} grouping={false} />
          <SelectField
            control={form.control}
            name="companyId"
            label={t('property.field.scope')}
            options={companies}
            allowEmpty={t('property.scope.group')}
            numeric
          />
        </div>
        <SwitchField control={form.control} name="isRequired" label={t('property.field.required')} />
        {entity !== 'Asset' && <SwitchField control={form.control} name="isFilterable" label={t('property.field.filterable')} disabled={!canFilter} />}
        <SwitchField control={form.control} name="isActive" label={t('field.isActive')} onText={t('common.activeF')} />
        {isList && (
          <section aria-labelledby="options-title">
            <h3 id="options-title" className="section">
              {t('property.options')}
            </h3>
            {form.formState.errors.options?.message !== undefined && (
              <span className="field-error" role="alert">
                {form.formState.errors.options.message}
              </span>
            )}
            <table className="simple options-table">
              <thead>
                <tr>
                  <th scope="col">
                    <span className="sr-only">{t('property.option.up')}</span>
                  </th>
                  <th scope="col">{t('property.option.code')}</th>
                  <th scope="col">{t('property.option.label')}</th>
                  <th scope="col">{t('property.option.active')}</th>
                </tr>
              </thead>
              <tbody>
                {options.fields.map((field, index) => {
                  const optionErrors = form.formState.errors.options?.[index];
                  return (
                    <tr key={field.id}>
                      <td className="order">
                        <button
                          type="button"
                          className="icon-link"
                          aria-label={`${t('property.option.up')} (${index + 1})`}
                          disabled={index === 0}
                          onClick={() => options.move(index, index - 1)}
                        >
                          <ArrowUp size={14} aria-hidden="true" />
                        </button>
                        <button
                          type="button"
                          className="icon-link"
                          aria-label={`${t('property.option.down')} (${index + 1})`}
                          disabled={index === options.fields.length - 1}
                          onClick={() => options.move(index, index + 1)}
                        >
                          <ArrowDown size={14} aria-hidden="true" />
                        </button>
                      </td>
                      <td>
                        <input
                          className="cell-input mono"
                          aria-label={`${t('property.option.code')} ${index + 1}`}
                          {...form.register(`options.${index}.code`)}
                          readOnly={form.getValues(`options.${index}.id`) !== null}
                          aria-invalid={optionErrors?.code !== undefined}
                        />
                      </td>
                      <td>
                        <input
                          className="cell-input"
                          aria-label={`${t('property.option.label')} ${index + 1}`}
                          {...form.register(`options.${index}.label`)}
                          aria-invalid={optionErrors?.label !== undefined}
                        />
                      </td>
                      <td>
                        <input type="checkbox" aria-label={`${t('property.option.active')} ${index + 1}`} {...form.register(`options.${index}.isActive`)} />
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {Array.isArray(form.formState.errors.options) && form.formState.errors.options.some((o) => o !== undefined) && (
              <span className="field-error" role="alert">
                {t('property.option.required')}
              </span>
            )}
          </section>
        )}
        {read !== undefined && (
          <p className="banner dashed small">{used ? t('property.usage', { count: read.usageCount.toLocaleString('ro-RO') }) : t('property.unused')}</p>
        )}
      </div>
      <div className="form-footer">
        <span className="muted" />
        <div className="actions">
          {isList && (
            <button type="button" className="btn ghost" onClick={() => options.append({ id: null, code: '', label: '', isActive: true })}>
              {t('property.option.add')}
            </button>
          )}
          <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
            {t('common.save')}
          </button>
        </div>
      </div>
    </form>
  );
}
